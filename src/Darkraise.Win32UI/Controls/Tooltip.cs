namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// Hover-triggered floating label — mirrors the web template's
/// <c>&lt;Tooltip&gt;</c>. Reuses <see cref="Popover"/>'s popup-window
/// machinery and positioning logic; differs in three behaviours:
/// <list type="bullet">
///   <item>The trigger fires on hover, not click. The open is deferred by
///   <see cref="OpenDelay"/> (default 500 ms) so quickly passing the cursor
///   over a row of buttons doesn't flash a tooltip per button.</item>
///   <item>The popup does <em>not</em> capture the mouse — the user must be
///   able to keep interacting with the rest of the UI while the tip is
///   visible.</item>
///   <item>Leaving the target hides the tooltip immediately; clicking
///   anywhere also dismisses it.</item>
/// </list>
/// </summary>
public class Tooltip : Popover
{
    public Tooltip()
    {
        // Tooltips lean compact — smaller padding than the default Popover.
        ContentPadding = 6;
    }

    /// <summary>How long the cursor must dwell on the target before the tooltip opens.</summary>
    public System.TimeSpan OpenDelay { get; set; } = System.TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// When true (the default), the tooltip is positioned relative to the mouse cursor (captured where the
    /// dwell completed) rather than the trigger's edge. <see cref="Popover.Placement"/> and
    /// <see cref="Popover.Offset"/> still configure the side and gap — now relative to the cursor point. Set
    /// false to anchor to the trigger's edge like a plain <see cref="Popover"/> (e.g. a sidebar rail tip).
    /// </summary>
    public bool AnchorToCursor { get; set; } = true;

    /// <summary>
    /// When true (and <see cref="AnchorToCursor"/> is on), the tooltip TRACKS the cursor while open,
    /// repositioning to follow the pointer as it moves over the target. Default false: the tip opens at the
    /// cursor where the dwell completed and stays put.
    /// </summary>
    public bool FollowCursor { get; set; }

    private RECT _cursorAnchor;
    private bool _cursorAnchorValid;

    /// <inheritdoc/>
    protected override bool CapturesMouseOnOpen => false;

    /// <inheritdoc/>
    protected override bool DismissesOtherPopoversOnOpen => false;

    private long _enterTimestamp;
    private bool _hoverPending;

    protected override void AttachTrigger(Control target)
    {
        // Override the click-toggle behaviour from Popover with hover wiring.
        target.MouseEntered += OnTargetEntered;
        target.MouseExited += OnTargetExited;
        // A click is a real action (e.g. opening a popover on the same trigger),
        // so cancel any pending dwell and hide an open tip — otherwise the
        // deferred hover-open fires later and would sit on top of whatever the
        // click opened. Mirrors the documented "clicking dismisses it".
        target.Click += OnTargetClicked;
    }

    protected override void DetachTrigger(Control target)
    {
        target.MouseEntered -= OnTargetEntered;
        target.MouseExited -= OnTargetExited;
        target.Click -= OnTargetClicked;
        // Without this, detaching mid-hover leaves the dwell shim ticking with
        // no MouseExited handler left to stop it — the tip would open later,
        // anchored to a target it is no longer attached to. Runs before the
        // Target property is reassigned, so CancelHover still sees the old
        // target's window to unregister from.
        CancelHover();
    }

    private void OnTargetEntered()
    {
        // Capture the timestamp; defer Open() by polling on the target's
        // OwnerWindow frame scheduler. Using the FrameScheduler avoids
        // creating a per-tooltip SetTimer + the WndProc routing that goes
        // with it; the 8 ms granularity is overkill for a 500 ms delay but
        // costs nothing extra since the scheduler is already running for
        // other animated controls.
        _enterTimestamp = System.Environment.TickCount64;
        _hoverPending = true;
        var win = TargetOwnerWindow();
        if (win?.FrameScheduler is { } fs)
        {
            // The shim is never added to the visual tree, so it has no OwnerWindow of its own. Give it the
            // target's window before registering: FrameScheduler.Tick drops any continuous control whose
            // OwnerWindow is null (treating it as orphaned), which would otherwise unregister the shim
            // before its first tick — so the dwell timer would never advance and the tooltip never opens.
            _hoverTickShim.OwnerWindow = win;
            fs.RegisterContinuous(_hoverTickShim);
        }
    }

    private void OnTargetExited() => CancelHover();

    private void OnTargetClicked() => CancelHover();

    private void CancelHover()
    {
        _hoverPending = false;
        var win = TargetOwnerWindow();
        if (win?.FrameScheduler is { } fs)
            fs.UnregisterContinuous(_hoverTickShim);

        if (IsOpen)
            IsOpen = false;
        // Re-capture the cursor on the next open rather than reusing the previous tip's point.
        _cursorAnchorValid = false;
    }

    /// <summary>Anchor to the cursor (captured at open) when <see cref="AnchorToCursor"/>; else the trigger edge.</summary>
    private protected override RECT GetTriggerScreenRect()
    {
        if (!AnchorToCursor)
            return base.GetTriggerScreenRect();
        if (!_cursorAnchorValid)
            CaptureCursorAnchor();
        return _cursorAnchor;
    }

    private void CaptureCursorAnchor()
    {
        NativeMethods.GetCursorPos(out var pt);
        // A zero-size rect at the cursor: the positioner then places the popup relative to that point.
        _cursorAnchor = new RECT
        {
            Left = pt.X,
            Top = pt.Y,
            Right = pt.X,
            Bottom = pt.Y,
        };
        _cursorAnchorValid = true;
    }

    // FrameScheduler.RegisterContinuous wants an IFrameTickable instance,
    // not a delegate. Tooltip itself isn't a Control (it's a Popover which
    // is) so we wrap the tick callback in a tiny shim that the scheduler
    // can register.
    private sealed class HoverTickShim(Tooltip owner) : Control, Graphics.IFrameTickable
    {
        private readonly Tooltip _owner = owner;

        void Graphics.IFrameTickable.OnFrameTick(float deltaMs) => _owner.OnHoverTick();
    }

    private HoverTickShim? _hoverTickShimInstance;
    private HoverTickShim _hoverTickShim => _hoverTickShimInstance ??= new HoverTickShim(this);

    private bool Following => FollowCursor && AnchorToCursor;

    private void OnHoverTick()
    {
        // Follow phase: while the tip is open, keep ticking to track the cursor.
        if (IsOpen)
        {
            if (Following)
                UpdateCursorFollow();
            return;
        }

        if (!_hoverPending)
            return;
        long elapsed = System.Environment.TickCount64 - _enterTimestamp;
        if (elapsed >= (long)OpenDelay.TotalMilliseconds)
        {
            _hoverPending = false;
            // Snapshot the cursor where the dwell completed so the tip opens at the pointer, not the edge.
            if (AnchorToCursor)
                CaptureCursorAnchor();
            // Stop ticking once open — unless we must keep polling the cursor to follow it.
            if (!Following)
                TargetOwnerWindow()?.FrameScheduler?.UnregisterContinuous(_hoverTickShim);
            IsOpen = true;
        }
    }

    private void UpdateCursorFollow()
    {
        NativeMethods.GetCursorPos(out var pt);
        if (_cursorAnchorValid && pt.X == _cursorAnchor.Left && pt.Y == _cursorAnchor.Top)
            return; // cursor unchanged — skip the redundant window move
        _cursorAnchor = new RECT
        {
            Left = pt.X,
            Top = pt.Y,
            Right = pt.X,
            Bottom = pt.Y,
        };
        _cursorAnchorValid = true;
        RepositionPopup();
    }

    private Window? TargetOwnerWindow() => Target?.FindOwnerWindow();
}
