using System.Net;
using System.Net.Http.Headers;
using Microsoft.Win32;

namespace OpenTwainPrint.Core;

/// <summary>Only query an endpoint bound to the installed spooler port. Never use a request URL,
/// the editable queue location, a queue display name or a host inferred from a port name.</summary>
internal static class QueueIppEndpoint
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(1), MaxConnectionsPerServer = 2
    }) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 512 * 1024 };

    internal static Uri? Resolve(string? port)
    {
        if (string.IsNullOrWhiteSpace(port)) return null;
        if (Uri.TryCreate(port, UriKind.Absolute, out var uri) && uri.Scheme is "ipp" or "ipps")
            return uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.Query.Length == 0 &&
                uri.Host.Length > 0 && !uri.IsLoopback ? uri : null;

        if (!OperatingSystem.IsWindows() || !port.StartsWith("WSD-", StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(port.AsSpan(4), "D", out var portId)) return null;

        const string system = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet";
        var key = $@"{system}\Control\Print\Monitors\WSD Port\Ports\WSD-{portId:D}";
        if (!Guid.TryParse(Registry.GetValue(key, "Printer UUID", null) as string, out var uuid)) return null;
        var device = $@"{system}\Enum\SWD\DAFWSDProvider\urn:uuid:{uuid:D}";
        return FromWsdLocation(Registry.GetValue(device, "LocationInformation", null) as string);
    }

    internal static Uri? FromWsdLocation(string? location)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length != 0 || !IPAddress.TryParse(uri.IdnHost, out var address) ||
            IPAddress.IsLoopback(address) || !(address.IsIPv6UniqueLocal || address.GetAddressBytes() is
                [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _])) return null;
        // A WSD metadata path is not an IPP resource. Use only the device's own LAN address
        // and the standard IPP Everywhere endpoint, without following advertised links.
        return new UriBuilder("ipp", address.ToString(), 631, "/ipp/print").Uri;
    }

    public static async Task<PaperSizeCapabilities?> QueryAsync(string? port, CancellationToken token)
    {
        try
        {
            if (Resolve(port) is not { } printer) return null;
            var target = new UriBuilder(printer)
            {
                Scheme = printer.Scheme == "ipps" ? "https" : "http",
                Port = printer.Port == -1 ? 631 : printer.Port
            };
            using var body = new ByteArrayContent(IppPaperSizes.GetPrinterAttributes(printer));
            body.Headers.ContentType = new MediaTypeHeaderValue("application/ipp");
            using var response = await Client.PostAsync(target.Uri, body, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || !string.Equals(response.Content.Headers.ContentType?.MediaType,
                "application/ipp", StringComparison.OrdinalIgnoreCase)) return null;
            return IppPaperSizes.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or
            UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    public static async Task<DeviceLiveSnapshot?> QueryTelemetryAsync(string? port, string[]? trayIds, CancellationToken token)
    {
        try
        {
            if (Resolve(port) is not { } printer) return null;
            var target = new UriBuilder(printer)
            {
                Scheme = printer.Scheme == "ipps" ? "https" : "http",
                Port = printer.Port == -1 ? 631 : printer.Port
            };
            using var body = new ByteArrayContent(IppAttributes.GetPrinterAttributes(printer, IppPrinterTelemetry.RequestedAttributes));
            body.Headers.ContentType = new MediaTypeHeaderValue("application/ipp");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            using var response = await Client.PostAsync(target.Uri, body, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || !string.Equals(response.Content.Headers.ContentType?.MediaType,
                "application/ipp", StringComparison.OrdinalIgnoreCase)) return null;
            return IppPrinterTelemetry.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false), trayIds);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or
            UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or FormatException)
        {
            return null;
        }
    }
}
