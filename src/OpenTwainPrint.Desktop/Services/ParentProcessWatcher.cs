namespace OpenTwainPrint.Desktop.Services;

/// <summary>
/// When Agent launched this process with <c>--parent-pid</c>, exit the desktop UI if that process dies.
/// Does not stop the Agent (the parent is the Agent).
/// </summary>
public sealed class ParentProcessWatcher : IDisposable
{
    private readonly int _pid;
    private readonly Action _onParentExited;
    private readonly CancellationTokenSource _cts = new();
    private int _disposed;

    public ParentProcessWatcher(int pid, Action onParentExited)
    {
        if (pid <= 0)
            throw new ArgumentOutOfRangeException(nameof(pid));
        _pid = pid;
        _onParentExited = onParentExited;
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    public static ParentProcessWatcher? Start(int? pid, Action onParentExited) =>
        pid is > 0 ? new ParentProcessWatcher(pid.Value, onParentExited) : null;

    public static bool IsProcessAlive(int pid)
    {
        if (pid <= 0)
            return false;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            if (!IsProcessAlive(_pid))
            {
                try { _onParentExited(); }
                catch { }
                return;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }
        _cts.Dispose();
    }
}
