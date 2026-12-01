using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;
using Darkraise.Logging;

namespace Darkraise.Business.Cqrs;

/// <summary>
/// Extension methods for registering CQRS handlers with Darkraise's ServiceContainer.
/// </summary>
public static class CqrsRegistration
{
    /// <summary>
    /// Registers a query handler, and the dispatcher when it is not registered yet.
    /// </summary>
    /// <typeparam name="TQuery">The query type.</typeparam>
    /// <typeparam name="TResult">The query's result type.</typeparam>
    /// <typeparam name="THandler">The query handler type.</typeparam>
    /// <param name="registry">The service registry; it must also be an <see cref="IServiceResolver"/>.</param>
    /// <param name="lifetime">The handler's service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    /// <exception cref="NotSupportedException">The registry is not an <see cref="IServiceResolver"/>.</exception>
    /// <exception cref="InvalidOperationException">The query type already has a different handler.</exception>
    public static IServiceRegistry AddQueryHandler<
        TQuery,
        TResult,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler
    >(this IServiceRegistry registry, ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TQuery : IQuery<TResult>
        where THandler : class, IQueryHandler<TQuery, TResult>
    {
        var map = HandlersOf(registry);
        map.AddQueryHandler<TQuery, TResult, THandler>();
        RegisterHandler<IQueryHandler<TQuery, TResult>, THandler>(registry, lifetime);
        return registry;
    }

    /// <summary>
    /// Registers a command handler, and the dispatcher when it is not registered yet.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="THandler">The command handler type.</typeparam>
    /// <param name="registry">The service registry; it must also be an <see cref="IServiceResolver"/>.</param>
    /// <param name="lifetime">The handler's service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    /// <exception cref="NotSupportedException">The registry is not an <see cref="IServiceResolver"/>.</exception>
    /// <exception cref="InvalidOperationException">The command type already has a different handler.</exception>
    public static IServiceRegistry AddCommandHandler<
        TCommand,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler
    >(this IServiceRegistry registry, ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TCommand : ICommand
        where THandler : class, ICommandHandler<TCommand>
    {
        var map = HandlersOf(registry);
        map.AddCommandHandler<TCommand, THandler>();
        RegisterHandler<ICommandHandler<TCommand>, THandler>(registry, lifetime);
        return registry;
    }

    /// <summary>
    /// Registers a command handler that returns a result, and the dispatcher when it is not registered yet.
    /// </summary>
    /// <typeparam name="TCommand">The command type.</typeparam>
    /// <typeparam name="TResult">The command's result type.</typeparam>
    /// <typeparam name="THandler">The command handler type.</typeparam>
    /// <param name="registry">The service registry; it must also be an <see cref="IServiceResolver"/>.</param>
    /// <param name="lifetime">The handler's service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    /// <exception cref="NotSupportedException">The registry is not an <see cref="IServiceResolver"/>.</exception>
    /// <exception cref="InvalidOperationException">The command type already has a different handler.</exception>
    public static IServiceRegistry AddCommandHandler<
        TCommand,
        TResult,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler
    >(this IServiceRegistry registry, ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TCommand : ICommand<TResult>
        where THandler : class, ICommandHandler<TCommand, TResult>
    {
        var map = HandlersOf(registry);
        map.AddCommandHandler<TCommand, TResult, THandler>();
        RegisterHandler<ICommandHandler<TCommand, TResult>, THandler>(registry, lifetime);
        return registry;
    }

    private static CqrsHandlerMap HandlersOf(IServiceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (registry is not IServiceResolver resolver)
        {
            throw new NotSupportedException(
                $"CQRS handler registration needs a registry that is also an {nameof(IServiceResolver)}; "
                    + $"{registry.GetType().FullName} is not."
            );
        }

        if (resolver.GetService<CqrsHandlerMap>() is not { } map)
        {
            map = new CqrsHandlerMap();
            registry.RegisterInstance(typeof(CqrsHandlerMap), map);
        }

        if (!registry.IsRegistered(typeof(IDispatcher)))
        {
            registry.Register(
                typeof(IDispatcher),
                r =>
                {
                    var logger = r.GetService<ISimpleLoggerFactory>()?.CreateLogger("CQRS.Dispatcher");
                    return new Dispatcher(r, r.GetRequiredService<CqrsHandlerMap>(), logger);
                },
                ServiceLifetime.Scoped
            );
        }

        return map;
    }

    private static void RegisterHandler<
        TInterface,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler
    >(IServiceRegistry registry, ServiceLifetime lifetime)
        where TInterface : class
        where THandler : class, TInterface
    {
        if (!registry.IsRegistered(typeof(THandler)))
        {
            registry.Register(typeof(THandler), typeof(THandler), lifetime);
        }

        if (!registry.IsRegistered(typeof(TInterface)))
        {
            registry.Register(typeof(TInterface), r => r.GetRequiredService<THandler>(), lifetime);
        }
    }
}
