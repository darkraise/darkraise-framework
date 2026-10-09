namespace Darkraise.Win32UI.Tests.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlTierCG2Tests
{
    public DramlTierCG2Tests() => ThemeManager.Initialize();

    // ── Drawer ──

    [Fact]
    public void Drawer_ScalarProps_And_ContentSlot_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Drawer Side="Left" Extent="300" ShowCloseButton="false" IsOpen="false">
                <Content>
                  <Label Text="Filters" />
                </Content>
              </Drawer>
            </View>
            """
        );

        var drawer = Assert.IsType<Drawer>(view.Root);
        Assert.Equal(Drawer.DrawerSide.Left, drawer.Side);
        Assert.Equal(300, drawer.Extent);
        Assert.False(drawer.ShowCloseButton);
        Assert.False(drawer.IsOpen);
        Assert.NotNull(drawer.Content);
        Assert.IsType<Label>(drawer.Content);
    }

    [Fact]
    public void Drawer_HeaderAndFooterSlots_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Drawer Extent="320">
                <Header>
                  <Label Text="Filters" />
                </Header>
                <Content>
                  <Label Text="Body" />
                </Content>
                <Footer>
                  <Button Text="Apply" />
                </Footer>
              </Drawer>
            </View>
            """
        );

        var drawer = Assert.IsType<Drawer>(view.Root);
        Assert.IsType<Label>(drawer.Header);
        Assert.IsType<Label>(drawer.Content);
        Assert.IsType<Button>(drawer.Footer);
    }

    // ── Sheet (Drawer subclass; bottom-anchored by default) ──

    [Fact]
    public void Sheet_ScalarProps_And_ContentSlot_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Sheet Extent="500" Dismissible="false">
                <Content>
                  <Label Text="Sheet body" />
                </Content>
              </Sheet>
            </View>
            """
        );

        var sheet = Assert.IsType<Sheet>(view.Root);
        Assert.Equal(Drawer.DrawerSide.Bottom, sheet.Side); // constructor default
        Assert.Equal(500, sheet.Extent);
        Assert.False(sheet.Dismissible);
        Assert.NotNull(sheet.Content);
    }

    [Fact]
    public void Sheet_HeaderAndFooterSlots_Parse()
    {
        // Sheet inherits Drawer's Header/Footer slots — verify the inherited wiring resolves each to
        // the right property. Teeth: if a slot were mis-wired to .Content (a copy-paste slip), the
        // matching Assert below would see a null Header/Footer and fail.
        var view = DramlView.Parse(
            """
            <View>
              <Sheet Extent="480">
                <Header>
                  <Label Text="Share" />
                </Header>
                <Content>
                  <Label Text="Body" />
                </Content>
                <Footer>
                  <Button Text="Send" />
                </Footer>
              </Sheet>
            </View>
            """
        );

        var sheet = Assert.IsType<Sheet>(view.Root);
        Assert.IsType<Label>(sheet.Header);
        Assert.IsType<Label>(sheet.Content);
        Assert.IsType<Button>(sheet.Footer);
    }

    // ── Popover ──

    [Fact]
    public void Popover_ScalarProps_And_ContentSlot_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Popover Placement="Right" Offset="12" DismissOnTriggerClick="false">
                <Content>
                  <Label Text="Popover body" />
                </Content>
              </Popover>
            </View>
            """
        );

        var popover = Assert.IsType<Popover>(view.Root);
        Assert.Equal(PopoverPlacement.Right, popover.Placement);
        Assert.Equal(12, popover.Offset);
        Assert.False(popover.DismissOnTriggerClick);
        Assert.NotNull(popover.Content);
    }

    // ── Tooltip (Popover subclass) ──

    [Fact]
    public void Tooltip_ScalarProps_And_ContentSlot_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Tooltip Text="Save" Placement="Bottom" AnchorToCursor="false" FollowCursor="true">
                <Content>
                  <Label Text="Tip body" />
                </Content>
              </Tooltip>
            </View>
            """
        );

        var tooltip = Assert.IsType<Tooltip>(view.Root);
        Assert.Equal("Save", tooltip.Text);
        Assert.Equal(PopoverPlacement.Bottom, tooltip.Placement);
        Assert.False(tooltip.AnchorToCursor);
        Assert.True(tooltip.FollowCursor);
        Assert.NotNull(tooltip.Content);
    }

    // ── HoverCard (Tooltip subclass) ──

    [Fact]
    public void HoverCard_ScalarProps_And_ContentSlot_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <HoverCard Placement="Top" Offset="10" ContentPadding="24">
                <Content>
                  <Label Text="Profile" />
                </Content>
              </HoverCard>
            </View>
            """
        );

        var hoverCard = Assert.IsType<HoverCard>(view.Root);
        Assert.Equal(PopoverPlacement.Top, hoverCard.Placement);
        Assert.Equal(10, hoverCard.Offset);
        Assert.Equal(24, hoverCard.ContentPadding);
        Assert.NotNull(hoverCard.Content);
    }
}
