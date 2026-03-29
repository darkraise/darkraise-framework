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
    private bool _explicitWidth, _explicitHeight; // track if size was set by user vs by layout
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

    // ── Dual-mode (HWND vs visual node) ──

    /// <summary>
    /// When true, this control operates as a visual node (no HWND).
    /// Set by ContainerControl when adding children in retained mode.
    /// </summary>
    internal bool IsVisualNode { get; set; }

    /// <summary>
    /// The top-level Window that owns this visual tree.
    /// Used to bubble Invalidate() calls and access the render target.
    /// Set when the control is added to the visual tree.
    /// </summary>
    internal Window? OwnerWindow { get; set; }

    /// <summary>
    /// Whether this control can receive keyboard focus.
    /// Default false; interactive controls (Button, TextBox, etc.) set true in their constructor.
    /// </summary>
    public bool Focusable { get; set; }

    /// <summary>Find the owning Window by walking up the parent chain.</summary>
    internal Window? FindOwnerWindow()
    {
        var current = Parent;
        while (current is not null)
        {
            if (current is Window w) return w;
            current = current.Parent;
        }
        return null;
    }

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
        set { _width = value; _explicitWidth = value > 0; UpdateBounds(); }
    }

    public int Height
    {
        get => _height;
        set { _height = value; _explicitHeight = value > 0; UpdateBounds(); }
    }

    /// <summary>True if Width was explicitly set by the user (not by layout arrangement).</summary>
    public bool HasExplicitWidth => _explicitWidth;
    /// <summary>True if Height was explicitly set by the user (not by layout arrangement).</summary>
    public bool HasExplicitHeight => _explicitHeight;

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
            if (IsVisualNode)
                OwnerWindow?.InvalidateVisual();
            else if (Handle != IntPtr.Zero)
                NativeMethods.ShowWindow(Handle, value ? NativeConstants.SW_SHOW : NativeConstants.SW_HIDE);
        }
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (IsVisualNode)
                OwnerWindow?.InvalidateVisual();
            else if (Handle != IntPtr.Zero)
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
    internal Color GetInheritedBackground() =>
        Parent?.GetPaintedBackground() ?? GetPaintedBackground();

    // ── Interaction State ──

    public bool IsHovered { get; protected internal set; }
    public bool IsPressed { get; protected internal set; }
    public bool IsFocused { get; protected internal set; }

    /// <summary>
    /// Cursor to show when the mouse is over this control.
    /// Use CursorType.Arrow (default) or CursorType.Hand for clickable controls.
    /// </summary>
    public CursorType Cursor { get; set; } = CursorType.Arrow;

    // ── Box Model ──

    /// <summary>
    /// When true, the renderer handles bg/border/shadow/focus-ring/clip via BoxStyle.
    /// When false (default), the legacy OnPaint path is used.
    /// </summary>
    internal bool UsesBoxModel { get; set; }

    private BoxStyle _currentBoxStyle;
    private bool _boxStyleInitialized;

    /// <summary>Per-control transition engine, created on first animated style change.</summary>
    internal TransitionEngine? Transition { get; private set; }

    /// <summary>The cached box style used by the renderer. Returns the transition's current value when animating.</summary>
    internal BoxStyle CurrentBoxStyle
    {
        get
        {
            if (!_boxStyleInitialized && UsesBoxModel)
            {
                _currentBoxStyle = ComputeBoxStyle();
                _boxStyleInitialized = true;
            }
            return Transition is { IsAnimating: true }
                ? Transition.Current
                : _currentBoxStyle;
        }
    }

    /// <summary>
    /// Declare visual properties based on current state.
    /// Override in controls that use the box model rendering path.
    /// </summary>
    protected virtual BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    /// <summary>
    /// Paint only the unique interior content (text, checkmark, thumb, etc.).
    /// Called by the renderer after it has painted background, border, shadow, and clipping.
    /// contentArea is the CSS content-box (inside border and padding).
    /// </summary>
    protected internal virtual void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea) { }

    /// <summary>
    /// Recompute and cache the BoxStyle. When attached to a Window with a
    /// FrameScheduler, starts a 150ms animated transition from the current
    /// visual state to the new computed style. Otherwise, applies instantly.
    /// </summary>
    protected void InvalidateBoxStyle(bool animate = true)
    {
        if (!UsesBoxModel) return;
        _boxStyleInitialized = true;
        var target = ComputeBoxStyle();
        if (_currentBoxStyle == target) return;

        var window = OwnerWindow ?? FindOwnerWindow();
        var scheduler = animate ? window?.FrameScheduler : null;

        if (scheduler is not null)
        {
            // Animated path: transition from current visual state to target
            var previous = CurrentBoxStyle;
            _currentBoxStyle = target;

            Transition ??= new TransitionEngine();
            Transition.Start(previous, target);
            scheduler.Register(this);
        }
        else
        {
            // Instant swap (no scheduler, no window, or theme change)
            _currentBoxStyle = target;
        }

        if (IsVisualNode)
            OwnerWindow?.InvalidateVisual();
        else
            Invalidate();
    }

    // ── HWND Lifecycle ──

    protected virtual string GetWindowClassName() => "DarkraiseControl";
    protected virtual string? GetWindowText() => null;
    protected virtual uint GetWindowStyle() => NativeConstants.WS_CHILD | NativeConstants.WS_VISIBLE;
    protected virtual uint GetWindowExStyle() => 0;
    protected virtual uint GetExtraClassStyle() => 0;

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
            parentHandle,
            GetExtraClassStyle());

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
                NativeConstants.WM_SETCURSOR => HandleSetCursor(lParam),
                NativeConstants.WM_MOUSEWHEEL => BubbleToParent(msg, wParam, lParam),
                NativeConstants.WM_MOUSEHWHEEL => BubbleToParent(msg, wParam, lParam),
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

            // Pre-fill back buffer with inherited parent background using GDI (not GDI+)
            // GDI FillRect is pixel-perfect — no anti-aliasing edge artifacts
            var bgColor = GetInheritedBackground();
            var bgBrush = NativeMethods.CreateSolidBrush((uint)bgColor.ToColorRef());
            NativeMethods.FillRect(memDc, in clientRect, bgBrush);
            NativeMethods.DeleteObject(bgBrush);

            using var ctx = new GdiPlusDrawingContext(memDc);
            OnPaint(new PaintEventArgs(ctx, new Rectangle(0, 0, w, h)));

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

    /// <summary>
    /// Bubble a message up the Control parent chain until a handler processes it.
    /// Used for WM_MOUSEWHEEL so nested ScrollViewers receive scroll events.
    /// </summary>
    private IntPtr BubbleToParent(uint msg, IntPtr wParam, IntPtr lParam)
    {
        var current = Parent;
        while (current is not null)
        {
            // If parent is a ScrollViewer, let it handle the wheel
            if (current is ScrollViewer)
                return current.HandleMessage(msg, wParam, lParam);
            current = current.Parent;
        }
        // No ScrollViewer parent found — pass to DefWindowProc
        return NativeMethods.DefWindowProcW(Handle, msg, wParam, lParam);
    }

    private IntPtr HandleSetCursor(IntPtr lParam)
    {
        // Only override cursor in client area (HTCLIENT = 1).
        // Let Windows handle non-client areas (borders, title bar) for resize cursors.
        int hitTest = (short)(lParam.ToInt64() & 0xFFFF);
        if (hitTest != 1) // HTCLIENT
            return NativeMethods.DefWindowProcW(Handle, NativeConstants.WM_SETCURSOR, Handle, lParam);

        var cursorId = Cursor switch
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

    // ── Virtual event methods ──

    protected internal virtual void OnPaint(PaintEventArgs e) { }
    protected internal virtual void OnResize() { }
    protected internal virtual void OnMouseEnter() { }
    protected internal virtual void OnMouseLeave() { }
    protected internal virtual void OnMouseMove(int x, int y) { }
    protected internal virtual void OnMouseDown(MouseButton button, int x, int y) { }
    protected internal virtual void OnMouseUp(MouseButton button, int x, int y) { }
    protected internal virtual void OnClick() { }
    protected internal virtual void OnGotFocus() { }
    protected internal virtual void OnLostFocus() { }
    protected internal virtual void OnKeyDown(int keyCode) { }
    protected internal virtual void OnKeyUp(int keyCode) { }
    protected internal virtual void OnThemeChanged()
    {
        if (UsesBoxModel)
            InvalidateBoxStyle(animate: false);
        else
            Invalidate();
    }
    protected internal virtual void OnDpiChanged(int newDpi) { }

    // ── Layout ──

    public ILayoutManager? Layout { get; set; }

    public virtual Size MeasureOverride(Size available) =>
        new(_explicitWidth ? Width : 0, _explicitHeight ? Height : 0);

    public virtual void ArrangeOverride(Rectangle bounds)
    {
        _x = bounds.X;
        _y = bounds.Y;
        _width = bounds.Width;
        _height = bounds.Height;

        if (IsVisualNode)
        {
            // Visual-node mode: no WM_SIZE to trigger layout, so do it here
            if (this is ContainerControl cc)
                cc.PerformLayout();
        }
        else if (Handle != IntPtr.Zero)
        {
            // HWND mode: MoveWindow sends WM_SIZE which triggers OnResize → PerformLayout
            NativeMethods.MoveWindow(Handle, _x, _y, _width, _height, true);
        }
    }

    // ── Rendering helpers ──

    public void Invalidate()
    {
        if (IsVisualNode)
        {
            // Bubble to owning Window — it will repaint the entire visual tree
            OwnerWindow?.InvalidateVisual();
        }
        else if (Handle != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
        }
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
        if (IsVisualNode)
            OwnerWindow?.InvalidateVisual();
        else if (Handle != IntPtr.Zero)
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
        Binding.BindingExtensions.DisposeBindings(this);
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
