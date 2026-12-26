using Darkraise.Css.Syntax;
using static Darkraise.Tests.Css.Syntax.CssDump;

namespace Darkraise.Tests.Css.Syntax;

[Trait("Category", "Webview")]
public sealed class CssTokenizerTests
{
    [Theory]
    [InlineData("a b", "<ident a>< ><ident b>")]
    [InlineData("-x --y -\\31  _z é", "<ident -x>< ><ident --y>< ><ident -1>< ><ident _z>< ><ident é>")]
    [InlineData("\\41 B", "<ident AB>")]
    [InlineData("\\110000 \\0 \\D800", "<ident \uFFFD\uFFFD\uFFFD>")]
    [InlineData("a\\", "<ident a\uFFFD>")]
    [InlineData("a\\\nb", "<ident a><delim \\>< ><ident b>")]
    [InlineData("\\😀x", "<ident 😀x>")]
    public void Identifiers_and_escapes(string css, string expected) => Assert.Equal(expected, Tokens(css));

    [Theory]
    [InlineData(
        "12 +1.5 -.5 1e3 1E-2 1e 1.",
        "<number 12i>< ><number 1.5>< ><number -0.5>< ><number 1000>< ><number 0.01>< ><dimension 1i e>< ><number 1i><delim .>"
    )]
    [InlineData("50% 12px -2.5EM 1e-x", "<percentage 50i>< ><dimension 12i px>< ><dimension -2.5 EM>< ><dimension 1i e-x>")]
    [InlineData("1\\70 x", "<dimension 1i px>")]
    [InlineData("+ - . +a", "<delim +>< ><delim ->< ><delim .>< ><delim +><ident a>")]
    [InlineData("1e400", "<number Infinity>")]
    public void Numbers_percentages_and_dimensions(string css, string expected) => Assert.Equal(expected, Tokens(css));

    [Theory]
    [InlineData("#main #1a #-x #\\31  #", "<hash main id>< ><hash 1a>< ><hash -x id>< ><hash 1 id>< ><delim #>")]
    [InlineData("@media @-x @1 @", "<@media>< ><@-x>< ><delim @><number 1i>< ><delim @>")]
    public void Hashes_and_at_keywords(string css, string expected) => Assert.Equal(expected, Tokens(css));

    [Theory]
    [InlineData("\"a'b\" 'c\"d'", "<string a'b>< ><string c\"d>")]
    [InlineData("'a\\'b' 'a\\\nb' 'a\\62'", "<string a'b>< ><string ab>< ><string ab>")]
    [InlineData("'a\nb'", "<bad-string>< ><ident b><string >")]
    [InlineData("'open", "<string open>")]
    [InlineData("'a\\", "<string a>")]
    public void Strings(string css, string expected) => Assert.Equal(expected, Tokens(css));

    [Theory]
    [InlineData("url(a.png) URL( b c.png )", "<url a.png>< ><bad-url>")]
    [InlineData("url(  x.png  )", "<url x.png>")]
    [InlineData("url(\"a.png\") url( 'b')", "<fn url><string a.png><)>< ><fn url>< ><string b><)>")]
    [InlineData("url(a\"b) x", "<bad-url>< ><ident x>")]
    [InlineData("url(a(b) x", "<bad-url>< ><ident x>")]
    [InlineData("url(a\\)b)", "<url a)b>")]
    [InlineData("url(a\\\nb) x", "<bad-url>< ><ident x>")]
    [InlineData("url(open", "<url open>")]
    [InlineData("rgb(1)", "<fn rgb><number 1i><)>")]
    public void Urls_and_functions(string css, string expected) => Assert.Equal(expected, Tokens(css));

    [Theory]
    [InlineData("a/* x */b/**/c", "<ident a><ident b><ident c>")]
    [InlineData("a /* open", "<ident a>< >")]
    [InlineData("<!-- --> <! -->", "<cdo>< ><cdc>< ><delim <><delim !>< ><cdc>")]
    [InlineData(":;,[](){}", "<:><;><,><[><]><(><)><{><}>")]
    [InlineData("a \t\n b", "<ident a>< ><ident b>")]
    public void Comments_punctuation_and_whitespace(string css, string expected) => Assert.Equal(expected, Tokens(css));

    [Theory]
    [InlineData("a\r\nb\rc\fd", "a\nb\nc\nd")]
    [InlineData("a\0b", "a\uFFFDb")]
    [InlineData("\uD800a\uDC00😀", "\uFFFDa\uFFFD😀")]
    [InlineData("plain", "plain")]
    public void Preprocessing_normalizes_newlines_nul_and_lone_surrogates(string css, string expected) =>
        Assert.Equal(expected, CssTokenizer.Preprocess(css));

    [Fact]
    public void Positions_are_lines_and_columns_after_preprocessing()
    {
        CssTokenStream stream = CssTokenizer.Tokenize("a\r\n  b\n\nc", CancellationToken.None);

        Assert.Equal(new(1, 1), stream.PositionOf(0));
        Assert.Equal(new(2, 3), stream.PositionOf(2));
        Assert.Equal(new(4, 1), stream.PositionOf(4));
    }

    [Fact]
    public void A_cancelled_token_ends_the_tokenizer()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => CssTokenizer.Tokenize("a", cancellation.Token));
    }
}
