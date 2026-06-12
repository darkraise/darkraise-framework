using System.Diagnostics.CodeAnalysis;

namespace Darkraise.DependencyInjection;

/// <summary>
/// Describes a service registration.
/// </summary>
public sealed class ServiceRegistration
{
    /// <summary>
    /// Gets the service type.
    /// </summary>
    public Type ServiceType { get; }

    /// <summary>
    /// Gets the implementation type, if registered by type.
    /// </summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    public Type? ImplementationType { get; }

    /// <summary>
    /// Gets the factory function, if registered by factory.
    /// </summary>
    public Func<IServiceResolver, object>? Factory { get; }

    /// <summary>
    /// Gets the singleton instance, if registered as instance.
    /// </summary>
    public object? Instance { get; }

    /// <summary>
    /// Gets the service lifetime.
    /// </summary>
    public ServiceLifetime Lifetime { get; }

    /// <summary>
    /// Gets the optional key for keyed registrations. Null for non-keyed registrations.
    /// </summary>
    public string? Key { get; }

    /// <summary>
    /// Gets the composite service key for this registration.
    /// </summary>
    internal ServiceKey ServiceKey { get; }

    private ServiceRegistration(
        Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type? implementationType,
        Func<IServiceResolver, object>? factory,
        object? instance,
        ServiceLifetime lifetime,
        string? key
    )
    {
        ServiceType = serviceType;
        ImplementationType = implementationType;
        Factory = factory;
        Instance = instance;
        Lifetime = lifetime;
        Key = key;
        ServiceKey = new ServiceKey(serviceType, key);
    }

    /// <summary>
    /// Creates a registration for a type.
    /// </summary>
    public static ServiceRegistration FromType(
        Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType,
        ServiceLifetime lifetime,
        string? key = null
    )
    {
        return new ServiceRegistration(serviceType, implementationType, null, null, lifetime, key);
    }

    /// <summary>
    /// Creates a registration for a factory.
    /// </summary>
    public static ServiceRegistration FromFactory(
        Type serviceType,
        Func<IServiceResolver, object> factory,
        ServiceLifetime lifetime,
        string? key = null
    )
    {
        return new ServiceRegistration(serviceType, null, factory, null, lifetime, key);
    }

    /// <summary>
    /// Creates a registration for an instance.
    /// </summary>
    public static ServiceRegistration FromInstance(Type serviceType, object instance, string? key = null)
    {
        return new ServiceRegistration(serviceType, null, null, instance, ServiceLifetime.Singleton, key);
    }
}
