using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// Several statements sent to the server in as few round trips as the protocol allows. Their results are read in order
/// with <see cref="RowReader.NextResultAsync"/>; a server error names the first failing statement in
/// <see cref="DatabaseServerException.StatementIndex"/>, and the results after it are discarded.
/// </summary>
/// <remarks>
/// <para>
/// What happens after a failed statement depends on the driver. PostgreSQL skips every statement behind it; outside an
/// explicit transaction the batch is one implicit transaction and nothing of it remains, and inside one the transaction
/// is aborted and only a rollback is accepted.
/// </para>
/// <para>
/// MySQL runs every statement behind a failed one. Outside an explicit transaction a batch of two or more statements
/// runs in a transaction of the driver's own, committed when every statement succeeded and rolled back otherwise, so
/// it is all-or-nothing for data changes (a DDL statement commits implicitly). Inside an explicit transaction the
/// statements behind the failed one still run, and the caller's savepoint or rollback undoes them.
/// </para>
/// <para>
/// SQL Server runs every statement behind a statement-level error, such as a duplicate key. A batch-aborting error
/// (any error under <c>XACT_ABORT ON</c>, a deadlock, a conversion failure) ends the request, so the statements behind
/// it never run, and inside an explicit transaction the server rolls the transaction back: the next command throws
/// until the caller rolls back. Outside an explicit transaction a batch of two or more statements runs in a
/// transaction of the driver's own, so it is all-or-nothing either way; inside one, the statements that ran behind a
/// statement-level error stand until the caller's savepoint or rollback undoes them.
/// </para>
/// </remarks>
[Experimental("DRDATA001")]
public abstract class DatabaseBatch
{
    private protected DatabaseBatch() { }

    /// <summary>Appends a statement to the batch.</summary>
    /// <param name="sql">The statement in the server's own SQL and placeholder syntax.</param>
    /// <returns>The statement's parameter writer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sql"/> is null.</exception>
    public abstract ParameterWriter Add(string sql);

    // Asks for the driver's own transaction around a lone statement too, where its text may hold several statements that
    // would each commit alone (SQL Server). A driver whose statement is atomic does nothing.
    internal virtual void MakeAtomic() { }

    /// <summary>Runs every statement and discards any rows.</summary>
    /// <param name="cancellationToken">Cancels the batch on the server.</param>
    /// <returns>The sum of the rows every statement affected.</returns>
    /// <exception cref="DatabaseServerException">The server reported an error; its statement index names the statement.</exception>
    /// <exception cref="DatabaseTimeoutException">The batch ran longer than the command timeout.</exception>
    /// <exception cref="DatabaseException">The connection or the protocol failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs every statement and returns a reader positioned on the first statement's result.</summary>
    /// <param name="cancellationToken">Cancels the batch on the server.</param>
    /// <returns>A reader over every statement's result, in order.</returns>
    /// <exception cref="DatabaseServerException">The server reported an error; its statement index names the statement.</exception>
    /// <exception cref="DatabaseTimeoutException">The batch ran longer than the command timeout.</exception>
    /// <exception cref="DatabaseException">The connection or the protocol failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default);
}
