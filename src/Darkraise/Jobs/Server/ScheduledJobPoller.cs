using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Jobs.Server;

/// <summary>
/// Periodically checks for due scheduled jobs and failed jobs ready for retry,
/// transitioning them to the Enqueued state.
/// </summary>
internal sealed class ScheduledJobPoller
{
    private readonly IJobStorage _storage;
    private readonly JobsOptions _options;
    private readonly ISimpleLogger? _logger;
    private Task? _pollerTask;

    public ScheduledJobPoller(IJobStorage storage, JobsOptions options, ISimpleLogger? logger)
    {
        _storage = storage;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Starts the poller background loop.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public void Start(CancellationToken cancellationToken)
    {
        _pollerTask = Task.Run(() => RunAsync(cancellationToken), CancellationToken.None);
    }

    /// <summary>
    /// Waits for the poller to complete.
    /// </summary>
    public async Task WaitAsync()
    {
        if (_pollerTask is not null)
        {
            try
            {
                await _pollerTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        _logger?.Debug("Scheduled job poller started");

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.UtcNow;

                // Atomically fetch due scheduled jobs and transition them to Enqueued
                // in a single lock acquisition to prevent double-transition races.
                var dueJobs = await _storage.FetchAndEnqueueDueScheduledJobsAsync(now, cancellationToken);
                foreach (var job in dueJobs)
                {
                    // History write is a separate operation; the state transition is already persisted above.
                    await _storage.AddHistoryEntryAsync(
                        job.Id,
                        new JobHistoryEntry
                        {
                            State = JobState.Enqueued,
                            Timestamp = now,
                            ServerName = _options.ServerName,
                            Reason = "Scheduled time reached",
                        },
                        cancellationToken
                    );

                    _logger?.Debug($"Scheduled job {job.Id} enqueued");
                }

                // Process failed jobs ready for retry. Each update is guarded by the state
                // this poller read, so a job another server already re-claimed is skipped.
                var retryJobs = await _storage.GetJobsReadyForRetryAsync(now, cancellationToken);
                foreach (var job in retryJobs)
                {
                    var expectedState = job.State;
                    job.State = JobState.Enqueued;
                    job.StartedAt = null;
                    job.CompletedAt = null;
                    job.NextRetryAt = null;
                    job.ServerName = null;
                    if (!await _storage.UpdateJobAsync(job, expectedState, cancellationToken))
                        continue;

                    await _storage.AddHistoryEntryAsync(
                        job.Id,
                        new JobHistoryEntry
                        {
                            State = JobState.Enqueued,
                            Timestamp = now,
                            ServerName = _options.ServerName,
                            Reason = $"Retry {job.RetryCount}/{job.MaxRetries}",
                        },
                        cancellationToken
                    );

                    _logger?.Debug($"Failed job {job.Id} re-enqueued for retry {job.RetryCount}/{job.MaxRetries}");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger?.Error($"Scheduled job poller error: {ex.Message}", ex);
            }

            await Task.Delay(_options.SchedulePollingInterval, cancellationToken);
        }

        _logger?.Debug("Scheduled job poller stopped");
    }
}
