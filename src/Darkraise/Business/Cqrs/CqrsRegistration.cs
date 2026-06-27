using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.DependencyInjection;
using Darkraise.Logging;

namespace Darkraise.Business.Cqrs;

/// <summary>
/// Extension methods for registering CQRS handlers with Darkraise's ServiceContainer.
/// </summary>
public static class CqrsRegistration
{
    /// <summary>
    /// Registers the CQRS dispatcher and all query/command handlers from the specified assembly.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <param name="assembly">The assembly to scan for handlers.</param>
    /// <param name="lifetime">The service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    [RequiresUnreferencedCode(
        "Discovers CQRS handlers by scanning assembly types via reflection. Register handlers explicitly with "
            + "AddQueryHandler/AddCommandHandler for trimming and AOT."
    )]
    public static IServiceRegistry AddCqrs(
        this IServiceRegistry registry,
        Assembly assembly,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
    {
        // Register the dispatcher with optional logging support
        if (!registry.IsRegistered(typeof(IDispatcher)))
        {
            var dispatcherLifetime = lifetime == ServiceLifetime.Singleton ? ServiceLifetime.Singleton : ServiceLifetime.Scoped;

            registry.Register(
                typeof(IDispatcher),
                r =>
                {
                    var logger = r.GetService<ISimpleLoggerFactory>()?.CreateLogger("CQRS.Dispatcher");
                    return new Dispatcher(r, logger);
                },
                dispatcherLifetime
            );
        }

        // Register query handlers
        RegisterHandlers(registry, assembly, typeof(IQueryHandler<,>), lifetime);

        // Register command handlers (no result)
        RegisterHandlers(registry, assembly, typeof(ICommandHandler<>), lifetime);

        // Register command handlers (with result)
        RegisterHandlers(registry, assembly, typeof(ICommandHandler<,>), lifetime);

        return registry;
    }

    /// <summary>
    /// Registers the CQRS dispatcher and all query/command handlers from the calling assembly.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <param name="lifetime">The service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    [RequiresUnreferencedCode(
        "Discovers CQRS handlers by scanning assembly types via reflection. Register handlers explicitly with "
            + "AddQueryHandler/AddCommandHandler for trimming and AOT."
    )]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceRegistry AddCqrs(this IServiceRegistry registry, ServiceLifetime lifetime = ServiceLifetime.Scoped)
    {
        return registry.AddCqrs(Assembly.GetCallingAssembly(), lifetime);
    }

    /// <summary>
    /// Registers a specific query handler.
    /// </summary>
    /// <typeparam name="THandler">The query handler type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="lifetime">The service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddQueryHandler<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            THandler
    >(this IServiceRegistry registry, ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where THandler : class
    {
        EnsureDispatcherRegistered(registry);
        RegisterHandler(registry, typeof(THandler), typeof(IQueryHandler<,>), lifetime);
        return registry;
    }

    /// <summary>
    /// Registers a specific command handler.
    /// </summary>
    /// <typeparam name="THandler">The command handler type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="lifetime">The service lifetime (default is Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddCommandHandler<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            THandler
    >(this IServiceRegistry registry, ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where THandler : class
    {
        EnsureDispatcherRegistered(registry);
        RegisterHandler(registry, typeof(THandler), typeof(ICommandHandler<>), lifetime);
        RegisterHandler(registry, typeof(THandler), typeof(ICommandHandler<,>), lifetime);
        return registry;
    }

    private static void EnsureDispatcherRegistered(IServiceRegistry registry)
    {
        if (!registry.IsRegistered(typeof(IDispatcher)))
        {
            registry.Register(
                typeof(IDispatcher),
                r =>
                {
                    var logger = r.GetService<ISimpleLoggerFactory>()?.CreateLogger("CQRS.Dispatcher");
                    return new Dispatcher(r, logger);
                },
                ServiceLifetime.Scoped
            );
        }
    }

    [RequiresUnreferencedCode("Scans assemblies via reflection.")]
    private static Type[] GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t is not null).ToArray()!;
        }
    }

    [RequiresUnreferencedCode("Scans assemblies via reflection to discover handler types.")]
    private static void RegisterHandlers(
        IServiceRegistry registry,
        Assembly assembly,
        Type handlerInterfaceType,
        ServiceLifetime lifetime
    )
    {
        var handlerTypes = GetLoadableTypes(assembly)
            .Where(t => t is { IsAbstract: false, IsClass: true })
            .Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == handlerInterfaceType));

        foreach (var handlerType in handlerTypes)
        {
            RegisterHandler(registry, handlerType, handlerInterfaceType, lifetime);
        }
    }

    private static void RegisterHandler(
        IServiceRegistry registry,
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            Type handlerType,
        Type handlerInterfaceType,
        ServiceLifetime lifetime
    )
    {
        // Register concrete type
        if (!registry.IsRegistered(handlerType))
        {
            registry.Register(handlerType, handlerType, lifetime);
        }

        // Register by interface
        foreach (
            var iface in handlerType
                .GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == handlerInterfaceType)
        )
        {
            if (!registry.IsRegistered(iface))
            {
                registry.Register(iface, r => r.GetRequiredService(handlerType), lifetime);
            }
        }
    }
}
