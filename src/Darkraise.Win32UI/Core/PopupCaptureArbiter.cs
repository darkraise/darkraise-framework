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
/// Popup show/close runs on the message-pump thread, but the registry is still locked: a popover's
/// close unregisters (a null handle, a no-op) and a code editor subscribes to activation changes on
/// whatever thread built them, and a host's parallel tests build those on many threads.
/// </summary>
internal sealed class PopupCaptureArbiter
{
    /// <summary>The registry the live popup windows share. Tests build their own instance.</summary>
    internal static PopupCaptureArbiter Shared { get; } = new();

    private readonly List<IntPtr> _live = [];
    private readonly Dictionary<IntPtr, IDismissibleOverlay> _dismissable = [];
    private readonly Lock _gate = new();

    /// <summary>
    /// False between the application losing the foreground and getting it back. This is the third
    /// state the two-state policy could not express: capture going nowhere reads as a foreign thief
    /// worth reclaiming from, and reclaiming during an alt-tab is what strands a topmost, unowned,
    /// <c>WS_EX_NOACTIVATE</c> popup on screen over another application — the background
    /// <c>SetCapture</c> never takes once another process owns the foreground.
    /// </summary>
    internal bool AppActive { get; private set; } = true;

    /// <summary>Live capture-taking popup windows in open order — the last entry is the one on top.</summary>
    internal IReadOnlyList<IntPtr> LivePopups
    {
        get
        {
            lock (_gate)
                return [.. _live];
        }
    }

    /// <summary>
    /// The newest live popup, or <see cref="IntPtr.Zero"/> when none is open. A closing popup hands
    /// the capture to this one instead of dropping it: <c>ReleaseCapture</c> notifies only the window
    /// that HAD capture, so a popover underneath would never learn it may light-dismiss again.
    /// </summary>
    internal IntPtr Topmost
    {
        get
        {
            lock (_gate)
                return _live.Count > 0 ? _live[^1] : IntPtr.Zero;
        }
    }

    /// <summary>
    /// Record <paramref name="handle"/> as a live capture-taking popup. Must run BEFORE the
    /// <c>SetCapture</c> it belongs to: that call delivers <c>WM_CAPTURECHANGED</c> to the previous
    /// owner synchronously, and the owner asks this registry whether to stand down. Idempotent (a
    /// popover resuming from its leave animation re-registers) and ignores a null handle, which is
    /// what the HWND-free test seams carry.
    /// </summary>
    /// <param name="handle">The popup's window handle.</param>
    /// <param name="popup">
    /// The popup itself, when the caller has one, so app deactivation can dismiss it. Optional: the
    /// HWND-free test seams register a handle alone.
    /// </param>
    internal void Register(IntPtr handle, IDismissibleOverlay? popup = null)
    {
        if (handle == IntPtr.Zero)
            return;
        lock (_gate)
        {
            if (!_live.Contains(handle))
                _live.Add(handle);
            if (popup is not null)
                _dismissable[handle] = popup;
        }
    }

    /// <summary>Drop <paramref name="handle"/> from the registry. A no-op if it isn't in it.</summary>
    internal void Unregister(IntPtr handle)
    {
        lock (_gate)
        {
            _live.Remove(handle);
            _dismissable.Remove(handle);
        }
    }

    /// <summary>
    /// The application gained or lost the foreground. On loss every live popup is dismissed — newest
    /// first, so a chain unwinds from its tip — and the reclaim policy is latched off until the
    /// application comes back. Idempotent: a second deactivation dismisses nothing new, because
    /// WM_ACTIVATEAPP(FALSE) reaches every top-level window of the process, not just one.
    /// Dismissal unregisters, so the snapshot is taken before the loop.
    /// </summary>
    internal void NotifyAppActivationChanged(bool active)
    {
        if (AppActive == active)
            return;
        AppActive = active;
        if (active)
        {
            AppActivationChanged?.Invoke(true);
            return;
        }

        var snapshot = LivePopups;
        for (int i = snapshot.Count - 1; i >= 0; i--)
        {
            IDismissibleOverlay? popup;
            lock (_gate)
                _dismissable.TryGetValue(snapshot[i], out popup);
            popup?.DismissForEscape();
        }

        AppActivationChanged?.Invoke(false);
    }

    /// <summary>
    /// The application gained (true) or lost (false) the foreground. Popups above are dismissed
    /// directly because this registry holds them; anything else that has to unwind when the process
    /// goes to the background — a code editor's armed two-stroke prefix — subscribes here, since
    /// this is where <c>WM_ACTIVATEAPP</c> already arrives.
    /// </summary>
    internal event Action<bool>? AppActivationChanged;

    /// <summary>Ask the live registry whether <paramref name="myHandle"/> should take capture back.</summary>
    /// <remarks>
    /// Gated on <see cref="AppActive"/>: while the process is in the background there is nothing to
    /// reclaim capture for, and trying is what leaves the popup stranded. The static overload below
    /// stays the pure two-state policy — app activation is state, not policy.
    /// </remarks>
    internal bool ShouldReclaim(IntPtr lostTo, IntPtr myHandle)
    {
        if (!AppActive)
            return false;
        lock (_gate)
            return ShouldReclaim(lostTo, _live, myHandle);
    }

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
