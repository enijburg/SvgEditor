using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Tests.Features.Connectors;

[TestClass]
public sealed class ConnectorBoundaryTests
{
    private static SvgPath Path()
    {
        var path = new SvgPath { Id = "route" };
        ConnectorMetadata.WriteConnector(path, new ConnectorDefinition("a", "b"));
        return path;
    }

    private static SvgText Label()
    {
        var text = new SvgText { Id = "label", Content = "Connection" };
        ConnectorMetadata.WriteLabel(text, new ConnectorLabelBinding("route"));
        return text;
    }

    [TestMethod]
    [DataRow("data-svg-editor-connector", "2")]
    [DataRow("data-svg-editor-source-id", "")]
    [DataRow("data-svg-editor-target-id", "a")]
    [DataRow("data-svg-editor-source-anchor", "unknown")]
    [DataRow("data-svg-editor-target-anchor", "unknown")]
    [DataRow("data-svg-editor-routing", "orthogonal")]
    [DataRow("data-svg-editor-connector-label", "1")]
    public void ReadConnector_RejectsInvalidPersistedMetadata(string attribute, string value)
    {
        var path = Path();
        path.Attributes[attribute] = value;
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorMetadata.ReadConnector(path));
    }

    [TestMethod]
    public void ReadConnector_RejectsMissingAttributeAndWrongElementType()
    {
        var path = Path();
        path.Attributes.Remove("data-svg-editor-target-id");
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorMetadata.ReadConnector(path));
        var rect = new SvgRect { Attributes = new Dictionary<string, string>(Path().Attributes) };
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorMetadata.ReadConnector(rect));
        Assert.IsNull(ConnectorMetadata.ReadConnector(new SvgPath()));
    }

    [TestMethod]
    [DataRow("data-svg-editor-connector-label", "2")]
    [DataRow("data-svg-editor-connector", "1")]
    [DataRow("data-line-id", " ")]
    [DataRow("data-svg-editor-label-position", "NaN")]
    [DataRow("data-svg-editor-label-position", "garbage")]
    [DataRow("data-svg-editor-label-position", "-0.1")]
    [DataRow("data-svg-editor-label-position", "1.1")]
    [DataRow("data-svg-editor-label-offset", "Infinity")]
    public void ReadLabel_RejectsInvalidPersistedMetadata(string attribute, string value)
    {
        var label = Label();
        label.Attributes[attribute] = value;
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorMetadata.ReadLabel(label));
    }

    [TestMethod]
    public void ReadLabel_RejectsWrongTypeAndMissingPosition()
    {
        var label = Label();
        label.Attributes.Remove("data-svg-editor-label-position");
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorMetadata.ReadLabel(label));
        var path = new SvgPath { Attributes = new Dictionary<string, string>(Label().Attributes) };
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorMetadata.ReadLabel(path));
        Assert.IsNull(ConnectorMetadata.ReadLabel(new SvgText()));
    }

    [TestMethod]
    [DataRow(ConnectorAnchor.Border, "border")]
    [DataRow(ConnectorAnchor.Center, "center")]
    [DataRow(ConnectorAnchor.Left, "left")]
    [DataRow(ConnectorAnchor.Right, "right")]
    [DataRow(ConnectorAnchor.Top, "top")]
    [DataRow(ConnectorAnchor.Bottom, "bottom")]
    public void ConnectorMetadata_AnchorAndStraightRoutingRoundTrip(ConnectorAnchor anchor, string name)
    {
        var path = new SvgPath();
        var definition = new ConnectorDefinition("a", "b", anchor, anchor, ConnectorRoutingMode.Straight);
        ConnectorMetadata.WriteConnector(path, definition);

        Assert.AreEqual(name, path.Attributes["data-svg-editor-source-anchor"]);
        Assert.AreEqual(name, path.Attributes["data-svg-editor-target-anchor"]);
        Assert.AreEqual("straight", path.Attributes["data-svg-editor-routing"]);
        Assert.AreEqual(definition, ConnectorMetadata.ReadConnector(path));
        Assert.AreEqual(anchor, ConnectorMetadata.ParseAnchor(name.ToUpperInvariant()));
    }

    [TestMethod]
    [DataRow("", "b", ConnectorAnchor.Border, ConnectorAnchor.Border, ConnectorRoutingMode.Curved)]
    [DataRow("a", " ", ConnectorAnchor.Border, ConnectorAnchor.Border, ConnectorRoutingMode.Curved)]
    [DataRow("a", "a", ConnectorAnchor.Border, ConnectorAnchor.Border, ConnectorRoutingMode.Curved)]
    [DataRow("a", "b", (ConnectorAnchor)99, ConnectorAnchor.Border, ConnectorRoutingMode.Curved)]
    [DataRow("a", "b", ConnectorAnchor.Border, (ConnectorAnchor)99, ConnectorRoutingMode.Curved)]
    [DataRow("a", "b", ConnectorAnchor.Border, ConnectorAnchor.Border, (ConnectorRoutingMode)99)]
    public void WriteConnector_InvalidDefinitionLeavesExistingMetadataIntact(
        string source, string target, ConnectorAnchor sourceAnchor, ConnectorAnchor targetAnchor, ConnectorRoutingMode routing)
    {
        var path = Path();
        var original = ConnectorMetadata.ReadConnector(path);
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorMetadata.WriteConnector(
            path, new ConnectorDefinition(source, target, sourceAnchor, targetAnchor, routing)));
        Assert.AreEqual(original, ConnectorMetadata.ReadConnector(path));
    }

    [TestMethod]
    [DataRow("", 0.5, 0d)]
    [DataRow("route", double.NaN, 0d)]
    [DataRow("route", -0.01, 0d)]
    [DataRow("route", 1.01, 0d)]
    [DataRow("route", 0.5, double.PositiveInfinity)]
    public void WriteLabel_InvalidBindingLeavesExistingMetadataIntact(string id, double position, double offset)
    {
        var label = Label();
        var original = ConnectorMetadata.ReadLabel(label);
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorMetadata.WriteLabel(
            label, new ConnectorLabelBinding(id, position, offset)));
        Assert.AreEqual(original, ConnectorMetadata.ReadLabel(label));
    }

    [TestMethod]
    [DataRow(0d, 0d, 10d, 0d, 5d, 0d, 0d)]
    [DataRow(0d, 0d, 0d, 10d, 0d, 5d, 90d)]
    [DataRow(10d, 10d, 0d, 0d, 5d, 5d, 45d)]
    [DataRow(10d, 0d, 0d, 10d, 5d, 5d, -45d)]
    public void StraightRoute_LabelUsesMidpointAndUprightBaseline(
        double sx, double sy, double ex, double ey, double x, double y, double angle)
    {
        var route = ConnectorRouter.Route(new BoundingBox(sx, sy, 0, 0),
            new BoundingBox(ex, ey, 0, 0), ConnectorAnchor.Center, ConnectorAnchor.Center, ConnectorRoutingMode.Straight);
        var pose = route.LabelPose(0.5, 0);
        Assert.AreEqual(x, pose.Position.X, 1e-8);
        Assert.AreEqual(y, pose.Position.Y, 1e-8);
        Assert.AreEqual(angle, pose.AngleDegrees, 1e-8);
    }

    [TestMethod]
    public void CoincidentEndpoints_HaveFiniteCurvedRouteAndLabel()
    {
        var box = new BoundingBox(0, 0, 20, 20);
        var route = ConnectorRouter.Route(box, box);
        Assert.AreEqual(new SvgPoint(10, 10), route.Start);
        Assert.AreEqual(route.Start, route.End);
        Assert.AreEqual(new SvgPoint(10, -20), route.Control);
        var pose = route.LabelPose(0.5, 0);
        Assert.AreEqual(new SvgPoint(10, -5), pose.Position);
        Assert.AreEqual(0d, pose.AngleDegrees);
    }

    [TestMethod]
    public void BorderIntersection_VerticalRayUsesTopAndBottomEdges()
    {
        var bounds = new BoundingBox(0, 0, 20, 40);
        var center = new SvgPoint(10, 20);
        Assert.AreEqual(new SvgPoint(10, 0), ConnectorRouter.BorderIntersection(bounds, center, new SvgPoint(10, -40)));
        Assert.AreEqual(new SvgPoint(10, 40), ConnectorRouter.BorderIntersection(bounds, center, new SvgPoint(10, 100)));
    }

    [TestMethod]
    [DataRow(double.NaN, 0d, 20d, 20d)]
    [DataRow(0d, double.PositiveInfinity, 20d, 20d)]
    [DataRow(0d, 0d, double.PositiveInfinity, 20d)]
    [DataRow(0d, 0d, 20d, double.NaN)]
    [DataRow(0d, 0d, -1d, 20d)]
    [DataRow(0d, 0d, 20d, -1d)]
    public void Router_RejectsInvalidEndpointBounds(double x, double y, double width, double height)
    {
        var bad = new BoundingBox(x, y, width, height);
        var good = new BoundingBox(10, 20, 20, 20);
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorRouter.Route(bad, good));
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorRouter.Route(good, bad));
    }

    [TestMethod]
    public void Router_RejectsUnsupportedModesAndOverflow()
    {
        var box = new BoundingBox(0, 0, 20, 20);
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            ConnectorRouter.Route(box, box, mode: (ConnectorRoutingMode)99));
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            ConnectorRouter.Route(box, box, sourceAnchor: (ConnectorAnchor)99));
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            ConnectorRouter.Route(new BoundingBox(double.MaxValue, 0, double.MaxValue, 20), box));
        var route = new ConnectorRoute(new SvgPoint(0, 0), new SvgPoint(1, 1), new SvgPoint(2, 2), (ConnectorRoutingMode)99);
        Assert.ThrowsExactly<InvalidOperationException>(() => route.ToPathData());
    }

    [TestMethod]
    [DataRow(double.NaN, 0d)]
    [DataRow(-0.1, 0d)]
    [DataRow(1.1, 0d)]
    [DataRow(0.5, double.PositiveInfinity)]
    public void RouteLabel_RejectsInvalidParameters(double position, double offset)
    {
        var route = ConnectorRouter.Route(new BoundingBox(0, 0, 10, 10), new BoundingBox(20, 30, 10, 10));
        Assert.ThrowsExactly<InvalidOperationException>(() => route.LabelPose(position, offset));
    }

    [TestMethod]
    public void RouteLabel_RejectsOverflowedOffset()
    {
        var route = new ConnectorRoute(new SvgPoint(0, double.MaxValue), new SvgPoint(1, double.MaxValue),
            new SvgPoint(2, double.MaxValue), ConnectorRoutingMode.Straight);
        Assert.ThrowsExactly<InvalidOperationException>(() => route.LabelPose(0.5, double.MaxValue));
    }

    [TestMethod]
    public void ConnectorGraph_RejectsNestedManagedPath()
    {
        var document = new SvgDocument
        {
            Elements =
            [
                new SvgRect { Id = "a", Width = 10, Height = 10 },
                new SvgRect { Id = "b", X = 100, Width = 10, Height = 10 },
                new SvgGroup { Children = [Path()] }
            ]
        };
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorGraph.Refresh(document));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ConnectorGraph_RejectsEndpointWithoutGeometry(bool source)
    {
        var document = new SvgDocument
        {
            Elements =
            [
                new SvgUnknown("defs") { Id = source ? "a" : "b" },
                new SvgRect { Id = source ? "b" : "a", Width = 10, Height = 10 },
                Path()
            ]
        };
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorGraph.Refresh(document));
    }

    [TestMethod]
    public void ConnectorGraph_RejectsLabelPointingAtUnmanagedPath()
    {
        var document = new SvgDocument { Elements = [new SvgPath { Id = "route", D = "M 0 0 L 10 10" }, Label()] };
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorGraph.Refresh(document));
    }

    [TestMethod]
    [DataRow("scale(0)")]
    [DataRow("invalid(1)")]
    public void ConnectorGraph_RejectsSingularOrInvalidLabelParent(string transform)
    {
        var document = new SvgDocument
        {
            Elements =
            [
                new SvgRect { Id = "a", Width = 10, Height = 10 },
                new SvgRect { Id = "b", X = 100, Width = 10, Height = 10 },
                Path(),
                new SvgGroup { Attributes = new() { ["transform"] = transform }, Children = [Label()] }
            ]
        };
        Assert.ThrowsExactly<InvalidOperationException>(() => ConnectorGraph.Refresh(document));
    }
}
