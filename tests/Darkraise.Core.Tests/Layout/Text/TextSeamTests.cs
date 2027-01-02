using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Text;

[Trait("Category", "Webview")]
public sealed class TextSeamTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Layout/README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Text");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];
        string[] source = File.ReadAllLines(RepositoryFiles.Path("tests/Darkraise.Core.Tests/Layout/Text/TextSeamTests.cs"));
        int start = Array.FindIndex(source, line => line.Trim() == "// README:text");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.Equal([.. source[(start + 1)..end].Select(line => line.Trim())], sample);
    }

    [Fact]
    public void ReadmeTextSample()
    {
        byte[] fontBytes = File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/webview/WebBox.ttf"));
        // README:text
        var measurer = new FontFileTextMeasurer(FontFile.Read(fontBytes).Faces[0]);
        FontHandle font = measurer.ResolveFont(new FontQuery(["sans-serif"], 16));
        float[] offsets = new float[6];
        measurer.MeasureRun(font, "ab cd", offsets, out FontLineMetrics metrics);
        var breaks = new LineBreakKind[5];
        SimpleLineBreaker.Instance.FindBreaks("ab cd", breaks);
        // README:end

        Assert.Equal([0f, 16, 32, 48, 64, 80], offsets);
        Assert.Equal(12.8f, metrics.Ascent, 0.001f);
        Assert.Equal(3.2f, metrics.Descent, 0.001f);
        Assert.Equal(12.8f, metrics.XHeight, 0.001f);
        Assert.Equal(16f, metrics.ZeroAdvance, 0.001f);
        Assert.Equal(16f, metrics.AverageAdvance, 0.001f);
        Assert.Equal(16f, metrics.MaxAdvance, 0.001f);
        Assert.Equal(
            [LineBreakKind.None, LineBreakKind.None, LineBreakKind.Allowed, LineBreakKind.None, LineBreakKind.None],
            breaks
        );
    }

    [Fact]
    public void Surrogate_pairs_and_ignorables_measure_as_clusters()
    {
        FontFileTextMeasurer measurer = Darkraise.Tests.Layout.WebUnitLayout.Measurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["serif"], 10, 700, FontSlant.Italic));
        float[] offsets = new float[5];
        measurer.MeasureRun(font, "\U0001F600\u00ADa", offsets, out _);
        Assert.Equal([0f, 0, 10, 10, 20], offsets);
        measurer.MeasureRun(font, "a\uFE0Eb", offsets, out _);
        Assert.Equal([0f, 10, 10, 20], offsets[..4]);
        Assert.Equal(font, measurer.ResolveFont(new FontQuery(["monospace"], 10)));
        Assert.Throws<ArgumentException>(() => measurer.MeasureRun(font, "ab", new float[2], out _));
    }

    // In quotes a generic name asks for a font called so, and no computer has one; system-ui Chrome takes either way.
    [Theory]
    [InlineData("'Open Sans', 'sans-serif'", new[] { "Open Sans" })]
    [InlineData("'Open Sans', sans-serif", new[] { "Open Sans", "sans-serif" })]
    [InlineData("'Monospace', monospace", new[] { "monospace" })]
    [InlineData("'system-ui'", new[] { "system-ui" })]
    [InlineData("'serif'", new string[0])]
    public void A_generic_family_in_quotes_is_not_asked_for(string families, string[] asked)
    {
        HtmlDocument document = HtmlDocument.Parse("<p id=p>a</p>");
        HtmlElement element = document.GetElementById("p")!;
        element.SetAttribute("style", $"font-family: {families}");
        using var styles = new StyleEngine(document);

        string[] actual = [.. LayoutContext.QueryOf(styles.GetComputedStyle(element)).Families];
        Assert.Equal(asked, actual);
    }

    // Where Chrome breaks the same text, U+FFFC being an atomic inline.
    [Theory]
    [InlineData("a b", "-A-")]
    [InlineData("a  b", "--A-")]
    [InlineData("foo-bar", "---A---")]
    [InlineData("a -5", "-A--")]
    [InlineData("x-5", "-A-")]
    [InlineData("-5(-5)", "------")]
    [InlineData("2024-01-15", "----A--A--")]
    [InlineData("a/b", "---")]
    [InlineData("1/2", "---")]
    [InlineData("N/A", "---")]
    [InlineData("why?yes", "---A---")]
    [InlineData("no?!", "----")]
    [InlineData("f(x)", "----")]
    [InlineData("a%(b)", "-A---")]
    [InlineData("a\u00A0b", "---")]
    [InlineData("a\nb", "-M-")]
    [InlineData("\u4E2D\u6587\u3002x", "A-A-")]
    [InlineData("(\u4E2D", "--")]
    [InlineData("a\uFFFCb", "AA-")]
    [InlineData("a\u200Bb", "-A-")]
    [InlineData("su\u00ADper", "--A---")]
    [InlineData("a\u2014b", "AA-")]
    [InlineData("a\u2026b", "-A-")]
    [InlineData("\u00E9-\u00E9", "-A-")]
    [InlineData("\u201Ca\u201D\u2014b", "---A-")]
    [InlineData("a\u2013b", "-A-")]
    [InlineData("a \u2013b", "-A--")]
    [InlineData("a \u20135", "-AA-")]
    [InlineData("a \u2013\u20AC", "-AA-")]
    [InlineData("a \u2013\u00BD", "-A--")]
    [InlineData("a -\u00E9", "-A--")]
    [InlineData("\u56FD\u2014\u2014\u5317", "A-A-")]
    // The mark that repeats a character, the middle dot and signs like the degree's start no line; the long mark may.
    [InlineData("\u69D8\u3005\u306A", "-A-")]
    [InlineData("\u30E9\u30FC\u30E1\u30F3", "AAA-")]
    [InlineData("\u6771\u4EAC\u30FB\u5927\u962A", "A-AA-")]
    [InlineData("50\uFF05\u3067\u3059", "--AA-")]
    [InlineData("5\u2103", "--")]
    [InlineData("\u8BF4\u201C\u4F60\u201D\u3002", "A----")]
    [InlineData("\u4F60\u201C\u597D", "A--")]
    [InlineData("C++\u8BED", "----")]
    // Emoji sequences stay whole: U+200D, U+FE0F and skin tones join, and the next word may start a line.
    [InlineData("\U0001F469\u200D\U0001F4BB\U0001F469", "----A--")]
    [InlineData("\U0001F6E0\uFE0FTo", "--A--")]
    [InlineData("\U0001F44D\U0001F3FD\U0001F44D", "---A--")]
    [InlineData("a \U0001F3FDb", "-A-A-")]
    [InlineData("\U0001F1EB\U0001F1F7\U0001F1E9\U0001F1EA", "---A----")]
    public void Simple_breaker_finds_opportunities(string text, string expected)
    {
        var breaks = new LineBreakKind[text.Length];
        SimpleLineBreaker.Instance.FindBreaks(text, breaks);
        string actual = string.Concat(
            breaks.Select(b =>
                b switch
                {
                    LineBreakKind.Allowed => 'A',
                    LineBreakKind.Mandatory => 'M',
                    _ => '-',
                }
            )
        );
        Assert.Equal(expected, actual);
    }
}
