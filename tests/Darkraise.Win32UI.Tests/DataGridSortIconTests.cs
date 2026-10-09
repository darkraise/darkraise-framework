namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridSortIconTests
{
    public DataGridSortIconTests() => ThemeManager.Initialize();

    private static DataGrid MakeGrid()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => o?.ToString() ?? "",
            }
        );
        grid.ItemsSource = new List<object> { "b", "a", "c" };
        return grid;
    }

    // RecordingDrawingContext records each StrokePath as its transformed bounding box,
    // so a wrongly-pivoted rotation lands the icon outside the header slot.
    private static RecordingDrawingContext.RecordedRect IconRect(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx.Rects.Last(r => r.Op == "StrokePath");
    }

    [Fact]
    public void DescendingSortIcon_IsDrawnInsideHeaderSlot()
    {
        var grid = MakeGrid();
        grid.SortColumnForTest(0, SortDirection.Descending);
        grid.TickSortForTest(1000); // settle the fade-in so opacity > 0.01 and the icon actually draws

        var icon = IconRect(grid);
        // Header is the top 36px band, full width 298. The icon must sit within it.
        Assert.InRange(icon.X, 1, 299);
        Assert.InRange(icon.Y, 1, 1 + grid.HeaderHeight);
        Assert.InRange(icon.X + icon.W, 1, 300);
        Assert.InRange(icon.Y + icon.H, 1, 1 + grid.HeaderHeight + 1);
    }

    [Fact]
    public void SortToggle_AnimatesAngleFromAscendingToDescending()
    {
        var grid = MakeGrid();
        grid.SortColumnForTest(0, SortDirection.Ascending); // appears at 0deg
        grid.TickSortForTest(1000); // settle the fade-in
        grid.SortColumnForTest(0, SortDirection.Descending); // spin toward 180

        Assert.True(grid.SortIconAngleForTest is > 0f and < 180f || grid.IsSortAnimatingForTest);
        for (int i = 0; i < 200 && grid.IsSortAnimatingForTest; i++)
            grid.TickSortForTest(16);
        Assert.Equal(180f, grid.SortIconAngleForTest, 1f);
    }

    [Fact]
    public void ClearingSort_FadesIconOutThenReleasesColumn()
    {
        var grid = MakeGrid();
        grid.SortColumnForTest(0, SortDirection.Ascending);
        grid.TickSortForTest(1000);
        grid.SortColumnForTest(0, SortDirection.Descending);
        grid.TickSortForTest(1000);
        grid.SortColumnForTest(0, null); // clear → fade out

        Assert.True(grid.SortIconOpacityForTest > 0f); // still drawing during fade
        for (int i = 0; i < 400 && grid.IsSortAnimatingForTest; i++)
            grid.TickSortForTest(16);
        Assert.Equal(0f, grid.SortIconOpacityForTest, 0.02f);
        Assert.Equal(-1, grid.SortColumnIndexForTest); // released
    }

    private static RecordingDrawingContext.RecordedText HeaderText(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx.Texts.Single(t => t.Text == "Name");
    }

    // The chevron reservation must never move a CENTERED header's midpoint — that's the whole
    // point of the symmetric reservation. Rest, hover-ghost, and sorted all reserve a different
    // amount (0, sortReserve, sortReserve) but the centre (x + width/2) must stay put across all
    // three, unlike Left/Right where only the anchor-side width changes.
    [Fact]
    public void CenteredHeader_TextCentre_IsImmobileAcrossRestHoverSorted()
    {
        var grid = MakeGrid();
        grid.Columns[0].HeaderAlignment = DataGridColumnAlignment.Center;

        var rest = HeaderText(grid);
        float restCentre = rest.X + rest.W / 2f;

        grid.RouteMouseMoveForTest(50, 10); // hover column 0's header → ghost chevron reserves the slot
        var hover = HeaderText(grid);
        float hoverCentre = hover.X + hover.W / 2f;

        grid.SortColumnForTest(0, SortDirection.Ascending);
        grid.TickSortForTest(1000); // settle so the icon actually owns the slot (opacity > 0.01)
        var sorted = HeaderText(grid);
        float sortedCentre = sorted.X + sorted.W / 2f;

        Assert.Equal(restCentre, hoverCentre, 0.01f);
        Assert.Equal(restCentre, sortedCentre, 0.01f);
    }
}
