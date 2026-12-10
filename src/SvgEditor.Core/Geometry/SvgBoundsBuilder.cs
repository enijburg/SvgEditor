using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Core.Geometry;

internal sealed class SvgBoundsBuilder
{
    private double _minX = double.PositiveInfinity;
    private double _minY = double.PositiveInfinity;
    private double _maxX = double.NegativeInfinity;
    private double _maxY = double.NegativeInfinity;

    public void Add(SvgPoint point)
    {
        if (!point.IsFinite)
            throw new FormatException("Non-finite SVG geometry.");
        _minX = Math.Min(_minX, point.X);
        _minY = Math.Min(_minY, point.Y);
        _maxX = Math.Max(_maxX, point.X);
        _maxY = Math.Max(_maxY, point.Y);
    }

    public void AddBounds(BoundingBox bounds)
    {
        Add(new SvgPoint(bounds.X, bounds.Y));
        Add(new SvgPoint(bounds.X + bounds.Width, bounds.Y + bounds.Height));
    }

    public BoundingBox? Build()
    {
        if (double.IsPositiveInfinity(_minX)) return null;
        var width = _maxX - _minX;
        var height = _maxY - _minY;
        if (!double.IsFinite(width) || !double.IsFinite(height))
            throw new FormatException("SVG bounds exceed the numeric range.");
        return new BoundingBox(_minX, _minY, width, height);
    }
}
