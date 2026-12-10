using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Tests.Fakes;
using CanvasComponent = global::SvgEditor.Web.Features.Canvas.CanvasPage.CanvasPage;
using LayoutComponent = global::SvgEditor.Web.Layout.MainLayout;
using NavigationComponent = global::SvgEditor.Web.Layout.NavMenu;

namespace SvgEditor.Web.Tests.Features.Canvas.Components;

[TestClass]
public sealed class WorkspaceInteractionTests
{
    [TestMethod]
    public async Task NavigationMenu_TogglesThroughRenderedControls()
    {
        await using var host = new ComponentTestHost();
        var menu = await host.MountAsync<NavigationComponent>();
        static ComponentNode Navigation(ComponentSnapshot snapshot) =>
            snapshot.AllNodes.Single(node => node.Attr("class")?.Contains("nav-scrollable", StringComparison.Ordinal) == true);

        Assert.Contains("collapse", Navigation(await menu.SnapshotAsync()).Attr("class")!);
        await menu.ClickWhereAsync(node => node.Attr("title") == "Navigation menu");
        Assert.DoesNotContain("collapse", Navigation(await menu.SnapshotAsync()).Attr("class")!);
        await menu.DispatchAsync(node => node.Attr("class")?.Contains("nav-scrollable", StringComparison.Ordinal) == true,
            "onclick", new MouseEventArgs());
        Assert.Contains("collapse", Navigation(await menu.SnapshotAsync()).Attr("class")!);
    }

    [TestMethod]
    public async Task MainLayout_RendersWorkspaceBodyAndNavigation()
    {
        await using var host = new ComponentTestHost();
        RenderFragment body = builder => builder.AddContent(0, "Editor body fixture");
        var layout = await host.MountAsync<LayoutComponent>(new() { ["Body"] = body });
        var snapshot = await layout.SnapshotAsync();
        Assert.Contains("Vector Editor", snapshot.Text);
        Assert.Contains("SVG Editor", snapshot.Text);
        Assert.Contains("Editor body fixture", snapshot.Text);
    }

    [TestMethod]
    public async Task NewDocument_OpensInspectorAndToolbarCanToggleIt()
    {
        await using var host = new ComponentTestHost();
        var canvas = await host.MountAsync<CanvasComponent>();
        await canvas.ClickAsync("New");
        Assert.DoesNotContain("Replaces the current document and history.", (await canvas.SnapshotAsync()).Text);
        await canvas.ClickAsync("Create blank document");
        var snapshot = await canvas.SnapshotAsync();
        Assert.AreEqual("0 0 800 600", host.State.Document!.ViewBox);
        Assert.IsTrue(snapshot.AllNodes.Any(node => node.Attr("class") == "inspector"));
        Assert.IsTrue(snapshot.AllNodes.Any(node => node.Attr("class") == "canvas-workspace with-inspector"));
        await canvas.ClickAsync("Layers & style");
        Assert.IsFalse((await canvas.SnapshotAsync()).AllNodes.Any(node => node.Attr("class") == "inspector"));
        await canvas.ClickAsync("Layers & style");
        Assert.IsTrue((await canvas.SnapshotAsync()).AllNodes.Any(node => node.Attr("class") == "inspector"));
        Assert.IsFalse(host.State.History.CanUndo);
    }

    [TestMethod]
    public async Task ImportedViewportWithoutDimensions_DoesNotInventWidthOrHeight()
    {
        var state = new EditorState
        {
            Document = new SvgDocument
            {
                Width = 0, Height = 0, ViewBox = "-10 20 400 300",
                Elements = [new SvgRect { Id = "a", Width = 40, Height = 30 }]
            }
        };
        await using var host = new ComponentTestHost(state);
        var canvas = await host.MountAsync<CanvasComponent>();
        var svg = (await canvas.SnapshotAsync()).AllNodes.Single(node => node.Attr("id") == "canvas-svg");
        Assert.AreEqual("-10 20 400 300", svg.Attr("viewBox"));
        Assert.IsFalse(svg.Has("width"));
        Assert.IsFalse(svg.Has("height"));
    }
}
