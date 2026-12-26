using Darkraise.Css;
using Darkraise.Css.Syntax;

namespace Darkraise.Tests.Css.Syntax;

[Trait("Category", "Webview")]
public sealed class CssCancellationTests
{
    [Fact]
    public void A_cancelled_token_ends_the_parse()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => StyleSheet.Parse("a{b:c}", null, cancellation.Token));
    }

    [Theory]
    [InlineData("a{b:c} ")]
    [InlineData("a{b:c; d{e:f}} ")]
    [InlineData("x ")]
    public void The_parser_loops_check_the_token(string unit)
    {
        CssTokenStream stream = CssTokenizer.Tokenize(string.Concat(Enumerable.Repeat(unit, 5_000)), CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            CssParser.Parse(stream, new CssLimits { MaxRules = 1_000_000 }, CssLimitHits.None, cancellation.Token)
        );
    }
}
