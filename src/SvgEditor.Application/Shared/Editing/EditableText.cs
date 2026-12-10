using System.Xml;

namespace SvgEditor.Web.Shared.Editing;

internal static class EditableText
{
    public static string Validate(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4096)
            throw new ArgumentException("Text must contain between 1 and 4096 characters.");
        return XmlConvert.VerifyXmlChars(text);
    }
}
