namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeDataGridScrollbarTests
{
    public TreeDataGridScrollbarTests() => ThemeManager.Initialize();

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    private static RecordingDrawingContext Render(Control control, int w, int h)
    {
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(control, ctx, w, h);
        return ctx;
    }

    // ════ TreeView ════
    // 300x200, ShowBorder=true → BorderWidth 1 → contentArea = (1, 1, 298, 198). NodeHeight 24.

    private const int TreeW = 300;
    private const int TreeH = 200;
    private const int TreeContentX = 1;
    private const int TreeContentY = 1;
    private const int TreeContentW = TreeW - 2;
    private const int TreeContentH = TreeH - 2;
    private const int NodeH = 24;

    private static TreeView CreateTree(int flatCount)
    {
        var tree = new TreeView
        {
            Width = TreeW,
            Height = TreeH,
            NodeHeight = NodeH,
        };
        var root = new TreeNode { Text = "Root", IsExpanded = true };
        for (int i = 1; i < flatCount; i++)
            root.Children.Add(new TreeNode { Text = $"Child {i}" });
        tree.Nodes.Add(root);
        tree.RefreshNodes();
        tree.SelectedNode = root;
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, TreeW, TreeH));
        return tree;
    }

    [Fact]
    public void Tree_Thumb_UsesSharedAccentStyle()
    {
        // 12 flat nodes: _contentHeight = 12*24 = 288 > 198 → overflowing.
        // Track = (1 + 298 - 14, 1, 14, 198) = (285, 1, 14, 198).
        // Idle thumb: 4px wide, centred in the lane: X = 285 + 5 = 290, Y = 15 (scroll 0).
        // Color: Lerp(ForegroundMuted, Primary.Base, 0.30) at alpha 150.
        var tree = CreateTree(12);
        var ctx = Render(tree, TreeW, TreeH);

        var thumb = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.Equal(TreeContentX + TreeContentW - ScrollbarPainter.StripWidth + 5, thumb.X); // centred in the lane
        Assert.Equal(TreeContentY + ScrollbarPainter.StripWidth, thumb.Y); // below the top stepper

        var expected = Color.Lerp(ThemeManager.Current.ForegroundMuted, ThemeManager.Current.Primary.Base, 0.30f);
        Assert.Equal(expected.R, thumb.Color.R);
        Assert.Equal(expected.G, thumb.Color.G);
        Assert.Equal(expected.B, thumb.Color.B);
        Assert.Equal(150, thumb.Color.A);
    }

    [Fact]
    public void Tree_Rows_InsetByStripWidth_WhenOverflowing()
    {
        // Selected-row fill spans the content width minus the reserved scrollbar gutter:
        // X = contentX = 1, W = contentW - StripWidth = 298 - 14 = 284. The tree is not
        // focused here, so the selected row uses the flat Surface3 tint (not the accent fill).
        var tree = CreateTree(12);
        var ctx = Render(tree, TreeW, TreeH);

        var surface3 = ThemeManager.Current.Surface3;
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, surface3));
        Assert.Equal(TreeContentX, fill.X);
        Assert.Equal(TreeContentW - ScrollbarPainter.StripWidth, fill.W);
    }

    [Fact]
    public void Tree_Rows_FullWidth_WhenNotOverflowing()
    {
        // 3 flat nodes: 3*24 = 72 ≤ 198 → fits, no gutter reserved, no thumb painted
        // (old 4/8px and current 6px idle / 12px hover widths all absent).
        var tree = CreateTree(3);
        var ctx = Render(tree, TreeW, TreeH);

        var surface3 = ThemeManager.Current.Surface3;
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, surface3));
        Assert.Equal(TreeContentW, fill.W);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && (r.W == 4 || r.W == 6 || r.W == 8 || r.W == 12));
    }

    [Fact]
    public void Tree_DragOnThumb_Scrolls()
    {
        // Steppers reserve 14px at each track end, so the thumb's travel track is
        // 198-28 = 170 long: thumb length = 170*198/288 = 116 → thumb spans Y [15, 131).
        // Press at (295, 20) grabs the thumb (295 inside strip X [285, 299); y=14
        // would land on the top stepper).
        using var clock = new ScrollbarFadeClock();
        var tree = CreateTree(12);
        var before = Render(tree, TreeW, TreeH);
        var thumbBefore = Assert.Single(before.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.Equal(TreeContentY + ScrollbarPainter.StripWidth, thumbBefore.Y); // below the top stepper

        tree.OnMouseDown(MouseButton.Left, 295, 20);
        tree.OnMouseMove(295, 60);
        tree.OnMouseUp(MouseButton.Left, 295, 60);
        clock.Advance(1_000); // settle the post-drag fade back to the idle thumb

        var after = Render(tree, TreeW, TreeH);
        var thumbAfter = Assert.Single(after.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.True(thumbAfter.Y > thumbBefore.Y, $"thumb should move down, was at Y={thumbAfter.Y}");

        // The selected root (row 0) scrolled out of view, so its Surface3 fill is gone.
        var surface3 = ThemeManager.Current.Surface3;
        Assert.DoesNotContain(after.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, surface3));
    }

    // ════ DataGrid ════
    // 300x200, BorderWidth 1 → contentArea = (1, 1, 298, 198). HeaderHeight 24, RowHeight 24
    // → dataAreaTop = 25, dataAreaHeight = 198 - 24 = 174.

    private const int GridW = 300;
    private const int GridH = 200;
    private const int GridContentX = 1;
    private const int GridContentW = GridW - 2;
    private const int GridHeaderH = 24;
    private const int GridRowH = 24;
    private const int GridDataTop = 1 + GridHeaderH;
    private const int GridDataH = GridH - 2 - GridHeaderH;

    private sealed record GridRow(string Name);

    private static DataGrid CreateGrid(int rowCount)
    {
        var grid = new DataGrid
        {
            Width = GridW,
            Height = GridH,
            RowHeight = GridRowH,
            HeaderHeight = GridHeaderH,
        };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((GridRow)o).Name,
            }
        );
        var rows = new List<GridRow>();
        for (int i = 0; i < rowCount; i++)
            rows.Add(new GridRow($"Row {i}"));
        grid.ItemsSource = rows;
        grid.SelectedIndex = 0;
        grid.IsVisualNode = true;
        grid.ArrangeOverride(new Rectangle(0, 0, GridW, GridH));
        return grid;
    }

    [Fact]
    public void Grid_Thumb_UsesSharedAccentStyle()
    {
        // 12 rows: ContentHeight = 12*24 = 288 > 174 → overflowing.
        // Track = (1 + 298 - 14, 25, 14, 174) = (285, 25, 14, 174).
        // Idle thumb: 4px wide, centred in the lane: X = 285 + 5 = 290, Y = 39 (scroll 0).
        var grid = CreateGrid(12);
        var ctx = Render(grid, GridW, GridH);

        var thumb = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.Equal(GridContentX + GridContentW - ScrollbarPainter.StripWidth + 5, thumb.X); // centred in the lane
        Assert.Equal(GridDataTop + ScrollbarPainter.StripWidth, thumb.Y); // below the top stepper

        var expected = Color.Lerp(ThemeManager.Current.ForegroundMuted, ThemeManager.Current.Primary.Base, 0.30f);
        Assert.Equal(expected.R, thumb.Color.R);
        Assert.Equal(expected.G, thumb.Color.G);
        Assert.Equal(expected.B, thumb.Color.B);
        Assert.Equal(150, thumb.Color.A);
    }

    [Fact]
    public void Grid_Rows_InsetByStripWidth_WhenOverflowing()
    {
        // Selected-row fill spans the data width minus the reserved scrollbar gutter:
        // X = originX = 1, W = totalWidth - StripWidth = 298 - 14 = 284, Y = dataAreaTop = 25.
        var grid = CreateGrid(12);
        var ctx = Render(grid, GridW, GridH);

        var selected = Color.Lerp(ThemeManager.Current.Surface3, ThemeManager.Current.Primary.Base, 0.28f);
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectTopBottom" && SameRgb(r.Color, selected));
        Assert.Equal(GridContentX, fill.X);
        Assert.Equal(GridDataTop, fill.Y);
        Assert.Equal(GridContentW - ScrollbarPainter.StripWidth, fill.W);
    }

    [Fact]
    public void Grid_Rows_FullWidth_WhenNotOverflowing()
    {
        // 4 rows: 4*24 = 96 ≤ 174 → fits, no gutter reserved, no thumb painted.
        var grid = CreateGrid(4);
        var ctx = Render(grid, GridW, GridH);

        var selected = Color.Lerp(ThemeManager.Current.Surface3, ThemeManager.Current.Primary.Base, 0.28f);
        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectTopBottom" && SameRgb(r.Color, selected));
        Assert.Equal(GridContentW, fill.W);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && (r.W == 4 || r.W == 6 || r.W == 8 || r.W == 12));
    }

    [Fact]
    public void Grid_DragOnThumb_Scrolls()
    {
        // Steppers reserve 14px at each track end, so the thumb's travel track is
        // 174-28 = 146 long: thumb length = 146*174/288 = 88 → thumb spans Y [39, 127).
        // Press at (295, 40) grabs the thumb (295 inside strip X [285, 299)).
        // Move to Y=100: travel = 146-88 = 58, maxScroll = 288-174 = 114,
        // offset = 60 * 114/58 ≈ 117 → clamped to 114 → row 0 (selected) scrolls
        // out of view, and the idle thumb repaints lower on the next render.
        using var clock = new ScrollbarFadeClock();
        var grid = CreateGrid(12);
        var before = Render(grid, GridW, GridH);
        var thumbBefore = Assert.Single(before.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.Equal(GridDataTop + ScrollbarPainter.StripWidth, thumbBefore.Y); // below the top stepper

        grid.OnMouseDown(MouseButton.Left, 295, 40);
        grid.OnMouseMove(295, 100);
        grid.OnMouseUp(MouseButton.Left, 295, 100);
        clock.Advance(1_000); // settle the post-drag fade back to the idle thumb

        var after = Render(grid, GridW, GridH);
        var thumbAfter = Assert.Single(after.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.True(thumbAfter.Y > thumbBefore.Y, $"thumb should move down, was at Y={thumbAfter.Y}");

        var selected = Color.Lerp(ThemeManager.Current.Surface3, ThemeManager.Current.Primary.Base, 0.28f);
        Assert.DoesNotContain(after.Rects, r => r.Op == "FillRoundedRectTopBottom" && SameRgb(r.Color, selected));
    }

    [Fact]
    public void TreeView_RightClickOverStrip_DoesNotSelectOrRaise()
    {
        // Overflowing tree: 12 nodes, strip occupies X [285, 299).
        // Render first so _scrollbarTrack is populated, then right-click inside the strip.
        var tree = CreateTree(12);
        var originalSelected = tree.SelectedNode;
        bool eventRaised = false;
        tree.NodeRightClicked += _ => eventRaised = true;

        Render(tree, TreeW, TreeH);
        tree.OnMouseDown(MouseButton.Right, 295, 50);

        Assert.False(eventRaised);
        Assert.Same(originalSelected, tree.SelectedNode);
    }

    [Fact]
    public void DataGrid_ColumnsAlignBetweenHeaderAndRows_WhenOverflowing()
    {
        // Overflowing grid with 2 equal flex columns, reserve = StripWidth = 14.
        // colWidths each = (298 - 14) / 2 = 142. Separator at originX + 142 = 1 + 142 = 143.
        // The separator DrawLine appears in both the header band (y < dataAreaTop) and the data band.
        // Both must share the same X, and that X must be ≤ track left edge (285).
        var grid = new DataGrid
        {
            Width = GridW,
            Height = GridH,
            RowHeight = GridRowH,
            HeaderHeight = GridHeaderH,
        };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "A",
                Flex = 1,
                ValueGetter = o => ((GridRow)o).Name,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "B",
                Flex = 1,
                ValueGetter = o => ((GridRow)o).Name,
            }
        );
        var rows = new List<GridRow>();
        for (int i = 0; i < 12; i++)
            rows.Add(new GridRow($"Row {i}"));
        grid.ItemsSource = rows;
        grid.SelectedIndex = 0;
        grid.IsVisualNode = true;
        grid.ArrangeOverride(new Rectangle(0, 0, GridW, GridH));

        var ctx = Render(grid, GridW, GridH);

        // Column separators: DrawLine records with W == 0 (vertical lines).
        var separators = ctx.Rects.Where(r => r.Op == "DrawLine" && r.W == 0).ToList();
        Assert.NotEmpty(separators);

        float dataAreaTop = 1 + GridHeaderH; // = 25

        var headerSeps = separators.Where(r => r.Y < dataAreaTop).ToList();
        var rowSeps = separators.Where(r => r.Y >= dataAreaTop).ToList();

        Assert.NotEmpty(headerSeps);
        Assert.NotEmpty(rowSeps);

        // All separators must share the same X.
        float sepX = headerSeps[0].X;
        Assert.All(headerSeps, s => Assert.Equal(sepX, s.X));
        Assert.All(rowSeps, s => Assert.Equal(sepX, s.X));

        // The separator must be left of the scrollbar track (track starts at originX + totalWidth = 1 + 288 = 289).
        int trackLeft = GridContentX + GridContentW - ScrollbarPainter.StripWidth;
        Assert.True(sepX <= trackLeft, $"separator X {sepX} should be ≤ track left {trackLeft}");
    }
}
