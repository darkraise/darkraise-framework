using Darkraise.DependencyInjection;
using Darkraise.Games.SpaceRanger.Services;

namespace Darkraise.Games.SpaceRanger;

/// <summary>
/// Extension methods for registering Space Rangers services with the DI container.
/// </summary>
public static class SpaceRangerRegistration
{
    /// <summary>
    /// Registers all Space Rangers services with the DI container.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <param name="lifetime">The service lifetime. Defaults to Singleton.</param>
    /// <returns>The service registry for chaining.</returns>
    public static IServiceRegistry AddSpaceRanger(
        this IServiceRegistry registry,
        ServiceLifetime lifetime = ServiceLifetime.Singleton
    )
    {
        // Register individual services
        registry.Register(typeof(IModScanner), typeof(ModScanner), lifetime);
        registry.Register(typeof(IDatFileService), typeof(DatFileService), lifetime);

        // Register services with dependencies using factories
        registry.Register(typeof(IModComparator), r => new ModComparator(r.GetRequiredService<IModScanner>()), lifetime);

        registry.Register(
            typeof(IModExporter),
            r => new ModExporter(r.GetRequiredService<IModScanner>(), r.GetRequiredService<IDatFileService>()),
            lifetime
        );

        // Register the main facade service
        registry.Register(
            typeof(ISpaceRangerService),
            r => new SpaceRangerService(
                r.GetRequiredService<IModScanner>(),
                r.GetRequiredService<IModComparator>(),
                r.GetRequiredService<IModExporter>(),
                r.GetRequiredService<IDatFileService>()
            ),
            lifetime
        );

        // Also register the concrete type for backward compatibility
        registry.Register(
            typeof(SpaceRangerService),
            r => (SpaceRangerService)r.GetRequiredService<ISpaceRangerService>(),
            lifetime
        );

        return registry;
    }

    /// <summary>
    /// Registers only the mod scanner service.
    /// </summary>
    public static IServiceRegistry AddModScanner(
        this IServiceRegistry registry,
        ServiceLifetime lifetime = ServiceLifetime.Singleton
    )
    {
        registry.Register(typeof(IModScanner), typeof(ModScanner), lifetime);
        return registry;
    }

    /// <summary>
    /// Registers only the DAT file service.
    /// </summary>
    public static IServiceRegistry AddDatFileService(
        this IServiceRegistry registry,
        ServiceLifetime lifetime = ServiceLifetime.Singleton
    )
    {
        registry.Register(typeof(IDatFileService), typeof(DatFileService), lifetime);
        return registry;
    }
}
