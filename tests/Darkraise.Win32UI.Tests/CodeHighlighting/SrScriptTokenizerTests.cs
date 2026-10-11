namespace Darkraise.Win32UI.Tests.CodeHighlighting;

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
    public void Type_names_are_types(string word) => Assert.Equal(TokenKind.Type, Tok.KindOf(Lang, $"{word} x;", word));

    [Fact]
    public void Line_comment_runs_to_end_of_line() =>
        Assert.Equal(TokenKind.Comment, Tok.KindOf(Lang, "x=1; // set the thing", "// set the thing"));

    [Fact]
    public void Single_quoted_string_is_a_string() =>
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(Lang, "SetName('nova');", "'nova'"));

    [Fact]
    public void Double_quoted_string_is_a_string() =>
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(Lang, "CT(\"Script.Mod.5\")", "\"Script.Mod.5\""));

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
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(Lang, @"s = 'it\'s fine' ;", @"fine"));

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

    // Process-wide and idempotent, so a static constructor is enough: whichever test runs first
    // registers, and every other class sees the same set. The names below appear in no other
    // tokenizer assertion, so nothing else changes colour because of this.
    static SrScriptTokenizerTests() =>
        SyntaxTokenizers.RegisterKnownNames(
            CodeLanguage.SrScript,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Dist", "StarShips" },
            StringComparer.OrdinalIgnoreCase
        );

    [Fact]
    public void A_registered_builtin_call_is_a_builtin() =>
        Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "d = Dist(a, b);", "Dist"));

    [Fact]
    public void A_registered_builtin_without_a_call_is_still_a_builtin() =>
        Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "x = Dist;", "Dist"));

    [Fact]
    public void A_registered_builtin_matches_case_insensitively() =>
        Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "d = starships(s);", "starships"));

    [Fact]
    public void An_unregistered_call_site_is_still_a_function() =>
        Assert.Equal(TokenKind.Function, Tok.KindOf(Lang, "  MyFunc();", "MyFunc"));

    [Fact]
    public void An_unregistered_bare_identifier_is_still_default() =>
        Assert.Equal(TokenKind.Default, Tok.KindOf(Lang, "x = MyFunc;", "MyFunc"));

    [Fact]
    public void A_keyword_wins_over_the_registry() => Assert.Equal(TokenKind.Keyword, Tok.KindOf(Lang, "if (x) { }", "if"));

    // C# classifies any capitalised identifier as a type before it ever looks for a call site, so
    // Type — not Function — is what this line yields with the registry out of the picture.
    [Fact]
    public void An_unregistered_language_classifies_as_before() =>
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.CSharp, "var d = Dist(a, b);", "Dist"));
}
