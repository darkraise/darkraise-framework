namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Column (box) selection — a caret per line across a visual-column rectangle (Shift+Alt+drag). Driven here
/// through the DebugBoxSelect hook since mouse drags can't be synthesized headless.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayColumnSelectionTests
{
    public CodeDisplayColumnSelectionTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void Box_CreatesACaretPerLine()
    {
        var cd = Editor("aaaa\nbbbb\ncccc");
        cd.DebugBoxSelect(anchorLine: 0, anchorVisCol: 1, line: 2, visCol: 3);
        Assert.Equal(3, cd.CaretCount);
    }

    [Fact]
    public void Box_TypingReplacesTheColumnOnEachLine()
    {
        var cd = Editor("aaaa\nbbbb\ncccc");
        cd.DebugBoxSelect(0, 1, 2, 3); // columns [1,3) on lines 0..2
        cd.OnChar('X');
        Assert.Equal("aXa\nbXb\ncXc", cd.Code);
    }

    [Fact]
    public void Box_ShortLinesClampToLineEnd()
    {
        var cd = Editor("aaaa\nb\ncccc");
        cd.DebugBoxSelect(0, 1, 2, 3);
        cd.OnChar('X'); // line "b" has nothing in columns [1,3) → caret at its end
        Assert.Equal("aXa\nbX\ncXc", cd.Code);
    }

    [Fact]
    public void Box_SingleLine_IsOneCaret()
    {
        var cd = Editor("aaaa\nbbbb");
        cd.DebugBoxSelect(0, 1, 0, 3);
        Assert.Equal(1, cd.CaretCount);
        cd.OnChar('X');
        Assert.Equal("aXa\nbbbb", cd.Code);
    }
}
