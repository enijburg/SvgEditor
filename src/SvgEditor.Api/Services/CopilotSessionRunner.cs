using GitHub.Copilot.SDK;
using Microsoft.Extensions.AI;

namespace SvgEditor.Api.Services;

internal sealed class CopilotSessionRunner : ICopilotSessionRunner
{
    // Defense in depth: only these application-owned, in-memory tools may be
    // registered. Adding another tool requires an explicit security review.
    private static readonly HashSet<string> ProposalToolNames = new(StringComparer.Ordinal)
    {
        "set_fill", "set_stroke", "move_element", "move_selection", "align_selection",
        "add_arrow_between_selection", "place_text_on_line", "get_selection", "get_document_summary"
    };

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

        await using var session = await client.CreateSessionAsync(
            CreateSessionConfig(systemMessage, tools), cancellationToken);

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

    internal static SessionConfig CreateSessionConfig(string systemMessage, List<AIFunction> tools)
    {
        var names = tools.Select(tool => tool.Name).ToList();
        if (names.Count != ProposalToolNames.Count || !ProposalToolNames.SetEquals(names) ||
            tools.Any(tool => !tool.AdditionalProperties.TryGetValue("skip_permission", out var value) || value is not true))
            throw new InvalidOperationException("Unexpected Copilot tool registration.");

        return new SessionConfig
        {
            Model = "gpt-4.1",
            SystemMessage = new SystemMessageConfig
            {
                Mode = SystemMessageMode.Append,
                Content = systemMessage,
            },
            Tools = tools,
            AvailableTools = names,
            // SDK 0.2.0 does not expose a ToolName on the base PermissionRequest.
            // Application-owned proposal tools opt out at registration; all
            // permission requests that reach this callback are denied.
            OnPermissionRequest = (_, _) => Task.FromResult(new PermissionRequestResult
            {
                Kind = PermissionRequestResultKind.DeniedByRules
            })
        };
    }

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
