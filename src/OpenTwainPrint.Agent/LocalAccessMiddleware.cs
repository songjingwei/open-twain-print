using System.Net;

namespace OpenTwainPrint.Agent;

public sealed class LocalAccessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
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
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(
                new ErrorEnvelope(new("auth.forbidden", "Loopback access only.")),
                OtpJsonContext.Default.ErrorEnvelope);
            return;
        }

        var origin = request.Headers.Origin.ToString();
        if (!string.IsNullOrEmpty(origin))
        {
            headers.AccessControlAllowOrigin = origin;
            headers.Vary = "Origin";
            if (HttpMethods.IsOptions(request.Method))
            {
                headers.Vary = "Origin, Access-Control-Request-Method, Access-Control-Request-Headers";
                headers.AccessControlAllowMethods = "GET, POST, DELETE, OPTIONS";
                headers.AccessControlAllowHeaders = "Content-Type, Idempotency-Key, X-OTP-Local";
                if (request.Headers["Access-Control-Request-Private-Network"] == "true")
                    headers["Access-Control-Allow-Private-Network"] = "true";
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }
        }

        await next(context);
    }
}
