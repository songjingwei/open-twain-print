using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace OpenTwainPrint.Agent;

public sealed class WsTicketService
{
    private readonly ConcurrentDictionary<string, byte> _tickets = new(StringComparer.Ordinal);
    private static readonly TimeSpan TicketTtl = TimeSpan.FromMinutes(2);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _issuedAt = new(StringComparer.Ordinal);

    public string Issue()
    {
        PurgeExpired();
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        _tickets[ticket] = 0;
        _issuedAt[ticket] = DateTimeOffset.UtcNow;
        return ticket;
    }

    public bool TryConsume(string ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket))
            return false;

        PurgeExpired();
        if (!_tickets.TryRemove(ticket, out _))
            return false;

        _issuedAt.TryRemove(ticket, out _);
        return true;
    }

    private void PurgeExpired()
    {
        var cutoff = DateTimeOffset.UtcNow - TicketTtl;
        foreach (var entry in _issuedAt)
        {
            if (entry.Value < cutoff)
            {
                _issuedAt.TryRemove(entry.Key, out _);
                _tickets.TryRemove(entry.Key, out _);
            }
        }
    }
}
