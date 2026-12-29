using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class IppJobTrackingTests
{
    private static readonly Uri Printer = new("ipp://printer.example:631/ipp/print");
    private const string OtpJob = "print-abc123";
    private static readonly string Title = PrintJobIdentity.DocumentName(OtpJob);

    [Fact]
    public void TryRead_AcceptsSingleJobGroupAndKeywordReasons()
    {
        var packet = JobResponse(9, Title, impressions: 2, sheets: 1, reason: "job-completed-successfully");
        Assert.True(IppJobAttributes.TryRead(packet, out var id, out var name, out var state, out var reasons,
            out var impressions, out var done, out var sheets, out var sheetsDone));
        Assert.Equal(42, id);
        Assert.Equal(Title, name);
        Assert.Equal(9, state);
        Assert.Equal(["job-completed-successfully"], reasons);
        Assert.Equal(2, impressions);
        Assert.Equal(2, done);
        Assert.Equal(1, sheets);
        Assert.Equal(1, sheetsDone);
        var observation = IppJobAttributes.ToObservation(42, Title, packet);
        Assert.Equal(PrintTrackingStates.Completed, observation!.State);
        Assert.Equal("42", observation.ExternalJobId);
    }

    [Fact]
    public void TryRead_RejectsTruncatedDuplicateNegativeAndNonKeywordPayloads()
    {
        var good = JobResponse(5, Title);
        Assert.False(IppJobAttributes.TryRead(good[..^1], out _, out _, out _, out _, out _, out _, out _, out _));
        Assert.False(IppJobAttributes.TryRead(TwoJobGroups(), out _, out _, out _, out _, out _, out _, out _, out _));
        Assert.False(IppJobAttributes.TryRead(JobResponse(5, Title, impressions: -1), out _, out _, out _, out _, out _, out _, out _, out _));
        Assert.False(IppJobAttributes.TryRead(JobResponse(5, Title, reason: "http://printer.example/secret"), out _, out _, out _, out _, out _, out _, out _, out _));
        Assert.False(IppJobAttributes.TryRead(JobResponse(5, Title, reason: "Alice <alice@school>"), out _, out _, out _, out _, out _, out _, out _, out _));
        Assert.Null(IppJobAttributes.ToObservation(42, Title, JobResponse(9, "other-doc")));
    }

    [Fact]
    public void TryRead_IgnoresUriAndUserAttributes()
    {
        using var stream = Open();
        stream.WriteByte(2);
        Integer(stream, "job-id", 7);
        Name(stream, "job-name", Title);
        Integer(stream, "job-state", 5);
        Text(stream, 0x45, "job-uri", "ipp://printer.example/jobs/7");
        Text(stream, 0x45, "job-printer-uri", "ipp://printer.example/ipp/print");
        Text(stream, 0x42, "job-originating-user-name", "alice");
        stream.WriteByte(3);
        Assert.True(IppJobAttributes.TryRead(stream.ToArray(), out var id, out var name, out _, out var reasons,
            out _, out _, out _, out _));
        Assert.Equal(7, id);
        Assert.Equal(Title, name);
        Assert.Empty(reasons);
        var observation = IppJobAttributes.ToObservation(7, Title, stream.ToArray());
        Assert.NotNull(observation);
        Assert.Empty(observation.Reasons);
    }

    [Fact]
    public void PrintJobSuccess_BindsJobIdWhenNameIsAbsentAndRejectsMismatchedName()
    {
        Assert.True(IppJobAttributes.TryBindSubmittedJob(PrintJobSuccess(42), Title, out var bound));
        Assert.Equal(42, bound);
        Assert.True(IppJobAttributes.TryBindSubmittedJob(JobResponse(3, Title), Title, out bound));
        Assert.Equal(42, bound);
        Assert.False(IppJobAttributes.TryBindSubmittedJob(JobResponse(3, "other-doc"), Title, out _));
        Assert.False(IppJobAttributes.TryBindSubmittedJob(JobResponse(3, ""), Title, out _));
        Assert.Null(IppJobAttributes.ToObservation(42, Title, PrintJobSuccess(42)));
        Assert.Null(IppJobAttributes.ToObservation(7, Title, JobResponse(5, Title)));
        Assert.NotNull(IppJobAttributes.ToObservation(42, Title, JobResponse(5, Title)));
    }

    [Fact]
    public void PrintJobPacket_IncludesJobNameWithoutFollowingUri()
    {
        var options = new PrintRequest("ipp:tray-1", new(210, 297), "none", (0, 0), 1, false, true, "normal");
        var bytes = IppTrays.JobPacket(Printer, options, false, Title);
        var text = Encoding.ASCII.GetString(bytes);
        Assert.Contains(Title, text);
        Assert.Contains("job-name", text);
        Assert.DoesNotContain("job-uri", text);
        var get = IppJobAttributes.GetJobAttributes(Printer, 7, IppJobAttributes.Requested);
        var request = Encoding.ASCII.GetString(get);
        Assert.Contains("job-id", request);
        Assert.DoesNotContain("job-uri", request);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void WindowsJobInfo_RequiresMatchingJobIdAndDocumentName()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Null(WindowsPrintJobTracker.FromJobInfo(3, 9, Title, WindowsJobStatusMap.StatusPrinting, 1, 2, OtpJob, Title));
        Assert.Null(WindowsPrintJobTracker.FromJobInfo(3, 3, "invoice.pdf", WindowsJobStatusMap.StatusPrinted, 1, 1, OtpJob, Title));
        var live = WindowsPrintJobTracker.FromJobInfo(3, 3, Title, WindowsJobStatusMap.StatusPrinting, 1, 2, OtpJob, Title);
        Assert.Equal(PrintTrackingStates.Processing, live!.State);
        Assert.Equal("3", live.ExternalJobId);
        var released = WindowsPrintJobTracker.FromJobInfo(3, 3, Title, WindowsJobStatusMap.StatusPrinted | WindowsJobStatusMap.StatusComplete, 2, 2, OtpJob, Title);
        Assert.Equal(PrintTrackingStates.Unknown, released!.State);
        Assert.True(released.Live);
        var unavailable = WindowsPrintJobTracker.FromJobInfo(0, 0, Title, WindowsJobStatusMap.StatusPrinting, 1, 1, OtpJob, Title);
        Assert.Null(unavailable);
    }

    [Fact]
    public void CupsLocalIpp_RequiresQueuePrefixedIdAndJobName()
    {
        Assert.True(CupsPrintJobTracker.TryCupsJob("Canon_MFP-42", "Canon_MFP", out var cupsId));
        Assert.Equal(42, cupsId);
        Assert.False(CupsPrintJobTracker.TryCupsJob("42", "Canon_MFP", out _));
        Assert.False(CupsPrintJobTracker.TryCupsJob("Other-42", "Canon_MFP", out _));
    }

    [Fact]
    public async Task CupsTracking_KeepsQueueIdAndCountsAcrossQueryFailures()
    {
        var directory = Directory.CreateTempSubdirectory("otp-cups-tracking-").FullName;
        try
        {
            byte[]? reply = JobResponse(5, Title);
            var tracker = new CupsPrintJobTracker((uri, jobId, _) =>
            {
                Assert.Equal("ipp://127.0.0.1:631/printers/Canon_MFP", uri.AbsoluteUri);
                Assert.Equal(42, jobId);
                return Task.FromResult<byte[]?>(reply);
            });
            var device = MacPrintQueueProvider.MapQueue("Canon_MFP", null, "online") with { PrintTracker = tracker };
            var jobs = new JobService(directory, new DeviceCatalog([], initialDevices: [device]));
            var repository = new JobRepository(SafePaths.DatabasePath(directory));
            var now = DateTimeOffset.UtcNow;
            repository.InsertJobWithIdempotency(
                new(OtpJob, JobKinds.Print, device.DeviceId, JobStatuses.Completed, 1, 0, now, "{}", false), "", "cups", "hash");
            var binding = new PrintJobBinding(OtpJob, PrintJobSources.Cups, "Canon_MFP-42", Title, null, now);
            Assert.True(repository.TryPersistPrintObservation(OtpJob,
                new(PrintJobSources.Cups, "Canon_MFP-42", Title, PrintTrackingStates.Pending, [], null, null, null, null, now, false),
                writeBinding: binding));

            var processing = await jobs.GetPrintTrackingAsync(OtpJob);
            Assert.Equal(PrintTrackingStates.Processing, processing.State);
            Assert.Equal("Canon_MFP-42", processing.ExternalJobId);
            Assert.True(processing.Live);
            Assert.Equal(2, processing.ImpressionsCompleted);
            Assert.Equal(1, processing.SheetsCompleted);

            foreach (var failedReply in new[] { null, JobResponse(9, "other-doc"), JobResponse(9, Title, jobId: 7) })
            {
                reply = failedReply;
                var failed = await jobs.GetPrintTrackingAsync(OtpJob);
                Assert.Equal(PrintTrackingStates.Unavailable, failed.State);
                Assert.Equal("Canon_MFP-42", failed.ExternalJobId);
                Assert.False(failed.Live);
                Assert.Equal(2, failed.ImpressionsCompleted);
                Assert.Equal(2, failed.ImpressionsTotal);
                Assert.Equal(1, failed.SheetsCompleted);
                Assert.Equal(1, failed.SheetsTotal);
            }

            reply = JobResponse(9, Title);
            var completed = await jobs.GetPrintTrackingAsync(OtpJob);
            Assert.Equal(PrintTrackingStates.Completed, completed.State);
            Assert.Equal("Canon_MFP-42", completed.ExternalJobId);
            Assert.True(completed.Live);
            reply = null;
            var cached = await jobs.GetPrintTrackingAsync(OtpJob);
            Assert.Equal(PrintTrackingStates.Completed, cached.State);
            Assert.Equal(completed.ObservedAt, cached.ObservedAt);
            Assert.Equal(completed.ImpressionsCompleted, cached.ImpressionsCompleted);
            Assert.Equal(completed.SheetsCompleted, cached.SheetsCompleted);
            Assert.False(cached.Live);
        }
        finally { TestDataDirectory.Delete(directory); }
    }

    [Fact]
    public void MacLpArguments_BindUniqueTitle()
    {
        var parsed = MacPrintQueueProvider.ParseLpoptions("PageSize/Media Size: *A4\n");
        var request = new PrintRequest("default", new(210, 297), "none", (0, 0), 1, false, true, "normal");
        var args = MacPdfPrinter.BuildLpArguments("Canon_MFP", request, parsed, "/tmp/test.pdf", Title);
        Assert.Contains("-t", args);
        Assert.Contains(Title, args);
        Assert.Equal("--", args[^2]);
    }

    private static byte[] PrintJobSuccess(int jobId)
    {
        using var stream = Open();
        stream.WriteByte(2);
        Integer(stream, "job-id", jobId);
        Integer(stream, "job-state", 3);
        Text(stream, 0x45, "job-uri", "ipp://printer.example/jobs/" + jobId);
        stream.WriteByte(3);
        return stream.ToArray();
    }

    private static byte[] JobResponse(int state, string jobName, int impressions = 2, int sheets = 1,
        string? reason = null, int jobId = 42)
    {
        using var stream = Open();
        stream.WriteByte(2);
        Integer(stream, "job-id", jobId);
        Name(stream, "job-name", jobName);
        Integer(stream, "job-state", state);
        if (reason is not null) Text(stream, 0x44, "job-state-reasons", reason);
        Integer(stream, "job-impressions", impressions);
        Integer(stream, "job-impressions-completed", impressions);
        Integer(stream, "job-media-sheets", sheets);
        Integer(stream, "job-media-sheets-completed", sheets);
        stream.WriteByte(3);
        return stream.ToArray();
    }

    private static byte[] TwoJobGroups()
    {
        using var stream = Open();
        stream.WriteByte(2);
        Integer(stream, "job-id", 1);
        Name(stream, "job-name", Title);
        stream.WriteByte(2);
        Integer(stream, "job-id", 2);
        Name(stream, "job-name", "other");
        stream.WriteByte(3);
        return stream.ToArray();
    }

    private static MemoryStream Open()
    {
        var stream = new MemoryStream();
        stream.Write([1, 1, 0, 0, 0, 0, 0, 1, 1]);
        return stream;
    }

    private static void Integer(Stream stream, string name, int value)
    {
        stream.WriteByte(0x21);
        Write(stream, Encoding.ASCII.GetBytes(name));
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        Write(stream, bytes);
    }

    private static void Name(Stream stream, string name, string value) => Text(stream, 0x42, name, value);

    private static void Text(Stream stream, byte tag, string name, string value)
    {
        stream.WriteByte(tag);
        Write(stream, Encoding.ASCII.GetBytes(name));
        Write(stream, Encoding.UTF8.GetBytes(value));
    }

    private static void Write(Stream stream, ReadOnlySpan<byte> value)
    {
        stream.WriteByte((byte)(value.Length >> 8));
        stream.WriteByte((byte)value.Length);
        stream.Write(value);
    }
}
