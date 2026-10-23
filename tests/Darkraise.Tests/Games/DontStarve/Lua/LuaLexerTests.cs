namespace Darkraise.Tests.Games.DontStarve.Lua;

using Darkraise.Games.DontStarve.Lua;

public class LuaLexerTests
{
    private static List<LuaToken> Tokens(string text) => LuaLexer.Lex(text).Tokens;

    private static string Kinds(string text) => string.Join(" ", Tokens(text).Select(t => t.Kind.ToString()));

    [Theory]
    [InlineData("3")]
    [InlineData("3.0")]
    [InlineData("3.1416")]
    [InlineData("314.16e-2")]
    [InlineData("0.31416E1")]
    [InlineData("0xff")]
    [InlineData("0x56")]
    [InlineData(".5")]
    [InlineData("1e10")]
    public void Numbers_LexAsOneNumberToken(string text)
    {
        var tokens = Tokens(text);
        Assert.Equal(2, tokens.Count);
        Assert.Equal(LuaTokenKind.NumberLiteral, tokens[0].Kind);
        Assert.Equal(text, tokens[0].Text);
    }

    [Theory]
    [InlineData("\"a\\\"b\"", "a\"b")]
    [InlineData("'\\65\\066'", "AB")]
    [InlineData("\"x\\ny\"", "x\ny")]
    [InlineData("'tab\\tend'", "tab\tend")]
    [InlineData("[[a]]", "a")]
    [InlineData("[==[a]]b]==]", "a]]b")]
    [InlineData("[[\nfirst]]", "first")]
    public void Strings_DecodeToTheirValue(string text, string value)
    {
        var token = Tokens(text)[0];
        Assert.Equal(LuaTokenKind.StringLiteral, token.Kind);
        Assert.Equal(value, token.Text);
    }

    [Fact]
    public void UnfinishedString_IsAnErrorToken_AndLexingContinues()
    {
        Assert.Equal("Error Name Eof", Kinds("\"abc\nx"));
    }

    [Fact]
    public void Comments_AreKeptAside()
    {
        var result = LuaLexer.Lex("x = 1 -- trailing\n--[==[ long\ncomment ]==]\ny = 2");
        Assert.Equal(
            "Name Assign NumberLiteral Name Assign NumberLiteral Eof",
            string.Join(" ", result.Tokens.Select(t => t.Kind.ToString()))
        );
        Assert.Equal(2, result.Comments.Count);
        Assert.False(result.Comments[0].Standalone);
        Assert.Equal(" trailing", result.Comments[0].Text);
        Assert.True(result.Comments[1].Standalone);
        Assert.Equal(1, result.Comments[1].Line);
        Assert.Equal(2, result.Comments[1].EndLine);
    }

    [Fact]
    public void Symbols_LexLongestFirst()
    {
        Assert.Equal(
            "Name Ellipsis Name Concat Name Equal Name NotEqual Name LessEqual Name GreaterEqual Name Colon Name Eof",
            Kinds("a ... b .. c == d ~= e <= f >= g : h")
        );
    }

    [Fact]
    public void Goto_IsANameInLua51()
    {
        Assert.Equal("Name Name Eof", Kinds("goto continue"));
    }

    [Fact]
    public void Positions_AndFirstOnLine()
    {
        var tokens = Tokens("local x\n  y = 1");
        var y = tokens[2];
        Assert.Equal("y", y.Text);
        Assert.Equal(1, y.Line);
        Assert.Equal(2, y.Column);
        Assert.True(y.FirstOnLine);
        Assert.False(tokens[3].FirstOnLine);
        Assert.Equal(4, tokens[3].Column);
        Assert.Equal(5, tokens[3].EndColumn);
    }

    [Fact]
    public void Offsets_ShiftTheFirstLineOnly()
    {
        var tokens = LuaLexer.Lex("a\nb", 10, 4).Tokens;
        Assert.Equal((10, 4), (tokens[0].Line, tokens[0].Column));
        Assert.Equal((11, 0), (tokens[1].Line, tokens[1].Column));
    }

    [Fact]
    public void Keywords_AreTheirOwnKinds()
    {
        Assert.Equal("Local Function Name LeftParen RightParen End Eof", Kinds("local function f() end"));
    }

    [Theory]
    [InlineData("--[[ open\n", 0)]
    [InlineData("x = 1 --[==[ ]] ]=]\n", 2)]
    [InlineData("local s = [[\n", 0)]
    [InlineData("local s = [=[ a ]] b\n", 1)]
    [InlineData("--[[ a ]] x = [[ b ]]\n", -1)]
    [InlineData("-- [[ a line comment\n", -1)]
    [InlineData("x = \"[[\" .. '--[['\n", -1)]
    [InlineData("x = \"a\\\"--[[\"\n", -1)]
    [InlineData("x = \"open\n--[[\n", 0)]
    [InlineData("x = \"a\\\n--[[\" y\n", -1)]
    [InlineData("x1e--x [[\n", -1)]
    [InlineData("x = 3e--x [[\n", 0)]
    [InlineData("#!/bin/lua --[[\nx = 1\n", -1)]
    [InlineData("t[ [[k]] ] = 1\n", -1)]
    [InlineData("", -1)]
    public void OpenLongBracketLevel_MatchesTheFullLex(string text, int level)
    {
        Assert.Equal(level, LuaLexer.Lex(text).OpenLongBracketLevel);
        Assert.Equal(level, LuaLexer.OpenLongBracketLevel(text));
    }

    [Theory]
    [InlineData("x = 1\n--[[ open\ny = 2", 1, 0, true)]
    [InlineData("x = 1 --[==[ open ]] ]=]\n", 0, 6, true)]
    [InlineData("local s = [==[ open\n", 0, 10, false)]
    [InlineData("t = {\n  [[\n", 1, 2, false)]
    public void UnfinishedLongBracket_IsReportedAtItsOpener(string text, int line, int column, bool isComment)
    {
        Assert.Equal((line, column, isComment), LuaLexer.Lex(text).UnfinishedLongBracket);
    }

    [Theory]
    [InlineData("--[[ closed ]] x = [[ b ]]\n")]
    [InlineData("-- [[ a line comment\n")]
    [InlineData("x = \"--[[\"\n")]
    [InlineData("")]
    public void ClosedOrNoLongBracket_ReportsNone(string text)
    {
        Assert.Null(LuaLexer.Lex(text).UnfinishedLongBracket);
    }

    [Fact]
    public void UnfinishedLongBracket_UsesTheDocumentsPositions()
    {
        Assert.Equal((5, 3, true), LuaLexer.Lex("--[[", 5, 3).UnfinishedLongBracket);
        Assert.Equal((6, 0, false), LuaLexer.Lex("a\n[[", 5, 3).UnfinishedLongBracket);
    }
}
