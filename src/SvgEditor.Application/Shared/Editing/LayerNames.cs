using System.Xml;

namespace SvgEditor.Web.Shared.Editing;

internal static class LayerNames
{
    public static string Validate(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();
        if (name.Length > 80)
            throw new ArgumentException("Layer names are limited to 80 characters.");
        return XmlConvert.VerifyXmlChars(name);
    }
}
