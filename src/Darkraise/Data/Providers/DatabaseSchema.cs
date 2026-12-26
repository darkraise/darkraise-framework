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
    /// How table names match the server's: ordinal by default; <paramref name="serverSettings"/> are the provider's
    /// cached server settings, null when none were read.
    /// </summary>
    public virtual StringComparer TableNameComparer(object? serverSettings) => StringComparer.Ordinal;

    /// <summary>
    /// Returns which of the tables exist, from one parameter: their quoted, optionally schema-qualified names as an array.
    /// </summary>
    public abstract string ExistingTablesStatement { get; }

    /// <summary>
    /// Takes a lock on the database named by its only parameter until the maintenance connection closes, or fails; it
    /// comes before the database's existence is read. Null for a server whose creation of a database is one step.
    /// </summary>
    public virtual string? DatabaseLockStatement => null;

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
    /// as the dialect writes it, and <paramref name="database"/> is what
    /// <see cref="SessionLockedSchema.CurrentDatabaseStatement"/> read, null where it was not read.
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
}

/// <summary>
/// The ensure operations of a server that runs DDL in a transaction: each operation is one transaction that begins by
/// taking its locks, so a failure leaves nothing behind.
/// </summary>
[Experimental("DRDATA001")]
internal abstract class TransactionalSchema : DatabaseSchema
{
    /// <summary>Takes a lock on one 64-bit key, its only parameter, until the transaction ends, or fails.</summary>
    public abstract string LockStatement { get; }
}

/// <summary>
/// The ensure operations of a server whose DDL commits implicitly: they run without a transaction, under named locks of
/// the session that are released at the end.
/// </summary>
[Experimental("DRDATA001")]
internal abstract class SessionLockedSchema : DatabaseSchema
{
    /// <summary>
    /// The text that takes the session lock <paramref name="name"/>, waiting at most <paramref name="waitSeconds"/>
    /// (<c>-1</c>: no limit); its one row's first value is 1 once the lock is held.
    /// </summary>
    public abstract string AcquireLock(string name, int waitSeconds);

    /// <summary>Releases every session lock the connection holds.</summary>
    public abstract string ReleaseLocks { get; }

    /// <summary>
    /// Keeps <paramref name="connection"/>, whose <see cref="ReleaseLocks"/> failed, out of the pool, so that no later
    /// rent holds the session locks it may still hold.
    /// </summary>
    public abstract void LocksNotReleased(DatabaseConnection connection);

    /// <summary>Returns one row holding the database unqualified table names resolve to on the connection.</summary>
    public abstract string CurrentDatabaseStatement { get; }

    /// <summary>
    /// The name of the session lock on <paramref name="key"/> in <paramref name="database"/>, the database the
    /// connection's unqualified tables resolve to: session locks are server-wide where the key is not.
    /// </summary>
    public abstract string LockName(long key, string? database);

    /// <summary>How long <see cref="AcquireLock"/> waits, in seconds, from the source's command timeout.</summary>
    public abstract int LockWaitSeconds { get; }

    /// <summary>
    /// The seconds a session lock waits for a command timeout: one second less, so the lock's own timeout answers before
    /// the command's; at least one; <c>-1</c> (no limit) for a zero timeout, which means none.
    /// </summary>
    public static int LockWait(TimeSpan commandTimeout) =>
        commandTimeout <= TimeSpan.Zero
            ? -1
            : Math.Max(1, (int)Math.Min(int.MaxValue, Math.Floor(commandTimeout.TotalSeconds)) - 1);
}
