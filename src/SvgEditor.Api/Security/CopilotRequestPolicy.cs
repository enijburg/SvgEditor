using System.Text.RegularExpressions;
using SvgEditor.Api.Contracts;
using SvgEditor.Api.Services;

namespace SvgEditor.Api.Security;

internal static partial class CopilotRequestPolicy
{
    public const int MaximumBodyBytes = 64 * 1024;
    public const int MaximumPromptLength = 4000;
    public const int MaximumElements = 128;
    public const int MaximumCommands = 32;
    public const double MaximumGeometry = 1_000_000;
    public const double MaximumStrokeWidth = 1000;

    private static readonly HashSet<string> ElementTypes = new(StringComparer.Ordinal)
    {
        "rect", "circle", "ellipse", "line", "path", "polyline", "polygon", "text", "image", "g"
    };

    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9_-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierPattern();

    internal static bool IsIdentifier(string? value) =>
        value is { Length: > 0 and <= 128 } && IdentifierPattern().IsMatch(value);

    internal static bool IsGeometry(double? value, bool nonNegative = false) =>
        value is null || double.IsFinite(value.Value) && Math.Abs(value.Value) <= MaximumGeometry &&
        (!nonNegative || value.Value >= 0);

    internal static bool ValidateContext(EditorContext? context)
    {
        if (context is null || !IsIdentifier(context.DocumentId) || !IsIdentifier(context.DocumentVersion) ||
            context.Canvas is null || !IsGeometry(context.Canvas.Width, true) || !IsGeometry(context.Canvas.Height, true) ||
            context.Elements is null || context.Selection is null ||
            context.Elements.Count > MaximumElements || context.Selection.Count > MaximumElements)
            return false;

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in context.Elements)
        {
            if (element is null || !IsIdentifier(element.Id) || !ids.Add(element.Id) ||
                !ElementTypes.Contains(element.Type) ||
                !IsGeometry(element.X) || !IsGeometry(element.Y) ||
                !IsGeometry(element.Width, true) || !IsGeometry(element.Height, true) ||
                element.Fill is not null && !CommandValidationService.IsSafeColor(element.Fill) ||
                element.Stroke is not null && !CommandValidationService.IsSafeColor(element.Stroke))
                return false;
        }

        // The current editor shares selected-element summaries only, not the entire document.
        var selection = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in context.Selection)
        {
            if (!IsIdentifier(id) || !ids.Contains(id) || !selection.Add(id))
                return false;
        }
        return selection.SetEquals(ids);
    }

    internal static bool ValidatePlanRequest(PlanRequest request) =>
        !string.IsNullOrWhiteSpace(request.Prompt) && request.Prompt.Length <= MaximumPromptLength &&
        ValidateContext(request.Context);
}
