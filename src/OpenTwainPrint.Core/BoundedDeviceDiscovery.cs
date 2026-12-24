namespace OpenTwainPrint.Core;

internal sealed class BoundedDeviceDiscovery(Func<Task<IReadOnlyList<DeviceAdapter>>> discover, TimeSpan timeout)
{
    private readonly object _gate = new();
    private PendingDiscovery? _pending;
    private IReadOnlyList<DeviceAdapter> _lastSuccessful = [];

    public async Task<IReadOnlyList<DeviceAdapter>> DiscoverAsync()
    {
        PendingDiscovery pending;
        lock (_gate)
        {
            if (_pending is null)
            {
                // Native discovery can block before it returns a Task. Keep at most one invocation in flight.
                var operation = Task.Factory.StartNew(discover, CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
                _pending = new PendingDiscovery(operation, Task.WhenAny(operation, Task.Delay(timeout)));
            }

            pending = _pending;
        }

        await pending.BoundedWait.ConfigureAwait(false);
        lock (_gate)
        {
            if (!pending.Operation.IsCompleted)
            {
                return _lastSuccessful;
            }

            if (ReferenceEquals(_pending, pending))
            {
                _pending = null;
                _lastSuccessful = pending.Operation.IsCompletedSuccessfully ? pending.Operation.Result : [];
            }
        }

        return await pending.Operation.ConfigureAwait(false);
    }

    private sealed record PendingDiscovery(Task<IReadOnlyList<DeviceAdapter>> Operation, Task BoundedWait);
}
