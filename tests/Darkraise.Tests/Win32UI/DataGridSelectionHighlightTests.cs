namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridSelectionHighlightTests
{
    public DataGridSelectionHighlightTests() => ThemeManager.Initialize();

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    private static DataGrid MakeGrid()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => (string)o,
            }
        );
        var rows = new List<object>();
        for (int i = 0; i < 4; i++)
            rows.Add($"r{i}");
        grid.ItemsSource = rows;
        return grid;
    }

    private sealed class EditableRow(string name)
    {
        public string Name { get; set; } = name;
    }

    // Two flex columns so a cell rect is provably narrower than the full row width (D18 tests need to
    // tell "just the focused cell" apart from "the whole row").
    private static DataGrid MakeEditableGrid()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<EditableRow>("Name", r => r.Name, (r, v) => r.Name = v));
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Note",
                Flex = 1,
                ValueGetter = o => ((EditableRow)o).Name,
            }
        );
        var rows = new List<object>();
        for (int i = 0; i < 4; i++)
            rows.Add(new EditableRow($"r{i}"));
        grid.ItemsSource = rows;
        return grid;
    }

    private static RecordingDrawingContext PaintContent(DataGrid g)
    {
        var ctx = new RecordingDrawingContext();
        g.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx;
    }

    private static RecordingDrawingContext PaintForeground(DataGrid g)
    {
        var ctx = new RecordingDrawingContext();
        g.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx;
    }

    [Fact]
    public void ShowSelectionHighlight_DefaultsTrue()
    {
        Assert.True(MakeGrid().ShowSelectionHighlight);
    }

    [Fact]
    public void SelectionFill_IsPainted_WhenHighlightOn()
    {
        var grid = MakeGrid();
        grid.SelectRows(0);
        var tokens = ThemeManager.Current;
        // The selection fill is a plain FillRectangle in the DATA band (the header fill is above y=36;
        // AlternativeMode also paints FillRectangle stripes, so the SelectionFill color disambiguates).
        Assert.Contains(
            PaintContent(grid).Rects,
            r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill) && r.Y >= 36
        );
    }

    [Fact]
    public void SelectionFill_IsSuppressed_WhenHighlightOff()
    {
        var grid = MakeGrid();
        grid.ShowSelectionHighlight = false;
        grid.SelectRows(0);
        var tokens = ThemeManager.Current;
        Assert.DoesNotContain(
            PaintContent(grid).Rects,
            r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill) && r.Y >= 36
        );
    }

    [Fact]
    public void SelectionOutline_IsPainted_WhenHighlightOn()
    {
        var grid = MakeGrid();
        grid.SelectRows(0);
        Assert.Contains(PaintForeground(grid).Rects, r => r.Op == "DrawRectangle");
    }

    [Fact]
    public void SelectionOutline_IsSuppressed_WhenHighlightOff()
    {
        var grid = MakeGrid();
        grid.ShowSelectionHighlight = false;
        grid.SelectRows(0);
        Assert.DoesNotContain(PaintForeground(grid).Rects, r => r.Op == "DrawRectangle");
    }

    [Fact]
    public void Selection_StillTracked_AndEventsFire_WhenHighlightOff()
    {
        var grid = MakeGrid();
        grid.ShowSelectionHighlight = false;
        grid.SelectionMode = DataGridSelectionMode.Multiple;
        int? changed = null;
        grid.SelectionChanged += i => changed = i;

        grid.SelectRows(0, 2);

        Assert.Equal(new[] { 0, 2 }, grid.SelectedRows);
        Assert.NotNull(changed); // selection logic + events unaffected by the visual flag
    }

    [Fact]
    public void CellSelection_Fill_IsSuppressed_WhenHighlightOff()
    {
        var grid = MakeGrid();
        grid.SelectionUnit = DataGridSelectionUnit.Cell;
        grid.ShowSelectionHighlight = false;
        grid.SelectCell(0, 0);
        var tokens = ThemeManager.Current;
        Assert.DoesNotContain(
            PaintContent(grid).Rects,
            r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill) && r.Y >= 36
        );
    }

    [Fact]
    public void SelectionFill_IsIdentical_EnabledVsDisabled()
    {
        // G3: disabled is the renderer's opacity dim, not a per-control recolor — the
        // selection fill itself must not swap to a neutral color when Enabled is false.
        // AlternativeMode is turned off so the sole data-band FillRectangle is unambiguously the
        // selection fill (striped rows would otherwise also match op+Y).
        var enabledGrid = MakeGrid();
        enabledGrid.AlternativeMode = false;
        enabledGrid.SelectRows(0);
        var enabledFill = PaintContent(enabledGrid).Rects.First(r => r.Op == "FillRectangle" && r.Y >= 36);

        var disabledGrid = MakeGrid();
        disabledGrid.AlternativeMode = false;
        disabledGrid.Enabled = false;
        disabledGrid.SelectRows(0);
        var disabledFill = PaintContent(disabledGrid).Rects.First(r => r.Op == "FillRectangle" && r.Y >= 36);

        Assert.Equal(enabledFill.Color, disabledFill.Color);
    }

    // ── D18: inline-editable grids dim the selection fill and add a crisp focused-cell cue ──

    [Fact]
    public void SelectionFill_UsesDimmerTint_WhenGridIsInlineEditable()
    {
        var grid = MakeEditableGrid();
        grid.SelectRows(0);
        var tokens = ThemeManager.Current;
        var dimmer = tokens.Primary.Base.WithAlpha(22);

        var rects = PaintContent(grid).Rects;
        Assert.Contains(rects, r => r.Op == "FillRectangle" && r.Color == dimmer && r.Y >= 36);
        Assert.DoesNotContain(rects, r => r.Op == "FillRectangle" && r.Color == tokens.SelectionFill && r.Y >= 36);
    }

    [Fact]
    public void FocusedCell_PaintsFullSelectionFill_AsCrispCue_WhenInlineEditable_InRowUnit()
    {
        var grid = MakeEditableGrid(); // SelectionUnit defaults to Row — no cell concept otherwise
        grid.SelectRows(1);
        var tokens = ThemeManager.Current;

        var foregroundRects = PaintForeground(grid).Rects;
        var cue = Assert.Single(foregroundRects, r => r.Op == "FillRectangle");
        Assert.Equal(tokens.SelectionFill, cue.Color);
        Assert.True(cue.W < 298, "the cue must cover only the focused cell, not the whole row");
    }

    [Fact]
    public void NonEditableGrid_SelectionFill_IsByteIdentical_NoExtraCellCue()
    {
        var grid = MakeGrid();
        grid.SelectRows(0);
        var tokens = ThemeManager.Current;

        Assert.Contains(PaintContent(grid).Rects, r => r.Op == "FillRectangle" && r.Color == tokens.SelectionFill && r.Y >= 36);
        Assert.DoesNotContain(PaintForeground(grid).Rects, r => r.Op == "FillRectangle");
    }

    [Fact]
    public void ShowSelectionBorder_DefaultsTrue()
    {
        Assert.True(MakeGrid().ShowSelectionBorder);
    }

    [Fact]
    public void SelectionOutline_IsSuppressed_WhenBorderOff()
    {
        var grid = MakeGrid();
        grid.ShowSelectionBorder = false;
        grid.SelectRows(0);
        Assert.DoesNotContain(PaintForeground(grid).Rects, r => r.Op == "DrawRectangle");
    }

    [Fact]
    public void SelectionFill_IsPainted_WhenBorderOff()
    {
        var grid = MakeGrid();
        grid.ShowSelectionBorder = false;
        grid.SelectRows(0);
        var tokens = ThemeManager.Current;
        Assert.Contains(
            PaintContent(grid).Rects,
            r => r.Op == "FillRectangle" && SameRgb(r.Color, tokens.SelectionFill) && r.Y >= 36
        );
    }
}
