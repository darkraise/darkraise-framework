using System.Diagnostics.CodeAnalysis;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Logging;

namespace Darkraise.Jobs.Storage.Database;

/// <summary>
/// A job store that keeps its jobs in a database through the data module. It owns no connection source and is not
/// disposable: every operation builds its own <see cref="JobStorageContext"/>, so the store is safe for concurrent
/// calls and several servers can share one database.
/// </summary>
/// <remarks>
/// On PostgreSQL the database's default isolation level must be READ COMMITTED, PostgreSQL's own; on MySQL its default,
/// REPEATABLE READ, is accepted; on SQL Server the database should have <c>READ_COMMITTED_SNAPSHOT</c> on, without which
/// concurrent claims deadlock and have to be retried. A database failure propagates as the data module throws it, and
/// <see cref="OperationCanceledException"/> is never wrapped. Before its first operation the store checks once that the
/// tables are its own: over tables of the same names without its claim columns every operation throws
/// <see cref="InvalidOperationException"/> and changes nothing.
/// </remarks>
[Experimental("DRDATA001")]
public sealed partial class DatabaseJobStorage : IJobStorage
{
    private const string NotThisStoresTables =
        "The job tables in this database lack the ClaimId and HeartbeatAt columns, so DatabaseJobStorage did not create "
        + "them (Darkraise.Jobs.EFCore creates tables of the same names). Set DatabaseJobStorageOptions.TablePrefix or "
        + "Schema to give this store its own tables.";

    private readonly DbContextOptions<JobStorageContext> _options;
    private readonly string _tablePrefix;
    private readonly string? _schema;
    private readonly bool _autoCreateTables;
    private readonly ISimpleLogger? _logger;
    private readonly TimeProvider _timeProvider;

    private readonly Lock _firstUseLock = new();

    // The first-use check in flight. It completes when the check ends and never faults: a failure belongs to the
    // caller that ran the check, and a waiting caller runs the next one.
    private Task? _firstUse;
    private volatile bool _entered;

    /// <summary>
    /// Creates a store over the database <paramref name="options"/> name. The options are kept as the host built
    /// them: the store adds neither retries (<c>EnableRetryOnFailure</c>) nor a logger, which a store registered with
    /// <c>UseDatabaseStorage</c> gets. A store built here has no <c>Jobs.Storage</c> logger either, so a batch that
    /// stopped midway shows only as the failed command its context logs, and only when the options set
    /// <c>UseLogger</c>.
    /// </summary>
    /// <param name="options">The data module's options; they name the provider and the connection.</param>
    /// <param name="storageOptions">
    /// The table names and whether the store creates its tables; null is the defaults. The values are copied, so a
    /// later change to the instance does not reach the store.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    public DatabaseJobStorage(DbContextOptions<JobStorageContext> options, DatabaseJobStorageOptions? storageOptions = null)
        : this(options, storageOptions, null, TimeProvider.System) { }

    internal DatabaseJobStorage(
        DbContextOptions<JobStorageContext> options,
        DatabaseJobStorageOptions? storageOptions,
        ISimpleLogger? logger,
        TimeProvider timeProvider
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _options = options;
        _tablePrefix = storageOptions?.TablePrefix ?? "";
        _schema = string.IsNullOrEmpty(storageOptions?.Schema) ? null : storageOptions.Schema;
        _autoCreateTables = storageOptions?.AutoCreateTables ?? false;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Creates the store's three tables, with their keys and indexes and the schema the options name, when none of
    /// them exists; the data module's rules for schema creation apply. A store with
    /// <see cref="DatabaseJobStorageOptions.AutoCreateTables"/> does the same on its first operation; a host that
    /// wants a wrong connection or a missing right to fail its start-up calls this before it starts the job server.
    /// </summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>True when the tables were created; false when they all existed.</returns>
    /// <exception cref="InvalidOperationException">
    /// The tables exist without the store's claim columns, so they are another store's; or only some of the three
    /// tables exist.
    /// </exception>
    /// <exception cref="DatabaseException">A statement failed; nothing was created.</exception>
    public async Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken = default)
    {
        bool created = await CheckTablesAsync(cancellationToken).ConfigureAwait(false);
        _entered = true;
        return created;
    }

    /// <summary>
    /// Stores a new job. U+0000 and lone surrogates in its error texts are stored as U+FFFD, and its times as UTC
    /// instants truncated to the microsecond.
    /// </summary>
    /// <param name="job">The job to store.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="job"/> is null.</exception>
    /// <exception cref="DbUpdateException">A job with the same id exists; the stored job is unchanged.</exception>
    public async Task CreateJobAsync(JobRecord job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        JobRow row = RowMapping.ToRow(job, out int replaced);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            db.Set<JobRow>().Add(row);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        LogReplaced(replaced);
    }

    /// <summary>Reads a job by its id.</summary>
    /// <param name="jobId">The job's id.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The job, or null when no job has the id.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="jobId"/> is null.</exception>
    public async Task<JobRecord?> GetJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            JobRow? row = await db.Set<JobRow>()
                .AsNoTracking()
                .Where(job => job.Id == jobId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            return row is null ? null : RowMapping.ToRecord(row);
        }
    }

    /// <summary>Deletes a job by its id; its history entries stay. Deleting a job that does not exist does nothing.</summary>
    /// <param name="jobId">The job's id.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="jobId"/> is null.</exception>
    public async Task DeleteJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
            await db.Set<JobRow>().Where(job => job.Id == jobId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    private JobStorageContext CreateContext() => new(_options, _tablePrefix, _schema);

    // The gate of first use: no operation reaches the tables before one check of them has succeeded. With
    // AutoCreateTables the check creates them; without it the check only reads, and a store whose tables are missing
    // stays outside the gate, so each of its operations fails on the missing table itself. An operation calls it after
    // validating its arguments and before it builds its context.
    private Task EnterAsync(CancellationToken cancellationToken) =>
        _entered ? Task.CompletedTask : EnterFirstUseAsync(cancellationToken);

    private async Task EnterFirstUseAsync(CancellationToken cancellationToken)
    {
        while (!_entered)
        {
            TaskCompletionSource? mine = null;
            Task running;
            lock (_firstUseLock)
            {
                if (_firstUse is null)
                {
                    mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _firstUse = mine.Task;
                }
                running = _firstUse;
            }

            if (mine is null)
            {
                await running.WaitAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                _entered = await CheckFirstUseAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (_firstUseLock)
                    _firstUse = null;
                mine.SetResult();
            }
            return;
        }
    }

    private async Task<bool> CheckFirstUseAsync(CancellationToken cancellationToken)
    {
        if (_autoCreateTables)
        {
            await CheckTablesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            try
            {
                await CheckClaimColumnsAsync(db, cancellationToken).ConfigureAwait(false);
            }
            catch (DatabaseServerException missing) when (IsMissingTable(missing))
            {
                return false;
            }
        }
        return true;
    }

    private async Task<bool> CheckTablesAsync(CancellationToken cancellationToken)
    {
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            if (await db.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false))
            {
                _logger?.Information("Job tables created");
                return true;
            }

            await CheckClaimColumnsAsync(db, cancellationToken).ConfigureAwait(false);
            return false;
        }
    }

    // Tables of these names that another store made (Darkraise.Jobs.EFCore) have no claim columns, and the module looks
    // only at the names. The read is by key, so it costs nothing on a full table.
    private static async Task CheckClaimColumnsAsync(JobStorageContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.Set<JobRow>()
                .AsNoTracking()
                .Where(job => job.Id == "" && job.ClaimId == null && job.HeartbeatAt == null)
                .Select(job => job.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DatabaseServerException missing) when (IsMissingColumn(missing))
        {
            throw new InvalidOperationException(NotThisStoresTables, missing);
        }
    }

    // PostgreSQL's SQLSTATE, or the one MySQL and SQL Server share, where every integrity violation is 23000 and the
    // error number decides: MySQL's duplicate entry, or SQL Server's constraint and its unique index.
    internal static bool IsMissingTable(DatabaseServerException error) => error.SqlState is "42P01" or "42S02";

    internal static bool IsMissingColumn(DatabaseServerException error) => error.SqlState is "42703" or "42S22";

    internal static bool IsUniqueViolation(DatabaseServerException error) =>
        error.SqlState == "23505" || (error.SqlState == "23000" && error.ErrorNumber is 1062 or 2627 or 2601);

    private void LogReplaced(int replaced)
    {
        if (replaced > 0)
            _logger?.Debug($"Replaced {replaced} characters that PostgreSQL text cannot store");
    }
}
