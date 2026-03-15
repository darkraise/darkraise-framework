using System.Reflection;

namespace Darkraise.DependencyInjection;

/// <summary>
/// Service for discovering types across assemblies.
/// </summary>
public interface IAssemblyService
{
    /// <summary>
    /// Gets all types matching the specified filters.
    /// </summary>
    /// <param name="assemblyFilter">Filter to select assemblies.</param>
    /// <param name="typeFilter">Filter to select types.</param>
    /// <returns>Enumerable of matching types.</returns>
    IEnumerable<Type> GetAllTypes(Func<Assembly, bool> assemblyFilter, Func<Type, bool> typeFilter);

    /// <summary>
    /// Gets types that should be registered with the IoC container.
    /// </summary>
    /// <param name="assemblyFilter">Optional filter to select assemblies.</param>
    /// <param name="typeFilter">Optional filter to select types.</param>
    /// <returns>Enumerable of types to register.</returns>
    IEnumerable<Type> GetRegisteredIoCTypes(Func<Assembly, bool>? assemblyFilter = null, Func<Type, bool>? typeFilter = null);
}
