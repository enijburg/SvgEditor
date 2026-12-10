using SvgEditor.Api.Contracts;
using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Core.Layers;
using SvgEditor.Web.Features.Canvas.AddElement;
using SvgEditor.Web.Features.Canvas.DeleteElement;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.NewDocument;
using SvgEditor.Web.Features.Canvas.ReorderElements;
using SvgEditor.Web.Features.Canvas.ResizeElement;
using SvgEditor.Web.Features.Canvas.RotateElements;
using SvgEditor.Web.Features.Canvas.SelectElement;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Features.Connectors.CreateConnector;
using SvgEditor.Web.Features.Copilot.Services;
using SvgEditor.Web.Features.History.UndoRedo;
using SvgEditor.Web.Features.IO.ExportSvg;
using SvgEditor.Web.Features.IO.ImportSvg;
using SvgEditor.Web.Features.Layers.CreateLayer;
using SvgEditor.Web.Features.Layers.UpdateLayer;
using SvgEditor.Web.Features.Styling.UpdatePresentation;
using SvgEditor.Web.Features.Styling.UpdateStyle;
using SvgEditor.Web.Shared.Storage;

namespace SvgEditor.Web.Tests.Features.Canvas;

[TestClass]
public sealed class EditorCapabilitiesTests
{
    private static SvgRect Rect(string id, double x = 10) =>
        new() { Id = id, Attributes = new() { ["fill"] = "#ff0000" }, X = x, Y = 20, Width = 60, Height = 30 };

    private static EditorState State(params SvgElement[] elements) => new()
    {
        Document = new SvgDocument { Width = 400, Height = 300, ViewBox = "0 0 400 300", Elements = [.. elements] }
    };

    private static SvgGroup Layer(string id, params SvgElement[] children) => new()
    {
        Id = id,
        Attributes = new() { [LayerPolicy.LayerAttribute] = "1", [LayerPolicy.NameAttribute] = "Shapes" },
        Children = [.. children]
    };

    private static SvgDocument Doc(EditorState state) => state.Document!;
    private static Task Undo(EditorState state) => new UndoHandler(state, state.History).Handle(new UndoCommand());
    private static Task Redo(EditorState state) => new RedoHandler(state, state.History).Handle(new RedoCommand());

    [TestMethod]
    public async Task NewDocument_ReplacesSessionAndClearsHistory()
    {
        var state = State(Rect("a"));
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("a", 5, 0));
        state.SelectedElementIds = ["a"];
        var previousId = state.DocumentId;
        await new NewDocumentHandler(state).Handle(new NewDocumentCommand(640, 480));

        Assert.AreNotEqual(previousId, state.DocumentId);
        Assert.AreEqual("0 0 640 480", Doc(state).ViewBox);
        Assert.AreEqual(640d, Doc(state).Width);
        Assert.AreEqual(480d, Doc(state).Height);
        Assert.IsEmpty(Doc(state).Elements);
        Assert.IsEmpty(state.SelectedElementIds);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow(0d, 300d)]
    [DataRow(400d, -1d)]
    [DataRow(double.NaN, 300d)]
    [DataRow(100001d, 300d)]
    public async Task NewDocument_InvalidDimensionsPreserveSession(double width, double height)
    {
        var state = State(Rect("a"));
        var id = state.DocumentId;
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            new NewDocumentHandler(state).Handle(new NewDocumentCommand(width, height)));
        Assert.AreEqual(id, state.DocumentId);
        Assert.IsNotNull(Doc(state).FindById("a"));
    }

    [TestMethod]
    [DataRow(ElementKind.Rectangle, "rect")]
    [DataRow(ElementKind.Circle, "circle")]
    [DataRow(ElementKind.Ellipse, "ellipse")]
    [DataRow(ElementKind.Line, "line")]
    [DataRow(ElementKind.Polyline, "polyline")]
    [DataRow(ElementKind.Polygon, "polygon")]
    [DataRow(ElementKind.Path, "path")]
    [DataRow(ElementKind.Text, "text")]
    public async Task AddElement_CreatesTypedUndoableShape(ElementKind kind, string tag)
    {
        var state = State();
        var id = await new AddElementHandler(state).Handle(new AddElementCommand(kind, new BoundingBox(10, 20, 100, 60)));
        var element = Doc(state).FindById(id);
        Assert.IsNotNull(element);
        Assert.AreEqual(tag, element.Tag);
        Assert.IsNotNull(SvgGeometry.Bounds(Doc(state), id));
        Assert.AreEqual(1, state.History.UndoCount);
        await Undo(state);
        Assert.IsNull(Doc(state).FindById(id));
        await Redo(state);
        Assert.AreEqual(tag, Doc(state).FindById(id)?.Tag);
    }

    [TestMethod]
    public async Task AddElement_UsesViewBoxOriginAndDocumentSpaceWithinTransformedLayer()
    {
        var layer = Layer("layer");
        layer.Attributes["transform"] = "translate(50,60) scale(2)";
        var state = new EditorState
        {
            Document = new SvgDocument { ViewBox = "-200 100 400 300", Elements = [layer] }
        };
        var id = await new AddElementHandler(state).Handle(new AddElementCommand(ElementKind.Rectangle, LayerId: "layer"));
        var bounds = SvgGeometry.Bounds(Doc(state), id);
        Assert.IsNotNull(bounds);
        Assert.AreEqual(-60d, bounds.X, 0.00001);
        Assert.AreEqual(210d, bounds.Y, 0.00001);
        Assert.AreEqual(120d, bounds.Width, 0.00001);
        Assert.AreEqual(80d, bounds.Height, 0.00001);
        Assert.HasCount(1, ((SvgGroup)Doc(state).FindById("layer")!).Children);
    }

    [TestMethod]
    public async Task AddElement_InvalidBoundsAndSingularLayerAreAtomic()
    {
        var layer = Layer("layer");
        layer.Attributes["transform"] = "scale(0)";
        var state = State(layer);
        var original = Doc(state).DeepClone();
        var add = new AddElementHandler(state);
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            add.Handle(new AddElementCommand(ElementKind.Rectangle, new BoundingBox(0, 0, 0, 50))));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            add.Handle(new AddElementCommand(ElementKind.Rectangle, LayerId: "layer")));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task Rotate_UsesDocumentCenterPreservesParentAndSupportsUndoRedo()
    {
        var layer = Layer("layer", Rect("a"));
        layer.Attributes["transform"] = "translate(100,50) scale(2,1)";
        var state = State(layer);
        var original = Doc(state).DeepClone();
        var before = SvgGeometry.Bounds(Doc(state), "a")!;
        await new RotateElementsHandler(state).Handle(new RotateElementsCommand(["a"], 90));
        var after = SvgGeometry.Bounds(Doc(state), "a")!;
        Assert.AreEqual(before.Width, after.Height, 0.00001);
        Assert.AreEqual(before.Height, after.Width, 0.00001);
        Assert.AreEqual(before.X + before.Width / 2, after.X + after.Width / 2, 0.00001);
        Assert.AreEqual(before.Y + before.Height / 2, after.Y + after.Height / 2, 0.00001);
        Assert.AreEqual("translate(100,50) scale(2,1)", Doc(state).FindById("layer")!.Attributes["transform"]);
        var rotated = Doc(state).DeepClone();
        await Undo(state);
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        await Redo(state);
        Assert.IsTrue(rotated.ContentEquals(Doc(state)));
    }

    [TestMethod]
    public async Task Rotate_AncestorAndChildAreTransformedOnlyOnce()
    {
        var state = State(Layer("layer", Rect("a")));
        await new RotateElementsHandler(state).Handle(new RotateElementsCommand(["layer", "a"], 90));
        Assert.IsFalse(Doc(state).FindById("a")!.Attributes.ContainsKey("transform"));
        var bounds = SvgGeometry.Bounds(Doc(state), "a")!;
        Assert.AreEqual(30d, bounds.Width, 0.00001);
        Assert.AreEqual(60d, bounds.Height, 0.00001);
    }

    [TestMethod]
    public async Task Rotate_NoOpAndInvalidAngleDoNotCreateHistory()
    {
        var state = State(Rect("a"));
        var rotate = new RotateElementsHandler(state);
        var revision = state.Revision;
        await rotate.Handle(new RotateElementsCommand(["a"], 360));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => rotate.Handle(new RotateElementsCommand(["a"], double.NaN)));
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task Rotate_RefreshesPersistentConnectorGeometry()
    {
        var state = State(Rect("a"), Rect("b", 200));
        var id = await new CreateConnectorHandler(state).Handle(new CreateConnectorCommand(
            new ConnectorDefinition("a", "b", ConnectorAnchor.Right, ConnectorAnchor.Left, ConnectorRoutingMode.Straight)));
        var before = ((SvgPath)Doc(state).FindById(id)!).D;
        await new RotateElementsHandler(state).Handle(new RotateElementsCommand(["a", id], 90));
        var after = ((SvgPath)Doc(state).FindById(id)!).D;
        Assert.AreNotEqual(before, after);
        Assert.IsFalse(Doc(state).FindById(id)!.Attributes.ContainsKey("transform"));
        await Undo(state);
        Assert.AreEqual(before, ((SvgPath)Doc(state).FindById(id)!).D);
    }

    [TestMethod]
    public async Task CreateLayer_GroupsConsecutiveSiblingsWithoutChangingGeometry()
    {
        var state = State(Rect("a"), Rect("b", 100), Rect("c", 200));
        var before = SvgGeometry.Bounds(Doc(state), "a");
        var id = await new CreateLayerHandler(state).Handle(new CreateLayerCommand("  Background  ", ["a", "b"]));
        var layer = (SvgGroup)Doc(state).FindById(id)!;
        Assert.IsTrue(LayerPolicy.IsLayer(layer));
        Assert.AreEqual("Background", LayerPolicy.Name(layer));
        CollectionAssert.AreEqual(new[] { "a", "b" }, layer.Children.Select(e => e.Id).ToArray());
        CollectionAssert.AreEqual(new[] { id, "c" }, Doc(state).Elements.Select(e => e.Id).ToArray());
        Assert.AreEqual(before, SvgGeometry.Bounds(Doc(state), "a"));
        await Undo(state);
        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, Doc(state).Elements.Select(e => e.Id).ToArray());
    }

    [TestMethod]
    public async Task CreateLayer_NoncontiguousOrNestedSelectionIsRejected()
    {
        var state = State(Rect("a"), Rect("b", 100), Layer("layer", Rect("c")));
        var original = Doc(state).DeepClone();
        var create = new CreateLayerHandler(state);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => create.Handle(new CreateLayerCommand("Invalid", ["a", "c"])));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => create.Handle(new CreateLayerCommand("Invalid", ["a", "layer"])));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task HiddenAndLockedLayerMetadata_RoundTripsJsonSvgAndUndo()
    {
        var layer = Layer("layer", Rect("a"));
        layer.Attributes["display"] = "inline";
        var state = State(layer);
        var update = new UpdateLayerHandler(state);
        state.SelectedElementIds = ["a"];
        await update.Handle(new UpdateLayerCommand("layer", Name: "Front", Visible: false, Locked: true));
        Assert.IsEmpty(state.SelectedElementIds);
        var json = StorageJson.Serialize(Doc(state));
        var restored = StorageJson.Deserialize<SvgDocument>(json);
        Assert.IsNotNull(restored);
        var svg = await new ExportSvgHandler().Handle(new ExportSvgCommand(restored));
        var imported = await new ImportSvgHandler().Handle(new ImportSvgCommand(svg));
        var importedLayer = imported.FindById("layer")!;
        Assert.IsTrue(LayerPolicy.IsLayer(importedLayer));
        Assert.IsTrue(LayerPolicy.IsLocked(importedLayer));
        Assert.IsTrue(LayerPolicy.IsHidden(importedLayer));
        Assert.AreEqual("Front", LayerPolicy.Name(importedLayer));
        Assert.IsFalse(LayerPolicy.CanEdit(imported, "a"));

        await update.Handle(new UpdateLayerCommand("layer", Visible: true, Locked: false));
        Assert.AreEqual("inline", Doc(state).FindById("layer")!.Attributes["display"]);
        Assert.IsTrue(LayerPolicy.CanEdit(Doc(state), "a"));
        await Undo(state);
        Assert.IsTrue(LayerPolicy.IsProtected(Doc(state).FindById("layer")!));
    }

    [TestMethod]
    [DataRow("move")]
    [DataRow("resize")]
    [DataRow("delete")]
    [DataRow("foreground")]
    [DataRow("presentation")]
    [DataRow("rotate")]
    [DataRow("reorder")]
    [DataRow("add")]
    [DataRow("copilot")]
    public async Task LockedLayer_RejectsDirectAndIndirectEdits(string operation)
    {
        var layer = Layer("layer", Rect("a"));
        layer.Attributes[LayerPolicy.LockedAttribute] = "true";
        var state = State(new SvgGroup { Id = "parent", Children = [layer] }, Rect("b", 200));
        var original = Doc(state).DeepClone();
        var revision = state.Revision;
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () =>
        {
            switch (operation)
            {
                case "move":
                    await new UpdateMultipleElementsHandler(state).Handle(new UpdateMultipleElementsCommand(["b", "a"], 10, 0));
                    break;
                case "resize":
                    await new ResizeElementHandler(state).Handle(new ResizeElementCommand(["a"], new BoundingBox(10, 20, 60, 30), new BoundingBox(0, 0, 80, 40)));
                    break;
                case "delete":
                    await new DeleteElementHandler(state).Handle(new DeleteElementCommand(["parent"]));
                    break;
                case "foreground":
                    await new UpdateFillColorHandler(state).Handle(new UpdateFillColorCommand(["a"], "blue"));
                    break;
                case "presentation":
                    await new UpdatePresentationHandler(state).Handle(new UpdatePresentationCommand(["a"], PresentationProperty.Opacity, "0.5"));
                    break;
                case "rotate":
                    await new RotateElementsHandler(state).Handle(new RotateElementsCommand(["parent"], 90));
                    break;
                case "reorder":
                    await new ReorderElementsHandler(state).Handle(new ReorderElementsCommand(["parent"], StackDirection.Front));
                    break;
                case "add":
                    _ = await new AddElementHandler(state).Handle(new AddElementCommand(ElementKind.Rectangle, LayerId: "layer"));
                    break;
                case "copilot":
                    _ = await new CopilotCommandApplier(state).ApplyCommandsAsync(
                        [new MoveElementCommand { ElementId = "a", Dx = 10, Dy = 0 }], "Blocked");
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(operation));
            }
        });
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task ProtectedLayer_IsExcludedFromClickFenceAndCopilotContext()
    {
        var layer = Layer("layer", Rect("a"));
        layer.Attributes["display"] = "none";
        var state = State(layer, Rect("b", 200));
        await new SelectElementHandler(state).Handle(new SelectElementCommand("a"));
        Assert.IsEmpty(state.SelectedElementIds);
        await new FenceSelectHandler(state).Handle(new FenceSelectCommand(new BoundingBox(0, 0, 400, 300)));
        CollectionAssert.AreEqual(new[] { "b" }, state.SelectedElementIds.ToArray());
        state.SelectedElementIds = ["a", "b"];
        var context = new EditorContextBuilder(state).Build();
        CollectionAssert.AreEqual(new[] { "b" }, context.Selection.ToArray());
    }

    [TestMethod]
    public async Task UpdateLayer_ProtectedAncestorPreventsChildConfiguration()
    {
        var parent = Layer("parent", Layer("child", Rect("a")));
        parent.Attributes[LayerPolicy.LockedAttribute] = "true";
        var state = State(parent);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new UpdateLayerHandler(state).Handle(new UpdateLayerCommand("child", Visible: false)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow(StackDirection.Forward, "b,a,c,d")]
    [DataRow(StackDirection.Backward, "a,b,c,d")]
    [DataRow(StackDirection.Front, "b,c,d,a")]
    [DataRow(StackDirection.Back, "a,b,c,d")]
    public async Task Reorder_MovesOnlyWithinSiblingList(StackDirection direction, string expected)
    {
        var state = State(Layer("layer", Rect("a"), Rect("b"), Rect("c"), Rect("d")));
        await new ReorderElementsHandler(state).Handle(new ReorderElementsCommand(["a"], direction));
        var layer = (SvgGroup)Doc(state).FindById("layer")!;
        Assert.AreEqual(expected, string.Join(",", layer.Children.Select(e => e.Id)));
        Assert.HasCount(1, Doc(state).Elements);
    }

    [TestMethod]
    public async Task Reorder_PreservesRelativeOrderOfMultipleSelectedElementsAndBarriers()
    {
        var state = State(Rect("a"), Rect("b"), Rect("c"), new SvgComment { Id = "comment", Text = "keep" }, Rect("d"), Rect("e"));
        await new ReorderElementsHandler(state).Handle(new ReorderElementsCommand(["a", "b", "d"], StackDirection.Front));
        Assert.AreEqual("c,a,b,comment,e,d", string.Join(",", Doc(state).Elements.Select(e => e.Id)));
        await Undo(state);
        Assert.AreEqual("a,b,c,comment,d,e", string.Join(",", Doc(state).Elements.Select(e => e.Id)));
    }

    [TestMethod]
    [DataRow(PresentationProperty.StrokeColor, "#123456", "stroke")]
    [DataRow(PresentationProperty.StrokeWidth, "2.5", "stroke-width")]
    [DataRow(PresentationProperty.Opacity, "0.5", "opacity")]
    [DataRow(PresentationProperty.FillOpacity, "0.25", "fill-opacity")]
    [DataRow(PresentationProperty.StrokeOpacity, "0.75", "stroke-opacity")]
    [DataRow(PresentationProperty.FontSize, "24", "font-size")]
    [DataRow(PresentationProperty.FontFamily, "Georgia", "font-family")]
    [DataRow(PresentationProperty.FontWeight, "bold", "font-weight")]
    [DataRow(PresentationProperty.TextAnchor, "end", "text-anchor")]
    public async Task Presentation_UpdatesTypedAttributeAndUndo(PresentationProperty property, string value, string attribute)
    {
        var state = State(new SvgText { Id = "text", Content = "Original" });
        await new UpdatePresentationHandler(state).Handle(new UpdatePresentationCommand(["text"], property, value));
        Assert.AreEqual(value, Doc(state).FindById("text")!.Attributes[attribute]);
        await Undo(state);
        Assert.IsFalse(Doc(state).FindById("text")!.Attributes.ContainsKey(attribute));
    }

    [TestMethod]
    [DataRow(PresentationProperty.Opacity, "1.1")]
    [DataRow(PresentationProperty.StrokeWidth, "-2")]
    [DataRow(PresentationProperty.FontSize, "NaN")]
    [DataRow(PresentationProperty.StrokeColor, "url(https://invalid.example)")]
    [DataRow(PresentationProperty.FontFamily, "url(invalid)")]
    public async Task Presentation_InvalidValueDoesNotChangeDocument(PresentationProperty property, string value)
    {
        var state = State(new SvgText { Id = "text", Content = "Original" });
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            new UpdatePresentationHandler(state).Handle(new UpdatePresentationCommand(["text"], property, value)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task Presentation_RejectsMixedTextSelectionAndInlineOverride()
    {
        var text = new SvgText { Id = "text", Content = "Original", Attributes = new() { ["style"] = "font-size: 30px" } };
        var state = State(Rect("a"), text);
        var handler = new UpdatePresentationHandler(state);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            handler.Handle(new UpdatePresentationCommand(["text", "a"], PresentationProperty.TextContent, "New")));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            handler.Handle(new UpdatePresentationCommand(["text"], PresentationProperty.FontSize, "24")));
        Assert.AreEqual("Original", ((SvgText)Doc(state).FindById("text")!).Content);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task Presentation_TextIsEscapedAndRoundTrips()
    {
        var state = State(new SvgText { Id = "text", Content = "Original" });
        const string content = "<b>Text & more</b>";
        await new UpdatePresentationHandler(state).Handle(new UpdatePresentationCommand(["text"], PresentationProperty.TextContent, content));
        var svg = await new ExportSvgHandler().Handle(new ExportSvgCommand(Doc(state)));
        Assert.Contains("&lt;b&gt;", svg);
        var document = await new ImportSvgHandler().Handle(new ImportSvgCommand(svg));
        Assert.AreEqual(content, ((SvgText)document.FindById("text")!).Content);
    }
}
