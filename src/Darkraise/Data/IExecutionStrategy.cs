using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>
/// Runs a delegate that uses one or more contexts, as EF Core's <c>IExecutionStrategy</c>. Without
/// <c>EnableRetryOnFailure</c> it runs the delegate once. With it, a failure whose <see cref="Drivers.DatabaseException.IsTransient"/>
/// is true (and whose outcome is known) rolls back the strategy's context's open transaction, waits and runs the whole
/// delegate again; the last failure is thrown unchanged. Create and dispose the contexts that begin a transaction inside
/// the delegate: a context that saved in a transaction that did not commit, and that is still undisposed when the attempt
/// fails, holds entities the database does not, so the strategy throws <see cref="InvalidOperationException"/> instead of
/// replaying.
/// </summary>
[Experimental("DRDATA001")]
public interface IExecutionStrategy
{
    /// <summary>Runs <paramref name="operation"/>, again after each transient failure.</summary>
    /// <param name="operation">The delegate; it runs whole on every attempt.</param>
    /// <returns>A task that completes when an attempt succeeds.</returns>
    /// <exception cref="InvalidOperationException">An attempt failed after a context outside it saved in a transaction that did not commit.</exception>
    Task ExecuteAsync(Func<Task> operation);

    /// <summary>Runs <paramref name="operation"/>, again after each transient failure.</summary>
    /// <param name="operation">The delegate; it runs whole on every attempt and receives <paramref name="cancellationToken"/>.</param>
    /// <param name="cancellationToken">Passed to the delegate; cancels the wait before a retry.</param>
    /// <returns>A task that completes when an attempt succeeds.</returns>
    /// <exception cref="InvalidOperationException">An attempt failed after a context outside it saved in a transaction that did not commit.</exception>
    Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken);

    /// <summary>Runs <paramref name="operation"/>, again after each transient failure.</summary>
    /// <typeparam name="TResult">The delegate's result.</typeparam>
    /// <param name="operation">The delegate; it runs whole on every attempt.</param>
    /// <returns>The result of the attempt that succeeded.</returns>
    /// <exception cref="InvalidOperationException">An attempt failed after a context outside it saved in a transaction that did not commit.</exception>
    Task<TResult> ExecuteAsync<TResult>(Func<Task<TResult>> operation);

    /// <summary>Runs <paramref name="operation"/>, again after each transient failure.</summary>
    /// <typeparam name="TResult">The delegate's result.</typeparam>
    /// <param name="operation">The delegate; it runs whole on every attempt and receives <paramref name="cancellationToken"/>.</param>
    /// <param name="cancellationToken">Passed to the delegate; cancels the wait before a retry.</param>
    /// <returns>The result of the attempt that succeeded.</returns>
    /// <exception cref="InvalidOperationException">An attempt failed after a context outside it saved in a transaction that did not commit.</exception>
    Task<TResult> ExecuteAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken);
}
