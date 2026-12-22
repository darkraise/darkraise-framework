using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;

namespace Darkraise.Jobs.Storage.Database;

/// <summary>
/// The database job store's conditional writes and bounded reads, each one LINQ statement. A conditional write filters
/// one table by a plain predicate, so the data module writes it in the direct form and the server checks the predicate
/// again against the newest version of a row another transaction changed.
/// </summary>
[Experimental("DRDATA001")]
internal static class JobStatements
{
    public static Task<int> UpdateJobAsync(
        JobStorageContext db,
        JobRow values,
        JobState expected,
        CancellationToken cancellationToken
    )
    {
        string id = values.Id;
        string? claimId = values.ClaimId;
        IQueryable<JobRow> held = db.Set<JobRow>().Where(job => job.Id == id && job.State == expected && job.ClaimId == claimId);
        if (values.State != JobState.Processing)
        {
            return held.ExecuteUpdateAsync(
                set =>
                    SetJob(set, values)
                        .SetProperty(job => job.ClaimId, (string?)null)
                        .SetProperty(job => job.HeartbeatAt, (DateTime?)null),
                cancellationToken
            );
        }

        DateTime? heartbeat = values.HeartbeatAt;
        return held.ExecuteUpdateAsync(
            set =>
                SetJob(set, values)
                    .SetProperty(job => job.ClaimId, claimId)
                    .SetProperty(
                        job => job.HeartbeatAt,
                        job => job.HeartbeatAt == null || job.HeartbeatAt < heartbeat ? heartbeat : job.HeartbeatAt
                    ),
            cancellationToken
        );
    }

    public static Task<int> ClaimAsync(
        JobStorageContext db,
        string id,
        int retryCount,
        DateTime now,
        string serverName,
        string claimId,
        CancellationToken cancellationToken
    ) =>
        db.Set<JobRow>()
            .Where(job => job.Id == id && job.State == JobState.Enqueued && job.RetryCount == retryCount)
            .ExecuteUpdateAsync(
                set =>
                    set.SetProperty(job => job.State, JobState.Processing)
                        .SetProperty(job => job.StartedAt, (DateTime?)now)
                        .SetProperty(job => job.ServerName, serverName)
                        .SetProperty(job => job.ClaimId, claimId)
                        .SetProperty(job => job.HeartbeatAt, (DateTime?)now),
                cancellationToken
            );

    public static Task<int> RenewAsync(
        JobStorageContext db,
        string id,
        string? claimId,
        DateTime now,
        CancellationToken cancellationToken
    ) =>
        db.Set<JobRow>()
            .Where(job => job.Id == id && job.State == JobState.Processing && job.ClaimId == claimId)
            .ExecuteUpdateAsync(set => set.SetProperty(job => job.HeartbeatAt, (DateTime?)now), cancellationToken);

    public static Task<int> EnqueueScheduledAsync(
        JobStorageContext db,
        string id,
        DateTime now,
        CancellationToken cancellationToken
    ) =>
        db.Set<JobRow>()
            .Where(job => job.Id == id && job.State == JobState.Scheduled && job.ScheduledAt <= now)
            .ExecuteUpdateAsync(set => set.SetProperty(job => job.State, JobState.Enqueued), cancellationToken);

    public static Task<int> UpdateRecurringAsync(
        JobStorageContext db,
        RecurringJobRow values,
        CancellationToken cancellationToken
    )
    {
        string id = values.Id;
        return db.Set<RecurringJobRow>()
            .Where(recurring => recurring.Id == id)
            .ExecuteUpdateAsync(set => SetRecurring(set, values), cancellationToken);
    }

    public static Task<int> AdvanceRecurringAsync(
        JobStorageContext db,
        RecurringJobRow values,
        DateTime? expectedNext,
        CancellationToken cancellationToken
    )
    {
        string id = values.Id;
        return db.Set<RecurringJobRow>()
            .Where(recurring => recurring.Id == id && recurring.NextExecutionAt == expectedNext)
            .ExecuteUpdateAsync(set => SetRecurring(set, values), cancellationToken);
    }

    public static Task<int> RequeueAsync(
        JobStorageContext db,
        string id,
        string? claimId,
        DateTime before,
        CancellationToken cancellationToken
    ) =>
        db.Set<JobRow>()
            .Where(job =>
                job.Id == id
                && job.State == JobState.Processing
                && job.ClaimId == claimId
                && (job.HeartbeatAt ?? job.StartedAt) <= before
            )
            .ExecuteUpdateAsync(
                set =>
                    set.SetProperty(job => job.State, JobState.Enqueued)
                        .SetProperty(job => job.StartedAt, (DateTime?)null)
                        .SetProperty(job => job.ServerName, (string?)null)
                        .SetProperty(job => job.CancellationRequestedAt, (DateTime?)null)
                        .SetProperty(job => job.ClaimId, (string?)null)
                        .SetProperty(job => job.HeartbeatAt, (DateTime?)null),
                cancellationToken
            );

    public static Task<int> DeletePurgedJobsAsync(
        JobStorageContext db,
        string[] ids,
        DateTime completedBefore,
        DateTime failedBefore,
        CancellationToken cancellationToken
    ) =>
        db.Set<JobRow>()
            .Where(job => ids.Contains(job.Id))
            .Where(Purgeable(completedBefore, failedBefore))
            .ExecuteDeleteAsync(cancellationToken);

    public static Task<int> DeleteHistoryWithoutJobAsync(JobStorageContext db, string[] ids, CancellationToken cancellationToken)
    {
        IQueryable<JobRow> jobs = db.Set<JobRow>();
        return db.Set<JobHistoryRow>()
            .Where(entry => ids.Contains(entry.JobId) && !jobs.Any(job => job.Id == entry.JobId))
            .ExecuteDeleteAsync(cancellationToken);
    }

    public static IQueryable<JobRow> OldestEnqueued(JobStorageContext db, int take) =>
        db.Set<JobRow>()
            .AsNoTracking()
            .Where(job => job.State == JobState.Enqueued)
            .OrderBy(job => job.CreatedAt)
            .ThenBy(job => job.Id)
            .Take(take);

    public static IQueryable<JobRow> DueScheduled(JobStorageContext db, DateTime now) =>
        db.Set<JobRow>()
            .AsNoTracking()
            .Where(job => job.State == JobState.Scheduled && job.ScheduledAt <= now)
            .OrderBy(job => job.ScheduledAt)
            .ThenBy(job => job.Id);

    public static IQueryable<JobRow> ReadyForRetry(JobStorageContext db, DateTime now) =>
        db.Set<JobRow>()
            .AsNoTracking()
            .Where(job => job.State == JobState.Failed && job.NextRetryAt <= now && job.RetryCount < job.MaxRetries)
            .OrderBy(job => job.NextRetryAt)
            .ThenBy(job => job.Id);

    public static IQueryable<JobRow> Abandoned(JobStorageContext db, DateTime before) =>
        db.Set<JobRow>()
            .AsNoTracking()
            .Where(job => job.State == JobState.Processing && (job.HeartbeatAt ?? job.StartedAt) <= before)
            .OrderBy(job => job.Id);

    public static IQueryable<string> PurgeCandidates(JobStorageContext db, DateTime completedBefore, DateTime failedBefore) =>
        db.Set<JobRow>()
            .AsNoTracking()
            .Where(Purgeable(completedBefore, failedBefore))
            .OrderBy(job => job.Id)
            .Select(job => job.Id);

    private static Expression<Func<JobRow, bool>> Purgeable(DateTime completedBefore, DateTime failedBefore) =>
        job =>
            (job.State == JobState.Succeeded && job.CompletedAt < completedBefore)
            || (job.State == JobState.Failed && job.CompletedAt < failedBefore)
            || (job.State == JobState.Cancelled && job.CompletedAt < completedBefore)
            || job.State == JobState.Deleted;

    private static UpdateSettersBuilder<JobRow> SetJob(UpdateSettersBuilder<JobRow> set, JobRow values) =>
        set.SetProperty(job => job.JobTypeName, values.JobTypeName)
            .SetProperty(job => job.ArgsTypeName, values.ArgsTypeName)
            .SetProperty(job => job.SerializedArgs, values.SerializedArgs)
            .SetProperty(job => job.State, values.State)
            .SetProperty(job => job.CreatedAt, values.CreatedAt)
            .SetProperty(job => job.ScheduledAt, values.ScheduledAt)
            .SetProperty(job => job.StartedAt, values.StartedAt)
            .SetProperty(job => job.CompletedAt, values.CompletedAt)
            .SetProperty(job => job.RetryCount, values.RetryCount)
            .SetProperty(job => job.MaxRetries, values.MaxRetries)
            .SetProperty(job => job.NextRetryAt, values.NextRetryAt)
            .SetProperty(job => job.LastError, values.LastError)
            .SetProperty(job => job.LastErrorStackTrace, values.LastErrorStackTrace)
            .SetProperty(job => job.ParentJobId, values.ParentJobId)
            .SetProperty(job => job.RecurringJobId, values.RecurringJobId)
            .SetProperty(job => job.ServerName, values.ServerName)
            .SetProperty(job => job.TimeoutSeconds, values.TimeoutSeconds)
            .SetProperty(job => job.RetryBaseDelaySeconds, values.RetryBaseDelaySeconds)
            .SetProperty(job => job.CancellationRequestedAt, values.CancellationRequestedAt);

    private static UpdateSettersBuilder<RecurringJobRow> SetRecurring(
        UpdateSettersBuilder<RecurringJobRow> set,
        RecurringJobRow values
    ) =>
        set.SetProperty(recurring => recurring.JobTypeName, values.JobTypeName)
            .SetProperty(recurring => recurring.ArgsTypeName, values.ArgsTypeName)
            .SetProperty(recurring => recurring.SerializedArgs, values.SerializedArgs)
            .SetProperty(recurring => recurring.CronExpression, values.CronExpression)
            .SetProperty(recurring => recurring.CreatedAt, values.CreatedAt)
            .SetProperty(recurring => recurring.LastExecutedAt, values.LastExecutedAt)
            .SetProperty(recurring => recurring.NextExecutionAt, values.NextExecutionAt)
            .SetProperty(recurring => recurring.LastJobId, values.LastJobId)
            .SetProperty(recurring => recurring.LastJobState, values.LastJobState);
}
