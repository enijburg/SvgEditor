using GitHub.Copilot.SDK;

namespace SvgEditor.Api.Services;

/// <summary>Internal process/session transport seam. The runner owns lifecycle,
/// deadlines and the permission configuration; the SDK adapter only forwards calls.</summary>
internal interface ICopilotTransportClient : IAsyncDisposable
{
    Task StartAsync(CancellationToken cancellationToken);
    Task<ICopilotTransportSession> CreateSessionAsync(SessionConfig configuration, CancellationToken cancellationToken);
    Task StopAsync();
}

internal interface ICopilotTransportSession : IAsyncDisposable
{
    IDisposable Subscribe(Action<SessionEvent> handler);
    Task SendAsync(string prompt, CancellationToken cancellationToken);
}
