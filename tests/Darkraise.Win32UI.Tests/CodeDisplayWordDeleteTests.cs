namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Word deletion on <see cref="CodeDisplay"/>: Ctrl+Backspace deletes to the previous word boundary and
/// Ctrl+Delete to the next, each as one undoable edit, joining across lines at the edges and falling back
/// to plain selection deletion when a selection exists.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayWordDeleteTests
{
    private const int Backspace = 0x08,
        Delete = 0x2E,
        Right = 0x27,
        Down = 0x28,
        End = 0x23;

    public CodeDisplayWordDeleteTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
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
        };

    [Fact]
    public void CtrlBackspace_DeletesPreviousWord()
    {
        var cd = Editor("foo bar");
        cd.HandleKey(End, false, false); // caret at end
        cd.HandleKey(Backspace, ctrl: true, shift: false);
        Assert.Equal("foo ", cd.Code);
    }

    [Fact]
    public void CtrlBackspace_AtLineStart_JoinsPreviousLine()
    {
        var cd = Editor("ab\ncd");
        cd.HandleKey(Down, false, false); // caret at (1,0)
        cd.HandleKey(Backspace, ctrl: true, shift: false);
        Assert.Equal("abcd", cd.Code);
    }

    [Fact]
    public void CtrlBackspace_AtDocumentStart_IsNoOp()
    {
        var cd = Editor("ab");
        cd.HandleKey(Backspace, ctrl: true, shift: false);
        Assert.Equal("ab", cd.Code);
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void CtrlDelete_DeletesNextWord()
    {
        var cd = Editor("foo bar"); // caret at (0,0)
        cd.HandleKey(Delete, ctrl: true, shift: false);
        Assert.Equal("bar", cd.Code);
    }

    [Fact]
    public void CtrlDelete_AtLineEnd_JoinsNextLine()
    {
        var cd = Editor("ab\ncd");
        cd.HandleKey(End, false, false); // caret at (0,2)
        cd.HandleKey(Delete, ctrl: true, shift: false);
        Assert.Equal("abcd", cd.Code);
    }

    [Fact]
    public void CtrlDelete_AtDocumentEnd_IsNoOp()
    {
        var cd = Editor("ab");
        cd.HandleKey(End, false, false);
        cd.HandleKey(Delete, ctrl: true, shift: false);
        Assert.Equal("ab", cd.Code);
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void CtrlBackspace_WithSelection_DeletesSelection()
    {
        var cd = Editor("abcd");
        cd.HandleKey(Right, false, false); // (0,1)
        cd.HandleKey(Right, false, true);
        cd.HandleKey(Right, false, true); // select "bc"
        cd.HandleKey(Backspace, ctrl: true, shift: false);
        Assert.Equal("ad", cd.Code);
    }

    [Fact]
    public void CtrlBackspace_ReadOnly_IsNoOp()
    {
        var cd = ReadOnlyViewer("foo bar");
        cd.HandleKey(End, false, false);
        cd.HandleKey(Backspace, ctrl: true, shift: false);
        Assert.Equal("foo bar", cd.Code);
    }

    [Fact]
    public void CtrlBackspace_Undo_RestoresOriginal()
    {
        var cd = Editor("foo bar");
        cd.HandleKey(End, false, false);
        cd.HandleKey(Backspace, ctrl: true, shift: false);
        cd.Undo();
        Assert.Equal("foo bar", cd.Code);
    }
}
