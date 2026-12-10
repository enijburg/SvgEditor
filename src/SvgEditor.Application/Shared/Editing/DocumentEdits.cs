using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Shared.Editing;

/// <summary>Document operations shared by editing slices and Copilot. Input is a detached draft.</summary>
internal static class DocumentEdits
{
    public static SvgElement RequireElement(SvgDocument document, string id) =>
        document.FindById(id) ?? throw new InvalidOperationException($"Element '{id}' not found.");

    public static SvgDocument Move(SvgDocument document, IReadOnlyCollection<string> ids, double dx, double dy, bool requireAll = false)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy))
            throw new ArgumentException("Move offsets must be finite.");

        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            var element = requireAll ? RequireElement(document, id) : document.FindById(id);
            if (element is not null && (dx != 0 || dy != 0))
                document = document.ReplaceElement(element.WithOffset(dx, dy));
        }

        return document;
    }

    public static SvgDocument Delete(SvgDocument document, IReadOnlyCollection<string> ids) =>
        document.RemoveElements(ids);
}
