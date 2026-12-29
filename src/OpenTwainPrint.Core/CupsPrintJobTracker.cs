using System.Globalization;
using System.Net.Http.Headers;

namespace OpenTwainPrint.Core;

internal sealed class CupsPrintJobTracker : IPrintJobTracker
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(1)
    }) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 512 * 1024 };

    internal static readonly CupsPrintJobTracker Instance = new();
    private readonly Func<Uri, int, CancellationToken, Task<byte[]?>> _fetch;

    internal CupsPrintJobTracker(Func<Uri, int, CancellationToken, Task<byte[]?>>? fetch = null)
    {
        _fetch = fetch ?? FetchLocalAsync;
    }

    public async Task<NativeJobObservation?> QueryAsync(
        PrintJobBinding binding, DeviceAdapter? device, CancellationToken cancellationToken)
    {
        if (device is null || !TryCupsJob(binding.ExternalJobId, device.Name, out var jobId))
            return Unavailable(binding, "unverified");
        try
        {
            var bytes = await _fetch(LocalPrinter(device.Name), jobId, cancellationToken).ConfigureAwait(false);
            if (bytes is null) return Unavailable(binding);
            var observation = IppJobAttributes.ToObservation(jobId, binding.Binding, bytes);
            return observation is null
                ? Unavailable(binding, "unverified")
                : observation with { Source = PrintJobSources.Cups, ExternalJobId = binding.ExternalJobId! };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return Unavailable(binding);
        }
    }

    internal static bool TryCupsJob(string? externalJobId, string queueName, out int jobId)
    {
        jobId = 0;
        if (string.IsNullOrEmpty(externalJobId) || string.IsNullOrEmpty(queueName)) return false;
        var prefix = queueName + "-";
        if (!externalJobId.StartsWith(prefix, StringComparison.Ordinal)) return false;
        return int.TryParse(externalJobId.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out jobId) && jobId > 0;
    }

    private static Uri LocalPrinter(string queueName) =>
        new UriBuilder("ipp", "127.0.0.1", 631, "/printers/" + Uri.EscapeDataString(queueName)).Uri;

    private static async Task<byte[]?> FetchLocalAsync(Uri printer, int jobId, CancellationToken cancellationToken)
    {
        var target = new UriBuilder(printer) { Scheme = "http", Port = 631 }.Uri;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        using var body = new ByteArrayContent(IppJobAttributes.GetJobAttributes(printer, jobId, IppJobAttributes.Requested));
        body.Headers.ContentType = new MediaTypeHeaderValue("application/ipp");
        using var response = await Client.PostAsync(target, body, timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode ||
            !string.Equals(response.Content.Headers.ContentType?.MediaType, "application/ipp", StringComparison.OrdinalIgnoreCase))
            return null;
        return await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
    }

    private static NativeJobObservation Unavailable(PrintJobBinding binding, string reason = "unavailable") =>
        new(PrintJobSources.Cups, binding.ExternalJobId ?? "", binding.Binding, PrintTrackingStates.Unavailable,
            [reason], null, null, null, null, DateTimeOffset.UtcNow, Live: false);
}
