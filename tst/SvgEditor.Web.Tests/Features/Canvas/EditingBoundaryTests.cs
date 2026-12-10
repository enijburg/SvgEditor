using SvgEditor.Core.Connectors;
using SvgEditor.Core.Layers;
using SvgEditor.Web.Features.Canvas.AddElement;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.ReorderElements;
using SvgEditor.Web.Features.Canvas.ResizeElement;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Features.Connectors.BindConnectorLabel;
using SvgEditor.Web.Features.Connectors.CreateConnector;
using SvgEditor.Web.Features.Connectors.DetachConnectorLabel;
using SvgEditor.Web.Features.Connectors.UpdateConnector;
using SvgEditor.Web.Features.Layers.CreateLayer;
using SvgEditor.Web.Features.Layers.UpdateLayer;
using SvgEditor.Web.Features.IO.ImportSvg;

namespace SvgEditor.Web.Tests.Features.Canvas;

[TestClass]
public sealed class EditingBoundaryTests
{
    private static SvgRect Rect(string id, double x = 10) =>
        new() { Id = id, X = x, Y = 20, Width = 40, Height = 30 };

    private static EditorState State(params SvgElement[] elements) => new()
    {
        Document = new SvgDocument { Width = 400, Height = 300, ViewBox = "0 0 400 300", Elements = [.. elements] }
    };

    private static SvgDocument Doc(EditorState state) => state.Document!;

    private static SvgGroup Layer(string id) => new()
    {
        Id = id,
        Attributes = new() { [LayerPolicy.LayerAttribute] = "1", [LayerPolicy.NameAttribute] = "Layer" }
    };

    [TestMethod]
    public void NoDocument_CannotStartOrCommitGestureAndHistoryIsNoOp()
    {
        var state = new EditorState();
        var revision = state.Revision;
        Assert.ThrowsExactly<InvalidOperationException>(() => state.BeginGesture());
        Assert.ThrowsExactly<InvalidOperationException>(() => state.Commit("Invalid", doc => doc));
        state.RestoreHistory(state.History, redo: false);
        state.RestoreHistory(state.History, redo: true);
        Assert.AreEqual(revision, state.Revision);
        Assert.IsNull(state.Document);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task EndingStaleGesture_DoesNotTerminateCurrentGesture()
    {
        var state = State(Rect("a"));
        var oldGesture = state.BeginGesture();
        var current = state.BeginGesture();
        state.EndGesture(oldGesture);
        Assert.IsTrue(state.IsGestureCurrent(current));
        Assert.IsFalse(state.IsGestureCurrent(oldGesture));
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("a", 5, 0, oldGesture));
        Assert.AreEqual(10d, ((SvgRect)Doc(state).FindById("a")!).X);
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("a", 5, 0, current));
        Assert.AreEqual(15d, ((SvgRect)Doc(state).FindById("a")!).X);
        Assert.AreEqual(1, state.History.UndoCount);
    }

    [TestMethod]
    [DataRow(double.NaN, 0d)]
    [DataRow(0d, double.PositiveInfinity)]
    public async Task Move_NonfiniteOffsetsDoNotCommit(double dx, double dy)
    {
        var state = State(Rect("a"));
        var original = Doc(state).DeepClone();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            new UpdateElementHandler(state).Handle(new UpdateElementCommand("a", dx, dy)));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow(-1d)]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    public async Task CreateConnector_InvalidWidthLeavesDocumentUnchanged(double width)
    {
        var state = State(Rect("a"), Rect("b", 200));
        var original = Doc(state).DeepClone();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => new CreateConnectorHandler(state).Handle(
            new CreateConnectorCommand(new ConnectorDefinition("a", "b"), StrokeWidth: width)));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow("bind")]
    [DataRow("detach")]
    [DataRow("update")]
    [DataRow("bind-unmanaged")]
    public async Task ConnectorCommands_RejectWrongElementKind(string operation)
    {
        var managed = new SvgPath { Id = "managed" };
        ConnectorMetadata.WriteConnector(managed, new ConnectorDefinition("a", "b"));
        var state = State(Rect("a"), Rect("b", 200), managed,
            new SvgPath { Id = "ordinary", D = "M 0 0 L 10 10" },
            new SvgText { Id = "label", Content = "Label" });
        var original = Doc(state).DeepClone();

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () =>
        {
            switch (operation)
            {
                case "bind":
                    await new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("a", new ConnectorLabelBinding("managed")));
                    break;
                case "detach":
                    await new DetachConnectorLabelHandler(state).Handle(new DetachConnectorLabelCommand("a"));
                    break;
                case "update":
                    await new UpdateConnectorHandler(state).Handle(new UpdateConnectorCommand("ordinary", new ConnectorDefinition("a", "b")));
                    break;
                case "bind-unmanaged":
                    await new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("label", new ConnectorLabelBinding("ordinary")));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }
        });
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task Resize_InvalidLinkedLabelParentRollsBackLineGeometry()
    {
        var line = new SvgLine { Id = "line", X1 = 0, Y1 = 0, X2 = 100, Y2 = 100 };
        var label = new SvgText
        {
            Id = "label",
            Attributes = new() { ["data-line-id"] = "line", ["path"] = "M 0 0 L 100 100" },
            Content = "Label"
        };
        var state = State(line, new SvgGroup
        {
            Attributes = new() { ["transform"] = "scale(0)" },
            Children = [label]
        });
        var original = Doc(state).DeepClone();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => new ResizeElementHandler(state).Handle(
            new ResizeElementCommand(["line", "label"], new BoundingBox(0, 0, 100, 100), new BoundingBox(0, 0, 200, 200))));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task LayerVisibility_NoPreviousDisplayCanHideAndShowIdempotently()
    {
        var state = State(Layer("layer"));
        var original = Doc(state).DeepClone();
        var handler = new UpdateLayerHandler(state);
        await handler.Handle(new UpdateLayerCommand("layer", Visible: false));
        Assert.IsTrue(LayerPolicy.IsHidden(Doc(state).FindById("layer")!));
        var hiddenRevision = state.Revision;
        await handler.Handle(new UpdateLayerCommand("layer", Visible: false));
        Assert.AreEqual(hiddenRevision, state.Revision);
        await handler.Handle(new UpdateLayerCommand("layer", Visible: true));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.AreEqual(2, state.History.UndoCount);
        var shownRevision = state.Revision;
        await handler.Handle(new UpdateLayerCommand("layer", Visible: true));
        Assert.AreEqual(shownRevision, state.Revision);
    }

    [TestMethod]
    public async Task LayerVisibility_ImportedCssRejectsCombinedRenameAndHide()
    {
        var layer = Layer("layer");
        layer.Attributes["style"] = "display: inline";
        var state = State(layer);
        var original = Doc(state).DeepClone();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new UpdateLayerHandler(state).Handle(new UpdateLayerCommand("layer", Name: "Other", Visible: false)));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task LayerCreation_RejectsLongNameAndNoneditableSource()
    {
        var state = State(new SvgUnknown("defs") { Id = "defs" }, Layer("layer"));
        var original = Doc(state).DeepClone();
        var handler = new CreateLayerHandler(state);
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            handler.Handle(new CreateLayerCommand(new string('x', 81))));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            handler.Handle(new CreateLayerCommand("Invalid", ["defs"])));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            handler.Handle(new CreateLayerCommand("Invalid", ["layer"])));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task AddElement_CannotInsertIntoOrdinaryShapeOrGroup()
    {
        var state = State(Rect("a"), new SvgGroup { Id = "group" });
        var original = Doc(state).DeepClone();
        var handler = new AddElementHandler(state);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            handler.Handle(new AddElementCommand(ElementKind.Circle, LayerId: "a")));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            handler.Handle(new AddElementCommand(ElementKind.Circle, LayerId: "group")));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" ")]
    public async Task AddText_EmptyContentDoesNotCreateShape(string text)
    {
        var state = State();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            new AddElementHandler(state).Handle(new AddElementCommand(ElementKind.Text, Text: text)));
        Assert.IsEmpty(Doc(state).Elements);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task Reorder_BackwardMovesSelectedRunWithoutReversingIt()
    {
        var state = State(Rect("a"), Rect("b"), Rect("c"), Rect("d"));
        var handler = new ReorderElementsHandler(state);
        await handler.Handle(new ReorderElementsCommand(["b", "c"], StackDirection.Backward));
        CollectionAssert.AreEqual(new[] { "b", "c", "a", "d" }, Doc(state).Elements.Select(e => e.Id).ToArray());
        var revision = state.Revision;
        await handler.Handle(new ReorderElementsCommand(["b", "c"], StackDirection.Backward));
        Assert.AreEqual(revision, state.Revision);
    }

    [TestMethod]
    public async Task Reorder_InvalidDirectionAndOpaqueElementAreRejected()
    {
        var state = State(Rect("a"), new SvgUnknown("defs") { Id = "defs" });
        var original = Doc(state).DeepClone();
        var handler = new ReorderElementsHandler(state);
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            handler.Handle(new ReorderElementsCommand(["a"], (StackDirection)99)));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            handler.Handle(new ReorderElementsCommand(["defs"], StackDirection.Front)));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow("<?xml-stylesheet type=\"text/css\" href=\"external.css\"?><svg/>")]
    [DataRow("<svg>unstructured text</svg>")]
    [DataRow("<svg><g><?instruction data?></g></svg>")]
    [DataRow("<svg xmlns=\"urn:not-svg\"/>")]
    public async Task Import_UnsupportedRootOrContainerContentIsRejected(string svg)
    {
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new ImportSvgHandler().Handle(new ImportSvgCommand(svg)));
    }

    [TestMethod]
    [DataRow("NaN", "-10")]
    [DataRow("Infinity", "20%")]
    public async Task Import_InvalidNumericDimensionsPreserveSourceWithoutInventingGeometry(string width, string height)
    {
        var doc = await new ImportSvgHandler().Handle(new ImportSvgCommand($"<svg width=\"{width}\" height=\"{height}\"/>"));
        Assert.AreEqual(0d, doc.Width);
        Assert.AreEqual(0d, doc.Height);
        Assert.AreEqual(width, doc.Attributes["width"]);
        Assert.AreEqual(height, doc.Attributes["height"]);
    }

    [TestMethod]
    public async Task Import_StructuredShapeRemainsOpaqueRatherThanDroppingChildren()
    {
        var doc = await new ImportSvgHandler().Handle(new ImportSvgCommand(
            """<svg xmlns="http://www.w3.org/2000/svg"><rect width="20" height="10"><title>Keep</title></rect><text><![CDATA[A & B]]></text></svg>"""));
        Assert.HasCount(2, doc.Elements);
        Assert.IsInstanceOfType<SvgUnknown>(doc.Elements[0]);
        Assert.IsInstanceOfType<SvgUnknown>(doc.Elements[1]);
        Assert.Contains("Keep", ((SvgUnknown)doc.Elements[0]).InnerXml);
        Assert.Contains("CDATA", ((SvgUnknown)doc.Elements[1]).InnerXml);
    }
}
