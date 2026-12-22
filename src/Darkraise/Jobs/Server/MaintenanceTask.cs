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
    private readonly TimeProvider _timeProvider;
    private Task? _maintenanceTask;

    public MaintenanceTask(IJobStorage storage, JobsOptions options, ISimpleLogger? logger)
        : this(storage, options, logger, TimeProvider.System) { }

    internal MaintenanceTask(IJobStorage storage, JobsOptions options, ISimpleLogger? logger, TimeProvider timeProvider)
    {
        _storage = storage;
        _options = options;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Starts the maintenance background loop.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public void Start(CancellationToken cancellationToken)
    {
        _maintenanceTask = Task.WhenAll(
            Task.Run(() => RunPurgeAsync(cancellationToken), CancellationToken.None),
            Task.Run(() => RunSweepAsync(cancellationToken), CancellationToken.None)
        );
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

                var now = _timeProvider.GetUtcNow().UtcDateTime;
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
                await SweepAbandonedJobsAsync(_timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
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
    /// Re-enqueues jobs left in <see cref="JobState.Processing"/> whose last heartbeat, or start
    /// when they have none, is older than the configured timeout. Nothing else recovers them: the owning server may have crashed, or
    /// its own failure handling may have thrown, and the job would stay claimed forever.
    /// </summary>
    internal async Task SweepAbandonedJobsAsync(DateTime now, CancellationToken cancellationToken)
    {
        var timeout = _options.AbandonedJobTimeout;
        if (timeout == Timeout.InfiniteTimeSpan || now - DateTime.MinValue <= timeout)
            return;

        var requeued = await _storage.RequeueAbandonedJobsAsync(now - timeout, cancellationToken);

        foreach (var job in requeued)
        {
            try
            {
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
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger?.Error($"Abandoned job sweep could not record the re-enqueue of job {job.Id}: {ex.Message}", ex);
            }
        }
    }
}
