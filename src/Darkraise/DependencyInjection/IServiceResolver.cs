namespace Darkraise.DependencyInjection;

/// <summary>
/// Resolves services from the container.
/// Compatible with System.IServiceProvider for easy integration.
/// </summary>
public interface IServiceResolver : System.IServiceProvider
{
    /// <summary>
    /// Gets a service of the specified type.
    /// </summary>
    /// <param name="serviceType">The type of service to resolve.</param>
    /// <returns>The service instance, or null if not registered.</returns>
    new object? GetService(Type serviceType);

    /// <summary>
    /// Gets a service of the specified type, throwing if not found.
    /// </summary>
    /// <param name="serviceType">The type of service to resolve.</param>
    /// <returns>The service instance.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the service is not registered.</exception>
    object GetRequiredService(Type serviceType);

    /// <summary>
    /// Gets a keyed service of the specified type.
    /// </summary>
    /// <param name="key">The service key.</param>
    /// <param name="serviceType">The type of service to resolve.</param>
    /// <returns>The service instance, or null if not registered.</returns>
    object? GetKeyedService(string key, Type serviceType) => null;

    /// <summary>
    /// Gets a keyed service of the specified type, throwing if not found.
    /// </summary>
    /// <param name="key">The service key.</param>
    /// <param name="serviceType">The type of service to resolve.</param>
    /// <returns>The service instance.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the service is not registered.</exception>
    object GetRequiredKeyedService(string key, Type serviceType) =>
        throw new InvalidOperationException($"Service of type {serviceType.Name} with key '{key}' is not registered");
}

/// <summary>
/// Extension methods for IServiceResolver.
/// </summary>
public static class ServiceResolverExtensions
{
    /// <summary>
    /// Gets a service of the specified type.
    /// </summary>
    public static T? GetService<T>(this IServiceResolver resolver)
        where T : class
    {
        return resolver.GetService(typeof(T)) as T;
    }

    /// <summary>
    /// Gets a service of the specified type, throwing if not found.
    /// </summary>
    public static T GetRequiredService<T>(this IServiceResolver resolver)
        where T : class
    {
        return (T)resolver.GetRequiredService(typeof(T));
    }

    /// <summary>
    /// Gets a keyed service of the specified type.
    /// </summary>
    public static T? GetKeyedService<T>(this IServiceResolver resolver, string key)
        where T : class
    {
        return resolver.GetKeyedService(key, typeof(T)) as T;
    }

    /// <summary>
    /// Gets a keyed service of the specified type, throwing if not found.
    /// </summary>
    public static T GetRequiredKeyedService<T>(this IServiceResolver resolver, string key)
        where T : class
    {
        return (T)resolver.GetRequiredKeyedService(key, typeof(T));
    }
}
