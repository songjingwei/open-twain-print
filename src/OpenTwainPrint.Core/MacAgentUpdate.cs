using System.Diagnostics;
using System.Runtime.Versioning;

namespace OpenTwainPrint.Core;

// The MyGo app and the Agent have separate lifetimes. Only install a new
// versioned Agent from the sealed resources of our own Developer ID app.
[SupportedOSPlatform("macos")]
internal static class MacAgentUpdate
{
    public static async Task<string> StageAsync(string image, string version, CancellationToken token)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        if (current.Parent?.Name != "agent" || string.IsNullOrEmpty(version) || version is "." or ".." ||
            version != Path.GetFileName(version)) throw new InvalidDataException("Invalid Agent location");
        var identity = await Run("/usr/bin/codesign", token, "-dv", "--verbose=4", Environment.ProcessPath!);
        const string prefix = "TeamIdentifier=";
        var team = identity.Split('\n').Single(s => s.StartsWith(prefix, StringComparison.Ordinal))[prefix.Length..].Trim();
        if (team.Length != 10 || !team.All(char.IsAsciiLetterOrDigit)) throw new InvalidDataException("Missing team identity");
        var target = Path.Combine(current.Parent.FullName, version);
        var work = current.Parent.CreateSubdirectory(".stage-" + Guid.NewGuid().ToString("N"));
        var mount = work.CreateSubdirectory("image").FullName;
        var mounted = false;
        try
        {
            await Run("/usr/bin/hdiutil", CancellationToken.None, "attach", "-readonly", "-nobrowse", "-mountpoint", mount, image);
            mounted = true;
            var app = Path.Combine(mount, "OpenTwainPrint.app");
            var requirement = $"=anchor apple generic and identifier \"com.songjingwei.opentwainprint.desktop\" and certificate leaf[subject.OU] = \"{team}\"";
            await Run("/usr/bin/codesign", token, "--verify", "--deep", "--strict", "-R", requirement, app);
            await Run("/usr/sbin/spctl", token, "--assess", "--type", "execute", app);
            var resources = Path.Combine(app, "Contents", "Resources");
            if ((await File.ReadAllTextAsync(Path.Combine(resources, "agent-version"), token)).Trim() != version)
                throw new InvalidDataException("Agent version mismatch");
            await Run("/usr/bin/ditto", token, "-x", "-k", Path.Combine(resources, "agent.zip"), work.FullName);
            var staged = Path.Combine(work.FullName, "OpenTwainPrint");
            await Run("/usr/bin/codesign", token, "--verify", "--strict", Path.Combine(staged, "OpenTwainPrint.Agent"));
            if (!File.Exists(Path.Combine(staged, "wwwroot", "index.html"))) throw new InvalidDataException("Missing console");
            // A previous attempt may have staged this release while a job was submitted.
            if (Directory.Exists(target))
            {
                if (string.Equals(current.FullName.TrimEnd('/'), target, StringComparison.Ordinal))
                    throw new InvalidDataException("Cannot replace a running Agent");
                Directory.Move(target, Path.Combine(work.FullName, "previous"));
            }
            Directory.Move(staged, target);
            return Path.Combine(target, "OpenTwainPrint.Agent");
        }
        finally
        {
            if (mounted) await Run("/usr/bin/hdiutil", CancellationToken.None, "detach", mount);
            work.Delete(true);
        }
    }

    private static async Task<string> Run(string file, CancellationToken token, params string[] args)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException(file);
        using var registration = token.Register(() => { try { process.Kill(); } catch (InvalidOperationException) { } });
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new IOException(error);
        return error;
    }
}
