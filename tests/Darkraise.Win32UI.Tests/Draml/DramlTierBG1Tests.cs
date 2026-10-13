namespace Darkraise.Win32UI.Tests.Draml;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlTierBG1Tests
{
    public DramlTierBG1Tests() => ThemeManager.Initialize();

    // ── RadioGroup ──

    [Fact]
    public void RadioGroup_Options_Populate()
    {
        var view = DramlView.Parse(
            """
            <View>
              <RadioGroup>
                <Option Label="Card" Value="card" />
                <Option Label="Cash" Value="cash" />
                <Option Label="Wire" Value="wire" />
              </RadioGroup>
            </View>
            """
        );

        var group = Assert.IsType<RadioGroup>(view.Root);
        Assert.False(group.HasError);
        Assert.Equal(3, group.Children.Count);
        var first = Assert.IsType<RadioButton>(group.Children[0]);
        Assert.Equal("Card", first.Text);
        Assert.Equal("Wire", Assert.IsType<RadioButton>(group.Children[2]).Text);
    }

    [Fact]
    public void RadioGroup_HasError_Applies()
    {
        var view = DramlView.Parse("""<View><RadioGroup HasError="true"><Option Label="A" Value="a" /></RadioGroup></View>""");
        Assert.True(Assert.IsType<RadioGroup>(view.Root).HasError);
    }

    [Fact]
    public void RadioGroup_OptionMissingValue_Throws()
    {
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><RadioGroup><Option Label="A" /></RadioGroup></View>""")
        );
    }

    // ── ListBox ──

    [Fact]
    public void ListBox_Items_Populate()
    {
        var view = DramlView.Parse(
            """
            <View>
              <ListBox SelectionMode="Multiple" ShowBorder="false" TypeAhead="true" SelectedIndex="1">
                <Item Text="One" />
                <Item Text="Two" />
                <Item Text="Three" />
              </ListBox>
            </View>
            """
        );

        var list = Assert.IsType<ListBox>(view.Root);
        Assert.Equal(["One", "Two", "Three"], list.Items);
        Assert.Equal(ListSelectionMode.Multiple, list.SelectionMode);
        Assert.False(list.ShowBorder);
        Assert.True(list.TypeAhead);
        Assert.Equal(1, list.SelectedIndex);
    }

    private sealed class ListItemsViewModel
    {
        public List<string> Options { get; } = ["Alpha", "Beta", "Gamma"];
    }

    [Fact]
    public void ListBox_ItemsSource_BindsInitialCollection()
    {
        var vm = new ListItemsViewModel();
        var view = DramlView.Parse("""<View><ListBox Name="list" ItemsSource="{Bind Options}" /></View>""", vm);

        var list = view.Find<ListBox>("list");
        Assert.Equal(["Alpha", "Beta", "Gamma"], list.Items);
    }

    [Fact]
    public void ListBox_ItemMissingText_Throws()
    {
        Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><ListBox><Item /></ListBox></View>"""));
    }

    // ── MultiSelect ──

    [Fact]
    public void MultiSelect_Items_PopulateWithSelection()
    {
        var view = DramlView.Parse(
            """
            <View>
              <MultiSelect Placeholder="Pick tags">
                <Item Text="Red" />
                <Item Text="Green" Selected="true" />
                <Item Text="Blue" Selected="true" />
              </MultiSelect>
            </View>
            """
        );

        var multi = Assert.IsType<MultiSelect>(view.Root);
        Assert.Equal(["Red", "Green", "Blue"], multi.Items);
        Assert.Equal("Pick tags", multi.Placeholder);
        Assert.Equal(2, multi.SelectedIndices.Count);
        Assert.Contains(1, multi.SelectedIndices);
        Assert.Contains(2, multi.SelectedIndices);
        Assert.Equal(["Green", "Blue"], multi.SelectedItems);
    }

    [Fact]
    public void MultiSelect_ItemMissingText_Throws()
    {
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><MultiSelect><Item Selected="true" /></MultiSelect></View>""")
        );
    }

    // ── TagsInput ──

    [Fact]
    public void TagsInput_Tags_Seed()
    {
        var view = DramlView.Parse(
            """
            <View>
              <TagsInput SingleRow="true">
                <Tag Text="react" />
                <Tag Text="vue" />
                <Tag Text="svelte" />
              </TagsInput>
            </View>
            """
        );

        var tags = Assert.IsType<TagsInput>(view.Root);
        Assert.Equal(["react", "vue", "svelte"], tags.Tags);
        Assert.True(tags.SingleRow);
    }

    [Fact]
    public void TagsInput_TagMissingText_Throws()
    {
        Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><TagsInput><Tag /></TagsInput></View>"""));
    }

    // ── Accordion ──

    [Fact]
    public void Accordion_Panes_Populate()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Accordion SingleExpansion="false">
                <Pane Title="First" StartOpen="true">
                  <Label Text="one" />
                </Pane>
                <Pane Title="Second">
                  <Label Text="two" />
                </Pane>
              </Accordion>
            </View>
            """
        );

        var accordion = Assert.IsType<Accordion>(view.Root);
        Assert.False(accordion.SingleExpansion);
        Assert.Equal(2, accordion.Children.Count);

        var firstPane = Assert.IsType<Collapsible>(accordion.Children[0]);
        Assert.Equal("First", firstPane.Title);
        Assert.True(firstPane.IsOpen);
        Assert.Equal("one", Assert.IsType<Label>(firstPane.Content).Text);

        var secondPane = Assert.IsType<Collapsible>(accordion.Children[1]);
        Assert.Equal("Second", secondPane.Title);
        Assert.False(secondPane.IsOpen);
    }

    [Fact]
    public void Accordion_PaneWithoutContent_Throws()
    {
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Accordion><Pane Title="Empty" /></Accordion></View>""")
        );
    }

    // ── Carousel (slides are child controls) ──

    [Fact]
    public void Carousel_Slides_Populate()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Carousel Loop="false" Transition="Fade" ShowArrows="false" Rounded="Md" ActiveIndex="1">
                <Panel />
                <Panel />
                <Panel />
              </Carousel>
            </View>
            """
        );

        var carousel = Assert.IsType<Carousel>(view.Root);
        Assert.Equal(3, carousel.Children.Count);
        Assert.Equal(1, carousel.ActiveIndex);
        Assert.False(carousel.Loop);
        Assert.False(carousel.ShowArrows);
        Assert.Equal(Carousel.CarouselTransition.Fade, carousel.Transition);
        Assert.Equal(Carousel.CarouselRounded.Md, carousel.Rounded);
    }

    [Fact]
    public void Carousel_InvalidActiveIndex_Throws()
    {
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Carousel ActiveIndex="abc"><Panel /></Carousel></View>""")
        );
    }

    // ── DropdownMenu ──

    [Fact]
    public void DropdownMenu_Items_ParseIntoMenu()
    {
        var view = DramlView.Parse(
            """
            <View>
              <DropdownMenu MaxVisibleItems="6">
                <Item Text="Cut" Icon="Sun" />
                <Item Text="Copy" />
                <Separator />
                <Item Text="Delete" Variant="Destructive" Enabled="false" />
              </DropdownMenu>
            </View>
            """
        );

        var menu = Assert.IsType<DropdownMenu>(view.Root);
        Assert.Equal(6, menu.MaxVisibleItems);
        // No public item-count seam on DropdownMenu; verify the menu stayed structurally intact
        // (the shared row renderer holds the same _items list the AddItem calls populated).
        Assert.IsType<MenuItemsView>(menu.Content);
    }

    [Fact]
    public void DropdownMenu_ItemMissingText_Throws()
    {
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><DropdownMenu><Item Icon="Sun" /></DropdownMenu></View>""")
        );
    }

    // ── ToolBar ──

    [Fact]
    public void ToolBar_Items_Populate()
    {
        var view = DramlView.Parse(
            """
            <View>
              <ToolBar Orientation="Vertical">
                <Button Text="New" />
                <Button Icon="Sun" />
                <Toggle Text="Bold" IsOn="true" />
                <Separator />
                <Spacer Size="12" />
                <Label Text="Ready" />
              </ToolBar>
            </View>
            """
        );

        var toolbar = Assert.IsType<ToolBar>(view.Root);
        Assert.Equal(Orientation.Vertical, toolbar.Orientation);
        Assert.Equal(6, toolbar.Children.Count);

        Assert.Equal("New", Assert.IsType<Button>(toolbar.Children[0]).Text);
        Assert.IsType<Button>(toolbar.Children[1]);

        var toggle = Assert.IsType<Toggle>(toolbar.Children[2]);
        Assert.Equal("Bold", toggle.Text);
        Assert.True(toggle.IsOn);

        Assert.IsType<Divider>(toolbar.Children[3]);
        Assert.Equal("Ready", Assert.IsType<Label>(toolbar.Children[5]).Text);
    }

    [Fact]
    public void ToolBar_ButtonWithoutTextOrIcon_Throws()
    {
        Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><ToolBar><Button /></ToolBar></View>"""));
    }

    [Fact]
    public void ToolBar_UnknownChild_Throws()
    {
        Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><ToolBar><Slider Value="1" /></ToolBar></View>"""));
    }

    [Fact]
    public void ToolBar_Variant_attribute_is_applied_after_item_children()
    {
        // Unlike DefaultButtonVariant/IconSize (deliberately absent from this surface), Variant is
        // safe under draml's attributes-after-children ordering because its setter re-applies to every
        // existing child that cares (see ToolBar.Variant). This pins that the attribute actually lands
        // and that the markup-declared child survives, not merely that the setter is wired up.
        var view = DramlView.Parse(
            """
            <View>
              <ToolBar Variant="Ide">
                <Button Text="New" />
              </ToolBar>
            </View>
            """
        );

        var toolbar = Assert.IsType<ToolBar>(view.Root);
        Assert.Equal(ToolBarVariant.Ide, toolbar.Variant);
        Assert.Equal(ThemeManager.Current.Surface2, toolbar.CurrentBoxStyle.Background);
        var button = Assert.IsType<Button>(Assert.Single(toolbar.Children));
        Assert.Equal("New", button.Text);
    }
}
