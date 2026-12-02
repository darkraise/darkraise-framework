using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// One configured database: it opens connections, owns their pool and holds the limits every connection it opens
/// enforces. Create one per configuration and dispose it when the application no longer needs the database.
/// </summary>
[Experimental("DRDATA001")]
public abstract class DatabaseSource : IAsyncDisposable
{
    private protected DatabaseSource(DatabaseLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        Limits = limits;
    }

    /// <summary>The caps on message, row, field and array sizes that every connection of this source enforces.</summary>
    public DatabaseLimits Limits { get; }

    /// <summary>Opens a connection, or rents one from the pool.</summary>
    /// <param name="cancellationToken">Cancels the open.</param>
    /// <returns>An open connection; disposing it returns it to the pool.</returns>
    /// <exception cref="DatabaseConnectionException">The server could not be reached or refused the connection.</exception>
    /// <exception cref="DatabaseTimeoutException">The open did not finish within the source's timeout.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask<DatabaseConnection> OpenConnectionAsync(CancellationToken cancellationToken = default);

    /// <summary>Closes every pooled connection and refuses further opens.</summary>
    /// <returns>A task that completes once the pool is closed.</returns>
    public abstract ValueTask DisposeAsync();
}
