using GitHub.Copilot.SDK;
using Microsoft.Extensions.AI;

namespace SvgEditor.Api.Services;

internal sealed class CopilotSessionRunner(ILogger<CopilotPlanningService> logger) : ICopilotSessionRunner
{
    private CopilotClient? _client;
    private readonly SemaphoreSlim _clientLock = new(1, 1);

    public async Task EnsureStartedAsync(CancellationToken cancellationToken)
    {
        await _clientLock.WaitAsync(cancellationToken);
        try
        {
            if (_client is not null)
                return;

            var candidate = new CopilotClient(new CopilotClientOptions { Logger = logger });
            try
            {
                await candidate.StartAsync();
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
            OnPermissionRequest = PermissionHandler.ApproveAll,
        });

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
                case SessionErrorEvent err:
                    done.TrySetException(new InvalidOperationException(err.Data.Message ?? "Unknown session error"));
                    break;
            }
        });

        await session.SendAsync(new MessageOptions { Prompt = prompt });
        await done.Task;

        return assistantContent;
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
    }
}
