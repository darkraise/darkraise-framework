namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Shared popup window used by both Menu (dropdown) and ContextMenu.
/// Renders menu items vertically with icon area, text, shortcut, and sub-popup support.
/// </summary>
internal class MenuPopup : Control
{
    private readonly List<MenuItem> _items;
    private readonly Action? _onDismiss;
    private int _highlightedIndex = -1;
    private MenuPopup? _subPopup;
    private MenuPopup? _parent; // null for the root popup (which owns mouse capture)
    private bool _dismissing; // re-entrancy guard on the root, set while tearing the chain down
    private D2DRenderTargetManager? _d2dManager;
    private Direct2DDrawingContext? _d2dContext;

    private MenuPopup Root => _parent is null ? this : _parent.Root;

    private const int IconAreaWidth = 28;
    private const int ShortcutPadding = 24;
    private const int ItemPaddingH = 8;
    private const int SeparatorHeight = 9;
    private const int MinItemWidth = 160;
    private const int HighlightMarginX = 4; // the rounded hover floats this far from each menu edge
    private const int HighlightInsetY = 2; // and this far from the row top/bottom

    public MenuPopup(List<MenuItem> items, Action? onDismiss)
    {
        _items = items;
        _onDismiss = onDismiss;
        UsesBoxModel = true;
    }

    protected override string GetWindowClassName() => "DarkraiseMenuPopup";

    protected override uint GetWindowStyle() => NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN;

    // WS_EX_NOACTIVATE: the menu never takes activation — the owner window keeps focus. Dismiss is
    // driven by mouse capture (an outside click), NOT by WM_ACTIVATE: an activation-based dismiss
    // fired instantly because opening the menu re-focuses the owner inside its own input handling.
    protected override uint GetWindowExStyle() =>
        NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;

    protected override uint GetExtraClassStyle() => NativeConstants.CS_DROPSHADOW;

    public void Show(int screenX, int screenY, IDrawingContext? measureContext = null)
    {
        var (w, h) = CalculateSize(measureContext);
        CreateHandleCore(IntPtr.Zero, screenX, screenY, w, h);

        // DWM anti-aliased rounded corners + themed border (Windows 11+), like Popover.
        int cornerPref = NativeConstants.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
        uint borderColor = (uint)(Tokens.Border.R | (Tokens.Border.G << 8) | (Tokens.Border.B << 16));
        NativeMethods.DwmSetWindowAttribute(Handle, NativeConstants.DWMWA_BORDER_COLOR, ref borderColor, sizeof(uint));

        // A popup HWND needs its OWN D2D render target. Without it WM_PAINT falls through to
        // DefWindowProc and the menu never draws — the "right-click shows nothing" bug. Created
        // before ShowWindow so the first paint has a target.
        _d2dManager = new D2DRenderTargetManager(Handle);
        _d2dManager.Create();
        _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext);

        // Show WITHOUT activating (like Popover): the owner keeps focus so there is no activation
        // thrash. The ROOT popup takes mouse capture so every click is routed here — inside clicks
        // select an item, outside clicks dismiss — and moves/clicks are dispatched across the
        // sub-menu chain by screen coordinate (see RouteMove/RouteClick).
        NativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            NativeConstants.SWP_SHOWWINDOW
                | NativeConstants.SWP_NOACTIVATE
                | NativeConstants.SWP_NOMOVE
                | NativeConstants.SWP_NOSIZE
                | NativeConstants.SWP_NOZORDER
        );

        if (_parent is null)
            NativeMethods.SetCapture(Handle);
    }

    public void CloseAll()
    {
        if (_parent is null)
            NativeMethods.ReleaseCapture();
        _subPopup?.CloseAll();
        _subPopup = null;
        _d2dContext?.Dispose();
        _d2dContext = null;
        _d2dManager?.Dispose();
        _d2dManager = null;
        DestroyHandle();
    }

    private void HandlePaint()
    {
        NativeMethods.BeginPaint(Handle, out var ps);
        NativeMethods.GetClientRect(Handle, out var clientRect);
        int w = clientRect.Width,
            h = clientRect.Height;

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
            var paintArgs = new PaintEventArgs(_d2dContext, new Layout.Rectangle(0, 0, w, h));
            OnPaint(paintArgs);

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

    private (int Width, int Height) CalculateSize(IDrawingContext? measureContext)
    {
        int itemHeight = Tokens.ControlHeight;
        int height = 2; // border top + bottom

        foreach (var item in _items)
            height += item.IsSeparator ? SeparatorHeight : itemHeight;

        // Size to the widest item. The popup is measured before its HWND exists,
        // so callers cannot pass a render context; without a windowless fallback
        // the width pinned to MinItemWidth and longer item labels were clipped.
        // Item text draws at FontWeightNormal / FontSizeMd (shortcut at FontSizeSm).
        int width = MinItemWidth;
        foreach (var item in _items)
        {
            if (item.IsSeparator)
                continue;

            var (textW, _) = measureContext is not null
                ? Renderer.MeasureText(measureContext, item.Text)
                : Renderer.MeasureText(item.Text);
            int itemWidth = IconAreaWidth + ItemPaddingH + (int)textW + ItemPaddingH;

            if (!string.IsNullOrEmpty(item.ShortcutText))
            {
                var (shortW, _) = measureContext is not null
                    ? Renderer.MeasureText(measureContext, item.ShortcutText, Tokens.FontSizeSm)
                    : Renderer.MeasureText(item.ShortcutText, Tokens.FontSizeSm);
                itemWidth += ShortcutPadding + (int)shortW;
            }

            if (item.HasChildren)
                itemWidth += 16; // sub-arrow

            width = Math.Max(width, itemWidth + ItemPaddingH);
        }

        return (width, height);
    }

    // ── Box model ──

    // No box-model shadow: it would extend outside the popup HWND and be clipped.
    // The popup's drop shadow comes from CS_DROPSHADOW (GetExtraClassStyle).
    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceOverlay,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
        };

    // ── Message routing ──

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        // Only the ROOT popup holds capture, so only it receives mouse messages; it routes them
        // across the whole chain by screen coordinate. Sub popups still get their own WM_PAINT.
        switch (msg)
        {
            case NativeConstants.WM_PAINT:
                HandlePaint();
                return IntPtr.Zero;

            case NativeConstants.WM_ERASEBKGND:
                return (IntPtr)1; // HandlePaint clears the whole client area

            case NativeConstants.WM_MOUSEMOVE:
                if (_parent is null)
                {
                    RouteMove();
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_LBUTTONDOWN:
            case NativeConstants.WM_RBUTTONDOWN:
                if (_parent is null)
                {
                    if (HitPopupAtCursor() is null)
                        Dismiss(); // clicked outside every popup in the chain
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_LBUTTONUP:
                if (_parent is null)
                {
                    RouteClick();
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_CAPTURECHANGED:
                // Capture lost (outside our teardown) — e.g. alt-tab — so close the menu.
                if (_parent is null && !_dismissing)
                    Dismiss();
                return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var itemHeight = Tokens.ControlHeight;
        var radius = Tokens.RadiusMd;

        // Clip to rounded interior to prevent item highlights from bleeding outside border
        var clipState = ctx.SaveState();
        using var clipPath = ctx.CreatePath();
        clipPath.AddRoundedRect(1, 1, w - 2, h - 2, Math.Max(radius - 1, 0));
        ctx.SetClipPath(clipPath);

        // Items
        int y = 1;
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];

            if (item.IsSeparator)
            {
                int sepY = y + SeparatorHeight / 2;
                ctx.DrawLine(ItemPaddingH, sepY, w - ItemPaddingH, sepY, Tokens.BorderSubtle);
                y += SeparatorHeight;
                continue;
            }

            bool isHighlighted = i == _highlightedIndex;
            var fgColor = item.IsEnabled ? Tokens.Foreground : Tokens.ForegroundSubtle;

            // Hover/highlight: an inset, rounded, non-accent fill (Surface3 reads against the
            // SurfaceOverlay menu background in both light and dark) — not a full-width accent bar.
            if (isHighlighted && item.IsEnabled)
                ctx.FillRoundedRect(
                    HighlightMarginX,
                    y + HighlightInsetY,
                    w - HighlightMarginX * 2,
                    itemHeight - HighlightInsetY * 2,
                    Tokens.RadiusSm,
                    Tokens.Surface3
                );

            // Icon
            if (item.Icon.HasValue)
            {
                var pathData = IconData.GetPathData(item.Icon.Value);
                if (pathData is not null)
                    DrawIcon(ctx, pathData, 4, y, itemHeight, fgColor);
            }

            // Text
            Renderer.DrawText(
                ctx,
                item.Text,
                fgColor,
                IconAreaWidth + ItemPaddingH,
                y,
                w - IconAreaWidth - ItemPaddingH * 2 - (item.HasChildren ? 16 : 0),
                itemHeight,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );

            // Shortcut text
            if (!string.IsNullOrEmpty(item.ShortcutText))
            {
                var shortcutColor = item.IsEnabled ? Tokens.ForegroundMuted : Tokens.ForegroundSubtle;

                Renderer.DrawText(
                    ctx,
                    item.ShortcutText,
                    shortcutColor,
                    IconAreaWidth + ItemPaddingH,
                    y,
                    w - IconAreaWidth - ItemPaddingH * 2 - (item.HasChildren ? 16 : 0),
                    itemHeight,
                    Tokens.FontSizeSm,
                    Tokens.FontWeightNormal,
                    hAlign: 2,
                    vAlign: 1
                ); // right-aligned
            }

            // Sub-menu arrow
            if (item.HasChildren)
            {
                const float arrowSize = 14f;
                float arrowCy = y + itemHeight / 2f;
                IconPainter.Stroke(
                    ctx,
                    IconKind.ChevronRight,
                    w - 12 - arrowSize / 2f,
                    arrowCy - arrowSize / 2f,
                    arrowSize,
                    fgColor
                );
            }

            y += itemHeight;
        }

        ctx.RestoreState(clipState);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND mode: paint box chrome manually (renderer doesn't run for popups), then items
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        var radius = style.Radius.Uniform;

        // Background + border
        if (style.Background.HasValue && style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(
                0,
                0,
                w,
                h,
                radius,
                style.Background.Value,
                style.BorderColor.Value,
                style.BorderWidth
            );
        else if (style.Background.HasValue)
            e.Context.FillRoundedRect(0, 0, w, h, radius, style.Background.Value);
        else if (style.BorderColor.HasValue)
            e.Context.DrawRoundedRect(0, 0, w, h, radius, style.BorderColor.Value);

        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
    }

    private void DrawIcon(IDrawingContext ctx, string pathData, int x, int y, int itemHeight, Color color)
    {
        float iconSize = 16f;
        float ix = x + (IconAreaWidth - iconSize) / 2f;
        float iy = y + (itemHeight - iconSize) / 2f;
        float scale = iconSize / 24f;

        var state = ctx.SaveState();
        ctx.Translate(ix, iy);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(path, color, 2f, lineCap: NativeConstants.LineCapRound, lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }

    // ── Mouse interaction (root owns capture; routes across the chain by screen coordinate) ──

    /// <summary>The deepest popup in the chain whose window contains the cursor, with the
    /// cursor's Y relative to that popup, or <c>null</c> when the cursor is outside every popup.</summary>
    private (MenuPopup Popup, int LocalY)? HitPopupAtCursor()
    {
        NativeMethods.GetCursorPos(out var pt);
        (MenuPopup, int)? result = null;
        for (MenuPopup? p = this; p is not null; p = p._subPopup)
        {
            if (p.Handle == IntPtr.Zero)
                continue;
            NativeMethods.GetWindowRect(p.Handle, out var r);
            if (pt.X >= r.Left && pt.X < r.Right && pt.Y >= r.Top && pt.Y < r.Bottom)
                result = (p, pt.Y - r.Top);
        }
        return result;
    }

    private void RouteMove()
    {
        var hit = HitPopupAtCursor();
        int cursorId = NativeConstants.IDC_ARROW;
        if (hit is { } h)
        {
            int idx = h.Popup.IndexFromY(h.LocalY);
            if (idx >= 0 && idx < h.Popup._items.Count && h.Popup._items[idx].IsEnabled && !h.Popup._items[idx].IsSeparator)
                cursorId = NativeConstants.IDC_HAND;
            h.Popup.UpdateHighlight(idx);
        }
        NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)cursorId));
    }

    private void RouteClick()
    {
        var hit = HitPopupAtCursor();
        if (hit is not { } h)
        {
            Dismiss(); // released outside every popup
            return;
        }

        int index = h.Popup.IndexFromY(h.LocalY);
        if (index < 0 || index >= h.Popup._items.Count)
            return;

        var item = h.Popup._items[index];
        if (item.IsSeparator || !item.IsEnabled || item.HasChildren)
            return;

        if (item.Command is { } cmd && cmd.CanExecute(item.CommandParameter))
            cmd.Execute(item.CommandParameter);
        Dismiss();
    }

    /// <summary>Move this popup's highlight to <paramref name="idx"/>, opening/closing its sub-menu.</summary>
    private void UpdateHighlight(int idx)
    {
        if (idx == _highlightedIndex)
            return;

        // Moving to a different item closes the sub-menu the previous item may have opened.
        if (_subPopup is not null)
        {
            _subPopup.CloseAll();
            _subPopup = null;
        }

        _highlightedIndex = idx;
        Invalidate();

        if (idx >= 0 && idx < _items.Count && _items[idx].HasChildren && _items[idx].IsEnabled)
            OpenSubPopup(idx);
    }

    private void Dismiss()
    {
        var root = Root;
        if (root._dismissing)
            return;
        root._dismissing = true;
        if (root._onDismiss is not null)
            root._onDismiss.Invoke();
        else
            root.CloseAll();
    }

    private void OpenSubPopup(int parentIndex)
    {
        if (Handle == IntPtr.Zero)
            return;

        var item = _items[parentIndex];
        if (!item.HasChildren)
            return;

        NativeMethods.GetWindowRect(Handle, out var popupRect);
        int itemY = ItemYFromIndex(parentIndex);

        _subPopup = new MenuPopup(item.Children, _onDismiss) { _parent = this };
        _subPopup.Show(popupRect.Right, popupRect.Top + itemY);
    }

    private int IndexFromY(int y)
    {
        var itemHeight = Tokens.ControlHeight;
        int currentY = 1;

        for (int i = 0; i < _items.Count; i++)
        {
            int h = _items[i].IsSeparator ? SeparatorHeight : itemHeight;
            if (y >= currentY && y < currentY + h)
                return _items[i].IsSeparator ? -1 : i;
            currentY += h;
        }

        return -1;
    }

    private int ItemYFromIndex(int index)
    {
        var itemHeight = Tokens.ControlHeight;
        int y = 1;

        for (int i = 0; i < index && i < _items.Count; i++)
            y += _items[i].IsSeparator ? SeparatorHeight : itemHeight;

        return y;
    }
}
