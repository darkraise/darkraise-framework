namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public abstract class Control : IDisposable
{
    private readonly ControlWindow _nativeWindow;
    private bool _trackingMouse;

    // ── Back buffer ──
    private IntPtr _backBuffer;
    private IntPtr _backBufferDc;
    private IntPtr _backBufferOldBmp;
    private int _backBufferWidth;
    private int _backBufferHeight;

    // ── Geometry ──
    private int _x, _y, _width, _height;
    private bool _visible = true;
    private bool _enabled = true;

    protected Control()
    {
        _nativeWindow = new ControlWindow(this);
    }

    // ── Identity ──

    public IntPtr Handle => _nativeWindow.Handle;
    public string Name { get; set; } = "";
    public Control? Parent { get; internal set; }

    // ── Geometry ──

    public int X
    {
        get => _x;
        set { _x = value; UpdateBounds(); }
    }

    public int Y
    {
        get => _y;
        set { _y = value; UpdateBounds(); }
    }

    public int Width
    {
        get => _width;
        set { _width = value; UpdateBounds(); }
    }

    public int Height
    {
        get => _height;
        set { _height = value; UpdateBounds(); }
    }

    public Rectangle Bounds => new(X, Y, Width, Height);
    public Margin Margin { get; set; }
    public Padding Padding { get; set; }

    // ── Appearance ──

    public bool Visible
    {
        get => _visible;
        set
        {
            _visible = value;
            if (Handle != IntPtr.Zero)
                NativeMethods.ShowWindow(Handle, value ? NativeConstants.SW_SHOW : NativeConstants.SW_HIDE);
        }
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (Handle != IntPtr.Zero)
                NativeMethods.EnableWindow(Handle, value);
        }
    }

    /// <summary>
    /// Returns the background color this control paints.
    /// Override in containers that paint a specific background.
    /// Children use Parent.GetPaintedBackground() for back-buffer pre-fill.
    /// </summary>
    public virtual Color GetPaintedBackground() =>
        ThemeManager.Current?.Background ?? new Color(24, 24, 27);

    /// <summary>
    /// Resolves the background color that appears behind this control (from parent).
    /// Used to pre-fill the back buffer so labels are "transparent" and rounded
    /// controls don't show black corners.
    /// </summary>
    protected Color GetInheritedBackground() =>
        Parent?.GetPaintedBackground() ?? GetPaintedBackground();

    // ── Interaction State ──

    public bool IsHovered { get; protected set; }
    public bool IsPressed { get; protected set; }
    public bool IsFocused { get; protected set; }

    // ── HWND Lifecycle ──

    protected virtual string GetWindowClassName() => "DarkraiseControl";
    protected virtual string? GetWindowText() => null;
    protected virtual uint GetWindowStyle() => NativeConstants.WS_CHILD | NativeConstants.WS_VISIBLE | NativeConstants.WS_CLIPCHILDREN;
    protected virtual uint GetWindowExStyle() => 0;

    public void CreateHandle(IntPtr parentHandle)
    {
        CreateHandleCore(parentHandle, _x, _y, _width, _height);
    }

    protected void CreateHandleCore(IntPtr parentHandle, int x, int y, int width, int height)
    {
        if (_nativeWindow.IsCreated) return;

        _nativeWindow.CreateHandle(
            GetWindowClassName(),
            GetWindowText(),
            GetWindowStyle(),
            GetWindowExStyle(),
            x, y, width, height,
            parentHandle);

        ThemeManager.TokensChanged += OnThemeChanged;
        OnHandleCreated();
    }

    public void DestroyHandle()
    {
        if (!_nativeWindow.IsCreated) return;

        ThemeManager.TokensChanged -= OnThemeChanged;
        OnHandleDestroyed();
        _nativeWindow.DestroyHandle();
    }

    protected virtual void OnHandleCreated() { }
    protected virtual void OnHandleDestroyed() { }

    // ── WndProc dispatch ──

    internal virtual IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            return msg switch
            {
                NativeConstants.WM_PAINT => HandlePaint(),
                NativeConstants.WM_ERASEBKGND => (IntPtr)1,
                NativeConstants.WM_SIZE => HandleResize(lParam),
                NativeConstants.WM_MOUSEMOVE => HandleMouseMove(lParam),
                NativeConstants.WM_MOUSELEAVE => HandleMouseLeave(),
                NativeConstants.WM_LBUTTONDOWN => HandleMouseDown(MouseButton.Left, lParam),
                NativeConstants.WM_LBUTTONUP => HandleMouseUp(MouseButton.Left, lParam),
                NativeConstants.WM_RBUTTONDOWN => HandleMouseDown(MouseButton.Right, lParam),
                NativeConstants.WM_RBUTTONUP => HandleMouseUp(MouseButton.Right, lParam),
                NativeConstants.WM_SETFOCUS => HandleGotFocus(),
                NativeConstants.WM_KILLFOCUS => HandleLostFocus(),
                NativeConstants.WM_KEYDOWN => HandleKeyDown(wParam, lParam),
                NativeConstants.WM_KEYUP => HandleKeyUp(wParam, lParam),
                NativeConstants.WM_DPICHANGED => HandleDpiChanged(wParam, lParam),
                _ => NativeMethods.DefWindowProcW(Handle, msg, wParam, lParam)
            };
        }
        catch (EntryPointNotFoundException ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Win32UI] P/Invoke error in {GetType().Name} msg=0x{msg:X4}: {ex.Message}");
            return NativeMethods.DefWindowProcW(Handle, msg, wParam, lParam);
        }
    }

    // ── Double-buffered painting ──

    private IntPtr HandlePaint()
    {
        var hdc = NativeMethods.BeginPaint(Handle, out var ps);

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int w = clientRect.Width;
        int h = clientRect.Height;

        if (w > 0 && h > 0 && hdc != IntPtr.Zero)
        {
            // Create back buffer fresh each paint (proven working pattern)
            var memDc = NativeMethods.CreateCompatibleDC(hdc);
            var memBmp = NativeMethods.CreateCompatibleBitmap(hdc, w, h);
            var oldBmp = NativeMethods.SelectObject(memDc, memBmp);

            var graphics = GdiPlusRenderer.CreateGraphicsFromHdc(memDc);
            if (graphics != IntPtr.Zero)
            {
                // Pre-fill with inherited parent background so controls don't show
                // black corners around rounded shapes or black behind text labels
                GdiPlusRenderer.FillRectangle(graphics, 0, 0, w, h, GetInheritedBackground());

                OnPaint(new PaintEventArgs(graphics, new Rectangle(0, 0, w, h)));
                GdiPlusRenderer.DeleteGraphics(graphics);
            }

            NativeMethods.BitBlt(hdc, 0, 0, w, h, memDc, 0, 0, NativeConstants.SRCCOPY);

            NativeMethods.SelectObject(memDc, oldBmp);
            NativeMethods.DeleteObject(memBmp);
            NativeMethods.DeleteDC(memDc);
        }

        NativeMethods.EndPaint(Handle, in ps);
        return IntPtr.Zero;
    }

    private void EnsureBackBuffer(IntPtr screenDc, int width, int height)
    {
        if (_backBuffer != IntPtr.Zero && _backBufferWidth == width && _backBufferHeight == height)
            return;

        FreeBackBuffer();

        _backBufferDc = NativeMethods.CreateCompatibleDC(screenDc);
        if (_backBufferDc == IntPtr.Zero) return;

        _backBuffer = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
        if (_backBuffer == IntPtr.Zero)
        {
            NativeMethods.DeleteDC(_backBufferDc);
            _backBufferDc = IntPtr.Zero;
            return;
        }

        _backBufferOldBmp = NativeMethods.SelectObject(_backBufferDc, _backBuffer);
        _backBufferWidth = width;
        _backBufferHeight = height;
    }

    private void FreeBackBuffer()
    {
        if (_backBufferDc != IntPtr.Zero)
        {
            // Restore old bitmap before deleting
            if (_backBufferOldBmp != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_backBufferDc, _backBufferOldBmp);
                _backBufferOldBmp = IntPtr.Zero;
            }

            if (_backBuffer != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(_backBuffer);
                _backBuffer = IntPtr.Zero;
            }

            NativeMethods.DeleteDC(_backBufferDc);
            _backBufferDc = IntPtr.Zero;
        }

        _backBufferWidth = 0;
        _backBufferHeight = 0;
    }

    // ── Message handlers ──

    private IntPtr HandleResize(IntPtr lParam)
    {
        _width = LowWord(lParam);
        _height = HighWord(lParam);
        OnResize();
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseMove(IntPtr lParam)
    {
        int x = LowWord(lParam);
        int y = HighWord(lParam);

        if (!_trackingMouse)
        {
            var tme = new TRACKMOUSEEVENT
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<TRACKMOUSEEVENT>(),
                dwFlags = NativeConstants.TME_LEAVE,
                hwndTrack = Handle
            };
            NativeMethods.TrackMouseEvent(ref tme);
            _trackingMouse = true;
        }

        if (!IsHovered)
        {
            IsHovered = true;
            OnMouseEnter();
        }

        OnMouseMove(x, y);
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseLeave()
    {
        _trackingMouse = false;
        IsHovered = false;

        if (IsPressed)
        {
            IsPressed = false;
        }

        OnMouseLeave();
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseDown(MouseButton button, IntPtr lParam)
    {
        int x = LowWord(lParam);
        int y = HighWord(lParam);
        IsPressed = true;
        OnMouseDown(button, x, y);
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseUp(MouseButton button, IntPtr lParam)
    {
        int x = LowWord(lParam);
        int y = HighWord(lParam);
        bool wasPressed = IsPressed;
        IsPressed = false;
        OnMouseUp(button, x, y);

        if (wasPressed && button == MouseButton.Left)
            OnClick();

        return IntPtr.Zero;
    }

    private IntPtr HandleGotFocus()
    {
        IsFocused = true;
        OnGotFocus();
        return IntPtr.Zero;
    }

    private IntPtr HandleLostFocus()
    {
        IsFocused = false;
        OnLostFocus();
        return IntPtr.Zero;
    }

    private IntPtr HandleKeyDown(IntPtr wParam, IntPtr lParam)
    {
        OnKeyDown((int)wParam);
        return IntPtr.Zero;
    }

    private IntPtr HandleKeyUp(IntPtr wParam, IntPtr lParam)
    {
        OnKeyUp((int)wParam);
        return IntPtr.Zero;
    }

    private IntPtr HandleDpiChanged(IntPtr wParam, IntPtr lParam)
    {
        int newDpi = HighWord(wParam);
        OnDpiChanged(newDpi);
        return IntPtr.Zero;
    }

    // ── Virtual event methods ──

    protected virtual void OnPaint(PaintEventArgs e) { }
    protected virtual void OnResize() { }
    protected virtual void OnMouseEnter() { }
    protected virtual void OnMouseLeave() { }
    protected virtual void OnMouseMove(int x, int y) { }
    protected virtual void OnMouseDown(MouseButton button, int x, int y) { }
    protected virtual void OnMouseUp(MouseButton button, int x, int y) { }
    protected virtual void OnClick() { }
    protected virtual void OnGotFocus() { }
    protected virtual void OnLostFocus() { }
    protected virtual void OnKeyDown(int keyCode) { }
    protected virtual void OnKeyUp(int keyCode) { }
    protected virtual void OnThemeChanged() => Invalidate();
    protected virtual void OnDpiChanged(int newDpi) { }

    // ── Layout ──

    public ILayoutManager? Layout { get; set; }

    public virtual Size MeasureOverride(Size available) => new(Width, Height);

    public virtual void ArrangeOverride(Rectangle bounds)
    {
        _x = bounds.X;
        _y = bounds.Y;
        _width = bounds.Width;
        _height = bounds.Height;

        if (Handle != IntPtr.Zero)
            NativeMethods.MoveWindow(Handle, _x, _y, _width, _height, true);
    }

    // ── Rendering helpers ──

    public void Invalidate()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
    }

    protected ThemeTokens Tokens => ThemeManager.Current;
    protected ThemeRenderer Renderer => ThemeRenderer.Instance;

    // ── Theme helpers ──

    protected Color ResolveColor(ThemeColor tc) => tc switch
    {
        ThemeColor.Primary      => Tokens.Primary.Base,
        ThemeColor.Destructive  => Tokens.Destructive.Base,
        ThemeColor.Success      => Tokens.Success.Base,
        ThemeColor.Warning      => Tokens.Warning.Base,
        ThemeColor.Muted        => Tokens.ForegroundMuted,
        ThemeColor.Subtle       => Tokens.ForegroundSubtle,
        _                       => Tokens.Foreground,
    };

    protected float ResolveFontSize(FontSize fs) => fs switch
    {
        FontSize.Sm => Tokens.FontSizeSm,
        FontSize.Lg => Tokens.FontSizeLg,
        FontSize.Xl => Tokens.FontSizeXl,
        _           => Tokens.FontSizeMd,
    };

    // ── Win32 helpers ──

    private void UpdateBounds()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.MoveWindow(Handle, _x, _y, _width, _height, true);
    }

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);
    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));

    // ── Disposal ──

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DestroyHandle();
        FreeBackBuffer();
        GC.SuppressFinalize(this);
    }

    ~Control()
    {
        if (_backBuffer != IntPtr.Zero || _backBufferDc != IntPtr.Zero)
        {
            // Back buffer GDI resources leaked — cannot safely free from finalizer
            // as GDI handles are thread-affine. Best effort: log diagnostic.
            System.Diagnostics.Debug.WriteLine($"Control '{Name}' finalized with unreleased back buffer");
        }
    }
}
