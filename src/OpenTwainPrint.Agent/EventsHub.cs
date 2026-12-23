using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

public sealed class EventsHub(ILogger<EventsHub> logger, JobService jobs)
{
    private const int MaxTextFrameBytes = 16 * 1024;
    private static readonly TimeSpan AuthWaitTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan IdleReceiveTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<Guid, ClientSession> _clients = new();
    private readonly JsonSerializerOptions _json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public void Publish(JobEvent jobEvent)
    {
        if (_clients.IsEmpty) return;
        var subject = jobs.SubjectOf(jobEvent.JobId);
        var payload = JsonSerializer.Serialize(jobEvent, _json);
        foreach (var session in _clients.Values)
        {
            if (session.Identity is not { Valid: true } access || access.Subject != subject ||
                !(jobEvent.Type.StartsWith("scan.", StringComparison.Ordinal) ? access.Scan : access.Print))
                continue;
            session.EnqueueSend(payload);
        }
    }

    public async Task HandleWebSocketAsync(HttpContext context, WebSocket socket, WsTicketService tickets)
    {
        var sessionId = Guid.NewGuid();
        var session = new ClientSession(sessionId, socket, logger);
        try
        {
            var ticketMessage = await session.ReceiveTextAsync(MaxTextFrameBytes, context.RequestAborted)
                .WaitAsync(AuthWaitTimeout, context.RequestAborted);
            if (ticketMessage is null)
            {
                await session.CloseAsync("auth timeout").ConfigureAwait(false);
                return;
            }

            if (!TryParseTicketMessage(ticketMessage, out var ticket))
            {
                await session.CloseAsync("invalid first frame").ConfigureAwait(false);
                return;
            }

            if (tickets.Consume(ticket!, context.Request.Headers.Origin.ToString()) is not { } access)
            {
                await session.CloseAsync("invalid ticket").ConfigureAwait(false);
                return;
            }

            session.Identity = access;
            await session.SendTextAsync(JsonSerializer.Serialize(new { type = "ready" }, _json))
                .ConfigureAwait(false);

            _clients[sessionId] = session;
            while (socket.State == WebSocketState.Open && !context.RequestAborted.IsCancellationRequested)
            {
                // Cancelling ReceiveAsync directly aborts the transport before we can send 4401.
                var message = await session.ReceiveTextAsync(MaxTextFrameBytes, context.RequestAborted)
                    .WaitAsync(IdleReceiveTimeout, access.Ended);
                if (message is null)
                    break;

                if (TryParsePing(message))
                {
                    await session.SendTextAsync(JsonSerializer.Serialize(new { type = "pong" }, _json))
                        .ConfigureAwait(false);
                }
            }
        }
        catch (TimeoutException)
        {
            await session.CloseAsync("timeout", session.Identity == null);
        }
        catch (OperationCanceledException) when (session.Identity is { Valid: false })
        {
            await session.CloseAsync("authorization ended");
        }
        catch (OperationCanceledException)
        {
            // Host or client shutdown.
        }
        catch (WebSocketException ex)
        {
            logger.LogDebug(ex, "WebSocket {SessionId} closed", sessionId);
        }
        finally
        {
            _clients.TryRemove(sessionId, out _);
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // ignore
                }
            }
        }
    }

    private static bool TryParseTicketMessage(string json, out string? ticket)
    {
        ticket = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("ticket", out var t) && t.ValueKind == JsonValueKind.String)
            {
                ticket = t.GetString();
                return !string.IsNullOrWhiteSpace(ticket);
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    private static bool TryParsePing(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("type", out var type)
                   && type.ValueKind == JsonValueKind.String
                   && string.Equals(type.GetString(), "ping", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private sealed class ClientSession(Guid id, WebSocket socket, ILogger logger)
    {
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private readonly byte[] _receiveBuffer = new byte[4096];

        public Access? Identity { get; set; }

        public async Task<string?> ReceiveTextAsync(int maxBytes, CancellationToken token)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(_receiveBuffer), token)
                    .ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                    return null;
                if (result.MessageType != WebSocketMessageType.Text)
                    return null;

                ms.Write(_receiveBuffer, 0, result.Count);
                if (ms.Length > maxBytes)
                    return null;
            }
            while (!result.EndOfMessage);

            return Encoding.UTF8.GetString(ms.ToArray());
        }

        public async Task SendTextAsync(string text)
        {
            if (text.Length > MaxTextFrameBytes)
                return;

            var bytes = Encoding.UTF8.GetBytes(text);
            using var sendCts = new CancellationTokenSource(SendTimeout);
            await _sendLock.WaitAsync(sendCts.Token).ConfigureAwait(false);
            try
            {
                if (Identity is { Valid: true } && socket.State == WebSocketState.Open)
                {
                    await socket.SendAsync(
                        bytes,
                        WebSocketMessageType.Text,
                        endOfMessage: true,
                        sendCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                logger.LogDebug("WebSocket send timed out for {SessionId}", id);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public void EnqueueSend(string text) => _ = SendSafeAsync(text);

        private async Task SendSafeAsync(string text)
        {
            try
            {
                await SendTextAsync(text).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "WebSocket send skipped for {SessionId}", id);
            }
        }

        public async Task CloseAsync(string reason, bool unauthorized = true)
        {
            using var timeout = new CancellationTokenSource(SendTimeout);
            await _sendLock.WaitAsync(timeout.Token);
            try
            {
                if (socket.State == WebSocketState.Open)
                    await socket.CloseOutputAsync(unauthorized ? (WebSocketCloseStatus)4401 : WebSocketCloseStatus.PolicyViolation,
                        reason, timeout.Token);
            }
            finally
            {
                _sendLock.Release();
            }
        }
    }
}
