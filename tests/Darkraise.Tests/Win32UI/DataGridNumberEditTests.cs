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

    // A Number column built inline (no factory) — its GetEditValue returns the typed double.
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
                IsReadOnly = false,
                ValueGetter = o => ((Money)o!).Amount.ToString("F2", CultureInfo.InvariantCulture),
                GetEditValue = o => o is Money m ? (object?)m.Amount : null,
                SetValue = (o, v) => ((Money)o!).Amount = (double)v!,
            }
        );
        grid.ItemsSource = rows;
        return grid;
    }

    private static DataGrid MakeFactoryNumberGrid(out List<Money> rows)
    {
        rows = new List<Money>
        {
            new() { Amount = 10 },
            new() { Amount = 20 },
        };
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Number<Money>("Amount", x => x.Amount, (x, v) => x.Amount = v));
        grid.ItemsSource = rows;
        return grid;
    }

    [Fact]
    public void NumberEdit_SeedsValue_AndCommitsDouble()
    {
        var grid = MakeNumberGrid(out var rows);
        object? edited = null;
        grid.CellEdited += (_, e) => edited = e.NewValue;

        grid.BeginEditForTest(0, 0);
        Assert.Equal("10", grid.EditorTextForTest); // the hosted NumberInput seeds with the value

        grid.SetEditorNumberForTest(42);
        grid.CommitEditForTest();

        Assert.False(grid.IsEditingForTest);
        Assert.Equal(42d, rows[0].Amount);
        Assert.Equal(42d, edited);
    }

    [Fact]
    public void NumberEdit_TypedText_CommitsParsedDouble()
    {
        var grid = MakeFactoryNumberGrid(out var rows);
        grid.BeginEditForTest(1, 0); // Amount = 20
        grid.SetEditorTextForTest("7.25"); // what the native edit would hold after typing
        grid.CommitEditForTest();

        Assert.Equal(7.25d, rows[1].Amount);
    }

    [Fact]
    public void NumberEdit_EmptyValue_NoOpCloses()
    {
        var grid = MakeFactoryNumberGrid(out var rows);
        grid.BeginEditForTest(0, 0); // Amount = 10
        grid.SetEditorTextForTest(""); // cleared field
        grid.CommitEditForTest();

        Assert.False(grid.IsEditingForTest);
        Assert.Equal(10d, rows[0].Amount); // empty → no write
    }

    [Fact]
    public void NumberEdit_NoChange_NoEvents()
    {
        var grid = MakeFactoryNumberGrid(out _);
        bool edited = false;
        grid.CellEdited += (_, _) => edited = true;

        grid.BeginEditForTest(0, 0); // seeded 10, unchanged
        grid.CommitEditForTest();

        Assert.False(grid.IsEditingForTest);
        Assert.False(edited);
    }

    [Fact]
    public void NumberFactory_WiresDisplaySeedAndSetter()
    {
        var m = new Money { Amount = 10 };
        var col = DataGridColumn.Number<Money>("Amount", x => x.Amount, (x, v) => x.Amount = v, decimals: 2);

        Assert.Equal("Amount", col.Header);
        Assert.Equal(EditorKind.Number, col.Editor);
        Assert.True(col.Editable);
        Assert.Equal("10.00", col.ValueGetter!(m)); // display uses Decimals
        Assert.Equal(10d, col.GetEditValue!(m)); // edit seed is the typed double

        col.SetValue!(m, 7.5d);
        Assert.Equal(7.5d, m.Amount);
    }

    [Fact]
    public void NumberFactory_HonorsExplicitFormat()
    {
        var m = new Money { Amount = 1234.5 };
        var col = DataGridColumn.Number<Money>("Amt", x => x.Amount, (x, v) => x.Amount = v, format: "N1");
        Assert.Equal("1,234.5", col.ValueGetter!(m)); // "N1" → thousands + 1 decimal
    }

    [Fact]
    public void NumberFactory_WiresStepMinMax()
    {
        var col = DataGridColumn.Number<Money>("Amt", x => x.Amount, (x, v) => x.Amount = v, step: 5, min: 0, max: 100);
        Assert.Equal(5d, col.NumberStep);
        Assert.Equal(0d, col.NumberMin);
        Assert.Equal(100d, col.NumberMax);
    }
}
