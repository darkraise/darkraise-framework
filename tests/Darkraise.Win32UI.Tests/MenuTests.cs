namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LP = Darkraise.Win32UI.Controls.LayoutPrimitives;

[Collection("ThemeManager")]
public class MenuTests
{
    public MenuTests() => ThemeManager.Initialize();

    [Fact]
    public void DropdownPosition_DerivesFromMenuTreePosition_NotTheZeroHandle()
    {
        var menu = new Menu { Width = 320 };
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Items.Add(new MenuItem { Text = "Edit" });

        // Nest the menu below other content so its arranged Y is non-zero.
        var stack = new LP.StackPanel { Gap = LP.StackGap.None };
        stack.Add(new Panel { Height = 120 });
        stack.Add(menu);
        var root = new Panel { Width = 400, Height = 400 };
        root.Add(stack);
        root.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(root);
        root.ArrangeOverride(new Rectangle(0, 0, 400, 400));

        // With no HWND ancestor in the test tree, ToScreen returns the accumulated tree
        // position — which must reflect the menu's real Y (it sits below the 120px filler),
        // not the (0,0) the old ClientToScreen(Handle=0) produced.
        var (_, y) = menu.DropdownPointForTest(0);
        Assert.True(y >= 120, $"dropdown Y should be below the menu bar, was {y}");

        // The Edit item's dropdown opens further right than the File item's.
        Assert.True(menu.DropdownPointForTest(1).X > menu.DropdownPointForTest(0).X);
    }

    // ── Hug honesty (§13.1, Task 6.6): unbounded measure reports the real item-width sum ──

    [Fact]
    public void Unbounded_ReportsSumOfItemWidths()
    {
        var menu = new Menu();
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Items.Add(new MenuItem { Text = "Edit" });
        menu.Items.Add(new MenuItem { Text = "View" });

        var size = menu.MeasureOverride(new Size(int.MaxValue, 200));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");

        // Mirrors Menu.GetItemWidth's own measurement (ItemPaddingH => ItemPadding ?? Tokens.SpacingMd).
        var measurer = Darkraise.Win32UI.Graphics.Direct2D.DWriteTextMeasurer.Instance;
        var tokens = ThemeManager.Current;
        int itemPaddingH = tokens.SpacingMd;
        int expected = 0;
        foreach (var item in menu.Items)
        {
            var (tw, _) = measurer.MeasureText(item.Text, tokens.FontFamily, tokens.FontSizeMd, 0);
            expected += (int)tw + itemPaddingH * 2;
        }

        Assert.Equal(expected, size.Width);
    }

    // ── Single-authority width formula (T-6.24 fix round finding 1): OnPaintContent and
    // GetItemWidth measure text through different backends but must apply the identical
    // ItemWidthFor formula to whichever width each backend reports ──

    [Fact]
    public void GetItemWidth_AndPaintedWidth_BothRouteThroughTheSharedWidthFormula()
    {
        // GetItemWidth uses real DWrite; OnPaintContent uses the drawing context's own MeasureText
        // (RecordingDrawingContext's fixed text.Length * fontSize * 0.6f fake), so the two numbers
        // legitimately differ. What must NOT differ is the formula each applies on top of its own
        // measured width — feeding each backend's own measured width through the shared
        // ItemWidthForTest helper must reproduce exactly what GetItemWidth/OnPaintContent themselves
        // computed. A future edit that adds a term to only one of the two call sites (an icon
        // gutter, a chevron, a height floor) breaks this without touching either assertion below.
        var menu = new Menu
        {
            Width = 320,
            Height = 32,
            ItemPadding = 40,
            ItemStyle = MenuItemStyle.Strip,
        };
        var item = new MenuItem { Text = "File" };
        menu.Items.Add(item);
        menu.SetOpenIndexForTest(0); // force the highlight fill to be recorded

        var measurer = Darkraise.Win32UI.Graphics.Direct2D.DWriteTextMeasurer.Instance;
        var tokens = ThemeManager.Current;
        var (hitTextWidth, _) = measurer.MeasureText(item.Text, tokens.FontFamily, tokens.FontSizeMd, 0);
        Assert.Equal(menu.ItemWidthForTest(hitTextWidth), menu.GetItemWidthForTest(item.Text));

        var ctx = new RecordingDrawingContext();
        menu.OnPaintContent(ctx, new Rectangle(0, 0, 320, 32));
        float paintTextWidth = item.Text.Length * tokens.FontSizeMd * 0.6f;
        Assert.Equal(menu.ItemWidthForTest(paintTextWidth), Assert.Single(ctx.Rects).W);
    }

    [Fact]
    public void Bounded_ReportsAvailableWidth()
    {
        var menu = new Menu();
        menu.Items.Add(new MenuItem { Text = "File" });
        Assert.Equal(320, menu.MeasureOverride(new Size(320, 200)).Width);
    }

    // ── FW-3 (showcase stage 3): a menu hosted in the WindowTitleBar content slot must not
    // paint its own strip chrome over the caption fill ──

    [Fact]
    public void StandaloneMenu_KeepsItsStripChrome()
    {
        var menu = new Menu();
        var style = menu.CurrentBoxStyle;

        Assert.Equal(ThemeManager.Current.SurfaceHeader, style.Background);
        Assert.Equal(ThemeManager.Current.BorderSubtle, style.BorderColor);
        Assert.Equal(1f, style.BorderThickness!.Value.Bottom);
    }

    [Fact]
    public void ChromelessMenu_PaintsNoFillAndNoBottomSeparator()
    {
        var menu = new Menu { ShowChrome = false };
        var style = menu.CurrentBoxStyle;

        Assert.Null(style.Background);
        Assert.True(style.BorderThickness is null || style.BorderThickness.Value.IsZero);
    }

    [Fact]
    public void TogglingChrome_InvalidatesTheCachedBoxStyle()
    {
        var menu = new Menu();
        Assert.NotNull(menu.CurrentBoxStyle.Background);

        menu.ShowChrome = false;

        Assert.Null(menu.CurrentBoxStyle.Background);
    }

    [Fact]
    public void DropdownOpening_LetsTheHostRefreshRowsBeforeThePopupIsBuilt()
    {
        var undo = new MenuItem { Text = "Undo", IsEnabled = false };
        var edit = new MenuItem { Text = "Edit" };
        edit.Children.Add(undo);
        var menu = new Menu { Width = 320 };
        menu.Items.Add(edit);

        MenuItem? raisedFor = null;
        bool openWhenRaised = true;
        menu.DropdownOpening += item =>
        {
            raisedFor = item;
            openWhenRaised = menu.IsDropdownOpenForTest;
            undo.IsEnabled = true;
        };

        menu.OpenDropdownForTest(0);

        Assert.Same(edit, raisedFor);
        Assert.False(openWhenRaised);
        Assert.True(menu.IsDropdownOpenForTest);
        Assert.True(undo.IsEnabled);
    }

    [Fact]
    public void DropdownOpening_IsNotRaisedForAChildlessItem()
    {
        var menu = new Menu { Width = 320 };
        menu.Items.Add(new MenuItem { Text = "Run", Command = new Darkraise.Mvvm.RelayCommand(() => { }) });
        int raised = 0;
        menu.DropdownOpening += _ => raised++;

        menu.OpenDropdownForTest(0);

        Assert.Equal(0, raised);
    }
}
