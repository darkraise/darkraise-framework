namespace Darkraise.Win32UI.Tests;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The DataGrid Number editor: a <see cref="NumberInput"/> hosted compositely through the
/// <see cref="InlineEditorHost"/> seam (stepper shown — arrow keys step too), wired to the column's
/// Step/Min/Max, committing the control's clamped <c>Value</c> (never text parsing), with the
/// keystroke-level numeric character filter on the inner field. See
/// <see cref="DataGridNumberEditorStepperTests"/> for the stepper-visibility coverage itself.
/// </summary>
/// <remarks>
/// Headless limits: without a real window the inner field's native EDIT is never created, so
/// caret behaviour, typed-keystroke insertion, clipboard, and the right-click context menu are
/// not unit-testable — those need manual verification in the demo. What IS asserted here is the
/// wiring (editor kind, Step/Min/Max), the clamped commit value, the arrow-key step path (via the
/// control's explicit-modifier seam), the filter predicate, and the mouse-routing guard that keeps
/// a click inside the editor from closing its own session.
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
        Assert.True(editor!.SubmitConsumesEnter); // the grid's handler ends the edit: Enter stops there
        Assert.True(editor.CancelConsumesEscape); // and cancels it: Escape stops there too
    }

    [Fact]
    public void NumberEdit_WiresColumnStepMinMax_AndShowsTheStepper()
    {
        var grid = MakeFactoryNumberGrid(out _, step: 5, min: 0, max: 100);
        grid.BeginEditForTest(0, 0);

        var editor = grid.NumberEditorForTest!;
        Assert.Equal(5d, editor.Step1);
        Assert.Equal(0d, editor.Min);
        Assert.Equal(100d, editor.Max);
        Assert.True(editor.ShowStepper); // data.md: the stepper is visible in the cell
    }

    [Fact]
    public void NumberEdit_RendersItsOwnBoxAcrossTheWholeCell_NoHostChrome()
    {
        // Mirrors DataGridCellEditingTests.InlineEditor_PaintsItsOwnBoxAcrossTheWholeCell for the
        // Number editor — a declared pin, not incidental coverage (the review's MINOR-1). NumberInput
        // is itself a box-model Panel whose own ComputeBoxStyle paints the SurfaceSunken fill; the
        // inner field is Flat and paints nothing of its own, so this fill is the COMPOSITE's box, not
        // a stray TextBox fill from inside it. Absolute geometry, not read back from EditorRect: the
        // cell is (1, 37, 298, 36) — RowHeight/HeaderHeight defaults of 36, DataGrid's fixed 1px
        // border — so the fill sits one pixel inside it on every side once NumberInput's own 1px
        // border is subtracted, exactly like the Text editor's (2, 38, 296, 34) pin at the same
        // RowHeight.
        var grid = MakeFactoryNumberGrid(out _);
        grid.BeginEditForTest(0, 0);

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        var t = ThemeManager.Current;
        var fill = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == t.SurfaceSunken);
        Assert.Equal((2, 38, 296, 34), ((int)fill.X, (int)fill.Y, (int)fill.W, (int)fill.H));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == t.SurfaceRaised); // no host plate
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

    // ── Arrow-key stepping (works alongside the visible stepper, not instead of it) ──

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

    /// <summary>
    /// Wires a grid onto a real <see cref="Window"/> + <see cref="InputRouter"/> so presses can be
    /// driven the way the framework actually delivers them — mirrors
    /// <c>DataGridCellEditingTests.RoutedGrid</c>. A direct <c>OnMouseDown</c> call (the previous
    /// shape of these tests, via <c>RouteLeftClickForTest</c>) skips the router's own post-dispatch
    /// click focus, which is exactly where T-2.1's inline-editor focus bug lived — calling it
    /// directly makes a test pass vacuously instead of exercising the bug's class.
    /// </summary>
    private static (DataGrid Grid, InputRouter Router) RoutedGrid(DataGrid grid)
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        window.Add(grid);
        grid.IsVisualNode = true;
        grid.ArrangeOverride(new Rectangle(0, 0, grid.Width, grid.Height));
        return (grid, router);
    }

    [Fact]
    public void ClickInsideEditor_DoesNotCloseTheSession()
    {
        var (grid, router) = RoutedGrid(MakeFactoryNumberGrid(out _));
        grid.BeginEditForTest(0, 0);

        var editor = grid.EditorHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Left, editor.X + editor.Width / 2, editor.Y + editor.Height / 2);

        Assert.True(grid.IsEditingForTest); // routed to the editor, not the commit-and-close cell path
        Assert.Same(grid.NumberEditorForTest!.InputBox, router.FocusedControl); // and kept the field's focus
    }

    [Fact]
    public void ClickOnAnotherCell_CommitsAndCloses()
    {
        var (grid, router) = RoutedGrid(MakeFactoryNumberGrid(out var rows));
        grid.BeginEditForTest(0, 0);
        grid.SetEditorNumberForTest(42);

        var editor = grid.EditorHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Left, editor.X + editor.Width / 2, editor.Bottom + 10); // the row below

        Assert.False(grid.IsEditingForTest);
        Assert.Equal(42d, rows[0].Amount); // Excel-style: click-away commits
    }

    [Fact]
    public void ClickAtTheEditorRectEdges_RoutedThroughTheRouter_StaysInsideTheWidenedHitBand()
    {
        // Absolute geometry, NOT read back from EditorRect: a regression that reinstated an inset
        // chrome hit region would shrink EditorRect itself right along with it, so an expectation
        // derived from the property under test could never fail (the same circularity the T-2.1
        // report calls out). Row 0 of a 300x200 grid, the default RowHeight/HeaderHeight of 36, and
        // DataGrid's fixed 1px border independently place the cell at (1, 37, 298, 36) — see
        // DataGridCellEditingTests.InlineEditor_TakesTheWholeCell_AtAnyRowHeight for the same
        // derivation on the Text editor. Before T-1.2 widened EditorRect to the cell rect verbatim,
        // the hosted editor's hit region was inset by the cell's own chrome padding, so a press this
        // close to the cell edges would have missed the editor and fallen through to the grid's
        // click-elsewhere path (commit + close). The two centre-click tests above land well inside
        // any plausible inset and so cannot tell the widened band apart from the old one — only a
        // press at the literal edge pixel can.
        var pinnedRect = new Rectangle(1, 37, 298, 36);
        var (grid, router) = RoutedGrid(MakeFactoryNumberGrid(out _));
        grid.BeginEditForTest(0, 0);
        Assert.Equal(pinnedRect, grid.EditorHostForTest!.EditorRect); // the pin's premise holds

        router.HandleMouseDown(MouseButton.Left, pinnedRect.X, pinnedRect.Y); // top-left corner pixel
        Assert.True(grid.IsEditingForTest);
        Assert.Same(grid.NumberEditorForTest!.InputBox, router.FocusedControl);

        // Bottom-right corner pixel (Right/Bottom are exclusive upper bounds, so the last pixel is -1).
        router.HandleMouseDown(MouseButton.Left, pinnedRect.Right - 1, pinnedRect.Bottom - 1);
        Assert.True(grid.IsEditingForTest);
        Assert.Same(grid.NumberEditorForTest!.InputBox, router.FocusedControl);
    }

    [Fact]
    public void NumberEdit_StepperVisible_LeftPortionHitsFieldRightPortionHitsStepper()
    {
        // data.md's Number recipe now shows the stepper in the grid cell (BeginNumberEdit sets
        // ShowStepper = true), and NumberInput reserves its fixed StepperWidth (28px, not
        // density-scaled) on the right via DockLayout regardless of the hosted width, with the
        // field (Fill) taking whatever remains — verified here directly by sweeping HitTest across
        // the full width rather than assumed from ShowStepper alone.
        const int stepperWidth = 28;
        var grid = MakeFactoryNumberGrid(out _);
        grid.BeginEditForTest(0, 0);
        Assert.True(grid.NumberEditorForTest!.ShowStepper);

        var rect = grid.EditorHostForTest!.EditorRect;
        var field = grid.NumberEditorForTest!.InputBox;
        int splitX = rect.Right - stepperWidth;

        for (int x = rect.X; x < splitX; x += 7)
        {
            var hit = grid.EditorHostForTest.HitTest(x, rect.Y + rect.Height / 2);
            Assert.NotNull(hit);
            Assert.Same(field, hit!.Value.Target);
        }

        for (int x = splitX; x < rect.Right; x += 7)
        {
            var hit = grid.EditorHostForTest.HitTest(x, rect.Y + rect.Height / 2);
            Assert.NotNull(hit);
            Assert.IsType<NumberInputStepper>(hit!.Value.Target);
        }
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
