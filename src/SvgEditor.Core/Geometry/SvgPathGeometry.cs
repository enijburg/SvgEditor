using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Core.Geometry;

/// <summary>
/// Parsed SVG path geometry. Smooth and relative commands are resolved to absolute segments.
/// Bounds are analytic for lines, quadratic/cubic Beziers and elliptical arcs under affine transforms.
/// </summary>
public sealed class SvgPathGeometry
{
    private const int MaximumCommands = 100_000;
    private const double Tau = 2 * Math.PI;
    private readonly List<Segment> _segments = [];

    public SvgPoint Start { get; private set; }
    public SvgPoint End { get; private set; }

    private readonly record struct Segment(char Kind, SvgPoint Start, SvgPoint End,
        SvgPoint Control1 = default, SvgPoint Control2 = default,
        double Rotation = 0, bool LargeArc = false, bool Sweep = false);

    public static bool TryParse(string? source, out SvgPathGeometry? path)
    {
        try { path = Parse(source); return true; }
        catch (FormatException) { path = null; return false; }
    }

    public static SvgPathGeometry Parse(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw new FormatException("SVG path data is empty.");

        var reader = new SvgNumberReader(source);
        var path = new SvgPathGeometry();
        var current = new SvgPoint(0, 0);
        var subpath = current;
        var lastControl = current;
        var previous = '\0';
        var command = '\0';
        var count = 0;

        while (!reader.End)
        {
            if (++count > MaximumCommands)
                throw new FormatException("SVG path exceeds the supported command count.");

            var explicitCommand = char.IsAsciiLetter(reader.Peek);
            if (explicitCommand) command = reader.ReadCharacter();
            else if (command == '\0') throw new FormatException("Expected SVG path command.");

            var kind = char.ToUpperInvariant(command);
            var relative = char.IsAsciiLetterLower(command);
            if (count == 1 && kind != 'M')
                throw new FormatException("SVG path must start with moveto.");

            double Number(bool first = false) => reader.ReadNumber(!first || !explicitCommand);
            SvgPoint Point(bool first = false)
            {
                var point = new SvgPoint(Number(first), Number());
                return relative ? point + current : point;
            }

            var end = current;
            var control1 = current;
            var control2 = current;
            Segment? segment = null;

            switch (kind)
            {
                case 'M':
                    end = Point(true);
                    subpath = end;
                    if (count == 1) path.Start = end;
                    command = relative ? 'l' : 'L'; // additional moveto pairs are implicit lineto
                    break;
                case 'L':
                    end = Point(true);
                    segment = new('L', current, end);
                    break;
                case 'H':
                    var x = Number(true);
                    end = new(relative ? current.X + x : x, current.Y);
                    segment = new('L', current, end);
                    break;
                case 'V':
                    var y = Number(true);
                    end = new(current.X, relative ? current.Y + y : y);
                    segment = new('L', current, end);
                    break;
                case 'C':
                    control1 = Point(true);
                    control2 = Point();
                    end = Point();
                    segment = new('C', current, end, control1, control2);
                    break;
                case 'S':
                    control1 = previous is 'C' or 'S' ? current * 2 - lastControl : current;
                    control2 = Point(true);
                    end = Point();
                    segment = new('C', current, end, control1, control2);
                    break;
                case 'Q':
                    control1 = Point(true);
                    end = Point();
                    segment = new('Q', current, end, control1);
                    break;
                case 'T':
                    control1 = previous is 'Q' or 'T' ? current * 2 - lastControl : current;
                    end = Point(true);
                    segment = new('Q', current, end, control1);
                    break;
                case 'A':
                    var rx = Number(true);
                    var ry = Number();
                    var rotation = Number();
                    if (rx < 0 || ry < 0) throw new FormatException("SVG arc radii must be non-negative.");
                    var largeArc = reader.ReadFlag();
                    var sweep = reader.ReadFlag();
                    end = Point();
                    segment = new('A', current, end, new SvgPoint(rx, ry), Rotation: rotation, LargeArc: largeArc, Sweep: sweep);
                    break;
                case 'Z':
                    end = subpath;
                    segment = new('L', current, end);
                    command = '\0'; // closepath cannot be implicitly repeated
                    break;
                default:
                    throw new FormatException($"Unsupported SVG path command '{command}'.");
            }

            if (!end.IsFinite || !control1.IsFinite || !control2.IsFinite)
                throw new FormatException("Non-finite SVG path coordinate.");

            if (segment.HasValue)
                path._segments.Add(segment.Value);

            current = end;
            lastControl = kind is 'C' or 'S' ? control2 : control1;
            previous = kind;
        }

        path.End = current;
        return path;
    }

    public BoundingBox? GetBounds(SvgMatrix transform)
    {
        var bounds = new SvgBoundsBuilder();
        foreach (var segment in _segments)
        {
            if (segment.Kind == 'A' && segment.Start == segment.End)
                continue; // coincident arc endpoints omit the segment
            var a = transform.Apply(segment.Start);
            var d = transform.Apply(segment.End);
            bounds.Add(a);
            bounds.Add(d);

            switch (segment.Kind)
            {
                case 'Q':
                    AddQuadratic(bounds, a, transform.Apply(segment.Control1), d);
                    break;
                case 'C':
                    AddCubic(bounds, a, transform.Apply(segment.Control1), transform.Apply(segment.Control2), d);
                    break;
                case 'A':
                    AddArc(bounds, segment, transform);
                    break;
            }
        }

        return bounds.Build();
    }

    private static void AddQuadratic(SvgBoundsBuilder bounds, SvgPoint a, SvgPoint b, SvgPoint c)
    {
        void At(double t)
        {
            if (t > 0 && t < 1)
            {
                var u = 1 - t;
                bounds.Add(a * (u * u) + b * (2 * u * t) + c * (t * t));
            }
        }

        if (!b.IsFinite) throw new FormatException("Non-finite Bezier control point.");
        static double Extremum(double p, double q, double r)
        {
            var numerator = p - q;
            var denominator = p - 2 * q + r;
            if (!double.IsFinite(numerator) || !double.IsFinite(denominator))
                throw new FormatException("Non-finite Bezier derivative.");
            return numerator / denominator;
        }
        At(Extremum(a.X, b.X, c.X));
        At(Extremum(a.Y, b.Y, c.Y));
    }

    private static void AddCubic(SvgBoundsBuilder bounds, SvgPoint a, SvgPoint b, SvgPoint c, SvgPoint d)
    {
        void At(double t)
        {
            if (t > 0 && t < 1)
            {
                var u = 1 - t;
                bounds.Add(a * (u * u * u) + b * (3 * u * u * t) +
                    c * (3 * u * t * t) + d * (t * t * t));
            }
        }

        void Roots(double p, double q, double r, double s)
        {
            // Derivative coefficients, scaled before solving to reduce overflow.
            var x = -p + 3 * q - 3 * r + s;
            var y = 2 * (p - 2 * q + r);
            var z = q - p;
            var scale = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
            if (!double.IsFinite(scale)) throw new FormatException("Non-finite Bezier derivative.");
            if (scale == 0) return;
            x /= scale; y /= scale; z /= scale;
            if (Math.Abs(x) < 1e-14)
            {
                if (y != 0) At(-z / y);
                return;
            }

            var discriminant = y * y - 4 * x * z;
            if (discriminant < 0) return;
            var root = Math.Sqrt(discriminant);
            var stable = -0.5 * (y + Math.CopySign(root, y));
            if (stable == 0) At(-y / (2 * x));
            else
            {
                At(stable / x);
                At(z / stable);
            }
        }

        Roots(a.X, b.X, c.X, d.X);
        Roots(a.Y, b.Y, c.Y, d.Y);
    }

    private static void AddArc(SvgBoundsBuilder bounds, Segment segment, SvgMatrix transform)
    {
        var rx = segment.Control1.X;
        var ry = segment.Control1.Y;
        if (rx == 0 || ry == 0 || segment.Start == segment.End)
            return; // SVG specifies line fallback or omission

        // SVG endpoint-to-center conversion. Enlarge radii when endpoints are too far apart.
        var phi = (segment.Rotation % 360) * Math.PI / 180;
        var cos = Math.Cos(phi);
        var sin = Math.Sin(phi);
        var half = (segment.Start - segment.End) * 0.5;
        var xp = cos * half.X + sin * half.Y;
        var yp = -sin * half.X + cos * half.Y;
        var correction = double.Hypot(xp / rx, yp / ry);
        if (!double.IsFinite(correction) || correction == 0)
            throw new FormatException("SVG arc radii exceed the numeric range.");
        if (correction > 1)
        {
            rx *= correction;
            ry *= correction;
        }

        var x = xp / rx;
        var y = yp / ry;
        var lambda = x * x + y * y;
        var factor = Math.Sqrt(Math.Max(0, (1 - lambda) / lambda));
        if (segment.LargeArc == segment.Sweep) factor = -factor;
        var cxp = factor * rx * y;
        var cyp = -factor * ry * x;

        var center = (segment.Start + segment.End) * 0.5 +
            new SvgPoint(cos * cxp - sin * cyp, sin * cxp + cos * cyp);
        var start = Math.Atan2((yp - cyp) / ry, (xp - cxp) / rx);
        var end = Math.Atan2((-yp - cyp) / ry, (-xp - cxp) / rx);
        var sweep = segment.Sweep ? Normalize(end - start) : -Normalize(start - end);

        var origin = transform.Apply(center);
        var u = transform.ApplyVector(new SvgPoint(rx * cos, rx * sin));
        var v = transform.ApplyVector(new SvgPoint(-ry * sin, ry * cos));
        if (!origin.IsFinite || !u.IsFinite || !v.IsFinite || !double.IsFinite(sweep))
            throw new FormatException("Non-finite SVG arc geometry.");

        // After transformation the ellipse is origin + u*cos(t) + v*sin(t).
        // Each coordinate derivative vanishes at atan2(v, u) and its opposite.
        void Extremum(double angle)
        {
            var distance = sweep >= 0 ? Normalize(angle - start) : Normalize(start - angle);
            if (distance <= Math.Abs(sweep) + 1e-12)
                bounds.Add(origin + u * Math.Cos(angle) + v * Math.Sin(angle));
        }

        var tx = Math.Atan2(v.X, u.X);
        var ty = Math.Atan2(v.Y, u.Y);
        Extremum(tx);
        Extremum(tx + Math.PI);
        Extremum(ty);
        Extremum(ty + Math.PI);
    }

    private static double Normalize(double radians)
    {
        var result = radians % Tau;
        return result < 0 ? result + Tau : result;
    }
}
