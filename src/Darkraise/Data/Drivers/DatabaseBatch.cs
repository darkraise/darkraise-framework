using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// Several statements sent to the server in one round trip. Their results are read in order with
/// <see cref="RowReader.NextResultAsync"/>; a server error names the failing statement in
/// <see cref="DatabaseServerException.StatementIndex"/>.
/// </summary>
[Experimental("DRDATA001")]
public abstract class DatabaseBatch
{
    private protected DatabaseBatch() { }

    /// <summary>Appends a statement to the batch.</summary>
    /// <param name="sql">The statement in the server's own SQL and placeholder syntax.</param>
    /// <returns>The statement's parameter writer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sql"/> is null.</exception>
    public abstract ParameterWriter Add(string sql);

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
