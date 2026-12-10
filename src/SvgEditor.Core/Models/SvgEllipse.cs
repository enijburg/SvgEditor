using SvgEditor.Core.Geometry;

namespace SvgEditor.Web.Features.Canvas.Models;

public sealed class SvgEllipse : SvgElement
{
    public override string Tag => "ellipse";

    public double Cx
    {
        get => ParseDouble(Attributes.GetValueOrDefault("cx"));
        init => Attributes["cx"] = FormatDouble(value);
    }

    public double Cy
    {
        get => ParseDouble(Attributes.GetValueOrDefault("cy"));
        init => Attributes["cy"] = FormatDouble(value);
    }

    public double Rx
    {
        get => ParseDouble(Attributes.GetValueOrDefault("rx"));
        init => Attributes["rx"] = FormatDouble(value);
    }

    public double Ry
    {
        get => ParseDouble(Attributes.GetValueOrDefault("ry"));
        init => Attributes["ry"] = FormatDouble(value);
    }

    public override SvgElement WithOffset(double dx, double dy)
    {
        if (SvgGeometry.RequiresTransformEdit(this))
            return SvgGeometry.Transform(this, SvgMatrix.Translation(dx, dy));

        var attrs = new Dictionary<string, string>(Attributes)
        {
            ["cx"] = FormatDouble(Cx + dx),
            ["cy"] = FormatDouble(Cy + dy)
        };
        return new SvgEllipse { Id = Id, Attributes = attrs };
    }

    public override SvgElement WithResize(BoundingBox original, BoundingBox updated)
    {
        if (SvgGeometry.RequiresTransformEdit(this))
            return SvgGeometry.Transform(this, SvgMatrix.Resize(original, updated));

        var (nx, ny, nw, nh) = MapRect(Cx - Rx, Cy - Ry, Rx * 2, Ry * 2, original, updated);
        var attrs = new Dictionary<string, string>(Attributes)
        {
            ["cx"] = FormatDouble(nx + nw / 2),
            ["cy"] = FormatDouble(ny + nh / 2),
            ["rx"] = FormatDouble(nw / 2),
            ["ry"] = FormatDouble(nh / 2)
        };
        return new SvgEllipse { Id = Id, Attributes = attrs };
    }

    public override SvgElement DeepClone() => new SvgEllipse { Id = Id, Attributes = new Dictionary<string, string>(Attributes) };

    public override BoundingBox? GetBoundingBox() => SvgGeometry.Bounds(this);
}
