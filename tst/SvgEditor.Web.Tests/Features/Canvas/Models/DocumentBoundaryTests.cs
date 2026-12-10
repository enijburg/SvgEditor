using System.Text.Json;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Tests.Features.Canvas.Models;

[TestClass]
public sealed class DocumentBoundaryTests
{
    [TestMethod]
    [DataRow("elements")]
    [DataRow("attributes")]
    [DataRow("prolog")]
    [DataRow("epilog")]
    [DataRow("null-element")]
    [DataRow("empty-id")]
    [DataRow("element-attributes")]
    [DataRow("group-children")]
    [DataRow("nested-duplicate")]
    [DataRow("excessive-depth")]
    public void ValidateIdentity_RejectsMalformedDocument(string failure)
    {
        SvgElement nested = new SvgRect();
        for (var i = 0; i < 65; i++)
            nested = new SvgGroup { Children = [nested] };
        var document = failure switch
        {
            "elements" => new SvgDocument { Elements = null! },
            "attributes" => new SvgDocument { Attributes = null! },
            "prolog" => new SvgDocument { PrologComments = null! },
            "epilog" => new SvgDocument { EpilogComments = null! },
            "null-element" => new SvgDocument { Elements = [null!] },
            "empty-id" => new SvgDocument { Elements = [new SvgRect { Id = " " }] },
            "element-attributes" => new SvgDocument { Elements = [new SvgRect { Attributes = null! }] },
            "group-children" => new SvgDocument { Elements = [new SvgGroup { Children = null! }] },
            "nested-duplicate" => new SvgDocument
            {
                Elements = [new SvgRect { Id = "a" }, new SvgGroup { Children = [new SvgText { Id = "a" }] }]
            },
            "excessive-depth" => new SvgDocument { Elements = [nested] },
            _ => throw new ArgumentOutOfRangeException(nameof(failure))
        };
        Assert.ThrowsExactly<InvalidOperationException>(document.ValidateIdentity);
    }

    [TestMethod]
    public void NestedReplacement_PreservesSiblingOrderAndSourceMetadata()
    {
        var source = new SvgDocument
        {
            Width = 100, Height = 200, ViewBox = "-10 20 100 200",
            Attributes = new() { ["version"] = "1.1" },
            PrologComments = ["before"], EpilogComments = ["after"],
            Elements =
            [
                new SvgGroup
                {
                    Id = "group",
                    Attributes = new() { ["transform"] = "translate(5,6)" },
                    Children = [new SvgRect { Id = "a" }, new SvgText { Id = "b", Content = "Original" }]
                },
                new SvgCircle { Id = "c" }
            ]
        };
        var updated = source.ReplaceElement(new SvgText { Id = "b", Content = "Updated" });
        var group = (SvgGroup)updated.FindById("group")!;
        CollectionAssert.AreEqual(new[] { "a", "b" }, group.Children.Select(e => e.Id).ToArray());
        Assert.AreEqual("translate(5,6)", group.Attributes["transform"]);
        Assert.AreEqual("Updated", ((SvgText)updated.FindById("b")!).Content);
        Assert.AreEqual("Original", ((SvgText)source.FindById("b")!).Content);
        Assert.AreEqual(source.ViewBox, updated.ViewBox);
        Assert.AreEqual(source.Width, updated.Width);
        Assert.AreEqual(source.Height, updated.Height);
        Assert.AreEqual("1.1", updated.Attributes["version"]);
        CollectionAssert.AreEqual(source.PrologComments.ToArray(), updated.PrologComments.ToArray());
        CollectionAssert.AreEqual(source.EpilogComments.ToArray(), updated.EpilogComments.ToArray());
        Assert.IsFalse(source.ContentEquals(updated));
        Assert.IsTrue(updated.ContentEquals(updated.DeepClone()));
    }

    [TestMethod]
    public void ContentEquality_DetectsOpaqueNamespaceAndNestedSourceChanges()
    {
        var doc = new SvgDocument
        {
            Elements =
            [
                new SvgGroup
                {
                    Id = "g",
                    Children = [new SvgUnknown("item") { Id = "opaque", NamespaceUri = "urn:original", InnerXml = "<value/>" }]
                }
            ]
        };
        var otherNamespace = doc.ReplaceElement(new SvgUnknown("item")
        {
            Id = "opaque", NamespaceUri = "urn:other", InnerXml = "<value/>"
        });
        var otherTag = doc.ReplaceElement(new SvgUnknown("other")
        {
            Id = "opaque", NamespaceUri = "urn:original", InnerXml = "<value/>"
        });
        var otherContent = doc.ReplaceElement(new SvgUnknown("item")
        {
            Id = "opaque", NamespaceUri = "urn:original", InnerXml = "<other/>"
        });
        Assert.IsFalse(doc.ContentEquals(otherNamespace));
        Assert.IsFalse(doc.ContentEquals(otherTag));
        Assert.IsFalse(doc.ContentEquals(otherContent));
        Assert.IsFalse(doc.ContentEquals(doc.RemoveElements(["opaque"])));
        Assert.IsFalse(doc.ContentEquals(doc.ReplaceElement(new SvgRect { Id = "opaque" })));
        Assert.IsTrue(doc.ContentEquals(doc.ReplaceElement(new SvgRect { Id = "missing" })));
    }

    [TestMethod]
    [DataRow("""{"Id":" ","Tag":"rect","Attributes":{}}""")]
    [DataRow("""{"Id":"a","Tag":"rect","Attributes":{"fill":null}}""")]
    [DataRow("""{"Id":"a","Tag":"rect","Kind":"circle","Attributes":{}}""")]
    [DataRow("""{"Id":"a","Tag":"rect","Attributes":null}""")]
    [DataRow("""{"Id":"a","Tag":"rect"}""")]
    [DataRow("""{"Id":1,"Tag":"rect","Attributes":{}}""")]
    public void StoredElement_RejectsCorruptIdentityAndAttributes(string json)
    {
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<SvgElement>(json));
    }

    [TestMethod]
    public void CommentAndOpaqueContent_RetainSourceOnGeometryOperations()
    {
        var original = new BoundingBox(0, 0, 10, 10);
        var updated = new BoundingBox(10, 20, 20, 20);
        var comment = new SvgComment { Text = "keep" };
        Assert.AreSame(comment, comment.WithOffset(5, 6));
        Assert.AreSame(comment, comment.WithResize(original, updated));
        Assert.IsNull(comment.GetBoundingBox());

        var opaque = new SvgUnknown("custom") { NamespaceUri = "urn:test", InnerXml = "<value/>" };
        var moved = (SvgUnknown)opaque.WithOffset(5, 6);
        Assert.AreEqual("translate(5,6)", moved.Attributes["transform"]);
        Assert.AreEqual(opaque.Id, moved.Id);
        Assert.AreEqual(opaque.NamespaceUri, moved.NamespaceUri);
        Assert.AreEqual(opaque.InnerXml, moved.InnerXml);
        Assert.IsFalse(opaque.Attributes.ContainsKey("transform"));
        Assert.AreSame(opaque, opaque.WithResize(original, updated));
        Assert.IsNull(opaque.GetBoundingBox());
    }

    [TestMethod]
    [DataRow("rect")]
    [DataRow("circle")]
    [DataRow("ellipse")]
    [DataRow("image")]
    [DataRow("line")]
    [DataRow("text")]
    [DataRow("polyline")]
    [DataRow("polygon")]
    public void TransformedPrimitive_MoveAndResizeComposeWithoutRewritingSource(string kind)
    {
        SvgElement shape = kind switch
        {
            "rect" => new SvgRect { X = 10, Y = 20, Width = 30, Height = 40, Rx = 2, Ry = 4 },
            "circle" => new SvgCircle { Cx = 20, Cy = 30, R = 5 },
            "ellipse" => new SvgEllipse { Cx = 20, Cy = 30, Rx = 10, Ry = 5 },
            "image" => new SvgImage { X = 10, Y = 20, Width = 30, Height = 40 },
            "line" => new SvgLine { X1 = 10, Y1 = 20, X2 = 30, Y2 = 40 },
            "text" => new SvgText { X = 10, Y = 20, Content = "Label" },
            "polyline" => new SvgPolyline { Points = "10 20 30 40 20 50" },
            "polygon" => new SvgPolygon { Points = "10 20 30 40 20 50" },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        shape.Attributes["transform"] = "translate(10,20)";
        var before = shape.GetBoundingBox();
        Assert.IsNotNull(before);
        var moved = shape.WithOffset(3, -4);
        var movedBounds = moved.GetBoundingBox();
        Assert.IsNotNull(movedBounds);
        Assert.AreEqual(before.X + 3, movedBounds.X, 1e-8);
        Assert.AreEqual(before.Y - 4, movedBounds.Y, 1e-8);

        var resized = shape.WithResize(new BoundingBox(0, 0, 100, 100), new BoundingBox(0, 0, 200, 200));
        var resizedBounds = resized.GetBoundingBox();
        Assert.IsNotNull(resizedBounds);
        Assert.AreEqual(before.X * 2, resizedBounds.X, 1e-8);
        Assert.AreEqual(before.Y * 2, resizedBounds.Y, 1e-8);
        Assert.AreEqual(before.Width * 2, resizedBounds.Width, 1e-8);
        Assert.AreEqual(before.Height * 2, resizedBounds.Height, 1e-8);
        Assert.AreEqual(shape.Id, moved.Id);
        Assert.AreEqual(shape.Id, resized.Id);
        foreach (var (name, value) in shape.Attributes.Where(pair => pair.Key != "transform"))
        {
            Assert.AreEqual(value, moved.Attributes[name]);
            Assert.AreEqual(value, resized.Attributes[name]);
        }
        Assert.AreEqual("translate(10,20)", shape.Attributes["transform"]);
        if (resized is SvgRect rect)
        {
            Assert.AreEqual(2d, rect.Rx);
            Assert.AreEqual(4d, rect.Ry);
        }
    }

    [TestMethod]
    [DataRow("M -1e308 0 L 1e308 0")]
    [DataRow("M 0 0 Q 1e308 0 10 10")]
    [DataRow("M 0 0 C 1e308 0 0 0 10 10")]
    [DataRow("M 0 0 A 1e-300 1e-300 0 0 1 1e308 0")]
    [DataRow("M 1e308 0 l 1e308 0")]
    public void ExtremePathCoordinates_DoNotProduceNonfiniteBounds(string path)
    {
        Assert.IsNull(new SvgPath { D = path }.GetBoundingBox());
    }

    [TestMethod]
    public void OversizedPathAndPointList_AreRejected()
    {
        var path = "M 0 0 " + string.Concat(Enumerable.Repeat("L 1 1 ", 100000));
        Assert.IsFalse(SvgPathGeometry.TryParse(path, out _));
        var points = string.Concat(Enumerable.Repeat("1 1 ", 100001));
        Assert.IsNull(new SvgPolyline { Points = points }.GetBoundingBox());
    }

    [TestMethod]
    public void PointTransformOverflow_RejectsWholeEdit()
    {
        var polygon = new SvgPolygon { Points = "0 0 1e308 1" };
        Assert.ThrowsExactly<FormatException>(() =>
            polygon.WithResize(new BoundingBox(0, 0, 1, 1), new BoundingBox(0, 0, 10, 1)));
        Assert.AreEqual("0 0 1e308 1", polygon.Points);
    }
}
