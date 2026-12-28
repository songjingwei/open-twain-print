namespace OpenTwainPrint.Client;

/// <summary>
/// Loopback Agent origin and optional test hooks. Desktop passes the URL Agent launched with.
/// </summary>
public sealed class AgentClientOptions
{
    /// <summary>Agent origin such as <c>http://127.0.0.1:19876</c>. Must be HTTP(S) loopback.</summary>
    public required Uri BaseUrl { get; init; }

    public HttpMessageHandler? HttpHandler { get; init; }

    /// <summary>Test hook. Default opens <see cref="System.Net.WebSockets.ClientWebSocket"/> to <c>/api/v1/events</c>.</summary>
    public Func<Uri, CancellationToken, Task<System.Net.WebSockets.WebSocket>>? ConnectWebSocket { get; init; }

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan HeartbeatTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan ReadyTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan InitialBackoff { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxBackoff { get; init; } = TimeSpan.FromSeconds(30);
}
