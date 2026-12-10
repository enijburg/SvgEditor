using System.Xml.Linq;
using SvgEditor.Api.Contracts;
using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Connectors.CreateConnector;
using SvgEditor.Web.Features.Copilot.Services;
using SvgEditor.Web.Features.History.UndoRedo;

namespace SvgEditor.Web.Tests.Features.Copilot.Services;

[TestClass]
public sealed class CopilotApplicationBoundaryTests
{
    private static SvgRect Rect(string id, double x = 30) =>
        new() { Id = id, X = x, Y = 40, Width = 60, Height = 40 };

    private static EditorState State(params SvgElement[] elements) => new()
    {
        Document = new SvgDocument { Width = 400, Height = 300, ViewBox = "0 0 400 300", Elements = [.. elements] }
    };

    private static SvgDocument Doc(EditorState state) => state.Document!;

    [TestMethod]
    [DataRow("left", 0d, 40d)]
    [DataRow("right", 340d, 40d)]
    [DataRow("center", 170d, 40d)]
    [DataRow("middle", 30d, 130d)]
    [DataRow("top", 30d, 0d)]
    [DataRow("bottom", 30d, 260d)]
    public async Task Alignment_PreviewApplyAndUndoUseCanvasGeometry(string alignment, double x, double y)
    {
        var state = State(Rect("a"));
        state.SelectedElementIds = ["a"];
        var original = Doc(state).DeepClone();
        var context = new EditorContextBuilder(state).Build();
        var revision = state.Revision;
        var applier = new CopilotCommandApplier(state);
        SvgCommand[] commands = [new AlignSelectionCommand { Alignment = alignment }];

        Assert.IsTrue(applier.PreviewCommands(commands, context));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);

        Assert.IsTrue(await applier.ApplyCommandsAsync(commands, "Align", context));
        Assert.AreEqual(new BoundingBox(x, y, 60, 40), SvgGeometry.Bounds(Doc(state), "a"));
        Assert.AreEqual(revision + 1, state.Revision);
        Assert.AreEqual(1, state.History.UndoCount);

        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        Assert.IsTrue(original.ContentEquals(Doc(state)));
    }

    [TestMethod]
    public async Task Alignment_NestedElementUsesDocumentSpaceAndPreservesParent()
    {
        var group = new SvgGroup
        {
            Id = "group",
            Attributes = new() { ["transform"] = "translate(100,50) scale(2)" },
            Children = [Rect("a")]
        };
        var state = State(group);
        state.SelectedElementIds = ["a"];
        var applier = new CopilotCommandApplier(state);
        Assert.IsTrue(await applier.ApplyCommandsAsync([new AlignSelectionCommand { Alignment = "right" }],
            "Align right", new EditorContextBuilder(state).Build()));
        Assert.AreEqual(new BoundingBox(280, 130, 120, 80), SvgGeometry.Bounds(Doc(state), "a"));
        Assert.AreEqual("translate(100,50) scale(2)", Doc(state).FindById("group")!.Attributes["transform"]);
    }

    [TestMethod]
    public async Task Alignment_DerivedConnectorFollowsEndpointRatherThanIndependentAlignment()
    {
        var state = State(Rect("a"), Rect("b", 200));
        var id = await new CreateConnectorHandler(state).Handle(new CreateConnectorCommand(
            new ConnectorDefinition("a", "b", ConnectorAnchor.Right, ConnectorAnchor.Left, ConnectorRoutingMode.Straight)));
        var before = ((SvgPath)Doc(state).FindById(id)!).D;
        state.SelectedElementIds = ["a", id];
        var applier = new CopilotCommandApplier(state);
        Assert.IsTrue(await applier.ApplyCommandsAsync([new AlignSelectionCommand { Alignment = "left" }], "Align"));
        Assert.AreEqual(new BoundingBox(0, 40, 60, 40), SvgGeometry.Bounds(Doc(state), "a"));
        Assert.AreNotEqual(before, ((SvgPath)Doc(state).FindById(id)!).D);
        Assert.AreEqual("M 60 60 L 200 60", ((SvgPath)Doc(state).FindById(id)!).D);
        Assert.IsFalse(Doc(state).FindById(id)!.Attributes.ContainsKey("transform"));
    }

    [TestMethod]
    public async Task MoveSelectionAndFill_AreOneApprovedTransaction()
    {
        var state = State(Rect("a"), Rect("b", 200));
        state.SelectedElementIds = ["a", "b"];
        var context = new EditorContextBuilder(state).Build();
        var original = Doc(state).DeepClone();
        SvgCommand[] commands =
        [
            new MoveSelectionCommand { Dx = 15, Dy = -5 },
            new SetFillCommand { ElementId = "b", Fill = "#123456" }
        ];
        var applier = new CopilotCommandApplier(state);
        Assert.IsTrue(applier.PreviewCommands(commands, context));
        Assert.IsTrue(await applier.ApplyCommandsAsync(commands, "Move and color", context));
        Assert.AreEqual(new BoundingBox(45, 35, 60, 40), SvgGeometry.Bounds(Doc(state), "a"));
        Assert.AreEqual(new BoundingBox(215, 35, 60, 40), SvgGeometry.Bounds(Doc(state), "b"));
        Assert.AreEqual("#123456", Doc(state).FindById("b")!.Attributes["fill"]);
        Assert.AreEqual(1, state.History.UndoCount);

        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        Assert.IsTrue(original.ContentEquals(Doc(state)));
    }

    [TestMethod]
    [DataRow("empty-selection")]
    [DataRow("unbounded-element")]
    [DataRow("missing-selection")]
    public async Task Alignment_InvalidSelectionRollsBackEarlierCommands(string scenario)
    {
        var state = State(Rect("a"), new SvgUnknown("defs") { Id = "opaque" });
        state.SelectedElementIds = scenario switch
        {
            "empty-selection" => [],
            "unbounded-element" => ["opaque"],
            "missing-selection" => ["missing"],
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        var original = Doc(state).DeepClone();
        var revision = state.Revision;
        var applier = new CopilotCommandApplier(state);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => applier.ApplyCommandsAsync(
            [new SetFillCommand { ElementId = "a", Fill = "#123456" }, new AlignSelectionCommand { Alignment = "left" }],
            "Invalid selection"));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task InvalidAlignment_RollsBackEvenForInternalCallerWithoutPlan()
    {
        var state = State(Rect("a"));
        state.SelectedElementIds = ["a"];
        var original = Doc(state).DeepClone();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => new CopilotCommandApplier(state).ApplyCommandsAsync(
            [new SetFillCommand { ElementId = "a", Fill = "#123456" }, new AlignSelectionCommand { Alignment = "diagonal" }],
            "Invalid alignment"));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task NoSelection_MoveSelectionIsRejected()
    {
        var state = State(Rect("a"));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => new CopilotCommandApplier(state).ApplyCommandsAsync(
            [new MoveSelectionCommand { Dx = 5, Dy = 0 }], "Move"));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public void EmptyDocumentContext_ContainsNoGeometryAndCannotBeCurrent()
    {
        var state = new EditorState { SelectedElementIds = ["stale"] };
        var builder = new EditorContextBuilder(state);
        var context = builder.Build();
        Assert.AreEqual(state.DocumentId, context.DocumentId);
        Assert.AreEqual(builder.CurrentVersion, context.DocumentVersion);
        Assert.AreEqual(0d, context.Canvas.Width);
        Assert.AreEqual(0d, context.Canvas.Height);
        Assert.IsEmpty(context.Selection);
        Assert.IsEmpty(context.Elements);
        Assert.IsFalse(builder.IsCurrent(context));
    }

    [TestMethod]
    [DataRow(100d, 100d, 10d, 10d, 45d)]
    [DataRow(100d, 10d, 10d, 100d, -45d)]
    public async Task LegacyLabel_RebindFromManagedConnectorPreservesUprightBaseline(
        double x1, double y1, double x2, double y2, double angle)
    {
        var route = new SvgPath { Id = "route" };
        ConnectorMetadata.WriteConnector(route, new ConnectorDefinition("a", "b"));
        var label = new SvgText { Id = "label", Content = "Connection" };
        ConnectorMetadata.WriteLabel(label, new ConnectorLabelBinding("route"));
        var line = new SvgLine { Id = "line", X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };
        var state = State(Rect("a"), Rect("b", 200), route, label, line);
        var original = Doc(state).DeepClone();

        Assert.IsTrue(await new CopilotCommandApplier(state).ApplyCommandsAsync(
            [new PlaceTextOnLineCommand { LineElementId = "line", TextElementId = "label" }], "Rebind"));

        var actual = (SvgText)Doc(state).FindById("label")!;
        Assert.IsFalse(ConnectorMetadata.IsManagedLabel(actual));
        Assert.AreEqual("line", actual.LinkedLineId);
        Assert.AreEqual("Connection", actual.Content);
        var matrix = SvgMatrix.Parse(actual.Attributes["transform"]);
        var actualAngle = Math.Atan2(matrix.B, matrix.A) * 180 / Math.PI;
        Assert.AreEqual(angle, actualAngle, 1e-8);
        var path = SvgPathGeometry.Parse(actual.Attributes["path"]);
        Assert.AreEqual(new SvgPoint(x1, y1), path.Start);
        Assert.AreEqual(new SvgPoint(x2, y2), path.End);

        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        Assert.IsTrue(original.ContentEquals(Doc(state)));
    }

    [TestMethod]
    [DataRow("wrong-type")]
    [DataRow("empty-path")]
    [DataRow("invalid-path")]
    [DataRow("singular-parent")]
    public async Task Label_InvalidGeometryRollsBackEarlierCommands(string scenario)
    {
        var label = new SvgText { Id = "label", X = 10, Y = 20, Content = "Original" };
        SvgElement target = scenario == "wrong-type" ? Rect("label") : label;
        if (scenario == "singular-parent")
            target = new SvgGroup { Attributes = new() { ["transform"] = "scale(0)" }, Children = [label] };
        var line = new SvgPath { Id = "line", D = scenario switch
        {
            "empty-path" => "",
            "invalid-path" => "M 0 0 L 10",
            _ => "M 0 0 L 10 10"
        }};
        var state = State(Rect("a"), line, target);
        var original = Doc(state).DeepClone();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => new CopilotCommandApplier(state).ApplyCommandsAsync(
            [new SetFillCommand { ElementId = "a", Fill = "#123456" },
                new PlaceTextOnLineCommand { LineElementId = "line", TextElementId = "label" }], "Invalid label"));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    [DataRow(-1d)]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    public async Task Stroke_InvalidWidthCannotPartiallyApply(double width)
    {
        var state = State(Rect("a"));
        var original = Doc(state).DeepClone();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => new CopilotCommandApplier(state).ApplyCommandsAsync(
            [new SetFillCommand { ElementId = "a", Fill = "red" },
                new SetStrokeCommand { ElementId = "a", Stroke = "blue", Width = width }], "Invalid stroke"));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task Stroke_NestedDefinitionsCloneSharedMarkersAndPreserveUnrelatedContent()
    {
        var definitions = new SvgUnknown("defs")
        {
            Id = "defs",
            InnerXml = """
                <marker id="shared"><path fill="red" stroke="red" d="M 0 0 L 1 1"/></marker>
                <marker id="local"><path fill="red" d="M 0 0 L 1 1"/></marker>
                <marker id="unused"><path fill="green" d="M 0 0 L 1 1"/></marker>
                <marker><path fill="yellow" d="M 0 0 L 1 1"/></marker>
                <linearGradient id="gradient"><stop offset="0" stop-color="red"/></linearGradient>
                """
        };
        var selected = new SvgLine
        {
            Id = "selected",
            Attributes = new()
            {
                ["marker-start"] = "url(#shared)",
                ["marker-mid"] = "url(#local)",
                ["marker-end"] = "url(https://example.invalid/marker.svg#arrow)"
            },
            X1 = 0, Y1 = 0, X2 = 20, Y2 = 20
        };
        var unselected = new SvgLine
        {
            Id = "unselected",
            Attributes = new() { ["marker-end"] = "url(#shared)", ["marker-start"] = "none" },
            X1 = 50, Y1 = 50, X2 = 80, Y2 = 80
        };
        var state = State(selected, new SvgGroup { Children = [definitions, unselected] });
        var original = Doc(state).DeepClone();
        Assert.IsTrue(await new CopilotCommandApplier(state).ApplyCommandsAsync(
            [new SetStrokeCommand { ElementId = "selected", Stroke = "blue", Width = 3 }], "Change stroke"));

        var actual = Doc(state).FindById("selected")!;
        var clonedId = actual.Attributes["marker-start"][5..^1];
        Assert.AreNotEqual("shared", clonedId);
        Assert.AreEqual("url(#local)", actual.Attributes["marker-mid"]);
        Assert.AreEqual("url(https://example.invalid/marker.svg#arrow)", actual.Attributes["marker-end"]);
        Assert.AreEqual("url(#shared)", Doc(state).FindById("unselected")!.Attributes["marker-end"]);

        var inner = ((SvgUnknown)Doc(state).FindById("defs")!).InnerXml;
        var xml = XElement.Parse("<svg xmlns=\"http://www.w3.org/2000/svg\">" + inner + "</svg>");
        XElement Marker(string id) => xml.Elements().Single(e => (string?)e.Attribute("id") == id);
        Assert.AreEqual("red", (string?)Marker("shared").Elements().Single().Attribute("fill"));
        Assert.AreEqual("red", (string?)Marker("shared").Elements().Single().Attribute("stroke"));
        Assert.AreEqual("blue", (string?)Marker(clonedId).Elements().Single().Attribute("fill"));
        Assert.AreEqual("blue", (string?)Marker(clonedId).Elements().Single().Attribute("stroke"));
        Assert.AreEqual("blue", (string?)Marker("local").Elements().Single().Attribute("fill"));
        Assert.AreEqual("green", (string?)Marker("unused").Elements().Single().Attribute("fill"));
        Assert.AreEqual("red", (string?)Marker("gradient").Elements().Single().Attribute("stop-color"));

        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        Assert.IsTrue(original.ContentEquals(Doc(state)));
    }

    [TestMethod]
    public async Task Stroke_InlineWidthOverrideRejectsWholeChange()
    {
        var rect = Rect("a");
        rect.Attributes["style"] = "stroke-width: 4";
        var state = State(rect);
        var original = Doc(state).DeepClone();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => new CopilotCommandApplier(state).ApplyCommandsAsync(
            [new SetStrokeCommand { ElementId = "a", Stroke = "blue", Width = 3 }], "Change stroke"));
        Assert.IsTrue(original.ContentEquals(Doc(state)));
        Assert.IsFalse(state.History.CanUndo);
    }
}
