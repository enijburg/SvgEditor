using System.Globalization;
using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Core.Geometry;

/// <summary>Double-precision SVG affine matrix using column vectors: (left * right)(p) = left(right(p)).</summary>
public readonly record struct SvgMatrix(double A, double B, double C, double D, double E, double F)
{
    public static SvgMatrix Identity { get; } = new(1, 0, 0, 1, 0, 0);
    public bool IsFinite => double.IsFinite(A) && double.IsFinite(B) && double.IsFinite(C) &&
        double.IsFinite(D) && double.IsFinite(E) && double.IsFinite(F);
    public bool IsTranslation => A == 1 && B == 0 && C == 0 && D == 1;

    public static SvgMatrix Translation(double x, double y) => new(1, 0, 0, 1, x, y);
    public static SvgMatrix Scale(double x, double y) => new(x, 0, 0, y, 0, 0);

    public static SvgMatrix Rotation(double degrees)
    {
        var angle = (degrees % 360) * Math.PI / 180;
        return new(Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), 0, 0);
    }

    public static SvgMatrix Resize(BoundingBox original, BoundingBox updated)
    {
        var sx = original.Width > 0 ? updated.Width / original.Width : 1;
        var sy = original.Height > 0 ? updated.Height / original.Height : 1;
        return Translation(updated.X, updated.Y) * Scale(sx, sy) * Translation(-original.X, -original.Y);
    }

    public static SvgMatrix operator *(SvgMatrix l, SvgMatrix r) => new(
        l.A * r.A + l.C * r.B, l.B * r.A + l.D * r.B,
        l.A * r.C + l.C * r.D, l.B * r.C + l.D * r.D,
        l.A * r.E + l.C * r.F + l.E, l.B * r.E + l.D * r.F + l.F);

    public SvgPoint Apply(SvgPoint point) =>
        new(A * point.X + C * point.Y + E, B * point.X + D * point.Y + F);

    public SvgPoint ApplyVector(SvgPoint vector) =>
        new(A * vector.X + C * vector.Y, B * vector.X + D * vector.Y);

    public bool TryInverse(out SvgMatrix inverse)
    {
        inverse = Identity;
        var determinant = A * D - B * C;
        if (!double.IsFinite(determinant) || determinant == 0)
            return false;
        inverse = new(D / determinant, -B / determinant, -C / determinant, A / determinant,
            (C * F - D * E) / determinant, (B * E - A * F) / determinant);
        return inverse.IsFinite;
    }

    public string ToSvgString()
    {
        if (!IsFinite) throw new InvalidOperationException("Non-finite SVG transform.");
        return IsTranslation
            ? string.Create(CultureInfo.InvariantCulture, $"translate({E:R},{F:R})")
            : string.Create(CultureInfo.InvariantCulture, $"matrix({A:R},{B:R},{C:R},{D:R},{E:R},{F:R})");
    }

    public static bool TryParse(string? source, out SvgMatrix matrix)
    {
        try { matrix = Parse(source); return true; }
        catch (FormatException) { matrix = Identity; return false; }
    }

    public static SvgMatrix Parse(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return Identity;

        var reader = new SvgNumberReader(source);
        var result = Identity;
        var count = 0;
        while (!reader.End)
        {
            if (++count > 4096) throw new FormatException("SVG transform list is too large.");
            var name = reader.ReadName();
            reader.Expect('(');
            var values = new List<double>(6);
            while (reader.Peek != ')')
            {
                if (values.Count == 6) throw new FormatException("Too many SVG transform arguments.");
                values.Add(reader.ReadNumber(values.Count > 0));
            }
            reader.Expect(')');

            var next = (name, values.Count) switch
            {
                ("matrix", 6) => new SvgMatrix(values[0], values[1], values[2], values[3], values[4], values[5]),
                ("translate", 1) => Translation(values[0], 0),
                ("translate", 2) => Translation(values[0], values[1]),
                ("scale", 1) => Scale(values[0], values[0]),
                ("scale", 2) => Scale(values[0], values[1]),
                ("rotate", 1) => Rotation(values[0]),
                ("rotate", 3) => Translation(values[1], values[2]) * Rotation(values[0]) * Translation(-values[1], -values[2]),
                ("skewX", 1) => new SvgMatrix(1, 0, Math.Tan((values[0] % 180) * Math.PI / 180), 1, 0, 0),
                ("skewY", 1) => new SvgMatrix(1, Math.Tan((values[0] % 180) * Math.PI / 180), 0, 1, 0, 0),
                _ => throw new FormatException("Unsupported SVG transform or argument count.")
            };
            result *= next;
            if (!result.IsFinite) throw new FormatException("Non-finite composed SVG transform.");
            if (reader.Peek == ',')
            {
                reader.ReadCharacter();
                if (reader.End) throw new FormatException("Trailing SVG transform separator.");
            }
        }

        return result;
    }
}
