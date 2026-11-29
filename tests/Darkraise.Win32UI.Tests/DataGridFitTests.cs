namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridFitTests
{
    static readonly string[] Headers = ["Flow", "Kind", "Summary", "Enabled", "State", "Last fired", "Next fire"];

    public DataGridFitTests() => ThemeManager.Initialize();

    static DataGrid TriggersLike(int width)
    {
        var grid = new DataGrid { Width = width, Height = 200 };
        foreach (var header in Headers)
            grid.Columns.Add(
                new DataGridColumn
                {
                    Header = header,
                    Width = 20,
                    MinHeaderChars = 4,
                    ValueGetter = _ => "",
                }
            );
        return grid;
    }

    static RecordingDrawingContext Render(DataGrid grid)
    {
        var host = new Panel();
        host.Add(grid);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, grid.Width, grid.Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, grid.Width, grid.Height);
        return ctx;
    }

    [Fact]
    public void ANarrowGrid_KeepsFourCharactersOfEveryHeader_AndReportsItsWiderExtent()
    {
        var grid = TriggersLike(228);
        var drawn = Render(grid).Texts.Select(text => text.Text).ToList();

        foreach (var header in Headers)
            Assert.Contains(
                drawn,
                text =>
                    text == header
                    || (text.EndsWith('…') && text.Length >= 5 && header.StartsWith(text[..^1], StringComparison.Ordinal))
            );
        Assert.True(grid.ColumnsExtent > 228);
        Assert.True(grid.MeasureOverride(new Size(228, 200)).Width >= grid.ColumnsExtent);
    }

    [Fact]
    public void AFlexColumnsMinWidth_FloorsItsWidth_AndCountsInTheExtent()
    {
        var grid = TriggersLike(228);
        foreach (var column in grid.Columns)
        {
            column.Flex = 1;
            column.MinWidth = 90;
        }

        Assert.Equal(7 * 90, grid.ColumnsExtent);
        Assert.All(grid.ColumnWidthsForTest(228), width => Assert.True(width >= 90, $"{width} px"));
        Assert.Equal(1000, grid.ColumnWidthsForTest(1000).Sum());
    }

    [Fact]
    public void ATrimmedHeader_ShowsTheWholeHeaderAsItsTooltip()
    {
        var grid = TriggersLike(228);
        Render(grid);

        Assert.Equal("Last fired", grid.HeaderTooltipForTest(Array.IndexOf(Headers, "Last fired")));
        Assert.Null(grid.HeaderTooltipForTest(Array.IndexOf(Headers, "Flow")));
    }

    [Fact]
    public void WholeRowScroll_ShowsWholeRowsAtRest_AndStepsByRows()
    {
        var grid = new DataGrid
        {
            Width = 300,
            Height = 200,
            RowHeight = 28,
            HeaderHeight = 28,
            WholeRowScroll = true,
        };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Text",
                Width = 280,
                ValueGetter = row => (string)row,
            }
        );
        grid.ItemsSource = Enumerable.Range(0, 40).Select(i => (object)$"row {i}").ToList();
        Render(grid);

        Assert.Equal(0, grid.DataAreaHeightForTest % 28);
        ((IScrollable)grid).HandleScroll(-120, horizontal: false);
        // The scroller eases toward its target, so the target is where the step lands at rest.
        Assert.True(grid.ScrollTargetForTest > 0);
        Assert.Equal(0, grid.ScrollTargetForTest % 28);
    }
}
