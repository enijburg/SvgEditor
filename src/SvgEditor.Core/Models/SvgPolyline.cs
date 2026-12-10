using SvgEditor.Core.Geometry;

namespace SvgEditor.Web.Features.Canvas.Models;

public sealed class SvgPolyline : SvgElement
{
    public override string Tag => "polyline";

    public string Points
    {
        get => Attributes.GetValueOrDefault("points", string.Empty);
        init => Attributes["points"] = value;
    }

    public override SvgElement WithOffset(double dx, double dy) => Map(SvgMatrix.Translation(dx, dy));

    public override SvgElement WithResize(BoundingBox original, BoundingBox updated) => Map(SvgMatrix.Resize(original, updated));

    private SvgElement Map(SvgMatrix operation) => SvgGeometry.HasTransform(this)
        ? SvgGeometry.Transform(this, operation)
        : new SvgPolyline { Id = Id, Attributes = new Dictionary<string, string>(Attributes)
            { ["points"] = SvgPointList.Map(Points, operation) } };

    public override SvgElement DeepClone() => new SvgPolyline { Id = Id, Attributes = new Dictionary<string, string>(Attributes) };

    public override BoundingBox? GetBoundingBox() => SvgGeometry.Bounds(this);
}
