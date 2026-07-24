namespace Darkraise.Tests.Win32UI;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The DataGrid Number editor: a <see cref="NumberInput"/> hosted compositely through the
/// <see cref="InlineEditorHost"/> seam (stepper hidden — arrow keys step), wired to the column's
/// Step/Min/Max, committing the control's clamped <c>Value</c> (never text parsing), with the
/// keystroke-level numeric character filter on the inner field.
/// </summary>
/// <remarks>
/// Headless limits: without a real window the inner field's native EDIT is never created, so
/// caret behaviour, typed-keystroke insertion, clipboard, and the right-click context menu are
/// not unit-testable — those need manual verification in the demo. What IS asserted here is the
/// wiring (editor kind, Step/Min/Max, stepper hidden), the clamped commit value, the arrow-key
/// step path (via the control's explicit-modifier seam), the filter predicate, and the
/// mouse-routing guard that keeps a click inside the editor from closing its own session.
/// </remarks>
[Collection("ThemeManager")]
public class DataGridNumberEditTests
{
    public DataGridNumberEditTests() => ThemeManager.Initialize();

    private const int VkUp = 0x26;
    private const int VkDown = 0x28;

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

    private static DataGrid MakeFactoryNumberGrid(
        out List<Money> rows,
        double step = 1.0,
        double? min = null,
        double? max = null,
        int decimals = 2
    )
    {
        rows = new List<Money>
        {
            new() { Amount = 10 },
            new() { Amount = 20 },
        };
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            DataGridColumn.Number<Money>(
                "Amount",
                x => x.Amount,
                (x, v) => x.Amount = v,
                decimals: decimals,
                step: step,
                min: min,
                max: max
            )
        );
        grid.ItemsSource = rows;
        return grid;
    }

    // ── Hosting + wiring ──

    [Fact]
    public void NumberEdit_HostsNumberInput_ThroughTheCompositeSeam()
    {
        var grid = MakeFactoryNumberGrid(out _);
        grid.BeginEditForTest(0, 0);

        var editor = grid.NumberEditorForTest;
        Assert.NotNull(editor);
        Assert.Null(grid.InlineEditorForTest); // no plain-TextBox path for Number
        Assert.True(grid.EditorHostForTest is { IsOpen: true });
        Assert.Same(editor, grid.EditorHostForTest!.Editor); // composite branch — the host renders it
    }

    [Fact]
    public void NumberEdit_WiresColumnStepMinMax_AndHidesTheStepper()
    {
        var grid = MakeFactoryNumberGrid(out _, step: 5, min: 0, max: 100);
        grid.BeginEditForTest(0, 0);

        var editor = grid.NumberEditorForTest!;
        Assert.Equal(5d, editor.Step1);
        Assert.Equal(0d, editor.Min);
        Assert.Equal(100d, editor.Max);
        Assert.False(editor.ShowStepper); // data.md: stepper hidden — arrow keys step
    }

    [Fact]
    public void TextColumn_StillHostsANativeTextBox()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<Money>("Amt", x => "a", (x, v) => { }));
        grid.ItemsSource = new List<Money> { new() };

        grid.BeginEditForTest(0, 0);

        Assert.NotNull(grid.InlineEditorForTest); // the Text path is untouched: a TextBox,
        Assert.Null(grid.NumberEditorForTest); // never a NumberInput
    }

    // ── Commit reads the clamped Value ──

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
        grid.SetEditorTextForTest("7.25"); // what the inner field would hold after typing
        grid.CommitEditForTest();

        Assert.Equal(7.25d, rows[1].Amount);
    }

    [Fact]
    public void NumberEdit_CommitClampsTypedTextToMax()
    {
        var grid = MakeFactoryNumberGrid(out var rows, min: 0, max: 100);
        grid.BeginEditForTest(0, 0);
        grid.SetEditorTextForTest("500"); // typed past the bound
        grid.CommitEditForTest();

        Assert.Equal(100d, rows[0].Amount); // committed value is NumberInput.Value, already clamped
    }

    [Fact]
    public void NumberEdit_CommitClampsTypedTextToMin()
    {
        var grid = MakeFactoryNumberGrid(out var rows, min: 5, max: 100);
        grid.BeginEditForTest(0, 0);
        grid.SetEditorTextForTest("-3");
        grid.CommitEditForTest();

        Assert.Equal(5d, rows[0].Amount);
    }

    [Fact]
    public void NumberEdit_EmptyText_KeepsSeed_NoWriteNoEvent()
    {
        var grid = MakeFactoryNumberGrid(out var rows);
        bool edited = false;
        grid.CellEdited += (_, _) => edited = true;

        grid.BeginEditForTest(0, 0); // Amount = 10
        grid.SetEditorTextForTest(""); // cleared field → unparseable → Value stays at the seed
        grid.CommitEditForTest();

        Assert.False(grid.IsEditingForTest);
        Assert.Equal(10d, rows[0].Amount); // no-change → close without writing
        Assert.False(edited);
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
    public void NumberEdit_Cancel_DiscardsSteps()
    {
        var grid = MakeFactoryNumberGrid(out var rows, step: 5);
        grid.BeginEditForTest(0, 0);
        grid.NumberEditorForTest!.HandleKeyStepForTest(VkUp, ctrl: false);
        grid.CancelEditForTest();

        Assert.False(grid.IsEditingForTest);
        Assert.Equal(10d, rows[0].Amount); // cancel never writes
    }

    // ── Arrow-key stepping (data.md: stepper hidden — arrow keys step) ──

    [Fact]
    public void NumberEdit_UpArrow_StepsByColumnStep_AndCommits()
    {
        var grid = MakeFactoryNumberGrid(out var rows, step: 5);
        grid.BeginEditForTest(0, 0); // Amount = 10

        Assert.True(grid.NumberEditorForTest!.HandleKeyStepForTest(VkUp, ctrl: false));
        Assert.Equal(15d, grid.NumberEditorForTest!.Value);

        grid.CommitEditForTest();
        Assert.Equal(15d, rows[0].Amount);
    }

    [Fact]
    public void NumberEdit_DownArrow_ClampsAtMin()
    {
        var grid = MakeFactoryNumberGrid(out _, step: 5, min: 8);
        grid.BeginEditForTest(0, 0); // Amount = 10

        grid.NumberEditorForTest!.HandleKeyStepForTest(VkDown, ctrl: false);

        Assert.Equal(8d, grid.NumberEditorForTest!.Value); // 10 - 5 clamps to the column's min
    }

    // ── Keystroke character filter ──

    [Fact]
    public void FloatColumn_FilterAllowsNumericChars_RejectsLetters()
    {
        var grid = MakeFactoryNumberGrid(out _, decimals: 2);
        grid.BeginEditForTest(0, 0);

        var filter = grid.NumberEditorForTest!.CharacterFilter;
        Assert.NotNull(filter);
        Assert.True(filter!('5'));
        Assert.True(filter('-'));
        Assert.True(filter('+'));
        Assert.True(filter('.'));
        Assert.False(filter('a'));
        Assert.False(filter(' '));
    }

    [Fact]
    public void IntegerColumn_FilterRejectsTheDecimalSeparator()
    {
        var grid = MakeFactoryNumberGrid(out _, decimals: 0);
        grid.BeginEditForTest(0, 0);

        var filter = grid.NumberEditorForTest!.CharacterFilter!;
        Assert.True(filter('7'));
        Assert.False(filter('.'));
    }

    [Fact]
    public void ColumnCharacterFilter_OverridesTheDefault()
    {
        var grid = MakeFactoryNumberGrid(out _);
        grid.Columns[0].EditorCharacterFilter = c => c == 'x';
        grid.BeginEditForTest(0, 0);

        var filter = grid.NumberEditorForTest!.CharacterFilter!;
        Assert.True(filter('x'));
        Assert.False(filter('5'));
    }

    [Fact]
    public void CharFilterGate_SwallowsRejected_PassesAllowedAndControlChars()
    {
        Func<char, bool> digitsOnly = char.IsAsciiDigit;

        Assert.True(TextBox.RejectsCharacter(digitsOnly, 'a')); // rejected printable → swallowed (no-op)
        Assert.False(TextBox.RejectsCharacter(digitsOnly, '5')); // allowed → falls through to native insert
        Assert.False(TextBox.RejectsCharacter(digitsOnly, '\b')); // control chars always pass (Backspace works)
        Assert.False(TextBox.RejectsCharacter(null, 'a')); // no filter → zero behavior change
    }

    // ── Mouse routing over the composite editor ──

    [Fact]
    public void ClickInsideEditorChrome_DoesNotCloseTheSession()
    {
        var grid = MakeFactoryNumberGrid(out _);
        grid.BeginEditForTest(0, 0);

        var chrome = grid.EditorHostForTest!.ChromeRect;
        grid.RouteLeftClickForTest(chrome.X + chrome.Width / 2, chrome.Y + chrome.Height / 2);

        Assert.True(grid.IsEditingForTest); // routed to the editor, not the commit-and-close cell path
    }

    [Fact]
    public void ClickOnAnotherCell_CommitsAndCloses()
    {
        var grid = MakeFactoryNumberGrid(out var rows);
        grid.BeginEditForTest(0, 0);
        grid.SetEditorNumberForTest(42);

        var chrome = grid.EditorHostForTest!.ChromeRect;
        grid.RouteLeftClickForTest(chrome.X + chrome.Width / 2, chrome.Bottom + 10); // the row below

        Assert.False(grid.IsEditingForTest);
        Assert.Equal(42d, rows[0].Amount); // Excel-style: click-away commits
    }

    // ── Factory wiring ──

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
