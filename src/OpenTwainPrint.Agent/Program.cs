using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebSockets;
using OpenTwainPrint.Agent;
using OpenTwainPrint.Core;

var builder = WebApplication.CreateBuilder(args);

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
var devices = new MockDeviceProvider();
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<IDeviceProvider>(devices);
builder.Services.AddSingleton(new JobService(options.DataDirectory, devices));
builder.Services.AddSingleton<WsTicketService>();
builder.Services.AddSingleton<EventsHub>();
builder.Services.AddHostedService<JobWorkerHostedService>();
builder.Services.AddWebSockets(_ => { });

var app = builder.Build();

app.UseWebSockets();
app.UseMiddleware<LocalAccessMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api/v1");

api.MapGet("/health", () => Results.Json(
    new HealthDto("ok", "mock"),
    OtpJsonContext.Default.HealthDto));

api.MapGet("/version", () => Results.Json(
    new VersionDto(typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0"),
    OtpJsonContext.Default.VersionDto));

api.MapPost("/auth/ws-ticket", (HttpContext context, WsTicketService tickets) =>
{
    if (context.Items[LocalAccessMiddleware.OriginItemKey] is not string origin || string.IsNullOrEmpty(origin))
    {
        return Results.Json(
            new ErrorEnvelope(new ErrorBody("auth.forbidden", "Request origin is not established.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status403Forbidden);
    }

    return Results.Json(new TicketDto(tickets.Issue(origin)), OtpJsonContext.Default.TicketDto);
});

api.MapGet("/devices", (IDeviceProvider devices) =>
    Results.Json(devices.Discover().Select(DeviceMapping.ToDto).ToArray(), OtpJsonContext.Default.DeviceDtoArray));

api.MapPost("/devices/discover", (IDeviceProvider devices) =>
    Results.Json(devices.Discover().Select(DeviceMapping.ToDto).ToArray(), OtpJsonContext.Default.DeviceDtoArray));

api.MapGet("/devices/{deviceId}/capabilities", (string deviceId, IDeviceProvider devices) =>
    devices.Find(deviceId) is not { } device
        ? Results.Json(
            new ErrorEnvelope(new ErrorBody("device.notFound", "Device was not found.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status404NotFound)
        : Results.Json(DeviceMapping.ToCapabilities(device.Capabilities), OtpJsonContext.Default.CapabilitiesDto));

api.MapGet("/devices/{deviceId}/status", (string deviceId, IDeviceProvider devices) =>
    devices.Find(deviceId) is not { } device
        ? Results.Json(
            new ErrorEnvelope(new ErrorBody("device.notFound", "Device was not found.")),
            OtpJsonContext.Default.ErrorEnvelope,
            statusCode: StatusCodes.Status404NotFound)
        : Results.Json(DeviceMapping.ToDto(device), OtpJsonContext.Default.DeviceDto));

api.MapPost("/scan/jobs", async (HttpRequest request, JobService jobs) =>
    await CreateScanJobAsync(request, jobs, "scan").ConfigureAwait(false));

api.MapGet("/scan/jobs", (JobService jobs) =>
    Results.Json(jobs.List("scan"), OtpJsonContext.Default.JobArray));

api.MapGet("/scan/jobs/{jobId}", (string jobId, JobService jobs) =>
    SafeJobResult(() => jobs.Get("scan", jobId)));

api.MapDelete("/scan/jobs/{jobId}", (string jobId, JobService jobs) =>
    SafeJobResult(() => jobs.Cancel("scan", jobId)));

api.MapGet("/scan/jobs/{jobId}/pages", (string jobId, JobService jobs) =>
    SafePagesResult(jobId, jobs));

api.MapGet("/scan/jobs/{jobId}/pages/{pageId}", async (string jobId, string pageId, JobService jobs) =>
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

api.MapPost("/print/jobs", async (HttpRequest request, JobService jobs) =>
    await CreatePrintJobAsync(request, jobs).ConfigureAwait(false));

api.MapPost("/print/jobs/lookup", (HttpRequest request, JobService jobs) =>
    SafeJobResult(() => jobs.LookupPrint(request.Headers["Idempotency-Key"].ToString())));

api.MapGet("/print/jobs", (JobService jobs) =>
    Results.Json(jobs.List("print"), OtpJsonContext.Default.JobArray));

api.MapGet("/print/jobs/{jobId}", (string jobId, JobService jobs) =>
    SafeJobResult(() => jobs.Get("print", jobId)));

api.MapDelete("/print/jobs/{jobId}", (string jobId, JobService jobs) =>
    SafeJobResult(() => jobs.Cancel("print", jobId)));

api.MapPost("/print/jobs/{jobId}/resume", (string jobId, JobService jobs) =>
    SafeJobResult(() => jobs.ResumePrint(jobId)));

app.Map("/api/v1/events", async (HttpContext context, EventsHub hub, WsTicketService tickets) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
    await hub.HandleWebSocketAsync(context, socket, tickets).ConfigureAwait(false);
});

app.Run();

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
        var job = jobs.Submit(kind, keyValues.ToString(), doc.RootElement, pdf: null);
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
