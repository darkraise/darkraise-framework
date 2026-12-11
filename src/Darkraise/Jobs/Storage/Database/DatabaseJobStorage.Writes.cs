using System.Data;
using Darkraise.Data;

namespace Darkraise.Jobs.Storage.Database;

/// <content>
/// The conditional writes: <see cref="UpdateJobAsync"/>, <see cref="RenewClaimAsync"/> and
/// <see cref="TryAdvanceRecurringJobAsync"/>.
/// </content>
public sealed partial class DatabaseJobStorage
{
    /// <summary>
    /// Stores every value of <paramref name="job"/> but its id, only while the stored job is in
    /// <paramref name="expectedState"/> and carries the claim on <paramref name="job"/>, so a worker that lost its
    /// claim cannot complete the job. A job that is not <see cref="JobState.Processing"/> afterwards loses its claim, in
    /// the database and on <paramref name="job"/>. One that stays <see cref="JobState.Processing"/> keeps the later of
    /// the stored and the given heartbeat, which <paramref name="job"/> then carries.
    /// </summary>
    /// <param name="job">The job with its new values.</param>
    /// <param name="expectedState">The state the caller read.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>
    /// True when the job was stored; false, with <paramref name="job"/> unchanged, when no job has the id, or the
    /// stored job has another state or another claim.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="job"/> is null.</exception>
    public async Task<bool> UpdateJobAsync(JobRecord job, JobState expectedState, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        JobRow row = RowMapping.ToRow(job, out int replaced);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        if (row.State == JobState.Processing)
        {
            (bool updated, DateTime? heartbeatAt) = await UpdateProcessingAsync(row, expectedState, cancellationToken)
                .ConfigureAwait(false);
            if (!updated)
                return false;
            job.HeartbeatAt = heartbeatAt;
        }
        else
        {
            JobStorageContext db = CreateContext();
            await using (db.ConfigureAwait(false))
            {
                if (await JobStatements.UpdateJobAsync(db, row, expectedState, cancellationToken).ConfigureAwait(false) == 0)
                    return false;
            }
            job.ClaimId = null;
            job.HeartbeatAt = null;
        }
        LogReplaced(replaced);
        return true;
    }

    /// <summary>
    /// Records <paramref name="now"/> as the heartbeat of a job this caller is processing, in the database and on
    /// <paramref name="job"/>, and writes nothing else.
    /// </summary>
    /// <param name="job">The job as the claiming server fetched it.</param>
    /// <param name="now">The time of the heartbeat; it is stored as a UTC instant truncated to the microsecond.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>
    /// True when the claim was renewed; false, with <paramref name="job"/> unchanged, when no job has the id, or the
    /// stored job is not <see cref="JobState.Processing"/> or carries another claim.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="job"/> is null.</exception>
    public async Task<bool> RenewClaimAsync(JobRecord job, DateTime now, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        DateTime heartbeatAt = StoreValues.ToStored(now);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            if (
                await JobStatements.RenewAsync(db, job.Id, job.ClaimId, heartbeatAt, cancellationToken).ConfigureAwait(false) == 0
            )
                return false;
        }
        job.HeartbeatAt = heartbeatAt;
        return true;
    }

    /// <summary>
    /// Stores every value of <paramref name="recurringJob"/> but its id, only while the stored recurring job's next
    /// execution time still equals <paramref name="expectedNextExecutionAt"/> (a null matching a stored null), so that
    /// of two schedulers that read one due occurrence only one advances it.
    /// </summary>
    /// <param name="recurringJob">The recurring job with its advanced values.</param>
    /// <param name="expectedNextExecutionAt">The next execution time the caller read; it is compared as it is stored.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>
    /// True when the recurring job was stored; false, with nothing written, when none has the id or another writer
    /// changed its next execution time.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="recurringJob"/> is null.</exception>
    public async Task<bool> TryAdvanceRecurringJobAsync(
        RecurringJobRecord recurringJob,
        DateTime? expectedNextExecutionAt,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(recurringJob);
        RecurringJobRow row = RowMapping.ToRow(recurringJob);
        DateTime? expected = StoreValues.ToStored(expectedNextExecutionAt);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
            return await JobStatements.AdvanceRecurringAsync(db, row, expected, cancellationToken).ConfigureAwait(false) > 0;
    }

    // The heartbeat a Processing job keeps is the later of the stored and the given one, which only the server knows.
    // It is read back in the update's own transaction, where the row is still locked, so the value read is the value
    // written.
    private async Task<(bool Updated, DateTime? HeartbeatAt)> UpdateProcessingAsync(
        JobRow row,
        JobState expectedState,
        CancellationToken cancellationToken
    )
    {
        string id = row.Id;
        JobStorageContext strategyOwner = CreateContext();
        await using (strategyOwner.ConfigureAwait(false))
        {
            return await strategyOwner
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
                                DateTime? heartbeatAt = null;
                                bool updated =
                                    await JobStatements
                                        .UpdateJobAsync(db, row, expectedState, attemptCancellation)
                                        .ConfigureAwait(false) > 0;
                                if (updated)
                                {
                                    heartbeatAt = await db.Set<JobRow>()
                                        .AsNoTracking()
                                        .Where(job => job.Id == id)
                                        .Select(job => job.HeartbeatAt)
                                        .SingleAsync(attemptCancellation)
                                        .ConfigureAwait(false);
                                }
                                await transaction.CommitAsync(attemptCancellation).ConfigureAwait(false);
                                return (
                                    updated,
                                    heartbeatAt is { } stored ? DateTime.SpecifyKind(stored, DateTimeKind.Utc) : (DateTime?)null
                                );
                            }
                        }
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
    }
}
