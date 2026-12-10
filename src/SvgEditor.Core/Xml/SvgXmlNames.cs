using System.Xml;
using System.Xml.Linq;

namespace SvgEditor.Web.Shared.Security;

/// <summary>Expanded XML names preserve namespace identity across the editor's attribute dictionaries.</summary>
public static class SvgXmlNames
{
    public const string SvgNamespace = "http://www.w3.org/2000/svg";
    public const string XLinkNamespace = "http://www.w3.org/1999/xlink";
    public const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";
    public const string XLinkHref = "{" + XLinkNamespace + "}href";

    public static bool IsNamespaceDeclaration(string name) =>
        name == "xmlns" || name.StartsWith("{" + XmlnsNamespace + "}", StringComparison.Ordinal);

    public static Dictionary<string, string> ReadAttributes(XElement element) =>
        element.Attributes().ToDictionary(attribute => attribute.Name.ToString(), attribute => attribute.Value,
            StringComparer.Ordinal);

    public static void WriteAttributes(XElement element, Dictionary<string, string> attributes)
    {
        foreach (var (name, value) in attributes)
            element.SetAttributeValue(XName.Get(name), value);
    }

    /// <summary>
    /// Serialize a fragment with the effective namespace bindings on every top-level child.
    /// QName values as well as element and attribute names keep their namespace context.
    /// </summary>
    public static string ReadInnerXml(XElement element)
    {
        var namespaces = element.AncestorsAndSelf().Reverse()
            .SelectMany(ancestor => ancestor.Attributes().Where(attribute => attribute.IsNamespaceDeclaration))
            .GroupBy(attribute => attribute.Name)
            .Select(group => group.Last())
            .ToArray();

        return string.Concat(element.Nodes().Select(node =>
        {
            if (node is not XElement child)
                return node.ToString(SaveOptions.DisableFormatting);
            var copy = new XElement(child);
            foreach (var declaration in namespaces)
            {
                if (copy.Attribute(declaration.Name) is null)
                    copy.Add(new XAttribute(declaration));
            }
            // An unqualified child in a non-SVG namespace must not acquire the
            // SVG namespace when later parsed inside the fragment wrapper.
            if (copy.Name.Namespace == XNamespace.None && copy.Attribute("xmlns") is null)
                copy.SetAttributeValue("xmlns", "");
            return copy.ToString(SaveOptions.DisableFormatting);
        }));
    }

    public static XElement ParseFragment(string innerXml)
    {
        var wrapper = BoundedSvgXml.Parse(
            "<wrapper xmlns='" + SvgNamespace + "' xmlns:xlink='" + XLinkNamespace + "'>" +
            innerXml + "</wrapper>").Root!;
        if (wrapper.Name != XName.Get("wrapper", SvgNamespace))
            throw new XmlException("Invalid SVG fragment wrapper.");
        return wrapper;
    }
}
