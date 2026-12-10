using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Tests.Features.Canvas.Models;

[TestClass]
public sealed class GeometryBoundaryTests
{
    [TestMethod]
    [DataRow("0 0 0 100")]
    [DataRow("0 0 100 -1")]
    [DataRow("0 0 100 200 300")]
    [DataRow("0 0 1e999 100")]
    [DataRow("1e308 0 1e308 100")]
    public void ViewportBounds_InvalidViewBoxIsRejected(string viewBox)
    {
        var document = new SvgDocument { ViewBox = viewBox };
        Assert.ThrowsExactly<FormatException>(() => SvgGeometry.ViewportBounds(document));
    }

    [TestMethod]
    [DataRow(640d, 480d, 640d, 480d)]
    [DataRow(0d, 480d, 800d, 480d)]
    [DataRow(640d, -1d, 640d, 600d)]
    [DataRow(double.NaN, double.PositiveInfinity, 800d, 600d)]
    public void ViewportBounds_WithoutViewBoxUsesValidDocumentDimensions(double width, double height, double expectedWidth, double expectedHeight)
    {
        var document = new SvgDocument { Width = width, Height = height };
        Assert.AreEqual(new BoundingBox(0, 0, expectedWidth, expectedHeight), SvgGeometry.ViewportBounds(document));
    }

    [TestMethod]
    [DataRow("1in", 96d)]
    [DataRow("2.54cm", 96d)]
    [DataRow("25.4mm", 96d)]
    [DataRow("72pt", 96d)]
    [DataRow("6pc", 96d)]
    [DataRow("96px", 96d)]
    public void TextAnchor_ResolvesAbsoluteUnitsAndParentTransform(string x, double expected)
    {
        var text = new SvgText
        {
            Attributes = new() { ["x"] = x, ["y"] = "20", ["transform"] = "translate(2,3)" }
        };
        Assert.IsTrue(SvgGeometry.TryTextAnchor(text, SvgMatrix.Translation(10, 5), out var anchor));
        Assert.AreEqual(expected + 12, anchor.X, 0.00001);
        Assert.AreEqual(28d, anchor.Y, 0.00001);
    }

    [TestMethod]
    [DataRow("50%", "translate(1,2)")]
    [DataRow("10em", "")]
    [DataRow("20", "invalid(1)")]
    [DataRow("NaN", "")]
    public void TextAnchor_UnresolvableGeometryCannotBeSelectedAsOrigin(string x, string transform)
    {
        var text = new SvgText { Attributes = new() { ["x"] = x, ["transform"] = transform } };
        Assert.IsFalse(SvgGeometry.TryTextAnchor(text, SvgMatrix.Identity, out _));
    }

    [TestMethod]
    public void DocumentBounds_MissingElementOrInvalidParentReturnsNoGeometry()
    {
        var child = new SvgRect { Id = "child", X = 10, Y = 20, Width = 30, Height = 40 };
        var doc = new SvgDocument
        {
            Elements =
            [
                new SvgGroup
                {
                    Attributes = new() { ["transform"] = "invalid(2)" },
                    Children = [child]
                }
            ]
        };
        Assert.IsNull(SvgGeometry.Bounds(doc, "missing"));
        Assert.IsNull(SvgGeometry.Bounds(doc, "child"));
        Assert.IsFalse(SvgGeometry.TryParentTransform(doc, "child", out _));
        Assert.ThrowsExactly<InvalidOperationException>(() => SvgGeometry.MoveInDocument(doc, child, 1, 0));
    }

    [TestMethod]
    [DataRow("x2", "50%")]
    [DataRow("transform", "invalid(2)")]
    public void LineEndpoints_InvalidSourceCannotBecomeConnectorGeometry(string attribute, string value)
    {
        var line = new SvgLine { Id = "line", X1 = 1, Y1 = 2, X2 = 10, Y2 = 20 };
        line.Attributes[attribute] = value;
        var doc = new SvgDocument { Elements = [line] };
        Assert.IsFalse(SvgGeometry.TryLineEndpoints(doc, line, out _, out _));
    }

    [TestMethod]
    public void LineEndpoints_UnsupportedTypeAndMissingSourceAreRejected()
    {
        var rect = new SvgRect { Id = "rect", Width = 10, Height = 20 };
        var doc = new SvgDocument { Elements = [rect] };
        Assert.IsFalse(SvgGeometry.TryLineEndpoints(doc, rect, out _, out _));
        Assert.IsFalse(SvgGeometry.TryLineEndpoints(doc, new SvgLine { Id = "missing" }, out _, out _));
    }

    [TestMethod]
    public void NegativeShapeDimensions_AreNotTreatedAsValidBounds()
    {
        Assert.IsNull(SvgGeometry.Bounds(new SvgRect { Width = -10, Height = 10 }));
        Assert.IsNull(SvgGeometry.Bounds(new SvgEllipse { Rx = 10, Ry = -2 }));
        Assert.IsNull(SvgGeometry.Bounds(new SvgImage { Width = 20, Height = -5 }));
    }

    [TestMethod]
    public void EllipseOffsetAndResize_PreserveOriginalGeometryAndIdentity()
    {
        var ellipse = new SvgEllipse { Id = "ellipse", Cx = 10, Cy = 20, Rx = 4, Ry = 2 };
        var moved = (SvgEllipse)ellipse.WithOffset(5, -3);
        Assert.AreEqual("ellipse", moved.Id);
        Assert.AreEqual(15d, moved.Cx);
        Assert.AreEqual(17d, moved.Cy);
        Assert.AreEqual(10d, ellipse.Cx);
        Assert.AreEqual(20d, ellipse.Cy);

        var resized = (SvgEllipse)moved.WithResize(
            new BoundingBox(11, 15, 8, 4), new BoundingBox(20, 30, 16, 12));
        Assert.AreEqual(28d, resized.Cx);
        Assert.AreEqual(36d, resized.Cy);
        Assert.AreEqual(8d, resized.Rx);
        Assert.AreEqual(6d, resized.Ry);
    }

    [TestMethod]
    public void TextOffset_PreservesContentAndSourceCoordinates()
    {
        var text = new SvgText { Id = "text", X = 10, Y = 20, Content = "label" };
        var moved = (SvgText)text.WithOffset(2, 5);
        Assert.AreEqual("text", moved.Id);
        Assert.AreEqual("label", moved.Content);
        Assert.AreEqual(12d, moved.X);
        Assert.AreEqual(25d, moved.Y);
        Assert.AreEqual(10d, text.X);
        Assert.AreEqual(20d, text.Y);
    }
}
