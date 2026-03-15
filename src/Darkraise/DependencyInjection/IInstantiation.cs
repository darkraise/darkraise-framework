namespace Darkraise.DependencyInjection;

/// <summary>
/// Interface for services that require initialization after instantiation.
/// </summary>
public interface IInstantiation
{
    /// <summary>
    /// Initializes the service after construction.
    /// </summary>
    /// <param name="resolver">The service resolver for resolving dependencies.</param>
    void Initialize(IServiceResolver resolver);
}
