namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Floating content popup anchored to a trigger control.
/// Supports 12-position placement with auto-flip and BoxStyle theming.
/// </summary>
public class Popover : ContainerControl, IKeyboardNavigableOverlay, IOverlayHost, IScaleVolatilePopup
{
    /// <summary>
    /// The popup paints <c>SurfaceOverlay</c>; content attached via <c>Add(Content)</c> resolves
    /// its <see cref="Control.HostSurface"/> through this without manual annotation. Tooltip
    /// (a subclass) inherits it.
    /// </summary>
    protected internal override SurfaceLevel? ProvidedSurface => SurfaceLevel.Overlay;

    // Stack of currently-open popovers from bottom to top. When a new popover
    // opens, we check whether its trigger lives inside one of these — nested
    // (ComboBox dropdown inside a ThemeSettings popover) stacks on top of the
    // parent; unrelated (a click on a sibling trigger) closes any prior ones
    // before opening so we don't accumulate orphan popups.
    private static readonly System.Collections.Generic.List<Popover> _openPopovers = [];
    private static readonly Lock _openPopoversGate = new();

    /// <summary>Every popover open right now, innermost last.</summary>
    public static IReadOnlyList<Popover> OpenPopovers
    {
        get
        {
            lock (_openPopoversGate)
                return [.. _openPopovers];
        }
    }

    // The thread that put this popover on the open stack. A control tree stays on its thread, so an open
    // closes, and a close hands capture to, only popovers its own thread opened. The thread itself, not its
    // managed id: the runtime reuses an exited thread's id.
    private Thread? _openThread;

    private static Popover? TopOpenPopoverOfThisThread()
    {
        var thread = Thread.CurrentThread;
        lock (_openPopoversGate)
        {
            for (int i = _openPopovers.Count - 1; i >= 0; i--)
            {
                if (_openPopovers[i]._openThread == thread)
                    return _openPopovers[i];
            }
        }
        return null;
    }

    private void PushOpen()
    {
        lock (_openPopoversGate)
        {
            _openThread = Thread.CurrentThread;
            if (!_openPopovers.Contains(this))
                _openPopovers.Add(this);
        }
    }

    private Control? _target;
    private bool _isOpen;
    private bool _isOpening;
    private bool _suppressNextToggle;
    private Control? _hoveredChild;
    private Control? _pressedChild;
    private Control? _focusedChild;

    // The router a focus scope was actually pushed on, so the matching pop can never target a
    // different one (or none) if the trigger is detached between the click and the close.
    private Core.InputRouter? _focusScopeRouter;
    private bool _pointerInsidePopup;
    private bool _trackingPopupMouseLeave;
    private D2DRenderTargetManager? _d2dManager;
    private Direct2DDrawingContext? _d2dContext;
    private readonly PopupRenderTargetResizer _d2dResizer;
    private List<ScrollViewer>? _scrollViewers;
    private int _popupWidth;
    private int _popupHeight;

    // Content/layout stay in logical units; the popup window itself lives in physical
    // pixels on the owner's monitor. Captured from the owner at open (the popup opens
    // on the owner's monitor) and used at every window/screen boundary below.
    private float _dpiScale = 1f;

    // ── Enter/leave animation (driven by this popup HWND's own WM_TIMER) ──
    private const int AnimTimerId = 0x5041; // 'PA'
    private float _animProgress; // 0 = hidden, 1 = fully shown
    private bool _animRunning;
    private bool _leaving; // window kept alive (non-interactive) until the leave finishes
    private long _lastAnimTick;
    private PopoverPlacement _resolvedPlacement = PopoverPlacement.Bottom; // side the positioner actually used, after any auto-flip

    // The trigger's owner Window at the moment this popover registered on its Esc-dismissal stack —
    // cached rather than re-resolved from _target at close time, so a mid-open reparent of _target
    // can't desync the push/pop pair.
    private Window? _overlayOwnerWindow;

    public Popover()
    {
        UsesBoxModel = true;
        _d2dResizer = new PopupRenderTargetResizer(ResizeRenderTarget);
    }

    private void ResizeRenderTarget(uint width, uint height) => _d2dManager?.ResizeAndRebind(ref _d2dContext, width, height);

    /// <summary>Whether to play the open/close transition. Subclasses may disable it.</summary>
    protected virtual bool AnimateTransitions => true;

    /// <summary>Enter animation duration — §7 popover/menu/tooltip tempo.</summary>
    protected virtual float OpenDurationMs => ThemeTokens.MotionOpenMs;

    /// <summary>Exit animation duration — the §7 60% rule against <see cref="OpenDurationMs"/>.</summary>
    protected virtual float CloseDurationMs => ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor;

    internal float OpenDurationMsForTest => OpenDurationMs;

    internal float CloseDurationMsForTest => CloseDurationMs;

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

    // ── Properties ──

    public Control? Target
    {
        get => _target;
        set
        {
            if (_target is not null)
                DetachTrigger(_target);
            _target = value;
            if (_target is not null)
                AttachTrigger(_target);
        }
    }

    /// <summary>
    /// Subscribe to trigger events on the target control. The default
    /// implementation toggles open on click — <see cref="Tooltip"/> overrides
    /// this to hook hover events instead. Honors <see cref="AttachTriggerEvents"/>.
    /// </summary>
    protected virtual void AttachTrigger(Control target)
    {
        if (_attachTriggerEvents)
            target.Click += OnTargetClick;
    }

    /// <summary>Counterpart to <see cref="AttachTrigger"/>.</summary>
    protected virtual void DetachTrigger(Control target) => target.Click -= OnTargetClick;

    private bool _attachTriggerEvents = true;

    /// <summary>
    /// When true (default), clicking <see cref="Target"/> toggles the popover open/closed.
    /// Set false to use <see cref="Target"/> purely for positioning/anchoring while the host
    /// drives open/close itself (e.g. a DataGrid anchoring a cell editor to itself, where the
    /// grid's own clicks must not toggle the dropdown). Order-independent: toggling this after
    /// <see cref="Target"/> is set re-syncs the click subscription.
    /// </summary>
    public bool AttachTriggerEvents
    {
        get => _attachTriggerEvents;
        set
        {
            if (_attachTriggerEvents == value)
                return;
            _attachTriggerEvents = value;
            if (_target is not null)
            {
                _target.Click -= OnTargetClick;
                if (value)
                    _target.Click += OnTargetClick;
            }
        }
    }

    /// <summary>Sentinel: resolve the content inset from <c>Tokens.SpacingMd</c> at use time.</summary>
    [ThemeExempt("-1 is an 'unset' sentinel, not a padding value — GetContentPadding resolves it to Tokens.SpacingMd")]
    internal const int DefaultContentPadding = -1;

    /// <summary>
    /// No content inset — the hosted content runs edge-to-edge and owns its own insets
    /// (the framework-wide dropdown/menu idiom: list rows carry their own SpacingSm insets).
    /// </summary>
    [ThemeExempt("zero is the deliberate absence of the popover inset — hosted rows/panels own their own insets")]
    public const int NoContentPadding = 0;

    public PopoverPlacement Placement { get; set; } = PopoverPlacement.Bottom;
    public int Offset { get; set; } = 8;
    public int ContentPadding { get; set; } = DefaultContentPadding;

    /// <summary>
    /// Optional asymmetric content inset — wins over <see cref="ContentPadding"/> when set
    /// (e.g. Tooltip's SpacingSm-horizontal / SpacingXs-vertical recipe).
    /// </summary>
    public Padding? ContentInsets { get; set; }
    public bool DismissOnTriggerClick { get; set; } = true;

    /// <summary>
    /// Optional sub-rectangle, in the <see cref="Target"/>'s local coordinates, to
    /// anchor against instead of the whole target. Lets a host anchor the popup to a
    /// single cell/region of a larger control (e.g. a DataGrid cell). Null anchors to
    /// the whole target.
    /// </summary>
    public Layout.Rectangle? AnchorRect
    {
        get => _anchorRect;
        set
        {
            if (Nullable.Equals(_anchorRect, value))
                return;
            _anchorRect = value;
            if (HasLiveWindow)
                Reposition();
        }
    }

    private Layout.Rectangle? _anchorRect;

    public string? Text { get; set; }

    /// <summary>
    /// The hosted control. Assigning it while the popup is open swaps it in place: the old content
    /// leaves the tree, the new one is adopted, measured and arranged, and the window resizes to
    /// it. Without that a host that re-describes a moving subject (a hover card following the
    /// pointer from one node to the next) paints an empty panel, because the popup only ever paints
    /// content it has adopted. While the window is fading OUT the assignment is only recorded: the
    /// fade keeps showing what the user was looking at, a host clearing its content on close does
    /// not empty the panel mid-fade, and a reopen during the fade adopts the recorded value.
    /// </summary>
    public Control? Content
    {
        get => _content;
        set
        {
            if (ReferenceEquals(_content, value))
                return;
            _content = value;
            if (HasLiveWindow && !_leaving)
                SyncAdoptedContent();
        }
    }

    private Control? _content;

    /// <summary>The control currently inside the popup's tree — what the window paints. It lags
    /// <see cref="Content"/> only through a leave fade.</summary>
    private Control? _adopted;

    /// <summary>Bring the tree in line with <see cref="Content"/> on a live window.</summary>
    private void SyncAdoptedContent()
    {
        if (ReferenceEquals(_adopted, _content))
            return;
        if (_adopted is not null)
            Detach(_adopted);
        _adopted = null;
        if (_content is not null)
        {
            AttachContent(_content);
            SyncContentSize();
        }
        else
        {
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
        }
    }

    /// <summary>A popup HWND with its render target — the state between <see cref="Open"/> creating
    /// them and <see cref="Teardown"/> destroying them, which the leave fade keeps alive past the
    /// logical close.</summary>
    private bool HasLiveWindow => Handle != IntPtr.Zero && _d2dManager is not null;

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
                return;
            if (value)
                Open();
            else
                Close();
        }
    }

    public event Action? Opened;
    public event Action? Closed;

    // ── Public API ──

    public void Toggle()
    {
        if (_isOpen)
            Close();
        else
            Open();
    }

    // ── Window style ──

    protected override string GetWindowClassName() => "DarkraisePopover";

    protected override uint GetWindowStyle() =>
        NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN | NativeConstants.WS_CLIPSIBLINGS;

    // WS_EX_LAYERED makes the enter/leave fade a whole-window alpha rather than an in-target
    // opacity layer. The panel fill and the DWM border are outside the render target, so an
    // in-target layer could only fade the CONTENT — the panel arrived opaque a frame early and
    // the content faded in inside it. Layered alpha composites the entire popup as one unit.
    protected override uint GetWindowExStyle() =>
        NativeConstants.WS_EX_TOPMOST
        | NativeConstants.WS_EX_TOOLWINDOW
        | NativeConstants.WS_EX_NOACTIVATE
        | NativeConstants.WS_EX_LAYERED;

    // ── BoxStyle ──

    // Popover renders through a custom HandlePaint that clears the render target
    // to SurfaceOverlay directly, so the box-model Background would only be a
    // duplicate fill. Keep the box style minimal and let the HWND clear own the
    // surface paint.
    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    // ── Content rendering ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (Text is not null)
        {
            int pad = Tokens.SpacingMd;
            ThemeRenderer.DrawText(
                ctx,
                Text,
                Tokens.Foreground,
                contentArea.X + pad,
                contentArea.Y + pad,
                contentArea.Width - pad * 2,
                contentArea.Height - pad * 2,
                Tokens.FontSizeSm,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1,
                wordWrap: MaxWidth > 0
            );
        }
    }

    // ── D2D render pipeline (popup HWNDs need their own render target) ──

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

            // Nothing moves inside the render target. The panel fill is the rt.Clear above and the
            // border/corners are DWM window attributes, so neither can ride a render-target
            // transform — a zoom here would scale the CONTENT inside a stationary panel, which
            // reads as every icon having its own scale animation. The whole popup fades as one
            // unit via window alpha instead, the way native menus and tooltips do.
            var paintArgs = new PaintEventArgs(_d2dContext, new Layout.Rectangle(0, 0, w, h));
            OnPaint(paintArgs);

            if (_adopted is { IsVisualNode: true, Visible: true } content)
            {
                var cstate = _d2dContext.SaveState();
                _d2dContext.Translate(content.X, content.Y);
                using (OffscreenRenderScope.Suspend())
                    VisualTreeRenderer.Render(content, _d2dContext, content.Width, content.Height);
                _d2dContext.RestoreState(cstate);
            }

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

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HandlePaint already cleared the render target to SurfaceOverlay before
        // dispatching to OnPaint. Re-filling the entire client area here would
        // be a wasted full-window paint over what Clear just did.
        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, e.ClipBounds.Width, e.ClipBounds.Height));
    }

    /// <summary>
    /// Render this open popover to premultiplied BGRA at its logical size, replaying the paint its window
    /// runs. Null when closed. For documentation captures: the popover is its own top-level window, so a
    /// capture of the window it belongs to never includes it. DWM draws the rounded corners and the
    /// border, so neither is in the bitmap.
    /// </summary>
    public byte[]? RenderToBitmap(out int width, out int height)
    {
        width = 0;
        height = 0;
        if (!IsOpen || _popupWidth <= 0 || _popupHeight <= 0)
            return null;
        using var scope = OffscreenRenderScope.Open(this);
        var rendered = Graphics.ControlRasterizer.Render(
            _popupWidth,
            _popupHeight,
            (ctx, w, h) =>
            {
                ctx.FillRectangle(0, 0, w, h, Tokens.SurfaceOverlay);
                OnPaintContent(ctx, new Layout.Rectangle(0, 0, w, h));
                if (_adopted is { IsVisualNode: true, Visible: true } content)
                {
                    var state = ctx.SaveState();
                    ctx.Translate(content.X, content.Y);
                    VisualTreeRenderer.Render(content, ctx, content.Width, content.Height);
                    ctx.RestoreState(state);
                }
            }
        );
        if (rendered is not { } r)
            return null;
        width = r.Width;
        height = r.Height;
        return r.Bgra;
    }

    // ── Theme change ──

    /// <summary>
    /// A popover is a separate top-level HWND that renders its content into its
    /// own D2D target, outside the main window's visual tree. The base
    /// <see cref="Control.OnThemeChanged"/> only repaints the popup chrome — it
    /// does not reach the retained content subtree (whose visual nodes never
    /// subscribed to <see cref="ThemeManager.TokensChanged"/>) and does not
    /// refresh the once-pushed DWM border colour or corner rounding. Drive all
    /// of that here so any theme axis — Radius included — applies immediately
    /// while the popover is open.
    /// </summary>
    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();

        // Resolved and pushed ahead of the Handle guard below: PopupChrome.RoundCorners is itself a
        // no-op on a zero handle, so doing this first costs nothing live and lets
        // PushedCornerPreferenceForTest observe a Radius change even for the HWND-free popovers unit
        // tests drive through MarkOpenForTest.
        PushCornerPreference();

        if (Handle == IntPtr.Zero)
            return;

        _d2dContext?.ClearBrushCache();
        PopupChrome.SetBorderColor(Handle, Tokens.Border);

        if (Content is null)
            return;

        // Re-resolve the content subtree's cached box styles and token-derived
        // sizes against the new theme.
        RefreshThemeTree(Content);

        // The Radius axis changes the measured size; resize the popup window
        // and re-arrange the content so padding stays correct.
        SyncContentSize();
    }

    private void PushCornerPreference()
    {
        _pushedCornerPreference = PopupChrome.CornerPreferenceFor(Tokens.RadiusAxis);
        _cornerPreferencePushCount++;
        PopupChrome.RoundCorners(Handle, Tokens.RadiusAxis);
    }

    /// <summary>How many times a content owner has asked for a re-measure. Test-only: with no live
    /// window SyncContentSize is a no-op by design, so a counter incremented BEFORE that early
    /// return is the only headless evidence that a property setter notified its open popup.</summary>
    internal int SyncContentSizeCallsForTest { get; private set; }

    /// <summary>
    /// Re-measure <see cref="Content"/> and resize the live popup window if its natural size
    /// changed — for content that changes its own height while already open (e.g.
    /// <see cref="CascadeSelect"/>'s drill-in panel easing between level row counts, or a list that
    /// loses a row). The edge at the trigger stays where it is above and below it; beside it the top-left
    /// corner does. A popover that would leave the screen's work area is placed against its trigger
    /// again, on the other side when only that one has room. No-op with no live window: HWND-free unit
    /// tests drive the popover via <see cref="MarkOpenForTest"/>, which never creates a real
    /// <see cref="Control.Handle"/>, so this is safe to call unconditionally from a content control's own
    /// per-frame tick.
    /// </summary>
    public void SyncContentSize()
    {
        SyncContentSizeCallsForTest++;
        // Only the adopted control is measured and arranged: through a leave fade Content may
        // already name something else, and sizing the window to that would jolt what is fading.
        if (Handle == IntPtr.Zero || _adopted is null || !ReferenceEquals(_adopted, Content))
            return;

        var (pw, ph) = MeasurePopupContent();
        if (pw != _popupWidth || ph != _popupHeight)
        {
            _popupWidth = pw;
            _popupHeight = ph;
            int physW = DpiUtil.ToPhysical(pw, _dpiScale);
            int physH = DpiUtil.ToPhysical(ph, _dpiScale);
            NativeMethods.GetWindowRect(Handle, out var rc);
            if (!ResizedStaysInside(_resolvedPlacement, rc, physW, physH, PopoverPositioner.WorkAreaFor(GetTriggerScreenRect())))
            {
                // Open chose the side for the size it measured then. Only a popover that no longer
                // fits is placed anew: Reposition starts from the requested side, so a flipped one
                // would otherwise jump back below its trigger as soon as it shrank.
                Reposition();
            }
            else if (IsAbovePlacement(_resolvedPlacement))
            {
                // A popover the positioner flipped ABOVE its trigger (no room below) is
                // bottom-anchored: its bottom edge sits just above the trigger. Growing the
                // height must extend UPWARD, so re-place the top-left with the bottom edge
                // pinned. SWP_NOMOVE would instead hold the top-left and grow DOWNWARD over
                // the trigger — the CascadeSelect Unfold settle jump. Below-trigger (Bottom*)
                // and side placements stay top-left-anchored (the SWP_NOMOVE branch), unchanged.
                NativeMethods.SetWindowPos(
                    Handle,
                    IntPtr.Zero,
                    rc.Left,
                    ResizeAnchoredTop(_resolvedPlacement, rc.Top, rc.Bottom, physH),
                    physW,
                    physH,
                    NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_NOZORDER
                );
            }
            else
            {
                NativeMethods.SetWindowPos(
                    Handle,
                    IntPtr.Zero,
                    0,
                    0,
                    physW,
                    physH,
                    NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_NOZORDER
                );
            }
        }
        var pad = GetContentInsets();
        _adopted?.ArrangeOverride(new Layout.Rectangle(pad.Left, pad.Top, pw - pad.Left - pad.Right, ph - pad.Top - pad.Bottom));

        NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
    }

    /// <summary>
    /// Adopt <paramref name="content"/> into the popup's own tree. The popover is never parented into
    /// a window tree, so without borrowing the trigger's owner window the content subtree has no
    /// FrameScheduler and every IFrameTickable in it (ToggleSwitch thumb, Animate, Collapsible
    /// slide, ...) registers against null and never ticks — the Tooltip HoverTickShim bug, again.
    /// Add() propagates this to the whole subtree.
    /// </summary>
    private void AttachContent(Control content)
    {
        content.IsVisualNode = true;
        if (_target?.OwnerWindow is { } owner)
            OwnerWindow = owner;
        Add(content);
        _adopted = content;
    }

    /// <summary>
    /// Re-place the live window against the trigger as it is now, at the popup's current size. The
    /// anchor moves when a host re-anchors an open popup to a new region of its target; the window
    /// has to follow, or the card describing the new subject sits beside the old one.
    /// </summary>
    private void Reposition()
    {
        int physW = DpiUtil.ToPhysical(_popupWidth, _dpiScale);
        int physH = DpiUtil.ToPhysical(_popupHeight, _dpiScale);
        var pos = PopoverPositioner.Calculate(
            GetTriggerScreenRect(),
            physW,
            physH,
            Placement,
            DpiUtil.ToPhysical(Offset, _dpiScale),
            false
        );
        _resolvedPlacement = pos.ResolvedPlacement;
        NativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            pos.X,
            pos.Y,
            physW,
            physH,
            NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_NOZORDER
        );
    }

    /// <summary>
    /// True when <paramref name="placement"/> puts the popup ABOVE its trigger — the positioner's
    /// auto-flip can resolve a Bottom* request to one of these when there is no room below.
    /// </summary>
    internal static bool IsAbovePlacement(PopoverPlacement placement) =>
        placement is PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd;

    /// <summary>
    /// The new window top (Y) after a live resize. An above-trigger popup keeps its BOTTOM edge
    /// fixed and grows upward: <c>currentBottom - newPhysicalHeight</c>. Every other placement keeps
    /// its TOP edge fixed (SWP_NOMOVE semantics): the unchanged <paramref name="currentTop"/>. Pure +
    /// static so the placement-aware anchor math is unit-testable without a real popup HWND.
    /// </summary>
    internal static int ResizeAnchoredTop(PopoverPlacement placement, int currentTop, int currentBottom, int newPhysicalHeight) =>
        IsAbovePlacement(placement) ? currentBottom - newPhysicalHeight : currentTop;

    /// <summary>
    /// Whether the window, resized in place (<see cref="ResizeAnchoredTop"/>), still lies inside
    /// <paramref name="workArea"/>. When it does not, the popup has to be placed against its trigger again.
    /// </summary>
    internal static bool ResizedStaysInside(
        PopoverPlacement placement,
        RECT current,
        int newWidth,
        int newHeight,
        RECT workArea
    ) =>
        PopoverPositioner.FitsOnScreen(
            current.Left,
            ResizeAnchoredTop(placement, current.Top, current.Bottom, newHeight),
            newWidth,
            newHeight,
            workArea
        );

    // ── Lifecycle ──

    /// <summary>
    /// When <c>true</c> (default), <see cref="Open"/> calls
    /// <c>SetCapture(Handle)</c> so clicks outside the popup dismiss it.
    /// Subclasses like <see cref="Tooltip"/> override this to <c>false</c> so
    /// the cursor remains free to interact with the rest of the UI.
    /// </summary>
    protected virtual bool CapturesMouseOnOpen => true;

    /// <summary>
    /// Whether opening this popover dismisses other non-nested open popovers.
    /// True for real popovers so unrelated triggers replace each other; a passive
    /// overlay like <see cref="Tooltip"/> overrides this to false so a deferred
    /// hover-open never tears down a real popover the user just opened.
    /// </summary>
    protected virtual bool DismissesOtherPopoversOnOpen => true;

    /// <summary>
    /// Raised when the pointer enters the popup's own client bounds — distinct from
    /// <see cref="_hoveredChild"/> tracking above, which is keyed to a specific hosted control and
    /// misses the padding/gap area of the popup itself. No-op by default;
    /// <see cref="Tooltip"/>'s close-grace machine (the crossable <c>SpacingSm</c> gap between a
    /// trigger and its <see cref="HoverCard"/>) overrides this to know when the pointer has crossed
    /// onto the card content.
    /// </summary>
    protected virtual void OnPopupPointerEnter() { }

    /// <summary>Counterpart to <see cref="OnPopupPointerEnter"/> — the pointer left the popup's bounds.</summary>
    protected virtual void OnPopupPointerExit() { }

    /// <summary>
    /// Open the popup window. Protected/virtual so subclasses can chain
    /// pre/post behaviour around the standard open sequence.
    /// </summary>
    protected virtual void Open()
    {
        if (_isOpen)
            return;

        // Tests that drive a full open PIPELINE (tooltip dwell completion, warm-chain instant
        // open) reach this method through production code, unlike tests that can call
        // MarkOpenForTest directly. A real popup HWND here is thread-affine and created on an
        // xUnit worker thread with no message pump: it lingers as a ghost "not responding"
        // rounded rectangle on the desktop and destabilizes the parallel suite. The seam keeps
        // the pipeline real and stubs only this terminal step.
        if (HwndFreeOpenForTest)
        {
            MarkOpenForTest();
            // The seam stubs only the HWND step — Opened is part of the open CONTRACT (triggers
            // restyle for open-holds-fill, consumers scroll-to-selection on it), so it still fires.
            Opened?.Invoke();
            return;
        }

        // Re-opening while the leave animation is still tearing the window down:
        // reuse the live window/D2D/content and just reverse back to shown.
        if (_leaving && Handle != IntPtr.Zero)
        {
            _leaving = false;
            PushOpen();
            LogicalOpen();
            // Content assigned during the fade was only recorded; the reopened window shows it now.
            SyncAdoptedContent();
            StartAnim();
            if (CapturesMouseOnOpen)
            {
                PopupCaptureArbiter.Shared.Register(Handle, this);
                NativeMethods.SetCapture(Handle);
            }
            Opened?.Invoke();
            return;
        }

        // Decide whether we stack on top of an existing popover or replace it.
        // A new popover is "nested" when its trigger lives inside the visual
        // subtree of an already-open popover's content — e.g. a ComboBox
        // dropdown opening from inside a ThemeSettings popover. Nested popovers
        // stack so the parent stays visible. Unrelated triggers close every
        // open popover first so we never accumulate orphans.
        bool nested = false;
        var open = OpenPopovers;
        if (open.Count > 0 && _target is not null)
        {
            for (Control? c = _target; c is not null; c = c.Parent)
            {
                if (c is Popover p && open.Contains(p))
                {
                    nested = true;
                    break;
                }
            }
        }
        if (!nested && DismissesOtherPopoversOnOpen)
        {
            while (TopOpenPopoverOfThisThread() is { } top)
                top.Close();
        }

        _isOpening = true;
        PushOpen();
        LogicalOpen();

        var hostHandle = TriggerHostHandle();
        _dpiScale = DpiUtil.ScaleFor(hostHandle);
        _ownerHandle = ResolveOwner(hostHandle);
        var (pw, ph) = MeasurePopupContent();
        _popupWidth = pw;
        _popupHeight = ph;
        var triggerRect = GetTriggerScreenRect();
        var pos = PopoverPositioner.Calculate(
            triggerRect,
            DpiUtil.ToPhysical(pw, _dpiScale),
            DpiUtil.ToPhysical(ph, _dpiScale),
            Placement,
            DpiUtil.ToPhysical(Offset, _dpiScale),
            false
        );
        _resolvedPlacement = pos.ResolvedPlacement; // may differ from Placement after an auto-flip

        // hWndParent on a WS_POPUP window is the OWNER: it is what hides the popup when its window
        // minimises and destroys it when that window closes. This passed IntPtr.Zero, so the popup
        // was unowned — topmost, outliving the window it belonged to. Window.cs:494 has always
        // passed a real OwnerHandle; this brings Popover in line.
        try
        {
            CreateHandleCore(_ownerHandle, pos.X, pos.Y, DpiUtil.ToPhysical(pw, _dpiScale), DpiUtil.ToPhysical(ph, _dpiScale));
        }
        catch
        {
            AbandonOpen();
            throw;
        }
        PopupSurfaces.Register(this);

        // DWM Radius-axis corner shape + themed border (Windows 11+)
        PushCornerPreference();
        PopupChrome.SetBorderColor(Handle, Tokens.Border);

        // Create D2D render target for this popup HWND
        _d2dManager = new D2DRenderTargetManager(Handle, () => _dpiScale);
        _d2dManager.Create();
        _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext, _d2dManager);

        if (Content is not null)
        {
            var pad = GetContentInsets();
            AttachContent(Content);
            Content.ArrangeOverride(
                new Layout.Rectangle(pad.Left, pad.Top, pw - pad.Left - pad.Right, ph - pad.Top - pad.Bottom)
            );
        }

        // Seed the layered alpha BEFORE the window is shown, or the first composited frame
        // is a fully opaque panel — the flash this whole mechanism exists to remove.
        ApplyWindowAlpha(AnimateTransitions ? 0f : 1f);

        // Show without activating — prevents parent window from losing focus. A driven process that shows
        // nothing (Window.DrivenPopupsOffScreen) keeps the popup hidden: it is open in every other way.
        NativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            (Window.DrivenPopupsOffScreen ? 0u : NativeConstants.SWP_SHOWWINDOW)
                | NativeConstants.SWP_NOACTIVATE
                | NativeConstants.SWP_NOMOVE
                | NativeConstants.SWP_NOSIZE
                | NativeConstants.SWP_NOZORDER
        );
        _isOpening = false;

        if (CapturesMouseOnOpen)
        {
            // Capture mouse to detect clicks outside the popup. Registering first is what lets the
            // popup we may be stealing capture FROM recognise us as a framework popup rather than a
            // foreign thief — SetCapture delivers its WM_CAPTURECHANGED synchronously.
            PopupCaptureArbiter.Shared.Register(Handle, this);
            NativeMethods.SetCapture(Handle);
        }

        // Start the enter transition. The window is visible but fully transparent, so the panel,
        // its border, and the content all fade up together as one surface.
        if (AnimateTransitions)
        {
            _animProgress = 0f;
            _leaving = false;
            StartAnim();
        }
        else
        {
            _animProgress = 1f;
        }

        Opened?.Invoke();
    }

    // An open whose window could not be made undoes its logical open and leaves the stack, so a failed open
    // leaves no popover that is open in name only. Capture was never taken, so nothing hands it back.
    private void AbandonOpen()
    {
        _isOpening = false;
        _isOpen = false;
        UnsubscribeFromAncestorScroll();
        PopOverlayRegistration();
        lock (_openPopoversGate)
            _openPopovers.Remove(this);
    }

    /// <summary>
    /// The per-popover state a logical open establishes — the exact counterpart of <see cref="LogicalClose"/>.
    /// Every open path routes through here so none can drift from the others: the reopen-during-leave branch
    /// re-registered the overlay but skipped <see cref="SubscribeToAncestorScroll"/>, leaving a popover
    /// reopened mid-leave no longer tracking its trigger. The static <c>_openPopovers</c> stack stays with the
    /// callers — the HWND-free test seam shares this method, and must not touch process-wide state.
    /// </summary>
    private void LogicalOpen()
    {
        _isOpen = true;
        PushOverlayRegistration();
        SubscribeToAncestorScroll();
    }

    /// <summary>Close the popup. Protected/virtual to mirror <see cref="Open"/>.</summary>
    protected virtual void Close()
    {
        if (!_isOpen)
            return;
        LogicalClose();

        // Keep the window alive (non-interactive) and play the leave transition;
        // the real teardown happens once the content has animated out.
        if (AnimateTransitions && Handle != IntPtr.Zero && _d2dManager is not null)
        {
            _leaving = true;
            StartAnim();
        }
        else
        {
            Teardown();
        }
    }

    // Release capture / leave the popover stack / fire Closed immediately, while
    // the window may linger for the leave animation. After this the popup no
    // longer participates in interaction (see the guard in HandleMessage).
    private void LogicalClose()
    {
        _isOpen = false;
        _suppressNextToggle = false;

        // Closing mid-press: the !_isOpen guard swallows the following
        // WM_LBUTTONUP, so release the pressed child here or it would stay
        // stale (and keep receiving moves) across a reopen.
        if (_pressedChild is not null)
        {
            _pressedChild.IsPressed = false;
            _pressedChild = null;
        }

        // Same for the hovered child: without this a reopened popover paints a stale hover on whatever
        // child the pointer last sat over. Mirrors the leave block in the WM_MOUSEMOVE handler above.
        if (_hoveredChild is not null)
        {
            _hoveredChild.IsHovered = false;
            _hoveredChild.OnMouseLeave();
            _hoveredChild = null;
        }

        // Reset popup-level pointer tracking: a close while the pointer is inside the popup (Esc,
        // ancestor scroll) never gets a WM_MOUSELEAVE, so these would stay latched — the next open
        // would then skip re-arming TrackMouseEvent (the close-grace machine's only "left the card"
        // signal, since a hover popup doesn't capture the mouse) and swallow the next popup enter.
        _pointerInsidePopup = false;
        _trackingPopupMouseLeave = false;

        // Drop keyboard focus so a focused TextBox releases its native EDIT / caret blinker.
        FocusChild(null);

        UnsubscribeFromAncestorScroll();
        if (CapturesMouseOnOpen)
        {
            // Leave the registry BEFORE the capture moves: releasing re-enters this window's own
            // WM_CAPTURECHANGED, and every popup consulting the arbiter must already see us gone.
            PopupCaptureArbiter.Shared.Unregister(Handle);
            NativeMethods.ReleaseCapture();
        }

        lock (_openPopoversGate)
            _openPopovers.Remove(this);
        PopOverlayRegistration();
        // If a parent popover is still open below us in the stack, hand
        // capture back to it so outside-clicks dismiss it correctly.
        if (CapturesMouseOnOpen && TopOpenPopoverOfThisThread() is { } top)
        {
            if (top.CapturesMouseOnOpen && top.Handle != IntPtr.Zero)
                NativeMethods.SetCapture(top.Handle);
        }

        Closed?.Invoke();
    }

    /// <summary>
    /// Lets the trigger consume the first Esc while a transient in-popup mode is active — a searchable
    /// <see cref="ComboBox"/> clears its filter rather than losing the whole list to one keystroke.
    /// Returning <c>true</c> keeps the popover open; a second press then dismisses it as usual.
    /// </summary>
    internal Func<bool>? EscapeHandler { get; set; }

    /// <summary>Esc closes the whole popover and returns focus to its trigger (overlays.md: "always, even mid-edit").</summary>
    Control? IDismissibleOverlay.DismissForEscape()
    {
        if (EscapeHandler?.Invoke() == true)
            return null;
        Close();
        return _target;
    }

    /// <summary>
    /// The owner window is being destroyed: close without the leave animation, as <see cref="OnDisposing"/> does.
    /// Not <see cref="Close"/>: on a live window that hands the teardown to the leave animation's WM_TIMER, which never
    /// fires once the message loop has ended. The router pop inside <see cref="LogicalClose"/> is safe, because the
    /// window walks a snapshot of its overlay stack.
    /// </summary>
    void IDismissibleOverlay.CloseNow()
    {
        if (_isOpen)
            LogicalClose();
        if (_leaving || Handle != IntPtr.Zero || _d2dManager is not null)
            Teardown();
    }

    // Forward in-menu navigation keys/chars to the content only when it is a menu target
    // (DropdownMenu's MenuItemsView). A generic popover hosting a form returns false, so the
    // router lets those keys bubble to the focused control (or its native EDIT) untouched.
    bool IKeyboardNavigableOverlay.HandleNavigationKey(int keyCode) =>
        (Content as IMenuKeyboardTarget)?.HandleNavigationKey(keyCode) ?? false;

    bool IKeyboardNavigableOverlay.HandleNavigationChar(char c) =>
        (Content as IMenuKeyboardTarget)?.HandleNavigationChar(c) ?? false;

    bool IKeyboardNavigableOverlay.IsMenuKeyboardTarget => Content is IMenuKeyboardTarget;

    private Window? ResolveOwnerWindow() => _target?.OwnerWindow ?? _target?.FindOwnerWindow();

    private void PushOverlayRegistration()
    {
        _overlayOwnerWindow = ResolveOwnerWindow();
        _overlayOwnerWindow?.InputRouter?.PushOverlay(this);
    }

    private void PopOverlayRegistration()
    {
        _overlayOwnerWindow?.InputRouter?.PopOverlay(this);
        _overlayOwnerWindow = null;
    }

    // ── Test seams ──

    /// <summary>
    /// When set, <see cref="Open"/> performs <see cref="MarkOpenForTest"/> instead of creating
    /// the real popup HWND. For tests that must exercise the full open pipeline (dwell
    /// completion, warm-chain instant open) and therefore cannot call
    /// <see cref="MarkOpenForTest"/> directly. Such tests should also pin
    /// <c>Handle == IntPtr.Zero</c> after the open so a seam regression fails the suite instead
    /// of leaking ghost popup windows onto the desktop.
    /// </summary>
    internal bool HwndFreeOpenForTest;

    /// <summary>How many ancestor <see cref="ScrollViewer"/>s this popover currently tracks (test hook).</summary>
    internal int AncestorScrollSubscriptionsForTest => _scrollViewers?.Count ?? 0;

    /// <summary>
    /// Performs the logical open WITHOUT the native window/D2D creation <see cref="Open"/> otherwise does —
    /// real popup HWNDs are thread-affine and unsafe to create from a unit test under this suite's parallel
    /// test execution. Shares <see cref="LogicalOpen"/> with production rather than restating a subset of it,
    /// so a test cannot pass against bookkeeping the real open paths do not actually do.
    /// </summary>
    internal void MarkOpenForTest() => LogicalOpen();

    /// <summary><see cref="MarkOpenForTest"/> that also joins the process-wide open stack, as a real open does.</summary>
    internal void OpenOnStackForTest()
    {
        PushOpen();
        LogicalOpen();
    }

    /// <summary>Test seam — counts this popover as on screen for <see cref="OffscreenRenderScope.IsShownTree"/>
    /// without a real HWND.</summary>
    internal void MarkShownForTest() => IsMarkedShownForTest = true;

    internal bool IsMarkedShownForTest { get; private set; }

    /// <summary>Test seam — opens the popover as <see cref="Open"/> leaves it for <see cref="RenderToBitmap"/>: content
    /// adopted, the popup sized and the content arranged inside its insets, with no window handle.</summary>
    internal void OpenForRenderTest(int width, int height)
    {
        MarkOpenForTest();
        if (_content is { } content && !ReferenceEquals(_adopted, content))
            AttachContent(content);
        _popupWidth = width;
        _popupHeight = height;
        var pad = GetContentInsets();
        _adopted?.ArrangeOverride(
            new Layout.Rectangle(pad.Left, pad.Top, width - pad.Left - pad.Right, height - pad.Top - pad.Bottom)
        );
    }

    /// <summary>Drives the Esc path <see cref="InputRouter.HandleEscape"/> takes against the overlay stack.</summary>
    internal Control? DismissForEscapeForTest() => ((IDismissibleOverlay)this).DismissForEscape();

    // Destroy the window + D2D resources. Called either immediately (no
    // animation) or after the leave animation completes.
    private void Teardown()
    {
        StopAnim();
        _leaving = false;

        if (_adopted is not null)
            Detach(_adopted);
        _adopted = null;

        _d2dContext?.Dispose();
        _d2dContext = null;
        _d2dManager?.Dispose();
        _d2dManager = null;
        _d2dResizer.Reset();

        // Windows recycles HWND values, so a registration outliving its window would eventually make
        // an unrelated popup stand down for a stranger. Teardown is the last chance to drop it —
        // paths that destroy the window without a LogicalClose (Dispose) never reach that one.
        PopupCaptureArbiter.Shared.Unregister(Handle);
        PopupSurfaces.Unregister(this);
        DestroyHandle();
    }

    /// <summary>
    /// A UI-scale change: close through the virtual <see cref="Close"/> so a subclass still runs its
    /// own bookkeeping (a Tooltip's dwell and close-grace clocks) and focus is restored, then force the
    /// window down. The forced teardown is the point: <see cref="Close"/> alone hands a still-open
    /// popup to the leave animation, and a second Close on a leaving popup does nothing.
    /// </summary>
    void IScaleVolatilePopup.DismissForScaleChange()
    {
        if (_isOpen)
            Close();
        Teardown();
    }

    // ── Animation driver (per-popup WM_TIMER) ──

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

    /// <inheritdoc />
    bool IOverlayHost.IsEnterInProgress => !_leaving && _animProgress < 1f;

    private void StopAnim()
    {
        if (_animRunning && Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, (IntPtr)AnimTimerId);
        _animRunning = false;
    }

    private void AdvanceAnim()
    {
        long now = Environment.TickCount64;
        float dt = _lastAnimTick == 0 ? OverlayMotion.FrameIntervalMs : MathF.Min(now - _lastAnimTick, 100f);
        _lastAnimTick = now;

        float target = _leaving ? 0f : 1f;
        float step = dt / MathF.Max(_leaving ? CloseDurationMs : OpenDurationMs, 1f);
        if (_animProgress < target)
            _animProgress = MathF.Min(target, _animProgress + step);
        else if (_animProgress > target)
            _animProgress = MathF.Max(target, _animProgress - step);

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

    /// <summary>
    /// Sets the whole-window alpha driving the enter/leave fade. Under LWA_ALPHA a fully
    /// transparent window passes mouse input through, but every PARTIAL alpha still hit-tests —
    /// so the guards keyed on <c>_isOpen</c>/<c>_leaving</c> remain load-bearing through the fade.
    /// </summary>
    private void ApplyWindowAlpha(float opacity)
    {
        if (Handle == IntPtr.Zero)
            return;
        byte alpha = (byte)MathF.Round(System.Math.Clamp(opacity, 0f, 1f) * 255f);
        NativeMethods.SetLayeredWindowAttributes(Handle, 0, alpha, NativeConstants.LWA_ALPHA);
    }

    // ── Positioning ──

    private int GetContentPadding() => ContentPadding >= 0 ? ContentPadding : Tokens.SpacingMd;

    private Padding GetContentInsets() => ContentInsets ?? new Padding(GetContentPadding());

    private (int Width, int Height) MeasurePopupContent()
    {
        if (Content is not null)
        {
            // Content is in no tree while the popover is closed, so it missed a theme change since; attaching it would
            // bring it up to date only after this measure.
            if (Content.IsThemeStale)
                RefreshThemeTree(Content);
            var insets = GetContentInsets();
            int padW = insets.Left + insets.Right;
            int padH = insets.Top + insets.Bottom;
            // Measure against the max (so responsive content can fit within it),
            // then size the popup to the content and clamp to the max — the popup
            // auto-covers its content but never grows past MaxWidth/MaxHeight.
            int availW = (MaxWidth > 0 ? MaxWidth : 400) - padW;
            int availH = (MaxHeight > 0 ? MaxHeight : 600) - padH;
            var contentSize = Content.Measure(new Size(Math.Max(availW, 0), Math.Max(availH, 0)));
            int w = contentSize.Width + padW;
            int h = contentSize.Height + padH;
            if (MaxWidth > 0)
                w = Math.Min(w, MaxWidth);
            if (MaxHeight > 0)
                h = Math.Min(h, MaxHeight);
            return (w, h);
        }

        int textPad = Tokens.SpacingMd * 2;

        if (Text is not null)
        {
            // Use DirectWrite to measure the actual glyph advance. The earlier
            // `Text.Length * 7` heuristic clipped CJK, italic, and most non-Latin
            // text; it also over-padded narrow Latin strings.
            // A MaxWidth wraps the text within it; unset keeps the one-line measure.
            var (textW, textH) =
                MaxWidth > 0
                    ? ThemeRenderer.MeasureText(
                        Text,
                        Tokens.FontSizeSm,
                        maxWidth: Math.Max(MaxWidth - textPad, 1),
                        wordWrap: true
                    )
                    : ThemeRenderer.MeasureText(Text, Tokens.FontSizeSm);
            int w = (int)MathF.Ceiling(textW) + textPad;
            int h = (int)MathF.Ceiling(textH) + textPad;
            return (Math.Max(w, 60), Math.Max(h, 28));
        }

        return (120, 40 + textPad);
    }

    /// <summary>
    /// Compute the trigger's screen rectangle by walking up the parent chain
    /// and accumulating offsets until we find an ancestor that owns its own
    /// HWND — typically the main <see cref="Window"/>, but also a parent
    /// <see cref="Popover"/> when this popover was opened from inside another
    /// popover's content (e.g. a ComboBox dropdown inside a ThemeSettings
    /// popover). Once a HWND owner is found we map the accumulated local point
    /// to screen coordinates via <c>ClientToScreen</c>.
    /// </summary>
    /// <summary>
    /// The screen rect the popup is positioned against. Virtual so a subclass can anchor elsewhere — e.g.
    /// <see cref="Tooltip"/> anchors to the cursor instead of the trigger's edge.
    /// </summary>
    private protected virtual RECT GetTriggerScreenRect()
    {
        if (_target is null)
            return new RECT
            {
                Left = 0,
                Top = 0,
                Right = 100,
                Bottom = 30,
            };

        int localX = AnchorRect?.X ?? 0;
        int localY = AnchorRect?.Y ?? 0;
        int w = AnchorRect?.Width ?? _target.Width;
        int h = AnchorRect?.Height ?? _target.Height;

        if (!_target.IsVisualNode && _target.Handle != IntPtr.Zero)
        {
            NativeMethods.GetWindowRect(_target.Handle, out var rect);
            if (AnchorRect is null)
                return rect; // whole HWND target: preserve the exact native window rect
            float ts = DpiUtil.ScaleFor(_target.Handle);
            return new RECT
            {
                Left = rect.Left + DpiUtil.ToPhysical(localX, ts),
                Top = rect.Top + DpiUtil.ToPhysical(localY, ts),
                Right = rect.Left + DpiUtil.ToPhysical(localX + w, ts),
                Bottom = rect.Top + DpiUtil.ToPhysical(localY + h, ts),
            };
        }

        var (hostHandle, ax, ay, sx, sy) = FindHwndAncestor(_target);
        if (hostHandle == IntPtr.Zero)
            return new RECT
            {
                Left = _target.X + localX,
                Top = _target.Y + localY,
                Right = _target.X + localX + w,
                Bottom = _target.Y + localY + h,
            };

        float hs = DpiUtil.ScaleFor(hostHandle);
        var pt = new POINT { X = DpiUtil.ToPhysical(ax + localX * sx, hs), Y = DpiUtil.ToPhysical(ay + localY * sy, hs) };
        NativeMethods.ClientToScreen(hostHandle, ref pt);

        return new RECT
        {
            Left = pt.X,
            Top = pt.Y,
            Right = pt.X + DpiUtil.ToPhysical(w * sx, hs),
            Bottom = pt.Y + DpiUtil.ToPhysical(h * sy, hs),
        };
    }

    /// <summary>The HWND whose monitor the popup opens on — the trigger's own HWND or its nearest HWND ancestor.</summary>
    private IntPtr _ownerHandle;

    /// <summary>
    /// The window this popup is owned BY, resolved from the anchor's host at show time. An owner
    /// must be top-level and <see cref="TriggerHostHandle"/> can hand back a child HWND (a
    /// non-visual-node control hosts its own), so the chain is walked to its root. Zero when the
    /// anchor has no HWND ancestor at all, which is the headless case and is unchanged behaviour.
    /// </summary>
    private static IntPtr ResolveOwner(IntPtr hostHandle) =>
        hostHandle == IntPtr.Zero ? IntPtr.Zero : NativeMethods.GetAncestor(hostHandle, NativeConstants.GA_ROOT);

    /// <summary>P0.3 seam: the HWND this popup was created under — its owner, not its parent.</summary>
    internal IntPtr OwnerHandleForTest => _ownerHandle;

    /// <summary>P0.3 seam: the owner-resolution rule, pinnable without a live window.</summary>
    internal static IntPtr ResolveOwnerForTest(IntPtr hostHandle) => ResolveOwner(hostHandle);

    private IntPtr TriggerHostHandle()
    {
        if (_target is null)
            return IntPtr.Zero;
        if (!_target.IsVisualNode && _target.Handle != IntPtr.Zero)
            return _target.Handle;
        return FindHwndAncestor(_target).Host;
    }

    internal RECT GetTriggerScreenRectForTest() => GetTriggerScreenRect();

    internal (int Width, int Height) MeasurePopupContentForTest() => MeasurePopupContent();

    /// <summary>
    /// The nearest ancestor that owns its own native HWND, this control's position in that
    /// ancestor's client space, and the render scale accumulated along the way.
    /// </summary>
    private static (IntPtr Host, float X, float Y, float ScaleX, float ScaleY) FindHwndAncestor(Control control) =>
        CoordinateMapper.ToHwndClient(control);

    // ── Message handling ──

    private bool IsInsidePopup(int clientX, int clientY)
    {
        NativeMethods.GetClientRect(Handle, out var rc);
        return clientX >= 0
            && clientY >= 0
            && clientX < DpiUtil.ToLogical(rc.Width, _dpiScale)
            && clientY < DpiUtil.ToLogical(rc.Height, _dpiScale);
    }

    /// <summary>
    /// Forwards to <see cref="Window.MapCursorId"/> so the popup path reads the same cursor mapping
    /// as every other host instead of keeping its own copy that can silently fall behind.
    /// </summary>
    internal static int CursorIdFor(CursorType? cursor) => Window.MapCursorId(cursor ?? CursorType.Arrow);

    // Popup-level enter/exit (distinct from the per-child _hoveredChild tracking in WM_MOUSEMOVE):
    // fires OnPopupPointerEnter/Exit for Tooltip's close-grace machine. Arms TrackMouseEvent so a
    // WM_MOUSELEAVE arrives when the pointer leaves the HWND outright (Tooltip doesn't capture the
    // mouse, so plain WM_MOUSEMOVE stops the instant the cursor crosses the popup edge — there is
    // no further move to detect it). One method shared by the real WM_MOUSEMOVE handler and the
    // *ForTest seams so tests exercise the identical state transitions.
    private void UpdatePopupPointerTracking(bool insideNow)
    {
        if (insideNow != _pointerInsidePopup)
        {
            _pointerInsidePopup = insideNow;
            if (insideNow)
                OnPopupPointerEnter();
            else
                OnPopupPointerExit();
        }
        if (insideNow && !_trackingPopupMouseLeave)
        {
            var tme = new TRACKMOUSEEVENT
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<TRACKMOUSEEVENT>(),
                dwFlags = NativeConstants.TME_LEAVE,
                hwndTrack = Handle,
            };
            NativeMethods.TrackMouseEvent(ref tme);
            _trackingPopupMouseLeave = true;
        }
    }

    internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)
    {
        // While the leave animation finishes the popup is logically closed and
        // non-interactive — only paint + the animation timer keep running.
        if (
            !_isOpen
            && msg
                is NativeConstants.WM_MOUSEMOVE
                    or NativeConstants.WM_MOUSELEAVE
                    or NativeConstants.WM_LBUTTONDOWN
                    or NativeConstants.WM_LBUTTONDBLCLK
                    or NativeConstants.WM_LBUTTONUP
                    or NativeConstants.WM_RBUTTONDOWN
                    or NativeConstants.WM_CAPTURECHANGED
                    or NativeConstants.WM_KEYDOWN
        )
        {
            return IntPtr.Zero;
        }

        switch (msg)
        {
            case NativeConstants.WM_PAINT:
                PendingHostLayout.FlushFor(this);
                HandlePaint();
                return IntPtr.Zero;

            case NativeConstants.WM_SIZE:
                // SyncContentSize moves the popup window whenever the content's natural height
                // changes while open — a CascadeSelect drill eases across a whole sweep of them.
                // The render target has to follow, or Direct2D presents the surface it was created
                // with scaled to the new window. Additive: falls through to the base handler, which
                // still updates the popover's own extent and re-lays-out its children.
                _d2dResizer.OnWmSize(lParam);
                break;

            case NativeConstants.WM_TIMER:
                if ((int)wParam == AnimTimerId)
                {
                    AdvanceAnim();
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_ERASEBKGND:
                return (IntPtr)1;

            case NativeConstants.WM_MOUSEMOVE:
            {
                int mx = DpiUtil.ToLogical(LowWord(lParam), _dpiScale),
                    my = DpiUtil.ToLogical(HighWord(lParam), _dpiScale);

                UpdatePopupPointerTracking(IsInsidePopup(mx, my));

                // Mirror InputRouter's captured-control semantics: while a child is
                // pressed the popup HWND holds Win32 capture, so keep routing moves
                // to that child even when the pointer leaves the popup bounds —
                // otherwise drags started inside (e.g. a dropdown scrollbar thumb)
                // freeze at the edge — and never send it OnMouseLeave mid-press.
                if (_pressedChild is not null)
                {
                    var (lx, ly) = ToLocal(_pressedChild, mx, my);
                    _pressedChild.OnMouseMove(lx, ly);
                }
                else if (IsInsidePopup(mx, my))
                {
                    var hit = HitTestEngine.HitTest(this, mx, my);
                    if (hit != _hoveredChild)
                    {
                        if (_hoveredChild is not null)
                        {
                            _hoveredChild.IsHovered = false;
                            _hoveredChild.OnMouseLeave();
                        }
                        _hoveredChild = hit;
                        if (_hoveredChild is not null)
                        {
                            _hoveredChild.IsHovered = true;
                            _hoveredChild.OnMouseEnter();
                        }
                    }
                    if (hit is not null)
                    {
                        var (lx, ly) = ToLocal(hit, mx, my);
                        hit.OnMouseMove(lx, ly);
                    }
                }
                else if (_hoveredChild is not null)
                {
                    _hoveredChild.IsHovered = false;
                    _hoveredChild.OnMouseLeave();
                    _hoveredChild = null;
                }
                int cursorId = CursorIdFor(_hoveredChild?.HoverCursor);
                NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)cursorId));
                Invalidate();
                return IntPtr.Zero;
            }

            case NativeConstants.WM_MOUSELEAVE:
                _trackingPopupMouseLeave = false;
                if (_pointerInsidePopup)
                {
                    _pointerInsidePopup = false;
                    OnPopupPointerExit();
                }
                return IntPtr.Zero;

            case NativeConstants.WM_MOUSEWHEEL:
            case NativeConstants.WM_MOUSEHWHEEL:
                RouteMouseWheel(msg, wParam, lParam);
                return IntPtr.Zero;

            case NativeConstants.WM_LBUTTONDOWN:
            case NativeConstants.WM_LBUTTONDBLCLK: // route the 2nd press so hosted controls can detect double/triple-click
            {
                int mx = DpiUtil.ToLogical(LowWord(lParam), _dpiScale),
                    my = DpiUtil.ToLogical(HighWord(lParam), _dpiScale);
                if (!IsInsidePopup(mx, my))
                {
                    bool isOnTrigger = false;
                    if (_target is not null)
                    {
                        InputState.GetCursorPos(out var cursorPt);
                        var targetRect = GetTriggerScreenRect();
                        isOnTrigger =
                            cursorPt.X >= targetRect.Left
                            && cursorPt.X < targetRect.Right
                            && cursorPt.Y >= targetRect.Top
                            && cursorPt.Y < targetRect.Bottom;
                    }

                    if (isOnTrigger && !DismissOnTriggerClick)
                    {
                        _suppressNextToggle = true;
                        return IntPtr.Zero;
                    }

                    if (isOnTrigger)
                        _suppressNextToggle = true;

                    Close();
                    return IntPtr.Zero;
                }

                var hit = HitTestEngine.HitTest(this, mx, my);
                if (hit is not null)
                {
                    var (lx, ly) = ToLocal(hit, mx, my);
                    PressAndFocusChild(hit, lx, ly);
                }
                return IntPtr.Zero;
            }

            case NativeConstants.WM_LBUTTONUP:
            {
                int mx = DpiUtil.ToLogical(LowWord(lParam), _dpiScale),
                    my = DpiUtil.ToLogical(HighWord(lParam), _dpiScale);
                var target = _pressedChild;
                if (target is not null)
                {
                    bool wasPressed = target.IsPressed;
                    target.IsPressed = false;
                    var (lx, ly) = ToLocal(target, mx, my);
                    target.OnMouseUp(MouseButton.Left, lx, ly);
                    if (wasPressed)
                        target.OnClick();
                    _pressedChild = null;
                    Invalidate();
                }
                return IntPtr.Zero;
            }

            case NativeConstants.WM_RBUTTONDOWN:
            {
                int mx = DpiUtil.ToLogical(LowWord(lParam), _dpiScale),
                    my = DpiUtil.ToLogical(HighWord(lParam), _dpiScale);
                if (!IsInsidePopup(mx, my))
                {
                    Close();
                    return IntPtr.Zero;
                }
                // Inside: route to the child so a hosted control can show its own context menu.
                var rhit = HitTestEngine.HitTest(this, mx, my);
                if (rhit is not null)
                {
                    var (lx, ly) = ToLocal(rhit, mx, my);
                    rhit.OnMouseDown(MouseButton.Right, lx, ly);
                }
                return IntPtr.Zero;
            }

            case NativeConstants.WM_CAPTURECHANGED:
                // Reclaim so an outside click still light-dismisses this popup — unless capture went
                // to another live framework popup, which is a deliberate handoff. That covers a
                // stacked child popover (a ComboBox dropdown opened from inside our content) and,
                // since the arbiter spans both popup families, a MenuPopup chain opened from a
                // control we host: reclaiming from THAT is what left an orphaned context menu on
                // screen, topmost and undismissable.
                if (_isOpen && !_isOpening && PopupCaptureArbiter.Shared.ShouldReclaim(lParam, Handle))
                    NativeMethods.SetCapture(Handle);
                return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    /// <summary>
    /// Press a hit child, dispatch the mouse-down to it, and give it keyboard focus. The popup HWND
    /// has no router of its own, so clicks arriving here must drive the OWNER window's focus
    /// themselves — otherwise a hosted <see cref="TextBox"/>'s native EDIT is never SetFocus'd and
    /// the field can't be typed into, and a hosted visual-node editor never receives the owner
    /// window's keystrokes at all. One statement list shared by the real WM_LBUTTONDOWN and its test
    /// seam, so a test cannot agree with a sequence production does not actually run.
    /// </summary>
    private void PressAndFocusChild(Control hit, int localX, int localY)
    {
        _pressedChild = hit;
        hit.IsPressed = true;

        // Mirror InputRouter.HandleMouseDown's post-dispatch focus rule: a handler that moved focus
        // itself wins over the click's default target. CodeDisplay does exactly that for a click in
        // its find bar, which is NOT in the control tree — the hit-test returns the editor, so
        // focusing the hit afterwards would blur the find field's native EDIT and send the user's
        // typing into the document. This popup is a separate HWND that never reaches
        // HandleMouseDown, so the router has to be told a dispatch is in flight.
        var router = (_overlayOwnerWindow ?? ResolveOwnerWindow())?.InputRouter;
        var focusBefore = router?.FocusedControl;
        bool redirected = false;
        bool priorBracket = router?.BeginExternalMouseDown() ?? false;
        try
        {
            hit.OnMouseDown(MouseButton.Left, localX, localY);
        }
        finally
        {
            redirected = router?.EndExternalMouseDown(priorBracket) ?? false;
        }

        if (redirected)
        {
            // Focus is already where the content wants it, but the SCOPE still has to be claimed:
            // it is the only thing confining Tab to this popup, and the only thing that restores
            // the displaced focus on close. Skipping it let Tab tunnel back into the page and left
            // focus on a torn-down popup after a click-away close. The restore target is the focus
            // from BEFORE the dispatch — by now the content has already overwritten it.
            if (_isOpen && router is not null)
            {
                router.PushFocusScopeForPlacedFocus(this, focusBefore);
                _focusScopeRouter = router;
            }
        }
        else
        {
            FocusChild(hit);
        }

        Invalidate();
    }

    internal void PressAndFocusChildForTest(Control hit, int localX, int localY) => PressAndFocusChild(hit, localX, localY);

    /// <summary>
    /// Move keyboard focus to <paramref name="control"/> within the popup, or clear it with
    /// <c>null</c> (on close). Only a <see cref="Control.Focusable"/> hit takes focus — a
    /// non-focusable click leaves the current focus intact — and focus is never focus-visible,
    /// because this path is only ever reached from a click.
    /// <para>
    /// Focus is handed to the owner window's <see cref="InputRouter"/> rather than tracked here.
    /// The popup is WS_EX_NOACTIVATE, so its keystrokes are delivered to the MAIN window, and every
    /// consumer there resolves its target from <c>InputRouter.FocusedControl</c>: the WM_KEYDOWN /
    /// WM_CHAR / WM_KEYUP dispatch, the Alt+Down forward, the Apps-key context menu, and the
    /// native-EDIT divert in <c>Window.HandleMessage</c>. A focused child recorded only in this
    /// class was therefore invisible to all of them, and keys went to whatever the main window had
    /// focused — which is why Ctrl+C did nothing in a popover-hosted <c>CodeDisplay</c> while the
    /// same editor copied normally when embedded in a window.
    /// </para>
    /// <para>
    /// The scope push is what buys restore-on-close and Tab containment from the machinery
    /// ModalDialog and Drawer already use, instead of a second bespoke copy here: it captures the
    /// displaced focus, and <see cref="LogicalClose"/>'s <c>FocusChild(null)</c> pops it back.
    /// </para>
    /// </summary>
    private void FocusChild(Control? control)
    {
        if (control is { Focusable: false })
            return;

        if (control is null)
        {
            // Pop through the SAME router the push went to rather than re-resolving one. A
            // re-resolve can come back null (a detached Target) and fall through to the local
            // branch below, stranding the scope on a router with nothing left to pop it.
            var pushedOn = _focusScopeRouter;
            _focusScopeRouter = null;
            if (pushedOn is not null)
            {
                pushedOn.PopFocusScope(this);
                _focusedChild = null;
                return;
            }
        }
        else
        {
            // A closed popover never owns focus. Content can close this popover from inside its own
            // OnMouseDown — Calendar commits a clicked day there, which is how a mouse-picked date
            // closes a DatePicker — and the WM_LBUTTONDOWN handler calls FocusChild AFTER that
            // returns. Without this guard the click pushes a focus scope for a popover already torn
            // down, and nothing is left to pop it: Tab stays trapped in the dead popup's content.
            // LogicalClose clears _isOpen before its own FocusChild(null), so the guard is
            // deliberately only on the focus-taking path.
            //
            // NOT redundant with PressAndFocusChild's redirect check, which was measured: that close
            // moves no focus at all (nothing had been pushed yet, and DatePicker's own Closed handler
            // finds focus already on its field), so the redirect flag stays false and the click would
            // still land here. Removing either guard fails a test; they cover different cases.
            if (!_isOpen)
                return;

            if ((_overlayOwnerWindow ?? ResolveOwnerWindow())?.InputRouter is { } router)
            {
                // PushFocusScope is idempotent per scope and only focuses on the FIRST push, so the
                // explicit focus is what moves focus between children of an already-open popover.
                // It also performs the same-control reconcile this used to do by hand.
                router.PushFocusScope(this, control);
                router.FocusByPress(control);
                _focusScopeRouter = router;
                _focusedChild = control;
                return;
            }
        }

        // No owner window yet (a popover built but not opened, and the HWND-free test seams): keep
        // the local bookkeeping so IsFocused / OnGotFocus still reconcile. Unreachable once open —
        // Open() borrows the trigger's window before any click can land.
        if (ReferenceEquals(_focusedChild, control))
        {
            // Mirrors InputRouter.SetFocus's same-control reconcile: popover focus is always
            // mouse-driven, so a refocus of the same child clears any stale keyboard ring.
            if (control is not null)
                control.IsFocusVisible = false;
            return;
        }

        if (_focusedChild is not null)
        {
            _focusedChild.IsFocused = false;
            _focusedChild.IsFocusVisible = false;
            _focusedChild.OnLostFocus();
        }

        _focusedChild = control;

        if (control is not null)
        {
            control.IsFocused = true;
            control.IsFocusVisible = false; // mouse focus — no focus ring, matching InputRouter
            control.OnGotFocus();
        }
    }

    /// <summary>
    /// Move keyboard focus into the open popover: to <paramref name="control"/>, a focusable control of
    /// its <see cref="Content"/>, or, with null, to the popover itself, from where Tab goes to its first
    /// stop. Tab then stays inside, as after a click in it, and closing the popover gives the focus back
    /// to the control that had it. Does nothing while the popover is closed or
    /// <paramref name="control"/> takes no focus.
    /// </summary>
    public void FocusContent(Control? control = null, bool focusVisible = false)
    {
        if (!_isOpen || control is { Focusable: false })
            return;
        if ((_overlayOwnerWindow ?? ResolveOwnerWindow())?.InputRouter is not { } router)
            return;
        var target = control ?? this;
        router.PushFocusScope(this, target);
        router.SetFocus(target, focusVisible);
        _focusScopeRouter = router;
        _focusedChild = control;
    }

    internal void FocusChildForTest(Control? control) => FocusChild(control);

    internal Control? FocusedChildForTest => _focusedChild;

    /// <summary>Mark <paramref name="child"/> as the hovered child, as a WM_MOUSEMOVE into it would.</summary>
    internal void SetHoveredChildForTest(Control child)
    {
        _hoveredChild = child;
        child.IsHovered = true;
    }

    internal Control? HoveredChildForTest => _hoveredChild;

    internal void LogicalCloseForTest() => LogicalClose();

    /// <summary>Drive the window + D2D teardown directly (the real path runs behind the leave animation
    /// and a live HWND, neither of which unit tests have).</summary>
    internal void TeardownForTest() => Teardown();

    /// <summary>Simulate the pointer entering the popup's bounds (real WM_MOUSEMOVE routing needs a
    /// live HWND, which unit tests must not create — see <see cref="MarkOpenForTest"/>). Drives the
    /// same <see cref="UpdatePopupPointerTracking"/> path the real message handler uses, so the
    /// tracking flags latch exactly as they would under real mouse traffic.</summary>
    internal void PopupPointerEnterForTest() => UpdatePopupPointerTracking(true);

    /// <summary>Counterpart to <see cref="PopupPointerEnterForTest"/>.</summary>
    internal void PopupPointerExitForTest() => UpdatePopupPointerTracking(false);

    internal bool PopupPointerInsideForTest => _pointerInsidePopup;

    internal bool TrackingPopupMouseLeaveForTest => _trackingPopupMouseLeave;

    /// <summary>Number of times <c>WM_SIZE</c> asked the popup's render target to follow the window.</summary>
    internal int RenderTargetResizesForTest => _d2dResizer.Count;

    /// <summary>Physical pixel extent of the most recent such request.</summary>
    internal (int Width, int Height) LastRenderTargetResizeForTest => _d2dResizer.Last;

    // Route the mouse wheel to a scrollable control under the cursor inside the popup (e.g. a
    // CodeDisplay or ListBox). Without this, a popup HWND only scrolls via its scrollbar.
    private void RouteMouseWheel(uint msg, IntPtr wParam, IntPtr lParam)
    {
        // A menu opened over this popover holds the mouse capture and is modal for the wheel, but the wheel can still
        // arrive here: from Windows with the pointer over the popover, or from a focused EDIT inside it, which sends its
        // wheel to this window. Hand it to the menu instead of scrolling the content behind it.
        if ((_overlayOwnerWindow ?? ResolveOwnerWindow())?.InputRouter?.TopmostOverlay is MenuPopup menu)
        {
            menu.RouteWheel(
                HighWord(wParam),
                msg == NativeConstants.WM_MOUSEHWHEEL || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0,
                LowWord(lParam),
                HighWord(lParam)
            );
            return;
        }
        // WM_MOUSEWHEEL/HWHEEL carry SCREEN coordinates in lParam — convert to popup-client space.
        var pt = new POINT { X = LowWord(lParam), Y = HighWord(lParam) };
        NativeMethods.ScreenToClient(Handle, ref pt);
        int delta = HighWord(wParam);
        bool horizontal = msg == NativeConstants.WM_MOUSEHWHEEL || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0;

        Control? current = HitTestEngine.HitTest(this, DpiUtil.ToLogical(pt.X, _dpiScale), DpiUtil.ToLogical(pt.Y, _dpiScale));
        while (current is not null)
        {
            if (current is IScrollable scrollable && scrollable.HandleScroll(delta, horizontal))
                return;
            current = current.Parent;
        }
    }

    /// <summary>Test seam — the wheel as this popup window receives it.</summary>
    internal void RouteMouseWheelForTest(uint msg, nint wParam, IntPtr lParam) => RouteMouseWheel(msg, wParam, lParam);

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));

    private static (int X, int Y) ToLocal(Control control, int windowX, int windowY)
    {
        int x = windowX,
            y = windowY;
        var current = control;
        while (current is not null && current is not Popover)
        {
            x -= current.X;
            y -= current.Y;
            current = current.Parent;
        }
        return (x, y);
    }

    // ── Target click handler ──

    private void OnTargetClick()
    {
        if (_suppressNextToggle)
        {
            _suppressNextToggle = false;
            return;
        }
        Toggle();
    }

    // ── Scroll-aware repositioning ──

    private void SubscribeToAncestorScroll()
    {
        if (_target is null)
            return;
        _scrollViewers ??= [];
        Control? c = _target.Parent;
        while (c is not null)
        {
            if (c is ScrollViewer sv)
            {
                sv.ScrollChanged += OnAncestorScrolled;
                _scrollViewers.Add(sv);
            }
            c = c.Parent;
        }
    }

    private void UnsubscribeFromAncestorScroll()
    {
        if (_scrollViewers is null)
            return;
        foreach (var sv in _scrollViewers)
            sv.ScrollChanged -= OnAncestorScrolled;
        _scrollViewers.Clear();
    }

    private void OnAncestorScrolled()
    {
        if (!_isOpen || _target is null || Handle == IntPtr.Zero)
            return;

        var triggerRect = GetTriggerScreenRect();

        // Close if trigger scrolled out of any ancestor ScrollViewer's viewport
        if (_scrollViewers is not null)
        {
            foreach (var sv in _scrollViewers)
            {
                var svRect = GetControlScreenRect(sv);
                bool overlaps =
                    triggerRect.Bottom > svRect.Top
                    && triggerRect.Top < svRect.Bottom
                    && triggerRect.Right > svRect.Left
                    && triggerRect.Left < svRect.Right;
                if (!overlaps)
                {
                    Close();
                    return;
                }
            }
        }

        RepositionPopup();
    }

    /// <summary>
    /// Re-run the positioner against the current <see cref="GetTriggerScreenRect"/> and move the open popup
    /// window there (no resize, no activation). Used to keep an open popup tracking a moving anchor — the
    /// trigger scrolling, or a <see cref="Tooltip"/> following the cursor.
    /// </summary>
    private protected void RepositionPopup()
    {
        if (!_isOpen || Handle == IntPtr.Zero)
            return;
        var triggerRect = GetTriggerScreenRect();
        var pos = PopoverPositioner.Calculate(
            triggerRect,
            DpiUtil.ToPhysical(_popupWidth, _dpiScale),
            DpiUtil.ToPhysical(_popupHeight, _dpiScale),
            Placement,
            DpiUtil.ToPhysical(Offset, _dpiScale),
            false
        );
        NativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            pos.X,
            pos.Y,
            0,
            0,
            NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_NOZORDER
        );
    }

    private static RECT GetControlScreenRect(Control control)
    {
        var (hostHandle, ax, ay, sx, sy) = FindHwndAncestor(control);
        if (hostHandle == IntPtr.Zero)
            return new RECT
            {
                Left = control.X,
                Top = control.Y,
                Right = control.X + control.Width,
                Bottom = control.Y + control.Height,
            };

        float hs = DpiUtil.ScaleFor(hostHandle);
        var pt = new POINT { X = DpiUtil.ToPhysical(ax, hs), Y = DpiUtil.ToPhysical(ay, hs) };
        NativeMethods.ClientToScreen(hostHandle, ref pt);
        return new RECT
        {
            Left = pt.X,
            Top = pt.Y,
            Right = pt.X + DpiUtil.ToPhysical(control.Width * sx, hs),
            Bottom = pt.Y + DpiUtil.ToPhysical(control.Height * sy, hs),
        };
    }

    // ── Cleanup ──

    protected override void OnDisposing()
    {
        // Synchronous teardown on dispose — never defer to the leave animation.
        if (_isOpen)
            LogicalClose();
        if (_leaving || Handle != IntPtr.Zero || _d2dManager is not null)
            Teardown();
        Target = null;
        base.OnDisposing();
    }

    public override Size MeasureOverride(Size available)
    {
        var (w, h) = MeasurePopupContent();
        return new Size(w, h);
    }
}
