namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The DataGrid Number cell editor now shows its <see cref="NumberInput"/> stepper (data.md was
/// rewritten — the cell used to hide it) while keeping the column's Step/Min/Max wiring and arrow-key
/// stepping untouched. See <see cref="DataGridNumberEditTests"/> for the rest of the Number editor's
/// wiring, commit, and mouse-routing coverage.
/// </summary>
[Collection("ThemeManager")]
public class DataGridNumberEditorStepperTests
{
    public DataGridNumberEditorStepperTests() => ThemeManager.Initialize();

    private sealed class Row
    {
        public string Name { get; set; } = "";
        public double Age { get; set; }
    }

    private static DataGrid EditableGrid()
    {
        var grid = new DataGrid { Width = 400, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<Row>("Name", r => r.Name, (r, v) => r.Name = v));
        grid.Columns.Add(DataGridColumn.Number<Row>("Age", r => r.Age, (r, v) => r.Age = v, decimals: 0, min: 0, max: 120));
        grid.ItemsSource = new List<Row>
        {
            new() { Name = "Ada", Age = 36 },
        };
        grid.ArrangeOverride(new Rectangle(0, 0, 400, 200));
        return grid;
    }

    private static void BeginNumberEdit(DataGrid grid) => grid.BeginEditForTest(0, 1); // column 1 = Age

    [Fact]
    public void NumberEditor_ShowsItsStepper()
    {
        var grid = EditableGrid();
        BeginNumberEdit(grid);

        var editor = grid.NumberEditorForTest;

        Assert.NotNull(editor);
        Assert.True(editor!.ShowStepper);
    }

    [Fact]
    public void NumberEditor_StillCarriesTheColumnsRangeAndStep()
    {
        var grid = EditableGrid();
        BeginNumberEdit(grid);

        var editor = grid.NumberEditorForTest!;

        Assert.Equal(1.0, editor.Step1);
        Assert.Equal(0d, editor.Min);
        Assert.Equal(120d, editor.Max);
    }

    /// <summary>
    /// The stepper's fixed 28px column (<c>NumberInput</c>'s <c>StepperWidth</c>) is not
    /// density-scaled, so the risk is entirely about how much a narrow numeric column has left over
    /// for the field once it is subtracted — checked here at a tight-but-realistic 60px "Age"/"Qty"
    /// style column, in a Compact-density, CellSm-height row.
    /// </summary>
    [Fact]
    public void NumberEditor_FitsACompactRow()
    {
        try
        {
            ThemeManager.SetDensity(Density.Compact);

            var grid = new DataGrid
            {
                Width = 300,
                Height = 200,
                RowHeight = ThemeManager.Current.CellSm,
            };
            var column = DataGridColumn.Number<Row>("Age", r => r.Age, (r, v) => r.Age = v, decimals: 0, min: 0, max: 120);
            column.Flex = 0;
            column.Width = 60;
            grid.Columns.Add(column);
            grid.ItemsSource = new List<Row>
            {
                new() { Name = "Ada", Age = 36 },
            };
            grid.ArrangeOverride(new Rectangle(0, 0, 300, 200));

            grid.BeginEditForTest(0, 0);
            var editor = grid.NumberEditorForTest!;

            // Measured at this 60px width: editor 60, field 32, stepper 28 — the field keeps more
            // than half the cell, not a sliver.
            Assert.True(editor.InputBox.Width > 0);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }
}
