namespace Darkraise.Win32UI.Core;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;

/// <summary>
/// The single subscriber to <see cref="UiZoom.Changed"/>. One subscriber rather than a subscription
/// per window because the order is the behaviour: popups have to be gone before anything re-lays
/// out, and popups are not windows, so nothing per-window could sequence them.
/// </summary>
internal static class UiZoomCoordinator
{
    private static bool _installed;
    private static readonly Lock _installGate = new();

    /// <summary>
    /// Subscribe once. Driven from <see cref="Window.Show"/>, so a process that never shows a window
    /// never leaves a live static handler behind.
    /// </summary>
    internal static void EnsureInstalled()
    {
        // Subscribed before any caller can see it installed, so no caller returns ahead of the subscription.
        lock (_installGate)
        {
            if (_installed)
                return;
            UiZoom.Changed += OnZoomChanged;
            _installed = true;
        }
    }

    internal static bool IsInstalledForTest
    {
        get
        {
            lock (_installGate)
                return _installed;
        }
    }

    internal static void UninstallForTest()
    {
        lock (_installGate)
        {
            if (!_installed)
                return;
            UiZoom.Changed -= OnZoomChanged;
            _installed = false;
        }
    }

    private static void OnZoomChanged() =>
        Apply(UiZoom.Factor, Window.LiveWindows, PopupSurfaces.Live, NotificationBanner.LiveBanners);

    /// <summary>
    /// The three steps, over collections the caller supplies. Every registry behind them is filled
    /// from a real HWND, so taking them as parameters is what makes the ordering testable at all.
    /// </summary>
    internal static void Apply(
        float factor,
        IReadOnlyList<Window> windows,
        IReadOnlyList<IScaleVolatilePopup> popups,
        IReadOnlyList<IScaleVolatileSurface> surfaces
    )
    {
        PopupSurfaces.DismissAll(popups);

        var surfaceSnapshot = new IScaleVolatileSurface[surfaces.Count];
        for (int i = 0; i < surfaces.Count; i++)
            surfaceSnapshot[i] = surfaces[i];
        foreach (var surface in surfaceSnapshot)
            surface.RefreshScale();

        // Snapshot: applying a zoom can close a window, and a closing window leaves the registry.
        var windowSnapshot = new Window[windows.Count];
        for (int i = 0; i < windows.Count; i++)
            windowSnapshot[i] = windows[i];
        foreach (var window in windowSnapshot)
            window.RequestZoom(factor);
    }
}
