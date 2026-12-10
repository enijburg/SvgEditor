using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Core.Layers;

/// <summary>Editor-owned layer metadata on SVG groups. Locking is an editing
/// policy, not a security or access-control boundary.</summary>
public static class LayerPolicy
{
    public const string LayerAttribute = "data-svg-editor-layer";
    public const string NameAttribute = "data-svg-editor-layer-name";
    public const string LockedAttribute = "data-svg-editor-layer-locked";
    public const string PreviousDisplayAttribute = "data-svg-editor-layer-display";

    public static bool IsLayer(SvgElement element) =>
        element is SvgGroup && element.Attributes.GetValueOrDefault(LayerAttribute) == "1";

    public static string Name(SvgElement element) =>
        element.Attributes.GetValueOrDefault(NameAttribute) ?? "Layer";

    public static bool IsLocked(SvgElement element) =>
        IsLayer(element) && element.Attributes.GetValueOrDefault(LockedAttribute) == "true";

    public static bool IsHidden(SvgElement element) =>
        IsLayer(element) && string.Equals(element.Attributes.GetValueOrDefault("display")?.Trim(),
            "none", StringComparison.OrdinalIgnoreCase);

    public static bool IsProtected(SvgElement element) => IsHidden(element) || IsLocked(element);

    public static bool IsMetadataAttribute(string name) =>
        name is LayerAttribute or NameAttribute or LockedAttribute or PreviousDisplayAttribute;

    public static bool CanEdit(SvgDocument document, string id) =>
        Find(document.Elements, id, ancestorsProtected: false, configureLayer: false);

    // Explicit layer controls may unlock/show the layer itself, but may not
    // change a layer inside a protected ancestor.
    public static bool CanConfigure(SvgDocument document, string id) =>
        Find(document.Elements, id, ancestorsProtected: false, configureLayer: true);

    private static bool Find(List<SvgElement> elements, string id, bool ancestorsProtected, bool configureLayer)
    {
        foreach (var element in elements)
        {
            if (element.Id == id)
                return !ancestorsProtected && (configureLayer
                    ? IsLayer(element)
                    : !ContainsProtected(element));
            if (element is SvgGroup group &&
                Find(group.Children, id, ancestorsProtected || IsProtected(group), configureLayer))
                return true;
        }

        return false;
    }

    public static bool ContainsProtected(SvgElement element) =>
        IsProtected(element) || element is SvgGroup group && group.Children.Any(ContainsProtected);

    public static void RequireEditable(SvgDocument document, string id)
    {
        if (!CanEdit(document, id))
            throw new InvalidOperationException("The element is missing or belongs to a hidden or locked layer.");
    }

    public static bool IsOrderable(SvgElement element) => element is not (SvgUnknown or SvgComment);
}
