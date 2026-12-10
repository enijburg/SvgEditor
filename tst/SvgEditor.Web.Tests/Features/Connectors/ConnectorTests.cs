using SvgEditor.Api.Contracts;
using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.DeleteElement;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.ResizeElement;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Features.Connectors.BindConnectorLabel;
using SvgEditor.Web.Features.Connectors.CreateConnector;
using SvgEditor.Web.Features.Connectors.DetachConnectorLabel;
using SvgEditor.Web.Features.Connectors.UpdateConnector;
using SvgEditor.Web.Features.Copilot.Services;
using SvgEditor.Web.Features.History.UndoRedo;
using SvgEditor.Web.Features.IO.ExportSvg;
using SvgEditor.Web.Features.IO.ImportSvg;
using SvgEditor.Web.Shared.Storage;

namespace SvgEditor.Web.Tests.Features.Connectors;

[TestClass]
public sealed class ConnectorTests
{
    private static EditorState NewState() => new()
    {
        Document = new SvgDocument
        {
            Width = 800, Height = 600,
            Elements =
            [
                new SvgRect { Id = "a", X = 10, Y = 20, Width = 40, Height = 20 },
                new SvgRect { Id = "b", X = 150, Y = 20, Width = 40, Height = 20 },
                new SvgText { Id = "label", X = 0, Y = 0, Content = "Connection" }
            ]
        }
    };

    private static ConnectorDefinition Straight => new("a", "b", ConnectorAnchor.Right,
        ConnectorAnchor.Left, ConnectorRoutingMode.Straight);

    private static Task<string> Create(EditorState state) =>
        new CreateConnectorHandler(state).Handle(new CreateConnectorCommand(Straight, "#123456", 3, "8 4"));

    private static SvgPath Path(EditorState state, string id) => (SvgPath)state.Document!.FindById(id)!;
    private static SvgText Label(EditorState state) => (SvgText)state.Document!.FindById("label")!;

    [TestMethod]
    public void Router_StraightAnchorsAndUprightLabel()
    {
        var route = ConnectorRouter.Route(new BoundingBox(150, 20, 40, 20),
            new BoundingBox(10, 20, 40, 20), ConnectorAnchor.Left, ConnectorAnchor.Right, ConnectorRoutingMode.Straight);
        Assert.AreEqual("M 150 30 L 50 30", route.ToPathData());
        var pose = route.LabelPose(0.25, -8);
        Assert.AreEqual(125, pose.Position.X, 1e-8);
        Assert.AreEqual(22, pose.Position.Y, 1e-8);
        Assert.AreEqual(0, pose.AngleDegrees, 1e-8);
    }

    [TestMethod]
    public void Router_CurvedLabelUsesLocalTangent()
    {
        var route = ConnectorRouter.Route(new BoundingBox(0, 0, 10, 10),
            new BoundingBox(110, 0, 10, 10), ConnectorAnchor.Right, ConnectorAnchor.Left);
        var pose = route.LabelPose(0.25, 0);
        Assert.AreEqual(35, pose.Position.X, 1e-8);
        Assert.AreEqual(16.25, pose.Position.Y, 1e-8);
        Assert.AreEqual(Math.Atan2(30, 100) * 180 / Math.PI, pose.AngleDegrees, 1e-8);
    }

    [TestMethod]
    public async Task CreateAndMoveEndpoint_PreserveIdentityAndStyle()
    {
        var state = NewState();
        var id = await Create(state);
        var route = Path(state, id);
        Assert.AreEqual(Straight, ConnectorMetadata.ReadConnector(route));
        Assert.AreEqual("M 50 30 L 150 30", route.D);
        var marker = route.Attributes["marker-end"];
        var revision = state.Revision;
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("b", 50, 20));

        route = Path(state, id);
        Assert.AreEqual("M 50 30 L 200 50", route.D);
        Assert.AreEqual(marker, route.Attributes["marker-end"]);
        Assert.AreEqual("#123456", route.Attributes["stroke"]);
        Assert.AreEqual("3", route.Attributes["stroke-width"]);
        Assert.AreEqual("8 4", route.Attributes["stroke-dasharray"]);
        Assert.AreEqual(revision + 1, state.Revision);
        Assert.AreEqual(2, state.History.UndoCount);
    }

    [TestMethod]
    public async Task ResizeEndpoint_UpdatesRouteAndLabelWithoutSelectingThem()
    {
        var state = NewState();
        var id = await Create(state);
        await new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("label", new ConnectorLabelBinding(id)));
        Assert.AreEqual(100, Label(state).X);
        Assert.AreEqual(22, Label(state).Y);
        await new ResizeElementHandler(state).Handle(new ResizeElementCommand(["a"],
            new BoundingBox(10, 20, 40, 20), new BoundingBox(10, 20, 80, 20)));

        Assert.AreEqual("M 90 30 L 150 30", Path(state, id).D);
        Assert.AreEqual(120, Label(state).X);
        Assert.AreEqual(22, Label(state).Y);
        Assert.AreEqual("middle", Label(state).Attributes["text-anchor"]);
        Assert.AreEqual("Connection", Label(state).Content);
        Assert.IsFalse(Label(state).Attributes.ContainsKey("path"));
    }

    [TestMethod]
    public async Task MoveSelectionContainingDerivedGeometry_UsesEndpointMovementOnly()
    {
        var state = NewState();
        var id = await Create(state);
        await new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("label", new ConnectorLabelBinding(id)));
        await new UpdateMultipleElementsHandler(state).Handle(new UpdateMultipleElementsCommand(["a", "b", id, "label"], 10, 20));
        Assert.AreEqual("M 60 50 L 160 50", Path(state, id).D);
        Assert.AreEqual(110, Label(state).X);
        Assert.AreEqual(42, Label(state).Y);
        var revision = state.Revision;
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand(id, 50, 0));
        Assert.AreEqual(revision, state.Revision);
    }

    [TestMethod]
    public async Task NestedEndpointAndLabel_ResolveDocumentCoordinates()
    {
        var state = new EditorState
        {
            Document = new SvgDocument
            {
                Elements =
                [
                    new SvgGroup { Id = "group", Attributes = new() { ["transform"] = "translate(100 50) scale(2)" },
                        Children = [new SvgRect { Id = "a", X = 0, Y = 0, Width = 20, Height = 10 }] },
                    new SvgRect { Id = "b", X = 240, Y = 50, Width = 40, Height = 20 },
                    new SvgGroup { Id = "labels", Attributes = new() { ["transform"] = "translate(30 20) scale(2 3)" },
                        Children = [new SvgText { Id = "label", Content = "Nested" }] }
                ]
            }
        };
        var id = await Create(state);
        await new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("label", new ConnectorLabelBinding(id)));
        Assert.AreEqual("M 140 60 L 240 60", Path(state, id).D);
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("group", 20, 0));
        Assert.AreEqual("M 160 60 L 240 60", Path(state, id).D);
        var text = Label(state);
        Assert.IsTrue(SvgGeometry.TryParentTransform(state.Document!, text.Id, out var parent));
        var world = parent * SvgMatrix.Parse(text.Attributes["transform"]);
        var anchor = world.Apply(new SvgPoint(text.X, text.Y));
        Assert.AreEqual(200, anchor.X, 1e-8);
        Assert.AreEqual(52, anchor.Y, 1e-8);
        Assert.AreEqual(1, world.A, 1e-8);
        Assert.AreEqual(1, world.D, 1e-8);
    }

    [TestMethod]
    public async Task EndpointDeletion_CascadesConnectorAndDetachesLabel_UndoRestoresRelationship()
    {
        var state = NewState();
        var id = await Create(state);
        var binding = new ConnectorLabelBinding(id);
        await new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("label", binding));
        await new DeleteElementHandler(state).Handle(new DeleteElementCommand(["a"]));
        Assert.IsNull(state.Document!.FindById(id));
        Assert.IsNull(ConnectorMetadata.ReadLabel(Label(state)));
        Assert.AreEqual(100, Label(state).X);
        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        Assert.AreEqual(Straight, ConnectorMetadata.ReadConnector(Path(state, id)));
        Assert.AreEqual(binding, ConnectorMetadata.ReadLabel(Label(state)));
        await new RedoHandler(state, state.History).Handle(new RedoCommand());
        Assert.IsNull(state.Document!.FindById(id));
        Assert.IsNull(ConnectorMetadata.ReadLabel(Label(state)));
    }

    [TestMethod]
    public async Task ConnectorDeletion_DetachesLabelsAndRetainsEndpoints()
    {
        var state = NewState();
        var id = await Create(state);
        await new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("label", new ConnectorLabelBinding(id)));
        await new DeleteElementHandler(state).Handle(new DeleteElementCommand([id]));
        Assert.IsNotNull(state.Document!.FindById("a"));
        Assert.IsNotNull(state.Document!.FindById("b"));
        Assert.IsNull(ConnectorMetadata.ReadLabel(Label(state)));
    }

    [TestMethod]
    public async Task UpdateDefinition_ReanchorsAndChangesRouting()
    {
        var state = NewState();
        var id = await Create(state);
        var changed = Straight with { SourceAnchor = ConnectorAnchor.Center, Routing = ConnectorRoutingMode.Curved };
        await new UpdateConnectorHandler(state).Handle(new UpdateConnectorCommand(id, changed));
        Assert.AreEqual(changed, ConnectorMetadata.ReadConnector(Path(state, id)));
        Assert.Contains("M 30 30 Q ", Path(state, id).D, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task DetachLabel_PermitsIndependentMovement()
    {
        var state = NewState();
        var id = await Create(state);
        await new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("label", new ConnectorLabelBinding(id, 0.25, 0)));
        Assert.AreEqual(75, Label(state).X);
        await new DetachConnectorLabelHandler(state).Handle(new DetachConnectorLabelCommand("label"));
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("label", 10, 5));
        Assert.IsNull(ConnectorMetadata.ReadLabel(Label(state)));
        Assert.IsTrue(SvgGeometry.TryTextAnchor(Label(state), SvgMatrix.Identity, out var anchor));
        Assert.AreEqual(85, anchor.X, 1e-8);
        Assert.AreEqual(35, anchor.Y, 1e-8);
    }

    [TestMethod]
    [DataRow("missing")]
    [DataRow("a")]
    public async Task InvalidEndpoint_RollsBackEntireCreation(string target)
    {
        var state = NewState();
        var revision = state.Revision;
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new CreateConnectorHandler(state).Handle(new CreateConnectorCommand(Straight with { TargetElementId = target })));
        Assert.AreEqual(revision, state.Revision);
        Assert.HasCount(3, state.Document!.Elements);
        Assert.IsFalse(state.History.CanUndo);
    }

    [TestMethod]
    public async Task CyclicDependency_RejectsConnectorAsEndpoint()
    {
        var state = NewState();
        var id = await Create(state);
        var revision = state.Revision;
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new CreateConnectorHandler(state).Handle(new CreateConnectorCommand(Straight with { TargetElementId = id })));
        Assert.AreEqual(revision, state.Revision);
        Assert.AreEqual(1, state.History.UndoCount);
    }

    [TestMethod]
    public async Task InvalidLabelPosition_DoesNotCommit()
    {
        var state = NewState();
        var id = await Create(state);
        var revision = state.Revision;
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("label", new ConnectorLabelBinding(id, 2, 0))));
        Assert.AreEqual(revision, state.Revision);
        Assert.IsNull(ConnectorMetadata.ReadLabel(Label(state)));
    }

    [TestMethod]
    public async Task JsonAndSvgRoundtrip_RehydrateRelationshipsAndRecomputeRoute()
    {
        var state = NewState();
        var id = await Create(state);
        await new BindConnectorLabelHandler(state).Handle(new BindConnectorLabelCommand("label", new ConnectorLabelBinding(id, 0.25, -5)));
        var json = StorageJson.Serialize(state.Document!);
        var restored = StorageJson.Deserialize<SvgDocument>(json);
        Assert.IsNotNull(restored);
        Assert.AreEqual(Straight, ConnectorMetadata.ReadConnector(restored.FindById(id)!));
        var svg = await new ExportSvgHandler().Handle(new ExportSvgCommand(restored));
        var imported = await new ImportSvgHandler().Handle(new ImportSvgCommand(svg));
        state.LoadDocument(imported);
        Assert.AreEqual(Straight, ConnectorMetadata.ReadConnector(Path(state, id)));
        Assert.AreEqual(new ConnectorLabelBinding(id, 0.25, -5), ConnectorMetadata.ReadLabel(Label(state)));
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("b", 100, 0));
        Assert.AreEqual("M 50 30 L 250 30", Path(state, id).D);
        Assert.AreEqual(100, Label(state).X);
        Assert.AreEqual(25, Label(state).Y);
    }

    [TestMethod]
    public async Task ImportDanglingRelationship_IsRejected()
    {
        var state = NewState();
        var id = await Create(state);
        var svg = await new ExportSvgHandler().Handle(new ExportSvgCommand(state.Document!));
        var invalid = svg.Replace("data-svg-editor-target-id=\"b\"", "data-svg-editor-target-id=\"missing\"", StringComparison.Ordinal);
        Assert.AreNotEqual(svg, invalid);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new ImportSvgHandler().Handle(new ImportSvgCommand(invalid)));
        Assert.IsNotNull(state.Document!.FindById(id));
    }

    [TestMethod]
    public async Task CopilotArrowAndLabel_UsePersistentRelationships()
    {
        var state = NewState();
        var applier = new CopilotCommandApplier(state);
        await applier.ApplyCommandsAsync([new AddArrowBetweenSelectionCommand
            { SourceElementId = "a", TargetElementId = "b", SourceAnchor = "right", TargetAnchor = "left" }], "arrow");
        var arrow = state.Document!.Elements.OfType<SvgPath>().Single();
        Assert.AreEqual(Straight with { Routing = ConnectorRoutingMode.Curved }, ConnectorMetadata.ReadConnector(arrow));
        await applier.ApplyCommandsAsync([new PlaceTextOnLineCommand { LineElementId = arrow.Id, TextElementId = "label" }], "label");
        Assert.AreEqual(new ConnectorLabelBinding(arrow.Id), ConnectorMetadata.ReadLabel(Label(state)));
        var oldPath = Path(state, arrow.Id).D;
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("b", 50, 0));
        Assert.AreNotEqual(oldPath, Path(state, arrow.Id).D);
    }

    [TestMethod]
    public async Task LegacyUnmanagedPath_RemainsIndependentlyEditable()
    {
        var state = new EditorState { Document = new SvgDocument { Elements = [new SvgPath { Id = "legacy", D = "M 0 0 L 50 50" }] } };
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("legacy", 10, 20));
        Assert.IsNull(ConnectorMetadata.ReadConnector(Path(state, "legacy")));
        Assert.AreEqual("translate(10,20)", Path(state, "legacy").Attributes["transform"]);
    }
}
