using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace OpenTwainPrint.Client;

internal sealed class EventWatcher : IDisposable
{
    private readonly AgentClientOptions _options;
    private readonly Uri _eventsUrl;
    private readonly Action<JobEvent> _onEvent;
    private readonly Action<WatchState> _onState;
    private readonly CancellationTokenSource _cts = new();
    private int _reconnectAttempt;
    private int _connectGeneration;
    private int _disposed;

    public EventWatcher(
        AgentClientOptions options,
        Uri eventsUrl,
        Action<JobEvent> onEvent,
        Action<WatchState> onState)
    {
        _options = options;
        _eventsUrl = eventsUrl;
        _onEvent = onEvent;
        _onState = onState;
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;
        Interlocked.Increment(ref _connectGeneration);
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }
        _cts.Dispose();
        SetState(WatchState.Disconnected);
    }

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var generation = Interlocked.Increment(ref _connectGeneration);
            SetState(WatchState.Connecting);
            WebSocket? socket = null;
            try
            {
                socket = await ConnectAsync(token).ConfigureAwait(false);
                await SessionAsync(socket, generation, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // reconnect below
            }
            finally
            {
                try { socket?.Dispose(); }
                catch { }
            }

            if (token.IsCancellationRequested || generation != Volatile.Read(ref _connectGeneration))
                break;

            Interlocked.Increment(ref _reconnectAttempt);
            SetState(WatchState.Degraded);
            try
            {
                await Task.Delay(JitteredDelay(Volatile.Read(ref _reconnectAttempt)), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<WebSocket> ConnectAsync(CancellationToken token)
    {
        if (_options.ConnectWebSocket is { } factory)
            return await factory(_eventsUrl, token).ConfigureAwait(false);

        var socket = new ClientWebSocket();
        await socket.ConnectAsync(_eventsUrl, token).ConfigureAwait(false);
        return socket;
    }

    private async Task SessionAsync(WebSocket socket, int generation, CancellationToken token)
    {
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        var session = new Session();
        var receive = ReceiveLoopAsync(socket, session, sessionCts.Token);
        try
        {
            using var readyCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
            readyCts.CancelAfter(_options.ReadyTimeout);
            await session.Ready.Task.WaitAsync(readyCts.Token).ConfigureAwait(false);
            Interlocked.Exchange(ref _reconnectAttempt, 0);
            SetState(WatchState.Connected);
            var heartbeat = HeartbeatAsync(socket, session, sessionCts.Token);
            await Task.WhenAny(receive, heartbeat).ConfigureAwait(false);
            await sessionCts.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(Swallow(receive), Swallow(heartbeat)).ConfigureAwait(false);
        }
        catch
        {
            await sessionCts.CancelAsync().ConfigureAwait(false);
            await Swallow(receive).ConfigureAwait(false);
            throw;
        }

        if (generation != Volatile.Read(ref _connectGeneration))
            throw new OperationCanceledException();
    }

    private async Task ReceiveLoopAsync(WebSocket socket, Session session, CancellationToken token)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
        {
            ms.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                    return;
                if (result.MessageType != WebSocketMessageType.Text)
                    return;
                ms.Write(buffer, 0, result.Count);
                if (ms.Length > 16 * 1024)
                    return;
            } while (!result.EndOfMessage);

            var raw = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            using var doc = TryParse(raw);
            if (doc is null)
                continue;
            if (!doc.RootElement.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
                continue;
            var type = typeEl.GetString();
            if (type == "ping")
            {
                await SendTextAsync(socket, """{"type":"pong"}""", token).ConfigureAwait(false);
                continue;
            }

            if (type == "pong")
            {
                session.OnPong();
                continue;
            }

            if (type == "ready")
            {
                session.MarkReady();
                continue;
            }

            if (session.IsReady && type is JobEventTypes.ScanPageCompleted
                or JobEventTypes.ScanJobStatusChanged
                or JobEventTypes.PrintJobStatusChanged
                or JobEventTypes.ScanJobDeleted
                or JobEventTypes.PrintJobDeleted)
            {
                var evt = JsonSerializer.Deserialize<JobEvent>(raw, ClientJson.Options);
                if (evt is not null)
                    _onEvent(evt);
            }
        }
    }

    private async Task HeartbeatAsync(WebSocket socket, Session session, CancellationToken token)
    {
        var missed = 0;
        while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
        {
            await Task.Delay(_options.HeartbeatInterval, token).ConfigureAwait(false);
            if (!session.IsReady || socket.State != WebSocketState.Open)
                continue;

            var pong = session.BeginAwaitPong();
            await SendTextAsync(socket, """{"type":"ping"}""", token).ConfigureAwait(false);
            try
            {
                await pong.Task.WaitAsync(_options.HeartbeatTimeout, token).ConfigureAwait(false);
                missed = 0;
            }
            catch (TimeoutException)
            {
                missed++;
                if (missed >= 2)
                    throw;
            }
        }
    }

    private static async Task SendTextAsync(WebSocket socket, string json, CancellationToken token)
    {
        if (socket.State != WebSocketState.Open)
            return;
        await socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, token).ConfigureAwait(false);
    }

    private static JsonDocument? TryParse(string raw)
    {
        try { return JsonDocument.Parse(raw); }
        catch (JsonException) { return null; }
    }

    private static async Task Swallow(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch { }
    }

    private TimeSpan JitteredDelay(int attempt)
    {
        var exp = Math.Min(_options.MaxBackoff.TotalMilliseconds,
            _options.InitialBackoff.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempt - 1)));
        var jitter = Random.Shared.NextDouble() * exp * 0.25;
        return TimeSpan.FromMilliseconds(exp + jitter);
    }

    private void SetState(WatchState state)
    {
        if (Volatile.Read(ref _disposed) == 1 && state != WatchState.Disconnected)
            return;
        try { _onState(state); }
        catch { }
    }

    private sealed class Session
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource? _pong;
        public bool IsReady => Ready.Task.IsCompletedSuccessfully;

        public void MarkReady() => Ready.TrySetResult();

        public TaskCompletionSource BeginAwaitPong()
        {
            var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _pong, next);
            return next;
        }

        public void OnPong() => Interlocked.Exchange(ref _pong, null)?.TrySetResult();
    }
}
