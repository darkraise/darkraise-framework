namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Window : ContainerControl
{
    private const int CW_USEDEFAULT = unchecked((int)0x80000000);

    // ── Retained-mode rendering ──
    private InputRouter? _inputRouter;
    private D2DRenderTargetManager? _d2dManager;
    private Direct2DDrawingContext? _d2dContext;

    // Maps native child HWNDs (e.g., EDIT inside TextBox) → owning Control
    // so Window can route WM_CTLCOLOREDIT, WM_COMMAND, etc. back to the owner.
    private readonly Dictionary<IntPtr, Control> _nativeChildOwners = [];

    // Custom title bar slot. When non-null the native caption is suppressed
    // via WM_NCCALCSIZE and the top TitleBarHeight pixels of the client area
    // become a drag region (HTCAPTION) via WM_NCHITTEST. Interactive controls
    // placed inside the title bar remain clickable thanks to the IsHitTestVisible
    // check in the WM_NCHITTEST handler.
    private Control? _titleBar;

    /// <summary>
    /// Optional custom title bar. Set to a Control (typically a Panel hosting
    /// a logo, menus, window buttons) to replace the native caption.
    /// </summary>
    public Control? TitleBar
    {
        get => _titleBar;
        set
        {
            if (_titleBar is not null) Remove(_titleBar);
            _titleBar = value;
            if (value is not null) Add(value);
            // Force NC area recompute so the freshly-attached/removed title bar
            // takes effect immediately.
            if (Handle != IntPtr.Zero)
                NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                    NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE |
                    NativeConstants.SWP_NOZORDER | NativeConstants.SWP_FRAMECHANGED);
        }
    }

    /// <summary>
    /// Height in pixels of the title-bar drag region. Defaults to 32. Match
    /// to the visual height of the control assigned to <see cref="TitleBar"/>.
    /// </summary>
    public int TitleBarHeight { get; set; } = 32;

    // Caret blink: one shared timer per window drives every focused TextBox so
    // all carets in the window blink in unison (matching native OS behaviour) and
    // only the blinking controls invalidate, not the entire window.
    private const int CaretBlinkTimerId = 0x4244; // 'DB' — Darkraise Blink
    private readonly HashSet<Control> _caretBlinkers = [];
    private bool _caretBlinkVisible = true;

    /// <summary>Register a native child HWND for message routing to its owning control.</summary>
    internal void RegisterNativeChild(IntPtr childHwnd, Control owner) => _nativeChildOwners[childHwnd] = owner;

    /// <summary>Unregister a native child HWND.</summary>
    internal void UnregisterNativeChild(IntPtr childHwnd) => _nativeChildOwners.Remove(childHwnd);

    /// <summary>
    /// Programmatically move keyboard focus to the given control. Pass
    /// <c>null</c> to clear focus. Modal controls (Dialog, Drawer) call
    /// this on open so Escape and arrow keys flow to them.
    /// </summary>
    public void SetFocus(Control? control, bool focusVisible = false)
    {
        _inputRouter?.SetFocus(control, focusVisible);
    }

    /// <summary>Current shared caret-blink visibility for this window. Flipped on each blink tick.</summary>
    internal bool CaretBlinkVisible => _caretBlinkVisible;

    /// <summary>Subscribe a control to the shared blink tick. Starts the timer on the first subscriber.</summary>
    internal void RegisterCaretBlinker(Control control)
    {
        if (Handle == IntPtr.Zero || !_caretBlinkers.Add(control)) return;
        if (_caretBlinkers.Count == 1)
        {
            _caretBlinkVisible = true;
            // GetCaretBlinkTime returns ms; fall back to 530 (Windows default) when -1 (no blink).
            uint interval = NativeMethods.GetCaretBlinkTime();
            if (interval == 0 || interval == 0xFFFFFFFF) interval = 530;
            NativeMethods.SetTimer(Handle, (IntPtr)CaretBlinkTimerId, interval, IntPtr.Zero);
        }
        control.Invalidate();
    }

    /// <summary>Unsubscribe a control. Kills the timer when the last subscriber leaves.</summary>
    internal void UnregisterCaretBlinker(Control control)
    {
        if (!_caretBlinkers.Remove(control)) return;
        if (_caretBlinkers.Count == 0 && Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, (IntPtr)CaretBlinkTimerId);
        control.Invalidate();
    }

    public string Title { get; set; } = "";
    public int MinWidth { get; set; }
    public int MinHeight { get; set; }

    protected override string GetWindowClassName() => "DarkraiseWindow";
    protected override string? GetWindowText() => Title;
    protected override uint GetExtraClassStyle() => NativeConstants.CS_HREDRAW | NativeConstants.CS_VREDRAW;

    protected override uint GetWindowStyle() =>
        NativeConstants.WS_OVERLAPPEDWINDOW | NativeConstants.WS_CLIPCHILDREN | NativeConstants.WS_CLIPSIBLINGS;

    protected override uint GetWindowExStyle() => 0;

    public void Show()
    {
        if (Handle == IntPtr.Zero)
        {
            int x = X != 0 ? X : CW_USEDEFAULT;
            int y = Y != 0 ? Y : CW_USEDEFAULT;
            int w = Width != 0 ? Width : CW_USEDEFAULT;
            int h = Height != 0 ? Height : CW_USEDEFAULT;

            CreateHandleCore(IntPtr.Zero, x, y, w, h);
        }

        // Initialize frame scheduler for animated transitions
        FrameScheduler = new FrameScheduler(this);

        // Apply themed title bar + subscribe to live re-theme. The window
        // refreshes its DWM caption/border/corner attributes when the user
        // flips an axis at runtime (e.g. via ThemeSwitcher).
        ApplyWindowTheme();
        ThemeManager.TokensChanged += ApplyWindowTheme;

        // When a custom title bar is installed, kick the OS to re-evaluate
        // the non-client area now that the window exists. Our WM_NCCALCSIZE
        // handler claims the entire window rect as client (no caption / no
        // border strip) so the custom title bar paints over the OS caption.
        if (_titleBar is not null)
        {
            NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE |
                NativeConstants.SWP_NOZORDER | NativeConstants.SWP_FRAMECHANGED);
        }

        // Initialize retained-mode rendering
        _inputRouter = new InputRouter(this);

        D2DFactoryManager.Initialize(); // ensure factories exist
        _d2dManager = new D2DRenderTargetManager(Handle);
        _d2dManager.Create();
        _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext);

        // Mark all existing children as visual nodes
        OwnerWindow = this;
        PropagateRetainedMode();

        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);
        NativeMethods.UpdateWindow(Handle);

        // Ensure children are sized after the window is shown
        FillChildren();
    }

    /// <summary>
    /// Apply DWM attributes to match the current theme.
    /// Sets dark mode, caption color, border color, and text color.
    /// </summary>
    private void ApplyWindowTheme()
    {
        if (Handle == IntPtr.Zero) return;

        var isDark = ThemeManager.Theme == AppTheme.Dark;

        // Dark mode title bar
        int useDarkMode = isDark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref useDarkMode, sizeof(int));

        // Rounded corners on Windows 11 — uses DWMWCP_ROUND which adopts the
        // OS-level rounding scheme so the window's outer corners feel native.
        int cornerPref = NativeConstants.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE,
            ref cornerPref, sizeof(int));

        // Caption color: accent-tinted, blended with surface for theme-appropriate tone
        // Dark theme: darken the accent toward surface. Light theme: lighten toward white.
        var accent = Tokens.Primary.Base;
        var captionColor = isDark
            ? ColorToColorRef(BlendColors(accent, Tokens.Surface1, 0.35f))   // 35% accent + 65% surface
            : ColorToColorRef(BlendColors(accent, new Color(255, 255, 255), 0.30f)); // 30% accent + 70% white
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_CAPTION_COLOR,
            ref captionColor, sizeof(uint));

        // Border color: accent-tinted, subtler than caption
        var borderColor = isDark
            ? ColorToColorRef(BlendColors(accent, Tokens.Border, 0.25f))     // 25% accent + 75% border
            : ColorToColorRef(BlendColors(accent, new Color(220, 220, 220), 0.20f)); // 20% accent + 80% light gray
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_BORDER_COLOR,
            ref borderColor, sizeof(uint));

        // Title bar text: ensure readability against the tinted caption
        var textColor = ColorToColorRef(isDark ? Tokens.Foreground : new Color(30, 30, 30));
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_TEXT_COLOR,
            ref textColor, sizeof(uint));
    }

    private static uint ColorToColorRef(Color c) => (uint)(c.R | (c.G << 8) | (c.B << 16));

    /// <summary>
    /// Blend two colors: result = a * ratio + b * (1 - ratio)
    /// </summary>
    private static Color BlendColors(Color a, Color b, float ratio)
    {
        var inv = 1f - ratio;
        return new Color(
            (byte)Math.Clamp(a.R * ratio + b.R * inv, 0, 255),
            (byte)Math.Clamp(a.G * ratio + b.G * inv, 0, 255),
            (byte)Math.Clamp(a.B * ratio + b.B * inv, 0, 255));
    }

    protected internal override void OnThemeChanged()
    {
        ApplyWindowTheme();
        base.OnThemeChanged();

        // Evict stale brushes/formats from old theme so the cache doesn't grow unboundedly
        _d2dContext?.ClearBrushCache();

        // Visual-node children don't have HWNDs and don't subscribe to TokensChanged.
        // Propagate theme changes through the visual tree manually.
        PropagateThemeChange(this);
        InvalidateVisual();
    }

    private static void PropagateThemeChange(ContainerControl container)
    {
        foreach (var child in container.Children)
        {
            child.OnThemeChanged();
            if (child is ContainerControl cc)
                PropagateThemeChange(cc);
        }
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        if (Layout is null)
            FillChildren();
    }

    private void FillChildren()
    {
        if (Handle == IntPtr.Zero || Children.Count == 0) return;

        NativeMethods.GetClientRect(Handle, out var rect);
        int top = 0;

        // If a custom title bar is declared, it occupies the top strip and
        // other children fill the remainder below it.
        if (_titleBar is not null)
        {
            _titleBar.ArrangeOverride(new Rectangle(0, 0, rect.Width, TitleBarHeight));
            top = TitleBarHeight;
        }

        var bodyBounds = new Rectangle(0, top, rect.Width, rect.Height - top);
        foreach (var child in Children)
        {
            if (child == _titleBar) continue;
            child.ArrangeOverride(bodyBounds);
        }
    }

    /// <summary>
    /// Called by visual nodes when they need repainting.
    /// Invalidates the Window's HWND, triggering a full visual tree repaint.
    /// </summary>
    internal void InvalidateVisual()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
    }

    /// <summary>The input router for retained-mode input dispatch.</summary>
    internal InputRouter? InputRouter => _inputRouter;

    /// <summary>Per-window frame scheduler driving all active TransitionEngines.</summary>
    internal FrameScheduler? FrameScheduler { get; private set; }

    public void Close()
    {
        ThemeManager.TokensChanged -= ApplyWindowTheme;
        if (Handle != IntPtr.Zero)
            NativeMethods.PostMessage(Handle, NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        e.Context.FillRectangle(0, 0, e.ClipBounds.Width, e.ClipBounds.Height, Tokens.SurfaceBase);
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        // ── Retained-mode input routing ──
        if (_inputRouter is not null)
        {
            switch (msg)
            {
                case NativeConstants.WM_MOUSEMOVE:
                {
                    int x = LowWord(lParam);
                    int y = HighWord(lParam);
                    _inputRouter.HandleMouseMove(x, y);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_LBUTTONDOWN:
                case NativeConstants.WM_LBUTTONDBLCLK: // treat as another mouse-down for multi-click detection
                {
                    int x = LowWord(lParam);
                    int y = HighWord(lParam);
                    _inputRouter.HandleMouseDown(MouseButton.Left, x, y);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_LBUTTONUP:
                {
                    int x = LowWord(lParam);
                    int y = HighWord(lParam);
                    _inputRouter.HandleMouseUp(MouseButton.Left, x, y);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_RBUTTONDOWN:
                {
                    int x = LowWord(lParam);
                    int y = HighWord(lParam);
                    _inputRouter.HandleMouseDown(MouseButton.Right, x, y);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_RBUTTONUP:
                {
                    int x = LowWord(lParam);
                    int y = HighWord(lParam);
                    _inputRouter.HandleMouseUp(MouseButton.Right, x, y);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_MOUSELEAVE:
                    _inputRouter.HandleMouseLeave();
                    return IntPtr.Zero;
                case NativeConstants.WM_KEYDOWN:
                {
                    if (_inputRouter.FocusedControl is TextBox tb && tb.NativeEditHandle != IntPtr.Zero)
                    {
                        // Ctrl+A: Select All — single-line EDIT doesn't handle natively
                        if ((int)wParam == 0x41 && (NativeMethods.GetKeyState(0x11) & 0x8000) != 0)
                        {
                            NativeMethods.SendMessage(tb.NativeEditHandle, NativeConstants.EM_SETSEL, IntPtr.Zero, (IntPtr)(-1));
                            tb.SyncAndInvalidate();
                            return IntPtr.Zero;
                        }
                        NativeMethods.SendMessage(tb.NativeEditHandle, msg, wParam, lParam);
                        tb.SyncAndInvalidate();
                        return IntPtr.Zero;
                    }
                    _inputRouter.HandleKeyDown((int)wParam);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_KEYUP:
                {
                    if (_inputRouter.FocusedControl is TextBox tb2 && tb2.NativeEditHandle != IntPtr.Zero)
                    {
                        NativeMethods.SendMessage(tb2.NativeEditHandle, msg, wParam, lParam);
                        return IntPtr.Zero;
                    }
                    _inputRouter.HandleKeyUp((int)wParam);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_CHAR:
                {
                    if (_inputRouter.FocusedControl is TextBox tb3 && tb3.NativeEditHandle != IntPtr.Zero)
                    {
                        NativeMethods.SendMessage(tb3.NativeEditHandle, msg, wParam, lParam);
                        tb3.SyncAndInvalidate();
                        return IntPtr.Zero;
                    }
                    break;
                }
                case NativeConstants.WM_MOUSEWHEEL:
                case NativeConstants.WM_MOUSEHWHEEL:
                    HandleRetainedMouseWheel(msg, wParam, lParam);
                    return IntPtr.Zero;
            }
        }

        // ── Cursor for visual-node controls ──
        if (msg == NativeConstants.WM_SETCURSOR && _inputRouter is not null)
        {
            var hoveredControl = _inputRouter.HoveredControl;
            if (hoveredControl is not null && hoveredControl.Cursor != CursorType.Arrow)
            {
                var cursorId = hoveredControl.Cursor switch
                {
                    CursorType.Hand => NativeConstants.IDC_HAND,
                    CursorType.IBeam => NativeConstants.IDC_IBEAM,
                    CursorType.SizeWE => NativeConstants.IDC_SIZEWE,
                    CursorType.SizeNS => NativeConstants.IDC_SIZENS,
                    CursorType.SizeAll => NativeConstants.IDC_SIZEALL,
                    CursorType.Wait => NativeConstants.IDC_WAIT,
                    _ => NativeConstants.IDC_ARROW,
                };
                NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)cursorId));
                return (IntPtr)1;
            }
        }

        // ── Route messages from native child HWNDs to their owning controls ──
        if ((msg == NativeConstants.WM_CTLCOLOREDIT || msg == NativeConstants.WM_COMMAND)
            && lParam != IntPtr.Zero && _nativeChildOwners.TryGetValue(lParam, out var childOwner))
        {
            return childOwner.HandleMessage(msg, wParam, lParam);
        }

        // ── Frame scheduler for animated transitions ──
        if (FrameScheduler is not null
            && msg == NativeConstants.WM_TIMER
            && (int)wParam == Graphics.FrameScheduler.GetTimerId())
        {
            FrameScheduler.Tick();
            return IntPtr.Zero;
        }

        // ── Caret blink tick ──
        if (msg == NativeConstants.WM_TIMER && (int)wParam == CaretBlinkTimerId)
        {
            _caretBlinkVisible = !_caretBlinkVisible;
            foreach (var blinker in _caretBlinkers)
                blinker.Invalidate();
            return IntPtr.Zero;
        }

        // ── Window lifecycle ──
        if (msg == NativeConstants.WM_CLOSE)
        {
            _d2dContext?.Dispose();
            _d2dContext = null;
            _d2dManager?.Dispose();
            _d2dManager = null;
            DestroyHandle();
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_DESTROY)
        {
            NativeMethods.PostQuitMessage(0);
            return IntPtr.Zero;
        }

        // ── Custom title bar plumbing ──
        // When TitleBar is set we suppress the native caption: WM_NCCALCSIZE
        // collapses the non-client area so the client extends edge-to-edge,
        // and WM_NCHITTEST returns HTCAPTION for any region inside the
        // declared title-bar strip where no interactive control sits.
        if (TitleBar is not null)
        {
            if (msg == NativeConstants.WM_NCCALCSIZE && wParam != IntPtr.Zero)
            {
                // Returning 0 with wParam=TRUE means the proposed window rect
                // is used verbatim — no non-client subtraction. Keeps thick
                // frame's resize behaviour without painting OS caption.
                return IntPtr.Zero;
            }
            // Suppress the OS-painted caption frame. WM_NCCALCSIZE alone leaves
            // a thin sliver on some Windows 10/11 builds; WM_NCPAINT returning
            // 0 ensures the frame chrome is never painted by the OS.
            if (msg == NativeConstants.WM_NCPAINT)
                return IntPtr.Zero;
            // Suppress activation-time caption repaint. Returning TRUE keeps
            // the title bar visually inert when focus changes.
            if (msg == NativeConstants.WM_NCACTIVATE)
                return (IntPtr)1;
            if (msg == NativeConstants.WM_NCHITTEST)
            {
                int sx = unchecked((short)(long)lParam);
                int sy = unchecked((short)((long)lParam >> 16));
                var pt = new POINT { X = sx, Y = sy };
                NativeMethods.ScreenToClient(Handle, ref pt);
                int cx = pt.X, cy = pt.Y;

                NativeMethods.GetClientRect(Handle, out var clientRect);
                const int resizeBorder = 6;

                // Edge resize bands take priority.
                bool atTop = cy < resizeBorder;
                bool atBottom = cy >= clientRect.Height - resizeBorder;
                bool atLeft = cx < resizeBorder;
                bool atRight = cx >= clientRect.Width - resizeBorder;
                if (atTop && atLeft) return (IntPtr)NativeConstants.HTTOPLEFT;
                if (atTop && atRight) return (IntPtr)NativeConstants.HTTOPRIGHT;
                if (atBottom && atLeft) return (IntPtr)NativeConstants.HTBOTTOMLEFT;
                if (atBottom && atRight) return (IntPtr)NativeConstants.HTBOTTOMRIGHT;
                if (atTop) return (IntPtr)NativeConstants.HTTOP;
                if (atBottom) return (IntPtr)NativeConstants.HTBOTTOM;
                if (atLeft) return (IntPtr)NativeConstants.HTLEFT;
                if (atRight) return (IntPtr)NativeConstants.HTRIGHT;

                // Inside the declared title-bar strip: HTCAPTION (drag) unless
                // a hit-test-visible Control sits under the cursor (which gets
                // the click via normal client routing).
                if (cy < TitleBarHeight)
                {
                    var hit = HitTestEngine.HitTest(this, cx, cy);
                    if (hit is null || !hit.IsHitTestVisible || hit == TitleBar)
                        return (IntPtr)NativeConstants.HTCAPTION;
                }

                return (IntPtr)NativeConstants.HTCLIENT;
            }
        }

        // ── Retained-mode painting ──
        if (msg == NativeConstants.WM_PAINT)
        {
            HandleRetainedPaint();
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_ERASEBKGND)
            return (IntPtr)1;

        // ── Retained-mode resize ──
        if (msg == NativeConstants.WM_SIZE)
        {
            int w = LowWord(lParam);
            int h = HighWord(lParam);
            if (_d2dManager is not null && !_d2dManager.Resize((uint)w, (uint)h))
            {
                // Device loss during resize — recreate context
                _d2dContext?.Dispose();
                _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext);
            }
            FillChildren();
            InvalidateVisual();
            return IntPtr.Zero;
        }

        // ── Per-monitor DPI change ──
        if (msg == NativeConstants.WM_DPICHANGED)
        {
            // lParam points to the suggested RECT for the new DPI
            unsafe
            {
                var suggestedRect = (RECT*)lParam;
                NativeMethods.SetWindowPos(Handle, IntPtr.Zero,
                    suggestedRect->Left, suggestedRect->Top,
                    suggestedRect->Width, suggestedRect->Height,
                    NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE);
            }
            // Let base handle DPI notification to controls
            return base.HandleMessage(msg, wParam, lParam);
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    // ── Retained-mode paint ──

    /// <summary>
    /// Retained-mode paint: always repaints the full scene.
    /// D2D HwndRenderTarget owns the window surface — partial repaint via ps.rcPaint
    /// is not meaningful because BeginDraw/EndDraw present the whole target.
    /// </summary>
    private void HandleRetainedPaint()
    {
        NativeMethods.BeginPaint(Handle, out var ps);

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int w = clientRect.Width, h = clientRect.Height;

        if (w > 0 && h > 0 && _d2dManager is not null && _d2dManager.IsCreated && _d2dContext is not null)
        {
            var rt = _d2dManager.RenderTarget;
            rt.BeginDraw();

            var bgColor = D2D1_COLOR_F.FromColor(Tokens.SurfaceBase);
            unsafe
            {
                rt.Clear((IntPtr)(&bgColor));
            }

            _d2dContext.BeginFrame();
            VisualTreeRenderer.Render(this, _d2dContext, w, h);

            int hr = rt.EndDraw(out _, out _);
            if (_d2dManager.CheckDeviceLost(hr))
            {
                _d2dContext.Dispose();
                _d2dManager.Recreate();
                _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext);
                InvalidateVisual();
            }

            // Native child HWNDs (TextBox EDIT) are positioned offscreen — they handle
            // input but D2D renders the text/selection/caret. No post-EndDraw repaint needed.
        }

        NativeMethods.EndPaint(Handle, in ps);
    }

    // ── Retained-mode scroll routing ──

    private void HandleRetainedMouseWheel(uint msg, IntPtr wParam, IntPtr lParam)
    {
        // WM_MOUSEWHEEL sends screen coordinates in lParam
        int screenX = LowWord(lParam);
        int screenY = HighWord(lParam);

        var pt = new POINT { X = screenX, Y = screenY };
        NativeMethods.ScreenToClient(Handle, ref pt);

        var target = HitTestEngine.HitTest(this, pt.X, pt.Y);

        int delta = HighWord(wParam);
        bool horizontal = msg == NativeConstants.WM_MOUSEHWHEEL
            || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0;

        // Walk up to find a scrollable that actually consumes the event. Controls that
        // implement IScrollable but cannot currently scroll (no overflow) return false so
        // the event bubbles past them to an outer ScrollViewer.
        var current = target;
        while (current is not null)
        {
            if (current is IScrollable scrollable && scrollable.HandleScroll(delta, horizontal))
                return;
            current = current.Parent;
        }
    }

    // ── Visual tree propagation ──

    private void PropagateRetainedMode()
    {
        foreach (var child in Children)
        {
            child.IsVisualNode = true;
            child.OwnerWindow = this;

            if (child is ContainerControl cc)
                ContainerControl.PropagateVisualMode(cc);
        }
    }

    // ── Win32 helpers ──

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);
    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}
