using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

public sealed class JobWorkerHostedService(
    JobService jobs,
    EventsHub events,
    ILogger<JobWorkerHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        jobs.Changed += OnJobChanged;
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
        }
    }

    private void OnJobChanged(JobEvent jobEvent) => events.Publish(jobEvent);
}
