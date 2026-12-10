using SvgEditor.Core.Connectors;
using System.Globalization;
using System.Xml.Linq;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Mediator;
using SvgEditor.Web.Shared.Security;

namespace SvgEditor.Web.Features.IO.ImportSvg;

public sealed class ImportSvgHandler : IRequestHandler<ImportSvgCommand, SvgDocument>
{
    private static readonly XNamespace SvgNs = SvgXmlNames.SvgNamespace;

    public Task<SvgDocument> Handle(ImportSvgCommand request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var xDoc = BoundedSvgXml.Parse(request.SvgContent);
        var root = xDoc.Root ?? throw new InvalidOperationException("Invalid SVG: no root element.");
        if (root.Name.LocalName != "svg" ||
            (root.Name.Namespace != SvgNs && root.Name.Namespace != XNamespace.None))
            throw new InvalidOperationException("Invalid SVG: expected an SVG root element.");

        // Do not silently drop stylesheet processing instructions or other unsupported
        // top-level nodes. Unknown element content is preserved separately as XML.
        if (xDoc.Nodes().OfType<XProcessingInstruction>().Any())
            throw new InvalidOperationException("SVG document processing instructions are not supported.");

        var attrs = SvgXmlNames.ReadAttributes(root);
        var legacyNamespace = root.Name.Namespace == XNamespace.None;
        if (legacyNamespace)
            attrs.Remove("xmlns"); // Namespace-less legacy SVG is normalized to SVG on export.

        var document = new SvgDocument
        {
            ViewBox = attrs.GetValueOrDefault("viewBox"),
            Width = ReadDimension(attrs, "width"),
            Height = ReadDimension(attrs, "height"),
            Elements = ParseChildren(root, legacyNamespace, cancellationToken),
            Attributes = attrs,
            PrologComments = xDoc.Nodes().TakeWhile(node => node != root).OfType<XComment>()
                .Select(comment => comment.Value).ToList(),
            EpilogComments = xDoc.Nodes().SkipWhile(node => node != root).Skip(1).OfType<XComment>()
                .Select(comment => comment.Value).ToList()
        };

        document.ValidateIdentity();
        ConnectorGraph.Refresh(document);
        return Task.FromResult(document);
    }

    private static double ReadDimension(Dictionary<string, string> attrs, string name) =>
        double.TryParse(attrs.GetValueOrDefault(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        && double.IsFinite(value) && value >= 0 ? value : 0;

    private static List<SvgElement> ParseChildren(XElement parent, bool legacyNamespace, CancellationToken cancellationToken)
    {
        var children = new List<SvgElement>();
        foreach (var node in parent.Nodes())
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (node)
            {
                case XElement element:
                    children.Add(ParseElement(element, legacyNamespace, cancellationToken));
                    break;
                case XComment comment:
                    children.Add(new SvgComment { Text = comment.Value });
                    break;
                case XText text when string.IsNullOrWhiteSpace(text.Value):
                    break;
                default:
                    throw new InvalidOperationException("Unsupported content in an SVG document or group.");
            }
        }
        return children;
    }

    private static SvgElement ParseElement(XElement element, bool legacyNamespace, CancellationToken cancellationToken)
    {
        var localName = element.Name.LocalName;
        var attrs = SvgXmlNames.ReadAttributes(element);
        var namespaceUri = element.Name.NamespaceName;
        var isSvg = namespaceUri == SvgXmlNames.SvgNamespace ||
            (legacyNamespace && namespaceUri.Length == 0);
        if (legacyNamespace && isSvg)
        {
            namespaceUri = SvgXmlNames.SvgNamespace;
            if (attrs.GetValueOrDefault("xmlns") == "")
                attrs.Remove("xmlns");
        }

        if (!attrs.TryGetValue("data-element-id", out var id) || string.IsNullOrWhiteSpace(id))
            id = Guid.NewGuid().ToString();
        attrs["data-element-id"] = id;

        SvgUnknown PreserveSource() => new(localName)
        {
            Id = id,
            Attributes = attrs,
            NamespaceUri = namespaceUri,
            InnerXml = SvgXmlNames.ReadInnerXml(element)
        };

        if (!isSvg)
            return PreserveSource();

        if (localName == "g")
            return new SvgGroup
            {
                Id = id, Attributes = attrs,
                Children = ParseChildren(element, legacyNamespace, cancellationToken)
            };

        // Rich text and other structured shapes remain intact rather than losing
        // child elements, comments or CDATA. Their advanced editing is deferred.
        if (localName == "text")
        {
            if (element.Nodes().All(node => node is XText and not XCData))
                return new SvgText { Id = id, Attributes = attrs, Content = element.Value };
            return PreserveSource();
        }

        if (element.Nodes().Any(node => node is not XText text || node is XCData || !string.IsNullOrWhiteSpace(text.Value)))
            return PreserveSource();

        return localName switch
        {
            "rect" => new SvgRect { Id = id, Attributes = attrs },
            "circle" => new SvgCircle { Id = id, Attributes = attrs },
            "ellipse" => new SvgEllipse { Id = id, Attributes = attrs },
            "line" => new SvgLine { Id = id, Attributes = attrs },
            "polyline" => new SvgPolyline { Id = id, Attributes = attrs },
            "polygon" => new SvgPolygon { Id = id, Attributes = attrs },
            "path" => new SvgPath { Id = id, Attributes = attrs },
            "image" => new SvgImage { Id = id, Attributes = attrs },
            _ => PreserveSource()
        };
    }
}
