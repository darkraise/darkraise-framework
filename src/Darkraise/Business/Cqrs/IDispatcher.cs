namespace Darkraise.Business.Cqrs;

/// <summary>
/// Dispatches queries and commands to their respective handlers.
/// </summary>
public interface IDispatcher
{
    /// <summary>
    /// Dispatches a query to its handler and returns the result.
    /// </summary>
    /// <typeparam name="TResult">The type of result returned.</typeparam>
    /// <param name="query">The query to dispatch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The query result.</returns>
    Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a command to its handler.
    /// </summary>
    /// <param name="command">The command to dispatch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task Execute(ICommand command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a command to its handler and returns the result.
    /// </summary>
    /// <typeparam name="TResult">The type of result returned.</typeparam>
    /// <param name="command">The command to dispatch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The command result.</returns>
    Task<TResult> Execute<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default);
}
