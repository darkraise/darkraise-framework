namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Application;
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
    private bool _useRetainedMode;

    public string Title { get; set; } = "";
    public int MinWidth { get; set; }
    public int MinHeight { get; set; }

    protected override string GetWindowClassName() => "DarkraiseWindow";
    protected override string? GetWindowText() => Title;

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

        // Apply themed title bar
        ApplyWindowTheme();

        // Initialize retained-mode rendering if configured
        _useRetainedMode = ApplicationConfiguration.CurrentRendererType is not RendererType.Legacy;

        if (_useRetainedMode)
        {
            _inputRouter = new InputRouter(this);

            if (ApplicationConfiguration.CurrentRendererType is RendererType.RetainedDirect2D)
            {
                D2DFactoryManager.Initialize(); // ensure factories exist
                _d2dManager = new D2DRenderTargetManager(Handle);
                _d2dManager.Create();
            }

            // Mark all existing children as visual nodes
            OwnerWindow = this;
            PropagateRetainedMode();
        }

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
        var bounds = new Rectangle(0, 0, rect.Width, rect.Height);

        foreach (var child in Children)
            child.ArrangeOverride(bounds);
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
        if (Handle != IntPtr.Zero)
            NativeMethods.PostMessage(Handle, NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        e.Context.FillRectangle(0, 0, e.ClipBounds.Width, e.ClipBounds.Height, Tokens.Background);
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        // ── Retained-mode input routing ──
        if (_useRetainedMode && _inputRouter is not null)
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
                    _inputRouter.HandleKeyDown((int)wParam);
                    return IntPtr.Zero;
                case NativeConstants.WM_KEYUP:
                    _inputRouter.HandleKeyUp((int)wParam);
                    return IntPtr.Zero;
                case NativeConstants.WM_MOUSEWHEEL:
                case NativeConstants.WM_MOUSEHWHEEL:
                    HandleRetainedMouseWheel(msg, wParam, lParam);
                    return IntPtr.Zero;
            }
        }

        // ── Frame scheduler for animated transitions ──
        if (FrameScheduler is not null
            && msg == NativeConstants.WM_TIMER
            && (int)wParam == Graphics.FrameScheduler.GetTimerId())
        {
            FrameScheduler.Tick();
            return IntPtr.Zero;
        }

        // ── Window lifecycle ──
        if (msg == NativeConstants.WM_CLOSE)
        {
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

        // ── Retained-mode painting ──
        if (_useRetainedMode && msg == NativeConstants.WM_PAINT)
        {
            HandleRetainedPaint();
            return IntPtr.Zero;
        }

        if (_useRetainedMode && msg == NativeConstants.WM_ERASEBKGND)
            return (IntPtr)1;

        // ── Retained-mode resize ──
        if (_useRetainedMode && msg == NativeConstants.WM_SIZE)
        {
            int w = LowWord(lParam);
            int h = HighWord(lParam);
            _d2dManager?.Resize((uint)w, (uint)h);
            FillChildren();
            InvalidateVisual();
            return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    // ── Retained-mode paint ──

    private void HandleRetainedPaint()
    {
        NativeMethods.BeginPaint(Handle, out var ps);

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int w = clientRect.Width, h = clientRect.Height;

        if (w > 0 && h > 0)
        {
            if (_d2dManager is not null && _d2dManager.IsCreated)
            {
                // Direct2D path
                var rt = _d2dManager.RenderTarget;
                rt.BeginDraw();

                var bgColor = D2D1_COLOR_F.FromColor(Tokens.Background);
                unsafe
                {
                    rt.Clear((IntPtr)(&bgColor));
                }

                using var ctx = new Direct2DDrawingContext(rt);
                VisualTreeRenderer.Render(this, ctx, w, h);

                int hr = rt.EndDraw(out _, out _);
                if (_d2dManager.CheckDeviceLost(hr))
                {
                    _d2dManager.Recreate();
                    InvalidateVisual();
                }
            }
            else
            {
                // GDI+ fallback for retained mode
                var hdc = ps.hdc;
                var memDc = NativeMethods.CreateCompatibleDC(hdc);
                var memBmp = NativeMethods.CreateCompatibleBitmap(hdc, w, h);
                var oldBmp = NativeMethods.SelectObject(memDc, memBmp);

                using var ctx = new GdiPlusDrawingContext(memDc);
                ctx.FillRectangle(0, 0, w, h, Tokens.Background);
                VisualTreeRenderer.Render(this, ctx, w, h);

                NativeMethods.BitBlt(hdc, 0, 0, w, h, memDc, 0, 0, NativeConstants.SRCCOPY);
                NativeMethods.SelectObject(memDc, oldBmp);
                NativeMethods.DeleteObject(memBmp);
                NativeMethods.DeleteDC(memDc);
            }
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

        // Walk up to find a ScrollViewer
        var current = target;
        while (current is not null)
        {
            if (current is ScrollViewer sv)
            {
                int delta = HighWord(wParam);
                bool horizontal = msg == NativeConstants.WM_MOUSEHWHEEL
                    || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0;
                sv.HandleScroll(delta, horizontal);
                return;
            }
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
