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
        // HWND mode: paint box chrome manually (renderer doesn't run for popups), then content
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        var radius = style.Radius.Uniform;

        // Background + border
        if (style.Background.HasValue && style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(0, 0, w, h, radius,
                style.Background.Value, style.BorderColor.Value, style.BorderWidth);
        else if (style.Background.HasValue)
            e.Context.FillRoundedRect(0, 0, w, h, radius, style.Background.Value);
        else if (style.BorderColor.HasValue)
            e.Context.DrawRoundedRect(0, 0, w, h, radius, style.BorderColor.Value);

        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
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
            // Arrow below the popover, pointing down
            float ax = _arrowOffset - aw / 2f;
            float ay = Height - 1f;
            path.MoveTo(ax, ay);
            path.LineTo(ax + aw / 2f, ay + ah);
            path.LineTo(ax + aw, ay);
            path.CloseFigure();
        }
        else if (isBottom)
        {
            // Arrow above the popover, pointing up
            float ax = _arrowOffset - aw / 2f;
            float ay = 1f;
            path.MoveTo(ax, ay);
            path.LineTo(ax + aw / 2f, ay - ah);
            path.LineTo(ax + aw, ay);
            path.CloseFigure();
        }
        else if (isLeft)
        {
            // Arrow to the right of the popover, pointing right
            float ax = Width - 1f;
            float ay = _arrowOffset - aw / 2f;
            path.MoveTo(ax, ay);
            path.LineTo(ax + ah, ay + aw / 2f);
            path.LineTo(ax, ay + aw);
            path.CloseFigure();
        }
        else if (isRight)
        {
            // Arrow to the left of the popover, pointing left
            float ax = 1f;
            float ay = _arrowOffset - aw / 2f;
            path.MoveTo(ax, ay);
            path.LineTo(ax - ah, ay + aw / 2f);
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
            Content.IsVisualNode = true;
            Content.OwnerWindow = FindOwnerWindow();
            Content.ArrangeOverride(new Layout.Rectangle(
                Tokens.SpacingMd, Tokens.SpacingMd,
                w - Tokens.SpacingMd * 2, h - Tokens.SpacingMd * 2));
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
            Content.Parent = null;
            Content.IsVisualNode = false;
            Content.OwnerWindow = null;
        }

        DestroyHandle();

        // Return focus to target
        if (_target?.Handle != IntPtr.Zero)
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

        return (pos.X, pos.Y, pw, ph);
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
