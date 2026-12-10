using System.Xml;
using SvgEditor.Web.Features.Canvas.CanvasPage;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.IO.ImportSvg;
using SvgEditor.Web.Shared.Security;

namespace SvgEditor.Web.Tests.Features.Canvas.CanvasPage;

[TestClass]
public sealed class SvgRenderPolicyTests
{
    [TestMethod]
    public void ManagedAttributes_BlockActiveAndExternalContent_WithoutMutatingSource()
    {
        var element = new SvgRect
        {
            Id = "rect-1",
            Attributes = new Dictionary<string, string>
            {
                ["id"] = "app",
                ["width"] = "100",
                ["fill"] = "url(#gradient)",
                ["stroke"] = "url(https://example.invalid/stroke.svg#p)",
                ["onclick"] = "alert(1)",
                ["style"] = "fill:red;background-image:url(https://example.invalid/a)",
                ["data-element-id"] = "untrusted"
            }
        };

        var safe = SvgRenderPolicy.AttributesFor(element);
        Assert.AreEqual("svg-editor-document-app", safe["id"]);
        Assert.AreEqual("url(#svg-editor-document-gradient)", safe["fill"]);
        Assert.AreEqual("rect-1", safe["data-element-id"]);
        Assert.IsFalse(safe.ContainsKey("onclick"));
        Assert.IsFalse(safe.ContainsKey("stroke"));
        Assert.IsFalse(safe.ContainsKey("style"));
        Assert.IsTrue(element.Attributes.ContainsKey("onclick"));
        Assert.IsTrue(SvgRenderPolicy.HasRestrictedContent(new SvgDocument { Elements = [element] }));
    }

    [TestMethod]
    [DataRow("https://example.invalid/image.png")]
    [DataRow("//example.invalid/image.png")]
    [DataRow("relative.png")]
    [DataRow("javascript:alert(1)")]
    [DataRow("data:image/svg+xml;base64,PHN2Zy8+")]
    public void ExternalOrActiveImages_AreNotRendered(string href)
    {
        var image = new SvgImage { Attributes = new Dictionary<string, string> { ["href"] = href } };
        Assert.IsFalse(SvgRenderPolicy.AttributesFor(image).ContainsKey("href"));
    }

    [TestMethod]
    public void LocalReferencesAndRasterData_AreProjected()
    {
        var image = new SvgImage
        {
            Attributes = new Dictionary<string, string> { ["href"] = "data:image/png;base64,AAAA" }
        };
        Assert.AreEqual("data:image/png;base64,AAAA", SvgRenderPolicy.AttributesFor(image)["href"]);
        var use = new SvgUnknown("use")
        {
            Attributes = new Dictionary<string, string> { ["href"] = "#shape" }
        };
        var projected = SvgRenderPolicy.ProjectUnknown(use);
        Assert.IsNotNull(projected);
        Assert.AreEqual("#svg-editor-document-shape", projected.Attribute("href")?.Value);
    }

    [TestMethod]
    public void RawDefinitions_OnlyProjectInertNodesAndNamespacedLocalReferences()
    {
        var defs = new SvgUnknown("defs")
        {
            InnerXml = """
                <marker id="arrow" markerWidth="10" markerHeight="7">
                    <polygon points="0 0,10 3,0 7" fill="#333333" onload="alert(1)" />
                    <script>alert(1)</script>
                    <foreignObject><div xmlns="http://www.w3.org/1999/xhtml">unsafe</div></foreignObject>
                    <style>@import url(https://example.invalid/a);</style>
                </marker>
                <use xlink:href="#shape"/>
                <use href="https://example.invalid/a.svg#shape"/>
                <use href="#shape" xmlns="http://www.w3.org/1999/xhtml"/>
                """
        };
        var projected = SvgRenderPolicy.ProjectUnknown(defs);
        Assert.IsNotNull(projected);
        var marker = projected.Descendants().Single(e => e.Name.LocalName == "marker");
        Assert.AreEqual("svg-editor-document-arrow", marker.Attribute("id")?.Value);
        Assert.HasCount(1, marker.Elements());
        var polygon = marker.Elements().Single();
        Assert.AreEqual("#333333", polygon.Attribute("fill")?.Value);
        Assert.IsNull(polygon.Attribute("onload"));
        var uses = projected.Elements().Where(e => e.Name.LocalName == "use").ToArray();
        Assert.HasCount(2, uses);
        Assert.AreEqual("#svg-editor-document-shape", uses[0].Attribute("href")?.Value);
        Assert.IsNull(uses[1].Attribute("href"));
        Assert.IsTrue(SvgRenderPolicy.HasRestrictedContent(new SvgDocument { Elements = [defs] }));
    }

    [TestMethod]
    [DataRow("script")]
    [DataRow("foreignObject")]
    [DataRow("style")]
    [DataRow("animate")]
    [DataRow("a")]
    public void ActiveOrUnsupportedTags_AreNotProjected(string tag) =>
        Assert.IsNull(SvgRenderPolicy.ProjectUnknown(new SvgUnknown(tag)));

    [TestMethod]
    [DataRow("fill:u\\72l(https://example.invalid/a)")]
    [DataRow("fill:u/**/rl(https://example.invalid/a)")]
    [DataRow("fill:var(--external)")]
    [DataRow("fill:red;position:fixed")]
    public void UnsafeInlineCss_IsNotProjected(string style)
    {
        var rect = new SvgRect { Attributes = new Dictionary<string, string> { ["style"] = style } };
        Assert.IsFalse(SvgRenderPolicy.AttributesFor(rect).ContainsKey("style"));
    }

    [TestMethod]
    public void CommonPresentationAndHitAreaGeometry_ArePreserved()
    {
        var path = new SvgPath
        {
            Attributes = new Dictionary<string, string>
            {
                ["d"] = "M 10 20 L 30 40",
                ["transform"] = "translate(10,20) rotate(45)",
                ["marker-end"] = "url(#arrow)",
                ["style"] = "fill:none;stroke:#123456;stroke-width:2",
                ["id"] = "path"
            }
        };
        var safe = SvgRenderPolicy.AttributesFor(path);
        Assert.AreEqual("fill:none;stroke:#123456;stroke-width:2", safe["style"]);
        Assert.AreEqual("url(#svg-editor-document-arrow)", safe["marker-end"]);
        Assert.IsFalse(SvgRenderPolicy.HasRestrictedContent(new SvgDocument { Elements = [path] }));
        var hit = SvgRenderPolicy.HitAreaAttributesFor(path);
        Assert.AreEqual("translate(10,20) rotate(45)", hit["transform"]);
        Assert.AreEqual("transparent", hit["stroke"]);
        Assert.IsFalse(hit.ContainsKey("id"));
        Assert.IsFalse(hit.ContainsKey("style"));
        Assert.IsFalse(hit.ContainsKey("marker-end"));
    }

    [TestMethod]
    public void XmlReader_RejectsDtdAndExcessiveDepth()
    {
        Assert.ThrowsExactly<XmlException>(() =>
            BoundedSvgXml.Parse("<!DOCTYPE svg [<!ENTITY x 'test'>]><svg>&x;</svg>"));
        var nested = string.Concat(Enumerable.Repeat("<g>", 70)) + string.Concat(Enumerable.Repeat("</g>", 70));
        Assert.ThrowsExactly<XmlException>(() => BoundedSvgXml.Parse("<svg>" + nested + "</svg>"));
    }

    [TestMethod]
    public async Task Import_RejectsNonSvgRoot()
    {
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new ImportSvgHandler().Handle(new ImportSvgCommand("<html/>")));
    }
}
