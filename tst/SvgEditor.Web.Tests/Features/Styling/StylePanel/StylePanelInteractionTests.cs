using Microsoft.AspNetCore.Components;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Styling.StylePanel;
using SvgEditor.Web.Tests.Fakes;

namespace SvgEditor.Web.Tests.Features.Styling.StylePanel;

[TestClass]
public sealed class StylePanelInteractionTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ColorChange_UsesTransactionAndShowsImportedCssConflict(bool conflictingCss)
    {
        var element = new SvgRect { Id = "a", Width = 30, Height = 20, Attributes = new() };
        element.Attributes["fill"] = "#ff0000";
        if (conflictingCss)
            element.Attributes["style"] = "fill: red";
        var state = new EditorState { Document = new SvgDocument { Elements = [element] } };
        state.SelectedElementIds = ["a"];
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<SvgEditor.Web.Features.Styling.StylePanel.StylePanel>();
        await panel.DispatchAsync(node => node.Attr("type") == "color", "onchange",
            new ChangeEventArgs { Value = "#0000ff" });
        Assert.AreEqual(conflictingCss ? "#ff0000" : "#0000ff", state.Document!.FindById("a")!.Attributes["fill"]);
        Assert.AreEqual(conflictingCss ? 0 : 1, state.History.UndoCount);
        Assert.AreEqual(conflictingCss, (await panel.SnapshotAsync()).Text.Contains("controlled by imported inline CSS", StringComparison.Ordinal));
        await host.InvokeAsync(() =>
        {
            state.SelectedElementIds.Clear();
            state.NotifyStateChanged();
        });
        Assert.IsFalse((await panel.SnapshotAsync()).AllNodes.Any(node => node.Attr("type") == "color"));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    public async Task EmptyColorChangeDoesNotCreateHistory(string? color)
    {
        var state = new EditorState
        {
            Document = new SvgDocument { Elements = [new SvgRect { Id = "a", Width = 30, Height = 20 }] }
        };
        state.SelectedElementIds = ["a"];
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<SvgEditor.Web.Features.Styling.StylePanel.StylePanel>();
        await panel.DispatchAsync(node => node.Attr("type") == "color", "onchange", new ChangeEventArgs { Value = color });
        Assert.IsFalse(state.History.CanUndo);
    }
}
