using System.Text;
using Darkraise.Graphics.Svg;
using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Scene;
using Darkraise.Graphics.Svg.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.FontCollections;
using Xunit;

namespace Darkraise.Tests.Graphics.Svg;

/// <summary>What the scene of a document takes in memory: hostile documents name one long value many times.</summary>
public sealed class SvgSceneTests
{
    /// <summary>Each of these took more than 200 MB when every element had a copy of the value.</summary>
    public static TheoryData<string, string> Repeated =>
        new()
        {
            {
                "copies of a path",
                $"<defs><path id=\"a\" d=\"M0 0{Repeat("h1", 200_000)}\"/></defs>{Repeat("<use href=\"#a\"/>", 100)}"
            },
            {
                "copies of a polygon",
                $"<defs><polygon id=\"a\" points=\"{Repeat("1 1 ", 200_000)}\"/></defs>{Repeat("<use href=\"#a\"/>", 100)}"
            },
            {
                "inherited dashes",
                $"<g stroke=\"red\" stroke-dasharray=\"{Repeat("1 ", 200_000)}\">{Repeat("<path d=\"M0 0h1\"/>", 100)}</g>"
            },
            {
                "copies of a style",
                $"<g id=\"a\" style=\"font-family:{Repeat("a", 500_000)}\"/>{Repeat("<use href=\"#a\"/>", 300)}"
            },
            {
                "copies of an element with a font",
                $"<style>#a{{font:9px {Repeat("a", 500_000)}}}</style><g id=\"a\"/>{Repeat("<use href=\"#a\"/>", 300)}"
            },
            {
                "inherited font families",
                $"<text font-family=\"{Repeat("a,", 50_000)}\">{Repeat("<tspan>a</tspan>", 100)}</text>"
            },
            {
                "texts along a path",
                $"<path id=\"a\" d=\"M0 0{Repeat("h1", 20_000)}\"/><text>{Repeat("<textPath href=\"#a\">a</textPath>", 50)}</text>"
            },
        };

    [Theory]
    [MemberData(nameof(Repeated))]
    public void A_long_value_is_kept_once(string what, string content)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();

        Convert(content);

        long taken = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(taken < 100_000_000, $"{what}: {taken} bytes");
    }

    /// <summary>What every element makes for itself, because it depends on where the element is.</summary>
    public static TheoryData<string, string> Refused =>
        new()
        {
            {
                "layers of a filter",
                $"<filter id=\"a\"><feMerge>{Repeat("<feMergeNode/>", 50_000)}</feMerge></filter>{Repeat("<path filter=\"url(#a)\" d=\"M0 0h1v1\"/>", 2_000)}"
            },
            {
                "dashes in a unit that depends on the element",
                $"<g stroke=\"red\" stroke-dasharray=\"{Repeat("1% ", 100_000)}\">{Repeat("<path d=\"M0 0h1\"/>", 1_000)}</g>"
            },
            {
                "filter functions",
                $"<g id=\"a\"><path filter=\"{Repeat("invert()", 50_000)}\" d=\"M0 0h1v1\"/></g>{Repeat("<use href=\"#a\"/>", 40)}"
            },
        };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_scene_of_too_many_numbers_is_refused(string what, string content)
    {
        ImageLimitExceededException refusal = Assert.Throws<ImageLimitExceededException>(() => Convert(content));

        Assert.True(refusal.Message.Contains("numbers", StringComparison.Ordinal), $"{what}: {refusal.Message}");
    }

    [Fact]
    public void A_font_size_is_found_once_for_all_the_lengths_in_it()
    {
        string dashes = Repeat("1em ", 50_000);
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        Convert(
            $"{Repeat("<g font-size=\"1em\">", 200)}<g stroke=\"red\" stroke-dasharray=\"{dashes}\">{Repeat("<path d=\"M0 0h1\"/>", 60)}</g>{Repeat("</g>", 200)}",
            patience.Token
        );

        Assert.False(patience.IsCancellationRequested);
    }

    private static void Convert(string content, CancellationToken cancellationToken = default)
    {
        byte[] document = Encoding.UTF8.GetBytes(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"20\">{content}</svg>"
        );
        var options = new SvgOptions { Fonts = new FontCollectionBuilder().Build(cancellationToken) };
        using var work = new SvgWork(SvgLimits.Default, cancellationToken);
        SvgTree tree = SvgTreeBuilder.Build(document, work);
        SvgConverter.Convert(tree, new SizeD(20, 20), options, new SvgFontStore(options.Fonts), work);
    }

    private static string Repeat(string text, int count) => new StringBuilder().Insert(0, text, count).ToString();
}
