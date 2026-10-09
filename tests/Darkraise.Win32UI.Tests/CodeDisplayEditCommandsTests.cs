namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The editor "command palette" features on <see cref="CodeDisplay"/>: letter-case transforms, line
/// joining, trailing-whitespace trimming, and go-to-line navigation. Each mutating command is a single
/// undoable edit and fires <see cref="CodeDisplay.StateChanged"/> exactly once.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayEditCommandsTests
{
    private const int Down = 0x28,
        End = 0x23,
        CtrlG = 0x47,
        CtrlJ = 0x4A;

    public CodeDisplayEditCommandsTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "", CodeLanguage lang = CodeLanguage.PlainText) =>
        new()
        {
            Code = code,
            Language = lang,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static CodeDisplay ReadOnlyViewer(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
        }; // ReadOnly defaults true

    // ── Case transforms ──

    [Fact]
    public void TransformCase_Upper_OnSelection()
    {
        var cd = Editor("hello world");
        cd.SelectAll();
        cd.TransformCase(CodeDisplay.LetterCase.Upper);
        Assert.Equal("HELLO WORLD", cd.Code);
    }

    [Fact]
    public void TransformCase_Lower_OnSelection()
    {
        var cd = Editor("HELLO");
        cd.SelectAll();
        cd.TransformCase(CodeDisplay.LetterCase.Lower);
        Assert.Equal("hello", cd.Code);
    }

    [Fact]
    public void TransformCase_Title_CapitalisesEachWord()
    {
        var cd = Editor("hello world");
        cd.SelectAll();
        cd.TransformCase(CodeDisplay.LetterCase.Title);
        Assert.Equal("Hello World", cd.Code);
    }

    [Fact]
    public void TransformCase_Title_BreaksOnNonLetters()
    {
        var cd = Editor("foo_bar baz");
        cd.SelectAll();
        cd.TransformCase(CodeDisplay.LetterCase.Title);
        Assert.Equal("Foo_Bar Baz", cd.Code);
    }

    [Fact]
    public void TransformCase_MultiLineSelection()
    {
        var cd = Editor("ab\ncd");
        cd.SelectAll();
        cd.TransformCase(CodeDisplay.LetterCase.Upper);
        Assert.Equal("AB\nCD", cd.Code);
    }

    [Fact]
    public void TransformCase_NoSelection_UsesWordUnderCaret()
    {
        var cd = Editor("foo bar"); // caret defaults to (0,0), inside "foo"
        cd.TransformCase(CodeDisplay.LetterCase.Upper);
        Assert.Equal("FOO bar", cd.Code);
        Assert.True(cd.HasSelection);
        Assert.Equal("FOO", cd.SelectedText);
    }

    [Fact]
    public void TransformCase_NotOnWord_IsNoOp()
    {
        var cd = Editor("   "); // caret at (0,0), only whitespace
        cd.TransformCase(CodeDisplay.LetterCase.Upper);
        Assert.Equal("   ", cd.Code);
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void TransformCase_AlreadyCased_IsNoOp()
    {
        var cd = Editor("HELLO");
        cd.SelectAll();
        cd.TransformCase(CodeDisplay.LetterCase.Upper);
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void TransformCase_ReadOnly_IsNoOp()
    {
        var cd = ReadOnlyViewer("hello");
        cd.SelectAll();
        cd.TransformCase(CodeDisplay.LetterCase.Upper);
        Assert.Equal("hello", cd.Code);
    }

    [Fact]
    public void TransformCase_Undo_RestoresOriginal()
    {
        var cd = Editor("hello");
        cd.SelectAll();
        cd.TransformCase(CodeDisplay.LetterCase.Upper);
        cd.Undo();
        Assert.Equal("hello", cd.Code);
    }

    // ── Join lines ──

    [Fact]
    public void JoinLines_NoSelection_JoinsNextLine()
    {
        var cd = Editor("foo\nbar");
        cd.JoinLines();
        Assert.Equal("foo bar", cd.Code);
        Assert.Equal(0, cd.CaretLine);
        Assert.Equal(3, cd.CaretColumn); // at the join boundary
    }

    [Fact]
    public void JoinLines_CollapsesSurroundingWhitespace()
    {
        var cd = Editor("foo   \n   bar");
        cd.JoinLines();
        Assert.Equal("foo bar", cd.Code);
    }

    [Fact]
    public void JoinLines_EmptyNextLine_DropsNewline()
    {
        var cd = Editor("foo\n\nbar");
        cd.JoinLines();
        Assert.Equal("foo\nbar", cd.Code);
    }

    [Fact]
    public void JoinLines_MultiLineSelection()
    {
        var cd = Editor("a\nb\nc\nd");
        cd.HandleKey(Down, false, true);
        cd.HandleKey(Down, false, true);
        cd.HandleKey(End, false, true); // select through line 2
        cd.JoinLines();
        Assert.Equal("a b c\nd", cd.Code);
    }

    [Fact]
    public void JoinLines_OnLastLine_IsNoOp()
    {
        var cd = Editor("only");
        cd.JoinLines();
        Assert.Equal("only", cd.Code);
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void JoinLines_ReadOnly_IsNoOp()
    {
        var cd = ReadOnlyViewer("a\nb");
        cd.JoinLines();
        Assert.Equal("a\nb", cd.Code);
    }

    [Fact]
    public void JoinLines_Undo_RestoresOriginal()
    {
        var cd = Editor("a\nb");
        cd.JoinLines();
        cd.Undo();
        Assert.Equal("a\nb", cd.Code);
    }

    // ── Trim trailing whitespace ──

    [Fact]
    public void TrimTrailingWhitespace_RemovesTrailingOnly()
    {
        var cd = Editor("a  \nb\t\n  c  ");
        cd.TrimTrailingWhitespace();
        Assert.Equal("a\nb\n  c", cd.Code);
    }

    [Fact]
    public void TrimTrailingWhitespace_Clean_IsNoOp()
    {
        var cd = Editor("a\nb");
        cd.TrimTrailingWhitespace();
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void TrimTrailingWhitespace_PreservesCaretLine()
    {
        var cd = Editor("a   \nbcd");
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false); // caret at (1,3)
        cd.TrimTrailingWhitespace();
        Assert.Equal(1, cd.CaretLine);
        Assert.Equal(3, cd.CaretColumn);
    }

    [Fact]
    public void TrimTrailingWhitespace_ReadOnly_IsNoOp()
    {
        var cd = ReadOnlyViewer("a  ");
        cd.TrimTrailingWhitespace();
        Assert.Equal("a  ", cd.Code);
    }

    [Fact]
    public void TrimTrailingWhitespace_Undo_RestoresOriginal()
    {
        var cd = Editor("a  \nb  ");
        cd.TrimTrailingWhitespace();
        cd.Undo();
        Assert.Equal("a  \nb  ", cd.Code);
    }

    // ── Go to line ──

    [Fact]
    public void GoToLine_MovesCaretToLine()
    {
        var cd = Editor("a\nb\nc\nd");
        cd.GoToLine(3);
        Assert.Equal(2, cd.CaretLine);
        Assert.Equal(0, cd.CaretColumn);
    }

    [Fact]
    public void GoToLine_LandsOnFirstNonWhitespace()
    {
        var cd = Editor("a\n    x\nb");
        cd.GoToLine(2);
        Assert.Equal(1, cd.CaretLine);
        Assert.Equal(4, cd.CaretColumn);
    }

    [Fact]
    public void GoToLine_BlankLine_LandsAtColumnZero()
    {
        var cd = Editor("a\n   \nb");
        cd.GoToLine(2);
        Assert.Equal(1, cd.CaretLine);
        Assert.Equal(0, cd.CaretColumn);
    }

    [Fact]
    public void GoToLine_ClampsAboveRange()
    {
        var cd = Editor("a\nb\nc");
        cd.GoToLine(999);
        Assert.Equal(2, cd.CaretLine);
    }

    [Fact]
    public void GoToLine_ClampsBelowRange()
    {
        var cd = Editor("a\nb\nc");
        cd.GoToLine(0);
        Assert.Equal(0, cd.CaretLine);
    }

    [Fact]
    public void GoToLine_ClearsSelection()
    {
        var cd = Editor("a\nb\nc");
        cd.SelectAll();
        cd.GoToLine(1);
        Assert.False(cd.HasSelection);
    }

    [Fact]
    public void GoToLine_WorksWhenReadOnly()
    {
        var cd = ReadOnlyViewer("a\nb\nc");
        cd.GoToLine(2);
        Assert.Equal(1, cd.CaretLine);
    }

    // ── Keyboard routing ──

    [Fact]
    public void CtrlG_RaisesGoToLineRequested()
    {
        var cd = Editor("a\nb");
        bool requested = false;
        cd.GoToLineRequested += () => requested = true;
        cd.HandleKey(CtrlG, ctrl: true, shift: false);
        Assert.True(requested);
    }

    [Fact]
    public void CtrlJ_JoinsLines()
    {
        var cd = Editor("a\nb");
        cd.HandleKey(CtrlJ, ctrl: true, shift: false);
        Assert.Equal("a b", cd.Code);
    }

    // ── StateChanged fires exactly once per command ──

    [Fact]
    public void TransformCase_FiresStateChangedOnce()
    {
        var cd = Editor("hello");
        cd.SelectAll();
        int count = 0;
        cd.StateChanged += () => count++;
        cd.TransformCase(CodeDisplay.LetterCase.Upper);
        Assert.Equal(1, count);
    }

    [Fact]
    public void TransformCase_WordUnderCaret_FiresStateChangedOnce()
    {
        var cd = Editor("foo bar");
        int count = 0;
        cd.StateChanged += () => count++;
        cd.TransformCase(CodeDisplay.LetterCase.Upper);
        Assert.Equal(1, count);
    }

    [Fact]
    public void JoinLines_FiresStateChangedOnce()
    {
        var cd = Editor("a\nb");
        int count = 0;
        cd.StateChanged += () => count++;
        cd.JoinLines();
        Assert.Equal(1, count);
    }

    [Fact]
    public void TrimTrailingWhitespace_FiresStateChangedOnce()
    {
        var cd = Editor("a  \nb  ");
        int count = 0;
        cd.StateChanged += () => count++;
        cd.TrimTrailingWhitespace();
        Assert.Equal(1, count);
    }
}
