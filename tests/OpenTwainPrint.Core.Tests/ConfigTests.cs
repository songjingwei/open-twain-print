using System.Text.Json;
using Microsoft.Data.Sqlite;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class ConfigTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("otp-config-").FullName;
    public void Dispose() => TestDataDirectory.Delete(_dir);
    private PresetSnapshot Call(string action = "read", string? revision = null, PresetFile? config = null, string kind = "scan") =>
        new DevicePresets(_dir).Execute(kind, action, JsonSerializer.SerializeToElement(new { revision, config }, JsonConfig.Json));

    [Fact]
    public void PresetsRoundTripAndRejectStaleOrInvalidEdits()
    {
        var first = Call();
        Assert.Equal(3, first.Config.Presets.Length);
        Assert.Equal("blackWhite", first.Config.Presets[2].ColorMode);
        var print = Call(kind: "print");
        Assert.Single(print.Config.Presets);
        var custom = first.Config.Presets[0] with { Name = "语文周测", Dpi = 200 };
        var updated = Call("replace", first.Revision, first.Config with { Presets = [custom] });
        Assert.Equal(custom, Assert.Single(Call().Config.Presets));
        Assert.Equal(409, Assert.Throws<JobException>(() => Call("reset", first.Revision)).StatusCode);
        Assert.Throws<JobException>(() => Call("replace", updated.Revision, print.Config));
        Assert.Throws<JobException>(() => Call("replace", updated.Revision, first.Config with { Presets = [custom, custom] }));
        Assert.Throws<JobException>(() => Call("replace", updated.Revision, first.Config with { Presets = [custom with { Dpi = -1 }] }));
        Assert.Equal(updated.Revision, Call().Revision);
        Assert.Equal(first.Revision, Call("reset", updated.Revision).Revision);
        Assert.False(File.Exists(SafePaths.DatabasePath(_dir)));
    }

    [Fact]
    public async Task ConcurrentWritersCannotOverwriteEachOther()
    {
        var first = Call();
        var results = await Task.WhenAll(Enumerable.Range(1, 8).Select(index => Task.Run(() =>
        {
            var item = first.Config.Presets[0] with { Name = $"试卷 {index}" };
            try { return Call("replace", first.Revision, first.Config with { Presets = [item] }).Revision; }
            catch (JobException ex) when (ex.Code == "config.changed") { return null; }
        })));
        Assert.Equal(Call().Revision, Assert.Single(results, revision => revision != null));
    }

    [Fact]
    public void TruncatedFileRecoversButFutureVersionIsNeverReplaced()
    {
        var first = Call();
        Call("replace", first.Revision, first.Config with { Presets = [] });
        var path = Path.Combine(_dir, "config", "scan-presets.json");
        File.WriteAllText(path, "{");
        Assert.Equal(first.Revision, Call().Revision);
        Assert.Equal("{", File.ReadAllText(path + ".invalid"));
        const string future = """{"version":2,"newSetting":true}""";
        File.WriteAllText(path, future);
        Assert.Throws<JobException>(() => Call());
        Assert.Equal(future, File.ReadAllText(path));
    }

    [Fact]
    public void LegacyOffsetsMigrateOnceWithoutReappearingAfterDeletion()
    {
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource = SafePaths.DatabasePath(_dir), Pooling = false}.ToString()))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE print_offsets(path TEXT PRIMARY KEY,x REAL,y REAL); INSERT INTO print_offsets VALUES ($key,1.5,-2)";
            cmd.Parameters.AddWithValue("$key", JsonSerializer.Serialize(new {DeviceId = "mock-printer", DriverName = (string?)null,
                PaperTray = "tray-1", MediaSize = new MediaSize(210,297), Edge = "simplex"}));
            cmd.ExecuteNonQuery();
        }
        var device = new MockDeviceProvider().Find("mock-printer")!;
        var request = JsonSerializer.SerializeToElement(new { deviceId = device.DeviceId, options = new { paperTray = "tray-1",
            mediaSize = new { widthMm = 210, heightMm = 297 }, scaling = "none", offsetMm = new {x=0,y=0}, copies=1, duplex=false, color=true }});
        CalibrationResult Run(string action) => new PrintCalibrations(_dir).Execute(action, request, device);
        Assert.Equal(new CalibrationResult(true,1.5,-2), Run("read"));
        Run("delete");
        Assert.False(Run("read").Found);
        Assert.True(File.Exists(Path.Combine(_dir, "config", "calibrations.json")));
    }
}
