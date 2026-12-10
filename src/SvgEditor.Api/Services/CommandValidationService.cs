using SvgEditor.Api.Contracts;

namespace SvgEditor.Api.Services;

/// <summary>Server adapter for the shared, deterministic command policy.</summary>
public sealed class CommandValidationService
{
    public ValidationInfo Validate(IReadOnlyList<SvgCommand> commands, EditorContext context) =>
        CopilotCommandPolicy.Validate(commands, context);
}
