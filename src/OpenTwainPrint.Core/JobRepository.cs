using Microsoft.Data.Sqlite;

namespace OpenTwainPrint.Core;

internal sealed class JobRepository
{
    private readonly string _connectionString;

    public JobRepository(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        Initialize();
    }

    public void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS jobs (
              job_id TEXT PRIMARY KEY,
              subject TEXT NOT NULL DEFAULT '',
              kind TEXT NOT NULL,
              device_id TEXT NOT NULL,
              status TEXT NOT NULL,
              revision INTEGER NOT NULL,
              page_count INTEGER NOT NULL,
              created_at TEXT NOT NULL,
              request_json TEXT NOT NULL,
              pending_execution INTEGER NOT NULL DEFAULT 0,
              error_code TEXT
            );
            CREATE TABLE IF NOT EXISTS pages (
              page_id TEXT PRIMARY KEY,
              job_id TEXT NOT NULL,
              sequence INTEGER NOT NULL,
              UNIQUE(job_id, sequence)
            );
            CREATE INDEX IF NOT EXISTS idx_jobs_pending ON jobs(pending_execution, created_at);
            CREATE TABLE IF NOT EXISTS idempotency (
              subject TEXT NOT NULL,
              kind TEXT NOT NULL,
              idempotency_key TEXT NOT NULL,
              request_hash TEXT NOT NULL,
              job_id TEXT NOT NULL,
              created_at TEXT NOT NULL,
              PRIMARY KEY (subject, kind, idempotency_key)
            );
            """;
        command.ExecuteNonQuery();
        EnsureErrorCodeColumn(connection);
        EnsureProgressColumns(connection);
        EnsurePrintTrackingTables(connection);
        // Existing jobs and retry keys belong to the local console (empty subject).
        command.CommandText = "SELECT count(*) FROM pragma_table_info('jobs') WHERE name='subject'";
        if ((long)command.ExecuteScalar()! == 0)
        {
            using var migration = connection.BeginTransaction();
            command.Transaction = migration;
            command.CommandText = """
                ALTER TABLE jobs ADD COLUMN subject TEXT NOT NULL DEFAULT '';
                ALTER TABLE idempotency RENAME TO old_idempotency;
                CREATE TABLE idempotency (
                    subject TEXT NOT NULL, kind TEXT NOT NULL, idempotency_key TEXT NOT NULL,
                    request_hash TEXT NOT NULL, job_id TEXT NOT NULL, created_at TEXT NOT NULL,
                    PRIMARY KEY (subject, kind, idempotency_key));
                INSERT INTO idempotency SELECT '', kind, idempotency_key, request_hash, job_id, created_at FROM old_idempotency;
                DROP TABLE old_idempotency;
                """;
            command.ExecuteNonQuery();
            migration.Commit();
            command.Transaction = null;
        }
        command.CommandText = "CREATE INDEX IF NOT EXISTS idx_jobs_subject ON jobs(subject, kind, created_at)";
        command.ExecuteNonQuery();
    }

    public IdempotencyLookup? FindIdempotency(string kind, string idempotencyKey, string subject)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT request_hash, job_id FROM idempotency
            WHERE subject = $subject AND kind = $kind AND idempotency_key = $key;
            """;
        command.Parameters.AddWithValue("$subject", subject);
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$key", idempotencyKey);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new IdempotencyLookup(reader.GetString(0), reader.GetString(1));
    }

    public void InsertJobWithIdempotency(
        JobInsert insert,
        string subject,
        string idempotencyKey,
        string requestHash)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var jobCommand = connection.CreateCommand())
        {
            jobCommand.Transaction = transaction;
            jobCommand.CommandText = """
                INSERT INTO jobs(subject, job_id, kind, device_id, status, revision, page_count, created_at, request_json, pending_execution, error_code)
                VALUES ($subject, $jobId, $kind, $deviceId, $status, $revision, $pageCount, $createdAt, $requestJson, $pending, $errorCode);
                """;
            jobCommand.Parameters.AddWithValue("$subject", subject);
            jobCommand.Parameters.AddWithValue("$jobId", insert.JobId);
            jobCommand.Parameters.AddWithValue("$kind", insert.Kind);
            jobCommand.Parameters.AddWithValue("$deviceId", insert.DeviceId);
            jobCommand.Parameters.AddWithValue("$status", insert.Status);
            jobCommand.Parameters.AddWithValue("$revision", insert.Revision);
            jobCommand.Parameters.AddWithValue("$pageCount", insert.PageCount);
            jobCommand.Parameters.AddWithValue("$createdAt", insert.CreatedAt.ToString("O"));
            jobCommand.Parameters.AddWithValue("$requestJson", insert.RequestJson);
            jobCommand.Parameters.AddWithValue("$pending", insert.PendingExecution ? 1 : 0);
            jobCommand.Parameters.AddWithValue("$errorCode", (object?)insert.ErrorCode ?? DBNull.Value);
            jobCommand.ExecuteNonQuery();
        }

        using (var idempotencyCommand = connection.CreateCommand())
        {
            idempotencyCommand.Transaction = transaction;
            idempotencyCommand.CommandText = """
                INSERT INTO idempotency(subject, kind, idempotency_key, request_hash, job_id, created_at)
                VALUES ($subject, $kind, $key, $hash, $jobId, $createdAt);
                """;
            idempotencyCommand.Parameters.AddWithValue("$subject", subject);
            idempotencyCommand.Parameters.AddWithValue("$kind", insert.Kind);
            idempotencyCommand.Parameters.AddWithValue("$key", idempotencyKey);
            idempotencyCommand.Parameters.AddWithValue("$hash", requestHash);
            idempotencyCommand.Parameters.AddWithValue("$jobId", insert.JobId);
            idempotencyCommand.Parameters.AddWithValue("$createdAt", insert.CreatedAt.ToString("O"));
            idempotencyCommand.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public Job? GetJob(string kind, string jobId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT job_id, kind, device_id, status, revision, page_count, created_at, error_code,
                   progress_stage, progress_current, progress_total
            FROM jobs WHERE job_id = $jobId AND kind = $kind;
            """;
        command.Parameters.AddWithValue("$jobId", jobId);
        command.Parameters.AddWithValue("$kind", kind);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadJob(reader) : null;
    }

    public Job? GetJobById(string jobId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT job_id, kind, device_id, status, revision, page_count, created_at, error_code,
                   progress_stage, progress_current, progress_total
            FROM jobs WHERE job_id = $jobId;
            """;
        command.Parameters.AddWithValue("$jobId", jobId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadJob(reader) : null;
    }

    public string SubjectOf(string jobId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT subject FROM jobs WHERE job_id = $jobId";
        command.Parameters.AddWithValue("$jobId", jobId);
        return (string?)command.ExecuteScalar() ?? throw new JobException(404, "job.notFound", "Job was not found.");
    }

    public Job[] ListJobs(string kind, string subject)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT job_id, kind, device_id, status, revision, page_count, created_at, error_code,
                   progress_stage, progress_current, progress_total
            FROM jobs WHERE subject = $subject AND kind = $kind ORDER BY created_at DESC;
            """;
        command.Parameters.AddWithValue("$subject", subject);
        command.Parameters.AddWithValue("$kind", kind);
        using var reader = command.ExecuteReader();
        var jobs = new List<Job>();
        while (reader.Read())
        {
            jobs.Add(ReadJob(reader));
        }

        return jobs.ToArray();
    }

    public string? GetRequestJson(string jobId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT request_json FROM jobs WHERE job_id = $jobId;";
        command.Parameters.AddWithValue("$jobId", jobId);
        var result = command.ExecuteScalar();
        return result as string;
    }

    public List<string> ListPendingDeviceIds()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT device_id FROM jobs
            WHERE pending_execution = 1 AND status = $accepted;
            """;
        command.Parameters.AddWithValue("$accepted", JobStatuses.Accepted);
        using var reader = command.ExecuteReader();
        var deviceIds = new List<string>();
        while (reader.Read())
        {
            deviceIds.Add(reader.GetString(0));
        }

        return deviceIds;
    }

    public PendingJob? ClaimNextPendingJob(string deviceId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        // SQLite assigns rowids in insertion order, even when submission timestamps match.
        command.CommandText = """
            UPDATE jobs SET status = $running, revision = revision + 1, pending_execution = 0
            WHERE rowid = (
                SELECT rowid FROM jobs
                WHERE pending_execution = 1 AND status = $accepted AND device_id = $deviceId
                ORDER BY rowid
                LIMIT 1
            )
            RETURNING job_id, kind, request_json, revision;
            """;
        command.Parameters.AddWithValue("$running", JobStatuses.Running);
        command.Parameters.AddWithValue("$accepted", JobStatuses.Accepted);
        command.Parameters.AddWithValue("$deviceId", deviceId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var pending = new PendingJob(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3));
        reader.Read(); // Finish the update before returning the claimed job.
        return pending;
    }

    public long? UpdatePrintProgress(string jobId, JobProgress progress)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandTimeout = 1;
        command.CommandText = """
            UPDATE jobs
            SET progress_stage = $stage, progress_current = $current, progress_total = $total, revision = revision + 1
            WHERE job_id = $jobId AND status = $running AND kind = $print
              AND (progress_stage IS NOT $stage OR progress_current IS NOT $current OR progress_total IS NOT $total)
            RETURNING revision;
            """;
        command.Parameters.AddWithValue("$jobId", jobId);
        command.Parameters.AddWithValue("$running", JobStatuses.Running);
        command.Parameters.AddWithValue("$print", JobKinds.Print);
        command.Parameters.AddWithValue("$stage", progress.Stage);
        command.Parameters.AddWithValue("$current", progress.Current);
        command.Parameters.AddWithValue("$total", (object?)progress.Total ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var revision = reader.GetInt64(0);
        reader.Read();
        return revision;
    }

    public long GetRevision(string jobId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT revision FROM jobs WHERE job_id = $jobId;";
        command.Parameters.AddWithValue("$jobId", jobId);
        return (long)(command.ExecuteScalar() ?? 0L);
    }

    public string? GetJobStatus(string jobId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT status FROM jobs WHERE job_id = $jobId;";
        command.Parameters.AddWithValue("$jobId", jobId);
        return command.ExecuteScalar() as string;
    }

    public bool TryRecordScanPage(string jobId, string pageId, int sequence, out Job? job)
    {
        job = null;
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var statusCommand = connection.CreateCommand())
        {
            statusCommand.Transaction = transaction;
            statusCommand.CommandText = "SELECT status FROM jobs WHERE job_id = $jobId;";
            statusCommand.Parameters.AddWithValue("$jobId", jobId);
            var status = statusCommand.ExecuteScalar() as string;
            if (!string.Equals(status, JobStatuses.Running, StringComparison.Ordinal))
            {
                transaction.Commit();
                return false;
            }
        }

        using (var pageCommand = connection.CreateCommand())
        {
            pageCommand.Transaction = transaction;
            pageCommand.CommandText = """
                INSERT INTO pages(page_id, job_id, sequence) VALUES ($pageId, $jobId, $sequence);
                """;
            pageCommand.Parameters.AddWithValue("$pageId", pageId);
            pageCommand.Parameters.AddWithValue("$jobId", jobId);
            pageCommand.Parameters.AddWithValue("$sequence", sequence);
            pageCommand.ExecuteNonQuery();
        }

        using (var updateCommand = connection.CreateCommand())
        {
            updateCommand.Transaction = transaction;
            updateCommand.CommandText = """
                UPDATE jobs
                SET status = $running, revision = revision + 1, page_count = $pageCount
                WHERE job_id = $jobId AND status = $running;
                """;
            updateCommand.Parameters.AddWithValue("$running", JobStatuses.Running);
            updateCommand.Parameters.AddWithValue("$pageCount", sequence);
            updateCommand.Parameters.AddWithValue("$jobId", jobId);
            if (updateCommand.ExecuteNonQuery() == 0)
            {
                transaction.Rollback();
                return false;
            }
        }

        transaction.Commit();
        job = GetJobById(jobId);
        return job is not null;
    }

    public bool TrySetTerminalStatus(string jobId, string terminalStatus, int? pageCount, string? errorCode,
        out Job? job, JobProgress? progress = null)
    {
        job = null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE jobs
            SET status = $status, revision = revision + 1, page_count = coalesce($pageCount, page_count),
                error_code = $errorCode, progress_stage = coalesce($stage, progress_stage),
                progress_current = coalesce($current, progress_current),
                progress_total = CASE WHEN $stage IS NULL THEN progress_total ELSE $total END
            WHERE job_id = $jobId AND status = $running;
            """;
        command.Parameters.AddWithValue("$pageCount", (object?)pageCount ?? DBNull.Value);
        command.Parameters.AddWithValue("$stage", (object?)progress?.Stage ?? DBNull.Value);
        command.Parameters.AddWithValue("$current", (object?)progress?.Current ?? DBNull.Value);
        command.Parameters.AddWithValue("$total", (object?)progress?.Total ?? DBNull.Value);

        command.Parameters.AddWithValue("$status", terminalStatus);
        command.Parameters.AddWithValue("$jobId", jobId);
        command.Parameters.AddWithValue("$running", JobStatuses.Running);
        command.Parameters.AddWithValue("$errorCode", (object?)errorCode ?? DBNull.Value);
        if (command.ExecuteNonQuery() == 0)
        {
            return false;
        }

        job = GetJobById(jobId);
        return job is not null;
    }

    public bool TryPausePrint(string jobId, string errorCode, out Job? job)
    {
        job = null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE jobs
            SET status = $paused, revision = revision + 1, error_code = $errorCode
            WHERE job_id = $jobId AND status = $running AND kind = $print;
            """;
        command.Parameters.AddWithValue("$paused", JobStatuses.Paused);
        command.Parameters.AddWithValue("$errorCode", errorCode);
        command.Parameters.AddWithValue("$jobId", jobId);
        command.Parameters.AddWithValue("$running", JobStatuses.Running);
        command.Parameters.AddWithValue("$print", JobKinds.Print);
        if (command.ExecuteNonQuery() == 0)
        {
            return false;
        }

        job = GetJobById(jobId);
        return job is not null;
    }

    public bool TryResumePausedPrint(string jobId, out Job? job)
    {
        job = null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE jobs
            SET status = $running, revision = revision + 1, error_code = NULL
            WHERE job_id = $jobId AND status = $paused AND kind = $print;
            """;
        command.Parameters.AddWithValue("$running", JobStatuses.Running);
        command.Parameters.AddWithValue("$paused", JobStatuses.Paused);
        command.Parameters.AddWithValue("$jobId", jobId);
        command.Parameters.AddWithValue("$print", JobKinds.Print);
        if (command.ExecuteNonQuery() == 0)
        {
            job = GetJob(JobKinds.Print, jobId);
            return false;
        }

        job = GetJobById(jobId);
        return job is not null;
    }

    public Page[] ListPages(string jobId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT page_id, sequence FROM pages WHERE job_id = $jobId ORDER BY sequence ASC;
            """;
        command.Parameters.AddWithValue("$jobId", jobId);
        using var reader = command.ExecuteReader();
        var pages = new List<Page>();
        while (reader.Read())
        {
            pages.Add(new Page(reader.GetString(0), reader.GetInt32(1)));
        }

        return pages.ToArray();
    }

    public List<JobEvent> MarkInterruptedJobsUnknown()
    {
        var events = new List<JobEvent>();
        using var connection = Open();
        using var select = connection.CreateCommand();
        select.CommandText = """
            SELECT job_id, kind, revision FROM jobs
            WHERE status IN ($accepted, $running, $paused);
            """;
        select.Parameters.AddWithValue("$accepted", JobStatuses.Accepted);
        select.Parameters.AddWithValue("$running", JobStatuses.Running);
        select.Parameters.AddWithValue("$paused", JobStatuses.Paused);
        using var reader = select.ExecuteReader();
        var targets = new List<(string JobId, string Kind, long Revision)>();
        while (reader.Read())
        {
            targets.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2)));
        }

        reader.Close();
        foreach (var target in targets)
        {
            using var update = connection.CreateCommand();
            update.CommandText = """
                UPDATE jobs
                SET status = $unknown, revision = revision + 1, pending_execution = 0,
                    error_code = CASE
                      WHEN kind = $print THEN $printUnknown
                      ELSE error_code
                    END
                WHERE job_id = $jobId AND status IN ($accepted, $running, $paused);
                """;
            update.Parameters.AddWithValue("$unknown", JobStatuses.Unknown);
            update.Parameters.AddWithValue("$accepted", JobStatuses.Accepted);
            update.Parameters.AddWithValue("$running", JobStatuses.Running);
            update.Parameters.AddWithValue("$paused", JobStatuses.Paused);
            update.Parameters.AddWithValue("$jobId", target.JobId);
            update.Parameters.AddWithValue("$print", JobKinds.Print);
            update.Parameters.AddWithValue("$printUnknown", JobErrorCodes.PrintOutcomeUnknown);
            if (update.ExecuteNonQuery() == 0)
            {
                continue;
            }

            var revision = GetRevision(target.JobId);
            var eventType = target.Kind == JobKinds.Scan
                ? EventTypes.ScanJobStatusChanged
                : EventTypes.PrintJobStatusChanged;
            events.Add(new JobEvent(eventType, target.JobId, revision));
        }

        return events;
    }

    public List<string> CleanupExpiredJobs(TimeSpan retention, DateTimeOffset? now = null)
    {
        if (retention <= TimeSpan.Zero)
        {
            return [];
        }

        var cutoff = (now ?? DateTimeOffset.UtcNow) - retention;
        using var connection = Open();
        using var select = connection.CreateCommand();
        select.CommandText = """
            SELECT job_id, created_at FROM jobs
            WHERE status IN ($completed, $cancelled, $failed);
            """;
        select.Parameters.AddWithValue("$completed", JobStatuses.Completed);
        select.Parameters.AddWithValue("$cancelled", JobStatuses.Cancelled);
        select.Parameters.AddWithValue("$failed", JobStatuses.Failed);
        using var reader = select.ExecuteReader();
        var jobIds = new List<string>();
        while (reader.Read())
        {
            if (DateTimeOffset.Parse(reader.GetString(1)) < cutoff)
            {
                jobIds.Add(reader.GetString(0));
            }
        }

        reader.Close();
        var deleted = new List<string>();
        foreach (var jobId in jobIds)
        {
            using var transaction = connection.BeginTransaction();
            if (TryDeleteTerminalJob(connection, transaction, jobId))
                deleted.Add(jobId);
            transaction.Commit();
        }

        return deleted;
    }

    public bool TryDeleteTerminal(string kind, string jobId)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var deleted = TryDeleteTerminalJob(connection, transaction, jobId, kind);
        transaction.Commit();
        return deleted;
    }

    private static bool TryDeleteTerminalJob(
        SqliteConnection connection, SqliteTransaction transaction, string jobId, string? kind = null)
    {
        using (var pages = connection.CreateCommand())
        {
            pages.Transaction = transaction;
            pages.CommandText = "DELETE FROM pages WHERE job_id = $jobId;";
            pages.Parameters.AddWithValue("$jobId", jobId);
            pages.ExecuteNonQuery();
        }

        using (var keys = connection.CreateCommand())
        {
            keys.Transaction = transaction;
            keys.CommandText = "DELETE FROM idempotency WHERE job_id = $jobId;";
            keys.Parameters.AddWithValue("$jobId", jobId);
            keys.ExecuteNonQuery();
        }

        using (var bindings = connection.CreateCommand())
        {
            bindings.Transaction = transaction;
            bindings.CommandText = "DELETE FROM print_job_bindings WHERE job_id = $jobId;";
            bindings.Parameters.AddWithValue("$jobId", jobId);
            bindings.ExecuteNonQuery();
        }

        using (var snapshots = connection.CreateCommand())
        {
            snapshots.Transaction = transaction;
            snapshots.CommandText = "DELETE FROM print_job_snapshots WHERE job_id = $jobId;";
            snapshots.Parameters.AddWithValue("$jobId", jobId);
            snapshots.ExecuteNonQuery();
        }

        using var jobs = connection.CreateCommand();
        jobs.Transaction = transaction;
        jobs.CommandText = """
            DELETE FROM jobs
            WHERE job_id = $jobId AND status IN ($completed, $cancelled, $failed)
        """ + (kind is null ? ";" : " AND kind = $kind;");
        jobs.Parameters.AddWithValue("$jobId", jobId);
        jobs.Parameters.AddWithValue("$completed", JobStatuses.Completed);
        jobs.Parameters.AddWithValue("$cancelled", JobStatuses.Cancelled);
        jobs.Parameters.AddWithValue("$failed", JobStatuses.Failed);
        if (kind is not null)
            jobs.Parameters.AddWithValue("$kind", kind);
        return jobs.ExecuteNonQuery() > 0;
    }

    public bool TryCancel(string kind, string jobId, out Job? job)
    {
        job = null;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE jobs
            SET status = $cancelled, revision = revision + 1, pending_execution = 0, error_code = NULL
            WHERE job_id = $jobId AND kind = $kind AND status IN ($accepted, $running, $paused);
            """;
        command.Parameters.AddWithValue("$cancelled", JobStatuses.Cancelled);
        command.Parameters.AddWithValue("$jobId", jobId);
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$accepted", JobStatuses.Accepted);
        command.Parameters.AddWithValue("$running", JobStatuses.Running);
        command.Parameters.AddWithValue("$paused", JobStatuses.Paused);
        if (command.ExecuteNonQuery() == 0)
        {
            job = GetJob(kind, jobId);
            return false;
        }

        job = GetJob(kind, jobId);
        return true;
    }

    private static void EnsureErrorCodeColumn(SqliteConnection connection)
    {
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA table_info(jobs);";
        using var reader = pragma.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), "error_code", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        reader.Close();
        using var alter = connection.CreateCommand();
        alter.CommandText = "ALTER TABLE jobs ADD COLUMN error_code TEXT;";
        alter.ExecuteNonQuery();
    }

    public PrintJobBinding? GetPrintBinding(string jobId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT job_id, source, external_job_id, binding, device_hint, bound_at
            FROM print_job_bindings WHERE job_id = $jobId;
            """;
        command.Parameters.AddWithValue("$jobId", jobId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return new PrintJobBinding(
            reader.GetString(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            DateTimeOffset.Parse(reader.GetString(5)));
    }

    public PrintJobSnapshot? GetPrintSnapshot(string jobId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT job_id, source, external_job_id, state, reasons_json, impressions_completed, impressions_total,
                   sheets_completed, sheets_total, observed_at, live
            FROM print_job_snapshots WHERE job_id = $jobId;
            """;
        command.Parameters.AddWithValue("$jobId", jobId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return new PrintJobSnapshot(
            reader.GetString(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetInt32(5),
            reader.IsDBNull(6) ? null : reader.GetInt32(6),
            reader.IsDBNull(7) ? null : reader.GetInt32(7),
            reader.IsDBNull(8) ? null : reader.GetInt32(8),
            DateTimeOffset.Parse(reader.GetString(9)),
            reader.GetInt32(10));
    }

    public bool TryPersistPrintObservation(
        string jobId,
        NativeJobObservation observation,
        PrintJobBinding? expectedBinding = null,
        PrintJobBinding? writeBinding = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var job = connection.CreateCommand())
        {
            job.Transaction = transaction;
            job.CommandText = "SELECT kind FROM jobs WHERE job_id = $jobId;";
            job.Parameters.AddWithValue("$jobId", jobId);
            if (job.ExecuteScalar() as string != JobKinds.Print)
            {
                transaction.Rollback();
                return false;
            }
        }

        using (var bind = connection.CreateCommand())
        {
            bind.Transaction = transaction;
            bind.CommandText = """
                SELECT source, external_job_id, binding FROM print_job_bindings WHERE job_id = $jobId;
                """;
            bind.Parameters.AddWithValue("$jobId", jobId);
            using var reader = bind.ExecuteReader();
            var hasBinding = reader.Read();
            string? source = hasBinding ? reader.GetString(0) : null;
            string? external = hasBinding && !reader.IsDBNull(1) ? reader.GetString(1) : null;
            string? token = hasBinding ? reader.GetString(2) : null;
            reader.Close();

            var required = expectedBinding ?? writeBinding;
            if (required is not null && hasBinding &&
                (source != required.Source || external != required.ExternalJobId || token != required.Binding))
            {
                transaction.Rollback();
                return false;
            }

            if (expectedBinding is not null && !hasBinding)
            {
                transaction.Rollback();
                return false;
            }

            if (writeBinding is not null && !hasBinding)
            {
                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO print_job_bindings(job_id, source, external_job_id, binding, device_hint, bound_at)
                    VALUES ($jobId, $source, $external, $binding, $hint, $boundAt);
                    """;
                insert.Parameters.AddWithValue("$jobId", writeBinding.JobId);
                insert.Parameters.AddWithValue("$source", writeBinding.Source);
                insert.Parameters.AddWithValue("$external", (object?)writeBinding.ExternalJobId ?? DBNull.Value);
                insert.Parameters.AddWithValue("$binding", writeBinding.Binding);
                insert.Parameters.AddWithValue("$hint", (object?)writeBinding.DeviceHint ?? DBNull.Value);
                insert.Parameters.AddWithValue("$boundAt", writeBinding.BoundAt.ToString("O"));
                insert.ExecuteNonQuery();
            }
        }

        int? impressionsCompleted = observation.ImpressionsCompleted;
        int? impressionsTotal = observation.ImpressionsTotal;
        int? sheetsCompleted = observation.SheetsCompleted;
        int? sheetsTotal = observation.SheetsTotal;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = """
                SELECT impressions_completed, impressions_total, sheets_completed, sheets_total,
                       source, external_job_id, state, observed_at
                FROM print_job_snapshots WHERE job_id = $jobId;
                """;
            read.Parameters.AddWithValue("$jobId", jobId);
            using var reader = read.ExecuteReader();
            if (reader.Read())
            {
                var storedSource = reader.GetString(4);
                var storedExternal = reader.IsDBNull(5) ? null : reader.GetString(5);
                var storedState = reader.GetString(6);
                var storedAt = DateTimeOffset.Parse(reader.GetString(7));
                if (storedSource != observation.Source || storedExternal != observation.ExternalJobId)
                {
                    transaction.Rollback();
                    return false;
                }
                if (observation.ObservedAt < storedAt)
                {
                    transaction.Rollback();
                    return false;
                }
                if (PrintTrackingStates.IsTerminal(storedState) && observation.State != storedState)
                {
                    transaction.Rollback();
                    return false;
                }
                impressionsCompleted ??= reader.IsDBNull(0) ? null : reader.GetInt32(0);
                impressionsTotal ??= reader.IsDBNull(1) ? null : reader.GetInt32(1);
                sheetsCompleted ??= reader.IsDBNull(2) ? null : reader.GetInt32(2);
                sheetsTotal ??= reader.IsDBNull(3) ? null : reader.GetInt32(3);
            }
        }

        using (var write = connection.CreateCommand())
        {
            write.Transaction = transaction;
            write.CommandText = """
                INSERT INTO print_job_snapshots(
                    job_id, source, external_job_id, state, reasons_json, impressions_completed, impressions_total,
                    sheets_completed, sheets_total, observed_at, live)
                VALUES ($jobId, $source, $external, $state, $reasons, $ic, $it, $sc, $st, $observed, $live)
                ON CONFLICT(job_id) DO UPDATE SET
                  source = excluded.source,
                  external_job_id = excluded.external_job_id,
                  state = excluded.state,
                  reasons_json = excluded.reasons_json,
                  impressions_completed = excluded.impressions_completed,
                  impressions_total = excluded.impressions_total,
                  sheets_completed = excluded.sheets_completed,
                  sheets_total = excluded.sheets_total,
                  observed_at = excluded.observed_at,
                  live = excluded.live;
                """;
            write.Parameters.AddWithValue("$jobId", jobId);
            write.Parameters.AddWithValue("$source", observation.Source);
            write.Parameters.AddWithValue("$external", (object?)observation.ExternalJobId ?? DBNull.Value);
            write.Parameters.AddWithValue("$state", observation.State);
            write.Parameters.AddWithValue("$reasons", PrintTrackingJson.Reasons(observation.Reasons));
            write.Parameters.AddWithValue("$ic", (object?)impressionsCompleted ?? DBNull.Value);
            write.Parameters.AddWithValue("$it", (object?)impressionsTotal ?? DBNull.Value);
            write.Parameters.AddWithValue("$sc", (object?)sheetsCompleted ?? DBNull.Value);
            write.Parameters.AddWithValue("$st", (object?)sheetsTotal ?? DBNull.Value);
            write.Parameters.AddWithValue("$observed", observation.ObservedAt.ToString("O"));
            write.Parameters.AddWithValue("$live", observation.Live ? 1 : 0);
            write.ExecuteNonQuery();
        }
        transaction.Commit();
        return true;
    }

    private static void EnsurePrintTrackingTables(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS print_job_bindings (
              job_id TEXT PRIMARY KEY,
              source TEXT NOT NULL,
              external_job_id TEXT,
              binding TEXT NOT NULL,
              device_hint TEXT,
              bound_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS print_job_snapshots (
              job_id TEXT PRIMARY KEY,
              source TEXT NOT NULL,
              external_job_id TEXT,
              state TEXT NOT NULL,
              reasons_json TEXT NOT NULL,
              impressions_completed INTEGER,
              impressions_total INTEGER,
              sheets_completed INTEGER,
              sheets_total INTEGER,
              observed_at TEXT NOT NULL,
              live INTEGER NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private static void EnsureProgressColumns(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT count(*) FROM pragma_table_info('jobs') WHERE name = 'progress_stage'";
        if ((long)command.ExecuteScalar()! == 0)
        {
            command.CommandText = """
                ALTER TABLE jobs ADD COLUMN progress_stage TEXT;
                ALTER TABLE jobs ADD COLUMN progress_current INTEGER;
                ALTER TABLE jobs ADD COLUMN progress_total INTEGER;
                """;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private static Job ReadJob(SqliteDataReader reader)
    {
        var kind = reader.GetString(1);
        var status = reader.GetString(3);
        var pages = reader.GetInt32(5);
        JobProgress? progress = null;
        if (kind == JobKinds.Scan && (pages > 0 || status is JobStatuses.Running or JobStatuses.Completed))
            progress = new(JobProgressStages.Scanning, pages, status == JobStatuses.Completed ? pages : null);
        else if (!reader.IsDBNull(8))
            progress = new(reader.GetString(8), reader.GetInt32(9), reader.IsDBNull(10) ? null : reader.GetInt32(10));
        return new Job(reader.GetString(0), kind, reader.GetString(2), status, reader.GetInt64(4), pages,
            DateTimeOffset.Parse(reader.GetString(6)), reader.IsDBNull(7) ? null : reader.GetString(7), progress);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}

internal sealed record IdempotencyLookup(string RequestHash, string JobId);

internal sealed record JobInsert(
    string JobId,
    string Kind,
    string DeviceId,
    string Status,
    long Revision,
    int PageCount,
    DateTimeOffset CreatedAt,
    string RequestJson,
    bool PendingExecution,
    string? ErrorCode = null);

internal sealed record PendingJob(string JobId, string Kind, string RequestJson, long Revision);
