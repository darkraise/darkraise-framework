namespace Darkraise.Win32UI.Application;

using Darkraise.Settings;
using Darkraise.Win32UI.Core;

/// <summary>
/// App zoom startup and persistence, factored out of <see cref="DarkraiseApplication"/> like
/// <see cref="ThemeBootstrap"/> so the rules are testable without a message loop.
/// </summary>
public static class ZoomBootstrap
{
    public static int ResolveStartupLevel(ApplicationConfiguration config, IApplicationSettings<ZoomState>? section)
    {
        ArgumentNullException.ThrowIfNull(config);
        return Math.Clamp(config.StartupZoomLevel ?? section?.Settings.Level ?? 0, AppZoom.MinLevel, AppZoom.MaxLevel);
    }

    /// <summary>
    /// Copy every level change into <paramref name="section"/> and request a save. Returns the action that
    /// detaches it.
    /// <para>
    /// This handler is the section's only writer. The exit flush serialises every materialised section, so
    /// had the startup load written a <see cref="ApplicationConfiguration.StartupZoomLevel"/> into it, a
    /// level meant for one run would reach disk.
    /// </para>
    /// </summary>
    public static Action AttachPersistence(IApplicationSettings<ZoomState> section, Action requestSave)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(requestSave);

        void OnChanged()
        {
            section.Settings.Level = AppZoom.Level;
            requestSave();
        }

        AppZoom.Changed += OnChanged;
        return () => AppZoom.Changed -= OnChanged;
    }

    /// <summary>Enable zoom, apply the start level, and only then attach persistence, which is what keeps the
    /// load itself from saving. Returns the detach action, or null when nothing was attached.</summary>
    internal static Action? ApplyStartup(
        ApplicationConfiguration config,
        IApplicationSettings<ZoomState>? section,
        Action? requestSave
    )
    {
        ArgumentNullException.ThrowIfNull(config);

        AppZoom.Enable(config.EnableZoom);
        if (!config.EnableZoom)
            return null;

        var persisted = config.PersistZoom ? section : null;
        AppZoom.SetLevel(ResolveStartupLevel(config, persisted));
        return persisted is not null && requestSave is not null ? AttachPersistence(persisted, requestSave) : null;
    }
}
