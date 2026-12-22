namespace OpenTwainPrint.Agent;

/// <summary>
/// Enforces loopback Host and rejects cross-origin access. Protected APIs require X-OTP-Console: 1.
/// No CORS is enabled.
/// </summary>
public sealed class LocalAccessMiddleware(RequestDelegate next)
{
    private const string ConsoleHeader = "X-OTP-Console";
    private const string ApiPrefix = "/api/v1";

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";

        if (!IsLocalHost(context.Request.Host.Value))
        {
            await WriteForbidden(context, "auth.forbidden", "Requests must target the local loopback host.");
            return;
        }

        if (FailsOriginPolicy(context, path))
        {
            var message = context.WebSockets.IsWebSocketRequest &&
                          path.Equals("/api/v1/events", StringComparison.OrdinalIgnoreCase)
                ? "WebSocket requires a non-empty same-origin Origin header."
                : "Cross-origin requests are not allowed.";
            await WriteForbidden(context, "auth.forbidden", message);
            return;
        }

        if (IsProtectedApi(path) && !IsExempt(path, context))
        {
            if (!context.Request.Headers.TryGetValue(ConsoleHeader, out var value) ||
                !string.Equals(value.ToString(), "1", StringComparison.Ordinal))
            {
                await WriteJson(context, StatusCodes.Status401Unauthorized,
                    "auth.missing", "Protected API requires X-OTP-Console: 1.");
                return;
            }
        }

        await next(context);
    }

    private static bool IsProtectedApi(string path) =>
        path.StartsWith(ApiPrefix, StringComparison.OrdinalIgnoreCase);

    private static bool IsExempt(string path, HttpContext context) =>
        path.Equals("/api/v1/health", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/api/v1/version", StringComparison.OrdinalIgnoreCase) ||
        (path.Equals("/api/v1/events", StringComparison.OrdinalIgnoreCase) &&
         context.WebSockets.IsWebSocketRequest);

    private static bool FailsOriginPolicy(HttpContext context, string path)
    {
        var wsEvents = path.Equals("/api/v1/events", StringComparison.OrdinalIgnoreCase)
                       && context.WebSockets.IsWebSocketRequest;

        if (!context.Request.Headers.TryGetValue("Origin", out var originValues))
            return wsEvents;

        var origin = originValues.ToString();
        if (string.IsNullOrWhiteSpace(origin))
            return wsEvents;

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri))
            return true;

        var requestHost = context.Request.Host.Value ?? "";
        if (!Uri.TryCreate($"{context.Request.Scheme}://{requestHost}", UriKind.Absolute, out var requestUri))
            return true;

        var sameOrigin = string.Equals(originUri.Scheme, requestUri.Scheme, StringComparison.OrdinalIgnoreCase)
                         && string.Equals(originUri.Host, requestUri.Host, StringComparison.OrdinalIgnoreCase)
                         && originUri.Port == requestUri.Port;

        return !sameOrigin;
    }

    private static bool IsLocalHost(string? hostValue)
    {
        if (string.IsNullOrWhiteSpace(hostValue))
            return false;

        var host = hostValue;
        var colon = host.LastIndexOf(':');
        if (colon > 0 && host[colon - 1] != ']')
            host = host[..colon];

        return host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
               || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || host.Equals("[::1]", StringComparison.OrdinalIgnoreCase)
               || host.Equals("::1", StringComparison.OrdinalIgnoreCase);
    }

    private static Task WriteForbidden(HttpContext context, string code, string message) =>
        WriteJson(context, StatusCodes.Status403Forbidden, code, message);

    private static Task WriteJson(HttpContext context, int status, string code, string message)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsJsonAsync(
            new ErrorEnvelope(new ErrorBody(code, message)),
            OtpJsonContext.Default.ErrorEnvelope);
    }
}
