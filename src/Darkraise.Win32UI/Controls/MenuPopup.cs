namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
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
    }

    protected override string GetWindowClassName() => "DarkraiseMenuPopup";

    protected override uint GetWindowStyle() =>
        NativeConstants.WS_POPUP | NativeConstants.WS_CLIPCHILDREN;

    protected override uint GetWindowExStyle() =>
        NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_NOACTIVATE;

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

        // Estimate width: measure text if possible, otherwise use minimum
        int width = MinItemWidth;
        if (measureContext is not null)
        {
            foreach (var item in _items)
            {
                if (item.IsSeparator) continue;

                var (textW, _) = Renderer.MeasureText(measureContext, item.Text);
                int itemWidth = IconAreaWidth + ItemPaddingH + (int)textW + ItemPaddingH;

                if (!string.IsNullOrEmpty(item.ShortcutText))
                {
                    var (shortW, _) = Renderer.MeasureText(measureContext, item.ShortcutText, Tokens.FontSizeSm);
                    itemWidth += ShortcutPadding + (int)shortW;
                }

                if (item.HasChildren)
                    itemWidth += 16; // sub-arrow

                width = Math.Max(width, itemWidth + ItemPaddingH);
            }
        }

        return (width, height);
    }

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

    protected internal override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        var itemHeight = Tokens.ControlHeight;

        // Background
        e.Context.FillRectangle(0, 0, w, h, Tokens.Surface1);

        // Border
        e.Context.DrawRectangle(0, 0, w, h, Tokens.Border);

        // Items
        int y = 1;
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];

            if (item.IsSeparator)
            {
                int sepY = y + SeparatorHeight / 2;
                e.Context.DrawLine(ItemPaddingH, sepY, w - ItemPaddingH, sepY, Tokens.Border);
                y += SeparatorHeight;
                continue;
            }

            bool isHighlighted = i == _highlightedIndex;
            var fgColor = !item.IsEnabled ? Tokens.ForegroundSubtle
                : isHighlighted ? Tokens.Primary.Foreground
                : Tokens.Foreground;

            // Highlight background
            if (isHighlighted && item.IsEnabled)
                e.Context.FillRectangle(1, y, w - 2, itemHeight, Tokens.Primary.Base);

            // Icon
            if (item.Icon.HasValue)
            {
                var pathData = IconData.GetPathData(item.Icon.Value);
                if (pathData is not null)
                    DrawIcon(e.Context, pathData, 4, y, itemHeight, fgColor);
            }

            // Text
            Renderer.DrawText(e.Context, item.Text, fgColor,
                IconAreaWidth + ItemPaddingH, y, w - IconAreaWidth - ItemPaddingH * 2 - (item.HasChildren ? 16 : 0), itemHeight,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);

            // Shortcut text
            if (!string.IsNullOrEmpty(item.ShortcutText))
            {
                var shortcutColor = !item.IsEnabled ? Tokens.ForegroundSubtle
                    : isHighlighted ? Tokens.Primary.Foreground
                    : Tokens.ForegroundMuted;

                Renderer.DrawText(e.Context, item.ShortcutText, shortcutColor,
                    IconAreaWidth + ItemPaddingH, y, w - IconAreaWidth - ItemPaddingH * 2 - (item.HasChildren ? 16 : 0), itemHeight,
                    Tokens.FontSizeSm, Tokens.FontWeightNormal,
                    hAlign: 2, vAlign: 1); // right-aligned
            }

            // Sub-menu arrow
            if (item.HasChildren)
            {
                float arrowX = w - 12;
                float arrowCy = y + itemHeight / 2f;
                float arrowSize = 3f;
                e.Context.DrawLine(arrowX - arrowSize, arrowCy - arrowSize, arrowX, arrowCy, fgColor, 1.5f);
                e.Context.DrawLine(arrowX, arrowCy, arrowX - arrowSize, arrowCy + arrowSize, fgColor, 1.5f);
            }

            y += itemHeight;
        }
    }

    private void DrawIcon(IDrawingContext ctx, string pathData, int x, int y, int itemHeight, Color color)
    {
        float iconSize = 16f;
        float ix = x + (IconAreaWidth - iconSize) / 2f;
        float iy = y + (itemHeight - iconSize) / 2f;
        float scale = iconSize / 24f;

        var state = ctx.SaveState();
        ctx.Translate(ix, iy);
        ctx.Scale(scale, scale);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData);
        ctx.StrokePath(path, color, 2f / scale,
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        int newHighlight = IndexFromY(y);
        if (newHighlight == _highlightedIndex) return;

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
        if (button != MouseButton.Left) return;

        int index = IndexFromY(y);
        if (index < 0 || index >= _items.Count) return;

        var item = _items[index];
        if (item.IsSeparator || !item.IsEnabled || item.HasChildren) return;

        // Execute command and dismiss
        if (item.Command is { } cmd && cmd.CanExecute(item.CommandParameter))
            cmd.Execute(item.CommandParameter);

        _onDismiss?.Invoke();
    }

    private void OpenSubPopup(int parentIndex)
    {
        if (Handle == IntPtr.Zero) return;

        var item = _items[parentIndex];
        if (!item.HasChildren) return;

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
