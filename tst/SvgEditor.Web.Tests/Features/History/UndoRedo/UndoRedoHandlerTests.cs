using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.History.UndoRedo;

namespace SvgEditor.Web.Tests.Features.History.UndoRedo;

[TestClass]
public sealed class UndoRedoHandlerTests
{
    private static EditorState CreateState(string viewBox) =>
        EditorStateFixture.Create(new SvgDocument { ViewBox = viewBox });

    private static EditorState CreateEditedState()
    {
        var state = CreateState("original");
        Assert.IsTrue(state.Commit("Edit", _ => new SvgDocument { ViewBox = "current" }));
        return state;
    }

    [TestMethod]
    public async Task Undo_RestoresDocument()
    {
        var state = CreateEditedState();
        var handler = new UndoHandler(state);

        await handler.Handle(new UndoCommand());

        Assert.AreEqual("original", state.Document!.ViewBox);
        Assert.IsTrue(state.History.CanRedo);
    }

    [TestMethod]
    public async Task Undo_EmptyStack_IsNoOp()
    {
        var state = CreateState("current");
        var handler = new UndoHandler(state);
        var revision = state.Revision;

        await handler.Handle(new UndoCommand());

        Assert.AreEqual("current", state.Document!.ViewBox);
        Assert.AreEqual(revision, state.Revision);
    }

    [TestMethod]
    public async Task Redo_RestoresDocument()
    {
        var state = CreateEditedState();
        await new UndoHandler(state).Handle(new UndoCommand());

        var handler = new RedoHandler(state);
        await handler.Handle(new RedoCommand());

        Assert.AreEqual("current", state.Document!.ViewBox);
        Assert.IsFalse(state.History.CanRedo);
    }

    [TestMethod]
    public async Task Undo_NotifiesStateChanged()
    {
        var state = CreateEditedState();
        var handler = new UndoHandler(state);
        var notified = false;
        state.OnStateChanged += () => notified = true;

        await handler.Handle(new UndoCommand());

        Assert.IsTrue(notified);
    }

    [TestMethod]
    public async Task Redo_EmptyStack_IsNoOp()
    {
        var state = CreateState("current");
        var handler = new RedoHandler(state);
        var revision = state.Revision;

        await handler.Handle(new RedoCommand());

        Assert.AreEqual("current", state.Document!.ViewBox);
        Assert.AreEqual(revision, state.Revision);
    }
}
