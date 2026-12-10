using System.Globalization;
using SvgEditor.Core.Geometry;
using SvgEditor.Core.Layers;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.AddElement;

public sealed class AddElementHandler(EditorState state) : IRequestHandler<AddElementCommand, string>
{
    public Task<string> Handle(AddElementCommand request, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid().ToString();
        state.Commit("Add " + request.Kind, doc =>
        {
            var bounds = request.Bounds ?? DefaultBounds(doc);
            ValidateBounds(bounds);
            var element = Create(id, request, bounds);
            if (request.LayerId is null)
                doc.Elements.Add(element);
            else
            {
                if (DocumentEdits.RequireElement(doc, request.LayerId) is not SvgGroup layer || !LayerPolicy.IsLayer(layer))
                    throw new InvalidOperationException("Insertion target is not an editable layer.");
                if (!SvgGeometry.TryParentTransform(doc, layer.Id, out var parent) ||
                    !(parent * SvgMatrix.Parse(layer.Attributes.GetValueOrDefault("transform"))).TryInverse(out var inverse))
                    throw new InvalidOperationException("Cannot insert through a singular layer transform.");
                layer.Children.Add(SvgGeometry.Transform(element, inverse));
            }
            return doc;
        }, cancellationToken: cancellationToken);
        return Task.FromResult(id);
    }

    private static BoundingBox DefaultBounds(SvgDocument doc)
    {
        var viewport = SvgGeometry.ViewportBounds(doc);
        var width = Math.Min(120, viewport.Width * 0.3);
        var height = Math.Min(80, viewport.Height * 0.3);
        return new BoundingBox(viewport.X + (viewport.Width - width) / 2,
            viewport.Y + (viewport.Height - height) / 2, width, height);
    }

    private static void ValidateBounds(BoundingBox b)
    {
        if (!double.IsFinite(b.X) || !double.IsFinite(b.Y) ||
            !double.IsFinite(b.Width) || !double.IsFinite(b.Height) ||
            b.Width <= 0 || b.Height <= 0 || b.Width > 1_000_000 || b.Height > 1_000_000 ||
            !double.IsFinite(b.X + b.Width) || !double.IsFinite(b.Y + b.Height))
            throw new ArgumentException("Shape bounds must be finite, positive and within range.");
    }

    private static SvgElement Create(string id, AddElementCommand request, BoundingBox b)
    {
        var x = b.X;
        var y = b.Y;
        var w = b.Width;
        var h = b.Height;
        var attrs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["fill"] = "#60a5fa", ["stroke"] = "#1e3a8a", ["stroke-width"] = "2"
        };
        var element = request.Kind switch
        {
            ElementKind.Rectangle => (SvgElement)new SvgRect { Id = id, Attributes = attrs, X = x, Y = y, Width = w, Height = h },
            ElementKind.Circle => new SvgCircle { Id = id, Attributes = attrs, Cx = x + w / 2, Cy = y + h / 2, R = Math.Min(w, h) / 2 },
            ElementKind.Ellipse => new SvgEllipse { Id = id, Attributes = attrs, Cx = x + w / 2, Cy = y + h / 2, Rx = w / 2, Ry = h / 2 },
            ElementKind.Line => new SvgLine { Id = id, Attributes = attrs, X1 = x, Y1 = y, X2 = x + w, Y2 = y + h },
            ElementKind.Polyline => new SvgPolyline { Id = id, Attributes = attrs,
                Points = string.Create(CultureInfo.InvariantCulture, $"{x:R},{y + h:R} {x + w / 2:R},{y:R} {x + w:R},{y + h:R}") },
            ElementKind.Polygon => new SvgPolygon { Id = id, Attributes = attrs,
                Points = string.Create(CultureInfo.InvariantCulture, $"{x + w / 2:R},{y:R} {x + w:R},{y + h:R} {x:R},{y + h:R}") },
            ElementKind.Path => new SvgPath { Id = id, Attributes = attrs,
                D = string.Create(CultureInfo.InvariantCulture, $"M {x:R} {y + h:R} Q {x + w / 2:R} {y - h:R} {x + w:R} {y + h:R}") },
            ElementKind.Text => new SvgText { Id = id, Attributes = attrs, X = x, Y = y + h / 2,
                Content = EditableText.Validate(request.Text ?? "Text") },
            _ => throw new ArgumentException("Unsupported shape.")
        };
        if (element is SvgLine or SvgPolyline or SvgPath)
            attrs["fill"] = "none";
        if (element is SvgText)
        {
            attrs["fill"] = "#111827";
            attrs["stroke"] = "none";
            attrs["font-size"] = "16";
            attrs["font-family"] = "sans-serif";
        }
        return element;
    }
}
