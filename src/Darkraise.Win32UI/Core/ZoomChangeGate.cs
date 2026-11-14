namespace Darkraise.Win32UI.Core;

/// <summary>
/// Holds an app-zoom change for a window until nothing is in the middle of using that window.
/// Re-laying a window out under a live drag or inside the OS resize loop is what this exists to
/// prevent. Pure state — it owns no window, touches nothing native, and takes no locks — so the
/// deferral rules can be verified on their own. UI thread only, like all window bookkeeping.
/// </summary>
internal sealed class ZoomChangeGate
{
    private float _pending;

    /// <summary>A mouse gesture owns the window: an explicit capture, or the implicit press capture
    /// every mouse-down takes.</summary>
    internal bool IsGesturing { get; set; }

    /// <summary>The OS is running its modal move/size loop for this window.</summary>
    internal bool IsInSizeMove { get; set; }

    /// <summary>The window is being torn down: a held change is never applied.</summary>
    internal bool IsClosed { get; set; }

    internal bool Blocked => IsClosed || IsGesturing || IsInSizeMove;

    internal bool HasPending { get; private set; }

    /// <summary>Record the newest requested factor, replacing any factor still waiting: a zoom in
    /// and back out during one drag must end where the user left it, not replay both steps.</summary>
    internal void Request(float factor)
    {
        _pending = factor;
        HasPending = true;
    }

    /// <summary>Forget a waiting factor without applying it. A window that is torn down and shown again
    /// adopts the current app zoom from scratch, so a factor held from before the close is stale.</summary>
    internal void DiscardPending() => HasPending = false;

    /// <summary>Hand over the waiting factor when nothing blocks it, and forget it.</summary>
    internal bool TryTake(out float factor)
    {
        if (Blocked || !HasPending)
        {
            factor = 0f;
            return false;
        }
        factor = _pending;
        HasPending = false;
        return true;
    }
}
