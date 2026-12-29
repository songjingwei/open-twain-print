using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace OpenTwainPrint.Core;

internal sealed class MacPdfPrinter(string queueName, string status, DeviceCapabilities caps, CupsPrinterOptions cupsOptions)
    : ITrackedPrinterAdapter
{
    private const string DefaultTray = "default";

    internal static DeviceAdapter Enable(DeviceAdapter queue, CupsPrinterOptions cupsOptions)
    {
        if (cupsOptions.Sizes.Length == 0)
            return queue;

        var caps = queue.Capabilities with
        {
            PaperTrays = cupsOptions.PaperTrays,
            PrintPaperSizes = new(cupsOptions.Sizes, [], "cups"),
            PrintOptions = new(
                cupsOptions.Sizes.Select(s => new MediaSize(s.WidthMm, s.HeightMm)).ToArray(),
                ["none", "fit"],
                new(1, 99),
                cupsOptions.CanDuplex ? [false, true] : [false],
                cupsOptions.ColorModes,
                new(-10, 10), cupsOptions.DuplexEdges)
        };

        return queue with
        {
            DiscoveryOnly = false,
            Capabilities = caps,
            Printer = new MacPdfPrinter(queue.Name, queue.Status, caps, cupsOptions),
            PrintTracker = PrintJobTrackerRouter.Cups
        };
    }

    public void Validate(JsonElement request) => _ = RequestValidation.GetPrintOptions(request, caps);

    internal static List<string> BuildLpArguments(
        string queueName,
        PrintRequest options,
        CupsPrinterOptions cupsOptions,
        string pdfPath,
        string? title = null)
    {
        var args = new List<string>
        {
            "-d", queueName,
            "-n", options.Copies.ToString(CultureInfo.InvariantCulture)
        };
        if (!string.IsNullOrEmpty(title))
        {
            args.Add("-t");
            args.Add(title);
        }

        var sizeKey = $"{options.MediaSize.WidthMm.ToString(CultureInfo.InvariantCulture)}x{options.MediaSize.HeightMm.ToString(CultureInfo.InvariantCulture)}";
        if (cupsOptions.MediaTokenBySizeKey.TryGetValue(sizeKey, out var mediaToken))
        {
            args.Add("-o");
            args.Add($"media={mediaToken}");
        }

        if (!string.Equals(options.PaperTray, DefaultTray, StringComparison.OrdinalIgnoreCase) &&
            cupsOptions.TrayTokenByName.TryGetValue(options.PaperTray, out var trayToken))
        {
            args.Add("-o");
            args.Add($"InputSlot={trayToken}");
        }

        args.Add("-o");
        args.Add(!options.Duplex ? "sides=one-sided" : options.DuplexEdge == "shortEdge"
            ? "sides=two-sided-short-edge" : "sides=two-sided-long-edge");

        if (string.Equals(options.Scaling, "fit", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("-o");
            args.Add("fit-to-page");
        }
        else
        {
            args.Add("-o");
            args.Add("print-scaling=none");
        }

        if (cupsOptions.ColorOptionKey is not null)
        {
            var value = options.Color ? cupsOptions.ColorValue : cupsOptions.GrayValue;
            if (!string.IsNullOrEmpty(value))
            {
                args.Add("-o");
                args.Add($"{cupsOptions.ColorOptionKey}={value}");
            }
        }
        else
        {
            args.Add("-o");
            args.Add(options.Color ? "print-color-mode=color" : "print-color-mode=monochrome");
        }

        if (Math.Abs(options.OffsetMm.X) > 0.001)
        {
            var leftPt = Math.Round(options.OffsetMm.X * 72.0 / 25.4, 2);
            args.Add("-o");
            args.Add($"page-left={leftPt.ToString(CultureInfo.InvariantCulture)}");
        }

        if (Math.Abs(options.OffsetMm.Y) > 0.001)
        {
            var topPt = Math.Round(options.OffsetMm.Y * 72.0 / 25.4, 2);
            args.Add("-o");
            args.Add($"page-top={topPt.ToString(CultureInfo.InvariantCulture)}");
        }

        args.Add("--");
        args.Add(pdfPath);
        return args;
    }

    public Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync, CancellationToken cancellationToken) =>
        PrintAsync(request, pdfPath, pauseAsync, NullProgress.Instance, cancellationToken);

    public Task PrintAsync(
        JsonElement request,
        string pdfPath,
        Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress,
        CancellationToken cancellationToken) =>
        PrintCoreAsync(request, pdfPath, pauseAsync, progress, cancellationToken, null);

    public Task PrintAsync(
        JsonElement request,
        string pdfPath,
        Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress,
        CancellationToken cancellationToken,
        PrintExecutionContext tracking) =>
        PrintCoreAsync(request, pdfPath, pauseAsync, progress, cancellationToken, tracking);

    private async Task PrintCoreAsync(
        JsonElement request,
        string pdfPath,
        Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress,
        CancellationToken cancellationToken,
        PrintExecutionContext? tracking)
    {
        var options = RequestValidation.GetPrintOptions(request, caps);
        if (status is "offline" or "error" or "paused")
        {
            throw new JobException(
                409,
                status == "offline" ? JobErrorCodes.DeviceOffline : "print.queueUnavailable",
                "Check the macOS CUPS print queue.");
        }

        ValidatePdfHeader(pdfPath);
        progress.Report(new(JobProgressStages.Submitting, 0, null));

        var title = tracking is null ? null : PrintJobIdentity.DocumentName(tracking.JobId);
        var lpArgs = BuildLpArguments(queueName, options, cupsOptions, pdfPath, title);
        var startInfo = new ProcessStartInfo("lp")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.Environment["LC_ALL"] = "C";
        startInfo.Environment["LANG"] = "C";
        foreach (var arg in lpArgs)
            startInfo.ArgumentList.Add(arg);

        using var process = Process.Start(startInfo)
            ?? throw new JobException(500, JobErrorCodes.PrintOutcomeUnknown, "Could not start macOS lp command.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
            throw;
        }

        var stderr = (await stderrTask.ConfigureAwait(false)).Trim();
        var stdout = await stdoutTask.ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            var code = stderr.Contains("does not exist", StringComparison.OrdinalIgnoreCase) ||
                       stderr.Contains("offline", StringComparison.OrdinalIgnoreCase)
                ? JobErrorCodes.DeviceOffline
                : "print.failed";
            throw new JobException(
                409,
                code,
                string.IsNullOrEmpty(stderr) ? "macOS CUPS lp command failed." : $"CUPS print failed: {stderr}");
        }
        if (tracking is not null && PrintJobIdentity.ParseLpJobId(stdout) is { } cupsId)
        {
            tracking.Observation = new NativeJobObservation(
                PrintJobSources.Cups, cupsId, title!, PrintTrackingStates.Pending,
                ["submitted"], null, null, null, null, DateTimeOffset.UtcNow, Live: false);
        }
        progress.Report(new(JobProgressStages.Submitted, 0, null));
    }

    internal static void ValidatePdfHeader(string pdfPath)
    {
        if (!File.Exists(pdfPath))
            throw new JobException(400, "print.invalidPdf", "PDF file was not found.");

        Span<byte> header = stackalloc byte[5];
        using var stream = File.OpenRead(pdfPath);
        if (stream.Length < 5 || stream.Read(header) < 5 ||
            header[0] != '%' || header[1] != 'P' || header[2] != 'D' || header[3] != 'F' || header[4] != '-')
        {
            throw new JobException(400, "print.invalidPdf", "Expected a valid PDF file.");
        }
    }
}
