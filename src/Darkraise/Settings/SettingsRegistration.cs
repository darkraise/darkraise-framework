using Darkraise.DependencyInjection;
using Darkraise.Logging;

namespace Darkraise.Settings;

/// <summary>
/// DI registration for the single-file settings store and its typed sections.
/// </summary>
public static class SettingsRegistration
{
    /// <summary>Idempotently registers <see cref="SettingsOptions"/> and the singleton <see cref="SettingsStore"/>.</summary>
    public static IServiceRegistry AddSettings(this IServiceRegistry registry, Action<SettingsOptions>? configure = null)
    {
        if (!registry.IsRegistered(typeof(SettingsOptions)))
        {
            var options = new SettingsOptions();
            configure?.Invoke(options);
            registry.RegisterInstance(typeof(SettingsOptions), options);
        }

        if (!registry.IsRegistered(typeof(SettingsStore)))
        {
            registry.AddSingleton(r => new SettingsStore(
                r.GetService<SettingsOptions>(),
                r.GetService<ISimpleLoggerFactory>()?.CreateLogger("Settings")
            ));
        }

        return registry;
    }

    /// <summary>Ensures the store, then registers <see cref="IApplicationSettings{T}"/> as a shared-file section view.</summary>
    public static IServiceRegistry AddSettingsSection<T>(this IServiceRegistry registry, string? name = null)
        where T : class, new()
    {
        registry.AddSettings();
        if (!registry.IsRegistered(typeof(IApplicationSettings<T>)))
        {
            registry.AddSingleton<IApplicationSettings<T>>(r => r.GetRequiredService<SettingsStore>().Section<T>(name));
        }

        return registry;
    }
}
