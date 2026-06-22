namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridCheckboxHoverContrastTests
{
    public DataGridCheckboxHoverContrastTests() => ThemeManager.Initialize();

    private sealed class Todo
    {
        public string Title { get; set; } = "";
        public bool Done { get; set; }
    }

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    private static DataGrid Grid()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<Todo>("Title", t => t.Title, (t, v) => t.Title = v, flex: 2));
        grid.Columns.Add(DataGridColumn.Checkbox<Todo>("Done", t => t.Done, (t, v) => t.Done = v, width: 80));
        grid.ItemsSource = new List<object>
        {
            new Todo { Title = "A", Done = false },
            new Todo { Title = "B", Done = false },
        };
        return grid;
    }

    private static RecordingDrawingContext Paint(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx;
    }

    [Fact]
    public void UncheckedGlyph_RestRow_FillsSurface1()
    {
        var t = ThemeManager.Current;
        var ctx = Paint(Grid()); // no hover
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Y >= 36 && ColorEq(r.Color, t.Surface1));
    }

    [Fact]
    public void UncheckedGlyph_HoveredRow_DoesNotMatchRowHoverSurface2()
    {
        var t = ThemeManager.Current;
        var grid = Grid();
        grid.RouteMouseMoveForTest(40, 1 + grid.HeaderHeight + grid.RowHeight / 2); // hover row 0 (over the Title cell)
        var ctx = Paint(grid);

        // The hovered row is filled with Surface2; the unchecked checkbox box on that row must clearly
        // differ from it (recede to SurfaceBase), not sit at the near-identical Surface1.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.Color, t.SurfaceBase));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.Color, t.Surface2));
    }
}
