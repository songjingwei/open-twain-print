using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class CsprojIsolationTests
{
    [Fact]
    public void Desktop_ReferencesOnlyClient()
    {
        var root = FindRepoRoot();
        var csproj = File.ReadAllText(Path.Combine(root, "src", "OpenTwainPrint.Desktop", "OpenTwainPrint.Desktop.csproj"));
        Assert.Contains("OpenTwainPrint.Client", csproj);
        Assert.DoesNotContain("OpenTwainPrint.Core", csproj);
        Assert.DoesNotContain("OpenTwainPrint.Agent", csproj);
        Assert.DoesNotContain("net10.0-windows", csproj);
    }

    [Fact]
    public void Desktop_Sources_DoNotUseCoreOrAgentNamespaces()
    {
        var root = FindRepoRoot();
        var files = Directory.GetFiles(Path.Combine(root, "src", "OpenTwainPrint.Desktop"), "*.cs", SearchOption.AllDirectories);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("OpenTwainPrint.Core", text);
            Assert.DoesNotContain("OpenTwainPrint.Agent", text);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "OpenTwainPrint.slnx")))
                return dir;
            dir = Path.GetDirectoryName(dir) ?? "";
        }

        throw new DirectoryNotFoundException("repo root");
    }
}
