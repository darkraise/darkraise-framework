using Darkraise.Jobs.Cron;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Jobs.Server;

/// <summary>
/// Evaluates cron expressions for recurring jobs and enqueues job instances when due.
/// </summary>
internal sealed class RecurringJobScheduler
{
    private readonly IJobStorage _storage;
    private readonly JobsOptions _options;
    private readonly ISimpleLogger? _logger;
    private readonly JobRegistry _registry;
    private readonly HashSet<string> _reportedUnregistered = new(StringComparer.Ordinal);
    private Task? _schedulerTask;

    public RecurringJobScheduler(IJobStorage storage, JobsOptions options, ISimpleLogger? logger, JobRegistry registry)
    {
        _storage = storage;
        _options = options;
        _logger = logger;
        _registry = registry;
    }

    /// <summary>
    /// Starts the recurring job scheduler background loop.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public void Start(CancellationToken cancellationToken)
    {
        _schedulerTask = Task.Run(() => RunAsync(cancellationToken), CancellationToken.None);
    }

    /// <summary>
    /// Waits for the scheduler to complete.
    /// </summary>
    public async Task WaitAsync()
    {
        if (_schedulerTask is not null)
        {
            try
            {
                await _schedulerTask;
            }
            catch (OperationCanceledException) { }
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        _logger?.Debug("Recurring job scheduler started");

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(DateTime.UtcNow, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger?.Error($"Recurring job scheduler error: {ex.Message}", ex);
            }

            await Task.Delay(_options.SchedulePollingInterval, cancellationToken);
        }

        _logger?.Debug("Recurring job scheduler stopped");
    }

    /// <summary>
    /// Runs one pass over the recurring jobs: fires each whose next execution time is at or before
    /// <paramref name="now"/>.
    /// </summary>
    /// <param name="now">The time of the pass.</param>
    /// <param name="cancellationToken">A token that cancels the read of the recurring jobs.</param>
    internal async Task RunOnceAsync(DateTime now, CancellationToken cancellationToken)
    {
        var recurringJobs = await _storage.GetAllRecurringJobsAsync(cancellationToken);

        foreach (var recurring in recurringJobs)
        {
            if (recurring.NextExecutionAt.HasValue && recurring.NextExecutionAt.Value <= now)
            {
                await EnqueueRecurringJobAsync(recurring, now);
            }
        }
    }

    private async Task EnqueueRecurringJobAsync(RecurringJobRecord recurring, DateTime now)
    {
        if (!_registry.TryGet(recurring.JobTypeName, out var entry))
        {
            if (_reportedUnregistered.Add(recurring.Id))
                _logger?.Error(JobRegistry.UnregisteredMessage(recurring.JobTypeName));
            return;
        }

        var id = JobIdGenerator.NewId();
        var (maxRetries, timeoutSeconds, retryBaseDelaySeconds) = JobAttributeReader.Read(entry.JobType, _options);

        var job = new JobRecord
        {
            Id = id,
            JobTypeName = recurring.JobTypeName,
            ArgsTypeName = recurring.ArgsTypeName,
            SerializedArgs = recurring.SerializedArgs,
            State = JobState.Enqueued,
            CreatedAt = now,
            MaxRetries = maxRetries,
            TimeoutSeconds = timeoutSeconds,
            RetryBaseDelaySeconds = retryBaseDelaySeconds,
            RecurringJobId = recurring.Id,
        };

        // Update NextExecutionAt BEFORE enqueuing so that concurrent poll cycles
        // see the advanced timestamp and do not double-fire this recurring job.
        var expectedNextExecutionAt = recurring.NextExecutionAt;
        var next =
            CronExpression.TryParse(recurring.CronExpression, out var cron) && cron is not null
                ? cron.GetNextOccurrence(now)
                : null;

        if (next is null)
        {
            // Leaving NextExecutionAt in the past would re-fire this job on every single poll
            // for as long as the process runs. Park it instead and say why.
            _logger?.Error(
                $"Recurring job {recurring.Id} has an unusable cron expression "
                    + $"'{recurring.CronExpression}' and has been suspended."
            );
            recurring.NextExecutionAt = null;
        }
        else
        {
            recurring.NextExecutionAt = next;
        }

        recurring.LastExecutedAt = now;
        recurring.LastJobId = id;
        recurring.LastJobState = JobState.Enqueued;
        if (!await _storage.TryAdvanceRecurringJobAsync(recurring, expectedNextExecutionAt))
        {
            _logger?.Debug($"Recurring job '{recurring.Id}' was advanced or removed by another writer; not firing it");
            return;
        }

        await _storage.CreateJobAsync(job);

        await _storage.AddHistoryEntryAsync(
            id,
            new JobHistoryEntry
            {
                State = JobState.Enqueued,
                Timestamp = now,
                ServerName = _options.ServerName,
                Reason = $"Recurring job '{recurring.Id}' triggered",
            }
        );

        _logger?.Debug($"Recurring job '{recurring.Id}' enqueued as job {id}, next at {recurring.NextExecutionAt:O}");
    }
}
