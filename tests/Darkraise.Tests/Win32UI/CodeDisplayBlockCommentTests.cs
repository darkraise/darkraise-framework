namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Block-comment toggling on <see cref="CodeDisplay"/> (Shift+Alt+A): wrap the selection — or the caret
/// line's content — in the language's block delimiters, or unwrap it when already wrapped. One undoable
/// edit; unlike line comments it can wrap a partial multi-line span.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayBlockCommentTests
{
    private const int A = 0x41;

    public CodeDisplayBlockCommentTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code, CodeLanguage lang = CodeLanguage.CSharp) =>
        new()
        {
            Code = code,
            Language = lang,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void WrapsSelection_CSharp()
    {
        var cd = Editor("int x = 1;");
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("/* int x = 1; */", cd.Code);
    }

    [Fact]
    public void UnwrapsWhenAlreadyCommented()
    {
        var cd = Editor("/* int x = 1; */");
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("int x = 1;", cd.Code);
    }

    [Fact]
    public void RoundTrips()
    {
        var cd = Editor("x");
        cd.SelectAll();
        cd.ToggleBlockComment(); // wrap (and re-select the wrapped text)
        Assert.Equal("/* x */", cd.Code);
        cd.ToggleBlockComment(); // unwrap the re-selected text
        Assert.Equal("x", cd.Code);
    }

    [Fact]
    public void NoSelection_WrapsLineContentAfterIndent()
    {
        var cd = Editor("  foo");
        cd.ToggleBlockComment();
        Assert.Equal("  /* foo */", cd.Code);
    }

    [Fact]
    public void Xml_UsesAngleDelimiters()
    {
        var cd = Editor("<a/>", CodeLanguage.Xml);
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("<!-- <a/> -->", cd.Code);
    }

    [Fact]
    public void WrapsMultiLineSelection()
    {
        var cd = Editor("a\nb");
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("/* a\nb */", cd.Code);
    }

    [Fact]
    public void LanguageWithoutBlockComment_IsNoOp()
    {
        var cd = Editor("x", CodeLanguage.PlainText);
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("x", cd.Code);
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void ReadOnly_IsNoOp()
    {
        var cd = new CodeDisplay
        {
            Code = "x",
            Language = CodeLanguage.CSharp,
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("x", cd.Code);
    }

    [Fact]
    public void Undo_RestoresOriginal_AsSingleUnit()
    {
        var cd = Editor("int x = 1;");
        cd.SelectAll();
        cd.ToggleBlockComment();
        cd.Undo();
        Assert.Equal("int x = 1;", cd.Code);
        Assert.False(cd.CanUndo); // the whole wrap was one undo step, not two half-edits
    }

    [Fact]
    public void ShiftAltA_TogglesBlockComment()
    {
        var cd = Editor("x");
        cd.SelectAll();
        cd.HandleKey(A, ctrl: false, shift: true, alt: true);
        Assert.Equal("/* x */", cd.Code);
    }

    [Fact]
    public void FiresStateChangedOnce()
    {
        var cd = Editor("x");
        cd.SelectAll();
        int count = 0;
        cd.StateChanged += () => count++;
        cd.ToggleBlockComment();
        Assert.Equal(1, count);
    }
}
