using System.Diagnostics.CodeAnalysis;

namespace Darkraise.DependencyInjection;

/// <summary>
/// Registers services in the container.
/// </summary>
public interface IServiceRegistry
{
    /// <summary>
    /// Registers a service with a factory function.
    /// </summary>
    /// <param name="serviceType">The service type to register.</param>
    /// <param name="factory">The factory function to create the service.</param>
    /// <param name="lifetime">The service lifetime.</param>
    /// <returns>The registry for chaining.</returns>
    IServiceRegistry Register(
        Type serviceType,
        Func<IServiceResolver, object> factory,
        ServiceLifetime lifetime = ServiceLifetime.Transient
    );

    /// <summary>
    /// Registers a service with its implementation type.
    /// </summary>
    /// <param name="serviceType">The service type to register.</param>
    /// <param name="implementationType">The implementation type.</param>
    /// <param name="lifetime">The service lifetime.</param>
    /// <returns>The registry for chaining.</returns>
    IServiceRegistry Register(
        Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType,
        ServiceLifetime lifetime = ServiceLifetime.Transient
    );

    /// <summary>
    /// Registers a singleton instance.
    /// </summary>
    /// <param name="serviceType">The service type to register.</param>
    /// <param name="instance">The singleton instance.</param>
    /// <returns>The registry for chaining.</returns>
    IServiceRegistry RegisterInstance(Type serviceType, object instance);

    /// <summary>
    /// Checks if a service type is registered.
    /// </summary>
    /// <param name="serviceType">The service type to check.</param>
    /// <returns>True if registered, false otherwise.</returns>
    bool IsRegistered(Type serviceType);

    /// <summary>
    /// Registers a keyed service with a factory function.
    /// </summary>
    /// <param name="key">The service key.</param>
    /// <param name="serviceType">The service type to register.</param>
    /// <param name="factory">The factory function to create the service.</param>
    /// <param name="lifetime">The service lifetime.</param>
    /// <returns>The registry for chaining.</returns>
    IServiceRegistry Register(
        string key,
        Type serviceType,
        Func<IServiceResolver, object> factory,
        ServiceLifetime lifetime = ServiceLifetime.Transient
    ) => throw new NotSupportedException("Keyed services are not supported by this registry.");

    /// <summary>
    /// Registers a keyed service with its implementation type.
    /// </summary>
    /// <param name="key">The service key.</param>
    /// <param name="serviceType">The service type to register.</param>
    /// <param name="implementationType">The implementation type.</param>
    /// <param name="lifetime">The service lifetime.</param>
    /// <returns>The registry for chaining.</returns>
    IServiceRegistry Register(
        string key,
        Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType,
        ServiceLifetime lifetime = ServiceLifetime.Transient
    ) => throw new NotSupportedException("Keyed services are not supported by this registry.");

    /// <summary>
    /// Registers a keyed singleton instance.
    /// </summary>
    /// <param name="key">The service key.</param>
    /// <param name="serviceType">The service type to register.</param>
    /// <param name="instance">The singleton instance.</param>
    /// <returns>The registry for chaining.</returns>
    IServiceRegistry RegisterInstance(string key, Type serviceType, object instance) =>
        throw new NotSupportedException("Keyed services are not supported by this registry.");

    /// <summary>
    /// Checks if a keyed service type is registered.
    /// </summary>
    /// <param name="key">The service key.</param>
    /// <param name="serviceType">The service type to check.</param>
    /// <returns>True if registered, false otherwise.</returns>
    bool IsRegistered(string key, Type serviceType) => false;
}

/// <summary>
/// Extension methods for IServiceRegistry.
/// </summary>
public static class ServiceRegistryExtensions
{
    /// <summary>
    /// Registers a transient service.
    /// </summary>
    public static IServiceRegistry AddTransient<
        TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation
    >(this IServiceRegistry registry)
        where TService : class
        where TImplementation : class, TService
    {
        return registry.Register(typeof(TService), typeof(TImplementation), ServiceLifetime.Transient);
    }

    /// <summary>
    /// Registers a transient service with a factory.
    /// </summary>
    public static IServiceRegistry AddTransient<TService>(
        this IServiceRegistry registry,
        Func<IServiceResolver, TService> factory
    )
        where TService : class
    {
        return registry.Register(typeof(TService), r => factory(r), ServiceLifetime.Transient);
    }

    /// <summary>
    /// Registers a singleton service.
    /// </summary>
    public static IServiceRegistry AddSingleton<
        TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation
    >(this IServiceRegistry registry)
        where TService : class
        where TImplementation : class, TService
    {
        return registry.Register(typeof(TService), typeof(TImplementation), ServiceLifetime.Singleton);
    }

    /// <summary>
    /// Registers a singleton service with a factory.
    /// </summary>
    public static IServiceRegistry AddSingleton<TService>(
        this IServiceRegistry registry,
        Func<IServiceResolver, TService> factory
    )
        where TService : class
    {
        return registry.Register(typeof(TService), r => factory(r), ServiceLifetime.Singleton);
    }

    /// <summary>
    /// Registers a singleton instance.
    /// </summary>
    public static IServiceRegistry AddSingleton<TService>(this IServiceRegistry registry, TService instance)
        where TService : class
    {
        return registry.RegisterInstance(typeof(TService), instance);
    }

    /// <summary>
    /// Registers a scoped service.
    /// </summary>
    public static IServiceRegistry AddScoped<
        TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation
    >(this IServiceRegistry registry)
        where TService : class
        where TImplementation : class, TService
    {
        return registry.Register(typeof(TService), typeof(TImplementation), ServiceLifetime.Scoped);
    }

    /// <summary>
    /// Registers a scoped service with a factory.
    /// </summary>
    public static IServiceRegistry AddScoped<TService>(this IServiceRegistry registry, Func<IServiceResolver, TService> factory)
        where TService : class
    {
        return registry.Register(typeof(TService), r => factory(r), ServiceLifetime.Scoped);
    }

    /// <summary>
    /// Tries to register a service if not already registered.
    /// </summary>
    public static IServiceRegistry TryAdd<
        TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation
    >(this IServiceRegistry registry, ServiceLifetime lifetime = ServiceLifetime.Transient)
        where TService : class
        where TImplementation : class, TService
    {
        if (!registry.IsRegistered(typeof(TService)))
        {
            registry.Register(typeof(TService), typeof(TImplementation), lifetime);
        }
        return registry;
    }

    /// <summary>
    /// Registers a keyed singleton service.
    /// </summary>
    public static IServiceRegistry AddKeyedSingleton<
        TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation
    >(this IServiceRegistry registry, string key)
        where TService : class
        where TImplementation : class, TService
    {
        return registry.Register(key, typeof(TService), typeof(TImplementation), ServiceLifetime.Singleton);
    }

    /// <summary>
    /// Registers a keyed singleton service with a factory.
    /// </summary>
    public static IServiceRegistry AddKeyedSingleton<TService>(
        this IServiceRegistry registry,
        string key,
        Func<IServiceResolver, TService> factory
    )
        where TService : class
    {
        return registry.Register(key, typeof(TService), r => factory(r), ServiceLifetime.Singleton);
    }

    /// <summary>
    /// Registers a keyed singleton instance.
    /// </summary>
    public static IServiceRegistry AddKeyedSingleton<TService>(this IServiceRegistry registry, string key, TService instance)
        where TService : class
    {
        return registry.RegisterInstance(key, typeof(TService), instance);
    }

    /// <summary>
    /// Registers a keyed transient service.
    /// </summary>
    public static IServiceRegistry AddKeyedTransient<
        TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation
    >(this IServiceRegistry registry, string key)
        where TService : class
        where TImplementation : class, TService
    {
        return registry.Register(key, typeof(TService), typeof(TImplementation), ServiceLifetime.Transient);
    }

    /// <summary>
    /// Registers a keyed transient service with a factory.
    /// </summary>
    public static IServiceRegistry AddKeyedTransient<TService>(
        this IServiceRegistry registry,
        string key,
        Func<IServiceResolver, TService> factory
    )
        where TService : class
    {
        return registry.Register(key, typeof(TService), r => factory(r), ServiceLifetime.Transient);
    }

    /// <summary>
    /// Registers a keyed scoped service.
    /// </summary>
    public static IServiceRegistry AddKeyedScoped<
        TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation
    >(this IServiceRegistry registry, string key)
        where TService : class
        where TImplementation : class, TService
    {
        return registry.Register(key, typeof(TService), typeof(TImplementation), ServiceLifetime.Scoped);
    }

    /// <summary>
    /// Registers a keyed scoped service with a factory.
    /// </summary>
    public static IServiceRegistry AddKeyedScoped<TService>(
        this IServiceRegistry registry,
        string key,
        Func<IServiceResolver, TService> factory
    )
        where TService : class
    {
        return registry.Register(key, typeof(TService), r => factory(r), ServiceLifetime.Scoped);
    }

    /// <summary>
    /// Tries to register a keyed service if not already registered with that key.
    /// </summary>
    public static IServiceRegistry TryAddKeyed<
        TService,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation
    >(this IServiceRegistry registry, string key, ServiceLifetime lifetime = ServiceLifetime.Transient)
        where TService : class
        where TImplementation : class, TService
    {
        if (!registry.IsRegistered(key, typeof(TService)))
        {
            registry.Register(key, typeof(TService), typeof(TImplementation), lifetime);
        }
        return registry;
    }
}
