using System.Diagnostics.CodeAnalysis;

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
    [RequiresUnreferencedCode(
        "Dispatching resolves the handler type via reflection over the runtime query type, which cannot be statically analyzed for trimming."
    )]
    [RequiresDynamicCode(
        "Dispatching constructs the handler type with MakeGenericType and invokes it via reflection, which requires runtime code generation."
    )]
    Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a command to its handler.
    /// </summary>
    /// <param name="command">The command to dispatch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [RequiresUnreferencedCode(
        "Dispatching resolves the handler type via reflection over the runtime command type, which cannot be statically analyzed for trimming."
    )]
    [RequiresDynamicCode(
        "Dispatching constructs the handler type with MakeGenericType and invokes it via reflection, which requires runtime code generation."
    )]
    Task Execute(ICommand command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a command to its handler and returns the result.
    /// </summary>
    /// <typeparam name="TResult">The type of result returned.</typeparam>
    /// <param name="command">The command to dispatch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The command result.</returns>
    [RequiresUnreferencedCode(
        "Dispatching resolves the handler type via reflection over the runtime command type, which cannot be statically analyzed for trimming."
    )]
    [RequiresDynamicCode(
        "Dispatching constructs the handler type with MakeGenericType and invokes it via reflection, which requires runtime code generation."
    )]
    Task<TResult> Execute<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default);
}
