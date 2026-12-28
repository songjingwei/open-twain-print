namespace OpenTwainPrint.Client;

internal static class Loopback
{
    public const string ApiPrefix = "/api/v1";
    public const string MockDeviceId = "mock-01";

    public static Uri RequireLoopbackOrigin(Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        if (!baseUrl.IsAbsoluteUri)
            throw new ArgumentException("Expected an HTTP(S) loopback Agent origin.", nameof(baseUrl));

        if (baseUrl.Scheme is not ("http" or "https"))
            throw new ArgumentException("Expected an HTTP(S) loopback Agent origin.", nameof(baseUrl));

        // Uri.Host for IPv6 is "[::1]", matching Agent LocalAccessMiddleware / TS SDK hostname.
        if (baseUrl.Host is not ("127.0.0.1" or "localhost" or "[::1]"))
            throw new ArgumentException("Expected an HTTP(S) loopback Agent origin.", nameof(baseUrl));

        if (!string.IsNullOrEmpty(baseUrl.UserInfo))
            throw new ArgumentException("Expected an HTTP(S) loopback Agent origin.", nameof(baseUrl));

        if (!string.IsNullOrEmpty(baseUrl.AbsolutePath.TrimEnd('/')) && baseUrl.AbsolutePath != "/")
            throw new ArgumentException("Expected an HTTP(S) loopback Agent origin.", nameof(baseUrl));

        if (!string.IsNullOrEmpty(baseUrl.Query) || !string.IsNullOrEmpty(baseUrl.Fragment))
            throw new ArgumentException("Expected an HTTP(S) loopback Agent origin.", nameof(baseUrl));

        return new Uri(baseUrl.GetLeftPart(UriPartial.Authority) + "/");
    }

    public static string Join(Uri origin, string path) => new Uri(origin, path).ToString();

    public static Uri EventsUrl(Uri origin)
    {
        var builder = new UriBuilder(origin)
        {
            Path = ApiPrefix + "/events",
            Query = string.Empty,
            Fragment = string.Empty,
        };
        builder.Scheme = origin.Scheme == "https" ? "wss" : "ws";
        return builder.Uri;
    }
}
