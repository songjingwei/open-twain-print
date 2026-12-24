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
builder.Services.AddSingleton<IDeviceProvider>(sp => sp.GetRequiredService<MockDeviceProvider>());
builder.Services.AddSingleton<IDeviceProvider, WindowsPrintQueueProvider>();
builder.Services.AddSingleton<WindowsQueuePaperSizes>();
builder.Services.AddSingleton<IDeviceProvider, WindowsScannerProvider>();
builder.Services.AddSingleton(sp =>
{
    var logger = sp.GetRequiredService<ILogger<DeviceCatalog>>();
    var mock = sp.GetRequiredService<MockDeviceProvider>();
    return new DeviceCatalog(sp.GetServices<IDeviceProvider>(), (provider, error) =>
        logger.LogWarning(error, "Device discovery failed for {Provider}", provider.GetType().Name), mock.Discover());
});
builder.Services.AddSingleton(sp => new JobService(options.DataDirectory, sp.GetRequiredService<DeviceCatalog>()));
builder.Services.AddSingleton<PairingService>();
builder.Services.AddSingleton<WsTicketService>();
builder.Services.AddSingleton<EventsHub>();
builder.Services.AddHostedService<JobWorkerHostedService>();
builder.Services.AddWebSockets(_ => { });

var app = builder.Build();
var catalog = app.Services.GetRequiredService<DeviceCatalog>();
app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(catalog.Discover));

app.UseRouting();
app.UseWebSockets();
app.UseMiddleware<LocalAccessMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api/v1");

api.MapGet("/health", () => Results.Json(
    new HealthDto("ok", WindowsScannerProvider.IsSupported ? "hybrid" : "mock"),
    OtpJsonContext.Default.HealthDto)).WithMetadata(ApiAccess.Public);

api.MapGet("/version", () => Results.Json(
    new VersionDto(typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0"),
    OtpJsonContext.Default.VersionDto)).WithMetadata(ApiAccess.Public);

api.MapGet("/auth/origins", (PairingService pairing) => pairing.List());
api.MapPost("/auth/origins", (ChangeOrigin input, PairingService pairing, HttpRequest request) =>
    pairing.Change(input, false, request));
api.MapPost("/auth/revoke", (ChangeOrigin input, PairingService pairing, HttpRequest request) =>
    pairing.Change(input, true, request));
api.MapPost("/auth/pair", (PairRequest input, PairingService pairing, HttpRequest request) =>
    pairing.Pair(request.Headers.Origin.ToString(), input.Code)).WithMetadata(ApiAccess.Pair);
api.MapPost("/auth/ws-ticket", (WsTicketService tickets, HttpContext context) =>
    Results.Json(new TicketDto(tickets.Issue(context)), OtpJsonContext.Default.TicketDto)).WithMetadata(ApiAccess.Ticket);

var deviceApi = api.MapGroup("/devices").WithMetadata(ApiAccess.Devices);
deviceApi.MapGet("", (DeviceCatalog devices, HttpContext ctx) => ListDevices(devices.GetDevices(), ctx));
deviceApi.MapPost("/discover", (DeviceCatalog devices, HttpContext ctx) => ListDevices(devices.Discover(), ctx));

deviceApi.MapGet("/{deviceId}/capabilities", async (string deviceId, DeviceCatalog devices,
    WindowsQueuePaperSizes queueSizes, HttpContext ctx) =>
{
    var access = Access.Current(ctx);
    if (devices.Find(deviceId) is not { } device || !access.CanSee(device))
        return Results.Json(
            new ErrorEnvelope(new ErrorBody("device.notFound", "Device was not found.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status404NotFound);

    var caps = device.Capabilities;
    if (access.Print && device.IsPrintQueue && device.DiscoveryOnly)
        caps = caps with { PrintPaperSizes = await queueSizes.QueryAsync(device, ctx.RequestAborted) };
    return Results.Json(DeviceMapping.ToCapabilities(caps, access), OtpJsonContext.Default.CapabilitiesDto);
});

deviceApi.MapGet("/{deviceId}/status", (string deviceId, DeviceCatalog devices, HttpContext ctx) =>
    devices.Find(deviceId) is not { } device || !Access.Current(ctx).CanSee(device)
        ? Results.Json(
            new ErrorEnvelope(new ErrorBody("device.notFound", "Device was not found.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status404NotFound)
        : Results.Json(DeviceMapping.ToDto(device, Access.Current(ctx)), OtpJsonContext.Default.DeviceDto));

api.MapGet("/mock/marks.pdf", (int? pages) =>
{
    try
    {
        return Results.File(MockWorksheet.CreateMarksPdf(pages ?? 1), "application/pdf");
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
}).WithMetadata(ApiAccess.Print);

var scan = api.MapGroup("/scan/jobs").WithMetadata(ApiAccess.Scan);
var print = api.MapGroup("/print/jobs").WithMetadata(ApiAccess.Print);
scan.MapPost("", async (HttpRequest request, JobService jobs) =>
    await CreateScanJobAsync(request, jobs, "scan").ConfigureAwait(false));
print.MapPost("", CreatePrintJobAsync);
foreach (var (group, kind) in new[] { (scan, "scan"), (print, "print") })
{
    group.MapGet("", (JobService jobs, HttpContext ctx) =>
        Results.Json(jobs.List(kind, Access.Current(ctx).Subject), OtpJsonContext.Default.JobArray));
    group.MapGet("/{jobId}", (string jobId, JobService jobs, HttpContext ctx) =>
        SafeJobResult(() => jobs.Get(kind, jobId, Access.Current(ctx).Subject)));
    group.MapDelete("/{jobId}", (string jobId, JobService jobs, HttpContext ctx) =>
        SafeJobResult(() => jobs.Cancel(kind, jobId, Access.Current(ctx).Subject)));
}
scan.MapGet("/{jobId}/pages", (string jobId, JobService jobs, HttpContext ctx) =>
    SafePagesResult(jobId, jobs, Access.Current(ctx).Subject));

scan.MapGet("/{jobId}/pages/{pageId}", (string jobId, string pageId, JobService jobs, HttpContext ctx) =>
{
    try
    {
        var bytes = jobs.ReadPage(jobId, pageId, Access.Current(ctx).Subject);
        return Results.File(bytes, "image/jpeg");
    }
    catch (JobException ex)
    {
        return HttpErrors.FromException(ex);
    }
});

print.MapPost("/{jobId}/resume", (string jobId, JobService jobs, HttpContext ctx) =>
    SafeJobResult(() => jobs.ResumePrint(jobId, Access.Current(ctx).Subject)));
app.Map("/api/v1/events", async (HttpContext context, EventsHub hub, WsTicketService tickets) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
    await hub.HandleWebSocketAsync(context, socket, tickets).ConfigureAwait(false);
}).WithMetadata(ApiAccess.Events);

app.Run();

static IResult ListDevices(IReadOnlyList<DeviceAdapter> devices, HttpContext ctx)
{
    var access = Access.Current(ctx);
    return Results.Json(devices.Where(access.CanSee).Select(d => DeviceMapping.ToDto(d, access)).ToArray(),
        OtpJsonContext.Default.DeviceDtoArray);
}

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

static IResult SafePagesResult(string jobId, JobService jobs, string subject)
{
    try
    {
        return Results.Json(jobs.Pages(jobId, subject), OtpJsonContext.Default.PageArray);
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
        var access = Access.Current(request.HttpContext);
        if (!access.Valid) return Results.Unauthorized();
        var job = jobs.Submit(kind, keyValues.ToString(), doc.RootElement, null, access.Subject, access.CanSee);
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
        var access = Access.Current(request.HttpContext);
        if (!access.Valid) return Results.Unauthorized();
        var job = jobs.Submit("print", keyValues.ToString(), doc.RootElement, pdfBytes, access.Subject, access.CanSee);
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
