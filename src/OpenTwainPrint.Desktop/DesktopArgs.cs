namespace OpenTwainPrint.Desktop;

/// <summary>
/// Agent launches this process with <c>--agent-url</c> and optional <c>--parent-pid</c>.
/// Missing URL defaults to <c>http://127.0.0.1:19876/</c>. Non-loopback hosts are rejected.
/// </summary>
public sealed record DesktopArgs(Uri AgentUrl, int ParentPid)
{
    public const string DefaultAgentUrl = "http://127.0.0.1:19876/";

    public static DesktopArgs Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? url = null;
        int? pid = null;
        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (token is "--agent-url" or "-agent-url")
            {
                if (i + 1 >= args.Length)
                    throw new ArgumentException("Desktop requires --agent-url <http loopback origin>.");
                url = args[++i];
            }
            else if (token.StartsWith("--agent-url=", StringComparison.OrdinalIgnoreCase))
            {
                url = token["--agent-url=".Length..];
            }
            else if (token is "--parent-pid" or "-parent-pid")
            {
                if (i + 1 >= args.Length || !int.TryParse(args[i + 1], out var parsed) || parsed <= 0)
                    throw new ArgumentException("Desktop requires --parent-pid <agent pid>.");
                pid = parsed;
                i++;
            }
            else if (token.StartsWith("--parent-pid=", StringComparison.OrdinalIgnoreCase))
            {
                var raw = token["--parent-pid=".Length..];
                if (!int.TryParse(raw, out var parsed) || parsed <= 0)
                    throw new ArgumentException("Desktop requires --parent-pid <agent pid>.");
                pid = parsed;
            }
        }

        var origin = RequireLoopbackOrigin(url ?? DefaultAgentUrl);
        return new DesktopArgs(origin, pid ?? 0);
    }

    public static Uri RequireLoopbackOrigin(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri))
            throw new ArgumentException("Desktop requires --agent-url <http loopback origin>.");
        return RequireLoopbackOrigin(uri);
    }

    public static Uri RequireLoopbackOrigin(Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        if (!baseUrl.IsAbsoluteUri)
            throw new ArgumentException("Desktop requires --agent-url <http loopback origin>.");
        if (baseUrl.Scheme is not ("http" or "https"))
            throw new ArgumentException("Only HTTP(S) loopback Agent origins are allowed.");
        if (baseUrl.Port is 0 or -1)
            throw new ArgumentException("Only HTTP(S) loopback Agent origins are allowed.");

        var host = baseUrl.Host.Trim().TrimStart('[').TrimEnd(']');
        if (host is not ("127.0.0.1" or "localhost" or "::1"))
            throw new ArgumentException("Only HTTP(S) loopback Agent origins are allowed.");
        if (!string.IsNullOrEmpty(baseUrl.Query) || !string.IsNullOrEmpty(baseUrl.Fragment))
            throw new ArgumentException("Only HTTP(S) loopback Agent origins are allowed.");
        if (!string.IsNullOrEmpty(baseUrl.AbsolutePath.TrimEnd('/')) && baseUrl.AbsolutePath != "/")
            throw new ArgumentException("Only HTTP(S) loopback Agent origins are allowed.");

        return new UriBuilder(baseUrl.Scheme, host == "::1" ? "::1" : baseUrl.Host, baseUrl.Port).Uri;
    }
}
