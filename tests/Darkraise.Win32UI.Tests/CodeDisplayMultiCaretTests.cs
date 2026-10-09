namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Multiple cursors: add carets above/below (Ctrl+Alt+Up/Down), add next / all occurrences (Ctrl+D /
/// Ctrl+Shift+L), type/delete/newline at every caret as one undo unit, move all carets, and collapse (Esc).
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayMultiCaretTests
{
    private const int Up = 0x26,
        Down = 0x28,
        Right = 0x27,
        Esc = 0x1B,
        D = 0x44,
        L = 0x4C;

    public CodeDisplayMultiCaretTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static (int Line, int Col)[] Positions(CodeDisplay cd) =>
        cd.DebugCaretPositions().OrderBy(p => p.Line).ThenBy(p => p.Col).ToArray();

    // ── Add carets ──

    [Fact]
    public void AddCaretBelow_AddsACaret()
    {
        var cd = Editor("aaa\nbbb\nccc");
        cd.AddCaretBelow();
        Assert.Equal(2, cd.CaretCount);
        Assert.Equal([(0, 0), (1, 0)], Positions(cd));
    }

    [Fact]
    public void AddCaretBelow_Twice_AddsTwoCarets()
    {
        var cd = Editor("a\nb\nc");
        cd.AddCaretBelow();
        cd.AddCaretBelow();
        Assert.Equal([(0, 0), (1, 0), (2, 0)], Positions(cd));
    }

    [Fact]
    public void AddCaretBelow_AtLastLine_IsNoOp()
    {
        var cd = Editor("only");
        cd.AddCaretBelow();
        Assert.Equal(1, cd.CaretCount);
    }

    [Fact]
    public void AddCaretAbove_AddsACaret()
    {
        var cd = Editor("a\nb\nc");
        cd.HandleKey(Down, false, false); // primary to line 1
        cd.AddCaretAbove();
        Assert.Equal([(0, 0), (1, 0)], Positions(cd));
    }

    [Fact]
    public void CtrlAltDown_AddsCaretBelow()
    {
        var cd = Editor("a\nb");
        cd.HandleKey(Down, ctrl: true, shift: false, alt: true);
        Assert.Equal(2, cd.CaretCount);
    }

    // ── Editing at every caret ──

    [Fact]
    public void Typing_InsertsAtEveryCaret()
    {
        var cd = Editor("a\nb\nc");
        cd.AddCaretBelow();
        cd.AddCaretBelow();
        cd.OnChar('x');
        Assert.Equal("xa\nxb\nxc", cd.Code);
        Assert.Equal(3, cd.CaretCount);
    }

    [Fact]
    public void Typing_IsOneUndoUnit_AndCollapses()
    {
        var cd = Editor("a\nb\nc");
        cd.AddCaretBelow();
        cd.AddCaretBelow();
        cd.OnChar('x');
        cd.Undo();
        Assert.Equal("a\nb\nc", cd.Code);
        Assert.False(cd.CanUndo);
        Assert.Equal(1, cd.CaretCount); // undo collapses multi-cursor
    }

    [Fact]
    public void Redo_RestoresMultiCaretEdit()
    {
        var cd = Editor("a\nb\nc");
        cd.AddCaretBelow();
        cd.AddCaretBelow();
        cd.OnChar('x');
        cd.Undo();
        cd.Redo();
        Assert.Equal("xa\nxb\nxc", cd.Code);
    }

    [Fact]
    public void Backspace_DeletesAtEveryCaret()
    {
        var cd = Editor("ab\nab");
        cd.HandleKey(Right, false, false); // (0,1)
        cd.AddCaretBelow(); // (1,1) + (0,1)
        cd.HandleKey(0x08, false, false); // Backspace
        Assert.Equal("b\nb", cd.Code);
    }

    [Fact]
    public void Enter_SplitsAtEveryCaret()
    {
        var cd = Editor("ab\nab");
        cd.HandleKey(Right, false, false); // (0,1)
        cd.AddCaretBelow(); // (1,1) + (0,1)
        cd.HandleKey(0x0D, false, false); // Enter
        Assert.Equal("a\nb\na\nb", cd.Code);
    }

    [Fact]
    public void Paste_InsertsAtEveryCaret()
    {
        var cd = Editor("a\nb");
        cd.ClipboardGet = () => "Z";
        cd.AddCaretBelow();
        cd.Paste();
        Assert.Equal("Za\nZb", cd.Code);
    }

    // ── Occurrences ──

    [Fact]
    public void CtrlD_FirstSelectsWord()
    {
        var cd = Editor("foo bar foo");
        cd.AddNextOccurrence();
        Assert.Equal(1, cd.CaretCount);
        Assert.True(cd.HasSelection);
        Assert.Equal("foo", cd.SelectedText);
    }

    [Fact]
    public void CtrlD_SecondAddsCaretAtNextOccurrence()
    {
        var cd = Editor("foo bar foo");
        cd.AddNextOccurrence(); // select first foo
        cd.AddNextOccurrence(); // add caret on second foo
        Assert.Equal(2, cd.CaretCount);
        cd.OnChar('X');
        Assert.Equal("X bar X", cd.Code);
    }

    [Fact]
    public void SelectAllOccurrences_PutsCaretOnEach()
    {
        var cd = Editor("x x x");
        cd.SelectAllOccurrences(); // word at caret is "x"
        Assert.Equal(3, cd.CaretCount);
        cd.OnChar('y');
        Assert.Equal("y y y", cd.Code);
    }

    [Fact]
    public void SelectAllOccurrences_AdjacentMatches_StayDistinct()
    {
        var cd = Editor("xx");
        cd.HandleKey(Right, false, true); // select the first "x"
        cd.SelectAllOccurrences(); // two adjacent "x" occurrences must remain two carets, not merge
        Assert.Equal(2, cd.CaretCount);
        cd.OnChar('y');
        Assert.Equal("yy", cd.Code);
    }

    // ── Navigation & collapse ──

    [Fact]
    public void Arrow_MovesEveryCaret()
    {
        var cd = Editor("abc\ndef");
        cd.AddCaretBelow(); // carets on lines 0 and 1, col 0
        cd.HandleKey(Right, false, false);
        Assert.Equal([(0, 1), (1, 1)], Positions(cd));
    }

    [Fact]
    public void Escape_CollapsesToOneCaret()
    {
        var cd = Editor("a\nb\nc");
        cd.AddCaretBelow();
        Assert.Equal(2, cd.CaretCount);
        cd.HandleKey(Esc, false, false);
        Assert.Equal(1, cd.CaretCount);
    }

    [Fact]
    public void CollapseCarets_ReturnsTrueWhenMulti()
    {
        var cd = Editor("a\nb");
        cd.AddCaretBelow();
        Assert.True(cd.CollapseCarets());
        Assert.Equal(1, cd.CaretCount);
        Assert.False(cd.CollapseCarets());
    }

    // ── Single-caret behaviour is unchanged ──

    [Fact]
    public void SingleCaret_TypingUnaffected()
    {
        var cd = Editor("abc");
        cd.OnChar('x'); // at (0,0)
        Assert.Equal("xabc", cd.Code);
        Assert.Equal(1, cd.CaretCount);
    }

    [Fact]
    public void ComplexCommand_CollapsesMultiCaret()
    {
        var cd = Editor("a\nb");
        cd.AddCaretBelow(); // primary now at (1,0), secondary at (0,0)
        cd.DuplicateLine(); // a non-multi-aware command edits via the primary and collapses the rest
        Assert.Equal(1, cd.CaretCount);
        Assert.Equal("a\nb\nb", cd.Code);
    }

    [Fact]
    public void ReadOnly_AddCaret_IsNoOp()
    {
        var cd = new CodeDisplay
        {
            Code = "a\nb",
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.AddCaretBelow();
        Assert.Equal(1, cd.CaretCount);
    }
}
