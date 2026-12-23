using System.Diagnostics;
using System.Text.RegularExpressions;

namespace OpenTwainPrint.Agent.Integration;

/// <summary>Runs Agent in a child process; does not delete <paramref name="dataDirectory"/> (fixture owns temp dir lifecycle).</summary>
public sealed class AgentProcessHost : IAsyncDisposable
{
    private static readonly Regex ListeningRegex = new(
        @"Now listening on:\s*(?<url>https?://127\.0\.0\.1:(?<port>\d+))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly Process _process;
    private bool _disposed;

    public string BaseUrl { get; private init; } = "";
    public int Port { get; private init; }
    public string Origin => BaseUrl;
    public string DataDirectory { get; private init; } = "";

    private AgentProcessHost(Process process, string dataDirectory, int port, string baseUrl)
    {
        _process = process;
        DataDirectory = dataDirectory;
        Port = port;
        BaseUrl = baseUrl;
    }

    public static Task<AgentProcessHost> StartAsync(string dataDirectory, CancellationToken ct = default) =>
        StartAsync(dataDirectory, trustedOrigin: null, ct);

    public static async Task<AgentProcessHost> StartAsync(
        string dataDirectory,
        string? trustedOrigin,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        Directory.CreateDirectory(dataDirectory);

        var agentDir = AppContext.BaseDirectory;
        var dllPath = Path.Combine(agentDir, "OpenTwainPrint.Agent.dll");
        var runtimeConfig = Path.Combine(agentDir, "OpenTwainPrint.Agent.runtimeconfig.json");
        var depsJson = Path.Combine(agentDir, "OpenTwainPrint.Agent.deps.json");
        if (!File.Exists(dllPath) || !File.Exists(runtimeConfig) || !File.Exists(depsJson))
        {
            throw new FileNotFoundException(
                $"Agent build output missing in {agentDir}. Build before running integration tests.",
                dllPath);
        }

        var listenTcs = new TaskCompletionSource<(int Port, string Url)>(TaskCreationOptions.RunContinuationsAsynchronously);

        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = agentDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(dllPath);
        psi.Environment["OTP_DATA_DIR"] = dataDirectory;
        psi.Environment["Kestrel__Endpoints__Http__Url"] = "http://127.0.0.1:0";
        if (string.IsNullOrWhiteSpace(trustedOrigin))
            psi.Environment.Remove("OTP_TRUSTED_ORIGIN");
        else
            psi.Environment["OTP_TRUSTED_ORIGIN"] = trustedOrigin;

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        void OnLine(string? line)
        {
            if (string.IsNullOrEmpty(line)) return;
            var m = ListeningRegex.Match(line);
            if (m.Success)
            {
                listenTcs.TrySetResult((int.Parse(m.Groups["port"].Value), m.Groups["url"].Value.TrimEnd('/')));
            }
        }

        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        process.Exited += (_, _) => listenTcs.TrySetException(
            new InvalidOperationException($"Agent exited with code {process.ExitCode} before listening."));

        if (!process.Start()) throw new InvalidOperationException("Failed to start Agent via dotnet dll.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            var (port, url) = await listenTcs.Task.WaitAsync(TimeSpan.FromSeconds(90), ct).ConfigureAwait(false);
            await WaitHealthAsync(url, process, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            return new AgentProcessHost(process, dataDirectory, port, url);
        }
        catch
        {
            TryKill(process);
            throw;
        }
    }

    public void Kill() => TryKill(_process);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        TryKill(_process);
        if (!_process.HasExited)
        {
            try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); }
            catch { TryKill(_process); }
        }

        _process.Dispose();
    }

    private static async Task WaitHealthAsync(string baseUrl, Process process, TimeSpan timeout, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            ct.ThrowIfCancellationRequested();
            if (process.HasExited)
                throw new InvalidOperationException($"Agent exited {process.ExitCode} during health wait.");

            try
            {
                if ((await http.GetAsync(baseUrl + "/api/v1/health", ct).ConfigureAwait(false)).IsSuccessStatusCode)
                    return;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }

            await Task.Delay(200, ct).ConfigureAwait(false);
        }

        throw new TimeoutException($"Health timeout for {baseUrl}");
    }

    private static void TryKill(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
    }
}
