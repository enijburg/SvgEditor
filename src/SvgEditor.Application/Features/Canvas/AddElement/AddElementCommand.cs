using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Web.Shared.Mediator;

namespace SvgEditor.Web.Features.Canvas.AddElement;

public enum ElementKind { Rectangle, Circle, Ellipse, Line, Polyline, Polygon, Path, Text }

/// <summary>Insert a primitive in document user units; optionally into an editable layer.</summary>
public sealed record AddElementCommand(ElementKind Kind, BoundingBox? Bounds = null,
    string? LayerId = null, string? Text = null) : IRequest<string>;
