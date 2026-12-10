namespace SvgEditor.Core.Geometry;

public readonly record struct SvgPoint(double X, double Y)
{
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);

    public static SvgPoint operator +(SvgPoint a, SvgPoint b) => new(a.X + b.X, a.Y + b.Y);
    public static SvgPoint operator -(SvgPoint a, SvgPoint b) => new(a.X - b.X, a.Y - b.Y);
    public static SvgPoint operator *(SvgPoint point, double scalar) => new(point.X * scalar, point.Y * scalar);
}
