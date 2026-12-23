using System.Security.Cryptography;
using System.Text.Json;
using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

public sealed record Grant(string Origin, bool Scan, bool Print);
public sealed record ChangeOrigin(string Origin, bool? Scan, bool? Print, bool Confirm);
public sealed record PairRequest(string Code);
public sealed record PairCode(string Code, DateTime ExpiresAt);
public sealed record Credentials(string AccessToken, DateTime ExpiresAt, string Origin, bool Scan, bool Print);

public sealed class Access(Grant grant, DateTime expiresAt, CancellationToken ended)
{
    public static readonly Access Console = new(new Grant("", true, true), DateTime.MaxValue, CancellationToken.None);
    public string Subject => grant.Origin;
    public bool Scan => grant.Scan;
    public bool Print => grant.Print;
    public CancellationToken Ended => ended;
    public bool Valid => !Ended.IsCancellationRequested && DateTime.UtcNow < expiresAt;
    public bool CanSee(DeviceAdapter device) =>
        (Scan && device.Scanner is not null) || (Print && (device.Printer is not null || device.IsPrintQueue));

    public static Access Current(HttpContext context) => (Access)context.Items[typeof(Access)]!;
}

public sealed class PairingService
{
    private readonly object _gate = new();
    private readonly string _path;
    private Dictionary<string, Grant> _grants;
    private readonly Dictionary<string, PairCode> _codes = new();
    private readonly Dictionary<string, (Access Access, CancellationTokenSource Lifetime)> _sessions = new();
    private readonly TimeSpan _codeLifetime;
    private readonly TimeSpan _sessionLifetime;

    public PairingService(OtpOptions options, IConfiguration configuration)
    {
        _path = Path.Combine(options.DataDirectory, "origins.json");
        _grants = File.Exists(_path)
            ? JsonSerializer.Deserialize<Grant[]>(File.ReadAllBytes(_path))!.ToDictionary(g => g.Origin)
            : new();
        if (_grants.Values.Any(g => !IsBusinessOrigin(g.Origin) || !(g.Scan || g.Print)))
            throw new InvalidDataException("Invalid origin or permissions in origins.json.");
        _codeLifetime = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("OTP_CODE_SECONDS", 300), 1, 300));
        _sessionLifetime = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("OTP_SESSION_SECONDS", 1800), 1, 3600));
    }

    public static bool IsBusinessOrigin(string? origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6 &&
        uri.Port > 0 && uri.UserInfo.Length == 0 && origin.All(char.IsAscii) &&
        origin == uri.GetLeftPart(UriPartial.Authority) && !uri.Host.Contains('*');

    public bool Allows(string origin)
    {
        lock (_gate) return _grants.ContainsKey(origin);
    }

    public Grant[] List()
    {
        lock (_gate) return _grants.Values.ToArray();
    }

    public IResult Change(ChangeOrigin input, bool revoke, HttpRequest request)
    {
        if (!input.Confirm || !IsBusinessOrigin(input.Origin) ||
            (!revoke && (input.Origin == new Uri($"{request.Scheme}://{request.Host}").GetLeftPart(UriPartial.Authority) ||
                input.Scan is null || input.Print is null || !(input.Scan.Value || input.Print.Value))))
            return Results.BadRequest(new ErrorEnvelope(new("validation.invalidRequest", "Confirm an exact HTTPS origin and permissions.")));

        lock (_gate)
        {
            var updated = new Dictionary<string, Grant>(_grants);
            if (revoke) updated.Remove(input.Origin);
            else updated[input.Origin] = new(input.Origin, input.Scan == true, input.Print == true);
            File.WriteAllBytes(_path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(updated.Values));
            File.Move(_path + ".tmp", _path, overwrite: true);
            _grants = updated;
            _codes.Remove(input.Origin);
            foreach (var (token, session) in _sessions.ToArray())
            {
                if (session.Access.Subject != input.Origin && session.Access.Valid) continue;
                _sessions.Remove(token);
                session.Lifetime.Cancel();
                session.Lifetime.Dispose();
            }
            if (revoke) return Results.Ok(new { ok = true });
            var code = new PairCode(Convert.ToHexString(RandomNumberGenerator.GetBytes(6)), DateTime.UtcNow + _codeLifetime);
            _codes[input.Origin] = code;
            return Results.Ok(code);
        }
    }

    public IResult Pair(string origin, string code)
    {
        lock (_gate)
        {
            if (!_codes.TryGetValue(origin, out var issued) || issued.ExpiresAt <= DateTime.UtcNow || issued.Code != code)
                return Results.Json(new ErrorEnvelope(new("auth.invalid", "Invalid or expired pairing code.")), statusCode: 401);
            _codes.Remove(origin);
            var grant = _grants[origin];
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var expiresAt = DateTime.UtcNow + _sessionLifetime;
            var lifetime = new CancellationTokenSource(_sessionLifetime);
            _sessions[token] = (new Access(grant, expiresAt, lifetime.Token), lifetime);
            return Results.Ok(new Credentials(token, expiresAt, origin, grant.Scan, grant.Print));
        }
    }

    public Access? Authenticate(string origin, string authorization)
    {
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        lock (_gate)
            return _sessions.TryGetValue(authorization[7..], out var session) &&
                   session.Access.Subject == origin && session.Access.Valid ? session.Access : null;
    }
}
