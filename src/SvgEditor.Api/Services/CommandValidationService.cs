using System.Text.RegularExpressions;
using SvgEditor.Api.Contracts;
using SvgEditor.Api.Security;

namespace SvgEditor.Api.Services;

public sealed partial class CommandValidationService
{
    private const double MaxCoordinateValue = 100000;

    private static readonly HashSet<string> ValidAlignments = new(StringComparer.OrdinalIgnoreCase)
    {
        "left", "center", "right", "top", "middle", "bottom"
    };

    private static readonly HashSet<string> ValidAnchors = new(StringComparer.OrdinalIgnoreCase)
    {
        "border", "center", "left", "right", "top", "bottom"
    };

    [GeneratedRegex(@"\A#([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\z")]
    private static partial Regex HexColorPattern();

    private static readonly HashSet<string> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        "black", "white", "red", "green", "blue", "yellow", "cyan", "magenta",
        "orange", "purple", "pink", "brown", "gray", "grey", "navy", "teal",
        "lime", "aqua", "maroon", "olive", "silver", "fuchsia", "transparent", "none"
    };

    public ValidationInfo Validate(IReadOnlyList<SvgCommand> commands, EditorContext context)
    {
        var issues = new List<string>();

        if (commands is null || commands.Count == 0)
        {
            issues.Add("No commands provided.");
            return new ValidationInfo { IsValid = false, Issues = issues };
        }

        if (commands.Count > CopilotRequestPolicy.MaximumCommands || !CopilotRequestPolicy.ValidateContext(context))
            return new ValidationInfo { IsValid = false, Issues = ["Command limit exceeded or invalid document context."] };

        var knownElementIds = new HashSet<string>(context.Selection, StringComparer.Ordinal);
        var elements = context.Elements.ToDictionary(element => element.Id, StringComparer.Ordinal);

        foreach (var command in commands)
        {
            if (command is null)
                issues.Add("Command must not be null.");
            else
                ValidateCommand(command, knownElementIds, elements, issues);
        }

        return new ValidationInfo { IsValid = issues.Count == 0, Issues = issues };
    }

    private static void ValidateCommand(SvgCommand command, HashSet<string> knownElementIds, Dictionary<string, ElementSummary> elements, List<string> issues)
    {
        switch (command)
        {
            case SetFillCommand setFill:
                ValidateElementId(setFill.ElementId, knownElementIds, issues);
                ValidateColor(setFill.Fill, "Fill", issues);
                break;

            case SetStrokeCommand setStroke:
                ValidateElementId(setStroke.ElementId, knownElementIds, issues);
                ValidateColor(setStroke.Stroke, "Stroke", issues);
                ValidateStrokeWidth(setStroke.Width, issues);
                break;

            case MoveElementCommand moveElement:
                ValidateElementId(moveElement.ElementId, knownElementIds, issues);
                ValidateCoordinate(moveElement.Dx, "Dx", issues);
                ValidateCoordinate(moveElement.Dy, "Dy", issues);
                break;

            case MoveSelectionCommand moveSelection:
                if (knownElementIds.Count == 0)
                    issues.Add("Selection must not be empty.");
                ValidateCoordinate(moveSelection.Dx, "Dx", issues);
                ValidateCoordinate(moveSelection.Dy, "Dy", issues);
                break;

            case AlignSelectionCommand alignSelection:
                if (knownElementIds.Count == 0)
                    issues.Add("Selection must not be empty.");
                if (!ValidAlignments.Contains(alignSelection.Alignment))
                    issues.Add("Invalid alignment.");
                break;

            case AddArrowBetweenSelectionCommand addArrow:
                ValidateElementId(addArrow.SourceElementId, knownElementIds, issues);
                ValidateElementId(addArrow.TargetElementId, knownElementIds, issues);
                if (!string.IsNullOrWhiteSpace(addArrow.SourceElementId) &&
                    !string.IsNullOrWhiteSpace(addArrow.TargetElementId) &&
                    string.Equals(addArrow.SourceElementId, addArrow.TargetElementId, StringComparison.Ordinal))
                {
                    issues.Add("Source and target element must be different.");
                }

                if (addArrow.Stroke is not null)
                    ValidateColor(addArrow.Stroke, "Stroke", issues);
                if (addArrow.StrokeWidth is { } width)
                    ValidateStrokeWidth(width, issues);
                if (addArrow.StrokeDashArray is not null)
                    ValidateStrokeDashArray(addArrow.StrokeDashArray, issues);
                if (addArrow.SourceAnchor is not null && !ValidAnchors.Contains(addArrow.SourceAnchor))
                    issues.Add("Invalid sourceAnchor.");
                if (addArrow.TargetAnchor is not null && !ValidAnchors.Contains(addArrow.TargetAnchor))
                    issues.Add("Invalid targetAnchor.");

                break;

            case PlaceTextOnLineCommand placeTextOnLine:
                ValidateElementId(placeTextOnLine.LineElementId, knownElementIds, issues);
                ValidateElementId(placeTextOnLine.TextElementId, knownElementIds, issues);
                if (placeTextOnLine.LineElementId is { } lineId && elements.TryGetValue(lineId, out var line) &&
                    line.Type is not ("line" or "path"))
                    issues.Add("Label source must be a line or path.");
                if (placeTextOnLine.TextElementId is { } textId && elements.TryGetValue(textId, out var text) &&
                    text.Type != "text")
                    issues.Add("Label target must be text.");
                if (!string.IsNullOrWhiteSpace(placeTextOnLine.LineElementId) &&
                    !string.IsNullOrWhiteSpace(placeTextOnLine.TextElementId) &&
                    string.Equals(placeTextOnLine.LineElementId, placeTextOnLine.TextElementId, StringComparison.Ordinal))
                {
                    issues.Add("Line and text element must be different.");
                }

                break;

            default:
                issues.Add("Unknown command type.");
                break;
        }
    }

    private static void ValidateElementId(string elementId, HashSet<string> knownElementIds, List<string> issues)
    {
        if (string.IsNullOrWhiteSpace(elementId))
        {
            issues.Add("Element ID must not be empty.");
            return;
        }

        if (!CopilotRequestPolicy.IsIdentifier(elementId))
        {
            issues.Add("Element ID contains invalid characters.");
            return;
        }

        if (!knownElementIds.Contains(elementId))
        {
            issues.Add("Element not found in the selected document context.");
        }
    }

    private static void ValidateColor(string color, string fieldName, List<string> issues)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            issues.Add($"{fieldName} color must not be empty.");
            return;
        }

        if (!IsSafeColor(color))
            issues.Add($"Invalid {fieldName.ToLowerInvariant()} color value.");
    }

    internal static bool IsSafeColor(string? color) =>
        color is { Length: > 0 and <= 32 } && (HexColorPattern().IsMatch(color) || NamedColors.Contains(color));

    private static void ValidateStrokeWidth(double value, List<string> issues)
    {
        if (!double.IsFinite(value) || value < 0 || value > CopilotRequestPolicy.MaximumStrokeWidth)
            issues.Add("Stroke width must be finite, non-negative and within range.");
    }

    private static void ValidateCoordinate(double value, string fieldName, List<string> issues)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            issues.Add($"{fieldName} must be a finite number.");
        }

        if (Math.Abs(value) > MaxCoordinateValue)
        {
            issues.Add($"{fieldName} value {value} is out of reasonable range.");
        }
    }

    [GeneratedRegex(@"\A[0-9]+(\.[0-9]+)?([ ,]+[0-9]+(\.[0-9]+)?)*\z")]
    private static partial Regex StrokeDashArrayPattern();

    private static void ValidateStrokeDashArray(string value, List<string> issues)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            issues.Add("stroke-dasharray must not be empty.");
            return;
        }

        if (value.Length > 256 || !StrokeDashArrayPattern().IsMatch(value) ||
            value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Any(part =>
                !double.TryParse(part, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var number) ||
                !double.IsFinite(number) || number > CopilotRequestPolicy.MaximumGeometry))
            issues.Add("Invalid stroke-dasharray value. Expected bounded non-negative numbers.");
    }
}
