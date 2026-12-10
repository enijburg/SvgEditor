using SvgEditor.Api.Contracts;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Copilot.Services;

namespace SvgEditor.Web.Tests.Features.Copilot.Services;

[TestClass]
public sealed class CopilotPreviewTests
{
    private static EditorState CreateState() => new()
    {
        Document = new SvgDocument
        {
            Width = 100, Height = 100,
            Elements = [new SvgRect { Id = "selected", X = 10, Y = 20, Width = 30, Height = 40 },
                new SvgRect { Id = "other", X = 50, Y = 60, Width = 10, Height = 10 }]
        },
        SelectedElementIds = ["selected"],
        SelectedElementId = "selected"
    };

    [TestMethod]
    public async Task Preview_UsesSameOperationsWithoutMutatingLiveState()
    {
        var state = CreateState();
        var applier = new CopilotCommandApplier(state);
        var context = new EditorContextBuilder(state).Build();
        var revision = state.Revision;
        var original = state.Document!.DeepClone();
        SvgCommand[] commands = [new SetFillCommand { ElementId = "selected", Fill = "blue" },
            new MoveElementCommand { ElementId = "selected", Dx = 5, Dy = 0 }];
        Assert.IsTrue(applier.PreviewCommands(commands, context));
        Assert.IsTrue(original.ContentEquals(state.Document!));
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
        Assert.IsTrue(await applier.ApplyCommandsAsync(commands, "approved", context));
        Assert.AreEqual("blue", state.Document!.FindById("selected")!.Attributes["fill"]);
        Assert.AreEqual(15, ((SvgRect)state.Document.FindById("selected")!).X);
    }

    [TestMethod]
    public async Task ForgedCommandOutsideSelection_IsRejectedByPreviewAndApply()
    {
        var state = CreateState();
        var applier = new CopilotCommandApplier(state);
        var context = new EditorContextBuilder(state).Build();
        SvgCommand[] commands = [new SetFillCommand { ElementId = "other", Fill = "blue" }];
        Assert.ThrowsExactly<InvalidOperationException>(() => applier.PreviewCommands(commands, context));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => applier.ApplyCommandsAsync(commands, "forged", context));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public void Context_DoesNotExposeArbitraryPaintValues()
    {
        var state = CreateState();
        state.Document!.FindById("selected")!.Attributes["fill"] = "url(https://example.com/private)";
        var context = new EditorContextBuilder(state).Build();
        Assert.IsNull(context.Elements[0].Fill);
    }

    [TestMethod]
    public void Context_ChangedGeometryInvalidatesSnapshotEvenWithoutRevisionChange()
    {
        var state = CreateState();
        var builder = new EditorContextBuilder(state);
        var context = builder.Build();
        state.Document!.FindById("selected")!.Attributes["x"] = "99";
        Assert.IsFalse(builder.IsCurrent(context));
    }

    [TestMethod]
    public void Preview_NoOpDoesNotCreateHistory()
    {
        var state = CreateState();
        var context = new EditorContextBuilder(state).Build();
        Assert.IsFalse(new CopilotCommandApplier(state).PreviewCommands(
            [new MoveElementCommand { ElementId = "selected", Dx = 0, Dy = 0 }], context));
        Assert.IsFalse(state.History.CanUndo);
    }
}
