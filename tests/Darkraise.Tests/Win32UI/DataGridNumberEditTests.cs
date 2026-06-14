namespace Darkraise.Tests.Win32UI;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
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
        grid.TypeCharForTest('.'); // "10." — valid so far
        grid.TypeCharForTest('.'); // "10.." — passes the lenient filter but TryParse rejects it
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
        grid.TypeCharForTest('.');
        grid.TypeCharForTest('.'); // "10.." — passes filter but TryParse rejects on commit
        grid.PressKeyForTest(0x0D);
        Assert.True(grid.EditorInvalidForTest);

        grid.PressKeyForTest(0x08); // delete one '.' → "10."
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

    [Fact]
    public void NumberFactory_WiresDisplaySeedAndSetter()
    {
        var m = new Money { Amount = 10 };
        var col = DataGridColumn.Number<Money>("Amount", x => x.Amount, (x, v) => x.Amount = v, decimals: 2);

        Assert.Equal("Amount", col.Header);
        Assert.Equal(EditorKind.Number, col.Editor);
        Assert.True(col.Editable);
        Assert.Equal("10.00", col.ValueGetter!(m)); // display uses Decimals
        Assert.Equal("10", col.GetEditValue!(m)); // editable seed is the round-trip value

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
    public void NumberInput_RejectsNonNumericChars()
    {
        var grid = MakeFactoryNumberGrid(out _);
        grid.BeginEditForTest(0, 0); // seed "10"

        grid.TypeCharForTest('a'); // letter: ignored
        grid.TypeCharForTest('!'); // symbol: ignored
        Assert.Equal("10", grid.EditorTextForTest);

        grid.TypeCharForTest('5'); // digit: accepted
        grid.TypeCharForTest('.'); // decimal point: accepted
        Assert.Equal("105.", grid.EditorTextForTest);
    }

    [Fact]
    public void NumberFactory_EndToEndEdit_WritesDouble()
    {
        var grid = MakeFactoryNumberGrid(out var rows);
        grid.BeginEditForTest(1, 0); // Amount = 20, seed "20"
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08);
        grid.TypeCharForTest('7');
        grid.TypeCharForTest('.');
        grid.TypeCharForTest('2');
        grid.TypeCharForTest('5');
        grid.PressKeyForTest(0x0D);

        Assert.Equal(7.25d, rows[1].Amount);
    }

    [Fact]
    public void InvalidNumber_PaintsDestructiveBorder_ThenClearsOnEdit()
    {
        var grid = MakeFactoryNumberGrid(out _);
        grid.BeginEditForTest(0, 0);
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08); // ""
        grid.TypeCharForTest('-'); // "-" passes the filter but fails to parse
        grid.PressKeyForTest(0x0D); // commit → invalid, editor stays open
        Assert.True(grid.EditorInvalidForTest);

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));
        var error = ThemeManager.Current.Destructive.Base;
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "DrawRoundedRect" && r.Color.R == error.R && r.Color.G == error.G && r.Color.B == error.B
        );

        // Typing a digit clears the invalid flag, so the border returns to the accent.
        grid.TypeCharForTest('5'); // "-5"
        Assert.False(grid.EditorInvalidForTest);
        var ctx2 = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx2, new Rectangle(1, 1, 298, 198));
        var accent = ThemeManager.Current.Primary.Base;
        Assert.Contains(
            ctx2.Rects,
            r => r.Op == "DrawRoundedRect" && r.Color.R == accent.R && r.Color.G == accent.G && r.Color.B == accent.B
        );
    }
}
