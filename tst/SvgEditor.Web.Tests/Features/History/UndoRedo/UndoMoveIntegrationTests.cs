using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Features.History.UndoRedo;

namespace SvgEditor.Web.Tests.Features.History.UndoRedo;

[TestClass]
public sealed class UndoMoveIntegrationTests
{
    private static (EditorState State, UpdateElementHandler Update, UndoHandler Undo, RedoHandler Redo)
        CreateHandlers(params SvgElement[] elements)
    {
        var state = EditorStateFixture.Create(new SvgDocument { Elements = [.. elements] });
        return (
            state,
            new UpdateElementHandler(state),
            new UndoHandler(state),
            new RedoHandler(state)
        );
    }

    [TestMethod]
    public async Task Undo_RestoresRectPositionAfterMove()
    {
        var rect = new SvgRect { Id = "r1", Attributes = new Dictionary<string, string> { ["x"] = "10", ["y"] = "20" } };
        var (state, update, undo, _) = CreateHandlers(rect);

        await update.Handle(new UpdateElementCommand("r1", 50, 30));

        var moved = (SvgRect)state.Document!.FindById("r1")!;
        Assert.AreEqual(60, moved.X);
        Assert.AreEqual(50, moved.Y);

        await undo.Handle(new UndoCommand());

        var restored = (SvgRect)state.Document!.FindById("r1")!;
        Assert.AreEqual(10, restored.X);
        Assert.AreEqual(20, restored.Y);
    }

    [TestMethod]
    public async Task Undo_RestoresCirclePositionAfterMove()
    {
        var circle = new SvgCircle { Id = "c1", Attributes = new Dictionary<string, string> { ["cx"] = "50", ["cy"] = "60", ["r"] = "25" } };
        var (state, update, undo, _) = CreateHandlers(circle);

        await update.Handle(new UpdateElementCommand("c1", 10, -15));

        await undo.Handle(new UndoCommand());

        var restored = (SvgCircle)state.Document!.FindById("c1")!;
        Assert.AreEqual(50, restored.Cx);
        Assert.AreEqual(60, restored.Cy);
    }

    [TestMethod]
    public async Task Undo_RestoresPositionAfterMultipleIncrementalMoves()
    {
        var rect = new SvgRect { Id = "r1", Attributes = new Dictionary<string, string> { ["x"] = "10", ["y"] = "20" } };
        var (state, update, undo, _) = CreateHandlers(rect);


        var gesture = state.BeginGesture();
        await update.Handle(new UpdateElementCommand("r1", 5, 5, gesture));
        await update.Handle(new UpdateElementCommand("r1", 5, 5, gesture));
        await update.Handle(new UpdateElementCommand("r1", 5, 5, gesture));
        state.EndGesture(gesture);
        Assert.AreEqual(1, state.History.UndoCount);

        var moved = (SvgRect)state.Document!.FindById("r1")!;
        Assert.AreEqual(25, moved.X);
        Assert.AreEqual(35, moved.Y);

        await undo.Handle(new UndoCommand());

        var restored = (SvgRect)state.Document!.FindById("r1")!;
        Assert.AreEqual(10, restored.X);
        Assert.AreEqual(20, restored.Y);
    }

    [TestMethod]
    public async Task Redo_RestoresPositionAfterUndo()
    {
        var rect = new SvgRect { Id = "r1", Attributes = new Dictionary<string, string> { ["x"] = "10", ["y"] = "20" } };
        var (state, update, undo, redo) = CreateHandlers(rect);

        await update.Handle(new UpdateElementCommand("r1", 50, 30));

        await undo.Handle(new UndoCommand());
        await redo.Handle(new RedoCommand());

        var restored = (SvgRect)state.Document!.FindById("r1")!;
        Assert.AreEqual(60, restored.X);
        Assert.AreEqual(50, restored.Y);
    }

    [TestMethod]
    public async Task UndoRedo_SnapshotsAreIndependentOfLaterMutations()
    {
        var rect = new SvgRect { Id = "r1", Attributes = new Dictionary<string, string> { ["x"] = "10", ["y"] = "20" } };
        var (state, update, undo, _) = CreateHandlers(rect);

        await update.Handle(new UpdateElementCommand("r1", 50, 30));

        await undo.Handle(new UndoCommand());

        Assert.AreEqual(10, ((SvgRect)state.Document!.FindById("r1")!).X);

        await update.Handle(new UpdateElementCommand("r1", 100, 100));

        await undo.Handle(new UndoCommand());

        var restored = (SvgRect)state.Document!.FindById("r1")!;
        Assert.AreEqual(10, restored.X);
        Assert.AreEqual(20, restored.Y);
    }
}
