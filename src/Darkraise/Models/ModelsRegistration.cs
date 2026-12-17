using Darkraise.DependencyInjection;

namespace Darkraise.Models;

/// <summary>Registers the model services.</summary>
public static class ModelsRegistration
{
    /// <summary>Adds a singleton <see cref="ModelReaderRegistry"/> of every reader in core.</summary>
    /// <param name="registry">The registry.</param>
    /// <returns>The registry.</returns>
    public static IServiceRegistry AddModels(this IServiceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddSingleton(_ => ModelReaderRegistry.CreateDefault());
        return registry;
    }
}
