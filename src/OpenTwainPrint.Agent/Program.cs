using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebSockets;
using OpenTwainPrint.Agent;
using OpenTwainPrint.Core;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
foreach (var endpoint in builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren())
{
    if (!Uri.TryCreate(endpoint["Url"], UriKind.Absolute, out var uri) ||
        uri.Host is not ("127.0.0.1" or "localhost" or "[::1]") || uri.Scheme is not ("http" or "https"))
        throw new InvalidOperationException("Kestrel endpoints must use loopback HTTP or HTTPS.");
}
builder.WebHost.UseUrls("http://127.0.0.1:19876");

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 10 * 1024 * 1024;
});
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 10 * 1024 * 1024;
});

var options = new OtpOptions();
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<MockDeviceProvider>();
if (options.IncludeMockDevices)
    builder.Services.AddSingleton<IDeviceProvider>(sp => sp.GetRequiredService<MockDeviceProvider>());
builder.Services.AddSingleton(new NetworkPrinterProvider(options.DataDirectory));
if (NetworkPrinterProvider.Supported)
    builder.Services.AddSingleton<IDeviceProvider>(sp => sp.GetRequiredService<NetworkPrinterProvider>());
builder.Services.AddSingleton<IDeviceProvider, WindowsPrintQueueProvider>();
builder.Services.AddSingleton<IDeviceProvider, MacPrintQueueProvider>();
builder.Services.AddSingleton<WindowsQueuePaperSizes>();
builder.Services.AddSingleton<IDeviceProvider, WindowsScannerProvider>();
builder.Services.AddSingleton<IDeviceProvider, MacScannerProvider>();
builder.Services.AddSingleton(sp =>
{
    var logger = sp.GetRequiredService<ILogger<DeviceCatalog>>();
    IEnumerable<DeviceAdapter> seed = [];
    if (options.IncludeMockDevices)
        seed = sp.GetRequiredService<MockDeviceProvider>().Discover();
    return new DeviceCatalog(sp.GetServices<IDeviceProvider>(), (provider, error) =>
        logger.LogWarning(error, "Device discovery failed for {Provider}", provider.GetType().Name), seed);
});
builder.Services.AddSingleton(sp => new JobService(options.DataDirectory, sp.GetRequiredService<DeviceCatalog>()));
builder.Services.AddSingleton<IReleaseFeed>(_ => new GitHubReleaseFeed(new HttpClient
{
    Timeout = TimeSpan.FromMinutes(5),
}));
var managedMac = OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("OTP_MANAGED_MAC") == "1";
var flavor = AppVersion.CurrentFlavor(managedMac || DesktopShell.FindDesktopExecutable() is not null);
builder.Services.AddSingleton(sp => new AppUpdateService(
    sp.GetRequiredService<JobService>(),
    sp.GetRequiredService<IReleaseFeed>(),
    AppVersion.FromAssembly(typeof(Program).Assembly),
    AppVersion.CurrentPlatform(),
    flavor,
    options.DataDirectory,
    options.IncludePrereleaseUpdates,
    managedMac));
builder.Services.AddSingleton<DeviceTelemetryQuery>();
builder.Services.AddSingleton<EventsHub>();
builder.Services.AddHostedService<JobWorkerHostedService>();
builder.Services.AddWebSockets(_ => { });

var app = builder.Build();
if (options.IncludeMockDevices)
    app.Logger.LogInformation("Mock devices are listed (OTP_MOCK / Development). Do not use them for sign-off.");
else
    app.Logger.LogInformation("Mock devices are hidden. Set OTP_MOCK=1 to list them for local integration.");
var catalog = app.Services.GetRequiredService<DeviceCatalog>();
// UI starts only after listen (IServerAddressesFeature is populated). Closing the window must not stop the host.
app.Lifetime.ApplicationStarted.Register(() =>
{
    _ = Task.Run(catalog.Discover);
    try
    {
        DesktopShell.TryStart(app);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Desktop shell failed to start; Agent continues without a window");
    }
});

app.UseRouting();
app.UseWebSockets();
app.UseMiddleware<LocalAccessMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api/v1");

api.MapGet("/health", () =>
{
    var real = WindowsScannerProvider.IsSupported || MacScannerProvider.IsSupported;
    var mode = real ? "hybrid" : options.IncludeMockDevices ? "mock" : "none";
    return Results.Json(new HealthDto("ok", mode), OtpJsonContext.Default.HealthDto);
});

api.MapGet("/version", () => Results.Json(
    new VersionDto(
        AppVersion.FromAssembly(typeof(Program).Assembly),
        AppVersion.CurrentPlatform(),
        flavor),
    OtpJsonContext.Default.VersionDto));

api.MapGet("/update", (AppUpdateService updates) =>
    Results.Json(updates.Snapshot(), OtpJsonContext.Default.AppUpdateCheck));
api.MapPost("/update/check", async (HttpRequest request, AppUpdateService updates, CancellationToken token) =>
{
    if (!LocalSettingsRequest(request)) return Results.StatusCode(403);
    var check = await updates.CheckAsync(token).ConfigureAwait(false);
    return Results.Json(check, OtpJsonContext.Default.AppUpdateCheck);
});
api.MapPost("/update/apply", async (HttpRequest request, AppUpdateService updates, CancellationToken token) =>
{
    if (!LocalSettingsRequest(request)) return Results.StatusCode(403);
    var result = await updates.ApplyAsync(token).ConfigureAwait(false);
    if (managedMac && result is { Started: true, Status: "restart-agent", Path: { } executable })
    {
        app.Lifetime.ApplicationStopped.Register(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
        }));
        request.HttpContext.Response.OnCompleted(() =>
        {
            app.Lifetime.StopApplication();
            return Task.CompletedTask;
        });
        result = new AppUpdateApply(true, "started");
    }
    return Results.Json(result, OtpJsonContext.Default.AppUpdateApply);
});

var deviceApi = api.MapGroup("/devices");
deviceApi.MapGet("", (DeviceCatalog devices) => ListDevices(devices.GetDevices()));
deviceApi.MapPost("/discover", (DeviceCatalog devices) => ListDevices(devices.Discover()));
deviceApi.MapPost("/network-printers/{action}", async (string action, HttpRequest request,
    NetworkPrinterProvider printers, JsonElement body, CancellationToken token) =>
{
    if (!LocalSettingsRequest(request)) return Results.StatusCode(403);
    if (!NetworkPrinterProvider.Supported) return Results.Text("unsupported", statusCode: 400);
    if (action == "list") return Results.Json(printers.SavedAddresses());
    if (action is not ("add" or "remove") || body.ValueKind != JsonValueKind.Object ||
        !body.TryGetProperty("address", out var value) || value.ValueKind != JsonValueKind.String)
        return Results.BadRequest();
    var result = await printers.ConfigureAsync(value.GetString()!, action == "remove", token);
    return Results.Text(result, statusCode: result is "ok" or "discoveryOnly" ? 200 : 400);
});

deviceApi.MapGet("/{deviceId}/capabilities", async (string deviceId, DeviceCatalog devices,
    WindowsQueuePaperSizes queueSizes, HttpContext ctx) =>
{
    if (devices.Find(deviceId) is not { } device)
        return Results.Json(
            new ErrorEnvelope(new ErrorBody("device.notFound", "Device was not found.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status404NotFound);

    var caps = await PaperTrays.ForDeviceAsync(device, ctx.RequestAborted);
    if (device.IsPrintQueue && caps.PrintPaperSizes is null)
        caps = caps with { PrintPaperSizes = await queueSizes.QueryAsync(device, ctx.RequestAborted) };
    return Results.Json(DeviceMapping.ToCapabilities(caps), OtpJsonContext.Default.CapabilitiesDto);
});

deviceApi.MapGet("/{deviceId}/status", async (string deviceId, DeviceCatalog devices, DeviceTelemetryQuery telemetry,
    CancellationToken token) =>
{
    if (devices.Find(deviceId) is not { } device)
        return Results.Json(
            new ErrorEnvelope(new ErrorBody("device.notFound", "Device was not found.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status404NotFound);
    var live = await telemetry.QueryAsync(device, token).ConfigureAwait(false);
    return Results.Json(DeviceMapping.ToDto(device, live), OtpJsonContext.Default.DeviceDto);
});

api.MapGet("/mock/marks.pdf", (int? pages) =>
{
    if (!options.IncludeMockDevices)
        return Results.NotFound();
    try
    {
        return Results.File(MockWorksheet.CreateMarksPdf(pages ?? 1), "application/pdf");
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
});

static bool LocalSettingsRequest(HttpRequest request)
{
    var origin = request.Headers.Origin.ToString();
    return request.Headers["X-OTP-Local"].ToString() == "1" &&
        (origin.Length == 0 || string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase)) &&
        (!request.Headers.ContainsKey("Sec-Fetch-Site") || request.Headers["Sec-Fetch-Site"].ToString() == "same-origin");
}

var presets = new DevicePresets(options.DataDirectory);
api.MapPost("/presets/{kind}/{action}", (string kind, string action, HttpRequest request, JsonElement body) =>
{
    if (!LocalSettingsRequest(request)) return Results.StatusCode(403);
    try { return Results.Json(presets.Execute(kind, action, body)); }
    catch (JobException ex) { return HttpErrors.FromException(ex); }
});

var calibrations = new PrintCalibrations(options.DataDirectory);
api.MapPost("/print/calibrations/{action}", (string action, HttpRequest request, DeviceCatalog devices, JsonElement body) =>
{
    if (!LocalSettingsRequest(request)) return Results.StatusCode(403);
    if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("deviceId", out var id) ||
        id.ValueKind != JsonValueKind.String || devices.Find(id.GetString()!) is not { } device)
        return Results.BadRequest();
    try { return Results.Json(calibrations.Execute(action, body, device)); }
    catch (JobException ex) { return HttpErrors.FromException(ex); }
});

var scan = api.MapGroup("/scan/jobs");
var print = api.MapGroup("/print/jobs");
scan.MapPost("", async (HttpRequest request, JobService jobs) =>
    await CreateScanJobAsync(request, jobs, "scan").ConfigureAwait(false));
print.MapPost("", CreatePrintJobAsync);
foreach (var (group, kind) in new[] { (scan, "scan"), (print, "print") })
{
    group.MapGet("", (JobService jobs) =>
        Results.Json(jobs.List(kind), OtpJsonContext.Default.JobArray));
    group.MapGet("/{jobId}", (string jobId, JobService jobs) =>
        SafeJobResult(() => jobs.Get(kind, jobId)));
    group.MapDelete("/{jobId}", (string jobId, JobService jobs) =>
        SafeJobResult(() => jobs.Cancel(kind, jobId)));
    group.MapPost("/{jobId}/purge", (string jobId, JobService jobs) =>
        SafeEmptyResult(() => jobs.DeleteTerminal(kind, jobId)));
}
scan.MapGet("/{jobId}/pages", (string jobId, JobService jobs) =>
    SafePagesResult(jobId, jobs));

scan.MapGet("/{jobId}/pages/{pageId}", (string jobId, string pageId, JobService jobs) =>
{
    try
    {
        var bytes = jobs.ReadPage(jobId, pageId);
        return Results.File(bytes, "image/jpeg");
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
});

print.MapPost("/{jobId}/resume", (string jobId, JobService jobs) =>
    SafeJobResult(() => jobs.ResumePrint(jobId)));
print.MapGet("/{jobId}/tracking", async (string jobId, JobService jobs, CancellationToken token) =>
{
    try
    {
        var tracking = await jobs.GetPrintTrackingAsync(jobId, cancellationToken: token).ConfigureAwait(false);
        return Results.Json(tracking, OtpJsonContext.Default.PrintJobTracking);
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
});

app.Map("/api/v1/events", async (HttpContext context, EventsHub hub) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
    await hub.HandleWebSocketAsync(context, socket).ConfigureAwait(false);
});

app.Run();

static IResult ListDevices(IReadOnlyList<DeviceAdapter> devices) =>
    Results.Json(devices.Select(DeviceMapping.ToDto).ToArray(), OtpJsonContext.Default.DeviceDtoArray);

static IResult SafeJobResult(Func<Job> action)
{
    try
    {
        return Results.Json(action(), OtpJsonContext.Default.Job);
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
}

static IResult SafeEmptyResult(Action action)
{
    try
    {
        action();
        return Results.NoContent();
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
}

static IResult SafePagesResult(string jobId, JobService jobs)
{
    try
    {
        return Results.Json(jobs.Pages(jobId), OtpJsonContext.Default.PageArray);
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
}

static async Task<IResult> CreateScanJobAsync(HttpRequest request, JobService jobs, string kind)
{
    try
    {
        if (!request.Headers.TryGetValue("Idempotency-Key", out var keyValues) ||
            string.IsNullOrWhiteSpace(keyValues.ToString()))
        {
            return Results.Json(
                new ErrorEnvelope(new ErrorBody("validation.invalidRequest", "Idempotency-Key header is required.")),
                OtpJsonContext.Default.ErrorEnvelope,
                statusCode: StatusCodes.Status400BadRequest);
        }

        using var doc = await JsonDocument.ParseAsync(request.Body).ConfigureAwait(false);
        var job = jobs.Submit(kind, keyValues.ToString(), doc.RootElement, null);
        return Results.Json(job, OtpJsonContext.Default.Job, statusCode: StatusCodes.Status202Accepted);
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
    catch (JsonException)
    {
        return Results.Json(
            new ErrorEnvelope(new ErrorBody("validation.invalidRequest", "Request body must be valid JSON.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status400BadRequest);
    }
}

static async Task<IResult> CreatePrintJobAsync(HttpRequest request, JobService jobs)
{
    try
    {
        if (!request.Headers.TryGetValue("Idempotency-Key", out var keyValues) ||
            string.IsNullOrWhiteSpace(keyValues.ToString()))
        {
            return Results.Json(
                new ErrorEnvelope(new ErrorBody("validation.invalidRequest", "Idempotency-Key header is required.")),
                OtpJsonContext.Default.ErrorEnvelope,
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!request.HasFormContentType)
        {
            return Results.Json(
                new ErrorEnvelope(new ErrorBody("validation.invalidRequest", "Print job requires multipart form data.")),
                OtpJsonContext.Default.ErrorEnvelope,
                statusCode: StatusCodes.Status400BadRequest);
        }

        var form = await request.ReadFormAsync().ConfigureAwait(false);
        var metadataPart = form["metadata"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(metadataPart))
        {
            var metadataFile = form.Files.GetFile("metadata");
            if (metadataFile is not null && metadataFile.Length > 0)
            {
                await using var metaStream = metadataFile.OpenReadStream();
                using var reader = new StreamReader(metaStream);
                metadataPart = await reader.ReadToEndAsync().ConfigureAwait(false);
            }
        }

        if (string.IsNullOrWhiteSpace(metadataPart))
        {
            return Results.Json(
                new ErrorEnvelope(new ErrorBody("validation.invalidRequest", "metadata field is required.")),
                OtpJsonContext.Default.ErrorEnvelope,
                statusCode: StatusCodes.Status400BadRequest);
        }

        var pdfFile = form.Files.GetFile("pdf");
        if (pdfFile is null || pdfFile.Length == 0)
        {
            return Results.Json(
                new ErrorEnvelope(new ErrorBody("validation.invalidRequest", "pdf file is required.")),
                OtpJsonContext.Default.ErrorEnvelope,
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (pdfFile.Length > 10 * 1024 * 1024)
        {
            return Results.Json(
                new ErrorEnvelope(new ErrorBody("validation.payloadTooLarge", "PDF must be at most 10 MiB.")),
                OtpJsonContext.Default.ErrorEnvelope,
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        await using var pdfStream = pdfFile.OpenReadStream();
        using var ms = new MemoryStream();
        await pdfStream.CopyToAsync(ms).ConfigureAwait(false);
        var pdfBytes = ms.ToArray();

        using var doc = JsonDocument.Parse(metadataPart);
        var job = jobs.Submit("print", keyValues.ToString(), doc.RootElement, pdfBytes);
        return Results.Json(job, OtpJsonContext.Default.Job, statusCode: StatusCodes.Status202Accepted);
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
    catch (JsonException)
    {
        return Results.Json(
            new ErrorEnvelope(new ErrorBody("validation.invalidRequest", "metadata must be valid JSON.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status400BadRequest);
    }
}
