using System.Data;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;

namespace Darkraise.Data;

/// <summary>
/// The database side of a <see cref="DbContext"/>: its user transactions and its execution strategy. EF Core's
/// <c>DatabaseFacade</c>.
/// </summary>
[Experimental("DRDATA001")]
public sealed class DatabaseFacade
{
    private readonly DbContext context;

    internal DatabaseFacade(DbContext context) => this.context = context;

    /// <summary>The open transaction begun through this context, or null.</summary>
    public IDbContextTransaction? CurrentTransaction => context.Connection.Transaction;

    /// <summary>
    /// The context's execution strategy: with <c>EnableRetryOnFailure</c> it runs a delegate again after a transient
    /// failure, and only inside its delegate may a transaction begin; without it, it runs a delegate once.
    /// </summary>
    /// <returns>The strategy, the same one on every call.</returns>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public IExecutionStrategy CreateExecutionStrategy()
    {
        context.ThrowIfDisposed();
        return context.ExecutionStrategy;
    }

    /// <summary>Begins a transaction at the server's default isolation level; see <see cref="BeginTransactionAsync(IsolationLevel, CancellationToken)"/>.</summary>
    /// <param name="cancellationToken">Cancels renting the connection.</param>
    /// <exception cref="InvalidOperationException">A transaction is already open on this context.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken);

    /// <summary>
    /// Begins a transaction: the context rents a connection and keeps it until the transaction ends, and every save and
    /// find runs in it. Saves inside it never commit or roll it back. The <c>BEGIN</c> travels with the next command.
    /// </summary>
    /// <param name="isolationLevel">The isolation level; <see cref="IsolationLevel.Unspecified"/> takes the server's default.</param>
    /// <param name="cancellationToken">Cancels renting the connection.</param>
    /// <exception cref="InvalidOperationException">
    /// A transaction is already open on this context, or the context retries failures and this call is outside the delegate
    /// of <see cref="CreateExecutionStrategy"/>'s <c>ExecuteAsync</c>.
    /// </exception>
    /// <exception cref="NotSupportedException">The database does not support <paramref name="isolationLevel"/>.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public async Task<IDbContextTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    )
    {
        context.ThrowIfDisposed();
        if (context.ExecutionStrategy is RetryingExecutionStrategy && !ExecutionAttempt.IsInside)
        {
            throw new InvalidOperationException(
                "The context retries transient failures (EnableRetryOnFailure), and a transaction cannot be retried one "
                    + "statement at a time: begin it inside the delegate of Database.CreateExecutionStrategy().ExecuteAsync, "
                    + "which runs the whole delegate again after a transient failure."
            );
        }
        ConcurrencyDetector.Scope scope = context.StateManager.EnterAsyncOperation(nameof(BeginTransactionAsync));
        try
        {
            return await context.Connection.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            scope.Dispose();
            await context.LeaveAsync().ConfigureAwait(false);
        }
    }
}
