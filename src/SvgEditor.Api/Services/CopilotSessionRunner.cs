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

    private static readonly TimeSpan SessionTimeout = TimeSpan.FromSeconds(30);
    private readonly Func<CopilotClientOptions, ICopilotTransportClient> _createClient;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _clientLock = new(1, 1);
    private ICopilotTransportClient? _client;
    private string? _workingDirectory;
    private bool _disposed;

    public CopilotSessionRunner() : this(options => new CopilotSdkTransport(options), TimeProvider.System)
    {
    }

    internal CopilotSessionRunner(Func<CopilotClientOptions, ICopilotTransportClient> createClient, TimeProvider clock)
    {
        _createClient = createClient;
        _clock = clock;
    }

    public async Task EnsureStartedAsync(CancellationToken cancellationToken)
    {
        await _clientLock.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_client is not null)
                return;

            _workingDirectory ??= Directory.CreateTempSubdirectory("svgeditor-copilot-").FullName;
            var candidate = _createClient(new CopilotClientOptions
            {
                Cwd = _workingDirectory,
                LogLevel = "error"
            });
            try
            {
                await candidate.StartAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                _client = candidate;
            }
            catch
            {
                // A failed startup must not poison the cached client.
                try { await candidate.DisposeAsync(); }
                catch { /* Preserve the original startup exception. */ }
                throw;
            }
        }
        finally
        {
            _clientLock.Release();
        }
    }

    public async Task<string> RunAsync(string systemMessage, string prompt, List<AIFunction> tools,
        CancellationToken cancellationToken)
    {
        await _clientLock.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var client = _client ?? throw new InvalidOperationException("Copilot client has not started.");
            var config = CreateSessionConfig(systemMessage, tools);
            using var deadline = new CancellationTokenSource(SessionTimeout, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            try
            {
                // The session deadline covers creation, sending and waiting for
                // the terminal event. Cancellation is cooperative at the SDK boundary.
                await using var session = await client.CreateSessionAsync(config, linked.Token);
                linked.Token.ThrowIfCancellationRequested();
                var completion = new SessionCompletion();
                using var subscription = session.Subscribe(completion.Receive);
                await session.SendAsync(prompt, linked.Token);
                var outcome = await completion.Task.WaitAsync(linked.Token);
                linked.Token.ThrowIfCancellationRequested();
                if (!outcome.Success)
                    throw new InvalidOperationException("Copilot session error.");
                return outcome.Content;
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("Copilot session timed out after 30 seconds.");
            }
        }
        finally
        {
            _clientLock.Release();
        }
    }

    private readonly record struct SessionOutcome(bool Success, string Content);

    // Events may arrive during SendAsync or on an SDK dispatch thread. Capture
    // content at the first terminal event, ignoring late messages/errors.
    // Store failures as data to avoid an unobserved fault if sending itself fails.
    private sealed class SessionCompletion
    {
        private readonly object _gate = new();
        private readonly TaskCompletionSource<SessionOutcome> _done =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private string _assistantContent = "";

        public Task<SessionOutcome> Task => _done.Task;

        public void Receive(SessionEvent evt)
        {
            lock (_gate)
            {
                if (_done.Task.IsCompleted)
                    return;

                switch (evt)
                {
                    case AssistantMessageEvent message:
                        _assistantContent = message.Data.Content ?? _assistantContent;
                        break;
                    case SessionIdleEvent:
                        _done.TrySetResult(new SessionOutcome(true, _assistantContent));
                        break;
                    case SessionErrorEvent:
                        _done.TrySetResult(new SessionOutcome(false, ""));
                        break;
                }
            }
        }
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
        // Serialize teardown with startup and active sessions. Retain the
        // managed semaphore so queued callers can observe the disposed state.
        // No native wait handle is acquired.
        await _clientLock.WaitAsync();
        try
        {
            if (_disposed)
                return;
            _disposed = true;

            var client = _client;
            _client = null;
            try
            {
                if (client is not null)
                {
                    try { await client.StopAsync(); }
                    catch { /* Still dispose the client if stopping fails. */ }
                    await client.DisposeAsync();
                }
            }
            finally
            {
                if (_workingDirectory is not null)
                {
                    try { Directory.Delete(_workingDirectory, recursive: true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    _workingDirectory = null;
                }
            }
        }
        finally
        {
            _clientLock.Release();
        }
    }
}
