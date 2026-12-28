namespace OpenTwainPrint.Client;

/// <summary>
/// Remembers the last explicit idempotency key per operation so callers can reuse it on a deliberate retry.
/// Failed POSTs are never auto-retried.
/// </summary>
public sealed class IdempotencyStore
{
    private readonly Dictionary<string, string> _keys = new(StringComparer.Ordinal);

    public string Resolve(string operation, string? provided)
    {
        if (!string.IsNullOrWhiteSpace(provided))
        {
            _keys[operation] = provided;
            return provided;
        }

        return Guid.NewGuid().ToString("D");
    }

    public string? Peek(string operation) => _keys.TryGetValue(operation, out var key) ? key : null;

    public void Clear(string operation) => _keys.Remove(operation);
}
