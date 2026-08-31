using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Darkraise.Jobs.Cron;
using Darkraise.Jobs.Storage;

namespace Darkraise.Jobs.Client;

/// <summary>
/// Default implementation of <see cref="IJobClient"/>.
/// </summary>
public sealed class JobClient : IJobClient
{
    private readonly IJobStorage _storage;
    private readonly JobsOptions _options;
    private readonly IJobCancellationSignal? _cancellationSignal;

    /// <summary>
    /// Creates a new job client.
    /// </summary>
    /// <param name="storage">The job storage.</param>
    /// <param name="options">The jobs options.</param>
    /// <param name="cancellationSignal">Optional process-local cancellation signal.</param>
    public JobClient(IJobStorage storage, JobsOptions options, IJobCancellationSignal? cancellationSignal = null)
    {
        _storage = storage;
        _options = options;
        _cancellationSignal = cancellationSignal;
    }

    /// <inheritdoc />
    public Task<string> EnqueueAsync<TJob>()
        where TJob : IJob
    {
        return CreateJobAsync<TJob>(null, null, JobState.Enqueued, null, null);
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode(
        "Serializing job arguments uses reflection-based JSON; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Serializing job arguments uses reflection-based JSON which requires runtime code generation.")]
    public Task<string> EnqueueAsync<TJob, TArgs>(TArgs args)
        where TJob : IJob<TArgs>
    {
        var serializedArgs = JsonSerializer.Serialize(args, Constants.DefaultSerializerOptions);
        var argsTypeName = JobTypeResolver.GetArgsTypeName<TJob>();
        return CreateJobAsync<TJob>(argsTypeName, serializedArgs, JobState.Enqueued, null, null);
    }

    /// <inheritdoc />
    public Task<string> ScheduleAsync<TJob>(TimeSpan delay)
        where TJob : IJob
    {
        return ScheduleAsync<TJob>(DateTime.UtcNow + delay);
    }

    /// <inheritdoc />
    public Task<string> ScheduleAsync<TJob>(DateTime scheduledAt)
        where TJob : IJob
    {
        return CreateJobAsync<TJob>(null, null, JobState.Scheduled, scheduledAt, null);
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode(
        "Serializing job arguments uses reflection-based JSON; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Serializing job arguments uses reflection-based JSON which requires runtime code generation.")]
    public Task<string> ScheduleAsync<TJob, TArgs>(TArgs args, TimeSpan delay)
        where TJob : IJob<TArgs>
    {
        return ScheduleAsync<TJob, TArgs>(args, DateTime.UtcNow + delay);
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode(
        "Serializing job arguments uses reflection-based JSON; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Serializing job arguments uses reflection-based JSON which requires runtime code generation.")]
    public Task<string> ScheduleAsync<TJob, TArgs>(TArgs args, DateTime scheduledAt)
        where TJob : IJob<TArgs>
    {
        var serializedArgs = JsonSerializer.Serialize(args, Constants.DefaultSerializerOptions);
        var argsTypeName = JobTypeResolver.GetArgsTypeName<TJob>();
        return CreateJobAsync<TJob>(argsTypeName, serializedArgs, JobState.Scheduled, scheduledAt, null);
    }

    /// <inheritdoc />
    public async Task AddRecurringAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TJob>(
        string recurringJobId,
        string cronExpression
    )
        where TJob : IJob
    {
        var cron = CronExpression.Parse(cronExpression);
        var now = DateTime.UtcNow;

        var record = new RecurringJobRecord
        {
            Id = recurringJobId,
            JobTypeName = JobTypeResolver.GetTypeName<TJob>(),
            ArgsTypeName = JobTypeResolver.GetArgsTypeName<TJob>(),
            CronExpression = cronExpression,
            CreatedAt = now,
            NextExecutionAt = cron.GetNextOccurrence(now),
        };

        await _storage.UpsertRecurringJobAsync(record);
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode(
        "Serializing job arguments uses reflection-based JSON; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Serializing job arguments uses reflection-based JSON which requires runtime code generation.")]
    public async Task AddRecurringAsync<TJob, TArgs>(string recurringJobId, string cronExpression, TArgs args)
        where TJob : IJob<TArgs>
    {
        var cron = CronExpression.Parse(cronExpression);
        var now = DateTime.UtcNow;

        var record = new RecurringJobRecord
        {
            Id = recurringJobId,
            JobTypeName = JobTypeResolver.GetTypeName<TJob>(),
            ArgsTypeName = JobTypeResolver.GetArgsTypeName<TJob>(),
            SerializedArgs = JsonSerializer.Serialize(args, Constants.DefaultSerializerOptions),
            CronExpression = cronExpression,
            CreatedAt = now,
            NextExecutionAt = cron.GetNextOccurrence(now),
        };

        await _storage.UpsertRecurringJobAsync(record);
    }

    /// <inheritdoc />
    public Task<string> ContinueWithAsync<TJob>(string parentJobId)
        where TJob : IJob
    {
        return CreateJobAsync<TJob>(null, null, JobState.AwaitingParent, null, parentJobId);
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode(
        "Serializing job arguments uses reflection-based JSON; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Serializing job arguments uses reflection-based JSON which requires runtime code generation.")]
    public Task<string> ContinueWithAsync<TJob, TArgs>(string parentJobId, TArgs args)
        where TJob : IJob<TArgs>
    {
        var serializedArgs = JsonSerializer.Serialize(args, Constants.DefaultSerializerOptions);
        var argsTypeName = JobTypeResolver.GetArgsTypeName<TJob>();
        return CreateJobAsync<TJob>(argsTypeName, serializedArgs, JobState.AwaitingParent, null, parentJobId);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(string jobId)
    {
        var job = await _storage.GetJobAsync(jobId);
        if (job is null)
            return false;

        var expectedState = job.State;
        job.State = JobState.Deleted;
        job.CompletedAt = DateTime.UtcNow;
        if (!await _storage.UpdateJobAsync(job, expectedState))
            return false;

        await _storage.AddHistoryEntryAsync(
            jobId,
            new JobHistoryEntry
            {
                State = JobState.Deleted,
                Timestamp = DateTime.UtcNow,
                Reason = "Deleted by client",
            }
        );

        return true;
    }

    /// <inheritdoc />
    public async Task<bool> CancelAsync(string jobId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobId);

        var job = await _storage.GetJobAsync(jobId, cancellationToken);
        if (job is null)
            return false;

        if (job.State is JobState.Succeeded or JobState.Deleted or JobState.Cancelled)
            return false;

        var now = DateTime.UtcNow;
        var expectedState = job.State;

        if (job.State == JobState.Processing)
        {
            // The executor owns the terminal transition for a running job: it is the only
            // party that knows when the job actually stopped. Record the request so callers
            // can render a "cancelling" state, then signal the execution if it is local.
            job.CancellationRequestedAt = now;
            if (!await _storage.UpdateJobAsync(job, expectedState, cancellationToken))
                return false;

            await _storage.AddHistoryEntryAsync(
                jobId,
                new JobHistoryEntry
                {
                    State = JobState.Processing,
                    Timestamp = now,
                    ServerName = _options.ServerName,
                    Reason = "Cancellation requested",
                },
                cancellationToken
            );

            _cancellationSignal?.TryCancel(jobId);
            return true;
        }

        job.State = JobState.Cancelled;
        job.CancellationRequestedAt = now;
        job.CompletedAt = now;
        job.NextRetryAt = null;
        if (!await _storage.UpdateJobAsync(job, expectedState, cancellationToken))
            return false;

        await _storage.AddHistoryEntryAsync(
            jobId,
            new JobHistoryEntry
            {
                State = JobState.Cancelled,
                Timestamp = now,
                ServerName = _options.ServerName,
                Reason = "Cancelled by client",
            },
            cancellationToken
        );

        return true;
    }

    /// <inheritdoc />
    public async Task<bool> RequeueAsync(string jobId)
    {
        var job = await _storage.GetJobAsync(jobId);
        if (job is null)
            return false;

        if (job.State is not (JobState.Failed or JobState.Deleted or JobState.Cancelled))
            return false;

        var expectedState = job.State;
        job.State = JobState.Enqueued;
        job.StartedAt = null;
        job.CompletedAt = null;
        job.LastError = null;
        job.LastErrorStackTrace = null;
        job.NextRetryAt = null;
        job.CancellationRequestedAt = null;
        if (!await _storage.UpdateJobAsync(job, expectedState))
            return false;

        await _storage.AddHistoryEntryAsync(
            jobId,
            new JobHistoryEntry
            {
                State = JobState.Enqueued,
                Timestamp = DateTime.UtcNow,
                Reason = "Re-enqueued by client",
            }
        );

        return true;
    }

    /// <inheritdoc />
    public Task RemoveRecurringAsync(string recurringJobId)
    {
        return _storage.DeleteRecurringJobAsync(recurringJobId);
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode(
        "Resolves the recurring job type from its stored name via reflection; the job type must be preserved for trimming."
    )]
    public async Task<string> TriggerRecurringAsync(string recurringJobId)
    {
        var recurring =
            await _storage.GetRecurringJobAsync(recurringJobId)
            ?? throw new InvalidOperationException($"Recurring job '{recurringJobId}' not found.");

        var jobType =
            JobTypeResolver.ResolveType(recurring.JobTypeName)
            ?? throw new InvalidOperationException($"Cannot resolve job type: {recurring.JobTypeName}");

        var id = JobIdGenerator.NewId();
        var now = DateTime.UtcNow;
        var (maxRetries, timeoutSeconds, retryBaseDelaySeconds) = JobAttributeReader.Read(jobType, _options);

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
            RecurringJobId = recurringJobId,
        };

        await _storage.CreateJobAsync(job);

        await _storage.AddHistoryEntryAsync(
            id,
            new JobHistoryEntry
            {
                State = JobState.Enqueued,
                Timestamp = now,
                Reason = $"Triggered from recurring job '{recurringJobId}'",
            }
        );

        recurring.LastJobId = id;
        recurring.LastExecutedAt = now;
        await _storage.UpsertRecurringJobAsync(recurring);

        return id;
    }

    private async Task<string> CreateJobAsync<TJob>(
        string? argsTypeName,
        string? serializedArgs,
        JobState state,
        DateTime? scheduledAt,
        string? parentJobId
    )
        where TJob : IJob
    {
        var id = JobIdGenerator.NewId();
        var now = DateTime.UtcNow;
        var (maxRetries, timeoutSeconds, retryBaseDelaySeconds) = JobAttributeReader.Read(typeof(TJob), _options);

        var job = new JobRecord
        {
            Id = id,
            JobTypeName = JobTypeResolver.GetTypeName<TJob>(),
            ArgsTypeName = argsTypeName,
            SerializedArgs = serializedArgs,
            State = state,
            CreatedAt = now,
            ScheduledAt = scheduledAt,
            MaxRetries = maxRetries,
            TimeoutSeconds = timeoutSeconds,
            RetryBaseDelaySeconds = retryBaseDelaySeconds,
            ParentJobId = parentJobId,
        };

        await _storage.CreateJobAsync(job);

        await _storage.AddHistoryEntryAsync(
            id,
            new JobHistoryEntry
            {
                State = state,
                Timestamp = now,
                Reason = state switch
                {
                    JobState.Enqueued => "Enqueued by client",
                    JobState.Scheduled => $"Scheduled for {scheduledAt:O}",
                    JobState.AwaitingParent => $"Awaiting parent job '{parentJobId}'",
                    _ => null,
                },
            }
        );

        return id;
    }
}
