namespace Darkraise.DependencyInjection;

/// <summary>
/// Represents a scope for scoped services.
/// </summary>
public interface IServiceScope : IDisposable
{
    /// <summary>
    /// Gets the service resolver for this scope.
    /// </summary>
    IServiceResolver Resolver { get; }
}

/// <summary>
/// Factory for creating service scopes.
/// </summary>
public interface IServiceScopeFactory
{
    /// <summary>
    /// Creates a new service scope.
    /// </summary>
    IServiceScope CreateScope();
}
