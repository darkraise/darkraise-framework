using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;

namespace Darkraise.Business.Cqrs;

/// <summary>
/// The table of explicitly registered CQRS handlers that a <see cref="Dispatcher"/> dispatches through,
/// one typed invoker per request type, so dispatch needs no reflection.
/// </summary>
public sealed class CqrsHandlerMap
{
    private sealed record Entry(Type Handler, object Invoker);

    private readonly ConcurrentDictionary<(Type Request, Type Result), Entry> _queries = new();
    private readonly ConcurrentDictionary<(Type Request, Type Result), Entry> _commands = new();
    private readonly ConcurrentDictionary<(Type Request, Type Result), Entry> _commandsWithResult = new();

    /// <summary>
    /// Creates an empty map.
    /// </summary>
    public CqrsHandlerMap() { }

    /// <summary>
    /// Maps <typeparamref name="TQuery"/> to <typeparamref name="THandler"/>, resolved from the dispatcher's resolver per call.
    /// </summary>
    /// <typeparam name="TQuery">The query type.</typeparam>
    /// <typeparam name="TResult">The query's result type.</typeparam>
    /// <typeparam name="THandler">The handler type.</typeparam>
    /// <exception cref="InvalidOperationException">The query type already has a different handler.</exception>
    public void AddQueryHandler<TQuery, TResult, THandler>()
        where TQuery : IQuery<TResult>
        where THandler : class, IQueryHandler<TQuery, TResult>
    {
        Func<IServiceResolver, IQuery<TResult>, CancellationToken, Task<TResult>> invoker = static (resolver, query, ct) =>
            resolver.GetRequiredService<THandler>().Handle((TQuery)query, ct);
        Add(_queries, typeof(TQuery), typeof(TResult), typeof(THandler), invoker);
    }

    /// <summary>
    /// Maps <typeparamref name="TCommand"/> to <typeparamref name="THandler"/>, resolved from the dispatcher's resolver per call.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="THandler">The handler type.</typeparam>
    /// <exception cref="InvalidOperationException">The command type already has a different handler.</exception>
    public void AddCommandHandler<TCommand, THandler>()
        where TCommand : ICommand
        where THandler : class, ICommandHandler<TCommand>
    {
        Func<IServiceResolver, ICommand, CancellationToken, Task> invoker = static (resolver, command, ct) =>
            resolver.GetRequiredService<THandler>().Handle((TCommand)command, ct);
        Add(_commands, typeof(TCommand), typeof(void), typeof(THandler), invoker);
    }

    /// <summary>
    /// Maps <typeparamref name="TCommand"/> to <typeparamref name="THandler"/>, resolved from the dispatcher's resolver per call.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="TResult">The command's result type.</typeparam>
    /// <typeparam name="THandler">The handler type.</typeparam>
    /// <exception cref="InvalidOperationException">The command type already has a different handler.</exception>
    public void AddCommandHandler<TCommand, TResult, THandler>()
        where TCommand : ICommand<TResult>
        where THandler : class, ICommandHandler<TCommand, TResult>
    {
        Func<IServiceResolver, ICommand<TResult>, CancellationToken, Task<TResult>> invoker = static (resolver, command, ct) =>
            resolver.GetRequiredService<THandler>().Handle((TCommand)command, ct);
        Add(_commandsWithResult, typeof(TCommand), typeof(TResult), typeof(THandler), invoker);
    }

    internal bool TryGetQuery<TResult>(
        Type requestType,
        [MaybeNullWhen(false)] out Func<IServiceResolver, IQuery<TResult>, CancellationToken, Task<TResult>> invoker
    ) => TryGet(_queries, requestType, typeof(TResult), out invoker);

    internal bool TryGetCommand(
        Type requestType,
        [MaybeNullWhen(false)] out Func<IServiceResolver, ICommand, CancellationToken, Task> invoker
    ) => TryGet(_commands, requestType, typeof(void), out invoker);

    internal bool TryGetCommand<TResult>(
        Type requestType,
        [MaybeNullWhen(false)] out Func<IServiceResolver, ICommand<TResult>, CancellationToken, Task<TResult>> invoker
    ) => TryGet(_commandsWithResult, requestType, typeof(TResult), out invoker);

    private static void Add(
        ConcurrentDictionary<(Type Request, Type Result), Entry> table,
        Type request,
        Type result,
        Type handler,
        object invoker
    )
    {
        var existing = table.GetOrAdd((request, result), new Entry(handler, invoker));
        if (existing.Handler != handler)
        {
            throw new InvalidOperationException(
                $"Request type {request.FullName} already has handler {existing.Handler.FullName}; cannot register {handler.FullName}"
            );
        }
    }

    private static bool TryGet<TInvoker>(
        ConcurrentDictionary<(Type Request, Type Result), Entry> table,
        Type request,
        Type result,
        [MaybeNullWhen(false)] out TInvoker invoker
    )
        where TInvoker : class
    {
        if (table.TryGetValue((request, result), out var entry))
        {
            invoker = (TInvoker)entry.Invoker;
            return true;
        }

        invoker = null;
        return false;
    }
}
