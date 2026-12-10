using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using SvgEditor.Web.Features.Canvas.CanvasPage;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.IO.ExportSvg;
using SvgEditor.Web.Features.IO.ImportSvg;
using SvgEditor.Web.Shared.Storage;
using SvgEditor.Web.Tests.Fakes;

namespace SvgEditor.Web.Tests.Features.IO;

[TestClass]
public sealed class DocumentPersistenceTests
{
    private static readonly ImportSvgHandler Import = new();
    private static readonly ExportSvgHandler Export = new();
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";
    private static readonly XNamespace Metadata = "urn:svg-editor:metadata";

    [TestMethod]
    public async Task StorageRoundtrip_RestoresEveryElementTypeAndStableIdentity()
    {
        var doc = new SvgDocument
        {
            ViewBox = "0 0 100 200",
            Width = 100,
            Height = 200,
            Attributes = new() { ["version"] = "1.1" },
            PrologComments = ["before"],
            EpilogComments = ["after"],
            Elements =
            [
                new SvgRect { Id = "rect", Attributes = new() { ["x"] = "1cm", ["width"] = "20" } },
                new SvgCircle(), new SvgEllipse(), new SvgLine(), new SvgPolyline(),
                new SvgPolygon(), new SvgPath(), new SvgImage(),
                new SvgText { Content = "Text & symbols", Attributes = new() { ["x"] = "15" } },
                new SvgGroup { Children = [new SvgComment { Text = "nested" }, new SvgRect()] },
                new SvgUnknown("metadata") { NamespaceUri = "urn:example", InnerXml = "<entry xmlns='urn:example'/>" },
                new SvgComment { Text = "root" }
            ]
        };
        var storage = new InMemoryStorageService();
        await storage.SetAsync(StorageKeys.ActiveDocument, doc);
        var restored = await storage.GetAsync<SvgDocument>(StorageKeys.ActiveDocument);
        Assert.IsNotNull(restored);
        Assert.AreEqual(doc.Elements.Count, restored.Elements.Count);
        for (var index = 0; index < doc.Elements.Count; index++)
        {
            Assert.AreEqual(doc.Elements[index].GetType(), restored.Elements[index].GetType());
            Assert.AreEqual(doc.Elements[index].Id, restored.Elements[index].Id);
        }

        Assert.AreEqual("1cm", restored.Elements[0].Attributes["x"]);
        Assert.AreEqual("Text & symbols", ((SvgText)restored.Elements[8]).Content);
        Assert.AreEqual("nested", ((SvgComment)((SvgGroup)restored.Elements[9]).Children[0]).Text);
        var unknown = (SvgUnknown)restored.Elements[10];
        Assert.AreEqual("urn:example", unknown.NamespaceUri);
        Assert.AreEqual("<entry xmlns='urn:example'/>", unknown.InnerXml);
        Assert.AreEqual("before", restored.PrologComments[0]);
        Assert.AreEqual("after", restored.EpilogComments[0]);
        Assert.AreEqual("root", ((SvgComment)restored.Elements[11]).Text);
    }

    [TestMethod]
    public async Task ImportStoreEditExport_PreservesExpandedNamesRichContentAndComments()
    {
        const string input = """
            <!-- before -->
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:m="urn:svg-editor:metadata"
                 xmlns:xlink="http://www.w3.org/1999/xlink" width="100%" viewBox="0 0 100 100">
              <g>
                <!-- nested -->
                <rect data-element-id="editable" x="10" y="20" width="25" height="30" m:x="metadata"/>
                <image href="#local" xlink:href="#legacy"/>
                <text x="5">alpha <tspan fill="red">beta &amp; gamma</tspan> delta</text>
                <m:payload m:type="m:record"><m:item>data</m:item></m:payload>
                <rect x="1"><title>Descriptive title</title></rect>
              </g>
            </svg>
            <!-- after -->
            """;
        var imported = await Import.Handle(new ImportSvgCommand(input));
        var stored = StorageJson.Serialize(imported);
        var restored = StorageJson.Deserialize<SvgDocument>(stored);
        Assert.IsNotNull(restored);
        var editable = restored.FindById("editable");
        Assert.IsNotNull(editable);
        var updated = restored.DeepClone().ReplaceElement(editable.WithOffset(5, 6));
        var output = await Export.Handle(new ExportSvgCommand(updated));
        var xml = XDocument.Parse(output, LoadOptions.PreserveWhitespace);
        Assert.IsNotNull(xml.Root);
        Assert.AreEqual("100%", xml.Root.Attribute("width")?.Value);
        var rect = xml.Descendants(Svg + "rect").First();
        Assert.AreEqual("15", rect.Attribute("x")?.Value);
        Assert.AreEqual("metadata", rect.Attribute(Metadata + "x")?.Value);
        var image = xml.Descendants(Svg + "image").Single();
        Assert.AreEqual("#local", image.Attribute("href")?.Value);
        Assert.AreEqual("#legacy", image.Attribute(XLink + "href")?.Value);
        var text = xml.Descendants(Svg + "text").Single();
        Assert.AreEqual("alpha beta & gamma delta", text.Value);
        Assert.AreEqual("red", text.Element(Svg + "tspan")?.Attribute("fill")?.Value);
        var metadata = xml.Descendants(Metadata + "payload").Single();
        Assert.AreEqual("m:record", metadata.Attribute(Metadata + "type")?.Value);
        Assert.AreEqual(Metadata, metadata.GetNamespaceOfPrefix("m"));
        Assert.AreEqual("data", metadata.Element(Metadata + "item")?.Value);
        Assert.AreEqual("Descriptive title", xml.Descendants(Svg + "title").Single().Value);
        Assert.IsTrue(xml.DescendantNodes().OfType<XComment>().Any(comment => comment.Value.Contains("nested", StringComparison.Ordinal)));
        Assert.IsTrue(xml.Nodes().OfType<XComment>().Any(comment => comment.Value.Contains("before", StringComparison.Ordinal)));
        Assert.IsTrue(xml.Nodes().OfType<XComment>().Any(comment => comment.Value.Contains("after", StringComparison.Ordinal)));
        var reimported = await Import.Handle(new ImportSvgCommand(output));
        Assert.IsNotNull(reimported.FindById("editable"));
    }

    [TestMethod]
    public async Task ForeignNamespaceWithSvgLocalName_IsPreservedButNotRendered()
    {
        const string input = """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:foreign="urn:foreign">
                <foreign:rect width="100" />
            </svg>
            """;
        var doc = await Import.Handle(new ImportSvgCommand(input));
        var foreign = doc.Elements.Single() as SvgUnknown;
        Assert.IsNotNull(foreign);
        Assert.AreEqual("urn:foreign", foreign.NamespaceUri);
        Assert.IsNull(SvgRenderPolicy.ProjectUnknown(foreign));
        Assert.IsTrue(SvgRenderPolicy.HasRestrictedContent(doc));
        var output = XDocument.Parse(await Export.Handle(new ExportSvgCommand(doc)));
        Assert.HasCount(1, output.Descendants(XName.Get("rect", "urn:foreign")));
    }

    [TestMethod]
    public async Task NamespacedXLinkHref_IsSafelyProjectedWithoutChangingSource()
    {
        var doc = await Import.Handle(new ImportSvgCommand("""
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink">
                <image xlink:href="#picture"/>
            </svg>
            """));
        var image = doc.Elements.Single();
        Assert.AreEqual("#svg-editor-document-picture", SvgRenderPolicy.AttributesFor(image)["href"]);
        Assert.AreEqual("#picture", image.Attributes[XLink.GetName("href").ToString()]);
    }

    [TestMethod]
    public async Task DuplicateEditorIds_AreRejected()
    {
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Import.Handle(new ImportSvgCommand("""
            <svg><rect data-element-id="same"/><g><circle data-element-id="same"/></g></svg>
            """)));
    }

    [TestMethod]
    public async Task UnsupportedDocumentProcessingInstruction_IsRejected()
    {
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Import.Handle(new ImportSvgCommand(
            "<?xml-stylesheet href='external.css' type='text/css'?><svg/>")));
    }

    [TestMethod]
    public async Task MalformedPreservedFragment_FailsExportRatherThanDroppingContent()
    {
        var doc = new SvgDocument { Elements = [new SvgUnknown("defs") { InnerXml = "<marker>" }] };
        await Assert.ThrowsExactlyAsync<XmlException>(() => Export.Handle(new ExportSvgCommand(doc)));
    }

    [TestMethod]
    public void LegacyShapeSnapshot_CanBeRestoredWithoutLosingAttributes()
    {
        const string json = """
            {"Elements":[{"Id":"rect-1","Tag":"rect","Attributes":{"x":"20","width":"30"}}]}
            """;
        var doc = StorageJson.Deserialize<SvgDocument>(json);
        Assert.IsNotNull(doc);
        Assert.IsInstanceOfType<SvgRect>(doc.Elements[0]);
        Assert.AreEqual("20", doc.Elements[0].Attributes["x"]);
    }

    [TestMethod]
    [DataRow("g")]
    [DataRow("text")]
    [DataRow("defs")]
    public void IncompleteLegacySnapshot_IsRejectedInsteadOfInventingMissingContent(string tag)
    {
        var json = JsonSerializer.Serialize(new
        {
            Elements = new[]
            {
                new { Id = "legacy", Tag = tag, Attributes = new Dictionary<string, string>() }
            }
        });
        Assert.ThrowsExactly<JsonException>(() => StorageJson.Deserialize<SvgDocument>(json));
    }

    [TestMethod]
    public void DuplicateStoredIds_AreRejected()
    {
        const string json = """
            {"Elements":[{"Id":"same","Tag":"rect","Attributes":{}},{"Id":"same","Tag":"circle","Attributes":{}}]}
            """;
        Assert.ThrowsExactly<JsonException>(() => StorageJson.Deserialize<SvgDocument>(json));
    }

    [TestMethod]
    public async Task NewElementIds_ArePreservedAcrossExportAndReimport()
    {
        var rect = new SvgRect { X = 5, Y = 6, Width = 10, Height = 10 };
        var doc = new SvgDocument { Width = 100, Height = 100, ViewBox = "0 0 100 100", Elements = [rect] };
        var imported = await Import.Handle(new ImportSvgCommand(await Export.Handle(new ExportSvgCommand(doc))));
        Assert.AreEqual(rect.Id, imported.Elements[0].Id);
        Assert.AreEqual(100, imported.Width);
        Assert.AreEqual("0 0 100 100", imported.ViewBox);
    }
}
