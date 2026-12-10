using System.Xml.Linq;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Mediator;
using SvgEditor.Web.Shared.Security;

namespace SvgEditor.Web.Features.IO.ImportSvg;

public sealed class ImportSvgHandler : IRequestHandler<ImportSvgCommand, SvgDocument>
{
    private static readonly XNamespace SvgNs = "http://www.w3.org/2000/svg";

    public Task<SvgDocument> Handle(ImportSvgCommand request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var xDoc = BoundedSvgXml.Parse(request.SvgContent);
        var root = xDoc.Root ?? throw new InvalidOperationException("Invalid SVG: no root element.");
        if (root.Name.LocalName != "svg" ||
            (root.Name.Namespace != SvgNs && root.Name.Namespace != XNamespace.None))
            throw new InvalidOperationException("Invalid SVG: expected an SVG root element.");

        var attrs = root.Attributes()
            .Where(a => !a.IsNamespaceDeclaration)
            .ToDictionary(a => a.Name.LocalName, a => a.Value);

        attrs.TryGetValue("viewBox", out var viewBox);

        double.TryParse(attrs.GetValueOrDefault("width"), System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var width);
        double.TryParse(attrs.GetValueOrDefault("height"), System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var height);

        // Capture XML comments that appear before the root <svg> element in the document prolog
        var prologComments = xDoc.Nodes()
            .TakeWhile(n => n != root)
            .OfType<XComment>()
            .Select(c => c.Value)
            .ToList();

        // Parse child nodes of the root element, preserving comments in their original positions
        var elements = root.Nodes()
            .Select(node => node switch
            {
                XElement el => ParseElement(el),
                XComment comment => (SvgElement)new SvgComment { Text = comment.Value },
                _ => null
            })
            .Where(e => e is not null)
            .Select(e => e!)
            .ToList();

        var document = new SvgDocument
        {
            ViewBox = viewBox,
            Width = width,
            Height = height,
            Elements = elements,
            Attributes = attrs,
            PrologComments = prologComments
        };

        return Task.FromResult(document);
    }

    private static SvgElement? ParseElement(XElement el)
    {
        var localName = el.Name.LocalName;
        var attrs = el.Attributes()
            .Where(a => !a.IsNamespaceDeclaration)
            .ToDictionary(a => a.Name.LocalName, a => a.Value);

        // Assign a stable ID if none present
        if (!attrs.TryGetValue("data-element-id", out var id) || string.IsNullOrEmpty(id))
        {
            id = Guid.NewGuid().ToString();
            attrs["data-element-id"] = id;
        }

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
            "text" => new SvgText
            {
                Id = id,
                Attributes = attrs,
                Content = el.Value
            },
            "g" => new SvgGroup
            {
                Id = id,
                Attributes = attrs,
                Children = el.Elements()
                    .Select(ParseElement)
                    .Where(e => e is not null)
                    .Select(e => e!)
                    .ToList()
            },
            _ => new SvgUnknown(localName)
            {
                Id = id,
                Attributes = attrs,
                InnerXml = string.Concat(el.Nodes().Select(n => n.ToString()))
            }
        };
    }
}
