using Microsoft.Data.Sqlite;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class JobCleanupTests : IDisposable
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "otp-cleanup-" + Guid.NewGuid().ToString("N"));
    private readonly JobService _service;
    private readonly JobRepository _repository;
    private readonly DateTimeOffset _now = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);

    public JobCleanupTests()
    {
        _service = new JobService(_dataDir);
        _repository = new JobRepository(Path.Combine(_dataDir, "otp.db"));
    }

    public void Dispose() => TestDataDirectory.Delete(_dataDir);

    [Fact]
    public void Cleanup_DeletesExpiredTerminalJobs_AndDirectories()
    {
        var completed = Seed("scan-old-completed", JobStatuses.Completed, _now.AddDays(-8), pages: true);
        var cancelled = Seed("scan-old-cancelled", JobStatuses.Cancelled, _now.AddDays(-8));
        var failed = Seed("print-old-failed", JobStatuses.Failed, _now.AddDays(-10));

        var removed = _service.CleanupExpiredJobs(TimeSpan.FromDays(7), _now);

        Assert.Equal(3, removed);
        Assert.Null(_repository.GetJobById(completed));
        Assert.Null(_repository.GetJobById(cancelled));
        Assert.Null(_repository.GetJobById(failed));
        Assert.False(Directory.Exists(SafePaths.JobDirectory(_dataDir, completed)));
        Assert.False(Directory.Exists(SafePaths.JobDirectory(_dataDir, cancelled)));
        Assert.False(Directory.Exists(SafePaths.JobDirectory(_dataDir, failed)));
        Assert.Equal(0, CountRows("pages", completed));
        Assert.Equal(0, CountRows("idempotency", completed));
        Assert.Equal(0, CountRows("idempotency", cancelled));
        Assert.Equal(0, CountRows("idempotency", failed));
    }

    [Fact]
    public void Cleanup_KeepsJobsWithinRetention()
    {
        var recent = Seed("scan-recent-completed", JobStatuses.Completed, _now.AddDays(-2));

        var removed = _service.CleanupExpiredJobs(TimeSpan.FromDays(7), _now);

        Assert.Equal(0, removed);
        Assert.NotNull(_repository.GetJobById(recent));
        Assert.True(Directory.Exists(SafePaths.JobDirectory(_dataDir, recent)));
        Assert.Equal(1, CountRows("idempotency", recent));
    }

    [Theory]
    [InlineData(JobStatuses.Accepted)]
    [InlineData(JobStatuses.Running)]
    [InlineData(JobStatuses.Paused)]
    [InlineData(JobStatuses.Unknown)]
    public void Cleanup_DoesNotDeleteActiveOrUnknownJobs(string status)
    {
        var jobId = Seed($"scan-old-{status}", status, _now.AddDays(-30));

        var removed = _service.CleanupExpiredJobs(TimeSpan.FromDays(7), _now);

        Assert.Equal(0, removed);
        Assert.NotNull(_repository.GetJobById(jobId));
        Assert.True(Directory.Exists(SafePaths.JobDirectory(_dataDir, jobId)));
    }

    [Fact]
    public void DeleteTerminal_RemovesCompletedJobAndDirectory()
    {
        var completed = Seed("scan-done", JobStatuses.Completed, _now, pages: true);
        var running = Seed("scan-running", JobStatuses.Running, _now);

        _service.DeleteTerminal(JobKinds.Scan, completed);

        Assert.Null(_repository.GetJobById(completed));
        Assert.False(Directory.Exists(SafePaths.JobDirectory(_dataDir, completed)));
        Assert.Equal(0, CountRows("pages", completed));
        Assert.Equal(0, CountRows("idempotency", completed));
        Assert.NotNull(_repository.GetJobById(running));

        var error = Assert.Throws<JobException>(() => _service.DeleteTerminal(JobKinds.Scan, running));
        Assert.Equal("job.notDeletable", error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Cleanup_RetentionNotPositive_DoesNotDelete(int days)
    {
        var jobId = Seed("scan-old-completed", JobStatuses.Completed, _now.AddDays(-30));

        var removed = _service.CleanupExpiredJobs(TimeSpan.FromDays(days), _now);

        Assert.Equal(0, removed);
        Assert.NotNull(_repository.GetJobById(jobId));
        Assert.True(Directory.Exists(SafePaths.JobDirectory(_dataDir, jobId)));
    }

    private string Seed(string jobId, string status, DateTimeOffset createdAt, bool pages = false)
    {
        var kind = jobId.StartsWith("print-", StringComparison.Ordinal) ? JobKinds.Print : JobKinds.Scan;
        Directory.CreateDirectory(SafePaths.JobDirectory(_dataDir, jobId));
        _repository.InsertJobWithIdempotency(
            new JobInsert(
                JobId: jobId,
                Kind: kind,
                DeviceId: "mock-01",
                Status: status,
                Revision: 1,
                PageCount: pages ? 1 : 0,
                CreatedAt: createdAt,
                RequestJson: "{}",
                PendingExecution: false),
            subject: "",
            idempotencyKey: jobId + "-key",
            requestHash: jobId + "-hash");

        if (pages)
        {
            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = Path.Combine(_dataDir, "otp.db") }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO pages(page_id, job_id, sequence) VALUES ($pageId, $jobId, 1);";
            command.Parameters.AddWithValue("$pageId", jobId + "-page-0001");
            command.Parameters.AddWithValue("$jobId", jobId);
            command.ExecuteNonQuery();
        }

        return jobId;
    }

    private long CountRows(string table, string jobId)
    {
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = Path.Combine(_dataDir, "otp.db") }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM {table} WHERE job_id = $jobId;";
        command.Parameters.AddWithValue("$jobId", jobId);
        return (long)command.ExecuteScalar()!;
    }
}
