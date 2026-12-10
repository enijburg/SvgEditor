using System.Security.Cryptography;
using System.Text.Json;
using SvgEditor.Api.Contracts;

namespace SvgEditor.Api.Security;

/// <summary>
/// Process-local, single-use approvals for the exact planned commands and context.
/// Bounded capacity and expiration prevent indefinite retention of client data.
/// </summary>
internal sealed class PlanTicketStore(TimeProvider clock)
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    internal const int Capacity = 128;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<string, Ticket> _tickets = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    private sealed record Ticket(byte[] Fingerprint, DateTimeOffset ExpiresAt);
    private sealed record Payload(EditorContext Context, IReadOnlyList<SvgCommand> Commands);

    public string Issue(EditorContext context, IReadOnlyList<SvgCommand> commands)
    {
        var fingerprint = Fingerprint(context, commands);
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            Prune(now);
            if (_tickets.Count >= Capacity)
            {
                var oldest = _tickets.MinBy(pair => pair.Value.ExpiresAt).Key;
                _tickets.Remove(oldest);
            }

            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _tickets.Add(id, new Ticket(fingerprint, now + Lifetime));
            return id;
        }
    }

    public bool TryConsume(string? id, EditorContext context, IReadOnlyList<SvgCommand> commands)
    {
        if (!CopilotAccessOptions.IsToken(id))
            return false;

        var fingerprint = Fingerprint(context, commands);
        lock (_gate)
        {
            Prune(clock.GetUtcNow());
            if (!_tickets.TryGetValue(id!, out var ticket) ||
                !CryptographicOperations.FixedTimeEquals(fingerprint, ticket.Fingerprint))
                return false;

            _tickets.Remove(id!);
            return true;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var key in _tickets.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToArray())
            _tickets.Remove(key);
    }

    private static byte[] Fingerprint(EditorContext context, IReadOnlyList<SvgCommand> commands) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new Payload(context, commands), JsonOptions));
}
