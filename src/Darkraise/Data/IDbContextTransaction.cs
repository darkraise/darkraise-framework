using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>
/// A transaction begun with <see cref="DatabaseFacade.BeginTransactionAsync(CancellationToken)"/>: every save and find of
/// its context runs in it until it is committed, rolled back or disposed. Disposing it without a commit rolls it back.
/// </summary>
[Experimental("DRDATA001")]
public interface IDbContextTransaction : IAsyncDisposable
{
    /// <summary>Commits the transaction and returns its connection; a commit that throws has ended the transaction too.</summary>
    /// <param name="cancellationToken">Cancels the commit.</param>
    /// <exception cref="InvalidOperationException">The transaction has already ended.</exception>
    Task CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>Rolls the transaction back and returns its connection.</summary>
    /// <param name="cancellationToken">Cancels the rollback.</param>
    /// <exception cref="InvalidOperationException">The transaction has already ended.</exception>
    Task RollbackAsync(CancellationToken cancellationToken = default);
}
