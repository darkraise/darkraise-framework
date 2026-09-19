namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MenuBarSelectionTests
{
    public MenuBarSelectionTests() => ThemeManager.Initialize();

    private const int Alt = 0x12;

    private static MenuItem Parent(string text, bool enabled = true)
    {
        var item = new MenuItem { Text = text, IsEnabled = enabled };
        item.Children.Add(new MenuItem { Text = "Item" });
        return item;
    }

    private static Menu NewMenu(params MenuItem[] items)
    {
        var menu = new Menu { Width = 400, Height = 32 };
        foreach (var item in items.Length > 0 ? items : [Parent("File"), Parent("Edit"), Parent("View")])
            menu.Items.Add(item);
        return menu;
    }

    private static (Window Window, Menu Menu, TextBox Editor, InputRouter Router) Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var menu = NewMenu();
        var editor = new TextBox { Width = 200, Height = 24 };
        window.Add(menu);
        window.Add(editor);
        editor.OwnerWindow = window;
        editor.IsVisualNode = true;
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.SetFocus(editor);
        return (window, menu, editor, router);
    }

    private static void TapAlt(InputRouter router)
    {
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);
        router.HandleSystemKeyUp(Alt);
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
        menu.OnPaintContent(ctx, new Rectangle(0, 0, 400, 32));
        return ctx;
    }

    private static List<RecordingDrawingContext.RecordedRect> Fills(RecordingDrawingContext ctx) =>
        ctx.Rects.Where(r => r.Op == "FillRoundedRect").ToList();

    private static List<RecordingDrawingContext.RecordedRect> Rings(RecordingDrawingContext ctx) =>
        ctx.Rects.Where(r => r.Op == "DrawRoundedRect" && r.Color == ThemeManager.Current.BorderFocus).ToList();

    // ── Keyboard selection follows the open dropdown ──

    [Fact]
    public void MouseOpen_OnAnotherItem_MovesTheSelection_SingleFill()
    {
        var menu = NewMenu();
        menu.BeginKeyboardFocus();
        menu.IsFocusVisible = true;

        menu.OnMouseDown(MouseButton.Left, XInItem(menu, 1), 16);

        Assert.Equal(1, menu.OpenIndexForTest);
        Assert.Equal(1, menu.KeyboardIndexForTest);
        var ctx = Paint(menu);
        Assert.Single(Fills(ctx));
        Assert.Empty(Rings(ctx));
    }

    [Fact]
    public void KeyboardHop_KeepsSelectionOnTheOpenItem()
    {
        var menu = NewMenu();
        menu.BeginKeyboardFocus();
        menu.OnKeyDown(VirtualKeys.Down);

        menu.OnKeyDown(VirtualKeys.Right);

        Assert.Equal(1, menu.OpenIndexForTest);
        Assert.Equal(1, menu.KeyboardIndexForTest);
    }

    [Fact]
    public void Escape_AfterMouseOpen_ReturnsTheRingToTheOpenItem()
    {
        var menu = NewMenu();
        menu.OnMouseDown(MouseButton.Left, XInItem(menu, 1), 16);

        menu.OpenPopupForTest!.DismissForEscapeForTest();

        Assert.False(menu.IsDropdownOpenForTest);
        Assert.Equal(1, menu.KeyboardIndexForTest);
        Assert.True(menu.IsFocusVisible);
        var ctx = Paint(menu);
        var ring = Assert.Single(Rings(ctx));
        // Paint measures through the drawing context, so the expected x does too.
        int fileWidth = menu.ItemWidthForTest(
            ctx.MeasureText("File", ThemeManager.Current.FontFamily, ThemeManager.Current.FontSizeMd, 0).Width
        );
        Assert.Equal(fileWidth + 2, (int)ring.X);
    }

    [Fact]
    public void OutsideDismiss_DropsTheSelection()
    {
        var menu = NewMenu();
        menu.IsFocused = true;
        menu.OpenDropdownForTest(0, highlightFirst: true);

        menu.OpenPopupForTest!.DismissForTest();

        Assert.Equal(-1, menu.KeyboardIndexForTest);
        Assert.Empty(Fills(Paint(menu)));
    }

    [Fact]
    public void MouseToggleClose_DropsTheSelection()
    {
        var menu = NewMenu();
        menu.IsFocused = true;
        menu.OnMouseDown(MouseButton.Left, XInItem(menu, 0), 16);

        menu.OnMouseDown(MouseButton.Left, XInItem(menu, 0), 16);

        Assert.False(menu.IsDropdownOpenForTest);
        Assert.Equal(-1, menu.KeyboardIndexForTest);
        Assert.Empty(Fills(Paint(menu)));
    }

    // ── Menu mode ends with the dropdown ──

    [Fact]
    public void RunningACommand_EndsMenuMode_AndRestoresFocus()
    {
        var (_, menu, editor, router) = Wire();
        TapAlt(router);
        menu.OnKeyDown(VirtualKeys.Down);

        menu.OpenPopupForTest!.ActivateIndexForTest(0);

        Assert.False(router.IsMenuBarActive);
        Assert.Same(editor, router.FocusedControl);
        Assert.Equal(-1, menu.KeyboardIndexForTest);
    }

    [Fact]
    public void OutsideDismiss_EndsMenuMode()
    {
        var (_, menu, editor, router) = Wire();
        TapAlt(router);
        menu.OnKeyDown(VirtualKeys.Down);

        menu.OpenPopupForTest!.DismissForTest();

        Assert.False(router.IsMenuBarActive);
        Assert.Same(editor, router.FocusedControl);
    }

    [Fact]
    public void Escape_FromDropdown_StaysInMenuMode()
    {
        var (_, menu, _, router) = Wire();
        TapAlt(router);
        menu.OnKeyDown(VirtualKeys.Right);
        menu.OnKeyDown(VirtualKeys.Down);

        menu.OpenPopupForTest!.DismissForEscapeForTest();

        Assert.True(router.IsMenuBarActive);
        Assert.Same(menu, router.FocusedControl);
        Assert.Equal(1, menu.KeyboardIndexForTest);
    }

    [Fact]
    public void KeyboardHop_StaysInMenuMode()
    {
        var (_, menu, _, router) = Wire();
        TapAlt(router);
        menu.OnKeyDown(VirtualKeys.Down);

        menu.OnKeyDown(VirtualKeys.Right);

        Assert.True(router.IsMenuBarActive);
        Assert.True(menu.IsDropdownOpenForTest);
    }

    // ── Disabled top-level items are inert ──

    [Fact]
    public void DisabledItem_Click_DoesNotOpen_AndKeepsTheSelection()
    {
        var menu = NewMenu(Parent("File"), Parent("Edit", enabled: false), Parent("View"));
        menu.BeginKeyboardFocus();

        menu.OnMouseDown(MouseButton.Left, XInItem(menu, 1), 16);

        Assert.False(menu.IsDropdownOpenForTest);
        Assert.Equal(0, menu.KeyboardIndexForTest);
    }

    [Fact]
    public void DisabledItem_OpenDropdown_IsRefused()
    {
        var menu = NewMenu(Parent("File"), Parent("Edit", enabled: false));

        menu.OpenDropdownForTest(1, highlightFirst: true);

        Assert.False(menu.IsDropdownOpenForTest);
        Assert.Equal(-1, menu.OpenIndexForTest);
    }

    [Fact]
    public void DisabledItem_Hover_NoFill_ArrowCursor()
    {
        var menu = NewMenu(Parent("File"), Parent("Edit", enabled: false));

        menu.OnMouseMove(XInItem(menu, 1), 16);

        Assert.Equal(-1, menu.HighlightedIndexForTest);
        Assert.Equal(CursorType.Arrow, menu.Cursor);
        Assert.Empty(Fills(Paint(menu)));
    }

    [Theory]
    [InlineData(MenuItemStyle.Pill)]
    [InlineData(MenuItemStyle.Strip)]
    [InlineData(MenuItemStyle.Ghost)]
    public void DisabledItem_PaintsASubtleLabel(MenuItemStyle style)
    {
        var menu = NewMenu(Parent("File"), Parent("Edit", enabled: false));
        menu.ItemStyle = style;

        var ctx = Paint(menu);

        var label = Assert.Single(ctx.Texts, t => t.Text == "Edit");
        Assert.Equal(ThemeManager.Current.ForegroundSubtle, label.Color);
    }
}
