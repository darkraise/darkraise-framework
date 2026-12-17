using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>One statement and its parameters, run on the connection that created it.</summary>
[Experimental("DRDATA001")]
public abstract class DatabaseCommand
{
    private protected DatabaseCommand() { }

    // Says that the text may have committed a part the driver cannot see, so a failure outside a transaction carries
    // OutcomeUnknown (SQL Server, whose NOCOUNT hides it). A driver whose statement is atomic does nothing.
    internal virtual void MayCommitUnseen() { }

    /// <summary>The statement's parameters, added in placeholder order.</summary>
    public abstract ParameterWriter Parameters { get; }

    /// <summary>
    /// How long the command may run before it is cancelled on the server: null uses the source's command timeout,
    /// <see cref="TimeSpan.Zero"/> means no limit.
    /// </summary>
    public TimeSpan? Timeout { get; set; }

    /// <summary>Runs the statement and discards any rows.</summary>
    /// <param name="cancellationToken">Cancels the statement on the server.</param>
    /// <returns>The number of rows the statement affected.</returns>
    /// <exception cref="DatabaseServerException">The server reported an error.</exception>
    /// <exception cref="DatabaseTimeoutException">The command ran longer than its timeout.</exception>
    /// <exception cref="DatabaseException">The connection or the protocol failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs the statement and returns a reader over its rows.</summary>
    /// <param name="cancellationToken">Cancels the statement on the server.</param>
    /// <returns>A reader positioned before the first row; dispose it before the next command.</returns>
    /// <exception cref="DatabaseServerException">The server reported an error.</exception>
    /// <exception cref="DatabaseTimeoutException">The command ran longer than its timeout.</exception>
    /// <exception cref="DatabaseException">The connection or the protocol failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default);
}
