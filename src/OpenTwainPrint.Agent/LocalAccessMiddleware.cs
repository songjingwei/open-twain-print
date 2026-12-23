namespace OpenTwainPrint.Agent;

public sealed class LocalAccessMiddleware(RequestDelegate next)
{
    internal const string OriginItemKey = "otp.origin";

    private const string ConsoleHeader = "X-OTP-Console";
    private const string LocalOrigin = "local";

    private static readonly HashSet<string> PreflightHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Content-Type", "X-OTP-Console", "Idempotency-Key"
    };

    private readonly string? _trustedOrigin = LoadTrustedOrigin();

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        var underApi = path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase);
        var wsEvents = underApi
                       && path.StartsWithSegments("/api/v1/events", StringComparison.OrdinalIgnoreCase)
                       && context.WebSockets.IsWebSocketRequest;

        if (!IsLoopbackHost(context.Request.Host.Host))
        {
            await Deny(context, "Requests must target the local loopback host.");
            return;
        }

        var origin = context.Request.Headers.Origin.ToString();
        var hasOrigin = !string.IsNullOrWhiteSpace(origin);

        var localOrigin = $"{context.Request.Scheme}://{context.Request.Host}";
        var isLocal = hasOrigin && origin.Equals(localOrigin, StringComparison.OrdinalIgnoreCase);
        var trustedCross = hasOrigin && !isLocal && underApi && _trustedOrigin is not null
                           && origin.Equals(_trustedOrigin, StringComparison.OrdinalIgnoreCase);

        if ((wsEvents && !hasOrigin) || (hasOrigin && !isLocal && !trustedCross))
        {
            await Deny(context, wsEvents && !hasOrigin
                ? "WebSocket requires a non-empty same-origin Origin header."
                : "Cross-origin requests are not allowed.");
            return;
        }

        var label = isLocal || !hasOrigin ? LocalOrigin : _trustedOrigin!;

        if (HttpMethods.IsOptions(context.Request.Method))
        {
            if (!trustedCross || !TryWritePreflight(context, _trustedOrigin!))
            {
                await Deny(context, "Cross-origin requests are not allowed.");
                return;
            }

            context.Items[OriginItemKey] = label;
            return;
        }

        context.Items[OriginItemKey] = label;

        if (trustedCross && !wsEvents)
        {
            context.Response.Headers.Vary = "Origin";
            context.Response.Headers.AccessControlAllowOrigin = _trustedOrigin!;
        }

        var exempt = wsEvents
                     || string.Equals(path.Value, "/api/v1/health", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(path.Value, "/api/v1/version", StringComparison.OrdinalIgnoreCase);

        if (underApi && !exempt
            && (!context.Request.Headers.TryGetValue(ConsoleHeader, out var console)
                || !string.Equals(console.ToString(), "1", StringComparison.Ordinal)))
        {
            await Json(context, StatusCodes.Status401Unauthorized, "auth.missing",
                "Protected API requires X-OTP-Console: 1.");
            return;
        }

        await next(context);
    }

    private static string? LoadTrustedOrigin()
    {
        var raw = Environment.GetEnvironmentVariable("OTP_TRUSTED_ORIGIN");
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        if (!TryParseConfiguredOrigin(raw.Trim(), out var trusted))
            throw new InvalidOperationException("OTP_TRUSTED_ORIGIN is invalid.");

        return trusted;
    }

    private static bool TryParseConfiguredOrigin(string value, out string canonical)
    {
        canonical = "";
        if (string.IsNullOrEmpty(value) || value.Contains(',') || value.Contains('*')
            || value.Contains('@') || value.Contains('?') || value.Contains('#'))
            return false;

        var input = value.Length > 1 && value.EndsWith('/') ? value[..^1] : value;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0
            || !uri.AbsolutePath.Equals("/", StringComparison.Ordinal))
            return false;

        canonical = uri.GetLeftPart(UriPartial.Authority);

        if (!input.Equals(canonical, StringComparison.OrdinalIgnoreCase)
            && !(uri.IsDefaultPort && input.Equals($"{canonical}:{uri.Port}", StringComparison.OrdinalIgnoreCase)))
            return false;

        if (uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrEmpty(uri.Host);

        if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            return false;

        return uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryWritePreflight(HttpContext context, string allowOrigin)
    {
        var method = context.Request.Headers.AccessControlRequestMethod.ToString();
        if (!method.Equals("GET", StringComparison.OrdinalIgnoreCase)
            && !method.Equals("POST", StringComparison.OrdinalIgnoreCase)
            && !method.Equals("DELETE", StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var name in context.Request.Headers.AccessControlRequestHeaders.ToString()
                     .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!PreflightHeaders.Contains(name))
                return false;
        }

        context.Response.StatusCode = StatusCodes.Status204NoContent;
        context.Response.Headers.Vary = "Origin";
        context.Response.Headers.AccessControlAllowOrigin = allowOrigin;
        context.Response.Headers.AccessControlAllowMethods = "GET, POST, DELETE";
        context.Response.Headers.AccessControlAllowHeaders = "Content-Type, X-OTP-Console, Idempotency-Key";
        return true;
    }

    private static bool IsLoopbackHost(string host) =>
        host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
        || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.Equals("[::1]", StringComparison.OrdinalIgnoreCase)
        || host.Equals("::1", StringComparison.OrdinalIgnoreCase);

    private static Task Deny(HttpContext context, string message) =>
        Json(context, StatusCodes.Status403Forbidden, "auth.forbidden", message);

    private static Task Json(HttpContext context, int status, string code, string message)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsJsonAsync(
            new ErrorEnvelope(new ErrorBody(code, message)),
            OtpJsonContext.Default.ErrorEnvelope);
    }
}
