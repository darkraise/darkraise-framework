namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridCellControlTests
{
    public DataGridCellControlTests() => ThemeManager.Initialize();

    private sealed class Row
    {
        public string Name { get; set; } = "";
        public string Status { get; set; } = "";
    }

    private sealed class DisposeProbe : Control
    {
        public bool Disposed { get; private set; }

        protected override void OnDisposing() => Disposed = true;
    }

    // Records the local (x, y) an OnMouseDown press resolves to. No explicit size, so it fills
    // whatever rect it is arranged into — its reported local point IS the distance from that
    // rect's origin, which is exactly what the hit-rect==render-rect parity test needs to observe.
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
    }

    private static DataGrid Grid(DataGridColumn col, int rows = 3)
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(col);
        var data = new List<object>();
        for (int i = 0; i < rows; i++)
            data.Add(new Row { Name = $"r{i}", Status = "SENTINEL" });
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
    public void WithCellControl_SetsFactory_AndReturnsSelf()
    {
        var col = new DataGridColumn();
        Func<object, Control> factory = _ => new CheckBox();
        var same = col.WithCellControl(factory);
        Assert.Same(col, same);
        Assert.Same(factory, col.CellControl);
    }

    [Fact]
    public void CellControl_Renders_InTheDataBand()
    {
        // A CheckBox draws FillRoundedRectWithBorder; in a data row it sits below the 36px header.
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => new CheckBox());
        var ctx = Paint(Grid(col));
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && r.Y >= 36);
    }

    [Fact]
    public void CellControl_Render_HasDefaultDensityGap_FromTheLeftEdge()
    {
        // DataGrid-4: a hosted control (e.g. a ToggleSwitch) must not touch the cell's left edge.
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => new CheckBox());
        var ctx = Paint(Grid(col, rows: 1));
        var glyph = ctx.Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y >= 36);
        // Cell origin is contentArea.X = 1 (Paint's Rectangle(1, 1, 298, 198)); the glyph must sit
        // the density default (SpacingMd) inset from it, not flush against it.
        Assert.True(glyph.X >= 1 + ThemeManager.Current.SpacingMd - 1f);
    }

    [Fact]
    public void CellControl_CellPadding_Null_TracksTheDensityDefault()
    {
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => new CheckBox());
        var grid = Grid(col, rows: 1);
        Assert.Null(grid.CellPadding); // unset by default

        var ctx = Paint(grid);
        var glyph = ctx.Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y >= 36);
        Assert.True(System.Math.Abs(glyph.X - (1 + ThemeManager.Current.SpacingMd)) < 1f);
    }

    [Fact]
    public void CellControl_CellPaddingOverride_ChangesTheInset()
    {
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => new CheckBox());
        var grid = Grid(col, rows: 1);
        grid.CellPadding = 20;

        var ctx = Paint(grid);
        var glyph = ctx.Rects.First(r => r.Op == "FillRoundedRectWithBorder" && r.Y >= 36);
        Assert.True(System.Math.Abs(glyph.X - (1 + 20)) < 1f);
    }

    [Fact]
    public void CellControl_HitLocalCoordinates_MatchRenderContentRectOrigin()
    {
        // The structural guarantee: CellContentRect feeds BOTH the hosted-control render call and
        // CellControlHit/CellControlLocal, so a click's local coordinates must be measured from the
        // SAME origin the control was actually drawn at.
        CoordProbe? probe = null;
        var col = new DataGridColumn { Header = "P" }.WithCellControl(_ => probe = new CoordProbe());
        var grid = Grid(col, rows: 1);
        var ctx = Paint(grid);

        // The clip pushed for the hosted control IS the render content rect (CellContentRect) —
        // narrower and shifted right of the raw cell by CellPaddingH on both sides.
        var clip = ctx.Clips.First(c => c.Y >= 36 && System.Math.Abs(c.H - grid.RowHeight) < 2f);
        int clickX = (int)clip.X + 5;
        int clickY = (int)clip.Y + 7;

        grid.RouteLeftClickForTest(clickX, clickY);

        Assert.Equal(5, probe!.LastX);
        Assert.Equal(7, probe.LastY);
    }

    [Fact]
    public void CellControl_SuppressesDefaultCellText()
    {
        var col = new DataGridColumn { Header = "Sel", ValueGetter = o => ((Row)o).Status }.WithCellControl(_ => new CheckBox());
        var ctx = Paint(Grid(col));
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "SENTINEL");
    }

    [Fact]
    public void CellControl_RealizesOneInstancePerRow_AndCachesAcrossRepaints()
    {
        int built = 0;
        var instances = new List<Control>();
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ =>
        {
            built++;
            var c = new CheckBox();
            instances.Add(c);
            return c;
        });
        var grid = Grid(col, rows: 3);

        Paint(grid);
        Assert.Equal(3, built); // one per row

        Paint(grid);
        Assert.Equal(3, built); // cached — not rebuilt on the second paint
    }

    [Fact]
    public void CellControl_Attach_MarksVisualNode()
    {
        Control? made = null;
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => made ??= new CheckBox());
        Paint(Grid(col, rows: 1));
        Assert.NotNull(made);
        Assert.True(made!.IsVisualNode);
    }

    [Fact]
    public void CellControl_ItemsSourceChange_DetachesAndDisposesOldControls()
    {
        var probe = new DisposeProbe();
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => probe);
        var grid = Grid(col, rows: 1);
        Paint(grid);
        Assert.True(probe.IsVisualNode);

        grid.ItemsSource = new List<object> { new Row() }; // replace source → evict old realized controls
        Assert.False(probe.IsVisualNode); // detached
        Assert.True(probe.Disposed); // grid owns factory-built controls → disposes them
    }

    [Fact]
    public void Dispose_DetachesAndDisposesCellControls()
    {
        var probe = new DisposeProbe();
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => probe);
        var grid = Grid(col, rows: 1);
        Paint(grid);

        grid.Dispose();
        Assert.False(probe.IsVisualNode);
        Assert.True(probe.Disposed);
    }

    [Fact]
    public void CellControl_Click_OnHostedCheckBox_Toggles()
    {
        var box = new CheckBox();
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => box);
        var grid = Grid(col, rows: 1);
        Paint(grid); // realize + arrange the control to its cell

        int y = grid.HeaderHeight + grid.RowHeight / 2;
        grid.RouteLeftClickForTest(20, y); // press
        grid.RouteLeftReleaseForTest(20, y); // release → OnClick

        Assert.True(box.IsChecked);
    }

    [Fact]
    public void CellControl_InteractiveClick_SuppressesRowSelection()
    {
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => new CheckBox());
        var grid = Grid(col, rows: 1);
        Paint(grid);

        grid.RouteLeftClickForTest(20, grid.HeaderHeight + grid.RowHeight / 2);
        Assert.Empty(grid.SelectedRows); // a focusable hosted control owns the click
    }

    [Fact]
    public void CellControl_DisplayOnlyClick_StillSelectsRow()
    {
        // A Label is not focusable → the click falls through to normal row selection.
        var col = new DataGridColumn { Header = "Name" }.WithCellControl(o => new Label { Text = ((Row)o).Name });
        var grid = Grid(col, rows: 1);
        Paint(grid);

        grid.RouteLeftClickForTest(20, grid.HeaderHeight + grid.RowHeight / 2);
        Assert.Equal(new[] { 0 }, grid.SelectedRows);
    }

    [Fact]
    public void CellControl_Hover_SetsHostedControlHovered()
    {
        var box = new CheckBox();
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => box);
        var grid = Grid(col, rows: 1);
        Paint(grid);

        grid.RouteMouseMoveForTest(20, grid.HeaderHeight + grid.RowHeight / 2);
        Assert.True(box.IsHovered);
    }

    [Fact]
    public void CellControl_WithExplicitHeight_IsVerticallyCentered_NotStretched()
    {
        // A ProgressBar given an explicit 8px height must render as a centered thin bar, not a
        // 36px-tall block filling the whole cell.
        var col = new DataGridColumn { Header = "P" }.WithCellControl(_ => new ProgressBar { Value = 50, Height = 8 });
        var grid = Grid(col, rows: 1);
        var ctx = Paint(grid);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Y >= 36 && r.H < 16);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Y >= 36 && r.H > grid.RowHeight - 4);
    }

    [Fact]
    public void CellControl_WithoutExplicitSize_FillsTheCell()
    {
        // A CheckBox (no explicit size) still fills the cell — unchanged from header hosting.
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => new CheckBox());
        var ctx = Paint(Grid(col, rows: 1));
        // The per-cell clip is the full RowHeight (the control was arranged to fill, then clipped).
        Assert.Contains(ctx.Clips, c => System.Math.Abs(c.H - 36) < 2f);
    }

    [Fact]
    public void CellControl_HandCursorControl_IsInteractive_ReceivesPress_AndSuppressesSelection()
    {
        // RatingGroup is mouse-interactive (Cursor = Hand) but NOT Focusable. The press must still be
        // routed to it (committing a rating) and must suppress row selection.
        // Width = 150: comfortably wider than the RatingGroup's own 92px intent plus the default cell
        // padding on both sides (150 - 2*SpacingMd(12) = 126 > 92), so it still renders at its natural
        // width, centered — not force-squashed to the padded content width.
        RatingGroup? rating = null;
        var col = new DataGridColumn { Header = "Rate", Width = 150 }.WithCellControl(_ =>
            rating = new RatingGroup
            {
                Max = 5,
                IconSize = 16,
                Gap = 3,
                Width = 92,
                Height = 24,
            }
        );
        var grid = Grid(col, rows: 1);
        Paint(grid);

        int y = grid.HeaderHeight + grid.RowHeight / 2;
        grid.RouteLeftClickForTest(70, y); // past the first stars
        grid.RouteLeftReleaseForTest(70, y);

        Assert.True(rating!.Value > 0); // the press reached the rating (not the row)
        Assert.Empty(grid.SelectedRows); // interactive control consumed the click
    }

    [Fact]
    public void CellControl_SliderDrag_UsesCoordinatesConsistentWithThePress()
    {
        // A centered Slider (explicit width < cell width) introduces a horizontal centering offset.
        // The drag must use the SAME coordinate origin as the press, else the value jumps.
        Slider? slider = null;
        var col = new DataGridColumn { Header = "Vol", Width = 200 }.WithCellControl(_ =>
            slider = new Slider
            {
                Min = 0,
                Max = 100,
                Width = 100,
                Height = 20,
            }
        );
        var grid = new DataGrid { Width = 300, Height = 120 };
        grid.Columns.Add(col);
        grid.ItemsSource = new List<object> { new Row() };
        Paint(grid);

        int y = grid.HeaderHeight + grid.RowHeight / 2;
        int centerX = 1 + 100; // cell origin x=1, 200-wide cell → centre at x=101; slider centred → local 50
        grid.RouteLeftClickForTest(centerX, y); // press at the slider centre → ~50
        double pressValue = slider!.Value;
        grid.RouteMouseMoveForTest(centerX, y); // drag to the SAME point → value must not jump
        double dragValue = slider.Value;
        grid.RouteLeftReleaseForTest(centerX, y);

        Assert.InRange(pressValue, 45, 55);
        Assert.InRange(dragValue, 45, 55); // bug: drag ignored the offset → value pinned high (~100)
    }

    [Fact]
    public void CellControlColumn_IsNotEditable()
    {
        var col = new DataGridColumn { Header = "Sel" }.WithCellControl(_ => new CheckBox());
        col.IsReadOnly = false;
        col.Editor = EditorKind.Text;
        col.SetValue = (_, _) => { };
        Assert.False(col.Editable);
    }

    [Fact]
    public void Hosted_Factory_WiresBuildTextAndSortable()
    {
        var col = DataGridColumn.Hosted<Row>(
            "Status",
            build: r => new Label { Text = r.Status },
            text: r => r.Status,
            width: 120
        );

        Assert.NotNull(col.CellControl);
        Assert.Equal("Status", col.Header);
        Assert.Equal(120, col.Width);
        Assert.Equal("Up", col.ValueGetter!(new Row { Status = "Up" }));
        Assert.True(col.Sortable); // text given → sortable
    }

    [Fact]
    public void Hosted_Factory_NoText_IsNotSortable()
    {
        var col = DataGridColumn.Hosted<Row>("Actions", build: _ => new Button { Text = "Go" });
        Assert.False(col.Sortable);
        Assert.Null(col.ValueGetter);
    }
}
