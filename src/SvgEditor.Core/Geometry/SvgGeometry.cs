using System.Globalization;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Core.Geometry;

/// <summary>Geometry in parent or document user coordinates, excluding stroke, markers and clipping.</summary>
public static class SvgGeometry
{
    private static readonly string[] CoordinateAttributes =
        ["x", "y", "width", "height", "x1", "y1", "x2", "y2", "cx", "cy", "r", "rx", "ry", "font-size"];

    public static BoundingBox? Bounds(SvgElement element) => Bounds(element, SvgMatrix.Identity);

    public static BoundingBox? Bounds(SvgElement element, SvgMatrix parent)
    {
        try { return BoundsCore(element, parent); }
        catch (FormatException) { return null; }
    }

    public static BoundingBox? Bounds(SvgDocument document, string id)
    {
        if (document.FindById(id) is not { } element || !TryParentTransform(document, id, out var parent))
            return null;
        return Bounds(element, parent);
    }

    public static bool TryParentTransform(SvgDocument document, string id, out SvgMatrix parent) =>
        TryFindParent(document.Elements, id, SvgMatrix.Identity, out parent);

    private static bool TryFindParent(List<SvgElement> elements, string id, SvgMatrix current, out SvgMatrix parent)
    {
        foreach (var element in elements)
        {
            if (element.Id == id)
            {
                parent = current;
                return current.IsFinite;
            }
            if (element is SvgGroup group &&
                SvgMatrix.TryParse(group.Attributes.GetValueOrDefault("transform"), out var local) &&
                TryFindParent(group.Children, id, current * local, out parent))
                return true;
        }

        parent = SvgMatrix.Identity;
        return false;
    }

    // If both an ancestor and its descendant are selected, edit only the ancestor.
    public static IReadOnlyList<string> TopLevelSelection(SvgDocument document, IEnumerable<string> ids)
    {
        var requested = new HashSet<string>(ids, StringComparer.Ordinal);
        var result = new List<string>();
        Visit(document.Elements);
        return result;

        void Visit(List<SvgElement> elements)
        {
            foreach (var element in elements)
            {
                if (requested.Contains(element.Id))
                    result.Add(element.Id);
                else if (element is SvgGroup group)
                    Visit(group.Children);
            }
        }
    }

    public static SvgElement Transform(SvgElement element, SvgMatrix operation)
    {
        if (operation == SvgMatrix.Identity)
            return element;

        var local = SvgMatrix.Parse(element.Attributes.GetValueOrDefault("transform"));
        var result = element.DeepClone();
        result.Attributes["transform"] = (operation * local).ToSvgString();
        return result;
    }

    /// <summary>Apply a document-space affine operation without flattening a parent transform.</summary>
    public static SvgElement TransformInDocument(SvgDocument document, SvgElement element, SvgMatrix operation) =>
        Transform(element, ToParentSpace(RequireParent(document, element.Id), operation));

    public static BoundingBox ViewportBounds(SvgDocument document)
    {
        if (!string.IsNullOrWhiteSpace(document.ViewBox))
        {
            var reader = new SvgNumberReader(document.ViewBox);
            var x = reader.ReadNumber(allowComma: false);
            var y = reader.ReadNumber();
            var width = reader.ReadNumber();
            var height = reader.ReadNumber();
            if (!reader.End || width <= 0 || height <= 0 ||
                !double.IsFinite(x + width) || !double.IsFinite(y + height))
                throw new FormatException("Invalid SVG viewport.");
            return new BoundingBox(x, y, width, height);
        }

        return new BoundingBox(0, 0,
            double.IsFinite(document.Width) && document.Width > 0 ? document.Width : 800,
            double.IsFinite(document.Height) && document.Height > 0 ? document.Height : 600);
    }

    public static SvgElement MoveInDocument(SvgDocument document, SvgElement element, double dx, double dy)
    {
        var parent = RequireParent(document, element.Id);
        if (parent == SvgMatrix.Identity)
            return element.WithOffset(dx, dy);

        return Transform(element, ToParentSpace(parent, SvgMatrix.Translation(dx, dy)));
    }

    public static SvgElement ResizeInDocument(SvgDocument document, SvgElement element, BoundingBox original, BoundingBox updated)
    {
        if (element is SvgText { LinkedLineId: not null })
            return element;
        var parent = RequireParent(document, element.Id);
        if (parent == SvgMatrix.Identity)
            return element.WithResize(original, updated);

        return Transform(element, ToParentSpace(parent, SvgMatrix.Resize(original, updated)));
    }

    private static SvgMatrix RequireParent(SvgDocument document, string id) =>
        TryParentTransform(document, id, out var parent)
            ? parent : throw new InvalidOperationException("Element parent transform is unavailable.");

    private static SvgMatrix ToParentSpace(SvgMatrix parent, SvgMatrix operation) =>
        parent.TryInverse(out var inverse)
            ? inverse * operation * parent
            : throw new InvalidOperationException("Cannot edit through a singular parent transform.");

    public static bool HasTransform(SvgElement element) =>
        !string.IsNullOrWhiteSpace(element.Attributes.GetValueOrDefault("transform"));

    public static bool RequiresTransformEdit(SvgElement element) =>
        HasTransform(element) || CoordinateAttributes.Any(name =>
            element.Attributes.TryGetValue(name, out var value) &&
            (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
             !double.IsFinite(number)));

    public static bool TryTextAnchor(SvgText text, SvgMatrix parent, out SvgPoint point)
    {
        point = default;
        if (!SvgMatrix.TryParse(text.Attributes.GetValueOrDefault("transform"), out var local))
            return false;
        try
        {
            point = (parent * local).Apply(new SvgPoint(Length(text, "x"), Length(text, "y")));
            return point.IsFinite;
        }
        catch (FormatException) { return false; }
    }

    public static bool TryLineEndpoints(SvgDocument document, SvgElement element, out SvgPoint start, out SvgPoint end)
    {
        start = end = default;
        if (!TryParentTransform(document, element.Id, out var parent) ||
            !SvgMatrix.TryParse(element.Attributes.GetValueOrDefault("transform"), out var local))
            return false;

        var matrix = parent * local;
        try
        {
            switch (element)
            {
                case SvgLine line:
                    start = matrix.Apply(new SvgPoint(Length(line, "x1"), Length(line, "y1")));
                    end = matrix.Apply(new SvgPoint(Length(line, "x2"), Length(line, "y2")));
                    break;
                case SvgPath path when SvgPathGeometry.TryParse(path.D, out var geometry) && geometry is not null:
                    start = matrix.Apply(geometry.Start);
                    end = matrix.Apply(geometry.End);
                    break;
                default:
                    return false;
            }
        }
        catch (FormatException) { return false; }

        return start.IsFinite && end.IsFinite;
    }

    private static double Length(SvgElement element, string name, double fallback = 0)
    {
        if (!element.Attributes.TryGetValue(name, out var value))
            return fallback;
        value = value.Trim();
        var factor = 1.0;
        if (value.Length > 2)
        {
            var suffix = value[^2..];
            factor = suffix switch
            {
                "px" => 1,
                "in" => 96,
                "cm" => 96 / 2.54,
                "mm" => 96 / 25.4,
                "pt" => 96 / 72.0,
                "pc" => 16,
                _ => 0
            };
            if (factor != 0)
                value = value[..^2];
            else
                factor = 1;
        }
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
            !double.IsFinite(number * factor))
            throw new FormatException("SVG length requires an unsupported viewport or font context.");
        return number * factor;
    }

    private static BoundingBox? BoundsCore(SvgElement element, SvgMatrix parent)
    {
        if (!SvgMatrix.TryParse(element.Attributes.GetValueOrDefault("transform"), out var local))
            return null;
        var matrix = parent * local;
        if (!matrix.IsFinite)
            return null;

        var bounds = new SvgBoundsBuilder();
        switch (element)
        {
            case SvgRect rect:
                AddRect(bounds, matrix, Length(rect, "x"), Length(rect, "y"), Length(rect, "width"), Length(rect, "height"));
                break;
            case SvgImage image:
                AddRect(bounds, matrix, Length(image, "x"), Length(image, "y"), Length(image, "width"), Length(image, "height"));
                break;
            case SvgCircle circle:
                var radius = Length(circle, "r");
                AddEllipse(bounds, matrix, Length(circle, "cx"), Length(circle, "cy"), radius, radius);
                break;
            case SvgEllipse ellipse:
                AddEllipse(bounds, matrix, Length(ellipse, "cx"), Length(ellipse, "cy"), Length(ellipse, "rx"), Length(ellipse, "ry"));
                break;
            case SvgLine line:
                bounds.Add(matrix.Apply(new SvgPoint(Length(line, "x1"), Length(line, "y1"))));
                bounds.Add(matrix.Apply(new SvgPoint(Length(line, "x2"), Length(line, "y2"))));
                break;
            case SvgPolygon polygon:
                return SvgPointList.Bounds(polygon.Points, matrix);
            case SvgPolyline polyline:
                return SvgPointList.Bounds(polyline.Points, matrix);
            case SvgPath path:
                return SvgPathGeometry.TryParse(path.D, out var geometry) ? geometry!.GetBounds(matrix) : null;
            case SvgText text:
                // Font layout is not available in the platform-neutral core.
                var size = Length(text, "font-size", 16);
                var width = text.Content.Length * size * 0.5;
                var anchor = Length(text, "x");
                var x = text.Attributes.GetValueOrDefault("text-anchor") switch
                {
                    "middle" => anchor - width / 2,
                    "end" => anchor - width,
                    _ => anchor
                };
                AddRect(bounds, matrix, x, Length(text, "y") - size, width, size);
                break;
            case SvgGroup group:
                foreach (var child in group.Children)
                {
                    if (Bounds(child, matrix) is { } childBounds)
                        bounds.AddBounds(childBounds);
                }
                break;
            default:
                return null;
        }

        return bounds.Build();
    }

    private static void AddRect(SvgBoundsBuilder bounds, SvgMatrix matrix, double x, double y, double w, double h)
    {
        if (w < 0 || h < 0) throw new FormatException("SVG dimensions must be non-negative.");
        bounds.Add(matrix.Apply(new SvgPoint(x, y)));
        bounds.Add(matrix.Apply(new SvgPoint(x + w, y)));
        bounds.Add(matrix.Apply(new SvgPoint(x, y + h)));
        bounds.Add(matrix.Apply(new SvgPoint(x + w, y + h)));
    }

    private static void AddEllipse(SvgBoundsBuilder bounds, SvgMatrix matrix, double x, double y, double rx, double ry)
    {
        if (rx < 0 || ry < 0) throw new FormatException("SVG radii must be non-negative.");
        var center = matrix.Apply(new SvgPoint(x, y));
        var ex = double.Hypot(matrix.A * rx, matrix.C * ry);
        var ey = double.Hypot(matrix.B * rx, matrix.D * ry);
        bounds.Add(new SvgPoint(center.X - ex, center.Y - ey));
        bounds.Add(new SvgPoint(center.X + ex, center.Y + ey));
    }
}
