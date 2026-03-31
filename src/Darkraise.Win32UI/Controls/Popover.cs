namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Floating content popup anchored to a trigger control.
/// Supports 12-position placement with auto-flip, optional arrow, and BoxStyle theming.
/// </summary>
public class Popover : ContainerControl
{
    private static Popover? _activePopover;
    private Control? _target;
    private bool _isOpen;
    private bool _isOpening;
    private bool _suppressNextToggle;
    private PopoverPlacement _resolvedPlacement;
    private int _arrowOffset;
    private Control? _hoveredChild;
    private Control? _pressedChild;
    private D2DRenderTargetManager? _d2dManager;
    private Direct2DDrawingContext? _d2dContext;

    public Popover()
    {
        UsesBoxModel = true;
        Padding = new Padding(0); // actual padding applied dynamically from theme tokens
    }

    // ── Properties ──

    public Control? Target
    {
        get => _target;
        set
        {
            if (_target is not null)
                _target.Click -= OnTargetClick;
            _target = value;
            if (_target is not null)
                _target.Click += OnTargetClick;
        }
    }

    public PopoverPlacement Placement { get; set; } = PopoverPlacement.Bottom;
    public bool ShowArrow { get; set; }
    public int Offset { get; set; } = 8;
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

    protected override BoxStyle ComputeBoxStyle() => new()
    {
        Background = Tokens.Surface1,
    };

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

        if (ShowArrow)
            PaintArrow(ctx);
    }

    private void PaintArrow(IDrawingContext ctx)
    {
        const int aw = PopoverPositioner.ArrowWidth;
        const int ah = PopoverPositioner.ArrowHeight;
        var cr = GetContentRect(Width, Height);
        var bg = Tokens.Surface1;
        var border = Tokens.Border;

        bool isTop = _resolvedPlacement is PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd;
        bool isBottom = _resolvedPlacement is PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd;
        bool isLeft = _resolvedPlacement is PopoverPlacement.Left or PopoverPlacement.LeftStart or PopoverPlacement.LeftEnd;
        bool isRight = _resolvedPlacement is PopoverPlacement.Right or PopoverPlacement.RightStart or PopoverPlacement.RightEnd;

        // Fill the triangle (closed path)
        using (var fill = ctx.CreatePath())
        {
            if (isTop)
            {
                float ax = _arrowOffset - aw / 2f, ay = cr.Y + cr.Height;
                fill.MoveTo(ax, ay); fill.LineTo(ax + aw / 2f, ay + ah); fill.LineTo(ax + aw, ay); fill.CloseFigure();
            }
            else if (isBottom)
            {
                float ax = _arrowOffset - aw / 2f, ay = cr.Y;
                fill.MoveTo(ax, ay); fill.LineTo(ax + aw / 2f, ay - ah); fill.LineTo(ax + aw, ay); fill.CloseFigure();
            }
            else if (isLeft)
            {
                float ax = cr.X + cr.Width, ay = _arrowOffset - aw / 2f;
                fill.MoveTo(ax, ay); fill.LineTo(ax + ah, ay + aw / 2f); fill.LineTo(ax, ay + aw); fill.CloseFigure();
            }
            else if (isRight)
            {
                float ax = cr.X, ay = _arrowOffset - aw / 2f;
                fill.MoveTo(ax, ay); fill.LineTo(ax - ah, ay + aw / 2f); fill.LineTo(ax, ay + aw); fill.CloseFigure();
            }
            ctx.FillPath(fill, bg);
        }

        // Stroke only the two outer edges (not the base edge touching the body)
        if (isTop)
        {
            float ax = _arrowOffset - aw / 2f, ay = cr.Y + cr.Height;
            ctx.DrawLine(ax, ay, ax + aw / 2f, ay + ah, border, 1f);
            ctx.DrawLine(ax + aw / 2f, ay + ah, ax + aw, ay, border, 1f);
        }
        else if (isBottom)
        {
            float ax = _arrowOffset - aw / 2f, ay = cr.Y;
            ctx.DrawLine(ax, ay, ax + aw / 2f, ay - ah, border, 1f);
            ctx.DrawLine(ax + aw / 2f, ay - ah, ax + aw, ay, border, 1f);
        }
        else if (isLeft)
        {
            float ax = cr.X + cr.Width, ay = _arrowOffset - aw / 2f;
            ctx.DrawLine(ax, ay, ax + ah, ay + aw / 2f, border, 1f);
            ctx.DrawLine(ax + ah, ay + aw / 2f, ax, ay + aw, border, 1f);
        }
        else if (isRight)
        {
            float ax = cr.X, ay = _arrowOffset - aw / 2f;
            ctx.DrawLine(ax, ay, ax - ah, ay + aw / 2f, border, 1f);
            ctx.DrawLine(ax - ah, ay + aw / 2f, ax, ay + aw, border, 1f);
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

            var bgColor = Graphics.Direct2D.D2D1_COLOR_F.FromColor(Tokens.Surface1);
            unsafe { rt.Clear((IntPtr)(&bgColor)); }

            _d2dContext.BeginFrame();

            // Paint popover chrome + text
            var paintArgs = new PaintEventArgs(_d2dContext, new Layout.Rectangle(0, 0, w, h));
            OnPaint(paintArgs);

            // Render content visual tree (if present)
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
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        var contentRect = GetContentRect(w, h);
        int radius = Tokens.RadiusMd;

        // Fill + border for the body
        e.Context.FillRoundedRectWithBorder(
            contentRect.X, contentRect.Y, contentRect.Width, contentRect.Height,
            radius, Tokens.Surface1, Tokens.Border, 1f);

        OnPaintContent(e.Context, contentRect);
    }

    private Layout.Rectangle GetContentRect(int totalW, int totalH)
    {
        if (!ShowArrow) return new Layout.Rectangle(0, 0, totalW, totalH);

        int ah = PopoverPositioner.ArrowHeight;
        bool isTop = _resolvedPlacement is PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd;
        bool isBottom = _resolvedPlacement is PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd;
        bool isLeft = _resolvedPlacement is PopoverPlacement.Left or PopoverPlacement.LeftStart or PopoverPlacement.LeftEnd;
        bool isRight = _resolvedPlacement is PopoverPlacement.Right or PopoverPlacement.RightStart or PopoverPlacement.RightEnd;

        if (isTop) return new Layout.Rectangle(0, 0, totalW, totalH - ah);
        if (isBottom) return new Layout.Rectangle(0, ah, totalW, totalH - ah);
        if (isLeft) return new Layout.Rectangle(0, 0, totalW - ah, totalH);
        if (isRight) return new Layout.Rectangle(ah, 0, totalW - ah, totalH);
        return new Layout.Rectangle(0, 0, totalW, totalH);
    }

    // ── Lifecycle ──

    private void Open()
    {
        if (_isOpen) return;

        if (_activePopover is not null && _activePopover != this)
            _activePopover.Close();

        _isOpen = true;
        _isOpening = true;
        _activePopover = this;

        var (x, y, w, h) = CalculatePopupBounds();
        CreateHandleCore(IntPtr.Zero, x, y, w, h);

        if (ShowArrow)
            ApplyArrowRegion(w, h);
        else
            ApplyDwmRounding();

        // Create D2D render target for this popup HWND
        _d2dManager = new D2DRenderTargetManager(Handle);
        _d2dManager.Create();
        _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext);

        if (Content is not null)
        {
            var pad = Tokens.SpacingMd;
            var cr = GetContentRect(w, h);
            Content.IsVisualNode = true;
            Add(Content);
            Content.ArrangeOverride(new Layout.Rectangle(
                cr.X + pad, cr.Y + pad, cr.Width - pad * 2, cr.Height - pad * 2));
        }

        // Show without activating — prevents parent window from losing focus
        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
            NativeConstants.SWP_SHOWWINDOW | NativeConstants.SWP_NOACTIVATE |
            NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER);
        _isOpening = false;

        // Capture mouse to detect clicks outside the popup
        NativeMethods.SetCapture(Handle);

        Opened?.Invoke();
    }

    private void Close()
    {
        if (!_isOpen) return;
        _isOpen = false;

        NativeMethods.ReleaseCapture();

        if (_activePopover == this)
            _activePopover = null;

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

    private void ApplyDwmRounding()
    {
        int cornerPref = NativeConstants.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE,
            ref cornerPref, sizeof(int));

        uint borderColor = (uint)(Tokens.Border.R | (Tokens.Border.G << 8) | (Tokens.Border.B << 16));
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_BORDER_COLOR,
            ref borderColor, sizeof(uint));
    }

    private void ApplyArrowRegion(int w, int h)
    {
        // Disable DWM rounding — we manage the shape ourselves
        int cornerPref = NativeConstants.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE,
            ref cornerPref, sizeof(int));

        int ah = PopoverPositioner.ArrowHeight;
        int aw = PopoverPositioner.ArrowWidth;
        int radius = Tokens.RadiusMd;
        int d = radius * 2;

        var cr = GetContentRect(w, h);

        // Rounded rect region for the body
        var bodyRgn = NativeMethods.CreateRoundRectRgn(cr.X, cr.Y, cr.X + cr.Width + 1, cr.Y + cr.Height + 1, d, d);

        // Triangle region for the arrow
        bool isTop = _resolvedPlacement is PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd;
        bool isBottom = _resolvedPlacement is PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd;
        bool isLeft = _resolvedPlacement is PopoverPlacement.Left or PopoverPlacement.LeftStart or PopoverPlacement.LeftEnd;
        bool isRight = _resolvedPlacement is PopoverPlacement.Right or PopoverPlacement.RightStart or PopoverPlacement.RightEnd;

        POINT[] arrowPts;
        if (isTop)
        {
            int ax = _arrowOffset;
            int ay = cr.Y + cr.Height;
            arrowPts = [new() { X = ax - aw / 2, Y = ay }, new() { X = ax, Y = ay + ah }, new() { X = ax + aw / 2, Y = ay }];
        }
        else if (isBottom)
        {
            int ax = _arrowOffset;
            int ay = cr.Y;
            arrowPts = [new() { X = ax - aw / 2, Y = ay }, new() { X = ax, Y = ay - ah }, new() { X = ax + aw / 2, Y = ay }];
        }
        else if (isLeft)
        {
            int ax = cr.X + cr.Width;
            int ay = _arrowOffset;
            arrowPts = [new() { X = ax, Y = ay - aw / 2 }, new() { X = ax + ah, Y = ay }, new() { X = ax, Y = ay + aw / 2 }];
        }
        else // isRight
        {
            int ax = cr.X;
            int ay = _arrowOffset;
            arrowPts = [new() { X = ax, Y = ay - aw / 2 }, new() { X = ax - ah, Y = ay }, new() { X = ax, Y = ay + aw / 2 }];
        }

        var arrowRgn = NativeMethods.CreatePolygonRgn(arrowPts, arrowPts.Length, NativeConstants.WINDING);

        // Combine: body OR arrow
        NativeMethods.CombineRgn(bodyRgn, bodyRgn, arrowRgn, NativeConstants.RGN_OR);
        NativeMethods.DeleteObject(arrowRgn);

        // SetWindowRgn takes ownership of bodyRgn — no DeleteObject needed
        NativeMethods.SetWindowRgn(Handle, bodyRgn, false);
    }

    private (int X, int Y, int W, int H) CalculatePopupBounds()
    {
        var (pw, ph) = MeasurePopupContent();
        var triggerRect = GetTriggerScreenRect();

        var pos = PopoverPositioner.Calculate(
            triggerRect, pw, ph, Placement, Offset, ShowArrow);

        _resolvedPlacement = pos.ResolvedPlacement;
        _arrowOffset = pos.ArrowOffset;

        int x = pos.X, y = pos.Y, w = pw, h = ph;
        if (ShowArrow)
        {
            int ah = PopoverPositioner.ArrowHeight;
            bool isTop = _resolvedPlacement is PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd;
            bool isBottom = _resolvedPlacement is PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd;
            bool isLeft = _resolvedPlacement is PopoverPlacement.Left or PopoverPlacement.LeftStart or PopoverPlacement.LeftEnd;
            bool isRight = _resolvedPlacement is PopoverPlacement.Right or PopoverPlacement.RightStart or PopoverPlacement.RightEnd;

            if (isTop) h += ah;
            else if (isBottom) { y -= ah; h += ah; }
            else if (isLeft) w += ah;
            else if (isRight) { x -= ah; w += ah; }
        }

        return (x, y, w, h);
    }

    private (int Width, int Height) MeasurePopupContent()
    {
        int pad = Tokens.SpacingMd * 2;

        if (Content is not null)
        {
            var contentSize = Content.MeasureOverride(new Size(400, 600));
            return (contentSize.Width + pad, contentSize.Height + pad);
        }

        if (Text is not null)
        {
            int textWidth = Text.Length * 7 + pad;
            int textHeight = 20 + pad;
            return (Math.Max(textWidth, 60), textHeight);
        }

        return (120, 40 + pad);
    }

    /// <summary>
    /// Compute trigger screen rect with correct parent-chain accumulation for retained-mode controls.
    /// Follows the same pattern as DatePicker.OpenPopup().
    /// </summary>
    private RECT GetTriggerScreenRect()
    {
        if (_target is null)
            return new RECT { Left = 0, Top = 0, Right = 100, Bottom = 30 };

        // For HWND controls, GetWindowRect gives screen coords directly
        if (!_target.IsVisualNode && _target.Handle != IntPtr.Zero)
        {
            NativeMethods.GetWindowRect(_target.Handle, out var rect);
            return rect;
        }

        // Retained-mode: accumulate position up the parent chain to the Window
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

            // ── Mouse input (captured — coordinates can be outside popup bounds) ──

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
                // Reset cursor — captured mouse keeps the trigger's cursor otherwise
                NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)NativeConstants.IDC_ARROW));
                Invalidate();
                return IntPtr.Zero;
            }

            case NativeConstants.WM_LBUTTONDOWN:
            {
                int mx = LowWord(lParam), my = HighWord(lParam);
                if (!IsInsidePopup(mx, my))
                {
                    // Click outside — check if it's on the trigger (suppress toggle flicker)
                    if (_target is not null)
                    {
                        NativeMethods.GetCursorPos(out var cursorPt);
                        var targetRect = GetTriggerScreenRect();
                        if (cursorPt.X >= targetRect.Left && cursorPt.X < targetRect.Right &&
                            cursorPt.Y >= targetRect.Top && cursorPt.Y < targetRect.Bottom)
                        {
                            _suppressNextToggle = true;
                        }
                    }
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
                // Recapture if we lost it but are still open (child controls may steal capture)
                if (_isOpen && !_isOpening && lParam != Handle)
                    NativeMethods.SetCapture(Handle);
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
