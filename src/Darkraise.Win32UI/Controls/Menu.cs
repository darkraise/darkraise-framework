namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Menu : Control
{
    public Menu()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    private int _highlightedIndex = -1;
    private MenuPopup? _openPopup;
    private int _openIndex = -1;

    private const int ItemPaddingH = 12;

    public List<MenuItem> Items { get; } = [];

    protected override string GetWindowClassName() => "DarkraiseMenu";

    // ── Box model ──

    protected override BoxStyle ComputeBoxStyle() => new() { Background = Tokens.SurfaceHeader };

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var h = (float)contentArea.Height;

        // Bottom border
        ctx.DrawLine(0, h - 1, contentArea.Width, h - 1, Tokens.BorderSubtle);

        // Items
        int x = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            var (textW, _) = Renderer.MeasureText(ctx, item.Text);
            int itemWidth = (int)textW + ItemPaddingH * 2;

            bool isHighlighted = i == _highlightedIndex || i == _openIndex;

            if (isHighlighted)
            {
                var fillColor = i == _openIndex ? Tokens.Primary.Base : Tokens.Surface3;
                ctx.FillRectangle(x, 0, itemWidth, h - 1, fillColor);
            }

            var textColor = i == _openIndex ? Tokens.Primary.Foreground : Tokens.Foreground;
            Renderer.DrawText(
                ctx,
                item.Text,
                textColor,
                x + ItemPaddingH,
                0,
                itemWidth - ItemPaddingH * 2,
                (int)h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );

            x += itemWidth;
        }
    }

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        int newHighlight = IndexFromX(x);
        Cursor = newHighlight >= 0 ? CursorType.Hand : CursorType.Arrow;
        if (newHighlight == _highlightedIndex)
            return;

        _highlightedIndex = newHighlight;
        Invalidate();

        // If a popup is already open, switch to the new item's popup
        if (_openPopup is not null && newHighlight >= 0 && newHighlight != _openIndex)
            OpenDropdown(newHighlight);
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_openPopup is null)
        {
            _highlightedIndex = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;

        int index = IndexFromX(x);
        if (index < 0 || index >= Items.Count)
            return;

        if (_openPopup is not null && _openIndex == index)
            CloseDropdown();
        else
            OpenDropdown(index);
    }

    private void OpenDropdown(int index)
    {
        if (index < 0 || index >= Items.Count)
            return;

        var item = Items[index];
        if (item.Children.Count == 0 && item.Command is null)
            return;

        // Close existing popup
        CloseDropdown();

        if (item.Children.Count == 0)
        {
            // No children, just execute the command
            if (item.Command is { } cmd && cmd.CanExecute(item.CommandParameter))
                cmd.Execute(item.CommandParameter);
            return;
        }

        // Calculate screen position of the item
        int itemX = GetItemX(index);
        var pt = new POINT { X = itemX, Y = Height };
        NativeMethods.ClientToScreen(Handle, ref pt);

        _openIndex = index;
        _openPopup = new MenuPopup(item.Children, CloseDropdown);
        _openPopup.Show(pt.X, pt.Y);

        Invalidate();
    }

    internal void CloseDropdown()
    {
        if (_openPopup is null)
            return;

        _openPopup.CloseAll();
        _openPopup = null;
        _openIndex = -1;
        _highlightedIndex = -1;
        Invalidate();
    }

    private int GetItemWidth(string text)
    {
        var measurer = new Graphics.Direct2D.DWriteTextMeasurer();
        var (textW, _) = measurer.MeasureText(text, Tokens.FontFamily, Tokens.FontSizeMd, 0);
        return (int)textW + ItemPaddingH * 2;
    }

    private int IndexFromX(int x)
    {
        if (Items.Count == 0)
            return -1;

        int currentX = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            int itemWidth = GetItemWidth(Items[i].Text);
            if (x >= currentX && x < currentX + itemWidth)
                return i;
            currentX += itemWidth;
        }

        return -1;
    }

    private int GetItemX(int index)
    {
        int x = 0;
        for (int i = 0; i < index && i < Items.Count; i++)
            x += GetItemWidth(Items[i].Text);
        return x;
    }

    // ── Layout ──

    public override Size MeasureOverride(Size available)
    {
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var w = Width > 0 ? Width : available.Width;
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
        _openPopup?.Invalidate();
    }
}
