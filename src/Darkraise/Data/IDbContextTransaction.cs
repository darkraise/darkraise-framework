using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>
/// A transaction begun with <see cref="DatabaseFacade.BeginTransactionAsync(CancellationToken)"/>: every save and find of
/// its context runs in it until it is committed, rolled back or disposed. Disposing it without a commit rolls it back;
/// a rollback that fails there is logged as a Warning, not thrown.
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

    /// <summary>Whether the provider's transactions take savepoints; true on PostgreSQL and MySQL.</summary>
    bool SupportsSavepoints { get; }

    /// <summary>
    /// Takes a savepoint inside the transaction. The name is written as one quoted identifier, so any text is one name
    /// and nothing in it is SQL; the same name may be taken again: on PostgreSQL the newer one shadows the older until
    /// it is released, on MySQL it replaces the older. A savepoint taken through this method is ended through
    /// <see cref="RollbackToSavepointAsync"/> and <see cref="ReleaseSavepointAsync"/> only, never by raw SQL. The
    /// context's tracked entities are not changed. EF Core's <c>CreateSavepointAsync</c>.
    /// </summary>
    /// <param name="name">The savepoint's name; names beginning <c>darkraise_save_</c> are reserved for the saves' own savepoints.</param>
    /// <param name="cancellationToken">Cancels the call; a savepoint whose call was cancelled is not held.</param>
    /// <returns>A task that completes when the server has taken the savepoint.</returns>
    /// <exception cref="ArgumentException">
    /// The name is empty, holds a NUL character, is longer than the provider's identifier limit, or begins with the
    /// reserved prefix.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The transaction has ended or a failed save left it unusable, another operation is in progress, or a stream holds
    /// the connection.
    /// </exception>
    Task CreateSavepointAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Rolls the transaction back to the newest savepoint of that name taken with <see cref="CreateSavepointAsync"/>:
    /// what the transaction did since then is undone on the server, the savepoints taken after it are gone, and the
    /// savepoint itself stays. It also makes a transaction usable again after a statement aborted it or a failed save
    /// left it unusable. The name is written as one quoted identifier. The context's tracked entities are not changed: an
    /// entity saved since the savepoint keeps the values and state that save gave it. EF Core's
    /// <c>RollbackToSavepointAsync</c>.
    /// </summary>
    /// <param name="name">The savepoint's name; names beginning <c>darkraise_save_</c> are reserved.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the server has rolled back.</returns>
    /// <exception cref="ArgumentException">The name is one <see cref="CreateSavepointAsync"/> refuses.</exception>
    /// <exception cref="InvalidOperationException">
    /// The transaction has ended or holds no savepoint of that name, another operation is in progress, or a stream holds
    /// the connection.
    /// </exception>
    Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Releases the newest savepoint of that name taken with <see cref="CreateSavepointAsync"/> and every savepoint
    /// taken after it; what the transaction did stays. The name is written as one quoted identifier. The context's
    /// tracked entities are not changed. EF Core's <c>ReleaseSavepointAsync</c>.
    /// </summary>
    /// <param name="name">The savepoint's name; names beginning <c>darkraise_save_</c> are reserved.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the server has released the savepoint.</returns>
    /// <exception cref="ArgumentException">The name is one <see cref="CreateSavepointAsync"/> refuses.</exception>
    /// <exception cref="InvalidOperationException">
    /// The transaction has ended, holds no savepoint of that name or was left unusable by a failed save, another
    /// operation is in progress, or a stream holds the connection.
    /// </exception>
    Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken = default);
}
