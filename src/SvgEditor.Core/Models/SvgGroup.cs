using SvgEditor.Core.Geometry;

namespace SvgEditor.Web.Features.Canvas.Models;

public sealed class SvgGroup : SvgElement
{
    public override string Tag => "g";
    public List<SvgElement> Children { get; init; } = [];

    public override SvgElement WithOffset(double dx, double dy) =>
        SvgGeometry.Transform(this, SvgMatrix.Translation(dx, dy));

    public override SvgElement WithResize(BoundingBox original, BoundingBox updated) =>
        SvgGeometry.Transform(this, SvgMatrix.Resize(original, updated));

    public override SvgElement DeepClone() => new SvgGroup
    {
        Id = Id,
        Attributes = new Dictionary<string, string>(Attributes),
        Children = Children.Select(c => c.DeepClone()).ToList()
    };

    public override BoundingBox? GetBoundingBox() => SvgGeometry.Bounds(this);
}
