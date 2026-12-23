using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace OpenTwainPrint.Agent;

public sealed class WsTicketService
{
    private static readonly TimeSpan TicketTtl = TimeSpan.FromMinutes(2);
    private readonly ConcurrentDictionary<string, (string Origin, DateTimeOffset ExpiresAt)> _tickets =
        new(StringComparer.Ordinal);

    public string Issue(string origin)
    {
        ArgumentException.ThrowIfNullOrEmpty(origin);

        PurgeExpired();
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        _tickets[ticket] = (origin, DateTimeOffset.UtcNow + TicketTtl);
        return ticket;
    }

    public bool TryConsume(string ticket, string origin)
    {
        if (string.IsNullOrWhiteSpace(ticket) || string.IsNullOrEmpty(origin))
            return false;

        PurgeExpired();
        if (!_tickets.TryRemove(ticket, out var entry))
            return false;

        if (!string.Equals(entry.Origin, origin, StringComparison.Ordinal))
            return false;

        if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
            return false;

        return true;
    }

    private void PurgeExpired()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in _tickets)
        {
            if (entry.Value.ExpiresAt <= now)
                _tickets.TryRemove(entry.Key, out _);
        }
    }
}
