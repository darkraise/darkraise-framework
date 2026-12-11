using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>A transaction on one connection. Disposing it without a commit rolls it back.</summary>
[Experimental("DRDATA001")]
public abstract class DatabaseTransaction : IAsyncDisposable
{
    private protected DatabaseTransaction() { }

    // Whether the server ended the transaction under the caller (MySQL after a deadlock, or a statement that ended it): the
    // driver then refuses every command until a rollback, and a savepoint taken in it no longer exists.
    internal virtual bool IsLost => false;

    /// <summary>Commits the transaction.</summary>
    /// <param name="cancellationToken">Cancels the commit; the outcome is then unknown.</param>
    /// <returns>A task that completes once the server has committed.</returns>
    /// <exception cref="InvalidOperationException">The transaction was already committed or rolled back.</exception>
    /// <exception cref="DatabaseException">The server or the connection failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>Rolls the transaction back.</summary>
    /// <param name="cancellationToken">Cancels the rollback.</param>
    /// <returns>A task that completes once the server has rolled back.</returns>
    /// <exception cref="InvalidOperationException">The transaction was already committed or rolled back.</exception>
    /// <exception cref="DatabaseException">The server or the connection failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask RollbackAsync(CancellationToken cancellationToken = default);

    /// <summary>Rolls the transaction back unless it was committed or rolled back.</summary>
    /// <returns>A task that completes once the transaction has ended.</returns>
    public abstract ValueTask DisposeAsync();
}
