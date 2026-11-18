namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The public command API on <see cref="CodeDisplay"/> that a toolbar drives (cut/copy/paste, indent,
/// comment, line operations, select-all) plus the <see cref="CodeDisplay.StateChanged"/> event. These
/// mirror the keyboard paths but are invoked directly, as a toolbar button would.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayCommandApiTests
{
    private const int Right = 0x27,
        Down = 0x28,
        End = 0x23;

    public CodeDisplayCommandApiTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "", CodeLanguage lang = CodeLanguage.PlainText) =>
        new()
        {
            Code = code,
            Language = lang,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    // ── Clipboard commands ──

    [Fact]
    public void Copy_PutsSelectionOnClipboard()
    {
        var cd = Editor("hello");
        string? clip = null;
        cd.ClipboardSet = t =>
        {
            clip = t;
            return true;
        };
        cd.SelectAll();
        cd.Copy();
        Assert.Equal("hello", clip);
    }

    [Fact]
    public void Paste_InsertsClipboardText()
    {
        var cd = Editor("X");
        cd.ClipboardGet = () => "AB";
        cd.HandleKey(End, false, false); // (0,1)
        cd.Paste();
        Assert.Equal("XAB", cd.Code);
    }

    [Fact]
    public void Cut_RemovesSelection()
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
        cd.Cut();
        Assert.Equal("bc", clip);
        Assert.Equal("ad", cd.Code);
    }

    // ── Indentation commands ──

    [Fact]
    public void Indent_InsertsSpacesAtCaret()
    {
        var cd = Editor("");
        cd.Indent();
        Assert.Equal("    ", cd.Code);
    }

    [Fact]
    public void Outdent_RemovesLeadingIndent()
    {
        var cd = Editor("        x"); // 8 leading spaces
        cd.Outdent();
        Assert.Equal("    x", cd.Code); // one indent unit removed
    }

    [Fact]
    public void Outdent_OfAnUnindentedLine_RecordsNoEdit()
    {
        var cd = Editor("x");
        var version = cd.DocumentVersion;
        cd.Outdent();
        Assert.Equal(("x", version, false), (cd.Code, cd.DocumentVersion, cd.CanUndo));
    }

    // ── Line operations ──

    [Fact]
    public void DuplicateLine_CopiesCurrentLineBelow()
    {
        var cd = Editor("a\nb");
        cd.DuplicateLine();
        Assert.Equal("a\na\nb", cd.Code);
    }

    [Fact]
    public void MoveLineDown_SwapsWithNext()
    {
        var cd = Editor("a\nb\nc");
        cd.MoveLineDown();
        Assert.Equal("b\na\nc", cd.Code);
    }

    [Fact]
    public void MoveLineUp_SwapsWithPrevious()
    {
        var cd = Editor("a\nb\nc");
        cd.HandleKey(Down, false, false); // caret line 1
        cd.MoveLineUp();
        Assert.Equal("b\na\nc", cd.Code);
    }

    [Fact]
    public void DeleteLine_RemovesCurrentLine()
    {
        var cd = Editor("a\nb\nc");
        cd.HandleKey(Down, false, false); // caret line 1
        cd.DeleteLine();
        Assert.Equal("a\nc", cd.Code);
    }

    [Fact]
    public void ToggleLineComment_AddsAndRemovesPrefix()
    {
        var cd = Editor("x = 1;", CodeLanguage.CSharp);
        cd.ToggleLineComment();
        Assert.Equal("// x = 1;", cd.Code);
        cd.ToggleLineComment();
        Assert.Equal("x = 1;", cd.Code);
    }

    [Fact]
    public void SelectAll_SelectsWholeDocument()
    {
        var cd = Editor("ab\ncd");
        cd.SelectAll();
        Assert.True(cd.HasSelection);
        Assert.Equal("ab\ncd", cd.SelectedText);
        Assert.Equal(5, cd.SelectionLength);
    }

    // ── StateChanged event ──

    [Fact]
    public void StateChanged_FiresOnTypingAndCaretMove()
    {
        var cd = Editor("abc");
        int count = 0;
        cd.StateChanged += () => count++;

        cd.OnChar('x');
        Assert.True(count > 0);

        int afterEdit = count;
        cd.HandleKey(Right, false, false);
        Assert.True(count > afterEdit);
    }

    [Fact]
    public void StateChanged_ReportsUndoAvailability()
    {
        var cd = Editor("");
        bool canUndoAtLastEvent = false;
        cd.StateChanged += () => canUndoAtLastEvent = cd.CanUndo;
        cd.OnChar('a');
        Assert.True(canUndoAtLastEvent);
    }

    [Fact]
    public void StateChanged_FiresOncePerEdit_WithFinalCaret()
    {
        var cd = Editor("");
        int count = 0;
        int colAtFire = -1;
        cd.StateChanged += () =>
        {
            count++;
            colAtFire = cd.CaretColumn;
        };
        cd.OnChar('a');
        Assert.Equal(1, count); // not a stale + final double-fire
        Assert.Equal(1, colAtFire); // post-edit caret, never the pre-edit position
    }

    [Fact]
    public void StateChanged_FiresOncePerCaretMove()
    {
        var cd = Editor("abc");
        int count = 0;
        cd.StateChanged += () => count++;
        cd.HandleKey(Right, false, false);
        Assert.Equal(1, count);
    }

    // ── Read-only guard ──

    [Fact]
    public void ReadOnly_PublicMutatingCommands_AreNoOps()
    {
        var cd = new CodeDisplay
        {
            Code = "a\nb",
            Language = CodeLanguage.CSharp,
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.ClipboardGet = () => "ZZ";
        cd.Cut();
        cd.Paste();
        cd.Indent();
        cd.Outdent();
        cd.DuplicateLine();
        cd.MoveLineDown();
        cd.MoveLineUp();
        cd.DeleteLine();
        cd.ToggleLineComment();
        Assert.Equal("a\nb", cd.Code);
    }
}
