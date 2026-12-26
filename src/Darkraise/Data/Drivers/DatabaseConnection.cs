using System.Data;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// An open connection to a database. It runs one command at a time; disposing it returns it to its source's pool.
/// </summary>
[Experimental("DRDATA001")]
public abstract class DatabaseConnection : IAsyncDisposable
{
    private protected DatabaseConnection() { }

    /// <summary>Creates a command for one statement.</summary>
    /// <param name="sql">The statement in the server's own SQL and placeholder syntax; it is never rewritten.</param>
    /// <returns>A command whose parameters are still to be added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sql"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The connection was disposed.</exception>
    public abstract DatabaseCommand CreateCommand(string sql);

    /// <summary>
    /// Creates a batch: several statements sent in as few round trips as the protocol allows. See
    /// <see cref="DatabaseBatch"/> for each driver's behaviour after a failed statement.
    /// </summary>
    /// <returns>An empty batch.</returns>
    /// <exception cref="ObjectDisposedException">The connection was disposed.</exception>
    public abstract DatabaseBatch CreateBatch();

    /// <summary>Starts a transaction at the given isolation level.</summary>
    /// <remarks>SQL Server supports <see cref="IsolationLevel.Snapshot"/> where the database allows snapshot isolation.</remarks>
    /// <param name="isolationLevel">The isolation level the server is asked for.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The transaction; disposing it without a commit rolls it back.</returns>
    /// <exception cref="NotSupportedException">The server has no such level; nothing was sent.</exception>
    /// <exception cref="InvalidOperationException">A transaction is already open on this connection.</exception>
    /// <exception cref="DatabaseException">The server or the connection failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    );

    // Whether the driver found the session unusable; a broken connection's transaction ends with the session, so
    // nothing is sent to end it. The context's log reads this instead of a failure's severity, which MySQL does not report.
    internal virtual bool IsBroken => false;

    // The connection a wrapper such as the context's log forwards to; a driver's own connection wraps none.
    internal virtual DatabaseConnection? Inner => null;

    // Runs a script of any number of statements without parameters through the server's simple protocol, discarding
    // every row, and returns the sum of the statements' affected counts (a statement whose tag has no count adds 0).
    // mayCommitUnseen: as DatabaseCommand.MayCommitUnseen.
    internal abstract ValueTask<long> ExecuteScriptAsync(string sql, bool mayCommitUnseen, CancellationToken cancellationToken);

    internal ValueTask<long> ExecuteScriptAsync(string sql, CancellationToken cancellationToken) =>
        ExecuteScriptAsync(sql, mayCommitUnseen: false, cancellationToken);

    /// <summary>Returns the connection to its pool, or closes it when the source does not pool.</summary>
    /// <returns>A task that completes once the connection is returned or closed.</returns>
    public abstract ValueTask DisposeAsync();
}
