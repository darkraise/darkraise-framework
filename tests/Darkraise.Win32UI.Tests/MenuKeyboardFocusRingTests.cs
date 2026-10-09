namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MenuKeyboardFocusRingTests
{
    public MenuKeyboardFocusRingTests() => ThemeManager.Initialize();

    private static Menu NewMenu(MenuItemStyle style = MenuItemStyle.Pill)
    {
        var menu = new Menu
        {
            Width = 320,
            Height = 32,
            ItemStyle = style,
        };
        foreach (var title in new[] { "File", "Edit" })
        {
            var top = new MenuItem { Text = title };
            top.Children.Add(new MenuItem { Text = "Item" });
            menu.Items.Add(top);
        }
        return menu;
    }

    private static int XInItem(Menu menu, int index)
    {
        int x = 2;
        for (int i = 0; i < index; i++)
            x += menu.GetItemWidthForTest(menu.Items[i].Text);
        return x;
    }

    private static RecordingDrawingContext Paint(Menu menu)
    {
        var ctx = new RecordingDrawingContext();
        menu.OnPaintContent(ctx, new Rectangle(0, 0, 320, 32));
        return ctx;
    }

    private static List<RecordingDrawingContext.RecordedRect> Rings(RecordingDrawingContext ctx) =>
        ctx.Rects.Where(r => r.Op == "DrawRoundedRect" && r.Color == ThemeManager.Current.BorderFocus).ToList();

    [Fact]
    public void KeyboardItem_WithFocusVisible_DrawsTheRingOnThePill()
    {
        var menu = NewMenu();
        menu.BeginKeyboardFocus();
        menu.IsFocusVisible = true;

        var ctx = Paint(menu);

        var ring = Assert.Single(Rings(ctx));
        Assert.Equal(2f, ring.X);
        Assert.Equal(4f, ring.Y);
        Assert.Equal(24f, ring.H);
        Assert.Equal(1f, ring.Thickness);
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "DrawRoundedRect" && r.X == 2f && r.Thickness == ThemeManager.Current.FocusHaloWidth
        );
    }

    [Fact]
    public void MouseHover_NeverDrawsTheRing()
    {
        var menu = NewMenu();
        menu.IsFocusVisible = true;
        menu.OnMouseMove(XInItem(menu, 1), 16);

        Assert.Empty(Rings(Paint(menu)));
    }

    [Fact]
    public void HoverOnAnotherItem_RingStaysOnTheKeyboardItem_AndBothFill()
    {
        var menu = NewMenu();
        menu.BeginKeyboardFocus();
        menu.IsFocusVisible = true;
        menu.OnMouseMove(XInItem(menu, 1), 16);

        var ctx = Paint(menu);

        Assert.Equal(2f, Assert.Single(Rings(ctx)).X);
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillRoundedRect"));
        Assert.Equal(0, menu.KeyboardIndexForTest);
        Assert.Equal(1, menu.HighlightedIndexForTest);
    }

    [Fact]
    public void MouseLeave_KeepsTheKeyboardRing()
    {
        var menu = NewMenu();
        menu.BeginKeyboardFocus();
        menu.IsFocusVisible = true;
        menu.OnMouseMove(XInItem(menu, 1), 16);
        menu.OnMouseLeave();

        Assert.Single(Rings(Paint(menu)));
    }

    [Fact]
    public void OpenDropdown_HidesTheBarRing()
    {
        var menu = NewMenu();
        menu.BeginKeyboardFocus();
        menu.IsFocusVisible = true;
        menu.SetOpenIndexForTest(0);

        Assert.Empty(Rings(Paint(menu)));
    }

    [Fact]
    public void ArrowOnAClickFocusedBar_MovesTheKeyboardItemAndShowsTheRing()
    {
        var menu = NewMenu();
        Assert.False(menu.IsFocusVisible);

        menu.OnKeyDown(VirtualKeys.Right);

        Assert.Equal(0, menu.KeyboardIndexForTest);
        Assert.True(menu.IsFocusVisible);
        Assert.Single(Rings(Paint(menu)));
    }

    [Fact]
    public void TabIn_RingsTheFirstItem_AndLostFocusClearsIt()
    {
        var menu = NewMenu();
        menu.IsFocusVisible = true;
        menu.OnGotFocus();
        Assert.Equal(0, menu.KeyboardIndexForTest);

        Assert.Single(Rings(Paint(menu)));

        menu.OnLostFocus();

        Assert.Equal(-1, menu.KeyboardIndexForTest);
    }

    [Fact]
    public void Strip_KeyboardItem_RingsTheFullSlot()
    {
        var menu = NewMenu(MenuItemStyle.Strip);
        menu.BeginKeyboardFocus();
        menu.IsFocusVisible = true;

        var ring = Assert.Single(Rings(Paint(menu)));

        Assert.Equal(0f, ring.X);
        Assert.Equal(0f, ring.Y);
        Assert.Equal(32f, ring.H);
        Assert.Equal(0f, ring.Radius);
    }

    [Fact]
    public void Down_OpensTheKeyboardItem_NotTheHoveredOne()
    {
        var menu = NewMenu();
        menu.BeginKeyboardFocus();
        menu.OnMouseMove(XInItem(menu, 1), 16);

        menu.OnKeyDown(VirtualKeys.Down);

        Assert.Equal(0, menu.OpenIndexForTest);
        menu.CloseDropdown();
    }

    [Fact]
    public void Ghost_KeyboardItem_RingsThePillShape()
    {
        var menu = NewMenu(MenuItemStyle.Ghost);
        menu.BeginKeyboardFocus();
        menu.IsFocusVisible = true;

        var ring = Assert.Single(Rings(Paint(menu)));

        Assert.Equal(2f, ring.X);
        Assert.Equal(4f, ring.Y);
    }
}
