using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Jobs.Server;

/// <summary>
/// Periodically purges old completed and failed job records.
/// </summary>
internal sealed class MaintenanceTask
{
    private readonly IJobStorage _storage;
    private readonly JobsOptions _options;
    private readonly ISimpleLogger? _logger;
    private Task? _maintenanceTask;

    public MaintenanceTask(IJobStorage storage, JobsOptions options, ISimpleLogger? logger)
    {
        _storage = storage;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Starts the maintenance background loop.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public void Start(CancellationToken cancellationToken)
    {
        _maintenanceTask = Task.WhenAll(RunPurgeAsync(cancellationToken), RunSweepAsync(cancellationToken));
    }

    /// <summary>
    /// Waits for the maintenance task to complete.
    /// </summary>
    public async Task WaitAsync()
    {
        if (_maintenanceTask is not null)
        {
            try
            {
                await _maintenanceTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    private async Task RunPurgeAsync(CancellationToken cancellationToken)
    {
        _logger?.Debug("Maintenance purge started");

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_options.MaintenanceInterval, cancellationToken);

                var now = DateTime.UtcNow;
                var purged = await _storage.PurgeJobsAsync(
                    now - _options.CompletedJobRetention,
                    now - _options.FailedJobRetention,
                    cancellationToken
                );
                if (purged > 0)
                    _logger?.Information($"Maintenance purged {purged} old jobs");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger?.Error($"Maintenance purge error: {ex.Message}", ex);
            }
        }

        _logger?.Debug("Maintenance purge stopped");
    }

    private async Task RunSweepAsync(CancellationToken cancellationToken)
    {
        _logger?.Debug("Abandoned job sweep started");

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_options.AbandonedJobSweepInterval, cancellationToken);
                await SweepAbandonedJobsAsync(DateTime.UtcNow, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger?.Error($"Abandoned job sweep error: {ex.Message}", ex);
            }
        }

        _logger?.Debug("Abandoned job sweep stopped");
    }

    /// <summary>
    /// Re-enqueues jobs left in <see cref="JobState.Processing"/> for longer than the
    /// configured timeout. Nothing else recovers them: the owning server may have crashed, or
    /// its own failure handling may have thrown, and the job would stay claimed forever.
    /// </summary>
    internal async Task SweepAbandonedJobsAsync(DateTime now, CancellationToken cancellationToken)
    {
        var abandonedBefore = now - _options.AbandonedJobTimeout;
        var processing = await _storage.GetJobsByStateAsync(JobState.Processing, 0, int.MaxValue, cancellationToken);

        foreach (var job in processing)
        {
            if (job.StartedAt is null || job.StartedAt > abandonedBefore)
                continue;

            var expectedState = job.State;
            job.State = JobState.Enqueued;
            job.StartedAt = null;
            job.ServerName = null;
            // The requested cancellation never took effect — the server carrying it died. Leaving
            // the marker set would let the re-run finish and record Succeeded on a job the caller
            // was told had been cancelled.
            job.CancellationRequestedAt = null;

            if (!await _storage.UpdateJobAsync(job, expectedState, cancellationToken))
                continue;

            _logger?.Warning($"Maintenance re-enqueued abandoned job {job.Id}");

            await _storage.AddHistoryEntryAsync(
                job.Id,
                new JobHistoryEntry
                {
                    State = JobState.Enqueued,
                    Timestamp = now,
                    ServerName = _options.ServerName,
                    Reason = "Re-enqueued after being abandoned in Processing",
                },
                cancellationToken
            );
        }
    }
}
