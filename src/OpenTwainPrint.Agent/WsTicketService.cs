using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace OpenTwainPrint.Agent;

public sealed class WsTicketService
{
    private sealed record Ticket(Access Access, string Origin, DateTime ExpiresAt);
    private readonly ConcurrentDictionary<string, Ticket> _tickets = new(StringComparer.Ordinal);

    public string Issue(HttpContext context)
    {
        foreach (var entry in _tickets)
            if (entry.Value.ExpiresAt <= DateTime.UtcNow || !entry.Value.Access.Valid)
                _tickets.TryRemove(entry.Key, out _);

        var access = Access.Current(context);
        var origin = access == Access.Console
            ? new Uri($"{context.Request.Scheme}://{context.Request.Host}").GetLeftPart(UriPartial.Authority)
            : access.Subject;
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _tickets[ticket] = new(access, origin, DateTime.UtcNow.AddMinutes(2));
        return ticket;
    }

    public Access? Consume(string ticket, string origin) =>
        _tickets.TryRemove(ticket, out var value) && value.Origin == origin &&
        value.ExpiresAt > DateTime.UtcNow && value.Access.Valid ? value.Access : null;
}
