using System.Xml.Linq;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SvgEditor.Core.Connectors;
using SvgEditor.Core.Layers;
using SvgEditor.Web.Features.Canvas.CanvasPage;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Features.Layers.LayersPanel;
using SvgEditor.Web.Features.Styling.StylePanel;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Tests.Features.Canvas.Components;

[TestClass]
public sealed class ComponentRenderingTests
{
    // Use the actual Razor components on the native ASP.NET Core renderer.
    // These are static rendering tests; browser tests cover event dispatch,
    // JS interop, OnAfterRender and the published WebAssembly application.
    private static async Task<string> RenderAsync<TComponent>(
        Dictionary<string, object?>? parameters = null,
        EditorState? state = null) where TComponent : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(state ?? new EditorState());
        services.AddMediator(typeof(EditorState).Assembly);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<TComponent>(
                ParameterView.FromDictionary(parameters ?? []));
            return root.ToHtmlString();
        });
    }

    private static async Task<XElement> RenderElementAsync(SvgElement element)
    {
        var html = await RenderAsync<SvgElementRenderer>(new()
        {
            [nameof(SvgElementRenderer.Element)] = element
        });
        return XElement.Parse("<svg>" + html + "</svg>");
    }

    private static async Task<XElement> RenderSelectionAsync(SvgDocument document, params SvgElement[] selection)
    {
        var html = await RenderAsync<SelectionDecorator>(new()
        {
            [nameof(SelectionDecorator.Document)] = document,
            [nameof(SelectionDecorator.Elements)] = selection
        });
        return XElement.Parse("<svg>" + html + "</svg>");
    }

    [TestMethod]
    [DataRow("rect", 1)]
    [DataRow("circle", 1)]
    [DataRow("ellipse", 1)]
    [DataRow("line", 2)]
    [DataRow("polyline", 2)]
    [DataRow("polygon", 1)]
    [DataRow("path", 2)]
    [DataRow("image", 1)]
    public async Task TypedElements_EmitOnlyExpectedNodesAndInertAttributes(string tag, int count)
    {
        var attrs = new Dictionary<string, string>
        {
            ["stroke"] = "#123456",
            ["onclick"] = "alert(1)",
            ["id"] = "source-id"
        };
        SvgElement element = tag switch
        {
            "rect" => new SvgRect { Id = "shape", Attributes = attrs, X = 10, Y = 20, Width = 30, Height = 40 },
            "circle" => new SvgCircle { Id = "shape", Attributes = attrs, Cx = 30, Cy = 40, R = 15 },
            "ellipse" => new SvgEllipse { Id = "shape", Attributes = attrs, Cx = 30, Cy = 40, Rx = 15, Ry = 10 },
            "line" => new SvgLine { Id = "shape", Attributes = attrs, X1 = 10, Y1 = 20, X2 = 30, Y2 = 40 },
            "polyline" => new SvgPolyline { Id = "shape", Attributes = attrs, Points = "0,0 10,20 30,40" },
            "polygon" => new SvgPolygon { Id = "shape", Attributes = attrs, Points = "0,0 10,20 30,40" },
            "path" => new SvgPath { Id = "shape", Attributes = attrs, D = "M 10 20 L 30 40" },
            "image" => new SvgImage { Id = "shape", Attributes = attrs, X = 10, Y = 20, Width = 30, Height = 40 },
            _ => throw new ArgumentOutOfRangeException(nameof(tag))
        };
        var root = await RenderElementAsync(element);
        var nodes = root.Elements().ToArray();
        Assert.HasCount(count, nodes);
        foreach (var node in nodes)
        {
            Assert.AreEqual(tag, node.Name.LocalName);
            Assert.AreEqual("shape", node.Attribute("data-element-id")?.Value);
            Assert.IsNull(node.Attribute("onclick"));
        }

        Assert.AreEqual("#123456", nodes[^1].Attribute("stroke")?.Value);
        Assert.AreEqual("svg-editor-document-source-id", nodes[^1].Attribute("id")?.Value);
        if (count == 2)
        {
            Assert.AreEqual("transparent", nodes[0].Attribute("stroke")?.Value);
            Assert.AreEqual("stroke", nodes[0].Attribute("pointer-events")?.Value);
            Assert.IsNull(nodes[0].Attribute("id"));
        }
        Assert.AreEqual("alert(1)", element.Attributes["onclick"]);
    }

    [TestMethod]
    public async Task TextContent_IsTextNotExecutableMarkup()
    {
        const string content = "<script>unsafe()</script> & text";
        var root = await RenderElementAsync(new SvgText { Id = "label", X = 10, Y = 20, Content = content });
        var text = root.Elements("text").Single();
        Assert.AreEqual(content, text.Value);
        Assert.IsEmpty(text.Elements());
        Assert.AreEqual("label", text.Attribute("data-element-id")?.Value);
    }

    [TestMethod]
    public async Task Groups_RenderChildrenInSourceOrderAndRetainSafeTransform()
    {
        var group = new SvgGroup
        {
            Id = "group",
            Attributes = new() { ["transform"] = "translate(10,20)" },
            Children =
            [
                new SvgRect { Id = "a", Width = 10, Height = 20 },
                new SvgComment { Text = "not a rendered node" },
                new SvgText { Id = "b", Content = "label" }
            ]
        };
        var root = await RenderElementAsync(group);
        var rendered = root.Elements("g").Single();
        Assert.AreEqual("translate(10,20)", rendered.Attribute("transform")?.Value);
        CollectionAssert.AreEqual(new[] { "a", "b" },
            rendered.Elements().Select(node => node.Attribute("data-element-id")?.Value).ToArray());
        Assert.IsEmpty(rendered.Nodes().OfType<XComment>());
    }

    [TestMethod]
    public async Task OpaqueDefinitions_RenderSanitizedNestedNodesAndLocalReferences()
    {
        var defs = new SvgUnknown("defs")
        {
            InnerXml = """
                <marker id="arrow" markerWidth="10" markerHeight="7">
                    <path d="M 0 0 L 10 3 L 0 7 Z" onload="unsafe()"/>
                    <script>unsafe()</script>
                    <foreignObject><p>blocked</p></foreignObject>
                </marker>
                <use href="#arrow" />
                <desc>A &amp; B</desc>
                """
        };
        var root = await RenderElementAsync(defs);
        var rendered = root.Elements("defs").Single();
        var marker = rendered.Elements("marker").Single();
        Assert.AreEqual("svg-editor-document-arrow", marker.Attribute("id")?.Value);
        Assert.HasCount(1, marker.Elements());
        Assert.IsNull(marker.Elements("path").Single().Attribute("onload"));
        Assert.AreEqual("#svg-editor-document-arrow", rendered.Elements("use").Single().Attribute("href")?.Value);
        Assert.AreEqual("A & B", rendered.Elements("desc").Single().Value);
        Assert.IsEmpty(rendered.Descendants("script"));
        Assert.IsEmpty(rendered.Descendants("foreignObject"));
    }

    [TestMethod]
    [DataRow("script", "unsafe()")]
    [DataRow("foreignObject", "<p>unsafe</p>")]
    [DataRow("defs", "<marker>")]
    public async Task RestrictedOrMalformedOpaqueContent_RendersNoNodes(string tag, string content)
    {
        var root = await RenderElementAsync(new SvgUnknown(tag) { InnerXml = content });
        Assert.IsEmpty(root.Elements());
    }

    [TestMethod]
    public async Task Selection_UsesDocumentBoundsAndEightHandlePositions()
    {
        var element = new SvgRect { Id = "rect", X = 10, Y = 20, Width = 60, Height = 30 };
        var document = new SvgDocument { Elements = [element] };
        var root = await RenderSelectionAsync(document, element);
        var handles = root.Elements("rect").Where(node => node.Attribute("data-resize-handle") is not null).ToArray();
        Assert.HasCount(8, handles);
        CollectionAssert.AreEquivalent(new[] { "nw", "n", "ne", "e", "se", "s", "sw", "w" },
            handles.Select(node => node.Attribute("data-resize-handle")?.Value).ToArray());
        var border = root.Elements("rect").Single(node => node.Attribute("data-resize-handle") is null);
        Assert.AreEqual("6", border.Attribute("x")?.Value);
        Assert.AreEqual("16", border.Attribute("y")?.Value);
        Assert.AreEqual("68", border.Attribute("width")?.Value);
        Assert.AreEqual("38", border.Attribute("height")?.Value);
        var se = handles.Single(node => node.Attribute("data-resize-handle")?.Value == "se");
        Assert.AreEqual("70", se.Attribute("x")?.Value);
        Assert.AreEqual("50", se.Attribute("y")?.Value);
    }

    [TestMethod]
    public async Task Selection_EmptyOrUnboundedContentHasNoDecorations()
    {
        var opaque = new SvgUnknown("defs");
        var document = new SvgDocument { Elements = [opaque] };
        Assert.IsEmpty((await RenderSelectionAsync(document)).Elements());
        Assert.IsEmpty((await RenderSelectionAsync(document, opaque)).Elements());
    }

    [TestMethod]
    public async Task Selection_DerivedConnectorAloneCannotBeResized()
    {
        var a = new SvgRect { Id = "a", X = 10, Y = 20, Width = 60, Height = 30 };
        var b = new SvgRect { Id = "b", X = 180, Y = 20, Width = 60, Height = 30 };
        var connector = new SvgPath { Id = "connector" };
        ConnectorMetadata.WriteConnector(connector, new ConnectorDefinition("a", "b"));
        var document = new SvgDocument { Elements = [a, b, connector] };
        ConnectorGraph.Refresh(document);
        var actual = document.FindById("connector")!;

        var connectorOnly = await RenderSelectionAsync(document, actual);
        Assert.HasCount(1, connectorOnly.Elements("rect"));
        Assert.IsNull(connectorOnly.Elements("rect").Single().Attribute("data-resize-handle"));

        var mixed = await RenderSelectionAsync(document, a, actual);
        var border = mixed.Elements("rect").Single(node => node.Attribute("data-resize-handle") is null);
        Assert.AreEqual("68", border.Attribute("width")?.Value);
        Assert.HasCount(8, mixed.Elements("rect").Where(node => node.Attribute("data-resize-handle") is not null));
    }

    [TestMethod]
    [DataRow("#ABC", "#aabbcc")]
    [DataRow("#A1B2C3", "#a1b2c3")]
    [DataRow("red", "#000000")]
    [DataRow("rgb(1,2,3)", "#000000")]
    public async Task StylePanel_ProjectsForegroundIntoColorInput(string color, string expected)
    {
        var state = new EditorState
        {
            Document = new SvgDocument
            {
                Elements = [new SvgLine { Id = "line", Attributes = new() { ["stroke"] = color } }]
            }
        };
        state.SelectedElementIds = ["line"];
        var html = await RenderAsync<StylePanel>(state: state);
        Assert.Contains("type=\"color\"", html);
        Assert.Contains("value=\"" + expected + "\"", html);
    }

    [TestMethod]
    public async Task StylePanel_NoSelectionDoesNotRenderColorControl()
    {
        var html = await RenderAsync<StylePanel>();
        Assert.DoesNotContain("type=\"color\"", html);
    }

    [TestMethod]
    public async Task LayerPanel_DisplaysNamesAsTextAndOmitsOpaqueNodes()
    {
        var layer = new SvgGroup
        {
            Id = "layer",
            Attributes = new()
            {
                [LayerPolicy.LayerAttribute] = "1",
                [LayerPolicy.NameAttribute] = "<unsafe>",
                [LayerPolicy.LockedAttribute] = "true"
            },
            Children = [new SvgRect { Id = "child", Width = 20, Height = 20 }]
        };
        var state = new EditorState
        {
            Document = new SvgDocument
            {
                Elements = [layer, new SvgUnknown("defs") { Id = "opaque" }]
            }
        };
        var html = await RenderAsync<LayersPanel>(state: state);
        Assert.Contains("data-layer-row=\"layer\"", html);
        Assert.Contains("data-layer-row=\"child\"", html);
        Assert.DoesNotContain("data-layer-row=\"opaque\"", html);
        Assert.Contains("&lt;unsafe&gt;", html);
        Assert.DoesNotContain("<unsafe>", html);
        Assert.Contains("Unlock", html);
        Assert.DoesNotContain("Rotation delta", html);
    }
}
