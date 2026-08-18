namespace Darkraise.Tests.Win32UI.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;

public class SrScriptTokenizerTests
{
    private const CodeLanguage Lang = CodeLanguage.SrScript;

    [Theory]
    [InlineData("if", TokenKind.Keyword)]
    [InlineData("while", TokenKind.Keyword)]
    [InlineData("throw", TokenKind.Keyword)]
    public void Keywords_are_keywords(string word, TokenKind expected) =>
        Assert.Equal(expected, Tok.KindOf(Lang, $"  {word} (x) ", word));

    [Theory]
    [InlineData("int")]
    [InlineData("dword")]
    [InlineData("array")]
    public void Type_names_are_types(string word) =>
        Assert.Equal(TokenKind.Type, Tok.KindOf(Lang, $"{word} x;", word));

    [Fact]
    public void Line_comment_runs_to_end_of_line() =>
        Assert.Equal(TokenKind.Comment, Tok.KindOf(Lang, "x=1; // set the thing", "// set the thing"));

    [Fact]
    public void Single_quoted_string_is_a_string() =>
        Assert.Equal(TokenKind.String, Tok.KindOf(Lang, "SetName('nova');", "'nova'"));

    [Fact]
    public void Double_quoted_string_is_a_string() =>
        Assert.Equal(TokenKind.String, Tok.KindOf(Lang, "CT(\"Script.Mod.5\")", "\"Script.Mod.5\""));

    [Theory]
    [InlineData("123")]
    [InlineData("1.5")]
    [InlineData("1.5e10")]
    [InlineData("1AFh")]
    [InlineData("1011b")]
    public void Number_forms_are_numbers(string literal) =>
        Assert.Equal(TokenKind.Number, Tok.KindOf(Lang, $"x = {literal};", literal));

    [Fact]
    public void Call_site_is_a_function()
    {
        // GRun() — identifier immediately followed by '(' reads as a call, not a bare identifier.
        Assert.Equal(TokenKind.Function, Tok.KindOf(Lang, "  GRun();", "GRun"));
    }

    [Fact]
    public void Block_comment_carries_across_lines()
    {
        const string code = "a=1;\n/* still\nopen */ b=2;";
        Assert.Equal(TokenKind.Comment, Tok.KindInDoc(Lang, code, 2, "open"));
    }

    [Fact]
    public void Block_comments_nest()
    {
        // A single closing delimiter must NOT end a doubly-opened comment: "b" is still commented out.
        const string code = "/* outer /* inner */ b=2;\nc=3; */ d=4;";
        Assert.Equal(TokenKind.Comment, Tok.KindInDoc(Lang, code, 0, "b=2"));
        Assert.Equal(TokenKind.Comment, Tok.KindInDoc(Lang, code, 1, "c=3"));
        Assert.NotEqual(TokenKind.Comment, Tok.KindInDoc(Lang, code, 1, "d=4"));
    }

    [Fact]
    public void Escaped_quote_does_not_end_the_string() =>
        Assert.Equal(TokenKind.String, Tok.KindOf(Lang, @"s = 'it\'s fine' ;", @"fine"));

    [Theory]
    [InlineData("->")]
    [InlineData("==")]
    [InlineData("!=")]
    [InlineData("<=")]
    [InlineData(">=")]
    [InlineData("<<")]
    [InlineData(">>")]
    [InlineData("&&")]
    [InlineData("||")]
    public void Two_char_operators_are_operators(string op) =>
        Assert.Equal(TokenKind.Operator, Tok.KindOf(Lang, $"x {op} y;", op));

    [Theory]
    [InlineData("+")]
    [InlineData("*")]
    [InlineData("=")]
    [InlineData("<")]
    [InlineData(">")]
    public void Single_char_operators_are_operators(string op) =>
        Assert.Equal(TokenKind.Operator, Tok.KindOf(Lang, $"x {op} y;", op));

    [Theory]
    [InlineData("(")]
    [InlineData(")")]
    [InlineData("{")]
    [InlineData("}")]
    [InlineData("[")]
    [InlineData("]")]
    [InlineData(",")]
    [InlineData(";")]
    public void Punctuation_characters_are_punctuation(string ch) =>
        Assert.Equal(TokenKind.Punctuation, Tok.KindOf(Lang, $"x {ch} y", ch));

    [Fact]
    public void Whitespace_before_paren_is_still_a_call() =>
        Assert.Equal(TokenKind.Function, Tok.KindOf(Lang, "Foo (x);", "Foo"));
}
