using System.Net;
using System.Net.NetworkInformation;
using Makaretu.Dns;

namespace OpenTwainPrint.Core;

// Only contact the private address that answered Bonjour. Never resolve an
// arbitrary SRV target, follow a redirect, or use a URL from a print job.
internal static class NetworkPrinterDiscovery
{
    internal static bool PrivateAddress(IPAddress ip) => ip.IsIPv6UniqueLocal || ip.GetAddressBytes() is
        [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    internal static Uri? ParseAddress(string input)
    {
        var text = input.Trim();
        if (text.Length is 0 or > 384 || text.Any(char.IsControl) || text.IndexOfAny(['@', '?', '#', '%', '\\']) >= 0) return null;
        if (IPAddress.TryParse(text, out var ip)) text = new UriBuilder("ipp", ip.ToString(), 631, "/ipp/print").Uri.AbsoluteUri;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("ipp" or "ipps") ||
            !IPAddress.TryParse(uri.IdnHost, out ip) || !PrivateAddress(ip) ||
            !(uri.Port is -1 or 631 || (uri.Scheme == "ipps" && uri.Port == 443)) ||
            !uri.AbsolutePath.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.')) return null;
        return new UriBuilder(uri.Scheme, ip.ToString(), uri.Port < 0 ? 631 : uri.Port,
            uri.AbsolutePath == "/" ? "/ipp/print" : uri.AbsolutePath).Uri;
    }

    internal static HashSet<IPAddress> LocalAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).ToHashSet();

    internal static async Task<Uri[]> BrowseAsync(CancellationToken token)
    {
        using var mdns = new MulticastService();
        var answers = new Announcements();
        var local = LocalAddresses();
        mdns.AnswerReceived += (_, e) =>
        {
            var ip = e.RemoteEndPoint.Address;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (!PrivateAddress(ip) || local.Contains(ip)) return;
            answers.Add(ip, e.Message.Answers.Concat(e.Message.AdditionalRecords));
        };
        mdns.NetworkInterfaceDiscovered += (_, _) =>
        {
            foreach (var service in new[] { "_ipp._tcp.local", "_ipps._tcp.local" })
                mdns.SendQuery(service, DnsClass.IN, DnsType.PTR);
        };
        mdns.Start();
        // Some responders return only PTR in the first packet.
        await Task.Delay(500, token);
        foreach (var instance in answers.Incomplete())
        {
            mdns.SendQuery(instance, DnsClass.IN, DnsType.SRV);
            mdns.SendQuery(instance, DnsClass.IN, DnsType.TXT);
        }
        await Task.Delay(850, token);
        return answers.Endpoints();
    }

    internal sealed class Announcements
    {
        private readonly Dictionary<(IPAddress Sender, string Service), (int Port, string? Path)> records = new();
        private readonly HashSet<string> instances = new(StringComparer.OrdinalIgnoreCase);

        internal void Add(IPAddress ip, IEnumerable<ResourceRecord> answers)
        {
            lock (records)
            {
                foreach (var record in answers)
                {
                    if (record is PTRRecord pointer && instances.Count < 32)
                    {
                        var instance = pointer.DomainName.ToString().TrimEnd('.').ToLowerInvariant();
                        if (IsPrinter(instance)) instances.Add(instance);
                    }
                    var key = (ip, record.Name.ToString().TrimEnd('.').ToLowerInvariant());
                    if (!IsPrinter(key.Item2) || records.Count >= 64 && !records.ContainsKey(key)) continue;
                    records.TryGetValue(key, out var entry);
                    if (record is SRVRecord srv) entry.Port = srv.Port;
                    else if (record is TXTRecord txt)
                    {
                        var rp = txt.Strings.FirstOrDefault(s => s.StartsWith("rp=", StringComparison.OrdinalIgnoreCase));
                        if (rp != null) entry.Path = rp[3..].TrimStart('/');
                    }
                    else continue;
                    records[key] = entry;
                }
            }
        }

        internal string[] Incomplete()
        {
            lock (records) return instances.Where(instance => !records.Any(r =>
                r.Key.Service == instance && r.Value.Port > 0 && r.Value.Path != null)).ToArray();
        }

        internal Uri[] Endpoints()
        {
            lock (records)
            {
                return records.Where(r => r.Value.Port > 0).Select(r =>
                {
                    var scheme = r.Key.Service.EndsWith("._ipps._tcp.local", StringComparison.Ordinal) ? "ipps" : "ipp";
                    var host = r.Key.Sender.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                        ? $"[{r.Key.Sender}]" : r.Key.Sender.ToString();
                    return ParseAddress($"{scheme}://{host}:{r.Value.Port}/{r.Value.Path ?? "ipp/print"}");
                }).OfType<Uri>().Distinct().Take(24).ToArray();
            }
        }
    }

    private static bool IsPrinter(string name) => name.EndsWith("._ipp._tcp.local", StringComparison.Ordinal) ||
        name.EndsWith("._ipps._tcp.local", StringComparison.Ordinal);
}
