namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridHeaderControlTests
{
    public DataGridHeaderControlTests() => ThemeManager.Initialize();

    // Records the local (x, y) an OnMouseDown press resolves to, and drops a 1x1 render marker at
    // its own content-area origin. Since VisualTreeRenderer.Render draws AFTER the caller's
    // ctx.Translate(x+offX, originY+offY), the marker's recorded (transformed) position IS the
    // render content-rect origin — the parity test reads it back from ctx.Rects and compares it
    // against the hit-test's local coordinates.
    private sealed class CoordProbe : Control
    {
        public CoordProbe() => Focusable = true;

        public int? LastX;
        public int? LastY;

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            LastX = x;
            LastY = y;
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            base.OnPaintContent(ctx, contentArea);
            ctx.FillRectangle(contentArea.X, contentArea.Y, 1, 1, Color.FromArgb(255, 1, 2, 3));
        }
    }

    [Fact]
    public void WithHeaderControl_SetsContent_AndReturnsSelf()
    {
        var col = new DataGridColumn();
        var box = new CheckBox();
        var same = col.WithHeaderControl(box);
        Assert.Same(col, same);
        Assert.Same(box, col.HeaderContent);
    }

    private static DataGrid MakeGrid(DataGridColumn col, int rows = 3)
    {
        var grid = new DataGrid
        {
            Width = 300,
            Height = 200,
            IsSortable = true,
        };
        grid.Columns.Add(col);
        var data = new List<object>();
        for (int i = 0; i < rows; i++)
            data.Add($"r{i}");
        grid.ItemsSource = data;
        return grid;
    }

    private static RecordingDrawingContext Paint(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx;
    }

    [Fact]
    public void HeaderContent_Renders_InTheHeaderCell()
    {
        // A CheckBox draws its indicator box via FillRoundedRectWithBorder in the header band.
        var col = new DataGridColumn { Header = "Sel", Width = 60 }.WithHeaderControl(new CheckBox());
        var ctx = Paint(MakeGrid(col));
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Y < 36);
    }

    [Fact]
    public void HeaderContent_SuppressesDefaultHeaderText()
    {
        var col = new DataGridColumn { Header = "Name" }.WithHeaderControl(new CheckBox());
        var ctx = Paint(MakeGrid(col));
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "Name");
    }

    [Fact]
    public void HeaderContent_TakesPrecedenceOverHeaderPaint()
    {
        var col = new DataGridColumn { Header = "X" }.WithHeaderControl(new CheckBox());
        col.HeaderPaint = c => c.Context.FillEllipse(0, 0, 5, 5, c.Tokens.Primary.Base); // must NOT run
        var ctx = Paint(MakeGrid(col));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillEllipse");
    }

    [Fact]
    public void HeaderContent_Attach_MarksVisualNode_AndDetachOnReassign()
    {
        var first = new CheckBox();
        var col = new DataGridColumn().WithHeaderControl(first);
        var grid = MakeGrid(col);
        Paint(grid);
        Assert.True(first.IsVisualNode); // attached as a visual node

        col.HeaderContent = new CheckBox(); // reassign
        Paint(grid);
        Assert.False(first.IsVisualNode); // old control detached (not disposed)
    }

    [Fact]
    public void HeaderContent_RenderIsClippedToTheHeaderCell()
    {
        var col = new DataGridColumn { Header = "Sel", Width = 60 }.WithHeaderControl(new CheckBox());
        var ctx = Paint(MakeGrid(col));
        // The per-cell clip has height == HeaderHeight (36); the data-area clip is much taller.
        Assert.Contains(ctx.Clips, c => System.Math.Abs(c.H - 36) < 2f);
    }

    [Fact]
    public void HeaderContent_Composite_PropagatesVisualNodeToChildren()
    {
        // A container hosting a child: PropagateVisualMode must mark the whole subtree as visual nodes
        // (otherwise the child won't render / hit-test / tick). Assert the child directly — robust to
        // the panel's layout, unlike asserting the child's draw calls.
        var child = new CheckBox();
        var panel = new Panel { Width = 80, Height = 36 };
        panel.Add(child);
        var col = new DataGridColumn { Header = "C", Width = 80 }.WithHeaderControl(panel);
        Paint(MakeGrid(col));
        Assert.True(child.IsVisualNode);
    }

    [Fact]
    public void HeaderControl_Click_TogglesHostedCheckBox_AndDoesNotSort()
    {
        var box = new CheckBox();
        var col = new DataGridColumn { Header = "Sel", Sortable = true }.WithHeaderControl(box);
        var grid = MakeGrid(col);
        Paint(grid); // attach + arrange the control to the header cell

        int y = grid.HeaderHeight / 2;
        grid.RouteLeftClickForTest(20, y); // press
        grid.RouteLeftReleaseForTest(20, y); // release → OnClick

        Assert.True(box.IsChecked); // the hosted control handled the click
        Assert.Null(grid.Columns[0].SortDirection); // the grid did not sort
    }

    [Fact]
    public void HeaderControl_Hover_SetsHostedControlHovered()
    {
        var box = new CheckBox();
        var col = new DataGridColumn { Header = "Sel" }.WithHeaderControl(box);
        var grid = MakeGrid(col);
        Paint(grid);

        grid.RouteMouseMoveForTest(20, grid.HeaderHeight / 2);
        Assert.True(box.IsHovered);
    }

    [Fact]
    public void Dispose_DetachesHostedControls_WithoutDisposing()
    {
        var box = new CheckBox();
        var col = new DataGridColumn().WithHeaderControl(box);
        var grid = MakeGrid(col);
        Paint(grid); // attach
        Assert.True(box.IsVisualNode);

        grid.Dispose();
        Assert.False(box.IsVisualNode); // detached
        Assert.Null(box.OwnerWindow);
    }

    [Fact]
    public void HeaderControl_FillsAndLeftAligns_ByDefault()
    {
        // Default (Left) fills the cell, inset by the default header padding (DataGrid-7): the
        // glyph sits the density default (SpacingMd) from the left edge, not flush against it.
        var col = new DataGridColumn { Header = "Sel", Width = 44 }.WithHeaderControl(new CheckBox());
        var ctx = Paint(MakeGrid(col));
        var glyph = ctx.Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y < 36);
        Assert.True(System.Math.Abs(glyph.X - (1 + ThemeManager.Current.SpacingMd)) < 1f);
    }

    [Fact]
    public void HeaderControl_HeaderPadding_Null_TracksTheDensityDefault()
    {
        var col = new DataGridColumn { Header = "Sel", Width = 60 }.WithHeaderControl(new CheckBox());
        var grid = MakeGrid(col);
        Assert.Null(grid.HeaderPadding); // unset by default

        var ctx = Paint(grid);
        var glyph = ctx.Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y < 36);
        Assert.True(System.Math.Abs(glyph.X - (1 + ThemeManager.Current.SpacingMd)) < 1f);
    }

    [Fact]
    public void HeaderControl_HeaderPaddingOverride_ChangesTheInset()
    {
        var col = new DataGridColumn { Header = "Sel", Width = 60 }.WithHeaderControl(new CheckBox());
        var grid = MakeGrid(col);
        grid.HeaderPadding = 20;

        var ctx = Paint(grid);
        var glyph = ctx.Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y < 36);
        Assert.True(System.Math.Abs(glyph.X - (1 + 20)) < 1f);
    }

    [Fact]
    public void HeaderControl_HeaderPadding_FallsBackTo_CellPadding()
    {
        // HeaderPadding unset → CellPadding, per the fallback chain (HeaderPadding → CellPadding → SpacingMd).
        var col = new DataGridColumn { Header = "Sel", Width = 60 }.WithHeaderControl(new CheckBox());
        var grid = MakeGrid(col);
        grid.CellPadding = 18;
        Assert.Null(grid.HeaderPadding);

        var ctx = Paint(grid);
        var glyph = ctx.Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y < 36);
        Assert.True(System.Math.Abs(glyph.X - (1 + 18)) < 1f);
    }

    [Fact]
    public void HeaderControl_HitLocalCoordinates_MatchRenderContentOrigin()
    {
        // The structural guarantee: HeaderControlFit computes the padded inset once, consumed by
        // BOTH RenderHeaderControl and HeaderControlHit, so a click's local coordinates must be
        // measured from the SAME origin the control was actually drawn at.
        CoordProbe? probe = null;
        var col = new DataGridColumn { Header = "P", Width = 120 };
        col.HeaderContent = probe = new CoordProbe();
        var grid = MakeGrid(col);
        var ctx = Paint(grid);

        var marker = ctx.Rects.First(r => r.Op == "FillRectangle" && r.Y < 36 && r.W <= 1.5f && r.H <= 1.5f);
        int clickX = (int)marker.X + 6;
        int clickY = (int)marker.Y + 4;

        grid.RouteLeftClickForTest(clickX, clickY);

        Assert.Equal(6, probe!.LastX);
        Assert.Equal(4, probe.LastY);
    }

    [Fact]
    public void HeaderControl_CentersGlyph_WhenColumnAlignmentCenter()
    {
        var col = new DataGridColumn
        {
            Header = "Sel",
            Width = 44,
            Alignment = DataGridColumnAlignment.Center,
        }.WithHeaderControl(new CheckBox());
        var ctx = Paint(MakeGrid(col));
        // The unchecked glyph sits centered in the 44px header cell, not flush left.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Y < 36 && r.X >= 10);
    }

    [Fact]
    public void HeaderControl_Center_ClickStillToggles()
    {
        var box = new CheckBox();
        var col = new DataGridColumn
        {
            Header = "Sel",
            Width = 44,
            Alignment = DataGridColumnAlignment.Center,
        }.WithHeaderControl(box);
        var grid = MakeGrid(col);
        Paint(grid);

        int y = grid.HeaderHeight / 2;
        grid.RouteLeftClickForTest(22, y); // centre of the 44px cell
        grid.RouteLeftReleaseForTest(22, y);
        Assert.True(box.IsChecked);
    }

    [Fact]
    public void HeaderControl_ReleaseOffControl_DoesNotClick()
    {
        var box = new CheckBox();
        var col = new DataGridColumn { Header = "Sel" }.WithHeaderControl(box);
        var grid = MakeGrid(col);
        Paint(grid);

        int y = grid.HeaderHeight / 2;
        grid.RouteLeftClickForTest(20, y); // press on the control
        grid.RouteLeftReleaseForTest(20, y + 500); // release far below the header band
        Assert.False(box.IsChecked); // drag-off release must NOT toggle
    }
}
