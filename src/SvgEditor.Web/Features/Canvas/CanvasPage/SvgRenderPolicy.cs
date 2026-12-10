using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Security;

namespace SvgEditor.Web.Features.Canvas.CanvasPage;

/// <summary>
/// Projects SVG source into an inert, allowlisted rendering tree. Never interpret source
/// as HTML. References are rewritten to a document-specific DOM prefix; source attributes
/// remain unchanged. Unsupported constructs are omitted from the preview, not from storage.
/// </summary>
public static partial class SvgRenderPolicy
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";
    private const string IdPrefix = "svg-editor-document-";

    private static readonly HashSet<string> Tags = new(StringComparer.Ordinal)
    {
        "svg", "g", "rect", "circle", "ellipse", "line", "polyline", "polygon",
        "path", "image", "text", "tspan", "textPath", "defs", "marker",
        "linearGradient", "radialGradient", "stop", "clipPath", "mask", "pattern",
        "symbol", "use", "title", "desc"
    };

    private static readonly HashSet<string> Paints = new(StringComparer.Ordinal)
    {
        "fill", "stroke", "stop-color", "color"
    };

    private static readonly HashSet<string> References = new(StringComparer.Ordinal)
    {
        "marker-start", "marker-mid", "marker-end", "clip-path", "mask"
    };

    private static readonly HashSet<string> Transforms = new(StringComparer.Ordinal)
    {
        "transform", "gradientTransform", "patternTransform"
    };

    private static readonly HashSet<string> Presentation = new(StringComparer.Ordinal)
    {
        "fill", "stroke", "stop-color", "color", "fill-opacity", "stroke-opacity",
        "stroke-width", "stroke-dasharray", "stroke-dashoffset", "stroke-linecap",
        "stroke-linejoin", "stroke-miterlimit", "fill-rule", "clip-rule", "opacity",
        "stop-opacity", "font-family", "font-size", "font-weight", "font-style",
        "text-anchor", "text-decoration", "letter-spacing", "word-spacing",
        "dominant-baseline", "alignment-baseline", "baseline-shift",
        "marker-start", "marker-mid", "marker-end", "clip-path", "mask",
        "visibility", "display", "pointer-events", "vector-effect", "paint-order",
        "shape-rendering", "text-rendering", "image-rendering"
    };

    private static readonly HashSet<string> Geometry = new(StringComparer.Ordinal)
    {
        "x", "y", "x1", "y1", "x2", "y2", "cx", "cy", "r", "rx", "ry", "fx", "fy",
        "fr", "width", "height", "d", "points", "path", "pathLength", "viewBox",
        "preserveAspectRatio", "dx", "dy", "rotate", "textLength", "lengthAdjust",
        "startOffset", "method", "spacing", "side", "offset", "gradientUnits",
        "spreadMethod", "patternUnits", "patternContentUnits", "markerWidth",
        "markerHeight", "markerUnits", "refX", "refY", "orient", "clipPathUnits",
        "maskUnits", "maskContentUnits"
    };

    [GeneratedRegex(@"\A[-A-Za-z0-9_.:]+\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex LocalId();

    [GeneratedRegex(@"\Aurl\(\s*#([-A-Za-z0-9_.:]+)\s*\)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex LocalUrl();

    [GeneratedRegex(@"\A[\p{L}\p{N}.,+%#_ '\x22\t\r\n-]+\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex PlainValue();

    [GeneratedRegex(@"\A(?:#[A-Fa-f0-9]{3,8}|[A-Za-z]+|(?:rgb|rgba|hsl|hsla)\([0-9.,%+\s/-]+\))\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex ColorValue();

    [GeneratedRegex(@"\A\s*(?:(?:matrix|translate|scale|rotate|skewX|skewY)\s*\([0-9eE+.,\s-]+\)\s*,?\s*)+\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex TransformValue();

    [GeneratedRegex(@"\Adata:image/(?:png|jpeg|gif|webp);base64,[A-Za-z0-9+/]+={0,2}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex RasterData();

    public static Dictionary<string, object> AttributesFor(SvgElement element)
    {
        var attributes = FilterAttributes(element.Tag, element.Attributes);
        attributes["data-element-id"] = element.Id;
        return attributes;
    }

    public static Dictionary<string, object> HitAreaAttributesFor(SvgElement element)
    {
        var attributes = FilterAttributes(element.Tag, element.Attributes)
            .Where(pair => pair.Key is "d" or "points" or "x1" or "y1" or "x2" or "y2" or "transform")
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        attributes["data-element-id"] = element.Id;
        attributes["fill"] = "none";
        attributes["stroke"] = "transparent";
        attributes["stroke-width"] = "12";
        attributes["pointer-events"] = "stroke";
        return attributes;
    }

    public static XElement? ProjectUnknown(SvgUnknown element) => ProjectUnknown(element, out _);

    private static XElement? ProjectUnknown(SvgUnknown element, out bool restricted)
    {
        restricted = true;
        if (element.NamespaceUri != SvgXmlNames.SvgNamespace || !Tags.Contains(element.Tag))
            return null;

        var result = new XElement(Svg + element.Tag);
        var attributes = FilterAttributes(element.Tag, element.Attributes);
        restricted = HasFilteredAttributes(element.Attributes, attributes);
        foreach (var (name, value) in attributes)
            result.SetAttributeValue(name, value);
        result.SetAttributeValue("data-element-id", element.Id);

        if (string.IsNullOrEmpty(element.InnerXml))
            return result;

        try
        {
            var wrapper = SvgXmlNames.ParseFragment(element.InnerXml);
            foreach (var child in wrapper.Nodes())
                ProjectChild(child, result, ref restricted);
            return result;
        }
        catch (XmlException)
        {
            restricted = true;
            return null;
        }
    }

    private static void ProjectChild(XNode node, XElement parent, ref bool restricted)
    {
        if (node is XText text)
        {
            parent.Add(new XText(text.Value));
            return;
        }
        if (node is XComment)
            return;
        if (node is not XElement source ||
            (source.Name.Namespace != Svg && source.Name.Namespace != XNamespace.None) ||
            !Tags.Contains(source.Name.LocalName))
        {
            restricted = true;
            return;
        }

        var target = new XElement(Svg + source.Name.LocalName);
        var sourceAttributes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in source.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
                continue;
            var name = attribute.Name.Namespace == XLink && attribute.Name.LocalName == "href"
                ? "href"
                : attribute.Name.Namespace == XNamespace.None ? attribute.Name.LocalName : null;
            if (name is null || !sourceAttributes.TryAdd(name, attribute.Value))
                restricted = true;
        }

        var attributes = FilterAttributes(source.Name.LocalName, sourceAttributes);
        restricted |= HasFilteredAttributes(sourceAttributes, attributes);
        foreach (var (name, value) in attributes)
            target.SetAttributeValue(name, value);
        foreach (var child in source.Nodes())
            ProjectChild(child, target, ref restricted);
        parent.Add(target);
    }

    public static bool HasRestrictedContent(SvgDocument document)
    {
        // Root properties not used by the current renderer are not applied to the DOM.
        if (HasFilteredAttributes(document.Attributes, FilterAttributes("svg", document.Attributes)))
            return true;
        return document.Elements.Any(HasRestrictedElement);
    }

    private static bool HasRestrictedElement(SvgElement element)
    {
        if (element is SvgComment)
            return false;
        if (element is SvgUnknown unknown)
        {
            _ = ProjectUnknown(unknown, out var restricted);
            return restricted;
        }
        if (HasFilteredAttributes(element.Attributes, FilterAttributes(element.Tag, element.Attributes)))
            return true;
        return element is SvgGroup group && group.Children.Any(HasRestrictedElement);
    }

    private static bool HasFilteredAttributes(Dictionary<string, string> source, Dictionary<string, object> target) =>
        source.Keys.Any(key => key is not ("data-element-id" or "data-line-id") &&
            !SvgXmlNames.IsNamespaceDeclaration(key) &&
            (key == SvgXmlNames.XLinkHref
                ? source.ContainsKey("href") || !target.ContainsKey("href")
                : !target.ContainsKey(key)));

    private static Dictionary<string, object> FilterAttributes(string tag, Dictionary<string, string> source)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (name, rawValue) in source)
        {
            var projectedName = name;
            if (name == SvgXmlNames.XLinkHref)
            {
                if (source.ContainsKey("href"))
                    continue;
                projectedName = "href";
            }

            if (TryProjectAttribute(tag, projectedName, rawValue, out var value))
                result[projectedName] = value;
        }
        return result;
    }

    private static bool TryProjectAttribute(string tag, string name, string rawValue, out string value)
    {
        value = rawValue.Trim();
        if (value.Length == 0)
            return false;

        if (name == "id")
        {
            if (!LocalId().IsMatch(value)) return false;
            value = IdPrefix + value;
            return true;
        }

        if (name == "href")
        {
            if (tag is not ("use" or "image" or "textPath" or "linearGradient" or "radialGradient" or "pattern"))
                return false;
            if (value.StartsWith('#') && LocalId().IsMatch(value[1..]))
            {
                value = "#" + IdPrefix + value[1..];
                return true;
            }
            return tag == "image" && value.Length <= BoundedSvgXml.MaximumCharacters && RasterData().IsMatch(value);
        }

        if (name == "style")
            return TryProjectStyle(value, out value);

        if (Paints.Contains(name) || References.Contains(name))
        {
            var match = LocalUrl().Match(value);
            if (match.Success && name != "color" && name != "stop-color")
            {
                value = "url(#" + IdPrefix + match.Groups[1].Value + ")";
                return true;
            }
            return Paints.Contains(name) ? ColorValue().IsMatch(value) : value == "none";
        }

        if (Transforms.Contains(name))
            return TransformValue().IsMatch(value);

        // A closed set of inert SVG geometry/presentation attributes, with no CSS
        // functions, escapes, delimiters, comments, protocols, or external URLs.
        return (Geometry.Contains(name) || Presentation.Contains(name)) && PlainValue().IsMatch(value);
    }

    private static bool TryProjectStyle(string raw, out string value)
    {
        var declarations = new List<string>();
        foreach (var declaration in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = declaration.IndexOf(':');
            if (separator <= 0)
            {
                value = "";
                return false;
            }
            var name = declaration[..separator].Trim().ToLowerInvariant();
            if (!Presentation.Contains(name) ||
                !TryProjectAttribute("", name, declaration[(separator + 1)..], out var safe))
            {
                value = "";
                return false;
            }
            declarations.Add(name + ":" + safe);
        }
        value = string.Join(";", declarations);
        return declarations.Count > 0;
    }
}
