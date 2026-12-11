using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers;

/// <summary>
/// The provider's part of the ensure operations (spec §3.9): its lock, existence and database statements, the SQLSTATEs
/// they tolerate, the maintenance source and the clearing of idle pooled connections.
/// </summary>
[Experimental("DRDATA001")]
internal abstract class DatabaseSchema
{
    /// <summary>
    /// Whether DDL runs inside a transaction: true runs the ensure operations in one transaction under
    /// <see cref="LockStatement"/>; false runs them without one under <see cref="AcquireLock"/> and
    /// <see cref="ReleaseLocks"/>.
    /// </summary>
    public virtual bool TransactionalDdl => true;

    /// <summary>Takes a transaction-scoped lock on one 64-bit key, its only parameter.</summary>
    /// <remarks>Used only where <see cref="TransactionalDdl"/> is true.</remarks>
    public virtual string LockStatement => throw NotTransactional(nameof(LockStatement));

    /// <summary>
    /// The text that takes the session lock <paramref name="name"/>, waiting at most <paramref name="waitSeconds"/>
    /// (<c>-1</c>: no limit); its one row's first value is 1 once the lock is held.
    /// </summary>
    /// <remarks>Used only where <see cref="TransactionalDdl"/> is false.</remarks>
    public virtual string AcquireLock(string name, int waitSeconds) => throw Transactional(nameof(AcquireLock));

    /// <summary>Releases every session lock the connection holds.</summary>
    /// <remarks>Used only where <see cref="TransactionalDdl"/> is false.</remarks>
    public virtual string ReleaseLocks => throw Transactional(nameof(ReleaseLocks));

    /// <summary>
    /// Keeps <paramref name="connection"/>, whose <see cref="ReleaseLocks"/> failed, out of the pool, so that no later
    /// rent holds the session locks it may still hold.
    /// </summary>
    /// <remarks>Used only where <see cref="TransactionalDdl"/> is false.</remarks>
    public virtual void LocksNotReleased(DatabaseConnection connection) => throw Transactional(nameof(LocksNotReleased));

    /// <summary>Returns one row holding the database unqualified table names resolve to on the connection.</summary>
    /// <remarks>Used only where <see cref="TransactionalDdl"/> is false.</remarks>
    public virtual string CurrentDatabaseStatement => throw Transactional(nameof(CurrentDatabaseStatement));

    /// <summary>
    /// The name of the session lock on <paramref name="key"/> in <paramref name="database"/>, the database the
    /// connection's unqualified tables resolve to: session locks are server-wide where the key is not.
    /// </summary>
    /// <remarks>Used only where <see cref="TransactionalDdl"/> is false.</remarks>
    public virtual string LockName(long key, string? database) => throw Transactional(nameof(LockName));

    /// <summary>How long <see cref="AcquireLock"/> waits, in seconds, from the source's command timeout.</summary>
    /// <remarks>Used only where <see cref="TransactionalDdl"/> is false.</remarks>
    public virtual int LockWaitSeconds => throw Transactional(nameof(LockWaitSeconds));

    /// <summary>
    /// How table names match the server's: ordinal by default; <paramref name="serverSettings"/> are the provider's
    /// cached server settings, null when none were read.
    /// </summary>
    public virtual StringComparer TableNameComparer(object? serverSettings) => StringComparer.Ordinal;

    /// <summary>
    /// Returns which of the tables exist, from one parameter: their quoted, optionally schema-qualified names as an array.
    /// </summary>
    public abstract string ExistingTablesStatement { get; }

    /// <summary>Returns a row when the database named by its only parameter exists.</summary>
    public abstract string DatabaseExistsStatement { get; }

    /// <summary>The database the context's source connects to; null when its options name none.</summary>
    public abstract string? DatabaseName { get; }

    /// <summary>A new source with the context source's options, connecting to <paramref name="maintenanceDatabase"/>.</summary>
    /// <remarks>The caller disposes it.</remarks>
    public abstract DatabaseSource CreateMaintenanceSource(string maintenanceDatabase);

    /// <summary>Whether a database create failed because the database already exists, a concurrent create included.</summary>
    public abstract bool IsAlreadyExists(DatabaseException error);

    /// <summary>Whether a statement failed because its database does not exist.</summary>
    public abstract bool IsMissingDatabase(DatabaseException error);

    /// <summary>Closes every idle pooled connection of the context's source, whatever the pool's minimum size.</summary>
    public abstract void ClearIdle();

    /// <summary>
    /// Those of <paramref name="names"/> whose table exists; <paramref name="names"/>[i] is <paramref name="tables"/>[i]
    /// as the dialect writes it, and <paramref name="database"/> is what <see cref="CurrentDatabaseStatement"/> read,
    /// null where it was not read.
    /// </summary>
    /// <remarks>By default one <see cref="ExistingTablesStatement"/> with the names as an array.</remarks>
    public virtual async Task<HashSet<string>> ExistingTablesAsync(
        DatabaseConnection connection,
        IReadOnlyList<SqlTable> tables,
        string[] names,
        string? database,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(names);
        DatabaseCommand command = connection.CreateCommand(ExistingTablesStatement);
        command.Parameters.AddArray<string>(names);
        HashSet<string> existing = new(StringComparer.Ordinal);
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                existing.Add(reader.GetString(0));
        }
        return existing;
    }

    /// <summary>
    /// The seconds a session lock waits for a command timeout: one second less, so the lock's own timeout answers before
    /// the command's; at least one; <c>-1</c> (no limit) for a zero timeout, which means none.
    /// </summary>
    public static int LockWait(TimeSpan commandTimeout) =>
        commandTimeout <= TimeSpan.Zero
            ? -1
            : Math.Max(1, (int)Math.Min(int.MaxValue, Math.Floor(commandTimeout.TotalSeconds)) - 1);

    private static NotSupportedException NotTransactional(string member) =>
        new($"{member} belongs to a schema whose DDL runs in a transaction.");

    private static NotSupportedException Transactional(string member) =>
        new($"{member} belongs to a schema whose DDL runs without a transaction.");
}
