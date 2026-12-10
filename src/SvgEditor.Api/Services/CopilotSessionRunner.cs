using GitHub.Copilot.SDK;
using Microsoft.Extensions.AI;

namespace SvgEditor.Api.Services;

internal sealed class CopilotSessionRunner : ICopilotSessionRunner
{
    private CopilotClient? _client;
    private string? _workingDirectory;
    private readonly SemaphoreSlim _clientLock = new(1, 1);

    public async Task EnsureStartedAsync(CancellationToken cancellationToken)
    {
        await _clientLock.WaitAsync(cancellationToken);
        try
        {
            if (_client is not null)
                return;

            _workingDirectory ??= Directory.CreateTempSubdirectory("svgeditor-copilot-").FullName;
            var candidate = new CopilotClient(new CopilotClientOptions
            {
                Cwd = _workingDirectory,
                LogLevel = "error"
            });
            try
            {
                await candidate.StartAsync(cancellationToken);
                _client = candidate;
            }
            catch
            {
                // A failed startup must not poison the cached client for subsequent requests.
                try
                {
                    await candidate.DisposeAsync();
                }
                catch
                {
                    // Preserve the original startup exception.
                }

                throw;
            }
        }
        finally
        {
            _clientLock.Release();
        }
    }

    public async Task<string> RunAsync(
        string systemMessage,
        string prompt,
        List<AIFunction> tools,
        CancellationToken cancellationToken)
    {
        var client = _client ?? throw new InvalidOperationException("Copilot client has not started.");
        cancellationToken.ThrowIfCancellationRequested();
        var assistantContent = "";
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var allowedTools = tools.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);

        await using var session = await client.CreateSessionAsync(new SessionConfig
        {
            Model = "gpt-4.1",
            SystemMessage = new SystemMessageConfig
            {
                Mode = SystemMessageMode.Append,
                Content = systemMessage,
            },
            Tools = tools,
            AvailableTools = tools.Select(t => t.Name).ToList(),
            OnPermissionRequest = (request, _) => Task.FromResult(new PermissionRequestResult
            {
                Kind = IsAllowedPermission(request.Kind, request.ToolName, allowedTools)
                    ? PermissionRequestResultKind.Approved
                    : PermissionRequestResultKind.DeniedByRules
            }),
        }, cancellationToken);

        using var errorCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        errorCts.CancelAfter(TimeSpan.FromSeconds(30));

        using var registration = errorCts.Token.Register(() =>
        {
            if (cancellationToken.IsCancellationRequested)
                done.TrySetCanceled(cancellationToken);
            else
                done.TrySetException(new TimeoutException("Copilot session timed out after 30 seconds."));
        });

        using var subscription = session.On(evt =>
        {
            switch (evt)
            {
                case AssistantMessageEvent msg:
                    assistantContent = msg.Data.Content ?? assistantContent;
                    break;
                case SessionIdleEvent:
                    done.TrySetResult();
                    break;
                case SessionErrorEvent:
                    done.TrySetException(new InvalidOperationException("Copilot session error."));
                    break;
            }
        });

        await session.SendAsync(new MessageOptions { Prompt = prompt }, errorCts.Token);
        await done.Task;

        return assistantContent;
    }

    internal static bool IsAllowedPermission(string? kind, string? toolName, IReadOnlySet<string> allowedTools) =>
        kind == "custom_tool" && toolName is not null && allowedTools.Contains(toolName);

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            try
            {
                await _client.StopAsync();
            }
            catch
            {
                // Best-effort cleanup
            }

            await _client.DisposeAsync();
        }

        _clientLock.Dispose();
        if (_workingDirectory is not null)
        {
            try { Directory.Delete(_workingDirectory, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
