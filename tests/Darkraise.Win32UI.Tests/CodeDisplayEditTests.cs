namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Editing tests for <see cref="CodeDisplay"/> (when <see cref="CodeDisplay.ReadOnly"/> is false) and
/// the underlying <see cref="CodeDocument.ReplaceRange"/> mutation primitive. Drives editing through the
/// real input entry points (<c>OnChar</c> for typed text, <c>HandleKey</c> for Backspace/Delete/Enter).
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayEditTests
{
    private const int Right = 0x27,
        Down = 0x28,
        Home = 0x24,
        End = 0x23,
        Backspace = 0x08,
        Delete = 0x2E,
        Enter = 0x0D;

    public CodeDisplayEditTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editable(string code = "") =>
        new()
        {
            Code = code,
            Width = 400,
            Height = 200,
            ReadOnly = false,
        };

    private static void Type(CodeDisplay cd, string s)
    {
        foreach (char c in s)
            cd.OnChar(c);
    }

    // ── CodeDocument.ReplaceRange ──

    [Fact]
    public void Document_Insert_SingleLine()
    {
        var doc = new CodeDocument();
        doc.SetText("abc");
        var (l, c) = doc.ReplaceRange(0, 1, 0, 1, "XY");
        Assert.Equal("aXYbc", doc.Text);
        Assert.Equal((0, 3), (l, c));
    }

    [Fact]
    public void Document_Insert_Newline_SplitsLine()
    {
        var doc = new CodeDocument();
        doc.SetText("abc");
        var (l, c) = doc.ReplaceRange(0, 1, 0, 1, "\n");
        Assert.Equal("a\nbc", doc.Text);
        Assert.Equal((1, 0), (l, c));
    }

    [Fact]
    public void Document_DeleteRange_AcrossLines()
    {
        var doc = new CodeDocument();
        doc.SetText("abc\ndef\nghi");
        var (l, c) = doc.ReplaceRange(0, 1, 2, 1, "");
        Assert.Equal("ahi", doc.Text);
        Assert.Equal((0, 1), (l, c));
    }

    [Fact]
    public void Document_Replace_WithMultiLineText()
    {
        var doc = new CodeDocument();
        doc.SetText("hello world");
        var (l, c) = doc.ReplaceRange(0, 5, 0, 6, "\n  ");
        Assert.Equal("hello\n  world", doc.Text);
        Assert.Equal((1, 2), (l, c));
    }

    // ── CodeDisplay typing ──

    [Fact]
    public void Typing_InsertsAtCaret()
    {
        var cd = Editable("bc");
        cd.OnChar('a'); // caret starts at (0,0)
        Assert.Equal("abc", cd.Code);
        Assert.Equal((0, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Typing_IntoEmptyDocument_Accumulates()
    {
        var cd = Editable("");
        Type(cd, "hi");
        Assert.Equal("hi", cd.Code);
        Assert.Equal((0, 2), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Enter_SplitsLineAtCaret()
    {
        var cd = Editable("abc");
        cd.HandleKey(Right, false, false); // (0,1)
        cd.HandleKey(Enter, false, false);
        Assert.Equal("a\nbc", cd.Code);
        Assert.Equal((1, 0), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Backspace_RemovesCharBeforeCaret()
    {
        var cd = Editable("abc");
        cd.HandleKey(End, false, false); // (0,3)
        cd.HandleKey(Backspace, false, false);
        Assert.Equal("ab", cd.Code);
        Assert.Equal((0, 2), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Backspace_AtLineStart_JoinsWithPreviousLine()
    {
        var cd = Editable("ab\ncd");
        cd.HandleKey(Down, false, false);
        cd.HandleKey(Home, false, false); // (1,0)
        cd.HandleKey(Backspace, false, false);
        Assert.Equal("abcd", cd.Code);
        Assert.Equal((0, 2), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Delete_RemovesCharAfterCaret()
    {
        var cd = Editable("abc");
        cd.HandleKey(Delete, false, false); // caret (0,0)
        Assert.Equal("bc", cd.Code);
        Assert.Equal((0, 0), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Delete_AtLineEnd_JoinsNextLine()
    {
        var cd = Editable("ab\ncd");
        cd.HandleKey(End, false, false); // (0,2)
        cd.HandleKey(Delete, false, false);
        Assert.Equal("abcd", cd.Code);
        Assert.Equal((0, 2), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void Typing_ReplacesSelection()
    {
        var cd = Editable("abcd");
        cd.HandleKey(Right, false, false); // (0,1)
        cd.HandleKey(Right, false, true); // select "b"
        cd.HandleKey(Right, false, true); // select "bc"
        cd.OnChar('X');
        Assert.Equal("aXd", cd.Code);
        Assert.Equal((0, 2), (cd.CaretLine, cd.CaretColumn));
        Assert.False(cd.HasSelection);
    }

    [Fact]
    public void Backspace_DeletesSelection()
    {
        var cd = Editable("abcd");
        cd.HandleKey(Right, false, false); // (0,1)
        cd.HandleKey(Right, false, true);
        cd.HandleKey(Right, false, true); // select "bc"
        cd.HandleKey(Backspace, false, false);
        Assert.Equal("ad", cd.Code);
        Assert.Equal((0, 1), (cd.CaretLine, cd.CaretColumn));
    }

    [Fact]
    public void WmChar_MessageRoutesToOnChar()
    {
        // Verifies the WM_CHAR → HandleCharMsg → OnChar dispatch (the path real typed input takes),
        // not just a direct OnChar call. 0x0102 == WM_CHAR.
        var cd = Editable("bc");
        cd.HandleMessage(0x0102u, (IntPtr)(int)'a', IntPtr.Zero);
        Assert.Equal("abc", cd.Code);
        Assert.Equal((0, 1), (cd.CaretLine, cd.CaretColumn));
    }

    // ── Read-only guard ──

    [Fact]
    public void ReadOnly_IgnoresTypingAndEditingKeys()
    {
        var cd = new CodeDisplay
        {
            Code = "abc",
            Width = 400,
            Height = 200,
        }; // ReadOnly defaults true
        cd.OnChar('X');
        cd.HandleKey(Enter, false, false);
        cd.HandleKey(End, false, false);
        cd.HandleKey(Backspace, false, false);
        cd.HandleKey(Delete, false, false);
        Assert.Equal("abc", cd.Code);
    }
}
