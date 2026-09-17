namespace Darkraise.Win32UI.Core;

using System.Collections.Generic;

/// <summary>
/// A popup window that cannot survive a UI-scale change: it captured a scale when it opened and
/// renders at it until it is destroyed, so the only correct answer to a scale change is to close it
/// and let the next open read the new one.
/// </summary>
internal interface IScaleVolatilePopup
{
    /// <summary>Close and destroy the window now, with no exit animation. Safe on a popup that is
    /// already closed or already torn down.</summary>
    void DismissForScaleChange();
}

/// <summary>A persistent surface that re-scales in place rather than closing.</summary>
internal interface IScaleVolatileSurface
{
    void RefreshScale();
}

/// <summary>
/// Every popup window that currently has a live HWND. Membership is tied to the HWND, not to being
/// "open": a popup leaves the capture arbiter, the popover stack and the router's overlay list at
/// the START of its leave animation, while its window is still on screen for another 100ms or so.
/// This registry is what can still reach it then.
/// </summary>
internal static class PopupSurfaces
{
    private static readonly List<IScaleVolatilePopup> _live = [];

    internal static IReadOnlyList<IScaleVolatilePopup> Live => _live;

    internal static void Register(IScaleVolatilePopup popup)
    {
        if (!_live.Contains(popup))
            _live.Add(popup);
    }

    internal static void Unregister(IScaleVolatilePopup popup) => _live.Remove(popup);

    /// <summary>
    /// Dismiss all of <paramref name="popups"/>, newest first so a submenu goes before the menu that
    /// owns it. Iterates a copy: dismissing destroys the window, and a teardown unregisters.
    /// </summary>
    internal static void DismissAll(IReadOnlyList<IScaleVolatilePopup> popups)
    {
        var snapshot = new IScaleVolatilePopup[popups.Count];
        for (int i = 0; i < popups.Count; i++)
            snapshot[i] = popups[i];
        for (int i = snapshot.Length - 1; i >= 0; i--)
            snapshot[i].DismissForScaleChange();
    }
}
