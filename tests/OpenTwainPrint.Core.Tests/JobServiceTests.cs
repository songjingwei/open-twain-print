using System.Text;
using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class JobServiceTests : IAsyncLifetime
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "otp-core-tests-" + Guid.NewGuid().ToString("N"));
    private JobService _service = null!;
    private CancellationTokenSource _runCts = null!;
    private Task _runTask = Task.CompletedTask;

    public Task InitializeAsync()
    {
        _service = new JobService(_dataDir);
        _runCts = new CancellationTokenSource();
        _runTask = _service.RunAsync(_runCts.Token);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _runCts.Cancel();
        try
        {
            await _runTask;
        }
        catch (OperationCanceledException)
        {
            // expected
        }

        TestDataDirectory.Delete(_dataDir);
    }

    [Fact]
    public void UpgradePreservesLocalJobsAndKeys()
    {
        var directory = Directory.CreateTempSubdirectory("otp-upgrade-").FullName;
        try
        {
            var request = Parse(ScanRequest(1));
            var original = new JobService(directory).Submit("scan", "legacy", request, null);
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "otp.db") }.ToString()))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = """
                    DROP INDEX idx_jobs_subject;
                    ALTER TABLE jobs DROP COLUMN subject;
                    ALTER TABLE idempotency RENAME TO current_keys;
                    CREATE TABLE idempotency(kind TEXT, idempotency_key TEXT, request_hash TEXT, job_id TEXT,
                        created_at TEXT, PRIMARY KEY(kind, idempotency_key));
                    INSERT INTO idempotency SELECT kind, idempotency_key, request_hash, job_id, created_at FROM current_keys;
                    DROP TABLE current_keys;
                    """;
                command.ExecuteNonQuery();
            }
            var upgraded = new JobService(directory);
            Assert.Equal(original.JobId, upgraded.Submit("scan", "legacy", request, null).JobId);
            const string other = "https://school.example";
            Assert.Empty(upgraded.List("scan", other));
            Assert.NotEqual(original.JobId, upgraded.Submit("scan", "legacy", request, null, other).JobId);
            Assert.Single(upgraded.List("scan"));
        }
        finally { TestDataDirectory.Delete(directory); }
    }

    [Fact]
    public void Submit_ScanWithSameIdempotencyKey_ReturnsSameJob()
    {
        var request = Parse(ScanRequest(mockPages: 1));
        var first = _service.Submit("scan", "key-a", request, null);
        var second = _service.Submit("scan", "key-a", request, null);
        Assert.Equal(first.JobId, second.JobId);
    }

    [Fact]
    public void Submit_ScanWithSameKeyDifferentBody_ThrowsConflict()
    {
        var first = _service.Submit("scan", "key-b", Parse(ScanRequest(mockPages: 1)), null);
        Assert.NotNull(first.JobId);
        var ex = Assert.Throws<JobException>(() =>
            _service.Submit("scan", "key-b", Parse(ScanRequest(mockPages: 2)), null));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("idempotency.conflict", ex.Code);
    }

    [Fact]
    public void Submit_PrintWithSameKeyDifferentPdf_ThrowsConflict()
    {
        var meta = Parse(PrintMetadata());
        var pdfA = Encoding.UTF8.GetBytes("%PDF-1.4\n%A\n");
        var pdfB = Encoding.UTF8.GetBytes("%PDF-1.4\n%B\n");
        _service.Submit("print", "print-key", meta, pdfA);
        var ex = Assert.Throws<JobException>(() => _service.Submit("print", "print-key", meta, pdfB));
        Assert.Equal("idempotency.conflict", ex.Code);
    }

    [Fact]
    public async Task Scan_CompletesPages_WithDistinctJpegBytes()
    {
        var job = _service.Submit("scan", "scan-pages", Parse(ScanRequest(mockPages: 3)), null);
        job = await WaitForStatus(job.Kind, job.JobId, "completed", TimeSpan.FromSeconds(10));
        Assert.Equal(3, job.PageCount);

        var pages = _service.Pages(job.JobId);
        Assert.Equal(3, pages.Length);
        Assert.Equal([1, 2, 3], pages.Select(p => p.Sequence).ToArray());

        var bytes = pages.Select(p => _service.ReadPage(job.JobId, p.PageId)).ToArray();
        Assert.All(bytes, b => Assert.True(b.Length > 100));
        Assert.NotEqual(bytes[0], bytes[1]);
        Assert.NotEqual(bytes[1], bytes[2]);
    }

    [Fact]
    public async Task Cancel_RunningScan_MarksCancelled_AndQueueContinues()
    {
        var longJob = _service.Submit("scan", "scan-cancel-long", Parse(ScanRequest(mockPages: 20)), null);
        await Task.Delay(300);
        longJob = _service.Get(longJob.Kind, longJob.JobId);
        Assert.True(longJob.Status is "accepted" or "running");

        var cancelled = _service.Cancel(longJob.Kind, longJob.JobId);
        Assert.Equal("cancelled", cancelled.Status);

        var followUp = _service.Submit("scan", "scan-after-cancel", Parse(ScanRequest(mockPages: 1)), null);
        followUp = await WaitForStatus(followUp.Kind, followUp.JobId, "completed", TimeSpan.FromSeconds(15));
        Assert.Equal("completed", followUp.Status);
        Assert.Equal(1, followUp.PageCount);
    }

    [Fact]
    public async Task Restart_MarksActiveJobUnknown_AndDoesNotReplay()
    {
        var dataDir = Path.Combine(Path.GetTempPath(), "otp-recovery-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new JobService(dataDir);
            var job = service.Submit("scan", "recovery", Parse(ScanRequest(mockPages: 5)), null);
            using var runCts = new CancellationTokenSource();
            var run = service.RunAsync(runCts.Token);
            await Task.Delay(80);
            runCts.Cancel();
            try
            {
                await run;
            }
            catch (OperationCanceledException)
            {
            }

            var restarted = new JobService(dataDir);
            var recovered = restarted.Get(job.Kind, job.JobId);
            Assert.Equal("unknown", recovered.Status);

            using var runCts2 = new CancellationTokenSource();
            var run2 = restarted.RunAsync(runCts2.Token);
            await Task.Delay(200);
            var afterWait = restarted.Get(job.Kind, job.JobId);
            Assert.Equal("unknown", afterWait.Status);
            Assert.True(afterWait.PageCount < 5);
            runCts2.Cancel();
            try
            {
                await run2;
            }
            catch (OperationCanceledException)
            {
            }
        }
        finally
        {
            TestDataDirectory.Delete(dataDir);
        }
    }

    [Fact]
    public async Task TwoQueuedScans_BothComplete_WithReadableUniquePageIds()
    {
        var first = _service.Submit("scan", "queue-scan-1", Parse(ScanRequest(mockPages: 2)), null);
        var second = _service.Submit("scan", "queue-scan-2", Parse(ScanRequest(mockPages: 2)), null);

        first = await WaitForStatus(first.Kind, first.JobId, "completed", TimeSpan.FromSeconds(20));
        second = await WaitForStatus(second.Kind, second.JobId, "completed", TimeSpan.FromSeconds(20));

        Assert.Equal(2, first.PageCount);
        Assert.Equal(2, second.PageCount);

        var firstPages = _service.Pages(first.JobId);
        var secondPages = _service.Pages(second.JobId);
        Assert.Equal(2, firstPages.Length);
        Assert.Equal(2, secondPages.Length);
        Assert.Equal([1, 2], firstPages.Select(p => p.Sequence).ToArray());
        Assert.Equal([1, 2], secondPages.Select(p => p.Sequence).ToArray());

        var allPageIds = firstPages.Select(p => p.PageId).Concat(secondPages.Select(p => p.PageId)).ToArray();
        Assert.Equal(allPageIds.Length, allPageIds.Distinct().Count());
        Assert.All(allPageIds, id => Assert.StartsWith("scan-", id));

        Assert.All(firstPages, p => Assert.True(_service.ReadPage(first.JobId, p.PageId).Length > 100));
        Assert.All(secondPages, p => Assert.True(_service.ReadPage(second.JobId, p.PageId).Length > 100));
    }

    [Fact]
    public void Pages_OnPrintJob_Throws()
    {
        var meta = Parse(PrintMetadata());
        var pdf = Encoding.UTF8.GetBytes("%PDF-1.4\n%print\n");
        var job = _service.Submit("print", "pages-print-job", meta, pdf);
        var ex = Assert.Throws<JobException>(() => _service.Pages(job.JobId));
        Assert.Equal(404, ex.StatusCode);
    }

    [Fact]
    public void ValidateScan_RejectsInvalidMockPages()
    {
        var ex = Assert.Throws<JobException>(() =>
            _service.Submit("scan", "bad-mock", Parse(ScanRequest(mockPages: 0)), null));
        Assert.Equal(400, ex.StatusCode);
    }

    private async Task<Job> WaitForStatus(string kind, string jobId, string status, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var job = _service.Get(kind, jobId);
            if (job.Status == status)
            {
                return job;
            }

            await Task.Delay(25);
        }

        return _service.Get(kind, jobId);
    }

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string ScanRequest(int mockPages) =>
        $$"""
        {
          "deviceId": "mock-01",
          "options": {
            "dpi": 150,
            "colorMode": "color",
            "paperSource": "feeder",
            "pageSize": { "name": "A4" },
            "format": "jpeg",
            "mockPages": {{mockPages}},
            "jpegQuality": 85
          }
        }
        """;

    private static string PrintMetadata() =>
        """
        {
          "deviceId": "mock-01",
          "options": {
            "paperTray": "byPassTray",
            "mediaSize": { "widthMm": 210, "heightMm": 297 },
            "scaling": "none",
            "offsetMm": { "x": 0, "y": 0 },
            "copies": 1,
            "duplex": false,
            "color": true
          }
        }
        """;
}
