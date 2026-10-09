namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Insert-line-above/below (Ctrl+Shift+Enter / Ctrl+Enter, auto-indented) and transpose characters (Ctrl+T).
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayInsertLineTests
{
    private const int Right = 0x27,
        End = 0x23,
        Enter = 0x0D,
        T = 0x54;

    public CodeDisplayInsertLineTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void InsertLineBelow_OpensIndentedLineBelow()
    {
        var cd = Editor("  foo\nbar");
        cd.InsertLineBelow();
        Assert.Equal("  foo\n  \nbar", cd.Code);
        Assert.Equal(1, cd.CaretLine);
        Assert.Equal(2, cd.CaretColumn);
    }

    [Fact]
    public void InsertLineBelow_FromMidLine_StillBelow()
    {
        var cd = Editor("abc");
        cd.HandleKey(Right, false, false); // caret mid-line
        cd.InsertLineBelow();
        Assert.Equal("abc\n", cd.Code);
        Assert.Equal(1, cd.CaretLine);
    }

    [Fact]
    public void InsertLineAbove_OpensIndentedLineAbove()
    {
        var cd = Editor("  foo");
        cd.HandleKey(End, false, false);
        cd.InsertLineAbove();
        Assert.Equal("  \n  foo", cd.Code);
        Assert.Equal(0, cd.CaretLine);
        Assert.Equal(2, cd.CaretColumn);
    }

    [Fact]
    public void CtrlEnter_InsertsLineBelow()
    {
        var cd = Editor("abc");
        cd.HandleKey(Enter, ctrl: true, shift: false);
        Assert.Equal("abc\n", cd.Code);
        Assert.Equal(1, cd.CaretLine);
    }

    [Fact]
    public void CtrlShiftEnter_InsertsLineAbove()
    {
        var cd = Editor("abc");
        cd.HandleKey(Enter, ctrl: true, shift: true);
        Assert.Equal("\nabc", cd.Code);
        Assert.Equal(0, cd.CaretLine);
    }

    [Fact]
    public void Transpose_SwapsCharsAroundCaret()
    {
        var cd = Editor("abcd");
        cd.HandleKey(Right, false, false);
        cd.HandleKey(Right, false, false); // caret at (0,2)
        cd.TransposeChars();
        Assert.Equal("acbd", cd.Code);
        Assert.Equal(3, cd.CaretColumn);
    }

    [Fact]
    public void Transpose_AtLineEnd_SwapsLastTwo()
    {
        var cd = Editor("ab");
        cd.HandleKey(End, false, false);
        cd.TransposeChars();
        Assert.Equal("ba", cd.Code);
    }

    [Fact]
    public void Transpose_AtLineStart_IsNoOp()
    {
        var cd = Editor("abcd"); // caret (0,0)
        cd.TransposeChars();
        Assert.Equal("abcd", cd.Code);
        Assert.False(cd.CanUndo);
    }

    [Fact]
    public void CtrlT_Transposes()
    {
        var cd = Editor("abcd");
        cd.HandleKey(Right, false, false);
        cd.HandleKey(Right, false, false);
        cd.HandleKey(T, ctrl: true, shift: false);
        Assert.Equal("acbd", cd.Code);
    }

    [Fact]
    public void ReadOnly_AreNoOps()
    {
        var cd = new CodeDisplay
        {
            Code = "abc",
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.InsertLineBelow();
        cd.InsertLineAbove();
        cd.TransposeChars();
        Assert.Equal("abc", cd.Code);
    }
}
