using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>A cancelled token stops each entry point of shaping and lines, and the metric reads of a vertical run.</summary>
public sealed class ShapingCancellationTests
{
    private static readonly (int, int, int)[] Ranges = [(0x20, 0x20, 250), (0x61, 0x7A, 500)];

    [Theory]
    [InlineData("ShapingFont.Create")]
    [InlineData("TextShaper.Shape")]
    [InlineData("TextBlock.Create")]
    [InlineData("TextBlock.BreakLines")]
    public void A_token_cancelled_before_the_call_stops_it(string entry)
    {
        ShapingFont font = LineFonts.Create(Ranges);
        const string text = "abc def";
        TextBlock block = Block(font, text, CancellationToken.None);
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            _ = entry switch
            {
                "ShapingFont.Create" => (object)ShapingFont.Create(font.Instance, cancellationToken: source.Token),
                "TextShaper.Shape" => TextShaper.Shape(font, text, 0, text.Length, ShapingOptions.Default, source.Token),
                "TextBlock.Create" => Block(font, text, source.Token),
                _ => block.BreakLines(20, cancellationToken: source.Token),
            };
        });
    }

    // A vertical run reads each glyph's origin through the call's metric budget, which checks the token every 4,096 units
    // of work: 5,000 origins of empty glyphs take more than that. Without vhea an empty glyph sits half an em down.
    [Fact]
    public void A_token_cancelled_while_origins_are_read_stops_them()
    {
        ShapingFont font = LineFonts.Create((0x4E00, 0x4E00 + 4_999, 1_000));
        using var source = new CancellationTokenSource();
        var metrics = new GlyphMetrics(font, source.Token);
        Assert.Equal((500, 500), metrics.GetVerticalOrigin(1));

        source.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            for (int glyph = 2; glyph <= 5_000; glyph++)
            {
                metrics.GetVerticalOrigin(glyph);
            }
        });
    }

    private static TextBlock Block(ShapingFont font, string text, CancellationToken token) =>
        TextBlock.Create(
            text,
            [new TextStyleRun(0, text.Length, new FontFallback([font]), 10, [], null)],
            BidiDirection.LeftToRight,
            token
        );
}
