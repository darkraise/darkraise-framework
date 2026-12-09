using Darkraise.Data;
using Darkraise.Data.Drivers;

namespace Darkraise.Jobs.Storage.Database;

/// <content>The recurring jobs: <see cref="UpsertRecurringJobAsync"/> and the reads and the delete beside it.</content>
public sealed partial class DatabaseJobStorage
{
    private const int UpsertRounds = 3;

    private const string UniqueViolation = "23505";

    private const string UpsertGaveUp =
        "The recurring job could not be stored: other writers inserted and deleted its row on three attempts.";

    /// <summary>
    /// Stores a recurring job, replacing the one with the same id: an update by key and, when no row has the id, an
    /// insert. An insert that meets a concurrent insert of the same id starts over with the update, so concurrent
    /// calls for one new id store one row and none of them fails.
    /// </summary>
    /// <param name="recurringJob">The recurring job to store.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="recurringJob"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Other writers inserted and deleted the row between the update and the insert on three attempts.
    /// </exception>
    public async Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recurringJob);
        RecurringJobRow row = RowMapping.ToRow(recurringJob);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        for (int round = 0; round < UpsertRounds; round++)
        {
            // A context whose save failed keeps the row it could not insert, so every round has its own.
            JobStorageContext db = CreateContext();
            await using (db.ConfigureAwait(false))
            {
                if (await JobStatements.UpdateRecurringAsync(db, row, cancellationToken).ConfigureAwait(false) > 0)
                    return;
                db.Set<RecurringJobRow>().Add(row);
                try
                {
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return;
                }
                catch (DbUpdateException failure)
                    when (failure.InnerException is DatabaseServerException { SqlState: UniqueViolation }) { }
            }
        }
        throw new InvalidOperationException(UpsertGaveUp);
    }

    /// <summary>Reads a recurring job by its id.</summary>
    /// <param name="recurringJobId">The recurring job's id.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The recurring job, or null when none has the id.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="recurringJobId"/> is null.</exception>
    public async Task<RecurringJobRecord?> GetRecurringJobAsync(
        string recurringJobId,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(recurringJobId);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            RecurringJobRow? row = await db.Set<RecurringJobRow>()
                .AsNoTracking()
                .Where(recurring => recurring.Id == recurringJobId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            return row is null ? null : RowMapping.ToRecord(row);
        }
    }

    /// <summary>Reads every recurring job, by id.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The recurring jobs.</returns>
    public async Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default)
    {
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            List<RecurringJobRow> rows = await db.Set<RecurringJobRow>()
                .AsNoTracking()
                .OrderBy(recurring => recurring.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return rows.ConvertAll(RowMapping.ToRecord);
        }
    }

    /// <summary>Deletes a recurring job by its id. Deleting one that does not exist does nothing.</summary>
    /// <param name="recurringJobId">The recurring job's id.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="recurringJobId"/> is null.</exception>
    public async Task DeleteRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recurringJobId);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            await db.Set<RecurringJobRow>()
                .Where(recurring => recurring.Id == recurringJobId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
