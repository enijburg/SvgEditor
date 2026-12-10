using Microsoft.Extensions.AI;
using SvgEditor.Api.Services;

namespace SvgEditor.Api.Tests.Fakes;

internal sealed class FakeCopilotSessionRunner : ICopilotSessionRunner
{
    public Exception? StartFailure { get; init; }
    public Exception? SessionFailure { get; init; }
    public Func<List<AIFunction>, Task<string>>? Execute { get; init; }

    public Task EnsureStartedAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return StartFailure is null ? Task.CompletedTask : Task.FromException(StartFailure);
    }

    public Task<string> RunAsync(string systemMessage, string prompt, List<AIFunction> tools,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return SessionFailure is not null
            ? Task.FromException<string>(SessionFailure)
            : Execute?.Invoke(tools) ?? Task.FromResult("");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
