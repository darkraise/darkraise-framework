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

    /// <summary>
    /// Creates a new job client.
    /// </summary>
    /// <param name="storage">The job storage.</param>
    /// <param name="options">The jobs options.</param>
    public JobClient(IJobStorage storage, JobsOptions options)
    {
        _storage = storage;
        _options = options;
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

        job.State = JobState.Deleted;
        job.CompletedAt = DateTime.UtcNow;
        await _storage.UpdateJobAsync(job);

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
    public async Task<bool> RequeueAsync(string jobId)
    {
        var job = await _storage.GetJobAsync(jobId);
        if (job is null)
            return false;

        if (job.State is not (JobState.Failed or JobState.Deleted))
            return false;

        job.State = JobState.Enqueued;
        job.StartedAt = null;
        job.CompletedAt = null;
        job.LastError = null;
        job.LastErrorStackTrace = null;
        job.NextRetryAt = null;
        await _storage.UpdateJobAsync(job);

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
        var (maxRetries, timeoutSeconds) = ReadJobAttributes(typeof(TJob));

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

    private (int maxRetries, int? timeoutSeconds) ReadJobAttributes(Type jobType)
    {
        var maxRetries = _options.MaxRetries;
        int? timeoutSeconds = (int?)_options.JobTimeout.TotalSeconds;

        var retryAttr = jobType.GetCustomAttributes(typeof(JobRetryAttribute), true).OfType<JobRetryAttribute>().FirstOrDefault();

        if (retryAttr is not null)
        {
            maxRetries = retryAttr.MaxRetries;
        }

        var timeoutAttr = jobType
            .GetCustomAttributes(typeof(JobTimeoutAttribute), true)
            .OfType<JobTimeoutAttribute>()
            .FirstOrDefault();

        if (timeoutAttr is not null)
        {
            timeoutSeconds = timeoutAttr.TimeoutSeconds;
        }

        return (maxRetries, timeoutSeconds);
    }
}
