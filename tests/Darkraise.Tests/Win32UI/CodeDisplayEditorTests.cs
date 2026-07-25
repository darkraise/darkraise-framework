namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Editor-grade behaviour for <see cref="CodeDisplay"/> when editing: incremental re-tokenization
/// (verified against a full rebuild), undo/redo with coalescing, clipboard paste/cut, Tab indentation,
/// auto-indent, line operations, and comment toggling.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayEditorTests
{
    private const int Left = 0x25,
        Up = 0x26,
        Right = 0x27,
        Down = 0x28,
        End = 0x23,
        Home = 0x24,
        Backspace = 0x08,
        Delete = 0x2E,
        Enter = 0x0D,
        Tab = 0x09,
        VkZ = 0x5A,
        VkY = 0x59,
        VkV = 0x56,
        VkX = 0x58,
        VkC = 0x43,
        VkK = 0x4B,
        Slash = 0xBF;

    public CodeDisplayEditorTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "", CodeLanguage lang = CodeLanguage.PlainText) =>
        new()
        {
            Code = code,
            Language = lang,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static void Type(CodeDisplay cd, string s)
    {
        foreach (char c in s)
            cd.OnChar(c);
    }

    private static void AssertIncrementalMatchesFull(CodeDisplay cd)
    {
        string incremental = cd.DebugTokenSnapshot();
        cd.DebugForceFullRetokenize();
        string full = cd.DebugTokenSnapshot();
        Assert.Equal(full, incremental);
    }

    // ── Incremental re-tokenization parity ──

    [Fact]
    public void Incremental_Typing_MatchesFullRebuild()
    {
        var cd = Editor("int x = 1;\nint y = 2;", CodeLanguage.CSharp);
        cd.HandleKey(End, false, false); // end of line 0
        Type(cd, " // note");
        AssertIncrementalMatchesFull(cd);
    }

    [Fact]
    public void Incremental_OpeningBlockComment_PropagatesAndMatchesFull()
    {
        var cd = Editor("int x = 1;\nint y = 2;\nint z = 3;", CodeLanguage.CSharp);
        // Open a block comment at the very start — every following line becomes comment.
        Type(cd, "/*");
        AssertIncrementalMatchesFull(cd);
    }

    [Fact]
    public void Incremental_ClosingBlockComment_MatchesFull()
    {
        var cd = Editor("/* a\nb\nc */ int x;", CodeLanguage.CSharp);
        // Close the comment early on line 0.
        cd.HandleKey(End, false, false);
        Type(cd, " */");
        AssertIncrementalMatchesFull(cd);
    }

    [Fact]
    public void Incremental_DeleteLineThatClosedComment_MatchesFull()
    {
        var cd = Editor("/* a\nb */\nint x;", CodeLanguage.CSharp);
        cd.HandleKey(Down, false, false); // line 1 "b */"
        cd.HandleKey(VkK, ctrl: true, shift: true); // delete line 1 → comment now unterminated
        AssertIncrementalMatchesFull(cd);
    }

    [Fact]
    public void Incremental_InsertNewline_MatchesFull()
    {
        var cd = Editor("string s = \"hello\";", CodeLanguage.CSharp);
        cd.HandleKey(End, false, false);
        cd.HandleKey(Enter, false, false);
        Type(cd, "int n = 0;");
        AssertIncrementalMatchesFull(cd);
    }

    [Fact]
    public void Incremental_MultilineParity_AcrossManyEdits()
    {
        var cd = Editor("function f() {\n  return 1;\n}", CodeLanguage.JavaScript);
        cd.HandleKey(End, false, false);
        Type(cd, " // c");
        cd.HandleKey(Down, false, false);
        cd.HandleKey(End, false, false);
        Type(cd, " /* x");
        AssertIncrementalMatchesFull(cd);
        cd.HandleKey(Enter, false, false);
        Type(cd, "still comment */ ok");
        AssertIncrementalMatchesFull(cd);
    }

    // ── Undo / redo ──

    [Fact]
    public void Undo_RemovesTypedRun_AsOneStep()
    {
        var cd = Editor("");
        Type(cd, "abc");
        Assert.Equal("abc", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false);
        Assert.Equal("", cd.Code);
    }

    [Fact]
    public void Redo_ReappliesUndoneEdit()
    {
        var cd = Editor("");
        Type(cd, "abc");
        cd.HandleKey(VkZ, ctrl: true, shift: false);
        cd.HandleKey(VkY, ctrl: true, shift: false);
        Assert.Equal("abc", cd.Code);
        Assert.Equal((0, 3), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Undo_Coalescing_BreaksAcrossNavigation()
    {
        var cd = Editor("");
        Type(cd, "ab");
        cd.HandleKey(Left, false, false); // navigation breaks coalescing
        Type(cd, "c"); // inserted between a and b → "acb"
        Assert.Equal("acb", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false); // undo the 'c'
        Assert.Equal("ab", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false); // undo "ab"
        Assert.Equal("", cd.Code);
    }

    [Fact]
    public void Undo_RestoresReplacedSelection()
    {
        var cd = Editor("abcd");
        cd.HandleKey(Right, false, false); // (0,1)
        cd.HandleKey(Right, false, true); // select "b"
        cd.HandleKey(Right, false, true); // select "bc"
        cd.OnChar('X'); // → "aXd"
        Assert.Equal("aXd", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false);
        Assert.Equal("abcd", cd.Code);
        Assert.True(cd.HasSelection);
        Assert.Equal("bc", cd.SelectedText);
    }

    [Fact]
    public void Undo_ThenType_DoesNotMergeWithUndoneGroup()
    {
        var cd = Editor("");
        Type(cd, "abc");
        cd.HandleKey(VkZ, ctrl: true, shift: false); // back to ""
        Type(cd, "z");
        Assert.Equal("z", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false); // should remove just "z"
        Assert.Equal("", cd.Code);
    }

    [Fact]
    public void Backspace_Coalesces_IntoSingleUndo()
    {
        var cd = Editor("hello");
        cd.HandleKey(End, false, false);
        cd.HandleKey(Backspace, false, false);
        cd.HandleKey(Backspace, false, false); // removed "lo"
        Assert.Equal("hel", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false);
        Assert.Equal("hello", cd.Code);
    }

    [Fact]
    public void CanUndoRedo_FlagsTrackHistory()
    {
        var cd = Editor("");
        Assert.False(cd.CanUndo);
        Type(cd, "x");
        Assert.True(cd.CanUndo);
        Assert.False(cd.CanRedo);
        cd.HandleKey(VkZ, ctrl: true, shift: false);
        Assert.False(cd.CanUndo);
        Assert.True(cd.CanRedo);
    }

    // ── Clipboard ──

    [Fact]
    public void Paste_InsertsClipboardTextAtCaret()
    {
        var cd = Editor("abc");
        cd.ClipboardGet = () => "XY";
        cd.HandleKey(Right, false, false); // (0,1)
        cd.HandleKey(VkV, ctrl: true, shift: false);
        Assert.Equal("aXYbc", cd.Code);
        Assert.Equal((0, 3), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Paste_MultiLine_IsOneUndoStep()
    {
        var cd = Editor("ab");
        cd.ClipboardGet = () => "1\n2";
        cd.HandleKey(End, false, false);
        cd.HandleKey(VkV, ctrl: true, shift: false);
        Assert.Equal("ab1\n2", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false);
        Assert.Equal("ab", cd.Code);
    }

    [Fact]
    public void Cut_Selection_CopiesAndRemoves()
    {
        var cd = Editor("abcd");
        string? clip = null;
        cd.ClipboardSet = t =>
        {
            clip = t;
            return true;
        };
        cd.HandleKey(Right, false, false); // (0,1)
        cd.HandleKey(Right, false, true);
        cd.HandleKey(Right, false, true); // select "bc"
        cd.HandleKey(VkX, ctrl: true, shift: false);
        Assert.Equal("bc", clip);
        Assert.Equal("ad", cd.Code);
    }

    [Fact]
    public void Cut_NoSelection_CutsWholeLine()
    {
        var cd = Editor("ab\ncd");
        string? clip = null;
        cd.ClipboardSet = t =>
        {
            clip = t;
            return true;
        };
        cd.HandleKey(VkX, ctrl: true, shift: false); // caret on line 0
        Assert.Equal("ab\n", clip);
        Assert.Equal("cd", cd.Code);
    }

    // ── Indentation ──

    [Fact]
    public void Tab_InsertsSpacesToNextTabStop()
    {
        var cd = Editor("");
        cd.HandleKey(Tab, false, false);
        Assert.Equal("    ", cd.Code); // tab size 4, from column 0
    }

    [Fact]
    public void Tab_FromMidColumn_FillsToNextStop()
    {
        var cd = Editor("ab");
        cd.HandleKey(End, false, false); // column 2
        cd.HandleKey(Tab, false, false);
        Assert.Equal("ab  ", cd.Code); // 2 spaces reach column 4
    }

    [Fact]
    public void Tab_WithTabCharMode_InsertsTab()
    {
        var cd = Editor("");
        cd.IndentWithSpaces = false;
        cd.HandleKey(Tab, false, false);
        Assert.Equal("\t", cd.Code);
    }

    [Fact]
    public void Tab_MultiLineSelection_IndentsEachLine()
    {
        var cd = Editor("a\nb");
        cd.HandleKey(Down, false, true); // select from (0,0) to (1,0)
        cd.HandleKey(End, false, true); // extend to (1,1) → spans both lines
        cd.HandleKey(Tab, false, false);
        Assert.Equal("    a\n    b", cd.Code);
    }

    [Fact]
    public void ShiftTab_OutdentsSelection()
    {
        var cd = Editor("    a\n    b");
        cd.HandleKey(0x41, ctrl: true, shift: false); // Ctrl+A select all
        cd.HandleKey(Tab, ctrl: false, shift: true);
        Assert.Equal("a\nb", cd.Code);
    }

    [Fact]
    public void Enter_AutoIndents_FromCurrentLine()
    {
        var cd = Editor("  ab");
        cd.HandleKey(End, false, false); // (0,4)
        cd.HandleKey(Enter, false, false);
        Assert.Equal("  ab\n  ", cd.Code);
        Assert.Equal((1, 2), (cd.CaretLine, cd.CaretColumn));
    }

    // ── Line operations ──

    [Fact]
    public void AltDown_MovesLineDown()
    {
        var cd = Editor("a\nb\nc"); // caret starts at line 0
        cd.HandleKey(Down, ctrl: false, shift: false, alt: true); // move line 0 down
        Assert.Equal("b\na\nc", cd.Code);
    }

    [Fact]
    public void AltUp_MovesLineUp()
    {
        var cd = Editor("a\nb\nc");
        cd.HandleKey(Down, false, false); // caret line 1
        cd.HandleKey(Up, ctrl: false, shift: false, alt: true); // move line 1 up
        Assert.Equal("b\na\nc", cd.Code);
    }

    [Fact]
    public void ShiftAltDown_DuplicatesLine()
    {
        var cd = Editor("a\nb");
        cd.HandleKey(Down, ctrl: false, shift: true, alt: true); // duplicate line 0 downward
        Assert.Equal("a\na\nb", cd.Code);
    }

    [Fact]
    public void CtrlShiftK_DeletesLine()
    {
        var cd = Editor("a\nb\nc");
        cd.HandleKey(Down, false, false); // caret line 1
        cd.HandleKey(VkK, ctrl: true, shift: true);
        Assert.Equal("a\nc", cd.Code);
    }

    [Fact]
    public void MoveLine_IsUndoable()
    {
        var cd = Editor("a\nb");
        cd.HandleKey(Down, ctrl: false, shift: false, alt: true); // move line 0 down → "b\na"
        Assert.Equal("b\na", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false);
        Assert.Equal("a\nb", cd.Code);
    }

    // ── Comment toggling ──

    [Fact]
    public void CtrlSlash_TogglesLineComment_CSharp()
    {
        var cd = Editor("x = 1;", CodeLanguage.CSharp);
        cd.HandleKey(Slash, ctrl: true, shift: false);
        Assert.Equal("// x = 1;", cd.Code);
        cd.HandleKey(Slash, ctrl: true, shift: false);
        Assert.Equal("x = 1;", cd.Code);
    }

    [Fact]
    public void CtrlSlash_Python_UsesHash()
    {
        var cd = Editor("x = 1", CodeLanguage.Python);
        cd.HandleKey(Slash, ctrl: true, shift: false);
        Assert.Equal("# x = 1", cd.Code);
    }

    [Fact]
    public void CtrlSlash_PreservesIndentation()
    {
        var cd = Editor("    return x;", CodeLanguage.CSharp);
        cd.HandleKey(Slash, ctrl: true, shift: false);
        Assert.Equal("    // return x;", cd.Code);
    }

    [Fact]
    public void CtrlSlash_NoLineCommentLanguage_IsNoOp()
    {
        var cd = Editor("{ }", CodeLanguage.Json);
        cd.HandleKey(Slash, ctrl: true, shift: false);
        Assert.Equal("{ }", cd.Code);
    }

    [Fact]
    public void CtrlSlash_MixedSelection_OnlyCommentsUncommentedLines()
    {
        var cd = Editor("// a\nb\nc", CodeLanguage.CSharp);
        cd.HandleKey(0x41, ctrl: true, shift: false); // select all
        cd.HandleKey(Slash, ctrl: true, shift: false);
        Assert.Equal("// a\n// b\n// c", cd.Code); // already-commented line is not double-commented
    }

    [Fact]
    public void CtrlSlash_KeepsCaretOnSameCharacter()
    {
        var cd = Editor("    var x", CodeLanguage.CSharp);
        for (int i = 0; i < 4; i++)
            cd.HandleKey(Right, false, false); // caret at column 4 (the 'v')
        cd.HandleKey(Slash, ctrl: true, shift: false);
        Assert.Equal("    // var x", cd.Code);
        Assert.Equal((0, 7), (cd.CaretLine, cd.CaretColumn)); // still on 'v', shifted by "// "
    }

    // ── Fixes from adversarial review ──

    [Fact]
    public void Cut_LastLine_RemovesWholeLine()
    {
        var cd = Editor("ab\ncd");
        string? clip = null;
        cd.ClipboardSet = t =>
        {
            clip = t;
            return true;
        };
        cd.HandleKey(Down, false, false); // caret on last line
        cd.HandleKey(VkX, ctrl: true, shift: false);
        Assert.Equal("cd\n", clip);
        Assert.Equal("ab", cd.Code); // line removed entirely, not left blank
    }

    [Fact]
    public void Enter_AutoIndents_FromSelectionStartLine()
    {
        var cd = Editor("  foo\nbar");
        cd.HandleKey(Right, false, false);
        cd.HandleKey(Right, false, false); // (0,2) — inside the indentation boundary
        cd.HandleKey(Down, false, true); // extend to (1,2)
        cd.HandleKey(End, false, true); // extend to (1,3) — forward multi-line selection
        cd.HandleKey(Enter, false, false);
        Assert.Equal("  \n  ", cd.Code); // new line carries line 0's two-space indent
        Assert.Equal((1, 2), (cd.CaretLine, cd.CaretColumn));
    }

    // ── Read-only guard for new editing keys ──

    [Fact]
    public void ReadOnly_IgnoresEditorShortcuts()
    {
        var cd = new CodeDisplay
        {
            Code = "abc",
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.ClipboardGet = () => "XY";
        cd.HandleKey(Tab, false, false);
        cd.HandleKey(VkV, ctrl: true, shift: false);
        cd.HandleKey(Slash, ctrl: true, shift: false);
        cd.HandleKey(VkK, ctrl: true, shift: true);
        Assert.Equal("abc", cd.Code);
    }

    // ── Ctrl+C copy shortcut (T-5.20) ──
    // These fill the coverage hole that let the Ctrl+C bug ship: there was no test that the copy key
    // reaches the clipboard write, and no test that a failed write is surfaced rather than swallowed.

    [Fact]
    public void CtrlC_Editor_WithSelection_CopiesSelectionToClipboard()
    {
        var cd = Editor("abcd");
        string? clip = null;
        cd.ClipboardSet = t =>
        {
            clip = t;
            return true;
        };
        cd.HandleKey(Right, false, false); // (0,1)
        cd.HandleKey(Right, false, true);
        cd.HandleKey(Right, false, true); // select "bc"
        cd.HandleKey(VkC, ctrl: true, shift: false);
        Assert.Equal("bc", clip);
        Assert.Equal("abcd", cd.Code); // copy never mutates the buffer
    }

    [Fact]
    public void CtrlC_Viewer_NoSelection_CopiesWholeDocument()
    {
        var cd = new CodeDisplay
        {
            Code = "line one\nline two",
            Width = 600,
            Height = 400,
        }; // ReadOnly defaults true — the read-only viewer
        string? clip = null;
        cd.ClipboardSet = t =>
        {
            clip = t;
            return true;
        };
        Assert.True(cd.HandleKey(VkC, ctrl: true, shift: false)); // key is consumed
        Assert.Equal("line one\nline two", clip);
    }

    [Fact]
    public void CopyButton_WhenClipboardWriteFails_DoesNotShowCopiedConfirmation()
    {
        var cd = Editor("abc");
        cd.ClipboardSet = _ => false; // simulate the failing native write
        cd.LayoutForTest();
        var r = cd.CopyButtonRectForTest();
        cd.OnMouseDown(MouseButton.Left, (int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        Assert.False(cd.CopiedForTest); // no false "Copied!" tick when the write failed
    }

    [Fact]
    public void CopyButton_WhenClipboardWriteSucceeds_ShowsCopiedConfirmation()
    {
        var cd = Editor("abc");
        cd.ClipboardSet = _ => true;
        cd.LayoutForTest();
        var r = cd.CopyButtonRectForTest();
        cd.OnMouseDown(MouseButton.Left, (int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        Assert.True(cd.CopiedForTest);
    }

    [Fact]
    public void Cut_WhenClipboardWriteFails_PreservesText()
    {
        var cd = Editor("abcd");
        cd.ClipboardSet = _ => false; // the clipboard rejected the write
        cd.HandleKey(Right, false, false); // (0,1)
        cd.HandleKey(Right, false, true);
        cd.HandleKey(Right, false, true); // select "bc"
        cd.HandleKey(VkX, ctrl: true, shift: false);
        Assert.Equal("abcd", cd.Code); // text is not deleted when the copy never landed
    }
}
