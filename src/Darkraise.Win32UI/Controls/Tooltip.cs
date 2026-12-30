namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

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
        // Tooltips lean compact — overlays.md Tooltip Anatomy: "Padding: SpacingSm
        // horizontal, SpacingXs vertical".
        ContentInsets = new Layout.Padding(Tokens.SpacingSm, Tokens.SpacingXs);
    }

    /// <summary>How long the cursor must dwell on the target before the tooltip opens.</summary>
    [ThemeExempt(
        "spec'd interaction dwell, not motion — overlays.md Tooltip States: 'Dwell 500ms -> open'; no Motion* token "
            + "applies, and binding one would zero the dwell under reduced motion, opening tooltips instantly on hover"
    )]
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

    /// <summary>
    /// When true, the tooltip also shows while <see cref="Popover.Target"/> is disabled, to say why it is. The target
    /// itself still gets no hover, press or click. The tip goes when the target is enabled under the pointer, and
    /// always waits the full <see cref="OpenDelay"/>. Default false.
    /// </summary>
    public bool ShowWhenDisabled
    {
        get => _showWhenDisabled;
        set
        {
            if (_showWhenDisabled == value)
                return;
            _showWhenDisabled = value;
            if (Target is not { } target)
                return;
            if (value)
            {
                ListenWhileDisabled(target);
                return;
            }
            StopListeningWhileDisabled(target);
            if (!target.Enabled)
                CancelHover(); // nothing would tell the tip that the pointer left
        }
    }

    private bool _showWhenDisabled;

    /// <summary>
    /// Grace period (ms) after the pointer leaves the trigger during which the popup stays open,
    /// crossable by moving the pointer into the popup content itself before it elapses (the
    /// <c>SpacingSm</c> gap between trigger and card). 0 (the default) short-circuits straight to the
    /// existing instant-close path — a plain tooltip is inert text, never interactive, so there is
    /// nothing in it worth crossing the gap for. <see cref="HoverCard"/> overrides 300.
    /// </summary>
    [ThemeExempt("behavioral sentinel — 0 means 'no grace period, take the instant-close path', not a motion duration")]
    protected virtual int CloseGraceMs => 0;

    internal int CloseGraceMsForTest => CloseGraceMs;

    /// <summary>
    /// Whether closing this popup stamps the shared warm-chain timestamp, and whether opening it
    /// checks that timestamp to skip the dwell. True for a plain <see cref="Tooltip"/> — scrubbing
    /// along a toolbar reads each label without paying the dwell per button.
    /// <see cref="HoverCard"/> overrides false: its longer dwell always applies ("so scans don't
    /// detonate cards"), and a fast toolbar scrub must never warm-open a hover card either.
    /// </summary>
    protected virtual bool ParticipatesInWarmChain => true;

    internal bool ParticipatesInWarmChainForTest => ParticipatesInWarmChain;

    // Warm chain (decision 3): a static timestamp shared by every Tooltip/HoverCard on the process —
    // "per-UI-thread" in the design doc, but Win32UI only ever drives one UI thread's worth of hover
    // interaction at a time in practice, so a single static keeps this simple (KISS) rather than
    // adding ThreadStatic machinery nothing else in the framework uses.
    private static long _lastWarmCloseTick = long.MinValue;
    private const int WarmChainWindowMs = 300;

    /// <summary>Test seam: reset the shared warm-chain timestamp so one test's close can't warm-open
    /// a tooltip in an unrelated test.</summary>
    internal static void ResetWarmChainForTest() => Volatile.Write(ref _lastWarmCloseTick, long.MinValue);

    internal static long LastWarmCloseTickForTest => Volatile.Read(ref _lastWarmCloseTick);

    private RECT _cursorAnchor;
    private bool _cursorAnchorValid;

    /// <inheritdoc/>
    protected override bool CapturesMouseOnOpen => false;

    /// <inheritdoc/>
    protected override bool DismissesOtherPopoversOnOpen => false;

    // Open-dwell and close-grace both accumulate real per-tick deltaMs (the NumberInputStepper
    // auto-repeat precedent) rather than diffing against a captured start timestamp, so a test can
    // drive them deterministically via AdvanceHoverClockForTest without a wall clock.
    private bool _hoverPending;
    private float _dwellElapsedMs;
    private bool _closeGracePending;
    private float _closeGraceElapsedMs;

    internal bool IsHoverPendingForTest => _hoverPending;

    internal bool IsCloseGracePendingForTest => _closeGracePending;

    /// <summary>Test seam — arms the close grace without a real pointer leaving the trigger.</summary>
    internal void StartCloseGraceForTest() => StartCloseGrace();

    protected override void AttachTrigger(Control target)
    {
        // Override the click-toggle behaviour from Popover with hover wiring.
        target.MouseEntered += OnTargetEntered;
        target.MouseExited += OnTargetExited;
        if (ShowWhenDisabled)
            ListenWhileDisabled(target);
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
        if (ShowWhenDisabled)
            StopListeningWhileDisabled(target);
        target.Click -= OnTargetClicked;
        // Without this, detaching mid-hover leaves the dwell shim ticking with
        // no MouseExited handler left to stop it — the tip would open later,
        // anchored to a target it is no longer attached to. The unregister no
        // longer depends on reaching the window through this target, so it
        // holds however detached the target already is.
        CancelHover();
    }

    /// <summary>
    /// Starts the dwell as the pointer entering the target would. For a control that attaches its one
    /// shared tooltip while the pointer is already inside it (a tab or a cell under the pointer), whose
    /// <see cref="Control.MouseEntered"/> fired before the tooltip was listening.
    /// </summary>
    internal void BeginHover() => OnTargetEntered();

    private void OnTargetEntered() => EnterTarget(warm: true);

    private void ListenWhileDisabled(Control target)
    {
        target.DisabledMouseEntered += OnDisabledTargetEntered;
        target.DisabledMouseExited += OnDisabledTargetExited;
    }

    private void StopListeningWhileDisabled(Control target)
    {
        target.DisabledMouseEntered -= OnDisabledTargetEntered;
        target.DisabledMouseExited -= OnDisabledTargetExited;
    }

    // Never warm: a click that disables its own button closed the tip a moment ago, and would re-open it at once.
    private void OnDisabledTargetEntered() => EnterTarget(warm: false);

    private void OnDisabledTargetExited()
    {
        if (Target is not { Enabled: true })
        {
            OnTargetExited();
            return;
        }
        // Enabled under the pointer: what the tip says no longer holds, so it goes without a grace period, and the
        // hover that starts now must not find the chain warm and bring it straight back.
        bool wasOpen = IsOpen;
        CancelHover();
        if (wasOpen)
            Volatile.Write(ref _lastWarmCloseTick, long.MinValue);
    }

    private void EnterTarget(bool warm)
    {
        if (_closeGracePending)
        {
            // Re-entering the trigger mid-grace cancels the close countdown — the popup is already
            // open, there is no dwell to restart.
            CancelCloseGrace();
            return;
        }
        if (IsOpen)
            return;

        StartDwell(warm);
    }

    private void OnTargetExited()
    {
        if (CloseGraceMs <= 0 || !IsOpen)
        {
            // Zero grace (plain Tooltip) — or the pointer left while still mid-dwell, before
            // anything opened — short-circuits straight to the original instant-close path.
            CancelHover();
            return;
        }
        StartCloseGrace();
    }

    private void OnTargetClicked() => CancelHover();

    private void StartDwell(bool warm)
    {
        if (warm && ParticipatesInWarmChain && IsWithinWarmChainWindow())
        {
            // Warm state (decision 3): an adjacent sibling opens with no dwell.
            OpenInstantly();
            return;
        }

        _hoverPending = true;
        _dwellElapsedMs = 0f;
        SyncShimRegistration();
    }

    private static bool IsWithinWarmChainWindow()
    {
        long last = Volatile.Read(ref _lastWarmCloseTick);
        return last != long.MinValue && System.Environment.TickCount64 - last <= WarmChainWindowMs;
    }

    private void OpenInstantly()
    {
        _hoverPending = false;
        _dwellElapsedMs = 0f;
        // Snapshot the cursor where the dwell would have completed so the tip opens at the pointer.
        if (AnchorToCursor)
            CaptureCursorAnchor();
        SyncShimRegistration();
        IsOpen = true;
    }

    private void StartCloseGrace()
    {
        _closeGracePending = true;
        _closeGraceElapsedMs = 0f;
        SyncShimRegistration();
    }

    private void CancelCloseGrace()
    {
        _closeGracePending = false;
        _closeGraceElapsedMs = 0f;
        SyncShimRegistration();
    }

    /// <summary>
    /// Any close of an OPEN warm participant must stamp the warm chain and drop stale dwell/grace
    /// state — including closes that bypass <see cref="CancelHover"/> entirely, like Esc-dismissal
    /// (<see cref="IDismissibleOverlay.DismissForEscape"/> calls <c>Close()</c> directly) or an
    /// ancestor <see cref="ScrollViewer"/> auto-closing the popup. Routing all of that through this
    /// one override keeps the "any warm participant closes" rule (decision 3) and the idle-zero shim
    /// unregistration correct regardless of which path triggered the close.
    /// </summary>
    protected override void Close()
    {
        bool wasOpen = IsOpen;
        _hoverPending = false;
        _dwellElapsedMs = 0f;
        _closeGracePending = false;
        _closeGraceElapsedMs = 0f;
        UnregisterShim();
        if (wasOpen && ParticipatesInWarmChain)
            Volatile.Write(ref _lastWarmCloseTick, System.Environment.TickCount64);
        base.Close();
    }

    /// <summary>Pointer crossed the <c>SpacingSm</c> gap onto the card itself — cancels a pending close grace.</summary>
    protected override void OnPopupPointerEnter()
    {
        base.OnPopupPointerEnter();
        if (_closeGracePending)
            CancelCloseGrace();
    }

    /// <summary>
    /// Pointer left the card — re-arms the same close grace (symmetric: the gap is crossable in both
    /// directions). No-op for a plain Tooltip (<see cref="CloseGraceMs"/> 0), whose surface is inert.
    /// </summary>
    protected override void OnPopupPointerExit()
    {
        base.OnPopupPointerExit();
        if (CloseGraceMs > 0 && IsOpen)
            StartCloseGrace();
    }

    private void CancelHover()
    {
        _hoverPending = false;
        _dwellElapsedMs = 0f;
        _closeGracePending = false;
        _closeGraceElapsedMs = 0f;
        UnregisterShim();

        if (IsOpen)
            IsOpen = false; // routes through the Close() override above: clears state again + stamps the warm chain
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
        InputState.GetCursorPos(out var pt);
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

        void Graphics.IFrameTickable.OnFrameTick(float deltaMs) => _owner.OnHoverTick(deltaMs);
    }

    private HoverTickShim? _hoverTickShimInstance;
    private HoverTickShim _hoverTickShim => _hoverTickShimInstance ??= new HoverTickShim(this);

    internal Control HoverTickShimForTest => _hoverTickShim;

    private bool Following => FollowCursor && AnchorToCursor;

    /// <summary>Register the shim if the open dwell, close grace, or cursor-follow needs ticks; unregister otherwise.</summary>
    private void SyncShimRegistration()
    {
        if (_hoverPending || _closeGracePending || Following)
            RegisterShim();
        else
            UnregisterShim();
    }

    private void RegisterShim()
    {
        var win = TargetOwnerWindow();
        if (win?.FrameScheduler is { } fs)
        {
            // The shim is never added to the visual tree, so it has no OwnerWindow of its own. Give it the
            // target's window before registering: FrameScheduler.Tick drops any continuous control whose
            // OwnerWindow is null (treating it as orphaned), which would otherwise unregister the shim
            // before its first tick — so the dwell/grace timer would never advance.
            _hoverTickShim.OwnerWindow = win;
            fs.RegisterContinuous(_hoverTickShim);
        }
    }

    /// <summary>
    /// Unregister through the window the shim was REGISTERED with, which <see cref="RegisterShim"/>
    /// stamped on it. Re-resolving through the target instead fails silently the moment teardown has
    /// detached it — <see cref="ContainerControl.DisposeTree"/> nulls Parent before calling Dispose,
    /// and <c>FindOwnerWindow</c> walks Parent only — leaving the shim in the scheduler for the rest
    /// of the window's life. The target walk stays as a fallback for a shim that was never stamped,
    /// where there is nothing registered to remove anyway.
    /// </summary>
    private void UnregisterShim()
    {
        var win = _hoverTickShim.OwnerWindow ?? TargetOwnerWindow();
        win?.FrameScheduler?.UnregisterContinuous(_hoverTickShim);

        // Back to the unstamped state RegisterShim expects, and no reference held to a window that
        // may now be disposed.
        _hoverTickShim.OwnerWindow = null;
    }

    /// <summary>Test seam: drives the REAL tick path (via the shim's <c>IFrameTickable</c> dispatch)
    /// with a synthetic delta — no wall clock, no live FrameScheduler registration required.</summary>
    internal void AdvanceHoverClockForTest(float deltaMs) => ((Graphics.IFrameTickable)_hoverTickShim).OnFrameTick(deltaMs);

    private void OnHoverTick(float deltaMs)
    {
        if (IsOpen)
        {
            // Follow phase: while the tip is open, keep ticking to track the cursor.
            if (Following)
                UpdateCursorFollow();

            if (_closeGracePending)
            {
                _closeGraceElapsedMs += deltaMs;
                if (_closeGraceElapsedMs >= CloseGraceMs)
                    CancelHover(); // grace elapsed with the pointer over neither trigger nor card — normal close path
            }
            return;
        }

        if (!_hoverPending)
            return;
        _dwellElapsedMs += deltaMs;
        if (_dwellElapsedMs >= (float)OpenDelay.TotalMilliseconds)
            OpenInstantly();
    }

    private void UpdateCursorFollow()
    {
        InputState.GetCursorPos(out var pt);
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

    // A popover's content has no window above it: it borrows the trigger's as its OwnerWindow.
    private Window? TargetOwnerWindow() => Target?.OwnerWindow ?? Target?.FindOwnerWindow();
}
