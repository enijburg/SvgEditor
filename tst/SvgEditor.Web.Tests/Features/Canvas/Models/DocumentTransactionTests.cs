using SvgEditor.Api.Contracts;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Features.Canvas.DeleteElement;
using SvgEditor.Web.Features.Copilot.Services;
using SvgEditor.Web.Features.History.Models;
using SvgEditor.Web.Features.History.UndoRedo;
using SvgEditor.Web.Features.Styling.UpdateStyle;

namespace SvgEditor.Web.Tests.Features.Canvas.Models;

[TestClass]
public sealed class DocumentTransactionTests
{
    private static EditorState CreateState() => new()
    {
        Document = new SvgDocument
        {
            Elements =
            [
                new SvgRect { Id = "a", Attributes = new Dictionary<string, string>
                    { ["x"] = "10", ["y"] = "20", ["width"] = "30", ["height"] = "40", ["fill"] = "red" } },
                new SvgRect { Id = "b", X = 100, Y = 120, Width = 30, Height = 40 }
            ]
        },
        SelectedElementIds = ["a"],
        SelectedElementId = "a"
    };

    private static SvgRect Rect(EditorState state, string id = "a") =>
        (SvgRect)state.Document!.FindById(id)!;

    [TestMethod]
    public async Task Edit_CommitsOnceAndUndoRedoAdvanceRevision()
    {
        var state = CreateState();
        var initial = state.Revision;
        var documentEvents = 0;
        var stateEvents = 0;
        state.OnDocumentChanged += () => documentEvents++;
        state.OnStateChanged += () => stateEvents++;

        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("a", 5, 6));
        Assert.AreEqual(15, Rect(state).X);
        Assert.AreEqual(initial + 1, state.Revision);
        Assert.AreEqual(1, state.History.UndoCount);
        Assert.AreEqual(1, documentEvents);
        Assert.AreEqual(1, stateEvents);

        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        Assert.AreEqual(10, Rect(state).X);
        Assert.AreEqual(initial + 2, state.Revision);
        await new RedoHandler(state, state.History).Handle(new RedoCommand());
        Assert.AreEqual(15, Rect(state).X);
        Assert.AreEqual(initial + 3, state.Revision);
        Assert.AreEqual(3, documentEvents);
        Assert.AreEqual(3, stateEvents);
    }

    [TestMethod]
    public async Task FailedMultiElementStyleEdit_DoesNotChangeDocumentRevisionOrHistory()
    {
        var state = CreateState();
        var original = state.Document!.DeepClone();
        var revision = state.Revision;
        var events = 0;
        state.OnDocumentChanged += () => events++;

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new UpdateFillColorHandler(state).Handle(new UpdateFillColorCommand(["a", "missing"], "blue")));

        Assert.IsTrue(original.ContentEquals(state.Document!));
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
        Assert.AreEqual(0, events);
    }

    [TestMethod]
    public void MutationThrowingAfterDraftChange_RollsBackEntireEdit()
    {
        var state = CreateState();
        var revision = state.Revision;
        Assert.ThrowsExactly<InvalidOperationException>(() => state.Commit("bad edit", draft =>
        {
            draft.FindById("a")!.Attributes["fill"] = "blue";
            throw new InvalidOperationException("Synthetic failure");
        }));

        Assert.AreEqual("red", Rect(state).Attributes["fill"]);
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public void DuplicateIdentityInDraft_RejectsCommit()
    {
        var state = CreateState();
        var revision = state.Revision;
        Assert.ThrowsExactly<InvalidOperationException>(() => state.Commit("bad edit", draft =>
        {
            draft.Elements.Add(new SvgRect { Id = "a" });
            return draft;
        }));

        Assert.HasCount(2, state.Document!.Elements);
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task NoOpAndFailure_DoNotDiscardRedo()
    {
        var state = CreateState();
        var move = new UpdateElementHandler(state);
        await move.Handle(new UpdateElementCommand("a", 5, 0));
        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        var revision = state.Revision;
        await move.Handle(new UpdateElementCommand("a", 0, 0));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            move.Handle(new UpdateElementCommand("missing", 1, 1)));

        Assert.IsTrue(state.History.CanRedo);
        Assert.AreEqual(revision, state.Revision);
        Assert.AreEqual(10, Rect(state).X);
    }

    [TestMethod]
    public async Task Gesture_AccumulatesMovesInOneUndoEntry()
    {
        var state = CreateState();
        var move = new UpdateElementHandler(state);
        var gesture = state.BeginGesture();
        await move.Handle(new UpdateElementCommand("a", 5, 0, gesture));
        await move.Handle(new UpdateElementCommand("a", 5, 0, gesture));
        await move.Handle(new UpdateElementCommand("a", 5, 0, gesture));
        state.EndGesture(gesture);

        Assert.AreEqual(25, Rect(state).X);
        Assert.AreEqual(1, state.History.UndoCount);
        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        Assert.AreEqual(10, Rect(state).X);
    }

    [TestMethod]
    public async Task StaleGesture_CannotChangeReplacementDocument()
    {
        var state = CreateState();
        var gesture = state.BeginGesture();
        var id = state.DocumentId;
        state.LoadDocument(new SvgDocument { Elements = [new SvgRect { Id = "a", X = 500 }] });
        var revision = state.Revision;
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("a", 10, 0, gesture));

        Assert.AreNotEqual(id, state.DocumentId);
        Assert.AreEqual(500, Rect(state).X);
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
        Assert.IsEmpty(state.SelectedElementIds);
    }

    [TestMethod]
    public async Task DeleteAndUndo_RestoreDocumentWithoutDanglingSelection()
    {
        var state = CreateState();
        await new DeleteElementHandler(state).Handle(new DeleteElementCommand(["a"]));
        Assert.IsNull(state.SelectedElementId);
        Assert.IsEmpty(state.SelectedElementIds);
        Assert.IsNull(state.Document!.FindById("a"));

        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        Assert.IsNotNull(state.Document!.FindById("a"));
        Assert.IsEmpty(state.SelectedElementIds);
        Assert.IsNull(state.SelectedElementId);
    }

    [TestMethod]
    public void History_CapacityEvictsOldestSnapshotAndClonesInput()
    {
        var history = new HistoryStack(2);
        var first = new SvgDocument { ViewBox = "first" };
        history.Push(new HistoryEntry("first", first));
        var second = new SvgDocument { ViewBox = "second", Elements = [new SvgRect { Id = "a", X = 10 }] };
        history.Push(new HistoryEntry("second", second));
        second.Elements[0].Attributes["x"] = "999";
        history.Push(new HistoryEntry("third", new SvgDocument { ViewBox = "third" }));

        Assert.AreEqual(2, history.UndoCount);
        var third = history.Undo(new SvgDocument { ViewBox = "current" });
        Assert.IsNotNull(third);
        Assert.AreEqual("third", third.ViewBox);
        var restored = history.Undo(third);
        Assert.IsNotNull(restored);
        Assert.AreEqual("second", restored.ViewBox);
        Assert.AreEqual(10, ((SvgRect)restored.Elements[0]).X);
        Assert.IsFalse(history.CanUndo);
        Assert.AreEqual(2, history.RedoCount);
    }

    [TestMethod]
    public async Task CopilotBatch_SecondCommandFailureRollsBackFirstCommand()
    {
        var state = CreateState();
        var revision = state.Revision;
        var context = new EditorContextBuilder(state).Build();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new CopilotCommandApplier(state).ApplyCommandsAsync(
            [
                new SetFillCommand { ElementId = "a", Fill = "blue" },
                new MoveElementCommand { ElementId = "missing", Dx = 5, Dy = 0 }
            ], "batch", context));

        Assert.AreEqual("red", Rect(state).Attributes["fill"]);
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task CopilotBatch_CommitsAndPublishesOnce()
    {
        var state = CreateState();
        var context = new EditorContextBuilder(state).Build();
        var revision = state.Revision;
        var events = 0;
        state.OnDocumentChanged += () => events++;
        var changed = await new CopilotCommandApplier(state).ApplyCommandsAsync(
        [
            new SetFillCommand { ElementId = "a", Fill = "blue" },
            new MoveSelectionCommand { Dx = 5, Dy = 0 }
        ], "batch", context);

        Assert.IsTrue(changed);
        Assert.AreEqual("blue", Rect(state).Attributes["fill"]);
        Assert.AreEqual(15, Rect(state).X);
        Assert.AreEqual(100, Rect(state, "b").X);
        Assert.AreEqual(revision + 1, state.Revision);
        Assert.AreEqual(1, events);
        Assert.AreEqual(1, state.History.UndoCount);
    }

    [TestMethod]
    [DataRow("edit")]
    [DataRow("selection")]
    [DataRow("load")]
    [DataRow("undo")]
    public async Task StaleCopilotContext_RejectsPlan(string change)
    {
        var state = CreateState();
        var move = new UpdateElementHandler(state);
        if (change == "undo")
            await move.Handle(new UpdateElementCommand("a", 5, 0));
        var context = new EditorContextBuilder(state).Build();
        switch (change)
        {
            case "edit":
                await move.Handle(new UpdateElementCommand("a", 5, 0));
                break;
            case "selection":
                state.SelectedElementIds = ["b"];
                state.SelectedElementId = "b";
                state.NotifyStateChanged();
                break;
            case "load":
                state.LoadDocument(state.Document!);
                break;
            case "undo":
                await new UndoHandler(state, state.History).Handle(new UndoCommand());
                break;
        }

        var expected = state.Document!.DeepClone();
        var revision = state.Revision;
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new CopilotCommandApplier(state).ApplyCommandsAsync(
                [new MoveSelectionCommand { Dx = 5, Dy = 0 }], "stale", context));

        Assert.IsTrue(expected.ContentEquals(state.Document!));
        Assert.AreEqual(revision, state.Revision);
    }

    [TestMethod]
    public void CancelledDraft_DoesNotCommit()
    {
        var state = CreateState();
        var revision = state.Revision;
        using var cancellation = new CancellationTokenSource();
        Assert.ThrowsExactly<OperationCanceledException>(() => state.Commit("cancel", draft =>
        {
            draft.FindById("a")!.Attributes["fill"] = "blue";
            cancellation.Cancel();
            return draft;
        }, cancellationToken: cancellation.Token));

        Assert.AreEqual("red", Rect(state).Attributes["fill"]);
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }
}
