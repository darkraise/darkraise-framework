using System.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Parsing.Tokens;

namespace Darkraise.Tests.Text.Html;

public sealed class HtmlParserCancellationTests
{
    private static CancellationToken Cancelled() => new(canceled: true);

    [Fact]
    public void The_tokenizer_checks_the_token_inside_one_long_token()
    {
        var comment = "<!--" + new string('x', 100_000) + "-->";
        var tokenizer = new HtmlTokenizer(comment, null, Cancelled());

        Assert.Throws<OperationCanceledException>(() => tokenizer.Tokenize().First());
    }

    [Fact]
    public void The_tree_builder_checks_the_token_before_each_token()
    {
        HtmlToken[] tokens = [new TextToken("x"), new EndOfFileToken()];
        var builder = new HtmlTreeBuilder(HtmlParser.DefaultOptions, cancellationToken: Cancelled());

        Assert.Throws<OperationCanceledException>(() => builder.Build(tokens));
    }

    [Fact]
    public void A_cancelled_parse_throws_instead_of_returning_an_empty_document()
    {
        Assert.Throws<OperationCanceledException>(() => HtmlParser.Parse("<p>x</p>", null, Cancelled()));
    }

    [Fact]
    public void A_cancelled_fragment_parse_throws()
    {
        var context = HtmlParser.Parse("<div id=a></div>").GetElementById("a")!;

        Assert.Throws<OperationCanceledException>(() => HtmlParser.ParseFragmentInto("<b>x</b>", context, null, Cancelled()));
    }

    [Fact]
    public async Task ParseAsync_cancels_the_parse_as_well_as_the_read()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<p>x</p>"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HtmlParser.ParseAsync(stream, cancellationToken: Cancelled())
        );
    }

    [Fact]
    public void A_live_token_parses_as_without_one()
    {
        using var source = new CancellationTokenSource();

        HtmlDocument document = HtmlParser.Parse("<p>x</p>", null, source.Token);

        Assert.Equal("x", document.Body!.InnerText);
    }
}
