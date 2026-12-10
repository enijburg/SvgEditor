using SvgEditor.Core.Geometry;
using System.Globalization;
using SvgEditor.Web.Features.Canvas.Models;
using SvgEditor.Api.Contracts;
using SvgEditor.Web.Shared.Editing;
using SvgEditor.Core.Connectors;

namespace SvgEditor.Web.Features.Copilot.Services;

public sealed class CopilotCommandApplier(EditorState editorState)
{
    public Task<bool> ApplyCommandsAsync(IReadOnlyList<SvgCommand> commands, string description,
        EditorContext? expectedContext = null, CancellationToken cancellationToken = default)
    {
        if (expectedContext is not null)
            EnsureCurrentPlan(commands, expectedContext);

        var selection = (expectedContext?.Selection ?? editorState.SelectedElementIds.ToArray()).ToArray();

        // No asynchronous dispatch or I/O inside this transaction. Every command
        // operates on the same detached draft; failure discards the entire batch.
        var committed = editorState.Commit(description,
            document => ApplyDraft(document, selection, commands, cancellationToken),
            cancellationToken: cancellationToken);

        return Task.FromResult(committed);
    }

    /// <summary>Simulates the proposed operations against a detached current document; no state or history changes.</summary>
    public bool PreviewCommands(IReadOnlyList<SvgCommand> commands, EditorContext expectedContext)
    {
        EnsureCurrentPlan(commands, expectedContext);
        var original = editorState.Document!;
        var draft = ApplyDraft(original.DeepClone(), expectedContext.Selection.ToArray(), commands, CancellationToken.None);
        draft.ValidateIdentity();
        ConnectorGraph.Refresh(draft, original);
        return !original.ContentEquals(draft);
    }

    private void EnsureCurrentPlan(IReadOnlyList<SvgCommand> commands, EditorContext context)
    {
        if (!new EditorContextBuilder(editorState).IsCurrent(context))
            throw new InvalidOperationException("The document or selection has changed. Request a new Copilot plan.");
        if (!CopilotCommandPolicy.Validate(commands, context).IsValid)
            throw new InvalidOperationException("The proposed commands are not valid for the selected elements.");
    }

    private static SvgDocument ApplyDraft(SvgDocument document, string[] selection,
        IReadOnlyList<SvgCommand> commands, CancellationToken cancellationToken)
    {
        foreach (var command in commands)
        {
            cancellationToken.ThrowIfCancellationRequested();
            document = ApplyCommand(document, selection, command);
        }

        return document;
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

    // Compatibility helpers delegate to the shared routing engine.
    public static (SvgUnknown Defs, SvgPath Arrow) BuildArrowElements(
        BoundingBox sourceBBox, BoundingBox targetBBox, string markerId, string arrowId,
        string? stroke = null, string? strokeWidth = null, string? strokeDashArray = null,
        string? sourceAnchor = null, string? targetAnchor = null) =>
        ConnectorEdits.BuildArrowElements(
            ConnectorRouter.Route(sourceBBox, targetBBox,
                ConnectorMetadata.ParseAnchor(NormalizeAnchor(sourceAnchor)),
                ConnectorMetadata.ParseAnchor(NormalizeAnchor(targetAnchor))),
            markerId, arrowId, stroke, strokeWidth, strokeDashArray);

    public static (double X, double Y) ComputeBorderIntersection(
        BoundingBox bbox, double fromX, double fromY, double toX, double toY)
    {
        var point = ConnectorRouter.BorderIntersection(bbox, new SvgPoint(fromX, fromY), new SvgPoint(toX, toY));
        return (point.X, point.Y);
    }

    public static string NormalizeAnchor(string? anchor)
    {
        var lower = anchor?.ToLowerInvariant();
        return lower switch
        {
            "center" or "left" or "right" or "top" or "bottom" => lower,
            _ => "border"
        };
    }

    public static (double X, double Y) ResolveAnchorPoint(BoundingBox bbox,
        double centerX, double centerY, double otherCenterX, double otherCenterY, string anchor)
    {
        var point = ConnectorRouter.ResolveAnchor(bbox, new SvgPoint(centerX, centerY),
            new SvgPoint(otherCenterX, otherCenterY), ConnectorMetadata.ParseAnchor(NormalizeAnchor(anchor)));
        return (point.X, point.Y);
    }

    private static SvgDocument ApplyAddArrowBetweenSelection(SvgDocument doc, string sourceElementId,
        string targetElementId, string? stroke = null, double? strokeWidth = null,
        string? strokeDashArray = null, string? sourceAnchor = null, string? targetAnchor = null) =>
        ConnectorEdits.Create(doc, Guid.NewGuid().ToString(),
            new ConnectorDefinition(sourceElementId, targetElementId,
                ConnectorMetadata.ParseAnchor(sourceAnchor), ConnectorMetadata.ParseAnchor(targetAnchor)),
            stroke, strokeWidth, strokeDashArray);

    private static SvgDocument ApplyPlaceTextOnLine(SvgDocument doc, string lineElementId, string textElementId)
    {
        var lineElement = DocumentEdits.RequireElement(doc, lineElementId);
        var textElement = DocumentEdits.RequireElement(doc, textElementId);

        if (textElement is not SvgText text)
            throw new InvalidOperationException("The label target must be editable text.");

        if (ConnectorMetadata.ReadConnector(lineElement) is not null)
            return ConnectorEdits.BindLabel(doc, textElementId, new ConnectorLabelBinding(lineElementId));

        // Rebinding to an ordinary path explicitly leaves managed connector layout.
        if (ConnectorMetadata.ReadLabel(text) is not null)
            ConnectorMetadata.DetachLabel(text);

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
        if (!SvgGeometry.TryLineEndpoints(doc, lineElement, out var start, out var end) ||
            !SvgGeometry.TryParentTransform(doc, text.Id, out var parent) || !parent.TryInverse(out var inverse))
            throw new InvalidOperationException("Unable to resolve label geometry.");

        start = inverse.Apply(start);
        end = inverse.Apply(end);
        var angleDeg = Math.Atan2(end.Y - start.Y, end.X - start.X) * 180.0 / Math.PI;
        if (angleDeg > 90) angleDeg -= 180;
        else if (angleDeg < -90) angleDeg += 180;

        var inv = CultureInfo.InvariantCulture;
        updatedAttrs["transform"] = $"rotate({angleDeg.ToString(inv)},{text.X.ToString(inv)},{text.Y.ToString(inv)})";
        if (lineElement is SvgLine)
            updatedAttrs["path"] = string.Create(inv, $"M {start.X:R} {start.Y:R} L {end.X:R} {end.Y:R}");

        var updatedText = new SvgText { Id = text.Id, Attributes = updatedAttrs, Content = text.Content };
        return doc.ReplaceElement(updatedText);
    }

    private static SvgDocument ApplyAlignment(SvgDocument doc, string[] selectedIds, string alignment)
    {

        var canvasWidth = doc.Width;
        var canvasHeight = doc.Height;

        foreach (var id in selectedIds)
            _ = DocumentEdits.RequireElement(doc, id);

        foreach (var id in SvgGeometry.TopLevelSelection(doc, selectedIds))
        {
            var element = DocumentEdits.RequireElement(doc, id);
            if (ConnectorMetadata.IsDerived(element))
                continue;
            var bbox = SvgGeometry.Bounds(doc, element.Id) ?? throw new InvalidOperationException("Element has no editable bounds.");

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
