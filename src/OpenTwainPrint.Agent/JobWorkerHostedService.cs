using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

public sealed class JobWorkerHostedService(
    JobService jobs,
    EventsHub events,
    OtpOptions options,
    ILogger<JobWorkerHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        jobs.Changed += OnJobChanged;
        var cleanup = RunCleanupLoopAsync(stoppingToken);
        try
        {
            await jobs.RunAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Job worker stopped due to an unhandled error");
            throw;
        }
        finally
        {
            jobs.Changed -= OnJobChanged;
            try
            {
                await cleanup.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
        }
    }

    private async Task RunCleanupLoopAsync(CancellationToken stoppingToken)
    {
        TryCleanup();
        using var timer = new PeriodicTimer(CleanupInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                TryCleanup();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private void TryCleanup()
    {
        try
        {
            var retentionDays = options.RetentionDays;
            if (retentionDays <= 0)
            {
                return;
            }

            var removed = jobs.CleanupExpiredJobs(TimeSpan.FromDays(retentionDays));
            if (removed > 0)
            {
                logger.LogInformation("Cleaned up {Count} expired terminal jobs", removed);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Expired job cleanup failed");
        }
    }

    private void OnJobChanged(JobEvent jobEvent) => events.Publish(jobEvent);
}
