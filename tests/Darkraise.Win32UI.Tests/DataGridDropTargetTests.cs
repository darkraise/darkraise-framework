namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Input;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
// Core has an internal COM IDropTarget for Explorer drops; the drag session's is the public one in Input.
using IDropTarget = Darkraise.Win32UI.Input.IDropTarget;

[Collection("ThemeManager")]
public class DataGridDropTargetTests : IDisposable
{
    public DataGridDropTargetTests() => ThemeManager.Initialize();

    private sealed record Row(string Name, int Rank);

    // How a consumer opts a grid in: subclass it and implement IDropTarget with RowIndexAt and DropHighlightIndex.
    private sealed class ItemGrid : DataGrid, IDropTarget
    {
        public List<string> Drops { get; } = [];

        public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers)
        {
            DropHighlightIndex = RowIndexAt(position.X, position.Y);
            return DropHighlightIndex < 0 ? DragEffects.None : DragEffects.Copy;
        }

        public void OnDragLeave() => DropHighlightIndex = -1;

        public void OnDrop(DragData data, Point position, DragEffects effect)
        {
            var row = (Row)ItemsSource![RowIndexAt(position.X, position.Y)]!;
            Drops.Add($"{data.Payload} -> {row.Name} {effect}");
            DropHighlightIndex = -1;
        }
    }

    private static ItemGrid MakeGrid()
    {
        var grid = new ItemGrid { Width = 400, Height = 300 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o).Name,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Rank",
                Flex = 1,
                ValueGetter = o => ((Row)o).Rank.ToString(System.Globalization.CultureInfo.InvariantCulture),
                SortKey = o => ((Row)o).Rank,
            }
        );
        grid.ItemsSource = new List<object> { new Row("alpha", 3), new Row("bravo", 1), new Row("charlie", 2) };
        return grid;
    }

    private static int RowY(DataGrid grid, int displayRow) =>
        grid.HeaderHeight + displayRow * grid.RowHeight + grid.RowHeight / 2;

    [Fact]
    public void Row_index_at_maps_display_rows_to_source_indexes()
    {
        var grid = MakeGrid();
        var unsorted = Enumerable.Range(0, 3).Select(row => grid.RowIndexAt(20, RowY(grid, row))).ToList();
        grid.SortBy(1, SortDirection.Ascending);

        var sorted = Enumerable.Range(0, 3).Select(row => grid.RowIndexAt(20, RowY(grid, row))).ToList();

        Assert.Equal(new[] { 0, 1, 2 }, unsorted);
        Assert.Equal(new[] { 1, 2, 0 }, sorted);
        Assert.Equal(-1, grid.RowIndexAt(20, grid.HeaderHeight / 2));
        Assert.Equal(-1, grid.RowIndexAt(20, RowY(grid, 3)));
        Assert.Equal(-1, grid.RowIndexAt(-1, RowY(grid, 0)));
    }

    [Fact]
    public void Row_index_at_ignores_the_scrollbar_strip_and_the_right_border()
    {
        var grid = MakeGrid();
        grid.ItemsSource = Enumerable.Range(0, 40).Select(i => (object)new Row($"row {i}", i)).ToList();
        grid.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(1, 1, 398, 298));
        var y = RowY(grid, 1);

        Assert.Equal(1, grid.RowIndexAt(20, y));
        Assert.Equal(-1, grid.RowIndexAt(grid.Width - 1 - 7, y));
        Assert.Equal(-1, grid.RowIndexAt(grid.Width - 1, y));
    }

    [Fact]
    public void Replacing_the_items_forgets_the_drop_highlight()
    {
        var grid = MakeGrid();
        grid.DropHighlightIndex = 2;

        grid.ItemsSource = new List<object> { new Row("delta", 4) };

        Assert.Equal(-1, grid.DropHighlightIndex);
    }

    [Fact]
    public void A_drag_from_outside_highlights_and_drops_on_a_row()
    {
        var scene = DragSessionTests.Arrange();
        var grid = MakeGrid();
        scene.Window.Remove(scene.Target);
        scene.Window.Add(grid);
        grid.IsVisualNode = true;
        grid.ArrangeOverride(new Rectangle(200, 0, 400, 300));
        DragSessionTests.StartDrag(scene);

        scene.Router.HandleMouseMove(250, RowY(grid, 2));
        var hovered = grid.DropHighlightIndex;
        scene.Router.HandleMouseUp(MouseButton.Left, 250, RowY(grid, 2));

        Assert.Equal(2, hovered);
        Assert.Equal(new[] { "payload -> charlie Copy" }, grid.Drops);
        Assert.Equal(-1, grid.DropHighlightIndex);
    }

    [Fact]
    public void The_highlighted_row_is_outlined_and_follows_sorting()
    {
        var grid = MakeGrid();
        grid.SortBy(1, SortDirection.Ascending);
        var plain = new RecordingDrawingContext();
        grid.PaintContentForTest(plain, new Rectangle(1, 1, 398, 298));
        grid.DropHighlightIndex = 0;
        var highlighted = new RecordingDrawingContext();

        grid.PaintContentForTest(highlighted, new Rectangle(1, 1, 398, 298));

        Assert.DoesNotContain(plain.Rects, rect => rect.Op == "DrawRoundedRect" && rect.Thickness == 2f);
        var outline = Assert.Single(highlighted.Rects, rect => rect.Op == "DrawRoundedRect" && rect.Thickness == 2f);
        // alpha (source 0) sorts last by rank: display row 2.
        float rowTop = 1 + grid.HeaderHeight + 2 * grid.RowHeight;
        Assert.Equal((2f, rowTop + 1f, grid.RowHeight - 2f), (outline.X, outline.Y, outline.H));
        Assert.Equal(ThemeManager.Current.Primary.Base, outline.Color);
    }

    [Fact]
    public void Negative_highlights_clamp_to_none()
    {
        var grid = MakeGrid();

        grid.DropHighlightIndex = -5;

        Assert.Equal(-1, grid.DropHighlightIndex);
    }

    public void Dispose()
    {
        DragSession.Cancel();
        GC.SuppressFinalize(this);
    }
}
