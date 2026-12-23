using System.Net;

namespace OpenTwainPrint.Agent;

public enum ApiAccess { Console, Public, Pair, Devices, Scan, Print, Ticket, Events }

public sealed class LocalAccessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, PairingService pairing)
    {
        var request = context.Request;
        var headers = context.Response.Headers;
        headers.XFrameOptions = "DENY";
        headers.CacheControl = "no-store";
        var host = request.Host;
        if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) ||
            (host.Port ?? (request.IsHttps ? 443 : 80)) != context.Connection.LocalPort ||
            host.Host.ToLowerInvariant() is not ("127.0.0.1" or "localhost" or "[::1]"))
        {
            await Deny(context);
            return;
        }

        var endpoint = context.GetEndpoint();
        // Management and unclassified endpoints default to console-only.
        var policy = endpoint?.Metadata.OfType<ApiAccess>().SingleOrDefault() ?? ApiAccess.Console;
        var ws = context.WebSockets.IsWebSocketRequest;
        var origin = request.Headers.Origin.ToString();
        var hasOrigin = request.Headers.ContainsKey("Origin");
        var local = new Uri($"{request.Scheme}://{host}").GetLeftPart(UriPartial.Authority);
        var cross = hasOrigin && origin != local;
        if ((!hasOrigin && (ws || request.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site")) ||
            (ws && (policy != ApiAccess.Events || request.QueryString.HasValue || request.Headers.ContainsKey("Authorization"))))
        {
            await Deny(context);
            return;
        }

        if (cross)
        {
            if (!pairing.Allows(origin) || request.Headers.ContainsKey("X-OTP-Console"))
            {
                await Deny(context);
                return;
            }
            if (HttpMethods.IsOptions(request.Method))
            {
                await Preflight(context, origin);
                return;
            }
            if (policy == ApiAccess.Console)
            {
                await Deny(context);
                return;
            }
            headers.AccessControlAllowOrigin = origin;
            headers.Vary = "Origin";
            if (!ws && policy != ApiAccess.Pair)
            {
                var auth = request.Headers.Authorization.ToString();
                var access = pairing.Authenticate(origin, auth);
                if (access == null)
                {
                    await Deny(context, 401, auth.Length == 0 ? "auth.missing" : "auth.invalid");
                    return;
                }
                if ((policy == ApiAccess.Scan && !access.Scan) || (policy == ApiAccess.Print && !access.Print))
                {
                    await Deny(context);
                    return;
                }
                context.Items[typeof(Access)] = access;
            }
        }
        else
        {
            if (policy == ApiAccess.Pair || request.Headers.ContainsKey("Authorization"))
            {
                await Deny(context);
                return;
            }
            if ((endpoint != null || request.Path.StartsWithSegments("/api/v1")) && policy != ApiAccess.Public && !ws &&
                request.Headers["X-OTP-Console"].ToString() != "1")
            {
                await Deny(context, 401, "auth.missing");
                return;
            }
            context.Items[typeof(Access)] = Access.Console;
        }
        await next(context);
    }

    private static Task Preflight(HttpContext context, string origin)
    {
        var request = context.Request;
        var path = request.Path.Value!.TrimEnd('/').ToLowerInvariant();
        var method = request.Headers.AccessControlRequestMethod.ToString();
        var requested = request.Headers.GetCommaSeparatedValues("Access-Control-Request-Headers");
        if (!(path is "/api/v1/auth/pair" or "/api/v1/auth/ws-ticket" or "/api/v1/health" or "/api/v1/version" or
                  "/api/v1/mock/marks.pdf" || request.Path.StartsWithSegments("/api/v1/devices") ||
                  request.Path.StartsWithSegments("/api/v1/scan/jobs") || request.Path.StartsWithSegments("/api/v1/print/jobs")) ||
            method is not ("GET" or "POST" or "DELETE") ||
            requested.Any(h => h.ToLowerInvariant() is not ("authorization" or "content-type" or "idempotency-key")))
            return Deny(context);

        var headers = context.Response.Headers;
        headers.AccessControlAllowOrigin = origin;
        headers.Vary = "Origin, Access-Control-Request-Method, Access-Control-Request-Headers";
        headers.AccessControlAllowMethods = method;
        headers.AccessControlAllowHeaders = "Authorization, Content-Type, Idempotency-Key";
        if (request.Headers["Access-Control-Request-Private-Network"] == "true")
            headers["Access-Control-Allow-Private-Network"] = "true";
        context.Response.StatusCode = 204;
        return Task.CompletedTask;
    }

    private static Task Deny(HttpContext context, int status = 403, string code = "auth.forbidden")
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new ErrorEnvelope(new(code, "Access denied.")), OtpJsonContext.Default.ErrorEnvelope);
    }
}
