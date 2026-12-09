using System.Data;
using Darkraise.Data;

namespace Darkraise.Jobs.Storage.Database;

/// <content>
/// The purge: <see cref="PurgeJobsAsync"/>.
/// </content>
public sealed partial class DatabaseJobStorage
{
    // One transaction deletes this many jobs at most; the purge goes on with the next batch.
    private const int PurgeBatchRows = 1000;

    /// <summary>
    /// Deletes the finished jobs that are old enough, with their history: a <see cref="JobState.Succeeded"/> or
    /// <see cref="JobState.Cancelled"/> job completed before <paramref name="completedBefore"/>, a
    /// <see cref="JobState.Failed"/> job completed before <paramref name="failedBefore"/>, and every
    /// <see cref="JobState.Deleted"/> job. The jobs go by id in batches of 1,000, each batch one transaction that
    /// deletes the jobs and then the history entries of those that are gone.
    /// </summary>
    /// <param name="completedBefore">
    /// The time before which a succeeded or cancelled job is purged; it is truncated to the microsecond, as stored
    /// times are.
    /// </param>
    /// <param name="failedBefore">
    /// The time before which a failed job is purged; it is truncated to the microsecond, as stored times are.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the operation; the batches committed before the cancellation stay deleted.
    /// </param>
    /// <returns>The number of jobs deleted.</returns>
    /// <remarks>
    /// A job that left the condition after its batch was read, one enqueued again for example, keeps its row and its
    /// history. History entries whose job <see cref="DeleteJobAsync"/> removed, or that were written after their job
    /// was purged, are kept. The purge ends at the first batch that deletes no job, and a failed batch ends it with
    /// its exception: the batches committed before it stay deleted and the next call takes the rest.
    /// </remarks>
    public async Task<int> PurgeJobsAsync(
        DateTime completedBefore,
        DateTime failedBefore,
        CancellationToken cancellationToken = default
    )
    {
        DateTime completed = StoreValues.ToStored(completedBefore);
        DateTime failed = StoreValues.ToStored(failedBefore);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext reading = CreateContext();
        await using (reading.ConfigureAwait(false))
        {
            int purged = 0;
            while (true)
            {
                string[] ids = await JobStatements
                    .PurgeCandidates(reading, completed, failed)
                    .Take(PurgeBatchRows)
                    .ToArrayAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (ids.Length == 0)
                    return purged;

                int deleted = await PurgeBatchAsync(reading, ids, completed, failed, cancellationToken).ConfigureAwait(false);
                // Every job of the batch left the condition since the read. Ending here keeps jobs that leave it
                // again and again from holding the purge in this loop.
                if (deleted == 0)
                    return purged;
                purged += deleted;
            }
        }
    }

    // The second delete names the batch's ids again, so it removes the history of the jobs the first one deleted and
    // leaves that of a job that still has its row. A replayed attempt deletes what is still there, and the count
    // returned is the committed attempt's.
    private Task<int> PurgeBatchAsync(
        JobStorageContext strategyOwner,
        string[] ids,
        DateTime completedBefore,
        DateTime failedBefore,
        CancellationToken cancellationToken
    ) =>
        strategyOwner
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(
                async attemptCancellation =>
                {
                    // A transaction that may be replayed has a context of its own on every attempt.
                    JobStorageContext db = CreateContext();
                    await using (db.ConfigureAwait(false))
                    {
                        IDbContextTransaction transaction = await db
                            .Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, attemptCancellation)
                            .ConfigureAwait(false);
                        await using (transaction.ConfigureAwait(false))
                        {
                            int jobs = await JobStatements
                                .DeletePurgedJobsAsync(db, ids, completedBefore, failedBefore, attemptCancellation)
                                .ConfigureAwait(false);
                            await JobStatements.DeleteHistoryWithoutJobAsync(db, ids, attemptCancellation).ConfigureAwait(false);
                            await transaction.CommitAsync(attemptCancellation).ConfigureAwait(false);
                            return jobs;
                        }
                    }
                },
                cancellationToken
            );
}
