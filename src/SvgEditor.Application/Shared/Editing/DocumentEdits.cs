using SvgEditor.Core.Layers;
using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Shared.Editing;

/// <summary>Document operations shared by editing slices and Copilot. Input is a detached draft.</summary>
internal static class DocumentEdits
{
    public static SvgElement RequireElement(SvgDocument document, string id)
    {
        var element = document.FindById(id) ?? throw new InvalidOperationException($"Element '{id}' not found.");
        LayerPolicy.RequireEditable(document, id);
        return element;
    }

    public static SvgDocument Move(SvgDocument document, IReadOnlyCollection<string> ids, double dx, double dy, bool requireAll = false)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy))
            throw new ArgumentException("Move offsets must be finite.");

        if (requireAll)
        {
            foreach (var id in ids)
                _ = RequireElement(document, id);
        }

        if (dx == 0 && dy == 0)
            return document;

        foreach (var id in SvgGeometry.TopLevelSelection(document, ids))
        {
            var element = RequireElement(document, id);
            if (!ConnectorMetadata.IsDerived(element))
                document = document.ReplaceElement(SvgGeometry.MoveInDocument(document, element, dx, dy));
        }

        return document;
    }

    public static SvgDocument Delete(SvgDocument document, IReadOnlyCollection<string> ids)
    {
        foreach (var id in SvgGeometry.TopLevelSelection(document, ids))
            _ = RequireElement(document, id);
        return document.RemoveElements(ids);
    }
}
