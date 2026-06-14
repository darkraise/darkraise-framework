namespace Darkraise.Tests.Win32UI;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridNumberEditTests
{
    public DataGridNumberEditTests() => ThemeManager.Initialize();

    private sealed class Money
    {
        public double Amount { get; set; }
    }

    // A Number column built inline (the ergonomic Number<T> factory arrives in Task 2).
    private static DataGrid MakeNumberGrid(out List<Money> rows)
    {
        rows = new List<Money>
        {
            new() { Amount = 10 },
            new() { Amount = 20 },
        };
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Amount",
                Flex = 1,
                Editor = EditorKind.Number,
                ValueGetter = o => ((Money)o!).Amount.ToString("F2", CultureInfo.InvariantCulture),
                GetEditValue = o => ((Money)o!).Amount.ToString("R", CultureInfo.InvariantCulture),
                SetValue = (o, v) => ((Money)o!).Amount = (double)v!,
            }
        );
        grid.ItemsSource = rows;
        return grid;
    }

    [Fact]
    public void NumberEdit_SeedsEditableString_AndCommitsParsedDouble()
    {
        var grid = MakeNumberGrid(out var rows);
        object? edited = null;
        grid.CellEdited += (_, e) => edited = e.NewValue;

        grid.BeginEditForTest(0, 0);
        Assert.Equal("10", grid.EditorTextForTest); // "R" round-trip seed, not "10.00"

        grid.PressKeyForTest(0x08); // backspace the "10"
        grid.PressKeyForTest(0x08);
        grid.TypeCharForTest('4');
        grid.TypeCharForTest('2');
        grid.PressKeyForTest(0x0D); // commit

        Assert.False(grid.IsEditingForTest);
        Assert.Equal(42d, rows[0].Amount);
        Assert.Equal(42d, edited); // CellEdited carries the typed double, not a string
    }

    [Fact]
    public void NumberEdit_EmptyInput_ClosesWithoutWriting()
    {
        var grid = MakeNumberGrid(out var rows);
        bool edited = false;
        grid.CellEdited += (_, _) => edited = true;

        grid.BeginEditForTest(0, 0);
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08); // now empty
        Assert.Equal("", grid.EditorTextForTest);
        grid.PressKeyForTest(0x0D);

        Assert.False(grid.IsEditingForTest); // closed
        Assert.Equal(10d, rows[0].Amount); // unchanged
        Assert.False(edited);
    }

    [Fact]
    public void NumberEdit_InvalidInput_VetoesAndFlagsInvalid()
    {
        var grid = MakeNumberGrid(out var rows);
        grid.BeginEditForTest(0, 0);
        grid.TypeCharForTest('x'); // "10x" — parses to nothing (no input filter yet in Task 1)
        grid.PressKeyForTest(0x0D);

        Assert.True(grid.IsEditingForTest); // parse failure keeps the editor open
        Assert.True(grid.EditorInvalidForTest); // flagged invalid
        Assert.Equal(10d, rows[0].Amount); // not written
    }

    [Fact]
    public void NumberEdit_TypingClearsInvalidFlag()
    {
        var grid = MakeNumberGrid(out _);
        grid.BeginEditForTest(0, 0);
        grid.TypeCharForTest('x');
        grid.PressKeyForTest(0x0D);
        Assert.True(grid.EditorInvalidForTest);

        grid.PressKeyForTest(0x08); // delete the 'x' → "10"
        Assert.False(grid.EditorInvalidForTest); // editing clears the invalid flag
    }

    [Fact]
    public void NumberEdit_NoChange_ClosesWithoutEvent()
    {
        var grid = MakeNumberGrid(out _);
        bool committingFired = false,
            editedFired = false;
        grid.CellEditCommitting += (_, _) => committingFired = true;
        grid.CellEdited += (_, _) => editedFired = true;

        grid.BeginEditForTest(0, 0); // seeded "10"
        grid.PressKeyForTest(0x0D); // commit unchanged

        Assert.False(grid.IsEditingForTest);
        Assert.False(committingFired);
        Assert.False(editedFired);
    }

    [Fact]
    public void NumberEdit_ReformatSameValue_IsNoChange()
    {
        var grid = MakeNumberGrid(out _);
        bool editedFired = false;
        grid.CellEdited += (_, _) => editedFired = true;

        grid.BeginEditForTest(0, 0); // seed "10"
        grid.TypeCharForTest('.');
        grid.TypeCharForTest('0'); // "10.0" — same value as 10
        grid.PressKeyForTest(0x0D);

        Assert.False(editedFired); // 10.0 == 10 → no write, no event
    }
}
