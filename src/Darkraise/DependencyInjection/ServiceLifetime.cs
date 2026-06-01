namespace Darkraise.DependencyInjection;

/// <summary>
/// Specifies the lifetime of a service in the container.
/// </summary>
public enum ServiceLifetime
{
    /// <summary>
    /// A new instance is created each time the service is requested.
    /// </summary>
    Transient,

    /// <summary>
    /// A single instance is created and shared across all requests.
    /// </summary>
    Singleton,

    /// <summary>
    /// A single instance is created per scope.
    /// </summary>
    Scoped,
}
