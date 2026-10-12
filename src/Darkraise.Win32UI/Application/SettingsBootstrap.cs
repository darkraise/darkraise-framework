namespace Darkraise.Win32UI.Application;

using System.Text.Json.Serialization.Metadata;
using Darkraise.DependencyInjection;
using Darkraise.Settings;
using Darkraise.Win32UI.Core;

/// <summary>
/// The application's one settings store, shared by everything the framework persists (theme, zoom) and by
/// the app's own sections, factored out of <see cref="DarkraiseApplication"/> so its setup is testable.
/// </summary>
public static class SettingsBootstrap
{
    /// <summary>
    /// Create the store, or reuse the one the app registered, and make each of <paramref name="resolvers"/>
    /// resolvable through it. The resolvers are source-generated contexts: under NativeAOT the store has no
    /// reflection fallback, so a section type missing from its resolver cannot be read or written.
    /// </summary>
    public static SettingsStore EnsureStore(
        ServiceContainer container,
        ApplicationConfiguration config,
        params IJsonTypeInfoResolver[] resolvers
    )
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(config);

        if (!container.IsRegistered(typeof(SettingsStore)))
        {
            container.AddSettings(o =>
            {
                if (config.SettingsFilePath is not null)
                    o.FilePath = config.SettingsFilePath;
                if (config.SettingsUserFolderName is not null)
                    o.UserFolderName = config.SettingsUserFolderName;
                o.Marshal = MessageLoop.Invoke;
                o.TypeInfoResolver = Combine(resolvers, null);
            });
        }
        else
        {
            var options = container.GetRequiredService<SettingsOptions>();
            if (config.SettingsFilePath is not null)
                options.FilePath = config.SettingsFilePath;
            if (config.SettingsUserFolderName is not null)
                options.UserFolderName = config.SettingsUserFolderName;
            options.Marshal ??= MessageLoop.Invoke;
            options.TypeInfoResolver = Combine(resolvers, options.TypeInfoResolver);
        }

        return container.GetRequiredService<SettingsStore>();
    }

    // The framework's contexts go first, ahead of the app's own, as the theme's always has.
    private static IJsonTypeInfoResolver? Combine(IJsonTypeInfoResolver[] added, IJsonTypeInfoResolver? existing)
    {
        if (added.Length == 0)
            return existing;
        if (existing is null)
            return added.Length == 1 ? added[0] : JsonTypeInfoResolver.Combine(added);
        return JsonTypeInfoResolver.Combine([.. added, existing]);
    }
}
