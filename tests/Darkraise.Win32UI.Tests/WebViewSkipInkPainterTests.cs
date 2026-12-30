using static Darkraise.Win32UI.Tests.WebViewPainting;

namespace Darkraise.Win32UI.Tests;

// Lines under text leave gaps where letters cross them. The places are Chromium 159's: the box font's letters are squares
// of an em, a fifth of it under the baseline.
public sealed class WebViewSkipInkPainterTests
{
    private const string Line = "position:absolute;left:10px;top:10px;margin:0;white-space:pre;line-height:1;";

    [Theory]
    [InlineData("font-size:40px;text-decoration:underline red", "54-166")]
    [InlineData("font-size:18px;text-decoration:underline red", "30-80")]
    [InlineData("font-size:40px;text-decoration:underline red 1px", "51-169")]
    [InlineData("font-size:40px;text-decoration:underline red 10px", "60-160")]
    [InlineData("font-size:40px;text-decoration:underline double red", "54-166 54-166")]
    [InlineData("font-size:40px;text-decoration:underline red;text-decoration-skip-ink:none", "10-210")]
    [InlineData("font-size:40px;text-decoration:underline red 2px;text-underline-offset:9px", "10-210")]
    [InlineData("font-size:40px;text-decoration:overline red", "10-210")]
    [InlineData("font-size:40px;text-decoration:line-through red", "10-210")]
    public void A_line_leaves_gaps_around_the_letters_it_crosses(string style, string expected)
    {
        using var page = new Page($"<p style='{Line}{style}'>a   a</p>");

        Assert.Equal(expected, Spans(page.Paint()));
    }

    // Chromium keeps the line whole through Chinese characters, except with the value all.
    [Theory]
    [InlineData("auto", "10-130")]
    [InlineData("all", "54-86")]
    public void A_line_runs_through_ideographs(string skip, string expected)
    {
        using var page = new Page(
            $"<p style='{Line}font-size:40px;text-decoration:underline red;text-decoration-skip-ink:{skip}'>\u6F22 \u6F22</p>"
        );

        Assert.Equal(expected, Spans(page.Paint()));
    }

    [Fact]
    public void A_shadow_of_a_line_has_the_same_gaps()
    {
        using var page = new Page(
            $"<p style='{Line}font-size:40px;text-decoration:underline transparent;text-shadow:5px 50px red'>a   a</p>"
        );

        Assert.Equal("59-171", Spans(page.Paint()));
    }

    [Theory]
    [InlineData("dotted")]
    [InlineData("dashed")]
    [InlineData("wavy")]
    public void A_patterned_line_is_clipped_between_the_letters(string pattern)
    {
        using var page = new Page($"<p style='{Line}font-size:40px;text-decoration:underline {pattern} red'>a   a</p>");

        RecordingDrawingContext.RecordedRect clip = Assert.Single(page.Paint().PathClips);
        Near(54, clip.X);
        Near(166, clip.Right());
    }

    private static string Spans(RecordingDrawingContext context) =>
        string.Join(
            ' ',
            context
                .Rects.Where(rect => rect.Color == Red)
                .Select(rect => FormattableString.Invariant($"{rect.X:0.#}-{rect.Right():0.#}"))
        );
}
