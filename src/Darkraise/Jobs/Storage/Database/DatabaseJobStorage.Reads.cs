using Darkraise.Data;

namespace Darkraise.Jobs.Storage.Database;

/// <content>
/// The reads, the statistics and the history: <see cref="GetJobsByStateAsync"/>, <see cref="GetStatisticsAsync"/> and
/// <see cref="GetJobHistoryAsync"/> among them.
/// </content>
public sealed partial class DatabaseJobStorage
{
    /// <summary>
    /// Reads one page of the jobs in a state, newest first by creation time, then by id descending.
    /// </summary>
    /// <param name="state">The state to read.</param>
    /// <param name="skip">The jobs to skip; a negative number is 0.</param>
    /// <param name="take">The most jobs to return; zero or less returns an empty list without reaching the database.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The jobs of the page.</returns>
    public Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(
        JobState state,
        int skip = 0,
        int take = 50,
        CancellationToken cancellationToken = default
    )
    {
        if (take <= 0)
            return Task.FromResult<IReadOnlyList<JobRecord>>([]);
        int skipped = Math.Max(skip, 0);
        return ReadJobsAsync(
            db =>
                db.Set<JobRow>()
                    .AsNoTracking()
                    .Where(job => job.State == state)
                    .OrderByDescending(job => job.CreatedAt)
                    .ThenByDescending(job => job.Id)
                    .Skip(skipped)
                    .Take(take),
            cancellationToken
        );
    }

    /// <summary>Reads the scheduled jobs due at <paramref name="now"/>, earliest first, then by id.</summary>
    /// <param name="now">The instant to compare with; it is truncated to the microsecond, as stored times are.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The scheduled jobs whose time is at or before <paramref name="now"/>.</returns>
    public Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(DateTime now, CancellationToken cancellationToken = default)
    {
        DateTime stored = StoreValues.ToStored(now);
        return ReadJobsAsync(db => JobStatements.DueScheduled(db, stored), cancellationToken);
    }

    /// <summary>
    /// Reads the failed jobs whose retry time is at or before <paramref name="now"/> and that have a retry left,
    /// earliest first, then by id.
    /// </summary>
    /// <param name="now">The instant to compare with; it is truncated to the microsecond, as stored times are.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The jobs ready for a retry.</returns>
    public Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(DateTime now, CancellationToken cancellationToken = default)
    {
        DateTime stored = StoreValues.ToStored(now);
        return ReadJobsAsync(db => JobStatements.ReadyForRetry(db, stored), cancellationToken);
    }

    /// <summary>Reads the jobs that wait for a parent job, by id.</summary>
    /// <param name="parentJobId">The parent job's id.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The jobs in the state <see cref="JobState.AwaitingParent"/> whose parent is the job.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="parentJobId"/> is null.</exception>
    public Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(string parentJobId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parentJobId);
        return ReadJobsAsync(
            db =>
                db.Set<JobRow>()
                    .AsNoTracking()
                    .Where(job => job.ParentJobId == parentJobId && job.State == JobState.AwaitingParent)
                    .OrderBy(job => job.Id),
            cancellationToken
        );
    }

    /// <summary>
    /// Counts the jobs of each state and the recurring jobs. The two counts are two statements, not one snapshot.
    /// </summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The counts.</returns>
    public async Task<JobStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default)
    {
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            List<StateCount> states = await db.Set<JobRow>()
                .AsNoTracking()
                .GroupBy(job => job.State)
                .Select(group => new StateCount(group.Key, group.LongCount()))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var statistics = new JobStatistics
            {
                Recurring = await db.Set<RecurringJobRow>().LongCountAsync(cancellationToken).ConfigureAwait(false),
            };
            foreach (StateCount count in states)
            {
                switch (count.State)
                {
                    case JobState.Enqueued:
                        statistics.Enqueued = count.Count;
                        break;
                    case JobState.Processing:
                        statistics.Processing = count.Count;
                        break;
                    case JobState.Scheduled:
                        statistics.Scheduled = count.Count;
                        break;
                    case JobState.Succeeded:
                        statistics.Succeeded = count.Count;
                        break;
                    case JobState.Failed:
                        statistics.Failed = count.Count;
                        break;
                    case JobState.Deleted:
                        statistics.Deleted = count.Count;
                        break;
                    case JobState.AwaitingParent:
                        statistics.AwaitingParent = count.Count;
                        break;
                    case JobState.Cancelled:
                        statistics.Cancelled = count.Count;
                        break;
                }
            }
            return statistics;
        }
    }

    /// <summary>
    /// Adds an entry to a job's history. U+0000 and lone surrogates in its reason are stored as U+FFFD. The job need
    /// not exist, and the store keeps every entry: it has no cap per job.
    /// </summary>
    /// <param name="jobId">The job's id.</param>
    /// <param name="entry">The entry to add.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="jobId"/> or <paramref name="entry"/> is null.</exception>
    public async Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        ArgumentNullException.ThrowIfNull(entry);
        JobHistoryRow row = RowMapping.ToRow(jobId, entry, out int replaced);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            db.Set<JobHistoryRow>().Add(row);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        LogReplaced(replaced);
    }

    /// <summary>Reads a job's history in the order its entries were added.</summary>
    /// <param name="jobId">The job's id.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The entries; empty when the job has none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="jobId"/> is null.</exception>
    public async Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(
        string jobId,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(jobId);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            List<JobHistoryRow> rows = await db.Set<JobHistoryRow>()
                .AsNoTracking()
                .Where(entry => entry.JobId == jobId)
                .OrderBy(entry => entry.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return rows.ConvertAll(RowMapping.ToRecord);
        }
    }

    private async Task<IReadOnlyList<JobRecord>> ReadJobsAsync(
        Func<JobStorageContext, IQueryable<JobRow>> query,
        CancellationToken cancellationToken
    )
    {
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            List<JobRow> rows = await query(db).ToListAsync(cancellationToken).ConfigureAwait(false);
            return rows.ConvertAll(RowMapping.ToRecord);
        }
    }

    private sealed record StateCount(JobState State, long Count);
}
