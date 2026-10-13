using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;

namespace Darkraise.Settings;

/// <summary>
/// Extension methods for registering application settings with the DI container.
/// </summary>
public static class ApplicationSettingsRegistration
{
    internal const string ObsoleteMessage =
        "ApplicationSettings<T> is superseded by SettingsStore: register AddSettings() and AddSettingsSection<T>(), which "
        + "default beside the executable, support a per-user folder and are NativeAOT safe. The file format differs (one "
        + "sectioned settings.json), so moving an existing file is a manual step.";

    /// <summary>
    /// Registers application settings as a singleton service.
    /// </summary>
    /// <typeparam name="TSettings">The settings type. Must have a parameterless constructor.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="filePath">
    /// Optional file path for the settings file. Defaults to <c>{AppName}.config</c> beside the executable (<c>AppContext.BaseDirectory</c>).
    /// </param>
    /// <returns>The registry for chaining.</returns>
    /// <remarks>
    /// This method registers:
    /// <list type="bullet">
    ///   <item><see cref="ApplicationSettings{TSettings}"/> - The concrete settings class</item>
    ///   <item><see cref="IApplicationSettings{TSettings}"/> - The generic interface</item>
    ///   <item><see cref="IApplicationSettings"/> - The base interface</item>
    ///   <item><typeparamref name="TSettings"/> - The settings object directly</item>
    /// </list>
    /// </remarks>
    [Obsolete(ObsoleteMessage)]
    public static IServiceRegistry AddApplicationSettings<TSettings>(this IServiceRegistry registry, string? filePath = null)
        where TSettings : class, new()
    {
        var appSettings = new ApplicationSettings<TSettings>(filePath);

        registry.RegisterInstance(typeof(ApplicationSettings<TSettings>), appSettings);
        registry.RegisterInstance(typeof(IApplicationSettings<TSettings>), appSettings);
        registry.RegisterInstance(typeof(IApplicationSettings), appSettings);
        registry.RegisterInstance(typeof(TSettings), appSettings.Settings);

        return registry;
    }

    /// <summary>
    /// Registers a custom application settings implementation as a singleton service.
    /// </summary>
    /// <typeparam name="TAppSettings">
    /// The custom application settings type that extends <see cref="ApplicationSettings{TSettings}"/>.
    /// </typeparam>
    /// <typeparam name="TSettings">The settings type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="filePath">
    /// Optional file path for the settings file. Defaults to <c>{AppName}.config</c> beside the executable (<c>AppContext.BaseDirectory</c>).
    /// </param>
    /// <returns>The registry for chaining.</returns>
    /// <remarks>
    /// Uses reflection to invoke the <typeparamref name="TAppSettings"/> constructor when
    /// <paramref name="filePath"/> is non-null. Use the factory overload for NativeAOT compatibility.
    /// </remarks>
    [Obsolete(ObsoleteMessage)]
    [RequiresUnreferencedCode(
        "Use the factory overload AddApplicationSettings<TAppSettings, TSettings>(registry, factory, filePath) for NativeAOT compatibility"
    )]
    public static IServiceRegistry AddApplicationSettings<TAppSettings, TSettings>(
        this IServiceRegistry registry,
        string? filePath = null
    )
        where TSettings : new()
        where TAppSettings : ApplicationSettings<TSettings>, new()
    {
        var appSettings = filePath is not null
            ? (TAppSettings)Activator.CreateInstance(typeof(TAppSettings), filePath)!
            : new TAppSettings();

        registry.RegisterInstance(typeof(TAppSettings), appSettings);
        registry.RegisterInstance(typeof(IApplicationSettings<TSettings>), appSettings);
        registry.RegisterInstance(typeof(IApplicationSettings), appSettings);
        // ApplicationSettings loads or creates Settings in its constructor, so it is never null here.
        registry.RegisterInstance(typeof(TSettings), appSettings.Settings!);

        return registry;
    }

    /// <summary>
    /// Registers a custom application settings implementation using a factory delegate (NativeAOT-safe).
    /// </summary>
    /// <typeparam name="TAppSettings">
    /// The custom application settings type that extends <see cref="ApplicationSettings{TSettings}"/>.
    /// </typeparam>
    /// <typeparam name="TSettings">The settings type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="factory">
    /// Factory delegate that receives the optional file path and returns the settings instance.
    /// </param>
    /// <param name="filePath">
    /// Optional file path for the settings file. Defaults to <c>{AppName}.config</c> beside the executable (<c>AppContext.BaseDirectory</c>).
    /// </param>
    /// <returns>The registry for chaining.</returns>
    [Obsolete(ObsoleteMessage)]
    public static IServiceRegistry AddApplicationSettings<TAppSettings, TSettings>(
        this IServiceRegistry registry,
        Func<string?, TAppSettings> factory,
        string? filePath = null
    )
        where TSettings : new()
        where TAppSettings : ApplicationSettings<TSettings>
    {
        var appSettings = factory(filePath);

        registry.RegisterInstance(typeof(TAppSettings), appSettings);
        registry.RegisterInstance(typeof(IApplicationSettings<TSettings>), appSettings);
        registry.RegisterInstance(typeof(IApplicationSettings), appSettings);
        // ApplicationSettings loads or creates Settings in its constructor, so it is never null here.
        registry.RegisterInstance(typeof(TSettings), appSettings.Settings!);

        return registry;
    }

    /// <summary>
    /// Registers application settings using a factory function.
    /// </summary>
    /// <typeparam name="TSettings">The settings type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="factory">Factory function to create the settings instance.</param>
    /// <returns>The registry for chaining.</returns>
    [Obsolete(ObsoleteMessage)]
    public static IServiceRegistry AddApplicationSettings<TSettings>(
        this IServiceRegistry registry,
        Func<ApplicationSettings<TSettings>> factory
    )
        where TSettings : class, new()
    {
        var appSettings = factory();

        registry.RegisterInstance(typeof(ApplicationSettings<TSettings>), appSettings);
        registry.RegisterInstance(typeof(IApplicationSettings<TSettings>), appSettings);
        registry.RegisterInstance(typeof(IApplicationSettings), appSettings);
        registry.RegisterInstance(typeof(TSettings), appSettings.Settings);

        return registry;
    }
}
