namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Shared popup window used by both Menu (dropdown) and ContextMenu.
/// Renders menu items vertically with icon area, text, shortcut, and sub-popup support.
/// </summary>
internal partial class MenuPopup
    : Control,
        IKeyboardNavigableOverlay,
        IOverlayHost,
        IScaleVolatilePopup,
        Automation.Providers.IAutomationFragmentSource
{
    /// <summary>
    /// A self-painting leaf overlay: it clears its popup window to <c>SurfaceOverlay</c> and paints
    /// its own rows onto that (it hosts no child <see cref="Control"/>s — its "children" are
    /// <see cref="MenuItem"/> DATA, and its <see cref="Control.Parent"/> is never set, since the popup is a
    /// top-level window).
    ///
    /// Both surface seams are declared because a caller can reasonably reach for either, and a wrong
    /// answer here is invisible-on-overlay (<c>Surface1</c> at 1.035:1):
    /// <see cref="Control.ProvidedSurface"/> states what it paints for anything resting on it, and
    /// <see cref="Control.HostSurfaceOverride"/> (set in the constructor) states what its own rows
    /// rest on — the surface it paints itself. Without the override, <see cref="Control.HostSurface"/>
    /// would dead-end at <c>Base</c> through the null Parent, so a host-aware sweep of
    /// <see cref="MenuRendering"/> would silently step to <c>Surface1</c> on an overlay while the
    /// <see cref="DropdownMenu"/> path (a real <see cref="Popover"/>) resolved <c>Overlay</c> — one
    /// shared renderer, two answers.
    /// </summary>
    protected internal override SurfaceLevel? ProvidedSurface => SurfaceLevel.Overlay;

    private readonly List<MenuItem> _items;
    private readonly Action? _onDismiss;
    private int _highlightedIndex = -1;

    // Task 4.5c made _highlightedIndex serve BOTH mouse hover AND keyboard navigation (the shared
    // highlight). This records who last set it so the pointer leaving the strip (RouteMove miss) can
    // drop a MOUSE-driven highlight — a stale row glued under a stationary cursor — without wiping a
    // keyboard selection the user arrowed to.
    private enum HighlightSource
    {
        None,
        Mouse,
        Keyboard,
    }

    private HighlightSource _highlightSource = HighlightSource.None;
    private MenuPopup? _subPopup;
    private MenuPopup? _parent; // null for the root popup (which owns mouse capture)
    private readonly MenuTypeAhead _typeAhead = new();

    // ── Height cap and scrolling (XP-151) ──

    private MenuRowLayout? _rows;
    private int _popupWidth;
    private int _popupHeight; // logical; 0 until LayOut runs, so a popup that was never sized never scrolls
    private int _scrollOffset;
    private readonly ScrollbarPainter _scrollbar = new();
    private MenuPopup? _scrollbarPress; // root only: the popup whose strip the held left button pressed

    private MenuRowLayout Rows => _rows ??= new MenuRowLayout(_items, Tokens.ControlHeight, MenuRendering.SeparatorHeight);

    /// <summary>The rows show between the 1 px top and bottom borders.</summary>
    private int ViewportHeight => Math.Max(0, _popupHeight - 2);

    private int MaxScroll => _popupHeight <= 0 ? 0 : Math.Max(0, Rows.TotalHeight - ViewportHeight);

    private int ScrollbarReserve => MaxScroll > 0 ? ScrollbarPainter.StripWidth : 0;

    private Layout.Rectangle ScrollbarTrack =>
        new(_popupWidth - 1 - ScrollbarPainter.StripWidth, 1, ScrollbarPainter.StripWidth, ViewportHeight);

    /// <summary>Move the rows to <paramref name="offset"/>, clamped to the scrollable range; true when they moved.</summary>
    private bool SetScrollOffset(int offset)
    {
        int clamped = Math.Clamp(offset, 0, MaxScroll);
        if (clamped == _scrollOffset)
            return false;
        _scrollOffset = clamped;
        Invalidate();
        return true;
    }

    /// <summary>
    /// The control that opened this chain (root popup only) — a Menu bar, or whatever control
    /// invoked a ContextMenu/TabControl overflow. Esc-close returns focus here.
    /// </summary>
    internal Control? Trigger { get; init; }

    /// <summary>
    /// Screen rect of the bar item that opened this menu (root popup only). A mouse-up there is the
    /// tail of the opening click, so it must NOT dismiss — otherwise a click-to-open menubar would
    /// close the instant the button is released.
    /// </summary>
    internal RECT? TriggerScreenRect { get; init; }

    /// <summary>
    /// HWND the menu was opened from (root popup only) — the popup opens on that window's monitor,
    /// so its DPI scales the logically measured menu size to physical window pixels.
    /// </summary>
    internal IntPtr OwnerHandle { get; init; }

    /// <summary>Whether the chain fades out as it closes (root popup only); see <see cref="ContextMenu.FadesOut"/>.</summary>
    internal bool FadesOut { get; init; } = true;
    private float _dpiScale = 1f;
    private bool _dismissing; // re-entrancy guard on the root, set while tearing the chain down
    private D2DRenderTargetManager? _d2dManager;
    private Direct2DDrawingContext? _d2dContext;
    private readonly PopupRenderTargetResizer _d2dResizer;

    // ── Enter/leave animation (own-popup-HWND WM_TIMER, mirrors Popover) ──
    // ON-8: visual parity with DropdownMenu (which animates via Popover) is the point — same
    // mechanism, same curve, same tempo. The 0.98/anchor-edge pivot correction for the whole Pop
    // family is a separately tracked ON-8 remainder; this stays on Popover's plain centred zoom.
    private const int AnimTimerId = 0x4D50; // 'MP'
    private float _animProgress; // 0 = hidden, 1 = fully shown
    private bool _animRunning;
    private bool _leaving; // window kept alive (non-interactive to new input) until the leave finishes
    private long _lastAnimTick;

    private static float EnterDurationMs => ThemeTokens.MotionOpenMs;

    private static float ExitDurationMs => ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor;

    internal static float EnterDurationMsForTest => EnterDurationMs;

    internal static float ExitDurationMsForTest => ExitDurationMs;

    internal bool IsAnimatingForTest => _animRunning;

    /// <inheritdoc />
    bool IOverlayHost.IsEnterInProgress => !_leaving && _animProgress < 1f;

    private MenuPopup Root => _parent is null ? this : _parent.Root;

    /// <summary>The DWM frame border colour last resolved from the tokens and pushed at <see cref="Control.Handle"/>.</summary>
    private uint _pushedBorderColor;

    internal uint PushedDwmBorderColorForTest => _pushedBorderColor;

    private void PushDwmBorderColor()
    {
        _pushedBorderColor = PopupChrome.ColorRef(Tokens.Border);
        PopupChrome.SetBorderColor(Handle, Tokens.Border);
    }

    /// <summary>The DWM corner-preference value last resolved from <see cref="ThemeTokens.RadiusAxis"/> and pushed at <c>Handle</c>.</summary>
    private int _pushedCornerPreference;

    internal int PushedCornerPreferenceForTest => _pushedCornerPreference;

    /// <summary>
    /// Count of <see cref="PushCornerPreference"/> calls — the resolved VALUE alone can't tell a test whether
    /// a re-theme genuinely re-ran the push or is just reading a stale earlier result, since an unrelated axis
    /// change (e.g. light/dark) resolves to the same corner preference both times. This counter is what makes
    /// that distinction observable.
    /// </summary>
    private int _cornerPreferencePushCount;

    internal int CornerPreferencePushCountForTest => _cornerPreferencePushCount;

    private void PushCornerPreference()
    {
        _pushedCornerPreference = PopupChrome.CornerPreferenceFor(Tokens.RadiusAxis);
        _cornerPreferencePushCount++;
        PopupChrome.RoundCorners(Handle, Tokens.RadiusAxis);
    }

    public MenuPopup(List<MenuItem> items, Action? onDismiss)
    {
        _items = items;
        _onDismiss = onDismiss;
        UsesBoxModel = true;
        HostSurfaceOverride = SurfaceLevel.Overlay; // see ProvidedSurface above
        _d2dResizer = new PopupRenderTargetResizer(ResizeRenderTarget);
    }

    private void ResizeRenderTarget(uint width, uint height) => _d2dManager?.ResizeAndRebind(ref _d2dContext, width, height);

    /// <summary>
    /// The frame border and corner rounding are both DWM window attributes, not something this
    /// paints, so the base repaint alone would leave an open menu wearing the old theme's frame and
    /// corner shape — re-push both. The rows need no walk: they are <see cref="MenuItem"/> data
    /// repainted from the live tokens, and each sub-popup owns its own handle and so receives this
    /// callback itself.
    /// </summary>
    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _rows = null; // a density change moves ControlHeight, so the row tops move
        SetScrollOffset(_scrollOffset);
        _d2dContext?.ClearBrushCache();
        PushDwmBorderColor();
        PushCornerPreference();
    }

    protected override string GetWindowClassName() => "DarkraiseMenuPopup";

    protected override uint GetWindowStyle() => NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN;

    // WS_EX_NOACTIVATE: the menu never takes activation — the owner window keeps focus. Dismiss is
    // driven by mouse capture (an outside click), NOT by WM_ACTIVATE: an activation-based dismiss
    // fired instantly because opening the menu re-focuses the owner inside its own input handling.
    // WS_EX_LAYERED: same reason as Popover — the panel fill and DWM border live outside the
    // render target, so an in-target opacity layer faded only the item rows while the panel
    // arrived opaque. Whole-window alpha composites panel, border, and rows as one unit.
    protected override uint GetWindowExStyle() =>
        NativeConstants.WS_EX_TOPMOST
        | NativeConstants.WS_EX_TOOLWINDOW
        | NativeConstants.WS_EX_NOACTIVATE
        | NativeConstants.WS_EX_LAYERED;

    protected override uint GetExtraClassStyle() => NativeConstants.CS_DROPSHADOW;

    public void Show(int screenX, int screenY, IDrawingContext? measureContext = null) =>
        Show(
            new RECT
            {
                Left = screenX,
                Top = screenY,
                Right = screenX,
                Bottom = screenY,
            },
            PopoverPlacement.BottomStart,
            measureContext
        );

    /// <summary>
    /// Show the popup anchored to <paramref name="anchorScreenRect"/> with the given placement, flipping and
    /// clamping to the monitor work area so a menu near a screen edge (e.g. a tray menu at the bottom of the
    /// screen) opens the other way instead of running off-screen.
    /// </summary>
    public void Show(RECT anchorScreenRect, PopoverPlacement placement, IDrawingContext? measureContext = null)
    {
        _dpiScale = DpiUtil.ScaleFor(_parent?.Handle ?? OwnerHandle);
        var work = PopoverPositioner.WorkAreaFor(anchorScreenRect);
        // Floored, not rounded: a logical height that rounds up comes back one physical pixel taller than the work
        // area, and the positioner's clamp then pushes the top row above the screen again.
        var (w, h) = LayOut((int)MathF.Floor(work.Height / _dpiScale), measureContext);
        int pw = DpiUtil.ToPhysical(w, _dpiScale),
            ph = Math.Min(DpiUtil.ToPhysical(h, _dpiScale), work.Height);
        var pos = PopoverPositioner.Calculate(anchorScreenRect, pw, ph, placement, offset: 0, showArrow: false);
        CreateHandleCore(IntPtr.Zero, pos.X, pos.Y, pw, ph);
        PopupSurfaces.Register(this);

        // DWM Radius-axis corner shape + themed border (Windows 11+), like Popover.
        PushCornerPreference();
        PushDwmBorderColor();

        // A popup HWND needs its OWN D2D render target. Without it WM_PAINT falls through to
        // DefWindowProc and the menu never draws — the "right-click shows nothing" bug. Created
        // before ShowWindow so the first paint has a target.
        _d2dManager = new D2DRenderTargetManager(Handle, () => _dpiScale);
        _d2dManager.Create();
        _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext, _d2dManager);

        // Seed the layered alpha BEFORE showing, or the first composited frame is an opaque panel.
        ApplyWindowAlpha(0f);

        // Show WITHOUT activating (like Popover): the owner keeps focus so there is no activation
        // thrash. The ROOT popup takes mouse capture so every click is routed here — inside clicks
        // select an item, outside clicks dismiss — and moves/clicks are dispatched across the
        // sub-menu chain by screen coordinate (see RouteMove/RouteClick).
        NativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            // Kept hidden for a driven process that shows nothing; the menu is open in every other way.
            (Window.DrivenPopupsOffScreen ? 0u : NativeConstants.SWP_SHOWWINDOW)
                | NativeConstants.SWP_NOACTIVATE
                | NativeConstants.SWP_NOMOVE
                | NativeConstants.SWP_NOSIZE
                | NativeConstants.SWP_NOZORDER
        );

        RunOpenSequence(TakeNativeCapture);
    }

    /// <summary>
    /// Everything <c>Show</c> does around the native capture grab, as ONE ordered statement list. Three
    /// separate defects came out of this ordering, so it exists exactly once: <c>Show</c> and the
    /// HWND-free test seam both run THIS method, and <paramref name="takeCapture"/> — the only step
    /// that needs a live window — is the sole substitution. Reordering a line here is caught by the
    /// unit tests; there is no second copy for them to agree with while production drifts.
    ///
    /// Returns whether the popup entered (see <see cref="CompleteShow"/>).
    /// </summary>
    private bool RunOpenSequence(Action takeCapture)
    {
        // Running after the window exists rather than at Show's first line is safe: the popup holds no
        // capture and no focus until this method, so nothing between can route a dismissal into it.
        BeginShow();
        if (_parent is null)
        {
            RegisterAsCaptureRoot();
            takeCapture();
        }
        return CompleteShow();
    }

    private void TakeNativeCapture() => NativeMethods.SetCapture(Handle);

    /// <summary>
    /// Clear the teardown guard so a reused popup opens interactive. <see cref="_dismissing"/> is a
    /// one-way re-entrancy latch with no other reset site: a stale <c>true</c> makes every later
    /// outside click, item activation and Esc on this chain a silent no-op.
    /// </summary>
    private void BeginShow()
    {
        if (_parent is null)
            _dismissing = false;
    }

    /// <summary>
    /// The root popup's registrations, in the order the synchronous capture handoff demands. Both must
    /// precede <c>SetCapture</c>: that call delivers <c>WM_CAPTURECHANGED</c> to the previous owner
    /// inline, so the arbiter has to know about this popup before the owner asks it whether to stand
    /// down, and any dismissal that round-trip triggers runs <see cref="CloseAll"/>'s <c>PopOverlay</c>
    /// inline too — pushing afterwards left the dead popup the window's topmost Esc overlay forever.
    /// </summary>
    private void RegisterAsCaptureRoot()
    {
        OwnerWindow?.InputRouter?.PushOverlay(this);
        PopupCaptureArbiter.Shared.Register(Handle, this);
    }

    /// <summary>
    /// The step <c>Show</c> takes once the window is up: the Pop entrance (ON-8) — window chrome
    /// is already shown, the content fades + zooms in with the same mechanism/curve/tempo as Popover.
    /// Keyboard nav/type-ahead is never gated on it; both are forwarded through
    /// <see cref="IKeyboardNavigableOverlay"/>, independent of <see cref="_animProgress"/>.
    ///
    /// Unless the chain was dismissed inside this very <c>Show</c> — the capture handoff above can
    /// bounce straight back as a dismissal. That teardown is already underway, and playing the
    /// entrance on top of it revived the window with the guard latched: topmost, and deaf to outside
    /// clicks, item activation and Esc alike. Finish the teardown instead. Returns whether it entered.
    /// </summary>
    private bool CompleteShow()
    {
        if (Root._dismissing)
        {
            Teardown();

            // A sub-popup is assigned to its parent's _subPopup by OpenSubPopup BEFORE its Show runs,
            // so tearing it down here would otherwise leave the parent walking a destroyed popup in
            // its hit-test and routing paths.
            if (_parent is { } parent && ReferenceEquals(parent._subPopup, this))
                parent._subPopup = null;
            return false;
        }

        _animProgress = 0f;
        _leaving = false;
        StartAnim();
        return true;
    }

    /// <summary>
    /// Close the whole chain. Real (HWND-shown) popups keep the window alive non-interactively and
    /// play the Pop exit before the real teardown; the HWND-free test seams (never shown — Handle
    /// stays <see cref="IntPtr.Zero"/>) tear down synchronously, exactly as before.
    /// </summary>
    public void CloseAll()
    {
        HideItemTooltip();
        if (_parent is null)
        {
            _scrollbarPress = null;
            // Bookkeeping first, capture last: the capture move below re-enters this window's
            // WM_CAPTURECHANGED synchronously and must find a fully unregistered popup.
            OwnerWindow?.InputRouter?.PopOverlay(this);
            PopupCaptureArbiter.Shared.Unregister(Handle);

            // Hand capture down to the popup this menu opened over — a Popover hosting the control
            // that owns the menu. Releasing instead only notifies the window that HAD capture, so
            // that popover would never learn it may light-dismiss again and would stay open under
            // every subsequent outside click. With nothing underneath, release exactly as before.
            var below = Handle != IntPtr.Zero ? PopupCaptureArbiter.Shared.Topmost : IntPtr.Zero;
            if (below != IntPtr.Zero)
                NativeMethods.SetCapture(below);
            else
                NativeMethods.ReleaseCapture();
        }
        _subPopup?.CloseAll();
        _subPopup = null;
        CancelSubmenuDwell();

        if (Handle != IntPtr.Zero && !_leaving)
        {
            if (!Root.FadesOut)
                HideAtOnce();
            _leaving = true;
            StartAnim();
            return;
        }
        Teardown();
    }

    // The leave still runs to its teardown, unseen. Transitions go off first, since the system animates a hide too.
    private void HideAtOnce()
    {
        int disabled = 1;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeConstants.DWMWA_TRANSITIONS_FORCEDISABLED, ref disabled, sizeof(int));
        NativeMethods.ShowWindow(Handle, NativeConstants.SW_HIDE);
    }

    private void Teardown()
    {
        HideItemTooltip();
        _lastMove = null;
        StopAnim();
        CancelSubmenuDwell();
        _leaving = false;
        _d2dContext?.Dispose();
        _d2dContext = null;
        _d2dManager?.Dispose();
        _d2dManager = null;
        _d2dResizer.Reset();

        // Windows recycles HWND values, so a registration outliving its window would eventually make
        // an unrelated popup stand down for a stranger. Idempotent — CloseAll normally got here first.
        PopupCaptureArbiter.Shared.Unregister(Handle);
        PopupSurfaces.Unregister(this);
        DestroyHandle();
    }

    /// <summary>
    /// Synchronous teardown on dispose — never defer to the leave animation. <c>Control.Dispose</c>
    /// calls this and then <c>DestroyHandle</c> directly, bypassing <see cref="Teardown"/> and with it
    /// the capture-arbiter unregistration; a registration outliving its window is the recycled-HWND
    /// hazard <see cref="Teardown"/> guards against. Mirrors <c>Popover.OnDisposing</c>.
    /// </summary>
    protected override void OnDisposing()
    {
        if (_leaving || Handle != IntPtr.Zero || _d2dManager is not null)
            Teardown();
        _itemTooltip?.Dispose();
        _itemTooltip = null;
        base.OnDisposing();
    }

    // ── Animation driver (per-popup WM_TIMER, mirrors Popover.StartAnim/StopAnim/AdvanceAnim) ──

    private void StartAnim()
    {
        if (Handle == IntPtr.Zero)
            return;
        _lastAnimTick = 0;
        if (!_animRunning)
        {
            NativeMethods.SetTimer(Handle, (IntPtr)AnimTimerId, OverlayMotion.FrameIntervalMs, IntPtr.Zero);
            _animRunning = true;
        }
        NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
    }

    private void StopAnim()
    {
        if (_animRunning && Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, (IntPtr)AnimTimerId);
        _animRunning = false;
    }

    /// <summary>
    /// Sets the whole-window alpha driving the enter/leave fade. Under LWA_ALPHA a fully
    /// transparent window passes mouse input through, but every PARTIAL alpha still hit-tests —
    /// so the <c>_dismissing</c> guard stays load-bearing through the leave.
    /// </summary>
    private void ApplyWindowAlpha(float opacity)
    {
        if (Handle == IntPtr.Zero)
            return;
        byte alpha = (byte)MathF.Round(Math.Clamp(opacity, 0f, 1f) * 255f);
        NativeMethods.SetLayeredWindowAttributes(Handle, 0, alpha, NativeConstants.LWA_ALPHA);
    }

    private void AdvanceAnim()
    {
        long now = Environment.TickCount64;
        float dt = _lastAnimTick == 0 ? OverlayMotion.FrameIntervalMs : Math.Min(now - _lastAnimTick, 100f);
        _lastAnimTick = now;

        float target = _leaving ? 0f : 1f;
        float step = dt / Math.Max(_leaving ? ExitDurationMs : EnterDurationMs, 1f);
        if (_animProgress < target)
            _animProgress = Math.Min(target, _animProgress + step);
        else if (_animProgress > target)
            _animProgress = Math.Max(target, _animProgress - step);

        if (Handle != IntPtr.Zero)
        {
            ApplyWindowAlpha(OverlayMotion.Opacity(_animProgress, !_leaving));
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
        }

        if (_animProgress == target)
        {
            StopAnim();
            if (_leaving)
                Teardown();
        }
    }

    private void HandlePaint()
    {
        NativeMethods.BeginPaint(Handle, out var ps);
        NativeMethods.GetClientRect(Handle, out var clientRect);
        int w = DpiUtil.ToLogical(clientRect.Width, _dpiScale),
            h = DpiUtil.ToLogical(clientRect.Height, _dpiScale);

        if (w > 0 && h > 0 && _d2dManager is not null && _d2dManager.IsCreated && _d2dContext is not null)
        {
            var rt = _d2dManager.RenderTarget;
            rt.BeginDraw();

            var bgColor = D2D1_COLOR_F.FromColor(Tokens.SurfaceOverlay);
            unsafe
            {
                rt.Clear((IntPtr)(&bgColor));
            }

            _d2dContext.BeginFrame();

            // Nothing moves inside the render target — same reason as Popover: the panel fill is
            // the rt.Clear above and the border is a DWM attribute, so a zoom here would scale the
            // rows inside a stationary panel. The whole menu fades as one unit via window alpha.
            var paintArgs = new PaintEventArgs(_d2dContext, new Layout.Rectangle(0, 0, w, h));
            OnPaint(paintArgs);

            int hr = rt.EndDraw(out _, out _);
            if (D2DRenderTargetManager.CheckDeviceLost(hr))
            {
                _d2dContext.Dispose();
                _d2dManager.Recreate();
                _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext, _d2dManager);
                NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
            }
        }

        NativeMethods.EndPaint(Handle, in ps);
    }

    /// <summary>
    /// Size the popup for a work area <paramref name="maxHeight"/> logical pixels tall: a menu that does not fit keeps
    /// that height and scrolls, widened by the scrollbar strip so its rows keep their width. The popup is measured
    /// before its HWND exists, so callers may pass no render context — the shared renderer then falls back to
    /// windowless DirectWrite measurement.
    /// </summary>
    private (int Width, int Height) LayOut(int maxHeight, IDrawingContext? measureContext)
    {
        _rows = null;
        int natural = 2 + Rows.TotalHeight; // border top + bottom around the shared item rows
        _popupHeight = Math.Min(natural, Math.Max(2, maxHeight));
        _popupWidth =
            MenuRendering.ContentWidth(_items, measureContext) + (natural > _popupHeight ? ScrollbarPainter.StripWidth : 0);
        _scrollOffset = Math.Clamp(_scrollOffset, 0, MaxScroll);
        return (_popupWidth, _popupHeight);
    }

    // ── Box model ──

    // No box-model shadow: it would extend outside the popup HWND and be clipped.
    // The popup's drop shadow comes from CS_DROPSHADOW (GetExtraClassStyle).
    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceOverlay,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
        };

    // ── Message routing ──

    internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)
    {
        // Logically closed already (CloseAll's bookkeeping/capture/router-pop ran synchronously) —
        // only paint + the animation timer keep running on this window while the Pop exit finishes.
        if (
            _leaving
            && msg
                is NativeConstants.WM_MOUSEMOVE
                    or NativeConstants.WM_LBUTTONDOWN
                    or NativeConstants.WM_RBUTTONDOWN
                    or NativeConstants.WM_LBUTTONUP
        )
        {
            return IntPtr.Zero;
        }

        // Only the ROOT popup holds capture, so only it receives mouse messages; it routes them
        // across the whole chain by screen coordinate. Sub popups still get their own WM_PAINT.
        switch (msg)
        {
            case NativeConstants.WM_PAINT:
                // A popup is no host: content it hosts records its owner window.
                if (OwnerWindow is { } owner)
                    PendingHostLayout.FlushFor(owner);
                HandlePaint();
                return IntPtr.Zero;

            case NativeConstants.WM_ERASEBKGND:
                return (IntPtr)1; // HandlePaint clears the whole client area

            case NativeConstants.WM_SIZE:
                // Nothing resizes a menu popup after Show today, so this never fires in the current
                // framework. It is here because the render target is created once at the opening size
                // and Direct2D presents a mismatched surface scaled: the first caller to resize a live
                // menu would otherwise reintroduce, silently and visually, the Popover bug this fixes.
                _d2dResizer.OnWmSize(lParam);
                break;

            case NativeConstants.WM_TIMER:
                if ((int)wParam == AnimTimerId)
                {
                    AdvanceAnim();
                    return IntPtr.Zero;
                }
                if ((int)wParam == SubmenuTimerId)
                {
                    FireSubmenuDwell();
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_MOUSEMOVE:
                if (_parent is null)
                {
                    if (PointerMoved() && !RootDragScrollbar())
                        RouteMove();
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_LBUTTONDOWN:
                if (_parent is null)
                {
                    RootLeftDown(HitPopupAtCursor());
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_RBUTTONDOWN:
                if (_parent is null)
                {
                    if (HitPopupAtCursor() is null)
                        Dismiss(); // clicked outside every popup in the chain
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_LBUTTONUP:
                if (_parent is null)
                {
                    if (!RootLeftUpEndsScrollbarPress())
                        RouteClick();
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_MOUSEWHEEL:
            case NativeConstants.WM_MOUSEHWHEEL:
                // Delivered here when this popup holds capture or sits under the pointer; the owner window forwards
                // the wheel Windows sends to it instead. Either way the root decides which popup scrolls.
                Root.RouteWheel(
                    HighWord(wParam),
                    msg == NativeConstants.WM_MOUSEHWHEEL || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0,
                    LowWord(lParam),
                    HighWord(lParam)
                );
                return IntPtr.Zero;

            case NativeConstants.WM_CAPTURECHANGED:
                // Capture lost (outside our teardown) — e.g. alt-tab — so close the menu.
                if (_parent is null && !_dismissing)
                    Dismiss();
                return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var radius = Tokens.RadiusMd;

        // Clip to rounded interior to prevent item highlights from bleeding outside border
        var clipState = ctx.SaveState();
        using var clipPath = ctx.CreatePath();
        clipPath.AddRoundedRect(1, 1, w - 2, h - 2, Math.Max(radius - 1, 0));
        ctx.SetClipPath(clipPath);

        // Rows start at y=1, just inside the 1px border, and scroll under it: painting starts at the row at the
        // viewport's top and stops at its bottom, so a 2,000-item menu draws only what shows. DropdownMenu uses the
        // same shared renderer so the two menus look identical.
        int first = Math.Max(0, Rows.RowAt(_scrollOffset));
        MenuRendering.Paint(
            ctx,
            _items,
            w - ScrollbarReserve,
            startY: 1 + Rows.Top(first) - _scrollOffset,
            _highlightedIndex,
            HostSurface,
            clipTop: 1,
            clipBottom: h - 1,
            firstIndex: first
        );

        if (MaxScroll > 0)
        {
            _scrollbar.Paint(ctx, ScrollbarTrack, _scrollOffset, Rows.TotalHeight, ViewportHeight, Tokens);
            if (_scrollbar.IsAnimating)
                Invalidate(); // the hover fade advances only while something repaints it
        }

        ctx.RestoreState(clipState);
    }

    /// <summary>
    /// Paint this popup to an offscreen bitmap at its natural size, without a window.
    /// <para>Everything needed is already windowless: <see cref="LayOut"/> is documented to run
    /// before the HWND exists, and the paint below is the same pair <see cref="OnPaint"/> runs. A
    /// documentation capture of a menu therefore never has to show one — which matters because a real
    /// popup would take mouse capture and put itself on screen, and captures here run hidden.</para>
    /// </summary>
    internal (byte[] Bgra, int Width, int Height)? RenderOffscreen()
    {
        // The size it would open at on the primary monitor; a monitor-less host reports an empty work area.
        int workHeight = PopoverPositioner.WorkAreaFor(default).Height;
        var (w, h) = LayOut(workHeight > 0 ? workHeight : int.MaxValue, measureContext: null);
        return Graphics.ControlRasterizer.Render(
            w,
            h,
            (ctx, width, height) =>
            {
                VisualTreeRenderer.PaintBoxChrome(ctx, CurrentBoxStyle, width, height);
                OnPaintContent(ctx, new Layout.Rectangle(0, 0, width, height));
            },
            // At the app zoom, as a window capture is (Window.CaptureClient): a shown menu scales with it.
            scale: UiZoom.Factor
        );
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND mode: the visual-tree renderer doesn't run for popups, so consume the SAME central box-chrome
        // painter that every box-model control uses (instead of re-implementing background + border here).
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        VisualTreeRenderer.PaintBoxChrome(e.Context, style, w, h);
        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
    }

    // ── Mouse interaction (root owns capture; routes across the chain by screen coordinate) ──

    /// <summary>The deepest popup in the chain whose window contains the cursor, with the
    /// cursor's position relative to that popup, or <c>null</c> when the cursor is outside every popup.</summary>
    private (MenuPopup Popup, int LocalX, int LocalY)? HitPopupAtCursor()
    {
        InputState.GetCursorPos(out var pt);
        return PopupAtScreen(pt.X, pt.Y);
    }

    /// <summary>The deepest shown popup in the chain whose window contains the screen point, with the point in its
    /// logical coordinates, or <c>null</c> outside every popup (always, for popups never shown).</summary>
    private (MenuPopup Popup, int LocalX, int LocalY)? PopupAtScreen(int screenX, int screenY)
    {
        (MenuPopup, int, int)? result = null;
        for (MenuPopup? p = this; p is not null; p = p._subPopup)
        {
            if (p.Handle == IntPtr.Zero)
                continue;
            NativeMethods.GetWindowRect(p.Handle, out var r);
            if (screenX >= r.Left && screenX < r.Right && screenY >= r.Top && screenY < r.Bottom)
                result = (p, DpiUtil.ToLogical(screenX - r.Left, p._dpiScale), DpiUtil.ToLogical(screenY - r.Top, p._dpiScale));
        }
        return result;
    }

    private (int X, int Y)? _lastMove;

    /// <summary>False for a WM_MOUSEMOVE at the place the last one came from: Windows sends one whenever a window over
    /// the pointer opens or goes, such as an item's tooltip, and it must not take the highlight back from the keys.</summary>
    private bool PointerMoved()
    {
        InputState.GetCursorPos(out var pt);
        if (_lastMove == (pt.X, pt.Y))
            return false;
        _lastMove = (pt.X, pt.Y);
        return true;
    }

    private void RouteMove()
    {
        var hit = HitPopupAtCursor();
        for (MenuPopup? p = this; p is not null; p = p._subPopup)
        {
            if (hit is not { } over || !ReferenceEquals(over.Popup, p))
                p.ClearScrollbarHover();
        }

        int cursorId = NativeConstants.IDC_ARROW;
        if (hit is { } h)
        {
            h.Popup.HoverScrollbar(h.LocalX, h.LocalY);
            if (!h.Popup.IsOverScrollbar(h.LocalX, h.LocalY))
            {
                int idx = h.Popup.IndexFromY(h.LocalY);
                if (idx >= 0 && idx < h.Popup._items.Count && h.Popup._items[idx].IsEnabled && !h.Popup._items[idx].IsSeparator)
                    cursorId = NativeConstants.IDC_HAND;
                h.Popup.UpdateHighlight(idx);
            }
        }
        else
        {
            RouteMoveMiss();
        }
        NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)cursorId));
    }

    /// <summary>The pointer left every popup in the chain: drop a stale MOUSE-set highlight on the
    /// deepest, submenu-less popup. A keyboard selection and any parent with an open submenu survive.
    /// The highlight clear runs first and unconditionally — the bar probe below may decline, and when it
    /// does not, the transfer tears this popup down anyway.</summary>
    private void RouteMoveMiss()
    {
        Deepest().ClearMouseHighlight();
        TryTransferHoverToBar();
    }

    /// <summary>
    /// The wheel while this chain is open (called on the root), wherever Windows delivered it: the popup under the
    /// point scrolls, or the deepest open one — the popup the keys act on — when the point is beside the chain. Always
    /// consumed: the chain holds the mouse, so nothing behind it may scroll. A horizontal wheel does nothing.
    /// </summary>
    internal void RouteWheel(int delta, bool horizontal, int screenX, int screenY)
    {
        if (_leaving || horizontal)
            return;
        var target = PopupAtScreen(screenX, screenY)?.Popup ?? Deepest();
        if (target.ScrollByWheel(delta) && Handle != IntPtr.Zero)
            RouteMove(); // the rows moved under a still pointer: the row now beneath it takes the hover
    }

    /// <summary>Three rows per detent, as the dropdown's list scrolls, without easing: an ownerless popup has no frame
    /// scheduler to repaint an eased scroll until it settles.</summary>
    private bool ScrollByWheel(int delta)
    {
        if (MaxScroll <= 0)
            return false;
        // Scaled in floating point: a sub-detent delta (every precision touchpad sends them) must not floor to zero.
        int amount = (int)((double)delta / NativeConstants.WHEEL_DELTA * Tokens.ControlHeight * 3);
        return SetScrollOffset(_scrollOffset - amount);
    }

    private bool IsOverScrollbar(int x, int y)
    {
        if (MaxScroll <= 0)
            return false;
        var track = ScrollbarTrack;
        return x >= track.X && x < track.Right && y >= track.Y && y < track.Bottom;
    }

    private void HoverScrollbar(int x, int y)
    {
        bool changed = MaxScroll > 0 ? _scrollbar.UpdateHover(ScrollbarTrack, x, y) : _scrollbar.ClearHover();
        if (changed)
            Invalidate();
    }

    private void ClearScrollbarHover()
    {
        if (_scrollbar.ClearHover())
            Invalidate();
    }

    /// <summary>A left press at local (x, y): on the strip a stepper steps and the thumb or track starts a drag, and
    /// the press is consumed; elsewhere it is not.</summary>
    private bool PressScrollbar(int x, int y)
    {
        if (!IsOverScrollbar(x, y))
            return false;
        if (_scrollbar.BeginDrag(ScrollbarTrack, x, y, _scrollOffset, Rows.TotalHeight, ViewportHeight) is int offset)
            SetScrollOffset(offset);
        Invalidate();
        return true;
    }

    private void DragScrollbar(int x, int y) =>
        SetScrollOffset(_scrollbar.DragTo(ScrollbarTrack, x, y, Rows.TotalHeight, ViewportHeight));

    /// <summary>The root's left press, resolved to the popup under the pointer (null: outside every popup).</summary>
    private void RootLeftDown((MenuPopup Popup, int LocalX, int LocalY)? hit)
    {
        if (hit is not { } h)
        {
            Dismiss(); // clicked outside every popup in the chain
            return;
        }
        if (h.Popup.PressScrollbar(h.LocalX, h.LocalY))
            _scrollbarPress = h.Popup;
    }

    /// <summary>While a thumb drag is held, the cursor drives it, wherever it is; false when no drag is held.</summary>
    private bool RootDragScrollbar()
    {
        if (_scrollbarPress is not { } p || !p._scrollbar.IsDragging || p.Handle == IntPtr.Zero)
            return false;
        InputState.GetCursorPos(out var pt);
        NativeMethods.GetWindowRect(p.Handle, out var r);
        p.DragScrollbar(DpiUtil.ToLogical(pt.X - r.Left, p._dpiScale), DpiUtil.ToLogical(pt.Y - r.Top, p._dpiScale));
        return true;
    }

    /// <summary>The root's left release: true when it ends a scrollbar press, which activates no row.</summary>
    private bool RootLeftUpEndsScrollbarPress()
    {
        if (_scrollbarPress is not { } p)
            return false;
        _scrollbarPress = null;
        if (p._scrollbar.IsDragging)
        {
            p._scrollbar.EndDrag();
            p.Invalidate();
        }
        return true;
    }

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));

    /// <summary>
    /// The pointer is off every popup but may be over the menubar that opened this chain. The root popup
    /// holds mouse capture for as long as the chain is open, so the bar itself never receives a
    /// WM_MOUSEMOVE and this is the only place it can learn that the pointer moved onto a sibling item.
    /// A chain opened by anything other than a menubar short-circuits before any cursor read.
    /// </summary>
    private void TryTransferHoverToBar()
    {
        if (Trigger is not Menu bar)
            return;
        if (InputState.GetCursorPos(out var cursor))
            bar.TryTransferHoverTo(cursor);
    }

    private void RouteClick()
    {
        var hit = HitPopupAtCursor();
        if (hit is not { } h)
        {
            // Releasing over the trigger is the tail of the opening click — keep the menu open.
            if (TriggerScreenRect is { } tr)
            {
                InputState.GetCursorPos(out var cp);
                if (cp.X >= tr.Left && cp.X < tr.Right && cp.Y >= tr.Top && cp.Y < tr.Bottom)
                    return;
            }
            Dismiss(); // released outside every popup
            return;
        }

        // A press on the rows released over the scrollbar strip activates nothing.
        if (h.Popup.IsOverScrollbar(h.LocalX, h.LocalY))
            return;

        int index = h.Popup.IndexFromY(h.LocalY);
        if (index < 0 || index >= h.Popup._items.Count)
            return;

        var item = h.Popup._items[index];
        if (item.IsSeparator || !item.IsEnabled || item.HasChildren)
            return;

        ActivateLeaf(h.Popup, index);
    }

    /// <summary>
    /// Dismiss first, then execute: a command that opens a blocking dialog runs its own message loop,
    /// and a menu dismissed after Execute stayed up — capture held, bar item painted open — until the
    /// dialog closed. The popup HWND may be torn down inside that loop while the caller is still on the
    /// stack; nothing after Execute touches instance state.
    /// </summary>
    internal override Automation.Providers.ControlElementProvider CreateAutomationProvider() =>
        new Automation.Providers.TypedElementProvider(this, Automation.Providers.UiaProviderIds.MenuControlType);

    IReadOnlyList<Automation.Providers.AutomationFragment> Automation.Providers.IAutomationFragmentSource.GetAutomationFragments() =>
        MenuRendering.AutomationFragments(
            _items,
            i => new Layout.Rectangle(
                1,
                1 + Rows.Top(i) - _scrollOffset,
                Math.Max(0, _popupWidth - 2 - ScrollbarReserve),
                Rows.RowHeight(i)
            ),
            i => ActivateLeaf(this, i)
        );

    private void ActivateLeaf(MenuPopup popup, int index)
    {
        var item = popup._items[index];
        var command = item.Command;
        var parameter = item.CommandParameter;
        Dismiss();
        if (command is not null && command.CanExecute(parameter))
            command.Execute(parameter);
    }

    /// <summary>Move this popup's highlight to <paramref name="idx"/>, opening/closing its sub-menu.
    /// Mouse hover passes <paramref name="openSubmenu"/> = true (moving onto a submenu-parent opens it);
    /// keyboard Up/Down/Home/End pass false, so arrowing onto a submenu-parent only highlights it —
    /// Right/Enter open it (overlays.md:273).</summary>
    private void UpdateHighlight(int idx, bool openSubmenu = true, HighlightSource source = HighlightSource.Mouse)
    {
        _highlightSource = source;
        // Keys and type-ahead can land on a row the viewport does not show; the pointer can only reach one it does.
        // Before the same-index return: Home on the highlighted first row must still bring it back after a wheel.
        if (source == HighlightSource.Keyboard)
            ScrollIntoView(idx);
        if (idx == _highlightedIndex)
            return;

        CancelSubmenuDwell();

        // Moving to a different item closes the sub-menu the previous item may have opened.
        if (_subPopup is not null)
        {
            _subPopup.CloseAll();
            _subPopup = null;
        }

        _highlightedIndex = idx;
        SyncItemTooltip();
        Invalidate();

        if (openSubmenu && idx >= 0 && idx < _items.Count && _items[idx].HasChildren && _items[idx].IsEnabled)
            ArmSubmenuDwell(idx);
    }

    /// <summary>Show row <paramref name="index"/> whole, by the shortest move. Keyboard jumps land at once, not
    /// animated (overlays.md:394), as <see cref="MenuItemsView"/> does.</summary>
    private void ScrollIntoView(int index)
    {
        if (index < 0 || MaxScroll <= 0)
            return;
        int top = Rows.Top(index);
        int bottom = top + Rows.RowHeight(index);
        if (top < _scrollOffset)
            SetScrollOffset(top);
        else if (bottom > _scrollOffset + ViewportHeight)
            SetScrollOffset(bottom - ViewportHeight);
    }

    // ── Submenu hover dwell ──

    /// <summary>How long the pointer rests on a submenu parent before it unfolds — the same figure
    /// Windows' own menus use (SPI_GETMENUSHOWDELAY, 400 ms by default). A pointer sweeping down a
    /// menu past several parents must not open and close a submenu at each one; the keyboard path
    /// (Right/Enter) opens at once, as an explicit request.</summary>
    internal const int SubmenuDwellMs = 400;

    private const int SubmenuTimerId = 0x4D53; // 'MS'
    private int _pendingSubmenuIndex = -1;

    private void ArmSubmenuDwell(int idx)
    {
        _pendingSubmenuIndex = idx;
        if (Handle != IntPtr.Zero)
            NativeMethods.SetTimer(Handle, (IntPtr)SubmenuTimerId, SubmenuDwellMs, IntPtr.Zero);
    }

    private void CancelSubmenuDwell()
    {
        if (_pendingSubmenuIndex < 0)
            return;
        _pendingSubmenuIndex = -1;
        if (Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, (IntPtr)SubmenuTimerId);
    }

    /// <summary>The dwell elapsed: open only if the pointer is still on the row that armed it.</summary>
    private void FireSubmenuDwell()
    {
        int idx = _pendingSubmenuIndex;
        CancelSubmenuDwell();
        if (idx >= 0 && idx == _highlightedIndex && _subPopup is null && !_leaving && !_dismissing)
            OpenSubPopup(idx);
    }

    internal bool IsSubmenuDwellPendingForTest => _pendingSubmenuIndex >= 0;

    /// <summary>Test seam: the mouse landing on row <paramref name="idx"/> (RouteMove hit), submenu
    /// dwell and all — unlike <see cref="SetMouseHighlightForTest"/>, which only highlights.</summary>
    internal void HoverForTest(int idx) => UpdateHighlight(idx);

    /// <summary>Test seam: the dwell timer elapsing, without a window or a clock.</summary>
    internal void ElapseSubmenuDwellForTest() => FireSubmenuDwell();

    /// <summary>On a RouteMove miss (the pointer left every popup in the chain) drop this popup's
    /// highlight only when the MOUSE set it, so it doesn't stay glued under a stationary cursor. A
    /// keyboard selection (Task 4.5c) survives, so arrow-then-jiggle-off doesn't lose it.</summary>
    private void ClearMouseHighlight()
    {
        if (_highlightSource == HighlightSource.Mouse)
            UpdateHighlight(-1, openSubmenu: false, HighlightSource.None);
    }

    // ── Keyboard navigation (forwarded from the owner window's InputRouter; see Task 4.5c) ──

    private bool IsNavigable(int i) => !_items[i].IsSeparator && _items[i].IsEnabled;

    /// <summary>Next highlight from the current one: from "nothing highlighted" Down lands on the first
    /// enabled row and Up on the last (overlays.md:272); otherwise it steps by <paramref name="delta"/>,
    /// wrapping.</summary>
    private int NextHighlight(int delta) =>
        _highlightedIndex < 0
            ? (delta > 0 ? RovingIndex.First(_items.Count, IsNavigable) : RovingIndex.Last(_items.Count, IsNavigable))
            : RovingIndex.Move(_items.Count, _highlightedIndex, delta, wrap: true, IsNavigable);

    /// <summary>The deepest open popup in the chain — the one the user is "in". All nav keys act on it.</summary>
    private MenuPopup Deepest()
    {
        var p = this;
        while (p._subPopup is not null)
            p = p._subPopup;
        return p;
    }

    private bool HandleNavKey(int keyCode)
    {
        var target = Deepest();
        switch (keyCode)
        {
            case VirtualKeys.Down:
                target.UpdateHighlight(target.NextHighlight(1), openSubmenu: false, HighlightSource.Keyboard);
                return true;
            case VirtualKeys.Up:
                target.UpdateHighlight(target.NextHighlight(-1), openSubmenu: false, HighlightSource.Keyboard);
                return true;
            case VirtualKeys.Home:
                target.UpdateHighlight(
                    RovingIndex.First(target._items.Count, target.IsNavigable),
                    openSubmenu: false,
                    HighlightSource.Keyboard
                );
                return true;
            case VirtualKeys.End:
                target.UpdateHighlight(
                    RovingIndex.Last(target._items.Count, target.IsNavigable),
                    openSubmenu: false,
                    HighlightSource.Keyboard
                );
                return true;
            case VirtualKeys.Right:
                return target.EnterSubmenu();
            case VirtualKeys.Left:
                return target.CloseSubmenuOrBubble();
            case VirtualKeys.Return:
            case VirtualKeys.Space:
                return target.ActivateHighlighted();
            case VirtualKeys.Tab:
                Dismiss();
                return false; // closed; let the router's Tab traversal advance focus onward
        }
        return false;
    }

    private bool HandleNavChar(char c)
    {
        var target = Deepest();
        int idx = target._typeAhead.Append(
            c,
            target._items.Count,
            target._highlightedIndex,
            i => target._items[i].Text,
            target.IsNavigable
        );
        if (idx >= 0)
            target.UpdateHighlight(idx, openSubmenu: false, HighlightSource.Keyboard);
        return true; // an open menu swallows typed characters
    }

    /// <summary>Right on a submenu-parent opens (or re-enters) its submenu, highlighting the first row.
    /// On a childless item it is a no-op inside a submenu, but at the root it bubbles (return false) so
    /// the focused menubar <see cref="Menu"/> hops to the neighbor dropdown (navigation.md:172).</summary>
    private bool EnterSubmenu()
    {
        if (_highlightedIndex >= 0 && _highlightedIndex < _items.Count)
        {
            var item = _items[_highlightedIndex];
            if (item.HasChildren && item.IsEnabled)
            {
                if (_subPopup is null)
                    OpenSubPopup(_highlightedIndex);
                _subPopup?.HighlightFirstEnabled();
                return true;
            }
        }
        return _parent is not null; // root: bubble to the menubar; submenu: consume as a no-op
    }

    /// <summary>Left in a submenu closes it back to the parent (which stays highlighted). At the root
    /// it returns false so the key bubbles to the focused menubar <see cref="Menu"/> for a neighbor-hop.</summary>
    private bool CloseSubmenuOrBubble()
    {
        if (_parent is { } parent)
        {
            CloseAll();
            parent._subPopup = null;
            return true;
        }
        return false;
    }

    private bool ActivateHighlighted()
    {
        if (_highlightedIndex < 0 || _highlightedIndex >= _items.Count)
            return true;
        var item = _items[_highlightedIndex];
        if (item.IsSeparator || !item.IsEnabled)
            return true;
        if (item.HasChildren)
            return EnterSubmenu();
        ActivateLeaf(this, _highlightedIndex);
        return true;
    }

    /// <summary>Highlight this popup's first enabled row without opening any submenu — used when a
    /// submenu opens by keyboard (Right/Enter) or a menubar dropdown opens by Down/Enter.</summary>
    internal void HighlightFirstEnabled() =>
        UpdateHighlight(RovingIndex.First(_items.Count, IsNavigable), openSubmenu: false, HighlightSource.Keyboard);

    /// <summary>Highlight a row as the keyboard does, scrolling it into view; nothing for a row that cannot be chosen.</summary>
    internal void Highlight(int row)
    {
        if (row >= 0 && row < _items.Count && IsNavigable(row))
            UpdateHighlight(row, openSubmenu: false, HighlightSource.Keyboard);
    }

    bool IKeyboardNavigableOverlay.HandleNavigationKey(int keyCode) => HandleNavKey(keyCode);

    bool IKeyboardNavigableOverlay.HandleNavigationChar(char c) => HandleNavChar(c);

    bool IKeyboardNavigableOverlay.IsMenuKeyboardTarget => true;

    private void Dismiss()
    {
        var root = Root;
        if (root._dismissing)
            return;
        root._dismissing = true;
        if (root._onDismiss is not null)
            root._onDismiss.Invoke();
        else
            root.CloseAll();
    }

    /// <summary>
    /// A UI-scale change: dismiss through the host's own callback so a Menu or ContextMenu clears its
    /// open state, then take the window down without waiting for the leave animation — a menu drawn at
    /// the old scale must not sit on top of a window drawn at the new one.
    /// </summary>
    void IScaleVolatilePopup.DismissForScaleChange()
    {
        Dismiss();
        Teardown();
    }

    /// <summary>
    /// Esc closes one level: the deepest open submenu if the chain has one (the chain itself stays
    /// registered on the router — a second Esc will land here again and close the rest), or the
    /// whole chain once no submenu remains open: refocusing <see cref="Trigger"/>, except for a menu a click
    /// opened from an unfocused bar, which leaves menu mode and refocuses nothing itself. Only ever
    /// invoked on the root — submenus never register on <see cref="InputRouter"/> themselves.
    /// </summary>
    Control? IDismissibleOverlay.DismissForEscape()
    {
        var deepest = this;
        while (deepest._subPopup is not null)
            deepest = deepest._subPopup;

        if (deepest._parent is { } parent)
        {
            deepest.CloseAll();
            parent._subPopup = null;
            return null;
        }

        // A click opened this menu from a bar that had no focus: one Esc leaves menu mode, and the menu's dismissal
        // hands focus back to the control focused before the click (navigation.md MenuBar).
        if (Trigger is Menu && OwnerWindow?.InputRouter is { IsMenuBarActiveByClick: true })
        {
            Dismiss();
            return null;
        }

        (Trigger as Menu)?.ReturnToBarOnDismiss();
        Dismiss();
        return Trigger;
    }

    /// <summary>
    /// The owner window is being destroyed, so the chain goes now, deepest submenu first. Not through
    /// <see cref="Dismiss"/> or <see cref="CloseAll"/>: the host callback and the router pop would reach into a window
    /// mid-teardown, and the leave animation runs on a WM_TIMER that never fires once the last window's WM_DESTROY has
    /// ended the message loop. <see cref="Teardown"/> runs before <see cref="Control.Dispose"/> because
    /// <see cref="OnDisposing"/> skips it without a live window, and the arbiter and surface registrations must go
    /// either way.
    /// </summary>
    void IDismissibleOverlay.CloseNow()
    {
        var sub = _subPopup;
        _subPopup = null;
        if (sub is not null)
            ((IDismissibleOverlay)sub).CloseNow();
        Teardown();
        Dispose();
    }

    // ── Test seams ──

    /// <summary>Wire <paramref name="sub"/> as this popup's open submenu without driving real mouse hover.</summary>
    internal void AttachSubmenuForTest(MenuPopup sub)
    {
        sub._parent = this;
        _subPopup = sub;
    }

    internal MenuPopup? SubPopupForTest => _subPopup;

    /// <summary>Number of times <c>WM_SIZE</c> asked the popup's render target to follow the window.</summary>
    internal int RenderTargetResizesForTest => _d2dResizer.Count;

    /// <summary>Physical pixel extent of the most recent such request.</summary>
    internal (int Width, int Height) LastRenderTargetResizeForTest => _d2dResizer.Last;

    internal Control? DismissForEscapeForTest() => ((IDismissibleOverlay)this).DismissForEscape();

    /// <summary>Drive the dismissal an outside click / item activation triggers, without a cursor.</summary>
    internal void DismissForTest() => Dismiss();

    /// <summary>Activate a leaf the way a click on it does, without the cursor hit-test that needs an HWND.</summary>
    internal void ActivateIndexForTest(int index) => ActivateLeaf(this, index);

    /// <summary>
    /// Run <see cref="RunOpenSequence"/> — the SAME method <c>Show</c> runs, not a copy of it — with
    /// <paramref name="duringCapture"/> substituted for the native capture grab, standing in for the
    /// synchronous <c>WM_CAPTURECHANGED</c> round-trip that grab can trigger. Reordering the
    /// production sequence therefore fails these tests. Returns what <see cref="CompleteShow"/>
    /// decided — <c>false</c> means it tore the window down instead of entering.
    /// </summary>
    internal bool RunShowSequenceForTest(Action? duringCapture = null) => RunOpenSequence(duringCapture ?? (static () => { }));

    internal int HighlightedIndexForTest => _highlightedIndex;

    internal void SetHighlightForTest(int idx) => _highlightedIndex = idx;

    /// <summary>Set the highlight as a MOUSE hover would (RouteMove hit), so a following miss can clear it.</summary>
    internal void SetMouseHighlightForTest(int idx) => UpdateHighlight(idx, openSubmenu: false, HighlightSource.Mouse);

    /// <summary>Drive RouteMove's miss branch (pointer left the whole chain) without a real cursor/HWND.</summary>
    internal void SimulateMouseMissForTest() => RouteMoveMiss();

    internal bool HandleNavigationKeyForTest(int keyCode) => HandleNavKey(keyCode);

    internal bool HandleNavigationCharForTest(char c) => HandleNavChar(c);

    /// <summary>Size the popup as <c>Show</c> does, for a work area <paramref name="maxHeight"/> logical pixels tall.</summary>
    internal (int Width, int Height) LayOutForTest(int maxHeight) => LayOut(maxHeight, measureContext: null);

    internal int ScrollOffsetForTest => _scrollOffset;

    internal int MaxScrollForTest => MaxScroll;

    internal void ScrollToForTest(int offset) => SetScrollOffset(offset);

    internal int IndexFromYForTest(int y) => IndexFromY(y);

    internal int ItemYFromIndexForTest(int index) => ItemYFromIndex(index);

    internal RECT SubmenuAnchorForTest(RECT popupRect, int parentIndex) => SubmenuAnchor(popupRect, parentIndex);

    internal Layout.Rectangle ScrollbarTrackForTest => ScrollbarTrack;

    internal Layout.Rectangle ThumbRectForTest =>
        _scrollbar.ThumbRect(ScrollbarTrack, _scrollOffset, Rows.TotalHeight, ViewportHeight);

    internal bool PressScrollbarForTest(int x, int y) => PressScrollbar(x, y);

    internal void DragScrollbarForTest(int x, int y) => DragScrollbar(x, y);

    internal void HoverScrollbarForTest(int x, int y) => HoverScrollbar(x, y);

    internal bool IsScrollbarDraggingForTest => _scrollbar.IsDragging;

    internal bool IsScrollbarHoveredForTest => _scrollbar.IsHovered;

    /// <summary>The root's left press as <c>WM_LBUTTONDOWN</c> resolves it, with the hit given instead of read from the cursor.</summary>
    internal void RootLeftDownForTest(MenuPopup? popup, int x, int y) => RootLeftDown(popup is null ? null : (popup, x, y));

    internal bool RootLeftUpForTest() => RootLeftUpEndsScrollbarPress();

    private void OpenSubPopup(int parentIndex)
    {
        CancelSubmenuDwell();
        var item = _items[parentIndex];
        if (!item.HasChildren)
            return;

        _subPopup = new MenuPopup(item.Children, _onDismiss) { _parent = this };

        // No HWND host (unit tests only) — the submenu is attached but has nowhere on screen to show.
        if (Handle == IntPtr.Zero)
            return;

        NativeMethods.GetWindowRect(Handle, out var popupRect);

        // Anchor to the parent item's screen rect so the submenu opens to its right, flipping to the left
        // (and clamping vertically) when it would otherwise overflow the screen edge.
        _subPopup.Show(SubmenuAnchor(popupRect, parentIndex), PopoverPlacement.RightStart);
    }

    /// <summary>The parent row's edge on screen, through the scroll offset, for a submenu to open beside.</summary>
    private RECT SubmenuAnchor(RECT popupRect, int parentIndex)
    {
        int itemY = DpiUtil.ToPhysical(ItemYFromIndex(parentIndex), _dpiScale);
        return new RECT
        {
            Left = popupRect.Left,
            Top = popupRect.Top + itemY,
            Right = popupRect.Right,
            Bottom = popupRect.Top + itemY,
        };
    }

    /// <summary>The item under local <paramref name="y"/>, through the scroll offset: -1 over a separator, a border, or below the rows.</summary>
    private int IndexFromY(int y)
    {
        if (y < 1 || (_popupHeight > 0 && y >= _popupHeight - 1))
            return -1;
        return Rows.IndexAt(y - 1 + _scrollOffset);
    }

    /// <summary>Local top of row <paramref name="index"/>: less than 1 once it has scrolled up out of view.</summary>
    private int ItemYFromIndex(int index) => 1 + Rows.Top(index) - _scrollOffset;
}
