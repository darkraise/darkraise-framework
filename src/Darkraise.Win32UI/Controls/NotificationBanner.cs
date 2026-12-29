namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Screen-scoped, auto-dismissing notification — a top-level popup at the screen's bottom-right corner
/// (global scope, outside any single window). Hosts the shared <see cref="NotificationCard"/> so it
/// supports rich content. For a notification confined to a single window, use <see cref="Toast"/>.
/// </summary>
public class NotificationBanner : ContainerControl, IScaleVolatileSurface
{
    private static readonly List<NotificationBanner> _active = [];
    private static readonly Lock _activeGate = new();

    // feedback.md:205 floating-notification placement: inset SpacingLg from the edges,
    // stacked notifications SpacingSm apart (the screen-scoped banner mirrors Toast).
    private static int ScreenPadding => ThemeManager.Current.SpacingLg;
    private static int Gap => ThemeManager.Current.SpacingSm;
    private static readonly IntPtr DismissTimerId = 1;
    private static readonly IntPtr AnimTimerId = 2;
    private const float SlideDistance = 48f;

    private readonly NotificationCard _card = new();
    private TimeSpan _duration = TimeSpan.FromSeconds(4);
    private NotificationPosition _position = DefaultPosition;

    /// <summary>
    /// The screen corner every new banner uses when its <c>Show(..., position)</c> argument is omitted. Set
    /// once at app startup (e.g. <c>NotificationBanner.DefaultPosition = NotificationPosition.TopRight;</c>);
    /// a per-message <c>position</c> still overrides it.
    /// </summary>
    public static NotificationPosition DefaultPosition { get; set; } = NotificationPosition.BottomRight;

    private D2DRenderTargetManager? _d2dManager;
    private Direct2DDrawingContext? _d2dContext;
    private readonly PopupRenderTargetResizer _d2dResizer;

    /// <summary>Enter duration — a screen-corner banner is an inserted notification row (§7 Unfold),
    /// not toast-kin, so it takes the popover/menu tempo rather than the dialog/toast tempo.</summary>
    private static float OpenMs => ThemeTokens.MotionOpenMs;

    /// <summary>Exit duration — the §7 60% rule against <see cref="OpenMs"/>.</summary>
    private static float CloseMs => ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor;

    internal static float OpenMsForTest => OpenMs;

    internal static float CloseMsForTest => CloseMs;

    /// <summary>Number of times <c>WM_SIZE</c> asked the popup's render target to follow the window.</summary>
    internal int RenderTargetResizesForTest => _d2dResizer.Count;

    /// <summary>Physical pixel extent of the most recent such request.</summary>
    internal (int Width, int Height) LastRenderTargetResizeForTest => _d2dResizer.Last;

    private float _animProgress;
    private bool _animRunning;
    private bool _leaving;
    private bool _trackingMouse;
    private Control? _hoveredChild;
    private Control? _pressedChild;
    private long _lastAnimTick;
    private int _targetX;
    private int _targetY;

    // The banner has no owner window; it lands on the primary monitor's work area (see
    // ScreenArea), so its own HWND's DPI — known once the handle exists — scales the logically
    // measured card size and screen placement to physical pixels.
    private float _dpiScale = 1f;

    private NotificationBanner()
    {
        UsesBoxModel = true;
        _d2dResizer = new PopupRenderTargetResizer(ResizeRenderTarget);
        // The popup is sized exactly to the card, so a card-painted edge border would be clipped; the
        // banner draws the real border on the window frame via DWM (see ShowPopup) instead.
        _card.SuppressBorder = true;
        _card.CloseRequested += BeginLeave;
    }

    private void ResizeRenderTarget(uint width, uint height) => _d2dManager?.ResizeAndRebind(ref _d2dContext, width, height);

    /// <summary>
    /// Bare instance for tests — skips <see cref="ShowPopup"/> (real popup HWND creation, unsafe under
    /// this suite's parallel execution) entirely. Handle stays <see cref="IntPtr.Zero"/>.
    /// </summary>
    internal static NotificationBanner NewForTest() => new();

    /// <summary>Puts a <see cref="NewForTest"/> banner in the live registry, as a shown one is, without a window.</summary>
    internal void RegisterForTest()
    {
        lock (_activeGate)
            _active.Add(this);
    }

    public NotificationCard Card => _card;

    /// <summary>How long the banner stays before auto-dismissing. A non-positive value (e.g.
    /// <see cref="TimeSpan.Zero"/>) means "persist until dismissed" — it stays until the close button
    /// or <see cref="Dismiss"/> is used. Defaults to 4 seconds.</summary>
    public TimeSpan Duration
    {
        get => _duration;
        set => _duration = value;
    }

    /// <summary>Which corner of the screen this banner anchors to and stacks from.</summary>
    public NotificationPosition Position
    {
        get => _position;
        set => _position = value;
    }

    // ── Show API (screen-scoped) ──

    public static NotificationBanner Show(
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false,
        NotificationPosition? position = null
    ) =>
        ShowCore(
            c =>
            {
                c.Variant = variant;
                c.Message = message;
                c.ShowClose = showClose;
                c.VariantBorder = variantBorder;
            },
            duration,
            position
        );

    public static NotificationBanner Show(
        string title,
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false,
        NotificationPosition? position = null
    ) =>
        ShowCore(
            c =>
            {
                c.Variant = variant;
                c.Title = title;
                c.Message = message;
                c.ShowClose = showClose;
                c.VariantBorder = variantBorder;
            },
            duration,
            position
        );

    /// <summary>
    /// Show a screen notification with arbitrary rich content. Note: the banner is a free-standing popup
    /// with no owner window, so animated children (spinners, toggles) inside <paramref name="content"/>
    /// won't tick — use static rich content (text, icons, buttons), or a window-scoped <see cref="Toast"/>.
    /// </summary>
    public static NotificationBanner Show(
        Control content,
        SemanticVariant variant = SemanticVariant.Default,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false,
        NotificationPosition? position = null
    ) =>
        ShowCore(
            c =>
            {
                c.Variant = variant;
                c.Content = content;
                c.ShowClose = showClose;
                c.VariantBorder = variantBorder;
            },
            duration,
            position
        );

    private static NotificationBanner ShowCore(
        Action<NotificationCard> configure,
        TimeSpan? duration,
        NotificationPosition? position
    )
    {
        var banner = new NotificationBanner
        {
            _duration = duration ?? TimeSpan.FromSeconds(4),
            _position = position ?? DefaultPosition,
        };
        configure(banner._card);
        // A persistent banner (no auto-dismiss) must stay closable — force the close button on
        // regardless of the caller's showClose, so it can never become a stuck, un-dismissable popup.
        banner._card.ApplyPersistenceGuard(banner._duration);
        // Size to the card (variable height for rich content) BEFORE positioning, so the
        // screen-corner x/y are computed from the real width.
        banner.Width = banner._card.Width;
        banner.Height = banner._card.Measure(new Size(banner._card.Width, int.MaxValue)).Height;
        lock (_activeGate)
            _active.Add(banner);
        try
        {
            banner.ShowPopup();
        }
        catch
        {
            // A banner whose window was never made is not on screen: it leaves the registry, or the scale walk
            // and the stacking keep it for the life of the process.
            lock (_activeGate)
                _active.Remove(banner);
            throw;
        }
        return banner;
    }

    public void Dismiss() => BeginLeave();

    protected override string GetWindowClassName() => "DarkraiseNotification";

    protected override uint GetWindowStyle() => NativeConstants.WS_POPUP | NativeConstants.WS_CLIPSIBLINGS;

    // WS_EX_LAYERED: the fade has to be whole-window alpha. The panel fill is the rt.Clear in
    // HandlePaint and the border/corners are DWM window attributes, so an in-target opacity layer
    // could only fade the CARD — the panel arrived opaque and the content faded in inside it. Same
    // conversion the Pop family had; the slide already moves the real window, so it needs no change.
    protected override uint GetWindowExStyle() =>
        NativeConstants.WS_EX_TOPMOST
        | NativeConstants.WS_EX_TOOLWINDOW
        | NativeConstants.WS_EX_NOACTIVATE
        | NativeConstants.WS_EX_LAYERED;

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = false };

    // ── Painting ──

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

            var bgColor = D2D1_COLOR_F.FromColor(Tokens.SurfaceRaised);
            unsafe
            {
                rt.Clear((IntPtr)(&bgColor));
            }

            _d2dContext.BeginFrame();

            // Nothing fades inside the render target — the whole window does (see GetWindowExStyle).
            using (OffscreenRenderScope.Suspend())
                VisualTreeRenderer.Render(this, _d2dContext, w, h);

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

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        // While leaving (close animation), the banner is non-interactive — only paint + the timer run.
        if (
            _leaving
            && msg
                is NativeConstants.WM_MOUSEMOVE
                    or NativeConstants.WM_LBUTTONDOWN
                    or NativeConstants.WM_LBUTTONUP
                    or NativeConstants.WM_MOUSELEAVE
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
                // Fires on every banner shown above 96 DPI, not just on a later resize: ShowPopup
                // creates the HWND at the card's LOGICAL size (no handle exists yet to read a monitor
                // DPI from), builds the render target against that client rect, and only afterwards
                // sizes the window to physical pixels. Direct2D presents a surface that disagrees with
                // its window scaled, so on a 150% display the banner would otherwise draw its full
                // extent into a two-thirds-size surface and stretch the result.
                _d2dResizer.OnWmSize(lParam);
                break;

            case NativeConstants.WM_ERASEBKGND:
                return (IntPtr)1;

            case NativeConstants.WM_MOUSEMOVE:
            {
                // The popup has no InputRouter, so route mouse input to the deepest hit control
                // ourselves (mirrors Popover) — this is what makes rich content interactive (hover +
                // correct cursor) and the card's own close button respond.
                int mx = DpiUtil.ToLogical(LowWord(lParam), _dpiScale),
                    my = DpiUtil.ToLogical(HighWord(lParam), _dpiScale);
                if (!_trackingMouse)
                {
                    var tme = new TRACKMOUSEEVENT
                    {
                        cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<TRACKMOUSEEVENT>(),
                        dwFlags = NativeConstants.TME_LEAVE,
                        hwndTrack = Handle,
                    };
                    NativeMethods.TrackMouseEvent(ref tme);
                    _trackingMouse = true;
                }
                if (_pressedChild is not null)
                {
                    var (lx, ly) = ToLocal(_pressedChild, mx, my);
                    _pressedChild.OnMouseMove(lx, ly);
                }
                else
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
                int cursorId = CursorIdFor(_hoveredChild?.HoverCursor);
                NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)cursorId));
                NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
                return IntPtr.Zero;
            }

            case NativeConstants.WM_LBUTTONDOWN:
            {
                int mx = DpiUtil.ToLogical(LowWord(lParam), _dpiScale),
                    my = DpiUtil.ToLogical(HighWord(lParam), _dpiScale);
                var hit = HitTestEngine.HitTest(this, mx, my);
                if (hit is not null)
                {
                    _pressedChild = hit;
                    hit.IsPressed = true;
                    var (lx, ly) = ToLocal(hit, mx, my);
                    hit.OnMouseDown(MouseButton.Left, lx, ly);
                    NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
                }
                return IntPtr.Zero;
            }

            case NativeConstants.WM_LBUTTONUP:
            {
                var target = _pressedChild;
                if (target is not null)
                {
                    bool wasPressed = target.IsPressed;
                    target.IsPressed = false;
                    var (lx, ly) = ToLocal(
                        target,
                        DpiUtil.ToLogical(LowWord(lParam), _dpiScale),
                        DpiUtil.ToLogical(HighWord(lParam), _dpiScale)
                    );
                    target.OnMouseUp(MouseButton.Left, lx, ly);
                    if (wasPressed)
                        target.OnClick();
                    _pressedChild = null;
                    NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
                }
                return IntPtr.Zero;
            }

            case NativeConstants.WM_MOUSELEAVE:
                _trackingMouse = false;
                if (_hoveredChild is not null)
                {
                    _hoveredChild.IsHovered = false;
                    _hoveredChild.OnMouseLeave();
                    _hoveredChild = null;
                }
                return IntPtr.Zero;

            case NativeConstants.WM_TIMER when wParam == DismissTimerId:
                NativeMethods.KillTimer(Handle, DismissTimerId);
                BeginLeave();
                return IntPtr.Zero;

            case NativeConstants.WM_TIMER when wParam == AnimTimerId:
                AdvanceAnim();
                return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    // ── Theme change ──

    /// <summary>
    /// The banner is a free-standing popup that renders the card as a retained visual-node subtree,
    /// so the base <see cref="Control.OnThemeChanged"/> (subscribed per-HWND in <c>CreateHandleCore</c>)
    /// only refreshes the popup shell — the card's visual nodes never self-subscribed to
    /// <see cref="ThemeManager.TokensChanged"/> and the DWM frame attributes were pushed once in
    /// <see cref="ShowPopup"/>. Drive both here (mirrors <see cref="Popover"/>) so a visible banner
    /// follows theme changes immediately.
    /// </summary>
    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        if (Handle == IntPtr.Zero)
            return;

        _d2dContext?.ClearBrushCache();

        RefreshThemeTree(_card);

        int cornerPref = CornerPrefForCard(_card, Tokens);
        DwmSafe.SetWindowAttribute(Handle, NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        var border = ResolveBorderColor(_card, Tokens);
        uint borderColor = (uint)(border.R | (border.G << 8) | (border.B << 16));
        DwmSafe.SetWindowAttribute(Handle, NativeConstants.DWMWA_BORDER_COLOR, ref borderColor, sizeof(uint));

        NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
    }

    // Slide in from the left for left-anchored corners, from the right otherwise.
    private int SlideDirection => NotificationLayout.IsLeft(_position) ? -1 : 1;

    private void ShowPopup()
    {
        // Width/Height were measured in ShowCore.
        CreateHandle(IntPtr.Zero);
        // The monitor's DPI is only known once the window exists; position every banner
        // (including this one) with the physical size before the first placement below.
        _dpiScale = DpiUtil.ScaleFor(Handle);
        PositionBanners();

        // Host the card as a visual-node child rendered into our D2D target (Popover pattern):
        // set IsVisualNode BEFORE Add so Add does NOT spawn a child HWND.
        _card.IsVisualNode = true;
        Add(_card);
        _card.ArrangeOverride(new Rectangle(0, 0, Width, Height));

        // The popup is sized exactly to the card, so its outer visible corner is the DWM window
        // corner — not the card's themed box corner. DWM only offers three discrete corner preferences,
        // so map the card's effective radius (a universal CornerRadius override if set, else the theme
        // RadiusLg) onto the closest one (notably 0 → square), tracking the radius as far as DWM allows.
        int cornerPref = CornerPrefForCard(_card, Tokens);
        DwmSafe.SetWindowAttribute(Handle, NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        // The real panel border: the OS draws it on the popup's window frame (the card suppresses its own,
        // which this exact-fit popup would clip). Colour honours a universal BorderColor override first,
        // else the variant accent (VariantBorder) or the neutral theme border — mirroring the in-tree
        // Toast's box-model border. NOTE: DWM draws a fixed ~1px frame, so a BorderThickness override can't
        // be honoured here (it is on the box-model Toast).
        var border = ResolveBorderColor(_card, Tokens);
        uint borderColor = (uint)(border.R | (border.G << 8) | (border.B << 16));
        DwmSafe.SetWindowAttribute(Handle, NativeConstants.DWMWA_BORDER_COLOR, ref borderColor, sizeof(uint));

        _d2dManager = new D2DRenderTargetManager(Handle, () => _dpiScale);
        _d2dManager.Create();
        _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext, _d2dManager);

        // Slide in from the anchored horizontal edge: start one slide-distance past target, ease back.
        NativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            _targetX + SlideDirection * DpiUtil.ToPhysical((int)SlideDistance, _dpiScale),
            _targetY,
            DpiUtil.ToPhysical(Width, _dpiScale),
            DpiUtil.ToPhysical(Height, _dpiScale),
            NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
        );
        // Seed the layered alpha BEFORE showing, or the first composited frame is an opaque panel.
        ApplyWindowAlpha(0f);

        // SW_SHOWNOACTIVATE (not SW_SHOWNORMAL) so showing the banner never steals focus/activation
        // from the main window — WS_EX_NOACTIVATE alone doesn't stop SW_SHOWNORMAL from activating.
        // A driven process that shows nothing keeps the banner hidden; it runs its timers and events all the same.
        if (!Window.DrivenPopupsOffScreen)
            NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNOACTIVATE);

        _animProgress = 0f;
        _leaving = false;
        StartAnim();
        // A non-positive Duration means "persist until dismissed" (manual close / Dismiss()); only arm
        // the auto-dismiss timer for a positive duration (a 0ms SetTimer would fire on the next tick).
        if (_duration > TimeSpan.Zero)
            NativeMethods.SetTimer(Handle, DismissTimerId, (uint)_duration.TotalMilliseconds, IntPtr.Zero);
    }

    private void BeginLeave()
    {
        if (_leaving)
            return;
        // Clear interactive state before teardown — the leave guard swallows the matching mouse-up,
        // so reset pressed/hover here (mirrors Popover.LogicalClose) rather than leaving it dangling.
        if (_pressedChild is not null)
        {
            _pressedChild.IsPressed = false;
            _pressedChild = null;
        }
        if (_hoveredChild is not null)
        {
            _hoveredChild.IsHovered = false;
            _hoveredChild = null;
        }
        if (Handle == IntPtr.Zero || _d2dManager is null)
        {
            DismissNow();
            return;
        }
        if (Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, DismissTimerId);
        _leaving = true;
        StartAnim();
    }

    private void DismissNow()
    {
        StopAnim();
        if (Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, DismissTimerId);

        _d2dContext?.Dispose();
        _d2dContext = null;
        _d2dManager?.Dispose();
        _d2dManager = null;
        _d2dResizer.Reset();

        lock (_activeGate)
            _active.Remove(this);
        // Dispose the banner (and, via OnDisposing, the hosted card + rich content subtree) so a
        // frequently-created notification doesn't leak its controls; also tears down the popup HWND.
        Dispose();
        PositionBanners();
    }

    protected override void OnDisposing()
    {
        foreach (var c in Children.ToArray())
            Remove(c); // dispose the hosted NotificationCard and any rich content it holds
        base.OnDisposing();
    }

    private void StartAnim()
    {
        if (Handle == IntPtr.Zero)
            return;
        _lastAnimTick = 0;
        if (!_animRunning)
        {
            NativeMethods.SetTimer(Handle, AnimTimerId, (uint)OverlayMotion.FrameIntervalMs, IntPtr.Zero);
            _animRunning = true;
        }
    }

    private void StopAnim()
    {
        if (_animRunning && Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, AnimTimerId);
        _animRunning = false;
    }

    /// <summary>
    /// Sets the whole-window alpha driving the enter/leave fade. Under LWA_ALPHA a fully transparent
    /// window passes mouse input through, but every PARTIAL alpha still hit-tests — so the
    /// <c>_leaving</c> guard stays load-bearing through the fade.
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
        float dt = _lastAnimTick == 0 ? OverlayMotion.FrameIntervalMs : MathF.Min(now - _lastAnimTick, 100f);
        _lastAnimTick = now;

        float target = _leaving ? 0f : 1f;
        float step = dt / (_leaving ? CloseMs : OpenMs);
        if (_animProgress < target)
            _animProgress = MathF.Min(target, _animProgress + step);
        else if (_animProgress > target)
            _animProgress = MathF.Max(target, _animProgress - step);

        float e = OverlayMotion.Ease(_animProgress, !_leaving);
        int x = _targetX + SlideDirection * DpiUtil.ToPhysical((int)((1f - e) * SlideDistance), _dpiScale);
        if (Handle != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                Handle,
                IntPtr.Zero,
                x,
                _targetY,
                0,
                0,
                NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
            );
            ApplyWindowAlpha(OverlayMotion.Opacity(_animProgress, !_leaving));
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
        }

        if (_animProgress == target)
        {
            StopAnim();
            if (_leaving)
                DismissNow();
        }
    }

    /// <summary>
    /// Where one banner's window goes, in physical pixels relative to the work area's top-left. Pure,
    /// so the corner arithmetic can be checked without a monitor.
    /// </summary>
    private static (int X, int Y) Place(
        NotificationPosition position,
        int workWidth,
        int workHeight,
        int bannerWidth,
        int bannerHeight,
        float scale,
        int offset
    )
    {
        int pad = DpiUtil.ToPhysical(ScreenPadding, scale);
        return NotificationLayout.Place(
            position,
            workWidth,
            workHeight,
            DpiUtil.ToPhysical(bannerWidth, scale),
            DpiUtil.ToPhysical(bannerHeight, scale),
            pad,
            offset < 0 ? pad : offset
        );
    }

    private static void PositionBanners()
    {
        // rcWork is already physical screen pixels (see ScreenArea) — fed straight into Place as
        // the container bounds, never through DpiUtil.ToPhysical (that only applies to the banner's
        // own logical sizes below), and offset back to absolute screen coordinates afterwards.
        var work = ScreenArea.GetWorkArea();
        // Stack each corner independently from its own work-area edge.
        var offsets = new Dictionary<NotificationPosition, int>();

        foreach (var banner in ActiveSnapshot())
        {
            var pos = banner._position;
            float s = banner._dpiScale;
            int pad = DpiUtil.ToPhysical(ScreenPadding, s);
            int off = offsets.TryGetValue(pos, out var o) ? o : pad;
            var (relX, relY) = Place(pos, work.Width, work.Height, banner.Width, banner.Height, s, off);
            int x = work.Left + relX;
            int y = work.Top + relY;
            banner._targetX = x;
            banner._targetY = y;
            offsets[pos] = off + DpiUtil.ToPhysical(banner.Height + Gap, s);

            if (banner.Handle != IntPtr.Zero)
            {
                if (!banner._animRunning)
                    NativeMethods.SetWindowPos(
                        banner.Handle,
                        IntPtr.Zero,
                        x,
                        y,
                        0,
                        0,
                        NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
                    );
            }
            else
            {
                banner.X = x;
                banner.Y = y;
            }
        }
    }

    /// <summary>
    /// Forwards to <see cref="Window.MapCursorId"/> so the banner reads the same cursor mapping as
    /// every other host instead of keeping its own copy that can silently fall behind.
    /// </summary>
    internal static int CursorIdFor(CursorType? cursor) => Window.MapCursorId(cursor ?? CursorType.Arrow);

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));

    // Convert popup-client coordinates to a hosted control's local space.
    private (int X, int Y) ToLocal(Control control, int clientX, int clientY)
    {
        int x = clientX,
            y = clientY;
        for (Control? c = control; c is not null && c != this; c = c.Parent)
        {
            x -= c.X;
            y -= c.Y;
        }
        return (x, y);
    }

    private static NotificationBanner[] ActiveSnapshot()
    {
        lock (_activeGate)
            return [.. _active];
    }

    internal static int ActiveCountForTest
    {
        get
        {
            lock (_activeGate)
                return _active.Count;
        }
    }

    /// <summary>Every banner currently on screen — what a UI-scale change walks.</summary>
    internal static IReadOnlyList<IScaleVolatileSurface> LiveBanners => ActiveSnapshot();

    /// <summary>
    /// The UI scale moved. A banner is persistent, so it re-measures its card, resizes its window and
    /// re-places itself rather than closing. The size is issued here because every other placement
    /// path passes SWP_NOSIZE.
    /// </summary>
    void IScaleVolatileSurface.RefreshScale()
    {
        if (Handle != IntPtr.Zero)
            _dpiScale = DpiUtil.ScaleFor(Handle);

        int width = _card.Width;
        int height = _card.Measure(new Size(width, int.MaxValue)).Height;
        SetLogicalSizeWithoutBoundsUpdate(width, height);

        if (Handle != IntPtr.Zero)
        {
            _d2dManager?.ApplyScale();
            NativeMethods.SetWindowPos(
                Handle,
                IntPtr.Zero,
                0,
                0,
                DpiUtil.ToPhysical(width, _dpiScale),
                DpiUtil.ToPhysical(height, _dpiScale),
                NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
            );
        }

        _card.ArrangeOverride(new Rectangle(0, 0, width, height));
        // Re-stack every corner: this banner's new height moves the ones below it too. A banner
        // mid-slide needs no special case — AdvanceAnim re-reads the target every frame.
        PositionBanners();
        if (Handle != IntPtr.Zero)
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
    }

    /// <summary>Test seam — the placement arithmetic on its own, with no window and no work area.</summary>
    internal static (int X, int Y) PlaceForTest(
        NotificationPosition position,
        int workWidth,
        int workHeight,
        int bannerWidth,
        int bannerHeight,
        float scale
    ) => Place(position, workWidth, workHeight, bannerWidth, bannerHeight, scale, offset: -1);

    /// <summary>Test seam — sets a logical size the way <c>RefreshScale</c> does, without moving the window.</summary>
    internal void SetLogicalSizeForTest(int width, int height) => SetLogicalSizeWithoutBoundsUpdate(width, height);

    /// <summary>
    /// Closest DWM window-corner preference for an effective <c>RadiusLg</c> value: a square
    /// (Sharp) radius gets <c>DONOTROUND</c>, a small (Subtle) radius gets the small system rounding,
    /// and anything larger (Rounded / Pill) gets the full system rounding. DWM exposes no arbitrary
    /// corner radius, so this is the coarse 3-step mapping the popup window can honour.
    /// </summary>
    internal static int CornerPrefForRadius(int radiusLg) =>
        radiusLg <= 0 ? NativeConstants.DWMWCP_DONOTROUND
        : radiusLg <= 6 ? NativeConstants.DWMWCP_ROUNDSMALL
        : NativeConstants.DWMWCP_ROUND;

    /// <summary>
    /// The DWM corner preference for a banner's card: a universal <see cref="Control.CornerRadius"/>
    /// override if set, otherwise the theme <c>RadiusLg</c>, mapped via <see cref="CornerPrefForRadius"/>.
    /// </summary>
    internal static int CornerPrefForCard(NotificationCard card, ThemeTokens tokens) =>
        CornerPrefForRadius(card.CornerRadius ?? tokens.RadiusLg);

    /// <summary>
    /// The popup's DWM window-border colour — the banner's real panel edge (the hosted card suppresses
    /// its own box-model border, which this exact-fit popup would clip). The variant accent when
    /// <see cref="NotificationCard.VariantBorder"/> is set, otherwise the neutral theme border.
    /// </summary>
    internal static Color ResolveBorderColor(SemanticVariant variant, bool variantBorder, ThemeTokens tokens) =>
        variantBorder ? NotificationVisuals.Resolve(variant, tokens).Accent : tokens.Border;

    /// <summary>
    /// The banner's effective DWM window-border colour: a universal <see cref="Control.BorderColor"/>
    /// override on the card wins, then the variant accent (<see cref="NotificationCard.VariantBorder"/>),
    /// then the neutral theme border — so the banner honours the same border knobs the box-model Toast does.
    /// </summary>
    internal static Color ResolveBorderColor(NotificationCard card, ThemeTokens tokens) =>
        card.BorderColor ?? ResolveBorderColor(card.Variant, card.VariantBorder, tokens);
}
