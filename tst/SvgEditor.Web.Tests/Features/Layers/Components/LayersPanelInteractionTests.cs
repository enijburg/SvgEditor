using Microsoft.AspNetCore.Components.Web;
using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Core.Layers;
using SvgEditor.Web.Features.Canvas.Models;
using LayersComponent = global::SvgEditor.Web.Features.Layers.LayersPanel.LayersPanel;
using SvgEditor.Web.Tests.Fakes;

namespace SvgEditor.Web.Tests.Features.Layers.Components;

[TestClass]
public sealed class LayersPanelInteractionTests
{
    private static SvgRect Rect(string id, double x = 30) =>
        new() { Id = id, X = x, Y = 40, Width = 60, Height = 40 };

    private static SvgDocument Document(params SvgElement[] elements) => new()
    {
        Width = 400, Height = 300, ViewBox = "0 0 400 300", Elements = [.. elements]
    };

    private static EditorState State(params SvgElement[] elements) => EditorStateFixture.Create(document: Document(elements));

    private static Task Select(ComponentTestHost.MountedComponent<LayersComponent> panel, string id, bool multiple = false) =>
        panel.DispatchAsync(node => node.Tag == "button" && node.Attr("title") == id,
            "onclick", new MouseEventArgs { CtrlKey = multiple });

    private static SvgGroup Layer(EditorState state) => state.Document!.Elements.OfType<SvgGroup>().Single();

    [TestMethod]
    public async Task CreateRenameAndInsertIntoLayerThenLockResetsInsertionTarget()
    {
        var state = State(Rect("a"));
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<LayersComponent>();
        await panel.ChangeAsync("layer-name", "Shapes");
        await panel.ClickAsync("New layer");
        var layer = Layer(state);
        var id = layer.Id;
        Assert.AreEqual("Shapes", LayerPolicy.Name(layer));
        Assert.IsTrue(LayerPolicy.IsLayer(layer));
        Assert.IsEmpty(layer.Children);
        Assert.Contains(id, state.SelectedElementIds);

        await panel.ChangeAsync("layer-name", "Foreground");
        await panel.ClickAsync("Rename");
        Assert.AreEqual("Foreground", LayerPolicy.Name(Layer(state)));
        await panel.ClickAsync("Add shape");
        Assert.HasCount(1, Layer(state).Children);
        var inserted = Layer(state).Children[0];
        Assert.IsInstanceOfType<SvgRect>(inserted);
        Assert.Contains(inserted.Id, state.SelectedElementIds);
        await panel.ClickAsync("Lock");
        Assert.IsTrue(LayerPolicy.IsLocked(Layer(state)));
        Assert.IsEmpty(state.SelectedElementIds);
        var row = (await panel.SnapshotAsync()).AllNodes.Single(node => node.Attr("title") == inserted.Id);
        Assert.IsTrue(row.Has("disabled"));

        await panel.ClickAsync("Add shape");
        Assert.HasCount(1, Layer(state).Children);
        Assert.HasCount(2, state.Document!.Elements.OfType<SvgRect>());
        Assert.DoesNotContain("The selected element does not support", (await panel.SnapshotAsync()).Text);
        await panel.ClickAsync("Unlock");
        Assert.IsFalse(LayerPolicy.IsLocked(Layer(state)));
        await panel.ClickAsync("Hide");
        Assert.IsTrue(LayerPolicy.IsHidden(Layer(state)));
        await panel.ClickAsync("Show");
        Assert.IsFalse(LayerPolicy.IsHidden(Layer(state)));
    }

    [TestMethod]
    public async Task DocumentReplacementClearsPreviousLayerInsertionTarget()
    {
        var state = State(Rect("a"));
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<LayersComponent>();
        await panel.ClickAsync("New layer");
        var oldId = Layer(state).Id;
        await host.InvokeAsync(() => state.LoadDocument(Document(Rect("b"))));
        await panel.ClickAsync("Add shape");
        Assert.IsNull(state.Document!.FindById(oldId));
        Assert.HasCount(2, state.Document!.Elements.OfType<SvgRect>());
        Assert.AreEqual(1, state.History.UndoCount);
    }

    [TestMethod]
    public async Task GroupConsecutiveSelectionAndRejectNoncontiguousSelection()
    {
        var state = State(Rect("a"), Rect("b", 150), Rect("c", 300));
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<LayersComponent>();
        await Select(panel, "a");
        await Select(panel, "c", multiple: true);
        await panel.ChangeAsync("layer-name", "Shapes");
        await panel.ClickAsync("Layer from selection");
        Assert.Contains("Select consecutive top-level elements", (await panel.SnapshotAsync()).Text);
        Assert.IsFalse(state.History.CanUndo);
        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, state.Document!.Elements.Select(element => element.Id).ToArray());

        await Select(panel, "c", multiple: true);
        await Select(panel, "b", multiple: true);
        await panel.ClickAsync("Layer from selection");
        var layer = Layer(state);
        CollectionAssert.AreEqual(new[] { "a", "b" }, layer.Children.Select(element => element.Id).ToArray());
        CollectionAssert.AreEqual(new[] { layer.Id, "c" }, state.Document!.Elements.Select(element => element.Id).ToArray());
        Assert.AreEqual(1, state.History.UndoCount);
        Assert.DoesNotContain("Select consecutive", (await panel.SnapshotAsync()).Text);
    }

    [TestMethod]
    [DataRow("Front", "a,c,b")]
    [DataRow("Raise", "a,c,b")]
    [DataRow("Lower", "b,a,c")]
    [DataRow("Back", "b,a,c")]
    public async Task StackControlsPreserveSiblingIdentity(string action, string expected)
    {
        var state = State(Rect("a"), Rect("b", 150), Rect("c", 300));
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<LayersComponent>();
        await Select(panel, "b");
        await panel.ClickAsync(action);
        Assert.AreEqual(expected, string.Join(",", state.Document!.Elements.Select(element => element.Id)));
        Assert.AreEqual(1, state.History.UndoCount);
        Assert.Contains("b", state.SelectedElementIds);
        await panel.ClickAsync("Delete selection");
        Assert.IsNull(state.Document!.FindById("b"));
        Assert.IsEmpty(state.SelectedElementIds);
        Assert.AreEqual(2, state.History.UndoCount);
    }

    [TestMethod]
    public async Task RotationAndAppearanceControlsUseTypedCommandsAndRecoverFromInvalidValue()
    {
        var state = State(Rect("a"));
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<LayersComponent>();
        await Select(panel, "a");
        await panel.ChangeAsync("rotation-degrees", "90");
        await panel.ClickAsync("Rotate selection");
        var bounds = SvgGeometry.Bounds(state.Document!, "a");
        Assert.IsNotNull(bounds);
        Assert.AreEqual(40d, bounds.Width, 0.00001);
        Assert.AreEqual(60d, bounds.Height, 0.00001);
        await panel.ChangeAsync("Stroke color", "#123456");
        Assert.AreEqual("#123456", state.Document!.FindById("a")!.Attributes["stroke"]);
        await panel.ClickAsync("No stroke");
        Assert.AreEqual("none", state.Document!.FindById("a")!.Attributes["stroke"]);
        var changes = new (string Label, string Attribute, string Value)[]
        {
            ("Stroke width", "stroke-width", "4"),
            ("Opacity", "opacity", "0.5"),
            ("Fill opacity", "fill-opacity", "0.25"),
            ("Stroke opacity", "stroke-opacity", "0.75")
        };
        foreach (var (label, attribute, value) in changes)
        {
            await panel.ChangeAsync(label, value);
            Assert.AreEqual(value, state.Document!.FindById("a")!.Attributes[attribute]);
        }
        var original = state.Document!.DeepClone();
        var revision = state.Revision;
        await panel.ChangeAsync("Opacity", "1.5");
        Assert.AreEqual(revision, state.Revision);
        Assert.IsTrue(original.ContentEquals(state.Document!));
        Assert.IsTrue((await panel.SnapshotAsync()).AllNodes.Any(node => node.Attr("class") == "inspector-error"));
        await panel.ChangeAsync("Opacity", "0.8");
        Assert.AreEqual("0.8", state.Document!.FindById("a")!.Attributes["opacity"]);
        Assert.IsFalse((await panel.SnapshotAsync()).AllNodes.Any(node => node.Attr("class") == "inspector-error"));
    }

    [TestMethod]
    public async Task TextInsertionAndTypographyControlsPreservePlainText()
    {
        var state = State();
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<LayersComponent>();
        await panel.ChangeAsync("shape-kind", "Text");
        await panel.ChangeAsync("new-text", "A literal <label> & value");
        await panel.ClickAsync("Add shape");
        var id = state.SelectedElementIds.Single();
        Assert.AreEqual("A literal <label> & value", ((SvgText)state.Document!.FindById(id)!).Content);

        await panel.ChangeAsync("Font size", "24");
        await panel.ChangeAsync("Font family", "Georgia");
        await panel.ChangeAsync("Font weight", "bold");
        await panel.ChangeAsync("Text anchor", "end");
        await panel.ChangeAsync("Text content", "Updated plain text");
        var text = (SvgText)state.Document!.FindById(id)!;
        Assert.AreEqual("Updated plain text", text.Content);
        Assert.AreEqual("24", text.Attributes["font-size"]);
        Assert.AreEqual("Georgia", text.Attributes["font-family"]);
        Assert.AreEqual("bold", text.Attributes["font-weight"]);
        Assert.AreEqual("end", text.Attributes["text-anchor"]);
        Assert.AreEqual(6, state.History.UndoCount);
    }

    [TestMethod]
    public async Task ConnectorAndLabelControlsUsePersistentDomainRelationships()
    {
        var state = State(Rect("a"), Rect("b", 150), new SvgText { Id = "label", X = 10, Y = 20, Content = "Connection" });
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<LayersComponent>();
        await Select(panel, "a");
        await Select(panel, "b", multiple: true);
        await panel.ClickAsync("Connect selection");
        var id = state.SelectedElementIds.Single();
        var connector = state.Document!.FindById(id);
        Assert.IsNotNull(connector);
        Assert.IsTrue(ConnectorMetadata.IsConnector(connector));
        var definition = ConnectorMetadata.ReadConnector(connector);
        Assert.IsNotNull(definition);
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, new[] { definition.SourceElementId, definition.TargetElementId });
        await Select(panel, "label", multiple: true);
        await panel.ClickAsync("Bind label");
        var text = (SvgText)state.Document!.FindById("label")!;
        Assert.IsTrue(ConnectorMetadata.IsManagedLabel(text));
        Assert.AreEqual(id, text.LinkedLineId);
        await Select(panel, id, multiple: true);
        var snapshot = await panel.SnapshotAsync();
        Assert.IsTrue(snapshot.AllNodes.Single(node => node.Attr("aria-label") == "Text anchor").Has("disabled"));
        await panel.ClickAsync("Detach label");
        Assert.IsFalse(ConnectorMetadata.IsManagedLabel(state.Document!.FindById("label")!));
        Assert.IsNull(((SvgText)state.Document!.FindById("label")!).LinkedLineId);
        Assert.AreEqual(3, state.History.UndoCount);
    }

    [TestMethod]
    public async Task LongTextAndSourceIdAreProjectedAsRowNames()
    {
        var rect = Rect("a");
        rect.Attributes["id"] = "Source rectangle";
        var state = State(rect, new SvgText { Id = "text", Content = new string('x', 40) });
        await using var host = new ComponentTestHost(state);
        var panel = await host.MountAsync<LayersComponent>();
        var snapshot = await panel.SnapshotAsync();
        Assert.AreEqual("Source rectangle", snapshot.AllNodes.Single(node => node.Attr("title") == "a").Text.Trim());
        Assert.AreEqual("Text: " + new string('x', 30) + "…", snapshot.AllNodes.Single(node => node.Attr("title") == "text").Text.Trim());
    }
}
