using System.Globalization;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Core.Geometry;

internal static class SvgPointList
{
    private const int MaximumPoints = 100_000;

    public static List<SvgPoint> Parse(string source)
    {
        var reader = new SvgNumberReader(source);
        var points = new List<SvgPoint>();
        while (!reader.End)
        {
            if (points.Count >= MaximumPoints)
                throw new FormatException("SVG point list is too large.");
            points.Add(new SvgPoint(reader.ReadNumber(points.Count > 0), reader.ReadNumber()));
        }

        return points;
    }

    public static BoundingBox? Bounds(string source, SvgMatrix transform)
    {
        var bounds = new SvgBoundsBuilder();
        foreach (var point in Parse(source))
            bounds.Add(transform.Apply(point));
        return bounds.Build();
    }

    public static string Map(string source, SvgMatrix transform)
    {
        var points = Parse(source).Select(transform.Apply).ToList();
        if (points.Any(point => !point.IsFinite))
            throw new FormatException("Non-finite transformed SVG point.");
        return string.Join(" ", points.Select(point =>
            string.Create(CultureInfo.InvariantCulture, $"{point.X:R},{point.Y:R}")));
    }
}
