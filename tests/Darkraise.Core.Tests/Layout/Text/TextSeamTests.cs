using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;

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
        var measurer = new FontFileTextMeasurer(FontFile.Load(fontBytes).Faces[0]);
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
        Assert.Equal(font, measurer.ResolveFont(new FontQuery(["monospace"], 10)));
        Assert.Throws<ArgumentException>(() => measurer.MeasureRun(font, "ab", new float[2], out _));
    }

    [Theory]
    [InlineData("a b", "-A-")]
    [InlineData("a  b", "--A-")]
    [InlineData("foo-bar", "---A---")]
    [InlineData("a -5", "-A--")]
    [InlineData("x-5", "---")]
    [InlineData("a/b", "-A-")]
    [InlineData("1/2", "---")]
    [InlineData("a\u00A0b", "---")]
    [InlineData("a\nb", "-M-")]
    [InlineData("\u4E2D\u6587\u3002x", "A-A-")]
    [InlineData("(\u4E2D", "--")]
    [InlineData("a\uFFFCb", "AA-")]
    [InlineData("a\u200Bb", "-A-")]
    [InlineData("su\u00ADper", "--A---")]
    [InlineData("a\u2014b", "AA-")]
    // Emoji sequences stay whole: U+200D, U+FE0F and skin tones join, and the next word may start a line.
    [InlineData("\U0001F469\u200D\U0001F4BB\U0001F469", "----A--")]
    [InlineData("\U0001F6E0\uFE0FTo", "--A--")]
    [InlineData("\U0001F44D\U0001F3FD\U0001F44D", "---A--")]
    [InlineData("a \U0001F3FDb", "-A-A-")]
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
