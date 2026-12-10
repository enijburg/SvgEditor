using SvgEditor.Core.Connectors;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Mediator;
using SvgEditor.Web.Shared.Security;

namespace SvgEditor.Web.Features.IO.ExportSvg;

public sealed class ExportSvgHandler : IRequestHandler<ExportSvgCommand, string>
{
    private static readonly XNamespace SvgNs = SvgXmlNames.SvgNamespace;

    public Task<string> Handle(ExportSvgCommand request, CancellationToken cancellationToken = default)
    {
        request.Document.ValidateIdentity();
        var doc = request.Document.DeepClone();
        ConnectorGraph.Refresh(doc);
        cancellationToken.ThrowIfCancellationRequested();

        var root = new XElement(SvgNs + "svg");
        SvgXmlNames.WriteAttributes(root, doc.Attributes);

        if (root.Attribute("viewBox") is null && doc.ViewBox is not null)
            root.SetAttributeValue("viewBox", doc.ViewBox);
        if (root.Attribute("width") is null && doc.Width > 0 && double.IsFinite(doc.Width))
            root.SetAttributeValue("width", doc.Width.ToString(CultureInfo.InvariantCulture));
        if (root.Attribute("height") is null && doc.Height > 0 && double.IsFinite(doc.Height))
            root.SetAttributeValue("height", doc.Height.ToString(CultureInfo.InvariantCulture));

        foreach (var element in doc.Elements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            root.Add(ElementToXml(element));
        }

        var xDoc = new XDocument(new XDeclaration("1.0", "utf-8", null));
        foreach (var text in doc.PrologComments)
            xDoc.Add(new XComment(text));
        xDoc.Add(root);
        foreach (var text in doc.EpilogComments)
            xDoc.Add(new XComment(text));

        var sb = new StringBuilder();
        using (var writer = XmlWriter.Create(sb, new XmlWriterSettings
        {
            Indent = true, IndentChars = "  ", OmitXmlDeclaration = true,
            NewLineHandling = NewLineHandling.Entitize
        }))
        {
            xDoc.Save(writer);
        }

        return Task.FromResult(sb.ToString());
    }

    private static XNode ElementToXml(SvgElement element)
    {
        if (element is SvgComment comment)
            return new XComment(comment.Text);

        var name = element is SvgUnknown unknownElement
            ? XName.Get(unknownElement.Tag, unknownElement.NamespaceUri)
            : SvgNs + element.Tag;
        var el = new XElement(name);
        SvgXmlNames.WriteAttributes(el, element.Attributes);
        el.SetAttributeValue("data-element-id", element.Id);

        switch (element)
        {
            case SvgText text:
                el.Value = text.Content;
                break;
            case SvgGroup group:
                foreach (var child in group.Children)
                    el.Add(ElementToXml(child));
                break;
            case SvgUnknown unknown when !string.IsNullOrEmpty(unknown.InnerXml):
                // Malformed fragments must fail explicitly instead of dropping source data.
                foreach (var node in SvgXmlNames.ParseFragment(unknown.InnerXml).Nodes())
                    el.Add(node);
                break;
        }

        return el;
    }
}
