using System.Net.Http.Headers;

namespace OpenTwainPrint.Core;

internal sealed class IppPrintJobTracker : IPrintJobTracker
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(2)
    }) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 512 * 1024 };

    internal static readonly IppPrintJobTracker Instance = new();

    public async Task<NativeJobObservation?> QueryAsync(
        PrintJobBinding binding, DeviceAdapter? device, CancellationToken cancellationToken)
    {
        if (binding.ExternalJobId is null || !int.TryParse(binding.ExternalJobId, out var jobId) || jobId <= 0)
            return null;
        if (QueueIppEndpoint.Resolve(device?.QueuePort) is not { } printer)
        {
            return new NativeJobObservation(
                PrintJobSources.Ipp, binding.ExternalJobId, binding.Binding, PrintTrackingStates.Unavailable,
                ["unavailable"], null, null, null, null, DateTimeOffset.UtcNow, Live: false);
        }

        try
        {
            var target = new UriBuilder(printer)
            {
                Scheme = printer.Scheme == "ipps" ? "https" : "http",
                Port = printer.Port < 0 ? 631 : printer.Port
            };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            using var body = new ByteArrayContent(IppJobAttributes.GetJobAttributes(printer, jobId, IppJobAttributes.Requested));
            body.Headers.ContentType = new MediaTypeHeaderValue("application/ipp");
            using var response = await Client.PostAsync(target.Uri, body, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode ||
                !string.Equals(response.Content.Headers.ContentType?.MediaType, "application/ipp", StringComparison.OrdinalIgnoreCase))
            {
                return Unavailable(binding);
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            return IppJobAttributes.ToObservation(jobId, binding.Binding, bytes) ?? Unavailable(binding, "unverified");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or
            UnauthorizedAccessException or FormatException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Unavailable(binding);
        }
    }

    private static NativeJobObservation Unavailable(PrintJobBinding binding, string reason = "unavailable") =>
        new(PrintJobSources.Ipp, binding.ExternalJobId!, binding.Binding, PrintTrackingStates.Unavailable,
            [reason], null, null, null, null, DateTimeOffset.UtcNow, Live: false);
}
