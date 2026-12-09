namespace Darkraise.Win32UI.Tests;

using Darkraise.Assets;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.ThumbnailGridTestSupport;

[Collection("ThemeManager")]
public class ThumbnailGridBuilderTests
{
    public ThumbnailGridBuilderTests() => ThemeManager.Initialize();

    [Fact]
    public void View_ThumbnailGrid_WiresTheItemsAndTheLayout()
    {
        Func<int, string> label = index => $"item {index}";
        Func<int, string?> detail = index => $"{index} KB";
        Func<int, int, CancellationToken, Task<ThumbnailResult>> loader = (_, _, _) => Failed("none");
        Func<int, ContextMenu?> menu = _ => null;
        Func<int, IconKind?> glyph = _ => IconKind.Box;

        ThumbnailGrid grid = View.ThumbnailGrid()
            .ItemCount(12)
            .ItemLabel(label)
            .ItemDetail(detail)
            .ItemGlyph(glyph)
            .ThumbnailLoader(loader)
            .View(ThumbnailGridView.List)
            .ThumbnailSize(96)
            .SelectionMode(ListSelectionMode.Multiple)
            .EmptyText("No assets")
            .Busy()
            .ShowBorder(false)
            .ItemContextMenu(menu)
            .Width(320)
            .Build();

        Assert.Equal(12, grid.ItemCount);
        Assert.Same(label, grid.ItemLabel);
        Assert.Same(detail, grid.ItemDetail);
        Assert.Same(glyph, grid.ItemGlyph);
        Assert.Same(loader, grid.ThumbnailLoader);
        Assert.Equal(ThumbnailGridView.List, grid.View);
        Assert.Equal(96, grid.ThumbnailSize);
        Assert.Equal(ListSelectionMode.Multiple, grid.SelectionMode);
        Assert.Equal("No assets", grid.EmptyText);
        Assert.True(grid.IsBusy);
        Assert.False(grid.ShowBorder);
        Assert.Same(menu, grid.ItemContextMenu);
        Assert.Equal(320, grid.Width);
    }

    [Fact]
    public void View_ThumbnailGrid_KeepsTheControlsDefaults()
    {
        ThumbnailGrid grid = View.ThumbnailGrid().Build();

        Assert.Equal(0, grid.ItemCount);
        Assert.Equal(ThumbnailGridView.Grid, grid.View);
        Assert.Equal(128, grid.ThumbnailSize);
        Assert.Equal(ListSelectionMode.One, grid.SelectionMode);
        Assert.False(grid.IsBusy);
        Assert.True(grid.ShowBorder);
    }

    [Fact]
    public void View_ThumbnailGrid_WiresTheEvents()
    {
        int selectionChanges = 0;
        var activated = new List<int>();
        var rightClicked = new List<int>();
        var sizes = new List<int>();

        ThumbnailGrid grid = View.ThumbnailGrid()
            .ItemCount(12)
            .Width(400)
            .Height(300)
            .ShowBorder(false)
            .ThumbnailSize(64)
            .OnSelectionChanged(() => selectionChanges++)
            .OnItemActivated(activated.Add)
            .OnItemRightClicked(rightClicked.Add)
            .OnThumbnailSizeChanged(sizes.Add)
            .Build();
        grid.IsVisualNode = true;
        grid.ArrangeOverride(new Rectangle(0, 0, 400, 300));

        grid.Select(3);
        Key(grid, VkReturn);
        var item = grid.ItemRectForTest(5);
        grid.OnMouseDown(MouseButton.Right, item.X + item.Width / 2, item.Y + item.Height / 2);
        grid.ThumbnailSize = 128;

        Assert.Equal(2, selectionChanges); // Select(3), then the right-click taking item 5
        Assert.Equal([3], activated);
        Assert.Equal([5], rightClicked);
        Assert.Equal([128], sizes);
    }
}
