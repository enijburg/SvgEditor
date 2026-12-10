using System.Globalization;
using SvgEditor.Core.Geometry;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Core.Connectors;

/// <summary>Deterministic routing in document user coordinates, independent of any UI or AI host.</summary>
public static class ConnectorRouter
{
    private const double ArcOffsetRatio = 0.2;
    private const double MinimumArcOffset = 30;
    private const double DirectionEpsilon = 0.001;

    public static ConnectorRoute Route(BoundingBox source, BoundingBox target,
        ConnectorAnchor sourceAnchor = ConnectorAnchor.Border,
        ConnectorAnchor targetAnchor = ConnectorAnchor.Border,
        ConnectorRoutingMode mode = ConnectorRoutingMode.Curved)
    {
        ValidateBounds(source);
        ValidateBounds(target);
        var sourceCenter = Center(source);
        var targetCenter = Center(target);
        var start = ResolveAnchor(source, sourceCenter, targetCenter, sourceAnchor);
        var end = ResolveAnchor(target, targetCenter, sourceCenter, targetAnchor);
        var delta = end - start;
        var distance = double.Hypot(delta.X, delta.Y);
        var midpoint = start * 0.5 + end * 0.5;
        var control = midpoint;
        if (mode == ConnectorRoutingMode.Curved)
        {
            var normal = distance > 0 ? new SvgPoint(-delta.Y / distance, delta.X / distance) : new SvgPoint(0, -1);
            control += normal * Math.Max(distance * ArcOffsetRatio, MinimumArcOffset);
        }
        else if (mode != ConnectorRoutingMode.Straight)
            throw new InvalidOperationException("Unsupported connector routing.");

        if (!start.IsFinite || !control.IsFinite || !end.IsFinite || !double.IsFinite(distance))
            throw new InvalidOperationException("Connector geometry is not finite.");
        return new ConnectorRoute(start, control, end, mode);
    }

    private static SvgPoint Center(BoundingBox box) => new(box.X + box.Width / 2, box.Y + box.Height / 2);

    private static void ValidateBounds(BoundingBox box)
    {
        if (!double.IsFinite(box.X) || !double.IsFinite(box.Y) ||
            !double.IsFinite(box.Width) || !double.IsFinite(box.Height) || box.Width < 0 || box.Height < 0)
            throw new InvalidOperationException("Invalid connector endpoint bounds.");
    }

    public static SvgPoint ResolveAnchor(BoundingBox box, SvgPoint center, SvgPoint other, ConnectorAnchor anchor) => anchor switch
    {
        ConnectorAnchor.Center => center,
        ConnectorAnchor.Left => new SvgPoint(box.X, center.Y),
        ConnectorAnchor.Right => new SvgPoint(box.X + box.Width, center.Y),
        ConnectorAnchor.Top => new SvgPoint(center.X, box.Y),
        ConnectorAnchor.Bottom => new SvgPoint(center.X, box.Y + box.Height),
        ConnectorAnchor.Border => BorderIntersection(box, center, other),
        _ => throw new InvalidOperationException("Unsupported connector anchor.")
    };

    public static SvgPoint BorderIntersection(BoundingBox box, SvgPoint from, SvgPoint to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        if (Math.Abs(dx) < DirectionEpsilon && Math.Abs(dy) < DirectionEpsilon)
            return from;

        var tx = dx == 0 ? double.PositiveInfinity : box.Width / 2 / Math.Abs(dx);
        var ty = dy == 0 ? double.PositiveInfinity : box.Height / 2 / Math.Abs(dy);
        var t = Math.Min(tx, ty);
        return from + new SvgPoint(dx * t, dy * t);
    }
}

public readonly record struct ConnectorLabelPose(SvgPoint Position, double AngleDegrees);

public readonly record struct ConnectorRoute(SvgPoint Start, SvgPoint Control, SvgPoint End, ConnectorRoutingMode Mode)
{
    public string ToPathData() => Mode switch
    {
        ConnectorRoutingMode.Straight => string.Create(CultureInfo.InvariantCulture,
            $"M {Start.X:R} {Start.Y:R} L {End.X:R} {End.Y:R}"),
        ConnectorRoutingMode.Curved => string.Create(CultureInfo.InvariantCulture,
            $"M {Start.X:R} {Start.Y:R} Q {Control.X:R} {Control.Y:R} {End.X:R} {End.Y:R}"),
        _ => throw new InvalidOperationException("Unsupported connector routing.")
    };

    public ConnectorLabelPose LabelPose(double position, double offset)
    {
        if (!double.IsFinite(position) || position is < 0 or > 1 || !double.IsFinite(offset))
            throw new InvalidOperationException("Invalid connector label position.");

        var u = 1 - position;
        var point = Mode == ConnectorRoutingMode.Curved
            ? Start * (u * u) + Control * (2 * u * position) + End * (position * position)
            : Start * u + End * position;
        var tangent = Mode == ConnectorRoutingMode.Curved
            ? (Control - Start) * (2 * u) + (End - Control) * (2 * position)
            : End - Start;

        if (tangent.X == 0 && tangent.Y == 0)
            tangent = End - Start;

        var angle = Math.Atan2(tangent.Y, tangent.X) * 180 / Math.PI;
        if (angle > 90) angle -= 180;
        else if (angle < -90) angle += 180;
        var radians = angle * Math.PI / 180;
        var anchor = point + new SvgPoint(-Math.Sin(radians), Math.Cos(radians)) * offset;
        if (!anchor.IsFinite || !double.IsFinite(angle))
            throw new InvalidOperationException("Connector label geometry is not finite.");
        return new ConnectorLabelPose(anchor, angle);
    }
}
