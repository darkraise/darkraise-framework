using Darkraise.Data;
using Darkraise.Logging;

namespace Darkraise.Jobs.Storage.Database;

/// <content>
/// The batches: <see cref="FetchAndEnqueueDueScheduledJobsAsync"/> and <see cref="RequeueAbandonedJobsAsync"/>.
/// </content>
public sealed partial class DatabaseJobStorage
{
    // One call reads and changes this many jobs at most; the jobs beyond them wait for the caller's next call.
    private const int BatchRows = 1000;

    /// <summary>
    /// Enqueues the scheduled jobs that are due at <paramref name="now"/>, earliest first and then by id, 1,000 at
    /// most: each becomes <see cref="JobState.Enqueued"/> through an update of its own, so that of several callers
    /// that read the same job only one returns it.
    /// </summary>
    /// <param name="now">The instant to compare with; it is truncated to the microsecond, as stored times are.</param>
    /// <param name="cancellationToken">
    /// Cancels the operation; the jobs enqueued before the cancellation stay enqueued.
    /// </param>
    /// <returns>
    /// The jobs this call enqueued, as read, with the values this call wrote. A job another caller enqueued first, or
    /// one rescheduled past <paramref name="now"/> since this call read it, is not among them, and due jobs beyond the
    /// first 1,000 wait for the next call.
    /// </returns>
    /// <remarks>
    /// The updates are not one transaction. When one of them fails after at least one job was enqueued, the call
    /// stops, logs a warning and returns the jobs enqueued so far; the next call finds the others. A job whose update
    /// failed with an unknown outcome may have been enqueued and is then not in the result. When the first update
    /// fails, its exception propagates.
    /// </remarks>
    public Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    )
    {
        DateTime stored = StoreValues.ToStored(now);
        return ChangeEachAsync(
            db => JobStatements.DueScheduled(db, stored),
            (db, job) => JobStatements.EnqueueScheduledAsync(db, job.Id, stored, cancellationToken),
            static job => job.State = JobState.Enqueued,
            cancellationToken
        );
    }

    /// <summary>
    /// Re-enqueues the <see cref="JobState.Processing"/> jobs whose last heartbeat, or their start time when they
    /// have none, is at or before <paramref name="abandonedBefore"/>, by id and 1,000 at most: each becomes
    /// <see cref="JobState.Enqueued"/>, with its start time, server name, cancellation request, claim and heartbeat
    /// cleared, through an update of its own that names the claim this call read.
    /// </summary>
    /// <param name="abandonedBefore">
    /// The latest heartbeat or start time at which a job counts as abandoned; it is truncated to the microsecond, as
    /// stored times are.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the operation; the jobs re-enqueued before the cancellation stay enqueued.
    /// </param>
    /// <returns>
    /// The jobs this call re-enqueued, as read, with the values this call wrote. A job whose claim was renewed, released
    /// or taken by another sweep since this call read it is not among them, and abandoned jobs beyond the first 1,000
    /// wait for the next call.
    /// </returns>
    /// <remarks>
    /// The updates are not one transaction. When one of them fails after at least one job was re-enqueued, the call
    /// stops, logs a warning and returns the jobs re-enqueued so far; the next call finds the others. A job whose
    /// update failed with an unknown outcome may have been re-enqueued and is then not in the result. When the first
    /// update fails, its exception propagates.
    /// </remarks>
    public Task<IReadOnlyList<JobRecord>> RequeueAbandonedJobsAsync(
        DateTime abandonedBefore,
        CancellationToken cancellationToken = default
    )
    {
        DateTime stored = StoreValues.ToStored(abandonedBefore);
        return ChangeEachAsync(
            db => JobStatements.Abandoned(db, stored),
            (db, job) => JobStatements.RequeueAsync(db, job.Id, job.ClaimId, stored, cancellationToken),
            static job =>
            {
                job.State = JobState.Enqueued;
                job.StartedAt = null;
                job.ServerName = null;
                job.CancellationRequestedAt = null;
                job.ClaimId = null;
                job.HeartbeatAt = null;
            },
            cancellationToken
        );
    }

    // Reads one bounded batch, then sends one conditional update per job, each on its own. `written` sets on a job
    // the values its update wrote. The update's condition does not cover the columns it leaves alone, so a returned
    // job is the row as read with those values, not a second read of the stored row.
    private async Task<IReadOnlyList<JobRecord>> ChangeEachAsync(
        Func<JobStorageContext, IQueryable<JobRow>> read,
        Func<JobStorageContext, JobRow, Task<int>> change,
        Action<JobRow> written,
        CancellationToken cancellationToken
    )
    {
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            List<JobRow> jobs = await read(db).Take(BatchRows).ToListAsync(cancellationToken).ConfigureAwait(false);
            var result = new List<JobRecord>(jobs.Count);
            foreach (JobRow job in jobs)
            {
                int affected;
                try
                {
                    affected = await change(db, job).ConfigureAwait(false);
                }
                // The caller's cancellation always propagates. Any other failure, a command timeout included, ends
                // the batch once a job was changed: the caller gets those jobs and writes their history entries.
                catch (Exception) when (result.Count > 0 && !cancellationToken.IsCancellationRequested)
                {
                    int changed = result.Count;
                    _logger?.Warning($"A batch stopped after {changed} rows were changed");
                    break;
                }

                // No row changed: another caller took the job, or it left the condition since the read.
                if (affected == 0)
                    continue;
                written(job);
                result.Add(RowMapping.ToRecord(job));
            }

            return result;
        }
    }
}
