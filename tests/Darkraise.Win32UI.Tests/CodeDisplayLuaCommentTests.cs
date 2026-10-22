namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>Lua's comment forms: "--" for a line, and a long bracket for a block, at the lowest level whose closer the
/// selection does not contain, because a long comment ends at the first matching closer.</summary>
[Collection("ThemeManager")]
public class CodeDisplayLuaCommentTests
{
    public CodeDisplayLuaCommentTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Language = CodeLanguage.Lua,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    [Fact]
    public void LineComment_AddsAndRemovesTwoDashes()
    {
        var cd = Editor("x = 1");
        Assert.True(cd.SupportsLineComment);
        cd.ToggleLineComment();
        Assert.Equal("-- x = 1", cd.Code);
        cd.ToggleLineComment();
        Assert.Equal("x = 1", cd.Code);
    }

    [Fact]
    public void BlockComment_WrapsInLevelZeroBrackets_AndUnwraps()
    {
        var cd = Editor("x = 1");
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("--[[ x = 1 ]]", cd.Code);
        cd.ToggleBlockComment();
        Assert.Equal("x = 1", cd.Code);
    }

    [Fact]
    public void BlockComment_AroundAClosingBracket_TakesTheNextLevel()
    {
        var cd = Editor("s = [[a]]");
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("--[=[ s = [[a]] ]=]", cd.Code);
        cd.ToggleBlockComment();
        Assert.Equal("s = [[a]]", cd.Code);
    }

    [Fact]
    public void BlockComment_SkipsEveryLevelTheSelectionCloses()
    {
        var cd = Editor("a ]] b ]=] c");
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("--[==[ a ]] b ]=] c ]==]", cd.Code);
    }

    [Fact]
    public void BlockComment_FromOneCommentToAnother_WrapsInsteadOfUnwrapping()
    {
        const string code = "--[[ a ]] x = 1 --[[ b ]]";
        var cd = Editor(code);
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.Equal("--[=[ " + code + " ]=]", cd.Code);
        cd.ToggleBlockComment();
        Assert.Equal(code, cd.Code);
    }

    [Fact]
    public void Goto_IsNotALua51Keyword()
    {
        var words = SyntaxTokenizers.For(CodeLanguage.Lua).CompletionWords;
        Assert.DoesNotContain("goto", words);
        Assert.Contains("local", words);
    }
}
