using SvgEditor.Api.Contracts;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.SelectElement;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Features.Copilot.Services;
using SvgEditor.Web.Features.History.UndoRedo;

namespace SvgEditor.Web.Tests.Features.Canvas.Models;

[TestClass]
public sealed class DocumentSessionEncapsulationTests
{
    private static SvgDocument Document() => new()
    {
        Width = 100,
        Height = 100,
        Attributes = new() { ["id"] = "root" },
        Elements =
        [
            new SvgGroup
            {
                Id = "group",
                Children = [new SvgRect { Id = "a", X = 10, Y = 20, Width = 30, Height = 40 }]
            },
            new SvgRect { Id = "b", X = 50, Y = 60, Width = 10, Height = 10 }
        ],
        PrologComments = ["source"]
    };

    private static EditorState State() => EditorStateFixture.Create(Document());

    [TestMethod]
    public void LoadAndReadSnapshots_DoNotExposeOwnedCollections()
    {
        var input = Document();
        var state = EditorStateFixture.Create(input);
        var revision = state.Revision;
        var id = state.DocumentId;
        var expected = state.Document!;
        var events = 0;
        state.OnDocumentChanged += () => events++;

        input.Elements.Clear();
        input.Attributes["id"] = "changed";
        var snapshot = state.Document!;
        snapshot.Attributes["id"] = "another";
        ((SvgGroup)snapshot.Elements[0]).Children[0].Attributes["x"] = "99";
        ((SvgGroup)snapshot.Elements[0]).Children.Clear();
        snapshot.Elements.RemoveAt(0);

        Assert.IsTrue(expected.ContentEquals(state.Document!));
        Assert.AreEqual(revision, state.Revision);
        Assert.AreEqual(id, state.DocumentId);
        Assert.AreEqual(0, events);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task RetainedDraftAndReturnedReplacement_CannotModifyCommittedOrHistoricalState()
    {
        var state = State();
        SvgDocument? retained = null;
        Assert.IsTrue(state.Commit("Move", draft =>
        {
            retained = draft;
            draft.FindById("a")!.Attributes["x"] = "15";
            return draft;
        }));
        Assert.IsNotNull(retained);
        var revision = state.Revision;
        retained.FindById("a")!.Attributes["x"] = "99";
        Assert.AreEqual(15d, ((SvgRect)state.Document!.FindById("a")!).X);
        Assert.AreEqual(revision, state.Revision);

        var external = Document();
        external.FindById("a")!.Attributes["x"] = "25";
        Assert.IsTrue(state.Commit("Replacement draft", _ => external));
        external.Elements.Clear();
        Assert.AreEqual(25d, ((SvgRect)state.Document!.FindById("a")!).X);
        Assert.AreEqual(2, state.History.UndoCount);

        await new UndoHandler(state).Handle(new UndoCommand());
        Assert.AreEqual(15d, ((SvgRect)state.Document!.FindById("a")!).X);
        await new UndoHandler(state).Handle(new UndoCommand());
        Assert.AreEqual(10d, ((SvgRect)state.Document!.FindById("a")!).X);
        await new RedoHandler(state).Handle(new RedoCommand());
        Assert.AreEqual(15d, ((SvgRect)state.Document!.FindById("a")!).X);
        await new RedoHandler(state).Handle(new RedoCommand());
        Assert.AreEqual(25d, ((SvgRect)state.Document!.FindById("a")!).X);
    }

    [TestMethod]
    public async Task Selection_IsCopiedAndReconciledWithoutChangingDocumentRevision()
    {
        var state = State();
        var ids = new HashSet<string> { "a", "missing" };
        var revision = state.Revision;
        var documentEvents = 0;
        var stateEvents = 0;
        state.OnDocumentChanged += () => documentEvents++;
        state.OnStateChanged += () => stateEvents++;

        state.SetSelection(ids, "missing");
        ids.Clear();
        ids.Add("b");
        var selection = state.SelectedElementIds;
        Assert.HasCount(1, selection);
        Assert.Contains("a", selection);
        Assert.AreEqual("a", state.SelectedElementId);
        Assert.AreEqual(1, stateEvents);
        Assert.AreEqual(0, documentEvents);
        Assert.AreEqual(revision, state.Revision);

        await new SelectElementHandler(state).Handle(new SelectElementCommand("b"));
        Assert.Contains("b", state.SelectedElementIds);
        Assert.DoesNotContain("a", state.SelectedElementIds);
        Assert.Contains("a", selection);
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public void NestedSelectionOrGestureChanges_CannotEscapeFailedCommit()
    {
        var state = State();
        state.SetSelection(["a"], "a");
        var gesture = state.BeginGesture();
        var revision = state.Revision;

        Assert.ThrowsExactly<InvalidOperationException>(() => state.Commit("Invalid", draft =>
        {
            draft.FindById("a")!.Attributes["x"] = "99";
            state.SetSelection(["b"]);
            return draft;
        }, gesture));
        Assert.ThrowsExactly<InvalidOperationException>(() => state.Commit("Invalid", draft =>
        {
            state.EndGesture(gesture);
            return draft;
        }, gesture));

        Assert.AreEqual("a", state.SelectedElementId);
        Assert.IsTrue(state.IsGestureCurrent(gesture));
        Assert.AreEqual(revision, state.Revision);
        Assert.AreEqual(10d, ((SvgRect)state.Document!.FindById("a")!).X);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task HistoryStatus_IsAValueAndLoadResetsOwnedHistory()
    {
        var state = State();
        var old = state.History;
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("a", 5, 0));
        Assert.IsFalse(old.CanUndo);
        Assert.IsTrue(state.History.CanUndo);
        var edited = state.History;

        state.LoadDocument(Document());
        Assert.IsTrue(edited.CanUndo);
        Assert.IsFalse(state.History.CanUndo);
        Assert.IsFalse(state.History.CanRedo);
        Assert.IsEmpty(state.SelectedElementIds);
    }

    [TestMethod]
    public async Task DetachedReadCannotInvalidateCopilotButCommittedEditDoes()
    {
        var state = State();
        await new SelectElementHandler(state).Handle(new SelectElementCommand("a"));
        var builder = new EditorContextBuilder(state);
        var context = builder.Build();
        var detached = state.Document!;
        detached.FindById("a")!.Attributes["x"] = "999";
        Assert.IsTrue(builder.IsCurrent(context));

        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("a", 5, 0));
        Assert.IsFalse(builder.IsCurrent(context));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new CopilotCommandApplier(state).ApplyCommandsAsync(
                [new MoveSelectionCommand { Dx = 5, Dy = 0 }], "Stale plan", context));
    }

    [TestMethod]
    public void PublicSessionSurface_ExposesNoDocumentOrSelectionSetterOrHistoryMutation()
    {
        var type = typeof(EditorState);
        Assert.IsNull(type.GetProperty(nameof(EditorState.Document))!.GetSetMethod());
        Assert.IsNull(type.GetProperty(nameof(EditorState.SelectedElementId))!.GetSetMethod());
        Assert.IsNull(type.GetProperty(nameof(EditorState.SelectedElementIds))!.GetSetMethod());
        Assert.IsNull(type.GetMethod("Commit"));
        Assert.IsNull(type.GetMethod("RestoreHistory"));
        Assert.IsNull(type.GetMethod("SetSelection"));
        Assert.AreEqual(typeof(EditorHistoryStatus), type.GetProperty(nameof(EditorState.History))!.PropertyType);
        Assert.AreEqual(typeof(IReadOnlySet<string>), type.GetProperty(nameof(EditorState.SelectedElementIds))!.PropertyType);
    }
}
