using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class PrintCalibrationTests
{
    [Fact]
    public void SavedOffsetsSurviveReopenAndNeverCrossPaperPaths()
    {
        var directory = Directory.CreateTempSubdirectory("otp-offsets-").FullName;
        try
        {
            var provider = new MockDeviceProvider();
            CalibrationResult Run(string action, string deviceId = "mock-printer", string tray = "tray-1",
                string edge = "shortEdge", int width = 210, double x = -1.2, string scaling = "none")
            {
                var request = JsonSerializer.SerializeToElement(new { deviceId, options = new {
                    paperTray = tray, mediaSize = new { widthMm = width, heightMm = 297 }, scaling,
                    duplex = true, duplexEdge = edge, copies = 1, color = true, offsetMm = new { x, y = 0.8 }
                }});
                return new PrintCalibrations(directory).Execute(action, request, provider.Find(deviceId)!);
            }
            Assert.False(Run("read").Found);
            Run("save");
            Assert.Equal(new CalibrationResult(true, -1.2, 0.8), Run("read", x: 0));
            Assert.False(Run("read", edge: "longEdge").Found);
            Assert.False(Run("read", deviceId: "mock-01").Found);
            Assert.False(Run("read", tray: "byPassTray").Found);
            Assert.False(Run("read", width: 200).Found);
            Assert.Throws<JobException>(() => Run("save", x: 12));
            Assert.Throws<JobException>(() => Run("save", scaling: "fit"));
            Run("save", x: 0.4);
            Assert.Equal(0.4, Run("read").X);
            Run("delete");
            Assert.False(Run("read").Found);
        }
        finally { TestDataDirectory.Delete(directory); }
    }
}
