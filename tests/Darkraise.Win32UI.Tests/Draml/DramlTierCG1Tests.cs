namespace Darkraise.Win32UI.Tests.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlTierCG1Tests
{
    public DramlTierCG1Tests() => ThemeManager.Initialize();

    // ── Collapsible ──

    [Fact]
    public void Collapsible_TitleIsOpenAndContentSlot_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Collapsible Title="Details" IsOpen="false">
                <Content>
                  <Label Text="hidden body" />
                </Content>
              </Collapsible>
            </View>
            """
        );

        var collapsible = Assert.IsType<Collapsible>(view.Root);
        Assert.Equal("Details", collapsible.Title);
        Assert.False(collapsible.IsOpen);
        Assert.IsType<Label>(collapsible.Content);
    }

    // ── Border ──

    [Fact]
    public void Border_BackgroundAndChildSlot_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Border Background="#112233">
                <Child>
                  <Label Text="framed" />
                </Child>
              </Border>
            </View>
            """
        );

        var border = Assert.IsType<Border>(view.Root);
        Assert.Equal(new Color(0x11, 0x22, 0x33), border.Background);
        Assert.IsType<Label>(border.Child);
    }

    // ── AdornedInput ──

    [Fact]
    public void AdornedInput_ScalarsAndAffixSlots_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <AdornedInput Text="query" Placeholder="Search" HasError="true">
                <Prefix>
                  <Label Text="$" />
                </Prefix>
                <Suffix>
                  <Button Text="Go" />
                </Suffix>
              </AdornedInput>
            </View>
            """
        );

        var input = Assert.IsType<AdornedInput>(view.Root);
        Assert.Equal("query", input.Text);
        Assert.Equal("Search", input.Placeholder);
        Assert.True(input.HasError);
        Assert.IsType<Label>(input.Prefix);
        Assert.IsType<Button>(input.Suffix);
    }

    // ── InputGroup ──

    [Fact]
    public void InputGroup_ValueAndFooterSlot_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <InputGroup Value="draft" ShowFooterDivider="false" HasError="true">
                <Footer>
                  <Button Text="Send" />
                </Footer>
              </InputGroup>
            </View>
            """
        );

        var group = Assert.IsType<InputGroup>(view.Root);
        Assert.Equal("draft", group.Value);
        Assert.False(group.ShowFooterDivider);
        Assert.True(group.HasError);
        Assert.IsType<Button>(group.Footer);
    }

    // ── ButtonGroup ──

    [Fact]
    public void ButtonGroup_Buttons_AreAddedAsChildren()
    {
        var view = DramlView.Parse(
            """
            <View>
              <ButtonGroup Width="240">
                <Button Text="Left" />
                <Button Text="Right" />
              </ButtonGroup>
            </View>
            """
        );

        var group = Assert.IsType<ButtonGroup>(view.Root);
        Assert.Equal(240, group.Width);
        Assert.Equal(2, group.Children.Count);
        Assert.All(group.Children, c => Assert.IsType<Button>(c));
    }

    // ── NotificationCard ──

    [Fact]
    public void NotificationCard_ScalarsAndContentSlot_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <NotificationCard Variant="Warning" Title="Heads up" Message="Something happened" VariantBorder="true" ShowClose="false">
                <Content>
                  <Label Text="rich body" />
                </Content>
              </NotificationCard>
            </View>
            """
        );

        var card = Assert.IsType<NotificationCard>(view.Root);
        Assert.Equal(SemanticVariant.Warning, card.Variant);
        Assert.Equal("Heads up", card.Title);
        Assert.Equal("Something happened", card.Message);
        Assert.True(card.VariantBorder);
        Assert.False(card.ShowClose);
        Assert.IsType<Label>(card.Content);
    }
}
