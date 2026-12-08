namespace Darkraise.Jobs.Storage.Database;

/// <summary>
/// Copies between the Jobs records and the rows the database store maps. A row takes every time as
/// <see cref="StoreValues.ToStored(DateTime)"/> gives it, and a record takes every time with
/// <see cref="DateTimeKind.Utc"/>.
/// </summary>
internal static class RowMapping
{
    /// <summary>The row of <paramref name="record"/>, its two error texts cleaned.</summary>
    /// <param name="record">The job.</param>
    /// <param name="replaced">The number of characters <see cref="StoreValues.Clean"/> replaced.</param>
    public static JobRow ToRow(JobRecord record, out int replaced)
    {
        replaced = 0;
        return new JobRow
        {
            Id = record.Id,
            JobTypeName = record.JobTypeName,
            ArgsTypeName = record.ArgsTypeName,
            SerializedArgs = record.SerializedArgs,
            State = record.State,
            CreatedAt = StoreValues.ToStored(record.CreatedAt),
            ScheduledAt = StoreValues.ToStored(record.ScheduledAt),
            StartedAt = StoreValues.ToStored(record.StartedAt),
            CompletedAt = StoreValues.ToStored(record.CompletedAt),
            RetryCount = record.RetryCount,
            MaxRetries = record.MaxRetries,
            NextRetryAt = StoreValues.ToStored(record.NextRetryAt),
            LastError = StoreValues.Clean(record.LastError, ref replaced),
            LastErrorStackTrace = StoreValues.Clean(record.LastErrorStackTrace, ref replaced),
            ParentJobId = record.ParentJobId,
            RecurringJobId = record.RecurringJobId,
            ServerName = record.ServerName,
            TimeoutSeconds = record.TimeoutSeconds,
            RetryBaseDelaySeconds = record.RetryBaseDelaySeconds,
            CancellationRequestedAt = StoreValues.ToStored(record.CancellationRequestedAt),
            ClaimId = record.ClaimId,
            HeartbeatAt = StoreValues.ToStored(record.HeartbeatAt),
        };
    }

    /// <summary>The job of <paramref name="row"/>.</summary>
    public static JobRecord ToRecord(JobRow row) =>
        new()
        {
            Id = row.Id,
            JobTypeName = row.JobTypeName,
            ArgsTypeName = row.ArgsTypeName,
            SerializedArgs = row.SerializedArgs,
            State = row.State,
            CreatedAt = Utc(row.CreatedAt),
            ScheduledAt = Utc(row.ScheduledAt),
            StartedAt = Utc(row.StartedAt),
            CompletedAt = Utc(row.CompletedAt),
            RetryCount = row.RetryCount,
            MaxRetries = row.MaxRetries,
            NextRetryAt = Utc(row.NextRetryAt),
            LastError = row.LastError,
            LastErrorStackTrace = row.LastErrorStackTrace,
            ParentJobId = row.ParentJobId,
            RecurringJobId = row.RecurringJobId,
            ServerName = row.ServerName,
            TimeoutSeconds = row.TimeoutSeconds,
            RetryBaseDelaySeconds = row.RetryBaseDelaySeconds,
            CancellationRequestedAt = Utc(row.CancellationRequestedAt),
            ClaimId = row.ClaimId,
            HeartbeatAt = Utc(row.HeartbeatAt),
        };

    /// <summary>The row of <paramref name="record"/>; none of its texts is cleaned.</summary>
    public static RecurringJobRow ToRow(RecurringJobRecord record) =>
        new()
        {
            Id = record.Id,
            JobTypeName = record.JobTypeName,
            ArgsTypeName = record.ArgsTypeName,
            SerializedArgs = record.SerializedArgs,
            CronExpression = record.CronExpression,
            CreatedAt = StoreValues.ToStored(record.CreatedAt),
            LastExecutedAt = StoreValues.ToStored(record.LastExecutedAt),
            NextExecutionAt = StoreValues.ToStored(record.NextExecutionAt),
            LastJobId = record.LastJobId,
            LastJobState = record.LastJobState,
        };

    /// <summary>The recurring job of <paramref name="row"/>.</summary>
    public static RecurringJobRecord ToRecord(RecurringJobRow row) =>
        new()
        {
            Id = row.Id,
            JobTypeName = row.JobTypeName,
            ArgsTypeName = row.ArgsTypeName,
            SerializedArgs = row.SerializedArgs,
            CronExpression = row.CronExpression,
            CreatedAt = Utc(row.CreatedAt),
            LastExecutedAt = Utc(row.LastExecutedAt),
            NextExecutionAt = Utc(row.NextExecutionAt),
            LastJobId = row.LastJobId,
            LastJobState = row.LastJobState,
        };

    /// <summary>The history row of <paramref name="entry"/> for the job <paramref name="jobId"/>, its reason cleaned.</summary>
    /// <param name="jobId">The job the entry belongs to.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="replaced">The number of characters <see cref="StoreValues.Clean"/> replaced.</param>
    public static JobHistoryRow ToRow(string jobId, JobHistoryEntry entry, out int replaced)
    {
        replaced = 0;
        return new JobHistoryRow
        {
            JobId = jobId,
            State = entry.State,
            Timestamp = StoreValues.ToStored(entry.Timestamp),
            ServerName = entry.ServerName,
            Reason = StoreValues.Clean(entry.Reason, ref replaced),
            Duration = entry.Duration,
        };
    }

    /// <summary>The history entry of <paramref name="row"/>.</summary>
    public static JobHistoryEntry ToRecord(JobHistoryRow row) =>
        new()
        {
            State = row.State,
            Timestamp = Utc(row.Timestamp),
            ServerName = row.ServerName,
            Reason = row.Reason,
            Duration = row.Duration,
        };

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime? Utc(DateTime? value) => value is { } time ? Utc(time) : null;
}
