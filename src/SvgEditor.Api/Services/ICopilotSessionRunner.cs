using Microsoft.Extensions.AI;

namespace SvgEditor.Api.Services;

/// <summary>Boundary between deterministic planning logic and the external Copilot runtime.</summary>
internal interface ICopilotSessionRunner : IAsyncDisposable
{
    Task EnsureStartedAsync(CancellationToken cancellationToken);
    Task<string> RunAsync(string systemMessage, string prompt, List<AIFunction> tools,
        CancellationToken cancellationToken);
}
