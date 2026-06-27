using System.Diagnostics.CodeAnalysis;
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
    private Task? _schedulerTask;

    public RecurringJobScheduler(IJobStorage storage, JobsOptions options, ISimpleLogger? logger)
    {
        _storage = storage;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Starts the recurring job scheduler background loop.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    [RequiresUnreferencedCode(
        "Resolves recurring job types from their stored names via reflection; the job types must be preserved for trimming."
    )]
    public void Start(CancellationToken cancellationToken)
    {
        _schedulerTask = RunAsync(cancellationToken);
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

    [RequiresUnreferencedCode(
        "Resolves recurring job types from their stored names via reflection; the job types must be preserved for trimming."
    )]
    private async Task RunAsync(CancellationToken cancellationToken)
    {
        _logger?.Debug("Recurring job scheduler started");

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.UtcNow;
                var recurringJobs = await _storage.GetAllRecurringJobsAsync();

                foreach (var recurring in recurringJobs)
                {
                    if (recurring.NextExecutionAt.HasValue && recurring.NextExecutionAt.Value <= now)
                    {
                        await EnqueueRecurringJobAsync(recurring, now);
                    }
                }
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

    [RequiresUnreferencedCode(
        "Resolves recurring job types from their stored names via reflection; the job types must be preserved for trimming."
    )]
    private async Task EnqueueRecurringJobAsync(RecurringJobRecord recurring, DateTime now)
    {
        var jobType = JobTypeResolver.ResolveType(recurring.JobTypeName);
        if (jobType is null)
        {
            _logger?.Warning($"Cannot resolve job type for recurring job '{recurring.Id}': {recurring.JobTypeName}");
            return;
        }

        var id = JobIdGenerator.NewId();
        var (maxRetries, timeoutSeconds) = ReadJobAttributes(jobType);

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
            RecurringJobId = recurring.Id,
        };

        // Update NextExecutionAt BEFORE enqueuing so that concurrent poll cycles
        // see the advanced timestamp and do not double-fire this recurring job.
        if (CronExpression.TryParse(recurring.CronExpression, out var cron) && cron is not null)
        {
            recurring.NextExecutionAt = cron.GetNextOccurrence(now);
        }

        recurring.LastExecutedAt = now;
        recurring.LastJobId = id;
        recurring.LastJobState = JobState.Enqueued;
        await _storage.UpsertRecurringJobAsync(recurring);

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

    private (int maxRetries, int? timeoutSeconds) ReadJobAttributes(Type jobType)
    {
        var maxRetries = _options.MaxRetries;
        int? timeoutSeconds = null;

        var retryAttr = jobType.GetCustomAttributes(typeof(JobRetryAttribute), true).OfType<JobRetryAttribute>().FirstOrDefault();

        if (retryAttr is not null)
            maxRetries = retryAttr.MaxRetries;

        var timeoutAttr = jobType
            .GetCustomAttributes(typeof(JobTimeoutAttribute), true)
            .OfType<JobTimeoutAttribute>()
            .FirstOrDefault();

        if (timeoutAttr is not null)
            timeoutSeconds = timeoutAttr.TimeoutSeconds;

        return (maxRetries, timeoutSeconds);
    }
}
