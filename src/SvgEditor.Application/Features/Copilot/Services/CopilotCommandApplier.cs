using System.Globalization;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Api.Contracts;
using SvgEditor.Web.Shared.Editing;
using System.Xml.Linq;

namespace SvgEditor.Web.Features.Copilot.Services;

public sealed class CopilotCommandApplier(EditorState editorState)
{
    private const double ArcOffsetRatio = 0.2;
    private const double MinimumArcOffset = 30;
    private const double DirectionEpsilon = 0.001;
    private const string DefaultArrowColor = "#333333";
    private const string DefaultArrowStrokeWidth = "2";
    private const int ArrowheadWidth = 10;
    private const int ArrowheadHeight = 7;

    public Task<bool> ApplyCommandsAsync(IReadOnlyList<SvgCommand> commands, string description,
        EditorContext? expectedContext = null, CancellationToken cancellationToken = default)
    {
        if (expectedContext is not null && !new EditorContextBuilder(editorState).IsCurrent(expectedContext))
            throw new InvalidOperationException("The document or selection has changed. Request a new Copilot plan.");

        var selection = (expectedContext?.Selection ?? editorState.SelectedElementIds.ToArray()).ToArray();

        // No asynchronous dispatch or I/O inside this transaction. Every command
        // operates on the same detached draft; failure discards the entire batch.
        var committed = editorState.Commit(description, document =>
        {
            foreach (var command in commands)
            {
                cancellationToken.ThrowIfCancellationRequested();
                document = ApplyCommand(document, selection, command);
            }

            return document;
        }, cancellationToken: cancellationToken);

        return Task.FromResult(committed);
    }

    private static SvgDocument ApplyCommand(SvgDocument document, string[] selection, SvgCommand command) =>
        command switch
        {
            SetFillCommand fill => DocumentStyleEdits.SetForeground(document, [fill.ElementId], fill.Fill),
            SetStrokeCommand stroke => DocumentStyleEdits.SetStroke(document, stroke.ElementId, stroke.Stroke, stroke.Width),
            MoveElementCommand move => DocumentEdits.Move(document, [move.ElementId], move.Dx, move.Dy, requireAll: true),
            MoveSelectionCommand move => DocumentEdits.Move(document, RequireSelection(selection), move.Dx, move.Dy, requireAll: true),
            AlignSelectionCommand align => ApplyAlignment(document, RequireSelection(selection), align.Alignment),
            AddArrowBetweenSelectionCommand arrow => ApplyAddArrowBetweenSelection(document,
                arrow.SourceElementId, arrow.TargetElementId, arrow.Stroke, arrow.StrokeWidth,
                arrow.StrokeDashArray, arrow.SourceAnchor, arrow.TargetAnchor),
            PlaceTextOnLineCommand label => ApplyPlaceTextOnLine(document, label.LineElementId, label.TextElementId),
            _ => throw new InvalidOperationException("Unsupported SVG command.")
        };

    private static string[] RequireSelection(string[] selection) =>
        selection.Length > 0 ? selection : throw new InvalidOperationException("No selected elements.");

    public static (SvgUnknown Defs, SvgPath Arrow) BuildArrowElements(
        BoundingBox sourceBBox,
        BoundingBox targetBBox,
        string markerId,
        string arrowId,
        string? stroke = null,
        string? strokeWidth = null,
        string? strokeDashArray = null,
        string? sourceAnchor = null,
        string? targetAnchor = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var arrowStroke = stroke ?? DefaultArrowColor;
        var arrowStrokeWidth = strokeWidth ?? DefaultArrowStrokeWidth;

        // Compute center points of source and target elements
        var scx = sourceBBox.X + (sourceBBox.Width / 2);
        var scy = sourceBBox.Y + (sourceBBox.Height / 2);
        var tcx = targetBBox.X + (targetBBox.Width / 2);
        var tcy = targetBBox.Y + (targetBBox.Height / 2);

        // Resolve anchor modes (default to "border")
        var srcAnchorNorm = NormalizeAnchor(sourceAnchor);
        var tgtAnchorNorm = NormalizeAnchor(targetAnchor);

        // Compute start/end points based on anchor modes
        double sx, sy, tx, ty;
        (sx, sy) = ResolveAnchorPoint(sourceBBox, scx, scy, tcx, tcy, srcAnchorNorm);
        (tx, ty) = ResolveAnchorPoint(targetBBox, tcx, tcy, scx, scy, tgtAnchorNorm);

        // Compute perpendicular offset for the arc control point
        var dx = tx - sx;
        var dy = ty - sy;
        var dist = Math.Sqrt((dx * dx) + (dy * dy));

        // Arc height is proportional to the distance between endpoints (clamped to a minimum)
        var arcOffset = Math.Max(dist * ArcOffsetRatio, MinimumArcOffset);

        // Perpendicular direction (rotate 90 degrees)
        double px, py;
        if (dist > 0)
        {
            px = -dy / dist;
            py = dx / dist;
        }
        else
        {
            px = 0;
            py = -1;
        }

        // Control point for the quadratic bezier curve
        var cx = ((sx + tx) / 2) + (px * arcOffset);
        var cy = ((sy + ty) / 2) + (py * arcOffset);

        // Build arrowhead marker as a defs element
        var refX = ArrowheadWidth;
        var refY = (ArrowheadHeight / 2.0).ToString(inv);
        XNamespace svg = "http://www.w3.org/2000/svg";
        var markerXml = new XElement(svg + "marker",
            new XAttribute("id", markerId),
            new XAttribute("markerWidth", ArrowheadWidth),
            new XAttribute("markerHeight", ArrowheadHeight),
            new XAttribute("refX", refX),
            new XAttribute("refY", refY),
            new XAttribute("orient", "auto"),
            new XElement(svg + "polygon",
                new XAttribute("points", $"0 0, {ArrowheadWidth} {refY}, 0 {ArrowheadHeight}"),
                new XAttribute("fill", arrowStroke))).ToString(SaveOptions.DisableFormatting);
        var defs = new SvgUnknown("defs")
        {
            Id = Guid.NewGuid().ToString(),
            Attributes = [],
            InnerXml = markerXml
        };

        // Build the arched arrow path using a quadratic bezier curve
        var pathD = string.Create(inv, $"M {sx} {sy} Q {cx} {cy} {tx} {ty}");
        var attrs = new Dictionary<string, string>
        {
            ["d"] = pathD,
            ["fill"] = "none",
            ["stroke"] = arrowStroke,
            ["stroke-width"] = arrowStrokeWidth,
            ["marker-end"] = $"url(#{markerId})",
            ["data-element-id"] = arrowId
        };
        if (!string.IsNullOrWhiteSpace(strokeDashArray))
        {
            attrs["stroke-dasharray"] = strokeDashArray;
        }

        var arrow = new SvgPath
        {
            Id = arrowId,
            Attributes = attrs
        };

        return (defs, arrow);
    }

    /// <summary>
    /// Computes the point on the border of a bounding box where a ray from
    /// the box center toward the target point exits the box.
    /// </summary>
    public static (double X, double Y) ComputeBorderIntersection(
        BoundingBox bbox, double fromX, double fromY, double toX, double toY)
    {
        var dx = toX - fromX;
        var dy = toY - fromY;

        // If direction is zero, return center
        if (Math.Abs(dx) < DirectionEpsilon && Math.Abs(dy) < DirectionEpsilon)
            return (fromX, fromY);

        var halfW = bbox.Width / 2;
        var halfH = bbox.Height / 2;

        // Compute t for intersection with each edge
        // We want the smallest positive t that gives a point on the box edge
        var t = double.MaxValue;

        // Right edge (x = fromX + halfW) when dx > 0
        if (dx > 0)
        {
            var tCandidate = halfW / dx;
            var yAt = dy * tCandidate;
            if (Math.Abs(yAt) <= halfH)
                t = Math.Min(t, tCandidate);
        }

        // Left edge (x = fromX - halfW) when dx < 0
        if (dx < 0)
        {
            var tCandidate = -halfW / dx;
            var yAt = dy * tCandidate;
            if (Math.Abs(yAt) <= halfH)
                t = Math.Min(t, tCandidate);
        }

        // Bottom edge (y = fromY + halfH) when dy > 0
        if (dy > 0)
        {
            var tCandidate = halfH / dy;
            var xAt = dx * tCandidate;
            if (Math.Abs(xAt) <= halfW)
                t = Math.Min(t, tCandidate);
        }

        // Top edge (y = fromY - halfH) when dy < 0
        if (dy < 0)
        {
            var tCandidate = -halfH / dy;
            var xAt = dx * tCandidate;
            if (Math.Abs(xAt) <= halfW)
                t = Math.Min(t, tCandidate);
        }

        if (t >= double.MaxValue)
            return (fromX, fromY);

        return (fromX + (dx * t), fromY + (dy * t));
    }

    /// <summary>
    /// Normalizes an anchor string to a canonical lowercase value.
    /// Unrecognized values default to "border".
    /// </summary>
    public static string NormalizeAnchor(string? anchor)
    {
        if (string.IsNullOrWhiteSpace(anchor))
            return "border";

        var lower = anchor.ToLowerInvariant();
        return lower switch
        {
            "center" or "left" or "right" or "top" or "bottom" => lower,
            _ => "border"
        };
    }

    /// <summary>
    /// Resolves the connection point for an anchor on the given bounding box.
    /// For directional anchors (left, right, top, bottom) returns the midpoint of the named edge.
    /// For "border" computes the intersection of a center-to-center ray with the box edge.
    /// For "center" returns the center of the box.
    /// </summary>
    public static (double X, double Y) ResolveAnchorPoint(
        BoundingBox bbox, double centerX, double centerY, double otherCenterX, double otherCenterY, string anchor)
    {
        return anchor switch
        {
            "left" => (bbox.X, centerY),
            "right" => (bbox.X + bbox.Width, centerY),
            "top" => (centerX, bbox.Y),
            "bottom" => (centerX, bbox.Y + bbox.Height),
            "center" => (centerX, centerY),
            _ => ComputeBorderIntersection(bbox, centerX, centerY, otherCenterX, otherCenterY) // "border"
        };
    }

    private static SvgDocument ApplyAddArrowBetweenSelection(SvgDocument doc, string sourceElementId, string targetElementId, string? stroke = null, double? strokeWidth = null, string? strokeDashArray = null, string? sourceAnchor = null, string? targetAnchor = null)
    {
        if (sourceElementId == targetElementId)
            throw new InvalidOperationException("Connector endpoints must be different elements.");
        if (strokeWidth.HasValue && (!double.IsFinite(strokeWidth.Value) || strokeWidth.Value < 0))
            throw new ArgumentException("Stroke width must be finite and non-negative.");

        var source = DocumentEdits.RequireElement(doc, sourceElementId);
        var target = DocumentEdits.RequireElement(doc, targetElementId);
        var sourceBBox = source.GetBoundingBox() ?? throw new InvalidOperationException("Source has no editable bounds.");
        var targetBBox = target.GetBoundingBox() ?? throw new InvalidOperationException("Target has no editable bounds.");

        var markerId = $"arrowhead-{Guid.NewGuid():N}";
        var arrowId = Guid.NewGuid().ToString();

        var strokeWidthStr = strokeWidth?.ToString(CultureInfo.InvariantCulture);
        var (defs, arrow) = BuildArrowElements(sourceBBox, targetBBox, markerId, arrowId, stroke, strokeWidthStr, strokeDashArray, sourceAnchor, targetAnchor);

        // Add defs and arrow path to the detached document
        var newElements = new List<SvgElement>(doc.Elements.Count + 2);

        // Insert defs before other elements (at the start, or after existing defs)
        var defsInserted = false;
        foreach (var el in doc.Elements)
        {
            if (!defsInserted && el is not SvgUnknown { Tag: "defs" })
            {
                newElements.Add(defs);
                defsInserted = true;
            }

            newElements.Add(el);
        }

        if (!defsInserted)
        {
            newElements.Add(defs);
        }

        newElements.Add(arrow);

        return doc.WithElements(newElements);
    }

    private static SvgDocument ApplyPlaceTextOnLine(SvgDocument doc, string lineElementId, string textElementId)
    {
        var lineElement = DocumentEdits.RequireElement(doc, lineElementId);
        var textElement = DocumentEdits.RequireElement(doc, textElementId);

        if (textElement is not SvgText text)
            throw new InvalidOperationException("The label target must be editable text.");

        // Derive path data from the source element.
        // SvgLine → use ToPathData(); SvgPath (e.g. arrow) → use its d attribute directly.
        string? pathData = lineElement switch
        {
            SvgLine line => line.ToPathData(),
            SvgPath path => path.D,
            _ => null
        };

        if (string.IsNullOrWhiteSpace(pathData))
            throw new InvalidOperationException("The label source must be a non-empty line or path.");

        var updatedAttrs = new Dictionary<string, string>(text.Attributes)
        {
            ["data-line-id"] = lineElementId,
            ["path"] = pathData
        };

        // For straight-line arrows, set a rotation transform so the text appears at the same
        // angle as the line.  The pivot point is the text's own anchor position so that
        // subsequent resize operations can update the angle while keeping the pivot stable.
        // Compute a rotation so the text appears along the line direction. Keep the text upright
        // by clamping the angle to the [-90, 90] range (add/subtract 180 when necessary).
        double angleDeg = 0;
        bool haveAngle = false;

        if (lineElement is SvgLine svgLine)
        {
            angleDeg = Math.Atan2(svgLine.Y2 - svgLine.Y1, svgLine.X2 - svgLine.X1) * 180.0 / Math.PI;
            haveAngle = true;
        }
        else if (lineElement is SvgPath svgPath && !string.IsNullOrWhiteSpace(svgPath.D))
        {
            // Extract first and last coordinate pairs from the path data to compute a direction.
            if (SvgElement.TryExtractPathEndpoints(svgPath.D, out var sx, out var sy, out var ex, out var ey))
            {
                angleDeg = Math.Atan2(ey - sy, ex - sx) * 180.0 / Math.PI;
                haveAngle = true;
            }
        }

        if (haveAngle)
        {
            // Keep text readable: if the angle points more than 90 degrees away from horizontal,
            // rotate by an additional 180 degrees to keep it upright instead of upside-down.
            if (angleDeg > 90) angleDeg -= 180;
            else if (angleDeg < -90) angleDeg += 180;

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            updatedAttrs["transform"] = $"rotate({angleDeg.ToString(inv)},{text.X.ToString(inv)},{text.Y.ToString(inv)})";
        }

        var updatedText = new SvgText { Id = text.Id, Attributes = updatedAttrs, Content = text.Content };
        return doc.ReplaceElement(updatedText);
    }

    private static SvgDocument ApplyAlignment(SvgDocument doc, string[] selectedIds, string alignment)
    {

        var canvasWidth = doc.Width;
        var canvasHeight = doc.Height;

        foreach (var id in selectedIds)
        {
            var element = DocumentEdits.RequireElement(doc, id);
            var bbox = element.GetBoundingBox() ?? throw new InvalidOperationException("Element has no editable bounds.");

            var (dx, dy) = alignment.ToLowerInvariant() switch
            {
                "center" => ((canvasWidth / 2) - (bbox.X + (bbox.Width / 2)), 0.0),
                "middle" => (0.0, (canvasHeight / 2) - (bbox.Y + (bbox.Height / 2))),
                "left" => (-bbox.X, 0.0),
                "right" => (canvasWidth - (bbox.X + bbox.Width), 0.0),
                "top" => (0.0, -bbox.Y),
                "bottom" => (0.0, canvasHeight - (bbox.Y + bbox.Height)),
                _ => throw new ArgumentException("Unsupported alignment.")
            };

            doc = DocumentEdits.Move(doc, [id], dx, dy, requireAll: true);
        }

        return doc;
    }
}
