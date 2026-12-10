using SvgEditor.Core.Layers;
using SvgEditor.Core.Connectors;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.ResizeElement;

public sealed class ResizeElementHandler(EditorState editorState) : IRequestHandler<ResizeElementCommand, Unit>
{
    public Task<Unit> Handle(ResizeElementCommand request, CancellationToken cancellationToken = default)
    {
        editorState.Commit("Resize selection", doc => Resize(doc, request),
            request.Gesture, cancellationToken);
        return Task.FromResult(Unit.Value);
    }

    private static SvgDocument Resize(SvgDocument doc, ResizeElementCommand request)
    {
        ValidateBounds(request.OriginalBounds);
        ValidateBounds(request.UpdatedBounds);

        // First pass: resize every selected element via its own WithResize.
        // For SvgText elements whose LinkedLineId matches a line being resized,
        // WithResize is a no-op; the path attribute update happens in the second pass.
        var selectedIds = SvgGeometry.TopLevelSelection(doc, request.ElementIds);
        foreach (var id in selectedIds)
            LayerPolicy.RequireEditable(doc, id);

        foreach (var elementId in selectedIds)
        {
            var element = doc.FindById(elementId);
            if (element is null || ConnectorMetadata.IsDerived(element)) continue;

            var resized = SvgGeometry.ResizeInDocument(doc, element, request.OriginalBounds, request.UpdatedBounds);
            doc = doc.ReplaceElement(resized);
        }

        // Keep independently selected labels linked to selected lines. Resolve their
        // direction in the label's parent coordinate space, including group transforms.
        var selected = selectedIds.ToHashSet(StringComparer.Ordinal);
        foreach (var id in selectedIds)
        {
            if (doc.FindById(id) is not SvgText { LinkedLineId: { } linkedId } text ||
                !selected.Contains(linkedId) || doc.FindById(linkedId) is not SvgLine line)
                continue;

            if (!SvgGeometry.TryLineEndpoints(doc, line, out var start, out var end) ||
                !SvgGeometry.TryParentTransform(doc, text.Id, out var parent) || !parent.TryInverse(out var inverse))
                throw new InvalidOperationException("Unable to resolve linked label geometry.");

            start = inverse.Apply(start);
            end = inverse.Apply(end);
            var angle = Math.Atan2(end.Y - start.Y, end.X - start.X) * 180.0 / Math.PI;
            if (angle > 90) angle -= 180;
            else if (angle < -90) angle += 180;

            var attributes = new Dictionary<string, string>(text.Attributes)
            {
                ["path"] = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"M {start.X:R} {start.Y:R} L {end.X:R} {end.Y:R}")
            };
            if (attributes.TryGetValue("transform", out var transform) && UpdateRotationAngle(transform, angle) is { } updated)
                attributes["transform"] = updated;

            doc = doc.ReplaceElement(new SvgText { Id = text.Id, Attributes = attributes, Content = text.Content });
        }

        return doc;
    }

    private static void ValidateBounds(BoundingBox bounds)
    {
        if (!double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y) ||
            !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) ||
            bounds.Width < 0 || bounds.Height < 0)
            throw new ArgumentException("Resize bounds must be finite and non-negative.");
    }

    /// <summary>
    /// Replaces the rotation angle in a transform string of the form
    /// <c>rotate(angle)</c> or <c>rotate(angle, cx, cy)</c> (SVG's two legal arities).
    /// The pivot coordinates are preserved unchanged.
    /// Returns <see langword="null"/> when the transform is not a simple rotate.
    /// </summary>
    private static string? UpdateRotationAngle(string transform, double newAngle)
    {
        if (!transform.StartsWith("rotate(", StringComparison.Ordinal) || !transform.EndsWith(')') ||
            !SvgMatrix.TryParse(transform, out _))
            return null;

        var inner = transform["rotate(".Length..^1];
        var parts = inner.Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is not (1 or 3) || parts.Any(part =>
            !double.TryParse(part, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)))
            return null;
        var angleStr = newAngle.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // SVG rotate() takes exactly 1 argument (angle) or exactly 3 (angle, cx, cy).
        return parts.Length == 3
            ? $"rotate({angleStr},{parts[1].Trim()},{parts[2].Trim()})"
            : $"rotate({angleStr})";
    }
}
