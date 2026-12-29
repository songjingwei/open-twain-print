using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace OpenTwainPrint.Core;

public sealed record CalibrationResult(bool Found, double X = 0, double Y = 0);

public sealed class PrintCalibrations(string directory)
{
    private readonly string _path = Path.Combine(directory, "config", "calibrations.json");
    private sealed record PaperPath(string DeviceId, string PaperTray, MediaSize MediaSize, string Edge, string? DriverName = null);
    private sealed record Entry(PaperPath Path, double X, double Y);
    private sealed record Config(int Version, List<Entry> Calibrations);

    private Config Migrate()
    {
        var config = new Config(1, []);
        var database = SafePaths.DatabasePath(directory);
        if (!File.Exists(database)) return config;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='print_offsets'";
        if (command.ExecuteScalar() is null) return config;
        command.CommandText = "SELECT path,x,y FROM print_offsets";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var path = JsonSerializer.Deserialize<PaperPath>(reader.GetString(0)) ?? throw JsonConfig.Invalid();
            config.Calibrations.Add(new(path, reader.GetDouble(1), reader.GetDouble(2)));
        }
        return config;
    }

    private static void Validate(Config config)
    {
        if (config.Version != 1 || config.Calibrations is null) throw JsonConfig.Invalid();
        var seen = new HashSet<PaperPath>();
        foreach (var entry in config.Calibrations)
        {
            if (entry?.Path is not { } path || !seen.Add(path) || string.IsNullOrWhiteSpace(path.DeviceId) ||
                string.IsNullOrWhiteSpace(path.PaperTray) || path.MediaSize is not { WidthMm: > 0, HeightMm: > 0 } ||
                path.Edge is not ("simplex" or "longEdge" or "shortEdge") ||
                Math.Abs(entry.X) > 10 || Math.Abs(entry.Y) > 10) throw JsonConfig.Invalid();
        }
    }

    public CalibrationResult Execute(string action, JsonElement request, DeviceAdapter device)
    {
        if (device.Printer is null || device.DiscoveryOnly || device.Capabilities.PrintOptions is not { } caps ||
            JobRequestFields.RequireString(request, "deviceId") != device.DeviceId)
            throw new JobException(400, "device.capabilityMismatch", "Select a printable queue.");
        device.Printer.Validate(request);
        var capabilities = OperatingSystem.IsWindows() && device.Printer is WindowsPdfPrinter printer
            ? printer.CurrentCapabilities : device.Capabilities;
        var p = RequestValidation.GetPrintOptions(request, capabilities);
        if (p.Scaling != "none" || p.MockScenario != "normal")
            throw JobRequestFields.Invalid("Calibration requires actual size and normal printing.");
        var key = new PaperPath(device.DeviceId, p.PaperTray, p.MediaSize,
            p.Duplex ? p.DuplexEdge : "simplex", device.DriverName);
        lock (JsonConfig.Gate)
        {
            var config = JsonConfig.Read(_path, Migrate, Validate);
            var entries = config.Calibrations;
            var saved = entries.SingleOrDefault(e => e.Path == key);
            if (action == "read")
            {
                if (saved is null) return new(false);
                if (!caps.OffsetMm.Contains(saved.X) || !caps.OffsetMm.Contains(saved.Y))
                    throw new JobException(409, "device.capabilityMismatch", "The stored offsets exceed current limits.");
                return new(true, saved.X, saved.Y);
            }
            if (action is not ("save" or "delete")) throw JobRequestFields.Invalid("Invalid calibration action.");
            if (saved != null) entries.Remove(saved);
            if (action == "save") entries.Add(new(key, p.OffsetMm.X, p.OffsetMm.Y));
            Validate(config);
            JsonConfig.Write(_path, config);
            return action == "save" ? new(true, p.OffsetMm.X, p.OffsetMm.Y) : new(false);
        }
    }
}
