using GitHub.Copilot.SDK;

namespace SvgEditor.Api.Services;

internal sealed class CopilotSdkTransport(CopilotClientOptions options) : ICopilotTransportClient
{
    private readonly CopilotClient _client = new(options);

    public Task StartAsync(CancellationToken cancellationToken) => _client.StartAsync(cancellationToken);

    public async Task<ICopilotTransportSession> CreateSessionAsync(SessionConfig configuration, CancellationToken cancellationToken) =>
        new Session(await _client.CreateSessionAsync(configuration, cancellationToken));

    public Task StopAsync() => _client.StopAsync();

    public ValueTask DisposeAsync() => _client.DisposeAsync();

    private sealed class Session(CopilotSession session) : ICopilotTransportSession
    {
        public IDisposable Subscribe(Action<SessionEvent> handler) => session.On(handler.Invoke);

        public async Task SendAsync(string prompt, CancellationToken cancellationToken)
        {
            await session.SendAsync(new MessageOptions { Prompt = prompt }, cancellationToken);
        }

        public ValueTask DisposeAsync() => session.DisposeAsync();
    }
}
