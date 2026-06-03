namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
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

    private const int IconAreaWidth = 28;
    private const int ShortcutPadding = 24;
    private const int ItemPaddingH = 8;
    private const int SeparatorHeight = 9;
    private const int MinItemWidth = 160;

    public MenuPopup(List<MenuItem> items, Action? onDismiss)
    {
        _items = items;
        _onDismiss = onDismiss;
        UsesBoxModel = true;
    }

    protected override string GetWindowClassName() => "DarkraiseMenuPopup";

    protected override uint GetWindowStyle() => NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN;

    protected override uint GetWindowExStyle() =>
        NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;

    protected override uint GetExtraClassStyle() => NativeConstants.CS_DROPSHADOW;

    public void Show(int screenX, int screenY, IDrawingContext? measureContext = null)
    {
        var (w, h) = CalculateSize(measureContext);
        CreateHandleCore(IntPtr.Zero, screenX, screenY, w, h);
        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);
    }

    public void CloseAll()
    {
        _subPopup?.CloseAll();
        _subPopup = null;
        DestroyHandle();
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

            var (textW, _) =
                measureContext is not null ? Renderer.MeasureText(measureContext, item.Text) : Renderer.MeasureText(item.Text);
            int itemWidth = IconAreaWidth + ItemPaddingH + (int)textW + ItemPaddingH;

            if (!string.IsNullOrEmpty(item.ShortcutText))
            {
                var (shortW, _) =
                    measureContext is not null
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
        switch (msg)
        {
            case NativeConstants.WM_ACTIVATE:
            {
                var activateState = unchecked((short)(long)wParam);
                if (activateState == NativeConstants.WA_INACTIVE && _subPopup is null)
                    _onDismiss?.Invoke();
                return IntPtr.Zero;
            }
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
            var fgColor =
                !item.IsEnabled ? Tokens.ForegroundSubtle
                : isHighlighted ? Tokens.Primary.Foreground
                : Tokens.Foreground;

            // Highlight background
            if (isHighlighted && item.IsEnabled)
                ctx.FillRectangle(1, y, w - 2, itemHeight, Tokens.Primary.Base);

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
                var shortcutColor =
                    !item.IsEnabled ? Tokens.ForegroundSubtle
                    : isHighlighted ? Tokens.Primary.Foreground
                    : Tokens.ForegroundMuted;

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

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        int newHighlight = IndexFromY(y);
        Cursor =
            newHighlight >= 0
            && newHighlight < _items.Count
            && _items[newHighlight].IsEnabled
            && !_items[newHighlight].IsSeparator
                ? CursorType.Hand
                : CursorType.Arrow;

        if (newHighlight == _highlightedIndex)
            return;

        // Close existing sub-popup when moving to a different item
        if (_subPopup is not null)
        {
            _subPopup.CloseAll();
            _subPopup = null;
        }

        _highlightedIndex = newHighlight;
        Invalidate();

        // Open sub-popup for items with children
        if (newHighlight >= 0 && newHighlight < _items.Count)
        {
            var item = _items[newHighlight];
            if (item.HasChildren && item.IsEnabled)
                OpenSubPopup(newHighlight);
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();

        // Only clear highlight if no sub-popup is open
        if (_subPopup is null && _highlightedIndex != -1)
        {
            _highlightedIndex = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;

        int index = IndexFromY(y);
        if (index < 0 || index >= _items.Count)
            return;

        var item = _items[index];
        if (item.IsSeparator || !item.IsEnabled || item.HasChildren)
            return;

        // Execute command and dismiss
        if (item.Command is { } cmd && cmd.CanExecute(item.CommandParameter))
            cmd.Execute(item.CommandParameter);

        _onDismiss?.Invoke();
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

        _subPopup = new MenuPopup(item.Children, _onDismiss);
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
