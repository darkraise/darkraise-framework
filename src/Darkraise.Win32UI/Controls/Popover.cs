namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Floating content popup anchored to a trigger control.
/// Supports 12-position placement with auto-flip, optional arrow, and BoxStyle theming.
/// </summary>
public class Popover : Control
{
    private static Popover? _activePopover;
    private Control? _target;
    private bool _isOpen;
    private bool _suppressNextToggle;
    private PopoverPlacement _resolvedPlacement;
    private int _arrowOffset;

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
        => NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW;

    // ── BoxStyle ──

    protected override BoxStyle ComputeBoxStyle() => new()
    {
        Background = Tokens.Surface1,
        BorderColor = Tokens.Border,
        BorderWidth = 1f,
        Radius = new CornerRadius(Tokens.RadiusMd),
        Shadows = BoxShadow.ShadowLg,
    };

    // ── Content rendering ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (Text is not null)
        {
            Renderer.DrawText(ctx, Text, Tokens.Foreground,
                contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height,
                Tokens.FontSizeSm, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }

        if (ShowArrow)
            PaintArrow(ctx);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var style = CurrentBoxStyle;
        var totalW = e.ClipBounds.Width;
        var totalH = e.ClipBounds.Height;
        var radius = style.Radius.Uniform;

        // Compute content rect (excludes arrow region when ShowArrow)
        var contentRect = GetContentRect(totalW, totalH);

        // Background + border for the content area only
        if (style.Background.HasValue && style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(contentRect.X, contentRect.Y, contentRect.Width, contentRect.Height, radius,
                style.Background.Value, style.BorderColor.Value, style.BorderWidth);
        else if (style.Background.HasValue)
            e.Context.FillRoundedRect(contentRect.X, contentRect.Y, contentRect.Width, contentRect.Height, radius, style.Background.Value);
        else if (style.BorderColor.HasValue)
            e.Context.DrawRoundedRect(contentRect.X, contentRect.Y, contentRect.Width, contentRect.Height, radius, style.BorderColor.Value);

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

        if (isTop) return new Layout.Rectangle(0, 0, totalW, totalH - ah);       // arrow region at bottom
        if (isBottom) return new Layout.Rectangle(0, ah, totalW, totalH - ah);    // arrow region at top
        if (isLeft) return new Layout.Rectangle(0, 0, totalW - ah, totalH);       // arrow region at right
        if (isRight) return new Layout.Rectangle(ah, 0, totalW - ah, totalH);     // arrow region at left
        return new Layout.Rectangle(0, 0, totalW, totalH);
    }

    // ── Arrow ──

    private void PaintArrow(IDrawingContext ctx)
    {
        const int aw = PopoverPositioner.ArrowWidth;
        const int ah = PopoverPositioner.ArrowHeight;

        bool isTop = _resolvedPlacement is PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd;
        bool isBottom = _resolvedPlacement is PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd;
        bool isLeft = _resolvedPlacement is PopoverPlacement.Left or PopoverPlacement.LeftStart or PopoverPlacement.LeftEnd;
        bool isRight = _resolvedPlacement is PopoverPlacement.Right or PopoverPlacement.RightStart or PopoverPlacement.RightEnd;

        var bg = Tokens.Surface1;
        var border = Tokens.Border;

        using var path = ctx.CreatePath();

        if (isTop)
        {
            // Arrow at the bottom edge of the HWND, pointing down toward trigger
            float ax = _arrowOffset - aw / 2f;
            float ay = Height - ah;
            path.MoveTo(ax, ay);
            path.LineTo(ax + aw / 2f, ay + ah);
            path.LineTo(ax + aw, ay);
            path.CloseFigure();
        }
        else if (isBottom)
        {
            // Arrow at the top edge of the HWND, pointing up toward trigger
            float ax = _arrowOffset - aw / 2f;
            float ay = ah;
            path.MoveTo(ax, ay);
            path.LineTo(ax + aw / 2f, 0);
            path.LineTo(ax + aw, ay);
            path.CloseFigure();
        }
        else if (isLeft)
        {
            // Arrow at the right edge of the HWND, pointing right toward trigger
            float ax = Width - ah;
            float ay = _arrowOffset - aw / 2f;
            path.MoveTo(ax, ay);
            path.LineTo(ax + ah, ay + aw / 2f);
            path.LineTo(ax, ay + aw);
            path.CloseFigure();
        }
        else if (isRight)
        {
            // Arrow at the left edge of the HWND, pointing left toward trigger
            float ax = ah;
            float ay = _arrowOffset - aw / 2f;
            path.MoveTo(0, ay + aw / 2f);
            path.LineTo(ax, ay);
            path.LineTo(ax, ay + aw);
            path.CloseFigure();
        }

        ctx.FillPath(path, bg);
        ctx.StrokePath(path, border, 1f);
    }

    // ── Lifecycle ──

    private void Open()
    {
        if (_isOpen) return;

        // Close any other active popover
        if (_activePopover is not null && _activePopover != this)
            _activePopover.Close();

        _isOpen = true;
        _activePopover = this;

        var (x, y, w, h) = CalculatePopupBounds();
        CreateHandleCore(IntPtr.Zero, x, y, w, h);

        if (Content is not null)
        {
            Content.Parent = this;
            var pad = Tokens.SpacingMd;
            var cr = GetContentRect(w, h);
            var contentBounds = new Layout.Rectangle(
                cr.X + pad, cr.Y + pad,
                cr.Width - pad * 2, cr.Height - pad * 2);
            Content.CreateHandle(Handle);
            Content.ArrangeOverride(contentBounds);
        }

        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);
        NativeMethods.SetFocus(Handle);

        Opened?.Invoke();
    }

    private void Close()
    {
        if (!_isOpen) return;
        _isOpen = false;

        if (_activePopover == this)
            _activePopover = null;

        if (Content is not null)
        {
            Content.DestroyHandle();
            Content.Parent = null;
        }

        DestroyHandle();

        // Return focus to target
        if (_target is not null && _target.Handle != IntPtr.Zero)
            NativeMethods.SetFocus(_target.Handle);

        Closed?.Invoke();
    }

    // ── Positioning ──

    private (int X, int Y, int W, int H) CalculatePopupBounds()
    {
        var (pw, ph) = MeasurePopupContent();

        var triggerRect = GetTriggerScreenRect();

        var pos = PopoverPositioner.Calculate(
            triggerRect, pw, ph, Placement, Offset, ShowArrow);

        _resolvedPlacement = pos.ResolvedPlacement;
        _arrowOffset = pos.ArrowOffset;

        // Expand HWND to include arrow region
        int x = pos.X, y = pos.Y, w = pw, h = ph;
        if (ShowArrow)
        {
            int ah = PopoverPositioner.ArrowHeight;
            bool isTop = _resolvedPlacement is PopoverPlacement.Top or PopoverPlacement.TopStart or PopoverPlacement.TopEnd;
            bool isBottom = _resolvedPlacement is PopoverPlacement.Bottom or PopoverPlacement.BottomStart or PopoverPlacement.BottomEnd;
            bool isLeft = _resolvedPlacement is PopoverPlacement.Left or PopoverPlacement.LeftStart or PopoverPlacement.LeftEnd;
            bool isRight = _resolvedPlacement is PopoverPlacement.Right or PopoverPlacement.RightStart or PopoverPlacement.RightEnd;

            if (isTop) h += ah;          // arrow extends below
            else if (isBottom) { y -= ah; h += ah; } // arrow extends above
            else if (isLeft) w += ah;    // arrow extends right
            else if (isRight) { x -= ah; w += ah; }  // arrow extends left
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

    private RECT GetTriggerScreenRect()
    {
        if (_target is null)
            return new RECT { Left = 0, Top = 0, Right = 100, Bottom = 30 };

        // For HWND controls, get the window rect directly
        if (_target.Handle != IntPtr.Zero)
        {
            NativeMethods.GetWindowRect(_target.Handle, out var rect);
            return rect;
        }

        // For visual-node controls, convert from local to screen coords
        var ownerWindow = _target.FindOwnerWindow();
        if (ownerWindow is null)
            return new RECT
            {
                Left = _target.X,
                Top = _target.Y,
                Right = _target.X + _target.Width,
                Bottom = _target.Y + _target.Height,
            };

        var pt = new POINT { X = _target.X, Y = _target.Y };
        NativeMethods.ClientToScreen(ownerWindow.Handle, ref pt);
        return new RECT
        {
            Left = pt.X,
            Top = pt.Y,
            Right = pt.X + _target.Width,
            Bottom = pt.Y + _target.Height,
        };
    }

    // ── Message handling ──

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeConstants.WM_ACTIVATE:
            {
                var activateState = unchecked((short)(long)wParam);
                if (activateState == NativeConstants.WA_INACTIVE)
                {
                    // Check if the click is on the target — suppress toggle to avoid open→close→open flicker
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
                }
                return IntPtr.Zero;
            }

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
        Target = null; // unsubscribes click
        base.OnDisposing();
    }

    // ── Layout ──

    public override Size MeasureOverride(Size available)
    {
        var (w, h) = MeasurePopupContent();
        return new Size(w, h);
    }
}
