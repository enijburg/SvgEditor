using SvgEditor.Core.Geometry;

namespace SvgEditor.Web.Features.Canvas.Models;

public sealed class SvgPath : SvgElement
{
    public override string Tag => "path";

    public string D
    {
        get => Attributes.GetValueOrDefault("d", string.Empty);
        init => Attributes["d"] = value;
    }

    public override SvgElement WithOffset(double dx, double dy) =>
        SvgGeometry.Transform(this, SvgMatrix.Translation(dx, dy));

    public override SvgElement WithResize(BoundingBox original, BoundingBox updated) =>
        SvgGeometry.Transform(this, SvgMatrix.Resize(original, updated));

    public override SvgElement DeepClone() => new SvgPath { Id = Id, Attributes = new Dictionary<string, string>(Attributes) };

    public override BoundingBox? GetBoundingBox() => SvgGeometry.Bounds(this);
}
