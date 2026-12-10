using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Canvas.ResizeElement;
using SvgEditor.Web.Features.Canvas.SelectElement;
using SvgEditor.Web.Features.Canvas.UpdateElement;
using SvgEditor.Web.Features.History.UndoRedo;

namespace SvgEditor.Web.Tests.Features.Canvas.Models;

[TestClass]
public sealed class SvgGeometryTests
{
    private const double Tolerance = 1e-7;

    private static void AssertPoint(double x, double y, SvgPoint point)
    {
        Assert.AreEqual(x, point.X, Tolerance);
        Assert.AreEqual(y, point.Y, Tolerance);
    }

    private static void AssertBox(double x, double y, double width, double height, BoundingBox? bounds)
    {
        Assert.IsNotNull(bounds);
        Assert.AreEqual(x, bounds.X, Tolerance);
        Assert.AreEqual(y, bounds.Y, Tolerance);
        Assert.AreEqual(width, bounds.Width, Tolerance);
        Assert.AreEqual(height, bounds.Height, Tolerance);
    }

    [TestMethod]
    public void TransformList_AppliesSvgOrderAndRoundtripsMatrix()
    {
        var matrix = SvgMatrix.Parse("translate(10 20) scale(2,3) rotate(90)");
        AssertPoint(6, 23, matrix.Apply(new SvgPoint(1, 2)));
        var roundtrip = SvgMatrix.Parse(matrix.ToSvgString());
        Assert.AreEqual(matrix, roundtrip);
        Assert.IsTrue(matrix.TryInverse(out var inverse));
        AssertPoint(1, 2, inverse.Apply(matrix.Apply(new SvgPoint(1, 2))));
    }

    [TestMethod]
    public void RotationAroundPivot_PreservesPivotAndRotatesPoint()
    {
        var matrix = SvgMatrix.Parse("rotate(90, 10, 20)");
        AssertPoint(10, 20, matrix.Apply(new SvgPoint(10, 20)));
        AssertPoint(10, 25, matrix.Apply(new SvgPoint(15, 20)));
    }

    [TestMethod]
    [DataRow("skewX(45)", 5.0, 3.0)]
    [DataRow("skewY(45)", 2.0, 5.0)]
    [DataRow("translate(1e1)", 12.0, 3.0)]
    [DataRow("scale(-2)", -4.0, -6.0)]
    [DataRow("matrix(1 0 0 1 5 -2)", 7.0, 1.0)]
    public void TransformGrammar_ProducesExpectedPoint(string transform, double x, double y)
    {
        AssertPoint(x, y, SvgMatrix.Parse(transform).Apply(new SvgPoint(2, 3)));
    }

    [TestMethod]
    [DataRow("translate(1,)")]
    [DataRow("translate(,1)")]
    [DataRow("matrix(1 0 0 1 0)")]
    [DataRow("rotate(90 1)")]
    [DataRow("scale(1e999)")]
    [DataRow("translate(1),")]
    [DataRow("skewZ(30)")]
    [DataRow("scale(2")]
    public void MalformedTransform_IsRejected(string transform)
    {
        Assert.IsFalse(SvgMatrix.TryParse(transform, out _));
    }

    [TestMethod]
    public void SingularTransform_CannotBeInverted()
    {
        Assert.IsFalse(SvgMatrix.Parse("scale(0,1)").TryInverse(out _));
    }

    [TestMethod]
    public void RelativePath_ImplicitLineCommandsHorizontalVerticalAndClosepath()
    {
        var path = SvgPathGeometry.Parse("m 10 20 5-5 h 10 v -5 l -10 -10 z");
        AssertPoint(10, 20, path.Start);
        AssertPoint(10, 20, path.End);
        AssertBox(10, 0, 15, 20, path.GetBounds(SvgMatrix.Identity));
    }

    [TestMethod]
    public void Path_ParsesScientificAndCompactDecimalCoordinates()
    {
        var path = SvgPathGeometry.Parse("M1e2-2e1L.5.25H5e1V1e2");
        AssertPoint(100, -20, path.Start);
        AssertPoint(50, 100, path.End);
        AssertBox(0.5, -20, 99.5, 120, path.GetBounds(SvgMatrix.Identity));
    }

    [TestMethod]
    public void QuadraticAndSmoothQuadratic_UseActualExtrema()
    {
        var path = SvgPathGeometry.Parse("M0 0 Q50 100 100 0 T200 0");
        AssertBox(0, -50, 200, 100, path.GetBounds(SvgMatrix.Identity));
    }

    [TestMethod]
    public void CubicAndSmoothCubic_UseActualExtrema()
    {
        var path = SvgPathGeometry.Parse("M0 0 C0 100 100 100 100 0 S200 -100 200 0");
        AssertBox(0, -75, 200, 150, path.GetBounds(SvgMatrix.Identity));
    }

    [TestMethod]
    public void SmoothCommandAfterLine_DoesNotReflectOldControl()
    {
        var path = SvgPathGeometry.Parse("M0 0 Q50 100 100 0 L150 0 T200 0");
        AssertBox(0, 0, 200, 50, path.GetBounds(SvgMatrix.Identity));
    }

    [TestMethod]
    public void RelativeCurveCommands_ResolveControlsAgainstSegmentStart()
    {
        var absolute = SvgPathGeometry.Parse("M10 20 C10 120 110 120 110 20 S210 -80 210 20 Q260 120 310 20 T410 20");
        var relative = SvgPathGeometry.Parse("m10 20 c0 100 100 100 100 0 s100 -100 100 0 q50 100 100 0 t100 0");
        Assert.AreEqual(absolute.GetBounds(SvgMatrix.Identity), relative.GetBounds(SvgMatrix.Identity));
        Assert.AreEqual(absolute.End, relative.End);
    }

    [TestMethod]
    public void RotatedQuadratic_CalculatesExtremaAfterTransform()
    {
        var path = SvgPathGeometry.Parse("M0 0 Q50 100 100 0");
        AssertBox(-50, 0, 50, 100, path.GetBounds(SvgMatrix.Rotation(90)));
    }

    [TestMethod]
    [DataRow("M0 0 A50 50 0 0 1 100 0", -50.0)]
    [DataRow("M0 0 A50 50 0 0 0 100 0", 0.0)]
    [DataRow("M0 0 A10 10 0 0 1 100 0", -50.0)]
    [DataRow("M0 0 a50 50 0 01100 0", -50.0)]
    public void Arc_ResolvesSweepRadiusCorrectionAndCompactFlags(string data, double y)
    {
        AssertBox(0, y, 100, 50, SvgPathGeometry.Parse(data).GetBounds(SvgMatrix.Identity));
    }

    [TestMethod]
    public void LargeArc_UsesLongSweep()
    {
        AssertBox(0, 0, 20, 20,
            SvgPathGeometry.Parse("M10 0 A10 10 0 1 1 0 10").GetBounds(SvgMatrix.Identity));
    }

    [TestMethod]
    public void RotatedEllipseArc_UsesRotationAndAffineExtrema()
    {
        var path = SvgPathGeometry.Parse("M0 40 A40 10 90 0 1 0 -40");
        AssertBox(-10, -40, 10, 80, path.GetBounds(SvgMatrix.Identity));
        var matrix = SvgMatrix.Parse("translate(10 20) scale(2 3)");
        AssertBox(-10, -100, 20, 240, path.GetBounds(matrix));
    }

    [TestMethod]
    public void ArcWithZeroRadius_FallsBackToLine()
    {
        AssertBox(1, 2, 9, 18,
            SvgPathGeometry.Parse("M1 2 A0 10 0 0 1 10 20").GetBounds(SvgMatrix.Identity));
    }

    [TestMethod]
    public void MultipleSubpaths_IgnoreIsolatedMovetoAndCloseCurrentSubpath()
    {
        var path = SvgPathGeometry.Parse("M1000 1000 M10 10 L20 20 Z M30 40 L50 40");
        AssertBox(10, 10, 40, 30, path.GetBounds(SvgMatrix.Identity));
        AssertPoint(50, 40, path.End);
    }

    [TestMethod]
    public void MoveOnlyPath_HasNoDrawableBounds()
    {
        var path = SvgPathGeometry.Parse("M10 20");
        AssertPoint(10, 20, path.End);
        Assert.IsNull(path.GetBounds(SvgMatrix.Identity));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("L10 20")]
    [DataRow("M0 0 L1")]
    [DataRow("M0 0 L1e+ 2")]
    [DataRow("M0 0 A10 10 0 2 0 10 10")]
    [DataRow("M0 0 A-10 10 0 0 1 10 10")]
    [DataRow("M0 0 L10 20,")]
    [DataRow("M0 0 X10 20")]
    [DataRow("M0 0 L1e999 2")]
    [DataRow("M0 0 Z 10 20")]
    public void InvalidPath_RejectsWholeGeometry(string data)
    {
        Assert.IsFalse(SvgPathGeometry.TryParse(data, out _));
        Assert.IsNull(new SvgPath { D = data }.GetBoundingBox());
    }

    [TestMethod]
    public void PathEndpointCompatibility_ResolvesRelativeHorizontalAndVertical()
    {
        Assert.IsTrue(SvgElement.TryExtractPathEndpoints("M10 20 h30 v-5",
            out var sx, out var sy, out var ex, out var ey));
        Assert.AreEqual(10, sx);
        Assert.AreEqual(20, sy);
        Assert.AreEqual(40, ex);
        Assert.AreEqual(15, ey);
    }

    [TestMethod]
    public void PathMoveAndResize_ComposeExistingTransformWithoutChangingData()
    {
        const string data = "M0 0 L10 20";
        var source = new SvgPath { Attributes = new Dictionary<string, string>
            { ["d"] = data, ["transform"] = "translate(10 20) scale(2 3)" } };
        var moved = (SvgPath)source.WithOffset(5, 6);
        Assert.AreEqual(data, moved.D);
        AssertBox(15, 26, 20, 60, moved.GetBoundingBox());
        var resized = (SvgPath)moved.WithResize(new BoundingBox(15, 26, 20, 60),
            new BoundingBox(0, 0, 40, 30));
        Assert.AreEqual(data, resized.D);
        AssertBox(0, 0, 40, 30, resized.GetBoundingBox());
        Assert.AreEqual("translate(10 20) scale(2 3)", source.Attributes["transform"]);
    }

    [TestMethod]
    public void TransformedCircle_UsesEllipseExtremaInsteadOfTransformedSquare()
    {
        var circle = new SvgCircle { Attributes = new Dictionary<string, string>
            { ["cx"] = "0", ["cy"] = "0", ["r"] = "10", ["transform"] = "rotate(45)" } };
        AssertBox(-10, -10, 20, 20, circle.GetBoundingBox());
    }

    [TestMethod]
    public void ShapeWithAbsoluteUnits_PreservesUnitsWhileMoving()
    {
        var rect = new SvgRect { Attributes = new Dictionary<string, string>
            { ["x"] = "1in", ["y"] = "12pt", ["width"] = "1in", ["height"] = "10px" } };
        AssertBox(96, 16, 96, 10, rect.GetBoundingBox());
        var moved = (SvgRect)rect.WithOffset(5, 6);
        Assert.AreEqual("1in", moved.Attributes["x"]);
        AssertBox(101, 22, 96, 10, moved.GetBoundingBox());
    }

    [TestMethod]
    public void ViewportDependentLength_IsNotMisrepresentedAsZero()
    {
        var rect = new SvgRect { Attributes = new Dictionary<string, string>
            { ["x"] = "50%", ["width"] = "10", ["height"] = "10" } };
        Assert.IsNull(rect.GetBoundingBox());
        var moved = (SvgRect)rect.WithOffset(5, 6);
        Assert.AreEqual("50%", moved.Attributes["x"]);
        Assert.AreEqual("translate(5,6)", moved.Attributes["transform"]);
    }

    [TestMethod]
    public void PointList_SupportsCompactSignsScientificNotationAndNewlines()
    {
        var polygon = new SvgPolygon { Points = "0,0\n1e2-10 50,30" };
        AssertBox(0, -10, 100, 40, polygon.GetBoundingBox());
        var moved = (SvgPolygon)polygon.WithOffset(10, 5);
        AssertBox(10, -5, 100, 40, moved.GetBoundingBox());
    }

    [TestMethod]
    public void InvalidPointList_CannotSilentlyLoseCoordinates()
    {
        var polygon = new SvgPolygon { Points = "0,0 100" };
        Assert.IsNull(polygon.GetBoundingBox());
        Assert.ThrowsExactly<FormatException>(() => polygon.WithOffset(1, 1));
    }

    private static EditorState NestedState(string transform = "translate(100 200) scale(2 3)") => new()
    {
        Document = new SvgDocument
        {
            Elements =
            [
                new SvgGroup
                {
                    Id = "group",
                    Attributes = new Dictionary<string, string> { ["transform"] = transform },
                    Children = [new SvgRect { Id = "child", X = 10, Y = 5, Width = 20, Height = 10 }]
                }
            ]
        }
    };

    [TestMethod]
    public async Task FenceAndMove_UseNestedDocumentCoordinates()
    {
        var state = NestedState();
        AssertBox(120, 215, 40, 30, SvgGeometry.Bounds(state.Document!, "child"));
        await new FenceSelectHandler(state).Handle(new FenceSelectCommand(new BoundingBox(110, 210, 60, 40)));
        Assert.AreEqual("child", state.SelectedElementId);
        await new UpdateElementHandler(state).Handle(new UpdateElementCommand("child", 10, 15));
        AssertBox(130, 230, 40, 30, SvgGeometry.Bounds(state.Document!, "child"));
        await new UndoHandler(state, state.History).Handle(new UndoCommand());
        AssertBox(120, 215, 40, 30, SvgGeometry.Bounds(state.Document!, "child"));
    }

    [TestMethod]
    public async Task ResizeChild_MapsCanvasOperationIntoParentSpace()
    {
        var state = NestedState();
        await new ResizeElementHandler(state).Handle(new ResizeElementCommand(["child"],
            new BoundingBox(120, 215, 40, 30), new BoundingBox(130, 230, 80, 60)));
        AssertBox(130, 230, 80, 60, SvgGeometry.Bounds(state.Document!, "child"));
        var child = (SvgRect)state.Document!.FindById("child")!;
        Assert.AreEqual(20, child.Width);
    }

    [TestMethod]
    public async Task GroupAndChildSelected_AppliesMoveExactlyOnce()
    {
        var state = NestedState();
        await new UpdateMultipleElementsHandler(state).Handle(new UpdateMultipleElementsCommand(["group", "child"], 10, 15));
        AssertBox(130, 230, 40, 30, SvgGeometry.Bounds(state.Document!, "child"));
        Assert.AreEqual(1, state.History.UndoCount);
    }

    [TestMethod]
    public async Task SingularParent_RejectsEditWithoutChangingRevision()
    {
        var state = NestedState("scale(0,1)");
        var revision = state.Revision;
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new UpdateElementHandler(state).Handle(new UpdateElementCommand("child", 10, 0)));
        Assert.AreEqual(revision, state.Revision);
        Assert.IsFalse(state.History.CanUndo);
    }
}
