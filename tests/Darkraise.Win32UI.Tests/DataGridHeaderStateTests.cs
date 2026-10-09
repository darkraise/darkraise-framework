namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// D-6, the state half: data.md header states — rest SurfaceHeader; hover on a sortable column
/// steps the cell fill to Surface1 with a Foreground label and a ForegroundSubtle ghost chevron;
/// pressed steps to Surface2, instant; sorted keeps label and chevron at Foreground. The casing
/// half (data.md:75 sentence-case headers) is pinned here too; the keyboard-sort gap stays open.
/// </summary>
[Collection("ThemeManager")]
public class DataGridHeaderStateTests
{
    public DataGridHeaderStateTests() => ThemeManager.Initialize();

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

    private static RecordingDrawingContext Paint(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx;
    }

    [Fact]
    public void Header_RendersAsAuthored_SentenceCase()
    {
        // data.md:75: "Headers are sentence case, one or two words (`Created`, `Last active`)" —
        // the grid renders the authored string verbatim; the old ALL-CAPS transform (D-6's casing
        // half) forced every header into a casing the spec bans.
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Last active",
                Flex = 1,
                ValueGetter = o => o?.ToString() ?? "",
            }
        );
        grid.ItemsSource = new List<object> { "a" };

        var ctx = Paint(grid);

        Assert.Contains(ctx.Texts, x => x.Text == "Last active");
        Assert.DoesNotContain(ctx.Texts, x => x.Text == "LAST ACTIVE");
    }

    [Fact]
    public void HeaderRest_FillIsSurfaceHeader_LabelMuted()
    {
        var ctx = Paint(MakeGrid());
        var t = ThemeManager.Current;

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectTopBottom" && r.Color == t.SurfaceHeader);
        Assert.Contains(ctx.Texts, x => x.Text == "Name" && x.Color == t.ForegroundMuted);
    }

    [Fact]
    public void HeaderHover_Sortable_StepsToSurface1_LabelRises_GhostChevron()
    {
        var grid = MakeGrid();
        grid.OnMouseMove(50, 10); // inside the header band, first column

        var ctx = Paint(grid);
        var t = ThemeManager.Current;

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == t.Surface1);
        Assert.Contains(ctx.Texts, x => x.Text == "Name" && x.Color == t.Foreground);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.ForegroundSubtle);
    }

    [Fact]
    public void HeaderPressed_IsSurface2_AndClearsOnRelease()
    {
        var grid = MakeGrid();
        grid.OnMouseMove(50, 10);
        grid.OnMouseDown(MouseButton.Left, 50, 10);

        var t = ThemeManager.Current;
        Assert.Contains(Paint(grid).Rects, r => r.Op == "FillRectangle" && r.Color == t.Surface2);

        grid.RouteLeftReleaseForTest(50, 10);
        Assert.DoesNotContain(Paint(grid).Rects, r => r.Op == "FillRectangle" && r.Color == t.Surface2);
    }

    [Fact]
    public void HeaderSorted_LabelAndChevron_AreForeground()
    {
        var grid = MakeGrid();
        grid.SortColumnForTest(0, SortDirection.Ascending);
        grid.TickSortForTest(1000); // settle the fade so the chevron paints at full opacity

        var ctx = Paint(grid);
        var t = ThemeManager.Current;

        Assert.Contains(ctx.Texts, x => x.Text == "Name" && x.Color == t.Foreground);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == t.Foreground);
    }
}
