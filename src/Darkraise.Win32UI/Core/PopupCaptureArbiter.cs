namespace Darkraise.Win32UI.Core;

/// <summary>
/// Arbitrates the native mouse capture between the framework's two popup families: the
/// <c>Popover</c> family (Popover/Tooltip/HoverCard/DropdownMenu/ComboBox dropdowns) and
/// <c>MenuPopup</c> chains (Menu dropdowns, ContextMenu, TabControl overflow).
///
/// Both families call <c>SetCapture</c> so an outside click reaches them and light-dismisses, and both
/// reclaim capture on <c>WM_CAPTURECHANGED</c> so losing it to something foreign (alt-tab, another app)
/// does not silently kill light-dismiss. Each family only recognised its OWN kind, so a ContextMenu
/// opening over a live Popover read as a foreign thief: the popover took capture straight back
/// <em>inside</em> the menu's <c>SetCapture</c>, the menu read that as its own "capture lost" dismissal
/// and tore itself down mid-open, and the user was left with a topmost, undismissable menu window.
/// A shared registry is what lets either family answer "is the new capture owner one of ours?".
///
/// UI-thread affine, exactly like the popup windows it tracks — every popup show/close runs on the
/// message-pump thread, so no locking.
/// </summary>
internal sealed class PopupCaptureArbiter
{
    /// <summary>The registry the live popup windows share. Tests build their own instance.</summary>
    internal static PopupCaptureArbiter Shared { get; } = new();

    private readonly List<IntPtr> _live = [];

    /// <summary>Live capture-taking popup windows in open order — the last entry is the one on top.</summary>
    internal IReadOnlyList<IntPtr> LivePopups => _live;

    /// <summary>
    /// The newest live popup, or <see cref="IntPtr.Zero"/> when none is open. A closing popup hands
    /// the capture to this one instead of dropping it: <c>ReleaseCapture</c> notifies only the window
    /// that HAD capture, so a popover underneath would never learn it may light-dismiss again.
    /// </summary>
    internal IntPtr Topmost => _live.Count > 0 ? _live[^1] : IntPtr.Zero;

    /// <summary>
    /// Record <paramref name="handle"/> as a live capture-taking popup. Must run BEFORE the
    /// <c>SetCapture</c> it belongs to: that call delivers <c>WM_CAPTURECHANGED</c> to the previous
    /// owner synchronously, and the owner asks this registry whether to stand down. Idempotent (a
    /// popover resuming from its leave animation re-registers) and ignores a null handle, which is
    /// what the HWND-free test seams carry.
    /// </summary>
    internal void Register(IntPtr handle)
    {
        if (handle != IntPtr.Zero && !_live.Contains(handle))
            _live.Add(handle);
    }

    /// <summary>Drop <paramref name="handle"/> from the registry. A no-op if it isn't in it.</summary>
    internal void Unregister(IntPtr handle) => _live.Remove(handle);

    /// <summary>Ask the live registry whether <paramref name="myHandle"/> should take capture back.</summary>
    internal bool ShouldReclaim(IntPtr lostTo, IntPtr myHandle) => ShouldReclaim(lostTo, _live, myHandle);

    /// <summary>
    /// Whether a popup that just lost capture to <paramref name="lostTo"/> should take it back. Pure, so
    /// the policy is pinned without a live HWND.
    ///
    /// Capture is reclaimed when it went to a window the framework does not track, and when it was
    /// dropped entirely (<see cref="IntPtr.Zero"/>) — both leave light-dismiss dead otherwise. It is
    /// NOT reclaimed from another live framework popup, which is a deliberate handoff.
    ///
    /// The decision is intentionally insensitive to <em>where</em> the other popup sits in
    /// <paramref name="livePopups"/>. The failure being fixed is a capture war between two framework
    /// popups; reclaiming from one that opened earlier would start that same war from the other side,
    /// and no path in the framework hands capture downwards without also unregistering first. Open
    /// order is load-bearing for <see cref="Topmost"/> (which popup inherits the capture on close),
    /// not here.
    /// </summary>
    internal static bool ShouldReclaim(IntPtr lostTo, IReadOnlyList<IntPtr> livePopups, IntPtr myHandle)
    {
        if (lostTo == myHandle)
            return false; // nothing was actually lost — guards the SetCapture → WM_CAPTURECHANGED self-loop
        if (lostTo == IntPtr.Zero)
            return true;

        for (int i = 0; i < livePopups.Count; i++)
        {
            if (livePopups[i] == lostTo)
                return false;
        }
        return true;
    }
}
