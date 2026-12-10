using System.Globalization;
using System.Xml.Linq;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Security;

namespace SvgEditor.Web.Shared.Editing;

internal static class DocumentStyleEdits
{
    private static readonly XNamespace SvgNs = SvgXmlNames.SvgNamespace;
    private static readonly string[] MarkerAttributes = ["marker-start", "marker-mid", "marker-end"];

    public static SvgDocument SetForeground(SvgDocument document, IReadOnlyCollection<string> ids, string color) =>
        SetColor(document, ids, color, strokeWidth: null);

    public static SvgDocument SetStroke(SvgDocument document, string id, string color, double width)
    {
        if (!double.IsFinite(width) || width < 0)
            throw new ArgumentException("Stroke width must be finite and non-negative.");
        return SetColor(document, [id], color, width, forceStroke: true);
    }

    public static SvgDocument SetStrokeColor(SvgDocument document, IReadOnlyCollection<string> ids, string color) =>
        SetColor(document, ids, color, strokeWidth: null, forceStroke: true);

    internal static void RequirePresentationAttribute(SvgElement element, string property)
    {
        if (element.Attributes.GetValueOrDefault("style", "").Split(';')
            .Any(part => string.Equals(part.Split(':', 2)[0].Trim(), property, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"'{property}' is controlled by imported inline CSS.");
    }

    private static SvgDocument SetColor(SvgDocument document, IReadOnlyCollection<string> ids, string color,
        double? strokeWidth, bool forceStroke = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(color);
        var selected = ids.Distinct(StringComparer.Ordinal)
            .Select(id => DocumentEdits.RequireElement(document, id)).ToList();
        var markerIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var element in selected)
        {
            var attribute = forceStroke ? "stroke" : element.GetForegroundColorAttribute();
            RequirePresentationAttribute(element, attribute);
            if (strokeWidth.HasValue)
                RequirePresentationAttribute(element, "stroke-width");
            element.Attributes[attribute] = color;
            if (strokeWidth.HasValue)
                element.Attributes["stroke-width"] = strokeWidth.Value.ToString(CultureInfo.InvariantCulture);
            CollectReferencedMarkerIds(element, markerIds);
        }

        if (markerIds.Count == 0)
            return document;

        var shared = FindSharedMarkerIds(document.Elements, markerIds, ids);
        if (shared.Count > 0)
        {
            var mapping = CloneSharedMarkers(document.Elements, shared);
            foreach (var element in selected)
                RemapMarkerReferences(element, mapping);

            UpdateMarkerColors(document.Elements, new HashSet<string>(mapping.Values, StringComparer.Ordinal), color);
            markerIds.ExceptWith(shared);
        }

        if (markerIds.Count > 0)
            UpdateMarkerColors(document.Elements, markerIds, color);

        return document;
    }

    internal static void CollectReferencedMarkerIds(SvgElement element, HashSet<string> markerIds)
    {
        foreach (var key in MarkerAttributes)
        {
            if (element.Attributes.TryGetValue(key, out var value))
            {
                var id = ParseUrlReference(value);
                if (!string.IsNullOrEmpty(id))
                    markerIds.Add(id);
            }
        }
    }

    internal static string? ParseUrlReference(string value)
    {
        // Parses "url(#id)" → "id"
        var trimmed = value.Trim();
        if (trimmed.StartsWith("url(#", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(')'))
            return trimmed[5..^1].Trim();
        return null;
    }

    /// <summary>
    /// Finds marker IDs from <paramref name="markerIds"/> that are also referenced
    /// by elements NOT in <paramref name="selectedElementIds"/>.
    /// </summary>
    internal static HashSet<string> FindSharedMarkerIds(
        List<SvgElement> elements,
        HashSet<string> markerIds,
        IReadOnlyCollection<string> selectedElementIds)
    {
        var selectedSet = new HashSet<string>(selectedElementIds, StringComparer.Ordinal);
        var shared = new HashSet<string>(StringComparer.Ordinal);
        CollectSharedMarkerIds(elements, markerIds, selectedSet, shared);
        return shared;
    }

    private static void CollectSharedMarkerIds(
        List<SvgElement> elements,
        HashSet<string> markerIds,
        HashSet<string> selectedSet,
        HashSet<string> shared)
    {
        foreach (var element in elements)
        {
            if (element is SvgGroup group)
            {
                CollectSharedMarkerIds(group.Children, markerIds, selectedSet, shared);
                continue;
            }

            if (selectedSet.Contains(element.Id))
                continue;

            foreach (var key in MarkerAttributes)
            {
                if (element.Attributes.TryGetValue(key, out var value))
                {
                    var id = ParseUrlReference(value);
                    if (id is not null && markerIds.Contains(id))
                        shared.Add(id);
                }
            }
        }
    }

    /// <summary>
    /// Clones each marker whose ID is in <paramref name="sharedMarkerIds"/> within defs XML,
    /// appending the clone with a new unique ID. Returns a mapping of original ID → cloned ID.
    /// </summary>
    internal static Dictionary<string, string> CloneSharedMarkers(
        List<SvgElement> elements,
        HashSet<string> sharedMarkerIds)
    {
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var element in elements)
        {
            if (element is SvgUnknown { Tag: "defs", NamespaceUri: SvgXmlNames.SvgNamespace } defs && !string.IsNullOrEmpty(defs.InnerXml))
            {
                defs.InnerXml = CloneMarkersInXml(defs.InnerXml, sharedMarkerIds, mapping);
            }
            else if (element is SvgGroup group)
            {
                var childMapping = CloneSharedMarkers(group.Children, sharedMarkerIds);
                foreach (var (k, v) in childMapping)
                    mapping[k] = v;
            }
        }

        return mapping;
    }

    internal static string CloneMarkersInXml(
        string innerXml,
        HashSet<string> sharedMarkerIds,
        Dictionary<string, string> mapping)
    {
        {
            var wrapper = SvgXmlNames.ParseFragment(innerXml);
            var clones = new List<XElement>();

            foreach (var marker in wrapper.Elements())
            {
                if (marker.Name != SvgNs + "marker")
                    continue;

                var id = marker.Attribute("id")?.Value;
                if (id is null || !sharedMarkerIds.Contains(id))
                    continue;

                var newId = $"{id}-{Guid.NewGuid():N}";
                var clone = new XElement(marker);
                clone.SetAttributeValue("id", newId);
                clones.Add(clone);
                mapping[id] = newId;
            }

            foreach (var clone in clones)
            {
                wrapper.Add(clone);
            }

            if (clones.Count > 0)
            {
                return SvgXmlNames.ReadInnerXml(wrapper);
            }
        }

        return innerXml;
    }

    /// <summary>
    /// Re-points an element's marker-start/mid/end from original IDs to cloned IDs.
    /// </summary>
    internal static void RemapMarkerReferences(
        SvgElement element,
        Dictionary<string, string> idMapping)
    {
        foreach (var key in MarkerAttributes)
        {
            if (element.Attributes.TryGetValue(key, out var value))
            {
                var id = ParseUrlReference(value);
                if (id is not null && idMapping.TryGetValue(id, out var newId))
                {
                    element.Attributes[key] = $"url(#{newId})";
                }
            }
        }
    }

    internal static void UpdateMarkerColors(List<SvgElement> elements, HashSet<string> markerIds, string color)
    {
        foreach (var element in elements)
        {
            if (element is SvgUnknown { Tag: "defs", NamespaceUri: SvgXmlNames.SvgNamespace } defs && !string.IsNullOrEmpty(defs.InnerXml))
            {
                defs.InnerXml = UpdateMarkersInXml(defs.InnerXml, markerIds, color);
            }
            else if (element is SvgGroup group)
            {
                UpdateMarkerColors(group.Children, markerIds, color);
            }
        }
    }

    internal static string UpdateMarkersInXml(string innerXml, HashSet<string> markerIds, string color)
    {
        {
            var wrapper = SvgXmlNames.ParseFragment(innerXml);
            var changed = false;

            foreach (var marker in wrapper.Elements())
            {
                if (marker.Name != SvgNs + "marker")
                    continue;

                var id = marker.Attribute("id")?.Value;
                if (id is null || !markerIds.Contains(id))
                    continue;

                foreach (var child in marker.Elements())
                {
                    // Update fill on marker children (the shapes that form the arrowhead)
                    child.SetAttributeValue("fill", color);
                    changed = true;

                    // Also update stroke if present on marker children
                    if (child.Attribute("stroke") is not null)
                    {
                        child.SetAttributeValue("stroke", color);
                    }
                }
            }

            if (changed)
            {
                return SvgXmlNames.ReadInnerXml(wrapper);
            }
        }

        return innerXml;
    }
}
