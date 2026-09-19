namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MenuBarStyleTests
{
    public MenuBarStyleTests() => ThemeManager.Initialize();

    private static Menu NewMenu(MenuItemStyle style)
    {
        var menu = new Menu
        {
            Width = 320,
            Height = 32,
            ItemStyle = style,
        };
        menu.Items.Add(new MenuItem { Text = "File" });
        menu.Items.Add(new MenuItem { Text = "Edit" });
        return menu;
    }

    private static RecordingDrawingContext Paint(Menu menu, int height = 32)
    {
        var ctx = new RecordingDrawingContext();
        menu.OnPaintContent(ctx, new Rectangle(0, 0, 320, height));
        return ctx;
    }

    [Fact]
    public void Default_IsPill() => Assert.Equal(MenuItemStyle.Pill, new Menu().ItemStyle);

    [Fact]
    public void Pill_OpenItem_FillsTheInsetSlotAtRadiusSm()
    {
        var menu = NewMenu(MenuItemStyle.Strip);
        menu.SetOpenIndexForTest(0);
        var slot = Assert.Single(Paint(menu).Rects);

        menu.ItemStyle = MenuItemStyle.Pill;
        var pill = Assert.Single(Paint(menu).Rects);

        var tokens = ThemeManager.Current;
        Assert.Equal("FillRoundedRect", pill.Op);
        Assert.Equal(slot.X + 2, pill.X);
        Assert.Equal(4f, pill.Y);
        Assert.Equal(slot.W - 4, pill.W);
        Assert.Equal(24f, pill.H);
        Assert.Equal(MathF.Min(tokens.RadiusSm, 12f), pill.Radius);
        Assert.Equal(tokens.SelectionFill, pill.Color);
    }

    [Fact]
    public void Pill_Hover_FillsSurface3()
    {
        var menu = NewMenu(MenuItemStyle.Pill);
        menu.OnMouseMove(2, 2);

        var fill = Assert.Single(Paint(menu).Rects);

        Assert.Equal("FillRoundedRect", fill.Op);
        Assert.Equal(ThemeManager.Current.Surface3, fill.Color);
    }

    [Fact]
    public void Pill_Radius_FollowsTheRadiusAxis()
    {
        var before = ThemeManager.RadiusAxis;
        float sharp,
            pill;
        try
        {
            var menu = NewMenu(MenuItemStyle.Pill);
            menu.SetOpenIndexForTest(0);
            ThemeManager.SetRadius(Radius.Sharp);
            sharp = Assert.Single(Paint(menu).Rects).Radius;
            ThemeManager.SetRadius(Radius.Pill);
            pill = Assert.Single(Paint(menu).Rects).Radius;
        }
        finally
        {
            ThemeManager.SetRadius(before);
        }

        Assert.Equal(0f, sharp);
        Assert.Equal(10f, pill);
    }

    [Fact]
    public void Pill_ItemCornerRadius_OverridesRadiusSm()
    {
        var menu = NewMenu(MenuItemStyle.Pill);
        menu.ItemCornerRadius = 7;
        menu.SetOpenIndexForTest(0);

        Assert.Equal(7f, Assert.Single(Paint(menu).Rects).Radius);
    }

    [Fact]
    public void Pill_ShortBar_InsetIsAQuarterOfTheHeight()
    {
        var menu = NewMenu(MenuItemStyle.Pill);
        menu.SetOpenIndexForTest(0);

        var fill = Assert.Single(Paint(menu, height: 12).Rects);

        Assert.Equal(3f, fill.Y);
        Assert.Equal(6f, fill.H);
        Assert.Equal(MathF.Min(ThemeManager.Current.RadiusSm, 3f), fill.Radius);
    }

    [Fact]
    public void Strip_OpenItem_FillsTheFullSlotSquare()
    {
        var menu = NewMenu(MenuItemStyle.Strip);
        menu.SetOpenIndexForTest(0);

        var fill = Assert.Single(Paint(menu).Rects);

        Assert.Equal("FillRectangle", fill.Op);
        Assert.Equal(0f, fill.X);
        Assert.Equal(0f, fill.Y);
        Assert.Equal(32f, fill.H);
    }

    [Fact]
    public void Ghost_Hover_PaintsNoFill_AndBrightensTheLabel()
    {
        var menu = NewMenu(MenuItemStyle.Ghost);
        var tokens = ThemeManager.Current;

        var rest = Paint(menu);
        Assert.Empty(rest.Rects);
        Assert.Equal(tokens.ForegroundMuted, Assert.Single(rest.Texts, t => t.Text == "File").Color);

        menu.OnMouseMove(2, 2);
        var hovered = Paint(menu);
        Assert.Empty(hovered.Rects);
        Assert.Equal(tokens.Foreground, Assert.Single(hovered.Texts, t => t.Text == "File").Color);
    }

    [Fact]
    public void Ghost_OpenItem_DrawsOneAccentUnderline()
    {
        var menu = NewMenu(MenuItemStyle.Ghost);
        menu.SetOpenIndexForTest(0);

        var line = Assert.Single(Paint(menu).Rects);

        Assert.Equal("FillRectangle", line.Op);
        Assert.Equal(2f, line.H);
        Assert.Equal(ThemeManager.Current.Primary.Base, line.Color);
        Assert.Equal(32f - 4f, line.Y + line.H);
    }
}
