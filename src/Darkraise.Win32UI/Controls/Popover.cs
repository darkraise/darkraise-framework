namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Floating content popup anchored to a trigger control.
/// Supports 12-position placement with auto-flip and BoxStyle theming.
/// </summary>
public class Popover : ContainerControl
{
    // Stack of currently-open popovers from bottom to top. When a new popover
    // opens, we check whether its trigger lives inside one of these — nested
    // (ComboBox dropdown inside a ThemeSettings popover) stacks on top of the
    // parent; unrelated (a click on a sibling trigger) closes any prior ones
    // before opening so we don't accumulate orphan popups.
    private static readonly System.Collections.Generic.List<Popover> _openPopovers = [];
    private Control? _target;
    private bool _isOpen;
    private bool _isOpening;
    private bool _suppressNextToggle;
    private Control? _hoveredChild;
    private Control? _pressedChild;
    private D2DRenderTargetManager? _d2dManager;
    private Direct2DDrawingContext? _d2dContext;
    private List<ScrollViewer>? _scrollViewers;
    private int _popupWidth;
    private int _popupHeight;

    public Popover()
    {
        UsesBoxModel = true;
    }

    // ── Properties ──

    public Control? Target
    {
        get => _target;
        set
        {
            if (_target is not null) DetachTrigger(_target);
            _target = value;
            if (_target is not null) AttachTrigger(_target);
        }
    }

    /// <summary>
    /// Subscribe to trigger events on the target control. The default
    /// implementation toggles open on click — <see cref="Tooltip"/> overrides
    /// this to hook hover events instead.
    /// </summary>
    protected virtual void AttachTrigger(Control target) => target.Click += OnTargetClick;

    /// <summary>Counterpart to <see cref="AttachTrigger"/>.</summary>
    protected virtual void DetachTrigger(Control target) => target.Click -= OnTargetClick;

    public PopoverPlacement Placement { get; set; } = PopoverPlacement.Bottom;
    public int Offset { get; set; } = 8;
    public int ContentPadding { get; set; } = -1;
    public bool DismissOnTriggerClick { get; set; } = true;
    public string? Text { get; set; }
    public Control? Content { get; set; }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value) return;
            if (value) Open();
            else Close();
        }
    }

    public event Action? Opened;
    public event Action? Closed;

    // ── Public API ──

    public void Toggle()
    {
        if (_isOpen) Close();
        else Open();
    }

    // ── Window style ──

    protected override string GetWindowClassName() => "DarkraisePopover";

    protected override uint GetWindowStyle()
        => NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN | NativeConstants.WS_CLIPSIBLINGS;

    protected override uint GetWindowExStyle()
        => NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;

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
            Renderer.DrawText(ctx, Text, Tokens.Foreground,
                contentArea.X + pad, contentArea.Y + pad,
                contentArea.Width - pad * 2, contentArea.Height - pad * 2,
                Tokens.FontSizeSm, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }
    }

    // ── D2D render pipeline (popup HWNDs need their own render target) ──

    private void HandlePaint()
    {
        NativeMethods.BeginPaint(Handle, out var ps);
        NativeMethods.GetClientRect(Handle, out var clientRect);
        int w = clientRect.Width, h = clientRect.Height;

        if (w > 0 && h > 0 && _d2dManager is not null && _d2dManager.IsCreated && _d2dContext is not null)
        {
            var rt = _d2dManager.RenderTarget;
            rt.BeginDraw();

            var bgColor = D2D1_COLOR_F.FromColor(Tokens.SurfaceOverlay);
            unsafe { rt.Clear((IntPtr)(&bgColor)); }

            _d2dContext.BeginFrame();

            var paintArgs = new PaintEventArgs(_d2dContext, new Layout.Rectangle(0, 0, w, h));
            OnPaint(paintArgs);

            if (Content is not null && Content.IsVisualNode && Content.Visible)
            {
                var cstate = _d2dContext.SaveState();
                _d2dContext.Translate(Content.X, Content.Y);
                VisualTreeRenderer.Render(Content, _d2dContext, Content.Width, Content.Height);
                _d2dContext.RestoreState(cstate);
            }

            int hr = rt.EndDraw(out _, out _);
            if (_d2dManager.CheckDeviceLost(hr))
            {
                _d2dContext.Dispose();
                _d2dManager.Recreate();
                _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext);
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

    // ── Lifecycle ──

    /// <summary>
    /// When <c>true</c> (default), <see cref="Open"/> calls
    /// <c>SetCapture(Handle)</c> so clicks outside the popup dismiss it.
    /// Subclasses like <see cref="Tooltip"/> override this to <c>false</c> so
    /// the cursor remains free to interact with the rest of the UI.
    /// </summary>
    protected virtual bool CapturesMouseOnOpen => true;

    /// <summary>
    /// Open the popup window. Protected/virtual so subclasses can chain
    /// pre/post behaviour around the standard open sequence.
    /// </summary>
    protected virtual void Open()
    {
        if (_isOpen) return;

        // Decide whether we stack on top of an existing popover or replace it.
        // A new popover is "nested" when its trigger lives inside the visual
        // subtree of an already-open popover's content — e.g. a ComboBox
        // dropdown opening from inside a ThemeSettings popover. Nested popovers
        // stack so the parent stays visible. Unrelated triggers close every
        // open popover first so we never accumulate orphans.
        bool nested = false;
        if (_openPopovers.Count > 0 && _target is not null)
        {
            for (Control? c = _target; c is not null; c = c.Parent)
            {
                if (c is Popover p && _openPopovers.Contains(p)) { nested = true; break; }
            }
        }
        if (!nested)
        {
            while (_openPopovers.Count > 0)
                _openPopovers[^1].Close();
        }

        _isOpen = true;
        _isOpening = true;
        _openPopovers.Add(this);

        var (pw, ph) = MeasurePopupContent();
        _popupWidth = pw;
        _popupHeight = ph;
        var triggerRect = GetTriggerScreenRect();
        var pos = PopoverPositioner.Calculate(triggerRect, pw, ph, Placement, Offset, false);

        CreateHandleCore(IntPtr.Zero, pos.X, pos.Y, pw, ph);

        // DWM anti-aliased rounded corners + themed border (Windows 11+)
        int cornerPref = NativeConstants.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE,
            ref cornerPref, sizeof(int));

        uint borderColor = (uint)(Tokens.Border.R | (Tokens.Border.G << 8) | (Tokens.Border.B << 16));
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_BORDER_COLOR,
            ref borderColor, sizeof(uint));

        // Create D2D render target for this popup HWND
        _d2dManager = new D2DRenderTargetManager(Handle);
        _d2dManager.Create();
        _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext);

        if (Content is not null)
        {
            var pad = GetContentPadding();
            Content.IsVisualNode = true;
            Add(Content);
            Content.ArrangeOverride(new Layout.Rectangle(pad, pad, pw - pad * 2, ph - pad * 2));
        }

        // Show without activating — prevents parent window from losing focus
        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
            NativeConstants.SWP_SHOWWINDOW | NativeConstants.SWP_NOACTIVATE |
            NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER);
        _isOpening = false;

        if (CapturesMouseOnOpen)
        {
            // Capture mouse to detect clicks outside the popup
            NativeMethods.SetCapture(Handle);
        }

        SubscribeToAncestorScroll();

        Opened?.Invoke();
    }

    /// <summary>Close the popup. Protected/virtual to mirror <see cref="Open"/>.</summary>
    protected virtual void Close()
    {
        if (!_isOpen) return;
        _isOpen = false;
        _suppressNextToggle = false;

        UnsubscribeFromAncestorScroll();
        if (CapturesMouseOnOpen)
            NativeMethods.ReleaseCapture();

        _openPopovers.Remove(this);
        // If a parent popover is still open below us in the stack, hand
        // capture back to it so outside-clicks dismiss it correctly.
        if (CapturesMouseOnOpen && _openPopovers.Count > 0)
        {
            var top = _openPopovers[^1];
            if (top.CapturesMouseOnOpen && top.Handle != IntPtr.Zero)
                NativeMethods.SetCapture(top.Handle);
        }

        if (Content is not null)
            Detach(Content);

        _d2dContext?.Dispose();
        _d2dContext = null;
        _d2dManager?.Dispose();
        _d2dManager = null;

        DestroyHandle();

        Closed?.Invoke();
    }

    // ── Positioning ──

    private int GetContentPadding() => ContentPadding >= 0 ? ContentPadding : Tokens.SpacingMd;

    private (int Width, int Height) MeasurePopupContent()
    {
        if (Content is not null)
        {
            int pad = GetContentPadding() * 2;
            var contentSize = Content.MeasureOverride(new Size(400, 600));
            return (contentSize.Width + pad, contentSize.Height + pad);
        }

        int textPad = Tokens.SpacingMd * 2;

        if (Text is not null)
        {
            // Use DirectWrite to measure the actual glyph advance. The earlier
            // `Text.Length * 7` heuristic clipped CJK, italic, and most non-Latin
            // text; it also over-padded narrow Latin strings.
            var (textW, textH) = Renderer.MeasureText(Text, Tokens.FontSizeSm);
            int w = (int)MathF.Ceiling(textW) + textPad;
            int h = (int)MathF.Ceiling(textH) + textPad;
            return (Math.Max(w, 60), Math.Max(h, 28));
        }

        return (120, 40 + textPad);
    }

    /// <summary>
    /// Compute trigger screen rect with correct parent-chain accumulation for retained-mode controls.
    /// Follows the same pattern as DatePicker.OpenPopup().
    /// </summary>
    private RECT GetTriggerScreenRect()
    {
        if (_target is null)
            return new RECT { Left = 0, Top = 0, Right = 100, Bottom = 30 };

        if (!_target.IsVisualNode && _target.Handle != IntPtr.Zero)
        {
            NativeMethods.GetWindowRect(_target.Handle, out var rect);
            return rect;
        }

        var ownerWindow = _target.FindOwnerWindow();
        if (ownerWindow?.Handle is not { } wh || wh == IntPtr.Zero)
            return new RECT
            {
                Left = _target.X, Top = _target.Y,
                Right = _target.X + _target.Width, Bottom = _target.Y + _target.Height,
            };

        int ax = 0, ay = 0;
        Control? c = _target;
        while (c is not null && c is not Window)
        {
            ax += c.X;
            ay += c.Y;
            c = c.Parent;
        }

        var pt = new POINT { X = ax, Y = ay };
        NativeMethods.ClientToScreen(wh, ref pt);

        return new RECT
        {
            Left = pt.X, Top = pt.Y,
            Right = pt.X + _target.Width, Bottom = pt.Y + _target.Height,
        };
    }

    // ── Message handling ──

    private bool IsInsidePopup(int clientX, int clientY)
    {
        NativeMethods.GetClientRect(Handle, out var rc);
        return clientX >= 0 && clientY >= 0 && clientX < rc.Width && clientY < rc.Height;
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeConstants.WM_PAINT:
                HandlePaint();
                return IntPtr.Zero;

            case NativeConstants.WM_ERASEBKGND:
                return (IntPtr)1;

            case NativeConstants.WM_MOUSEMOVE:
            {
                int mx = LowWord(lParam), my = HighWord(lParam);
                if (IsInsidePopup(mx, my))
                {
                    var hit = HitTestEngine.HitTest(this, mx, my);
                    if (hit != _hoveredChild)
                    {
                        if (_hoveredChild is not null) { _hoveredChild.IsHovered = false; _hoveredChild.OnMouseLeave(); }
                        _hoveredChild = hit;
                        if (_hoveredChild is not null) { _hoveredChild.IsHovered = true; _hoveredChild.OnMouseEnter(); }
                    }
                    if (hit is not null) { var (lx, ly) = ToLocal(hit, mx, my); hit.OnMouseMove(lx, ly); }
                }
                else if (_hoveredChild is not null)
                {
                    _hoveredChild.IsHovered = false;
                    _hoveredChild.OnMouseLeave();
                    _hoveredChild = null;
                }
                NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)NativeConstants.IDC_ARROW));
                Invalidate();
                return IntPtr.Zero;
            }

            case NativeConstants.WM_LBUTTONDOWN:
            {
                int mx = LowWord(lParam), my = HighWord(lParam);
                if (!IsInsidePopup(mx, my))
                {
                    bool isOnTrigger = false;
                    if (_target is not null)
                    {
                        NativeMethods.GetCursorPos(out var cursorPt);
                        var targetRect = GetTriggerScreenRect();
                        isOnTrigger = cursorPt.X >= targetRect.Left && cursorPt.X < targetRect.Right &&
                            cursorPt.Y >= targetRect.Top && cursorPt.Y < targetRect.Bottom;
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
                    _pressedChild = hit;
                    hit.IsPressed = true;
                    var (lx, ly) = ToLocal(hit, mx, my);
                    hit.OnMouseDown(MouseButton.Left, lx, ly);
                    Invalidate();
                }
                return IntPtr.Zero;
            }

            case NativeConstants.WM_LBUTTONUP:
            {
                int mx = LowWord(lParam), my = HighWord(lParam);
                var target = _pressedChild;
                if (target is not null)
                {
                    bool wasPressed = target.IsPressed;
                    target.IsPressed = false;
                    var (lx, ly) = ToLocal(target, mx, my);
                    target.OnMouseUp(MouseButton.Left, lx, ly);
                    if (wasPressed) target.OnClick();
                    _pressedChild = null;
                    Invalidate();
                }
                return IntPtr.Zero;
            }

            case NativeConstants.WM_RBUTTONDOWN:
            {
                int mx = LowWord(lParam), my = HighWord(lParam);
                if (!IsInsidePopup(mx, my))
                {
                    Close();
                    return IntPtr.Zero;
                }
                break;
            }

            case NativeConstants.WM_CAPTURECHANGED:
                if (_isOpen && !_isOpening && lParam != Handle)
                {
                    // Don't reclaim if a stacked child popover took capture —
                    // that's the expected handoff for nested popups (e.g. a
                    // ComboBox dropdown opened from inside our content).
                    bool takenByStackedPopover = false;
                    foreach (var p in _openPopovers)
                    {
                        if (p != this && p.Handle == lParam) { takenByStackedPopover = true; break; }
                    }
                    if (!takenByStackedPopover)
                        NativeMethods.SetCapture(Handle);
                }
                return IntPtr.Zero;

            case NativeConstants.WM_KEYDOWN:
                if ((int)wParam == 0x1B) // VK_ESCAPE
                {
                    Close();
                    return IntPtr.Zero;
                }
                break;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);
    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));

    private static (int X, int Y) ToLocal(Control control, int windowX, int windowY)
    {
        int x = windowX, y = windowY;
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
        if (_target is null) return;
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
        if (_scrollViewers is null) return;
        foreach (var sv in _scrollViewers)
            sv.ScrollChanged -= OnAncestorScrolled;
        _scrollViewers.Clear();
    }

    private void OnAncestorScrolled()
    {
        if (!_isOpen || _target is null || Handle == IntPtr.Zero) return;

        var triggerRect = GetTriggerScreenRect();

        // Close if trigger scrolled out of any ancestor ScrollViewer's viewport
        if (_scrollViewers is not null)
        {
            foreach (var sv in _scrollViewers)
            {
                var svRect = GetControlScreenRect(sv);
                bool overlaps = triggerRect.Bottom > svRect.Top && triggerRect.Top < svRect.Bottom
                    && triggerRect.Right > svRect.Left && triggerRect.Left < svRect.Right;
                if (!overlaps) { Close(); return; }
            }
        }

        var pos = PopoverPositioner.Calculate(triggerRect, _popupWidth, _popupHeight, Placement, Offset, false);
        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, pos.X, pos.Y, 0, 0,
            NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_NOZORDER);
    }

    private static RECT GetControlScreenRect(Control control)
    {
        var ownerWindow = control.FindOwnerWindow();
        if (ownerWindow?.Handle is not { } wh || wh == IntPtr.Zero)
            return new RECT { Left = control.X, Top = control.Y,
                Right = control.X + control.Width, Bottom = control.Y + control.Height };

        int ax = 0, ay = 0;
        Control? c = control;
        while (c is not null && c is not Window) { ax += c.X; ay += c.Y; c = c.Parent; }
        var pt = new POINT { X = ax, Y = ay };
        NativeMethods.ClientToScreen(wh, ref pt);
        return new RECT { Left = pt.X, Top = pt.Y,
            Right = pt.X + control.Width, Bottom = pt.Y + control.Height };
    }

    // ── Cleanup ──

    protected override void OnDisposing()
    {
        if (_isOpen)
            Close();
        Target = null;
        base.OnDisposing();
    }

    public override Size MeasureOverride(Size available)
    {
        var (w, h) = MeasurePopupContent();
        return new Size(w, h);
    }
}
