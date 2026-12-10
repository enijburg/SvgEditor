using System.Xml;
using System.Xml.Linq;

namespace SvgEditor.Web.Shared.Security;

/// <summary>Parse untrusted XML without external entities and with explicit resource limits.</summary>
public static class BoundedSvgXml
{
    public const int MaximumCharacters = 8 * 1024 * 1024;
    public const int MaximumDepth = 64;
    private const int MaximumNodes = 100_000;
    private const int MaximumAttributes = 128;

    public static XDocument Parse(string xml)
    {
        if (xml.Length > MaximumCharacters)
            throw new XmlException("SVG exceeds the supported document size.");

        // Check the nesting limit before constructing or recursively traversing the tree.
        using (var probe = CreateReader(xml))
        {
            var count = 0;
            while (probe.Read())
            {
                if (probe.Depth > MaximumDepth || ++count > MaximumNodes ||
                    probe.AttributeCount > MaximumAttributes)
                    throw new XmlException("SVG exceeds the supported XML complexity.");
            }
        }

        using var reader = CreateReader(xml);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static XmlReader CreateReader(string xml) => XmlReader.Create(
        new StringReader(xml),
        new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumCharacters,
            MaxCharactersFromEntities = 1024,
            CloseInput = true
        });
}
