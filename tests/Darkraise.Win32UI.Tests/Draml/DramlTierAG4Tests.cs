namespace Darkraise.Win32UI.Tests.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlTierAG4Tests
{
    public DramlTierAG4Tests() => ThemeManager.Initialize();

    [Fact]
    public void Pagination_ScalarProperties_ParseAndApply()
    {
        // TotalPages must precede CurrentPage: CurrentPage clamps to [1, max(TotalPages,1)]
        // and attributes apply in document order.
        var view = DramlView.Parse(
            """<View><Pagination TotalPages="10" CurrentPage="3" VisiblePageCount="7" Variant="Outlined" SizeVariant="Lg" ShowFirstLast="true" /></View>"""
        );

        var pager = Assert.IsType<Pagination>(view.Root);
        Assert.Equal(10, pager.TotalPages);
        Assert.Equal(3, pager.CurrentPage);
        Assert.Equal(7, pager.VisiblePageCount);
        Assert.Equal(PaginationVariant.Outlined, pager.Variant);
        Assert.Equal(FontSize.Lg, pager.SizeVariant);
        Assert.True(pager.ShowFirstLast);
    }

    [Fact]
    public void Toggle_ScalarProperties_ParseAndApply()
    {
        var view = DramlView.Parse("""<View><Toggle Text="Bold" Icon="Sun" IconSize="20" IsOn="true" /></View>""");

        var toggle = Assert.IsType<Toggle>(view.Root);
        Assert.Equal("Bold", toggle.Text);
        Assert.Equal(IconKind.Sun, toggle.Icon);
        Assert.Equal(20f, toggle.IconSize);
        Assert.True(toggle.IsOn);
    }

    [Fact]
    public void Banner_ScalarProperties_ParseAndApply()
    {
        var view = DramlView.Parse(
            """<View><Banner Variant="Success" Text="Saved" Icon="Info" Dismissible="true" Rounded="None" /></View>"""
        );

        var banner = Assert.IsType<Banner>(view.Root);
        Assert.Equal(SemanticVariant.Success, banner.Variant);
        Assert.Equal("Saved", banner.Text);
        Assert.Equal(IconKind.Info, banner.Icon);
        Assert.True(banner.Dismissible);
        Assert.Equal(Banner.BannerRounded.None, banner.Rounded);
    }

    [Fact]
    public void Box_ScalarProperties_AndChildren_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Box Spacing="Md" Variant="Card" Rounded="Lg" Bordered="true" BorderVariant="Info" CustomBorderColor="#FF8800">
                <Label Text="inside" />
              </Box>
            </View>
            """
        );

        var box = Assert.IsType<Box>(view.Root);
        Assert.Equal(Box.BoxPadding.Md, box.Spacing);
        Assert.Equal(Box.BoxSurfaceVariant.Card, box.Variant);
        Assert.Equal(Box.BoxRounded.Lg, box.Rounded);
        Assert.True(box.Bordered);
        Assert.Equal(SemanticVariant.Info, box.BorderVariant);
        Assert.Equal(new Darkraise.Win32UI.Graphics.Color(255, 136, 0), box.CustomBorderColor);
        Assert.Single(box.Children);
        Assert.Equal("inside", Assert.IsType<Label>(box.Children[0]).Text);
    }

    [Fact]
    public void Grid_ScalarProperties_AndChildren_Parse()
    {
        // GridCols members are named Cols1..Cols12 (not numeric), so markup uses the member name.
        var view = DramlView.Parse(
            """
            <View>
              <Grid Cols="Cols3" Gap="Lg">
                <Label Text="a" />
                <Label Text="b" />
              </Grid>
            </View>
            """
        );

        var grid = Assert.IsType<Grid>(view.Root);
        Assert.Equal(Grid.GridCols.Cols3, grid.Cols);
        Assert.Equal(Grid.GridGap.Lg, grid.Gap);
        Assert.Equal(2, grid.Children.Count);
    }

    [Fact]
    public void Toggle_IsOn_BindsTwoWay()
    {
        var vm = new TwoWayVm();
        var view = DramlView.Parse("""<View><Toggle Name="t" IsOn="{Bind On}" /></View>""", vm);
        var toggle = view.Find<Toggle>("t");

        vm.On = true; // push in
        Assert.True(toggle.IsOn);

        toggle.IsOn = false; // write back via IsOnChanged
        Assert.False(vm.On);
    }

    [Fact]
    public void Pagination_CurrentPage_BindsTwoWay()
    {
        var vm = new TwoWayVm();
        var view = DramlView.Parse("""<View><Pagination Name="p" TotalPages="10" CurrentPage="{Bind Page}" /></View>""", vm);
        var pager = view.Find<Pagination>("p");

        vm.Page = 4; // push in
        Assert.Equal(4, pager.CurrentPage);

        pager.CurrentPage = 7; // write back via PageChanged
        Assert.Equal(7, vm.Page);
    }

    private sealed class TwoWayVm : Darkraise.DarkraisePropertyChangedBase
    {
        private bool _on;
        public bool On
        {
            get => _on;
            set => Set(ref _on, value);
        }

        private int _page = 1;
        public int Page
        {
            get => _page;
            set => Set(ref _page, value);
        }
    }
}
