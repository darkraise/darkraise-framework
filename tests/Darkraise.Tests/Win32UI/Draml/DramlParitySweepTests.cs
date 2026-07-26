namespace Darkraise.Tests.Win32UI.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Covers the attributes and child slots added by the T-7.1 registry parity sweep — properties that were
/// fully implemented on their controls but had no markup path, so a .draml author could not reach them.
/// </summary>
[Collection("ThemeManager")]
public class DramlParitySweepTests
{
    public DramlParitySweepTests() => ThemeManager.Initialize();

    [Fact]
    public void Menu_CustomizationKnobs_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Menu BackgroundColor="#102030" ItemPadding="14" ItemCornerRadius="6"
                    ItemHoverFill="#405060" ItemOpenFill="#708090">
                <Item Text="File" />
              </Menu>
            </View>
            """
        );

        var menu = Assert.IsType<Menu>(view.Root);
        Assert.Equal(new Darkraise.Win32UI.Graphics.Color(0x10, 0x20, 0x30), menu.BackgroundColor);
        Assert.Equal(14, menu.ItemPadding);
        Assert.Equal(6, menu.ItemCornerRadius);
        Assert.Equal(new Darkraise.Win32UI.Graphics.Color(0x40, 0x50, 0x60), menu.ItemHoverFill);
        Assert.Equal(new Darkraise.Win32UI.Graphics.Color(0x70, 0x80, 0x90), menu.ItemOpenFill);
    }

    [Fact]
    public void Menu_WithoutOverrides_KeepsThemeDefaults()
    {
        var view = DramlView.Parse("""<View><Menu><Item Text="File" /></Menu></View>""");

        var menu = Assert.IsType<Menu>(view.Root);
        Assert.Null(menu.BackgroundColor);
        Assert.Null(menu.ItemPadding);
        Assert.Null(menu.ItemCornerRadius);
    }

    [Fact]
    public void Button_FullWidth_Applies()
    {
        // Asserts the non-default value: FullWidth defaults to false, so a "false" attribute would
        // pass with the setter entirely unwired.
        var view = DramlView.Parse("""<View><Button Text="OK" FullWidth="true" /></View>""");

        Assert.True(Assert.IsType<Button>(view.Root).FullWidth);
    }

    [Fact]
    public void Swap_Color_Applies()
    {
        var view = DramlView.Parse("""<View><Swap Color="Destructive" /></View>""");

        Assert.Equal(ThemeColor.Destructive, Assert.IsType<Swap>(view.Root).Color);
    }

    [Fact]
    public void TreeView_SelectionAxes_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <TreeView SelectionStyle="LeftIndicator" SelectionVariant="Success">
                <Node Text="A" />
              </TreeView>
            </View>
            """
        );

        var tree = Assert.IsType<TreeView>(view.Root);
        Assert.Equal(TreeSelectionStyle.LeftIndicator, tree.SelectionStyle);
        Assert.Equal(SemanticVariant.Success, tree.SelectionVariant);
    }

    [Fact]
    public void DataGrid_ShowSelectionBorder_Applies()
    {
        var view = DramlView.Parse("""<View><DataGrid ShowSelectionBorder="false" /></View>""");

        Assert.False(Assert.IsType<DataGrid>(view.Root).ShowSelectionBorder);
    }

    [Fact]
    public void Calendar_TodaySelectsDate_Applies()
    {
        var view = DramlView.Parse("""<View><Calendar TodaySelectsDate="true" /></View>""");

        Assert.True(Assert.IsType<Calendar>(view.Root).TodaySelectsDate);
    }

    [Fact]
    public void Marquee_PauseOnHoverAndContentSlot_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Marquee Text="fallback" PauseOnHover="true">
                <Content>
                  <Label Text="scrolled" />
                </Content>
              </Marquee>
            </View>
            """
        );

        var marquee = Assert.IsType<Marquee>(view.Root);
        Assert.True(marquee.PauseOnHover);
        Assert.Equal("scrolled", Assert.IsType<Label>(marquee.Content).Text);
    }

    [Fact]
    public void AlertDialog_BadgeContentSlot_Applies()
    {
        var view = DramlView.Parse(
            """
            <View>
              <AlertDialog Title="Delete?" Message="This cannot be undone.">
                <BadgeContent>
                  <Icon Kind="Trash2" />
                </BadgeContent>
              </AlertDialog>
            </View>
            """
        );

        var dialog = Assert.IsType<AlertDialog>(view.Root);
        Assert.Equal(IconKind.Trash2, Assert.IsType<Icon>(dialog.BadgeContent).Kind);
    }
}
