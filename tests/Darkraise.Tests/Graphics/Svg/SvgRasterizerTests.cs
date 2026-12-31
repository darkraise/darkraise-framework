using System.IO.Compression;
using System.Text;
using Darkraise.Graphics.Svg;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Tests.FontCollections;
using Darkraise.Text.FontCollections;
using Xunit;

namespace Darkraise.Tests.Graphics.Svg;

/// <summary>What the corpus of <see cref="SvgConformanceTests"/> does not say: requests, limits, options and hostile documents.</summary>
public sealed class SvgRasterizerTests
{
    private const string Open =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"20\" height=\"20\">";
    private const string Red = "ff0000ff";
    private const string Clear = "00000000";

    private static readonly SvgRasterizer NoFonts = new(new SvgOptions { Fonts = new FontCollectionBuilder().Build() });

    [Fact]
    public void A_request_draws_its_region_at_its_size()
    {
        byte[] document = Encoding.UTF8.GetBytes(Open + "<rect x=\"5\" y=\"5\" width=\"10\" height=\"5\" fill=\"red\"/></svg>");
        SvgDocumentInfo info = SvgDocument.Read(document);

        using PixelBuffer drawn = NoFonts.Rasterize(document, info, new SvgRasterRequest(new RectD(4, 4, 4, 4), 8, 16));

        Assert.Equal((8, 16, SvgDocument.PixelFormat), (drawn.Width, drawn.Height, drawn.Format));
        Assert.Equal([Clear, Clear, Red], [drawn.At(1, 8), drawn.At(4, 3), drawn.At(2, 4)]);
    }

    [Fact]
    public void A_colour_is_premultiplied()
    {
        using PixelBuffer drawn = Draw("<rect width=\"20\" height=\"20\" fill=\"red\" opacity=\"0.5\"/>");

        Assert.Equal("80000080", drawn.At(10, 10));
    }

    [Fact]
    public void A_link_to_a_file_draws_nothing()
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".svg");
        File.WriteAllText(path, Open + "<rect id=\"a\" width=\"20\" height=\"20\" fill=\"red\"/></svg>");
        try
        {
            string link = new Uri(path).AbsoluteUri;

            using PixelBuffer drawn = Draw(
                $"""
                <style>@import url("{link}");</style>
                <image width="20" height="20" xlink:href="{link}"/><image width="20" height="20" xlink:href="{path}"/>
                <use xlink:href="{link}#a"/><rect width="20" height="20" fill="url({link}#a) none"/>
                """
            );

            Assert.Equal(Clear, drawn.At(10, 10));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_document_inside_a_document_is_drawn_packed_or_not(bool isPacked)
    {
        using PixelBuffer drawn = Draw(Nest("<rect width=\"20\" height=\"20\" fill=\"red\"/>", isPacked));

        Assert.Equal(Red, drawn.At(10, 10));
    }

    [Fact]
    public void A_picture_inside_a_picture_is_left_out()
    {
        string inner = Nest("<rect width=\"20\" height=\"20\" fill=\"red\"/>", isPacked: false);

        using PixelBuffer drawn = Draw(Nest(inner + "<rect width=\"5\" height=\"5\" fill=\"red\"/>", isPacked: false));

        Assert.Equal((Red, Clear), (drawn.At(2, 2), drawn.At(10, 10)));
    }

    [Fact]
    public void A_picture_that_cannot_be_read_is_left_out()
    {
        using PixelBuffer drawn = Draw(
            "<image width=\"20\" height=\"20\" xlink:href=\"data:image/png;base64,iVBORw0KGgo=\"/><rect width=\"5\" height=\"5\" fill=\"red\"/>"
        );

        Assert.Equal((Red, Clear), (drawn.At(2, 2), drawn.At(10, 10)));
    }

    [Fact]
    public void A_packed_document_that_grows_too_large_is_left_out()
    {
        using PixelBuffer drawn = Draw(
            Nest(new string(' ', 20_000_000) + "<rect width=\"20\" height=\"20\" fill=\"red\"/>", isPacked: true)
        );

        Assert.Equal(Clear, drawn.At(10, 10));
    }

    [Fact]
    public void Copies_that_copy_copies_are_refused()
    {
        var document = new StringBuilder("<defs><g id=\"g0\"><path d=\"M0 0h1v1\"/></g>");
        for (int i = 1; i < 30; i++)
            document.Append(
                System.Globalization.CultureInfo.InvariantCulture,
                $"<g id=\"g{i}\"><use href=\"#g{i - 1}\"/><use href=\"#g{i - 1}\"/></g>"
            );

        Assert.Throws<ImageLimitExceededException>(() => Draw(document + "</defs><use href=\"#g29\"/>"));
    }

    [Theory]
    [InlineData("<g id=\"a\"><use href=\"#a\"/></g>")]
    [InlineData("<g id=\"a\"><use href=\"#b\"/></g><g id=\"b\"><use href=\"#a\"/></g>")]
    [InlineData(
        "<pattern id=\"a\" width=\"1\" height=\"1\"><rect width=\"9\" height=\"9\" fill=\"url(#a)\"/></pattern><rect width=\"9\" height=\"9\" fill=\"url(#a)\"/>"
    )]
    [InlineData(
        "<linearGradient id=\"a\" href=\"#b\"/><linearGradient id=\"b\" href=\"#a\"/><rect width=\"9\" height=\"9\" fill=\"url(#a)\"/>"
    )]
    [InlineData("<filter id=\"a\"><feImage href=\"#b\"/></filter><rect id=\"b\" width=\"9\" height=\"9\" filter=\"url(#a)\"/>")]
    [InlineData(
        "<marker id=\"a\"><path d=\"M0 0L9 9\" marker-end=\"url(#a)\"/></marker><path d=\"M0 0L9 9\" marker-end=\"url(#a)\"/>"
    )]
    public void An_element_that_names_itself_ends(string content)
    {
        using PixelBuffer drawn = Draw(content);

        Assert.Equal(Clear, drawn.At(19, 0));
    }

    [Fact]
    public void Elements_nested_too_deep_are_refused()
    {
        string content = string.Concat(Enumerable.Repeat("<g>", 5_000)) + string.Concat(Enumerable.Repeat("</g>", 5_000));

        Assert.Throws<ImageLimitExceededException>(() => Draw(content));
    }

    /// <summary>Each of these grows with the square of its size or faster, or once per level of the stack.</summary>
    public static TheoryData<string, string> Costly =>
        new()
        {
            { "filters that draw each other", FilterChain(40) },
            {
                "a gradient of many children and no stop that others name",
                $"<linearGradient id=\"a\">{Repeat("<a/>", 60_000)}</linearGradient>{string.Concat(Enumerable.Range(0, 5_000).Select(i => $"<linearGradient id=\"b{i}\" href=\"#a\"/><path fill=\"url(#b{i})\" d=\"M0 0h1v1\"/>"))}"
            },
            {
                "a filter of many steps that is used often",
                $"<filter id=\"a\" filterUnits=\"userSpaceOnUse\" width=\"20\" height=\"20\">{Repeat("<feOffset/>", 30_000)}</filter><g filter=\"{Repeat("url(#a) ", 200_000)}\"><path d=\"M0 0h1v1\"/></g>"
            },
            {
                "a merge of many layers",
                $"<filter id=\"a\"><feFlood/><feMerge>{Repeat("<feMergeNode/>", 190_000)}</feMerge></filter><rect width=\"20\" height=\"20\" filter=\"url(#a)\"/>"
            },
            {
                "a long value that many elements inherit",
                $"<g stroke=\"red\" stroke-dasharray=\"{Repeat("1 ", 100_000)}\">{Repeat("<path d=\"M0 0h1\"/>", 50_000)}</g>"
            },
            {
                "a long value that the spans of a text inherit, in a mask made for each shape",
                $"<mask id=\"a\" maskContentUnits=\"objectBoundingBox\"><text font-family=\"{Repeat("a,", 50_000)}\">{Repeat("<tspan>a</tspan>", 100)}</text></mask>{Repeat("<rect width=\"9\" height=\"9\" mask=\"url(#a)\"/>", 10_000)}"
            },
            {
                "a long length that the spans of a text look up, in a mask made for each shape",
                $"<mask id=\"a\" maskContentUnits=\"objectBoundingBox\"><text kerning=\"{Repeat("0", 100_000)}\">{Repeat("<tspan>a</tspan>", 100)}</text></mask>{Repeat("<rect width=\"9\" height=\"9\" mask=\"url(#a)\"/>", 10_000)}"
            },
            {
                "a gradient of many stops on many shapes",
                $"<linearGradient id=\"a\">{Repeat("<stop/>", 50_000)}</linearGradient>{Repeat("<rect width=\"9\" height=\"9\" fill=\"url(#a)\"/>", 50_000)}"
            },
            {
                "a rule of many declarations on many elements",
                $"<style>rect{{{Repeat("fill:red;", 100_000)}}}</style>{Repeat("<rect/>", 100_000)}"
            },
            {
                "an attribute tested on many elements",
                $"<style>{Repeat("[class~=b]{fill:red}", 5_000)}</style>{Repeat($"<g class=\"{Repeat("a ", 200)}\"/>", 50_000)}"
            },
            {
                "a selector of many parts",
                $"<style>{string.Join('+', Enumerable.Repeat("g", 100_000))}{{fill:red}}</style>{Repeat("<g/>", 100_000)}"
            },
            { "lines of very short dashes", Repeat("<path d=\"M0 9h20\" stroke=\"#000\" stroke-dasharray=\"0.00005\"/>", 5_000) },
            {
                "copies of many attributes",
                $"<g id=\"a\" {string.Join(' ', Enumerable.Range(0, 50_000).Select(i => $"x{i}=\"\""))}/>{Repeat("<use href=\"#a\"/>", 5_000)}"
            },
            {
                "a long transform that hides an element of a marker",
                $"<marker id=\"a\"><path transform=\"scale(0){Repeat("scale(1)", 100_000)}\" d=\"M0 0h1\"/></marker><path marker-mid=\"url(#a)\" d=\"M0 0{Repeat("h1", 100)}\"/>"
            },
            {
                "a long matrix of a filter on many shapes",
                $"<filter id=\"a\"><feColorMatrix values=\"{Repeat("1 ", 400_000)}\"/></filter>{Repeat("<path filter=\"url(#a)\" d=\"M0 0h1v1\"/>", 100)}"
            },
            {
                "a long kernel of a filter on many shapes",
                $"<filter id=\"a\"><feConvolveMatrix kernelMatrix=\"{Repeat("1 ", 400_000)}\"/></filter>{Repeat("<path filter=\"url(#a)\" d=\"M0 0h1v1\"/>", 100)}"
            },
            {
                "a long condition in a switch of a marker",
                $"<marker id=\"a\"><switch><path systemLanguage=\"{Repeat("a,", 400_000)}\"/></switch></marker><path marker-mid=\"url(#a)\" d=\"M0 0{Repeat("h1", 100)}\"/>"
            },
            {
                "a clip's long transform on many shapes",
                $"<clipPath id=\"a\" clipPathUnits=\"objectBoundingBox\" transform=\"{Repeat("scale(1)", 100_000)}\"/>{Repeat("<path clip-path=\"url(#a)\" d=\"M0 0h1v1\"/>", 100)}"
            },
        };

    [Theory]
    [MemberData(nameof(Costly))]
    public void A_small_document_that_costs_much_ends_soon(string what, string content)
    {
        var rasterizer = new SvgRasterizer(
            new SvgOptions
            {
                Fonts = new FontCollectionBuilder().Build(),
                Limits = new SvgLimits { MaxWork = 100_000_000 },
            }
        );
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        byte[] document = Encoding.UTF8.GetBytes(Open + content + "</svg>");
        SvgDocumentInfo info = SvgDocument.Read(document, TestContext.Current.CancellationToken);
        Exception? refusal = null;
        var drawing = new Thread(
            () =>
                refusal = Record.Exception(() =>
                    rasterizer.Rasterize(document, info, SvgRasterRequest.Whole(info, 20), patience.Token).Dispose()
                ),
            maxStackSize: 1 << 20
        )
        {
            IsBackground = true,
        };

        drawing.Start();

        Assert.True(drawing.Join(TimeSpan.FromSeconds(60)), what);
        Assert.IsType<ImageLimitExceededException>(refusal);
    }

    /// <summary>The font has a and one ideograph.</summary>
    public static TheoryData<string, string> LongTexts =>
        new()
        {
            { "upright and turned characters", $"<text writing-mode=\"tb\">{Repeat("\u4E00a", 40_000)}</text>" },
            { "spans", $"<text>{Repeat("<tspan>a</tspan>", 150_000)}</text>" },
        };

    [Theory]
    [MemberData(nameof(LongTexts))]
    public void A_long_text_takes_time_in_proportion_to_its_length(string what, string content)
    {
        FontCollection fonts = new FontCollectionBuilder()
            .Add(NamedFonts.Build("Text", characters: [(0x61, 0x61), (0x4E00, 0x4E00)]))
            .Build(TestContext.Current.CancellationToken);
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        using PixelBuffer drawn = SvgPictures.Draw(
            Encoding.UTF8.GetBytes(Open + content + "</svg>"),
            20,
            20,
            new SvgRasterizer(
                new SvgOptions
                {
                    Fonts = fonts,
                    Limits = new SvgLimits { MaxElements = 1_000_000 },
                }
            ),
            patience.Token
        );

        Assert.False(patience.IsCancellationRequested, what);
    }

    [Fact]
    public void Pictures_that_filters_hold_together_are_counted()
    {
        const string Rect = "<rect width=\"20\" height=\"20\" filter=\"url(#a)\"/>";
        string merged = string.Concat(Enumerable.Range(0, 10).Select(i => $"<feFlood result=\"r{i}\"/>"));
        string kept = string.Concat(Enumerable.Range(0, 10).Select(i => $"<feMergeNode in=\"r{i}\"/>"));
        var rasterizer = new SvgRasterizer(
            new SvgOptions
            {
                Fonts = new FontCollectionBuilder().Build(),
                Limits = new SvgLimits { MaxFilterPixels = 9 * 400 },
            }
        );

        using (Drawn($"<filter id=\"a\">{merged}</filter>{Rect}")) { }

        Assert.Throws<ImageLimitExceededException>(() =>
            Drawn($"<filter id=\"a\">{merged}<feMerge>{kept}</feMerge></filter>{Rect}")
        );

        PixelBuffer Drawn(string content) => SvgPictures.Draw(Open + content + "</svg>", rasterizer: rasterizer);
    }

    /// <summary>What two elements name, the first one, and the second one, which reaches from 10 to 20.</summary>
    public static TheoryData<string, string, string, string> Shared
    {
        get
        {
            const string Percent = "userSpaceOnUse\" x=\"0\" y=\"0\" width=\"100%\" height=\"20\"";
            var data = new TheoryData<string, string, string, string>
            {
                {
                    "a clip clipped by one in the units of the box",
                    "<clipPath id=\"b\" clipPathUnits=\"objectBoundingBox\"><rect width=\"1\" height=\"1\"/></clipPath><clipPath id=\"a\" clip-path=\"url(#b)\"><rect width=\"20\" height=\"20\"/></clipPath>",
                    "<rect width=\"5\" height=\"9\" clip-path=\"url(#a)\"/>",
                    "<rect x=\"10\" width=\"5\" height=\"9\" clip-path=\"url(#a)\"/>"
                },
                {
                    "a mask masked by one in the units of the box",
                    $"<mask id=\"b\"><rect width=\"20\" height=\"20\" fill=\"white\"/></mask><mask id=\"a\" maskUnits=\"{Percent} mask=\"url(#b)\"><rect width=\"20\" height=\"20\" fill=\"white\"/></mask>",
                    "<rect width=\"5\" height=\"9\" mask=\"url(#a)\"/>",
                    "<rect x=\"10\" width=\"5\" height=\"9\" mask=\"url(#a)\"/>"
                },
                {
                    "a mask with the colour of the use",
                    $"<mask id=\"a\" maskUnits=\"{Percent}><rect width=\"20\" height=\"20\" fill=\"context-fill\"/></mask><defs><rect id=\"b\" width=\"5\" height=\"9\" fill=\"red\" mask=\"url(#a)\"/></defs>",
                    "<use href=\"#b\" fill=\"black\"/>",
                    "<use href=\"#b\" x=\"10\" fill=\"white\"/>"
                },
            };
            (string What, string Shared, string Use)[] viewed =
            [
                (
                    "a gradient",
                    "<linearGradient id=\"a\" gradientUnits=\"userSpaceOnUse\" x2=\"100%\"><stop stop-color=\"red\"/><stop offset=\"1\" stop-color=\"blue\"/></linearGradient>",
                    "fill"
                ),
                (
                    "a pattern",
                    $"<pattern id=\"a\" patternUnits=\"{Percent}><rect width=\"50%\" height=\"20\" fill=\"red\"/></pattern>",
                    "fill"
                ),
                ("a clip", "<clipPath id=\"a\"><rect width=\"50%\" height=\"20\"/></clipPath>", "clip-path"),
                (
                    "a mask",
                    $"<mask id=\"a\" maskUnits=\"{Percent}><rect width=\"50%\" height=\"20\" fill=\"white\"/></mask>",
                    "mask"
                ),
                (
                    "a filter",
                    "<filter id=\"a\" filterUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"50%\" height=\"20\"><feFlood flood-color=\"red\"/></filter>",
                    "filter"
                ),
                (
                    "a gradient in a pattern",
                    "<linearGradient id=\"b\" gradientUnits=\"userSpaceOnUse\" x2=\"100%\"><stop stop-color=\"red\"/><stop offset=\"1\" stop-color=\"blue\"/></linearGradient>"
                        + "<pattern id=\"a\" patternUnits=\"userSpaceOnUse\" width=\"20\" height=\"20\"><rect width=\"20\" height=\"20\" fill=\"url(#b)\"/></pattern>",
                    "fill"
                ),
            ];
            foreach ((string what, string shared, string use) in viewed)
            {
                data.Add(
                    what + " in per cent of the view",
                    shared,
                    $"<svg width=\"4\" height=\"20\"><rect width=\"4\" height=\"20\" {use}=\"url(#a)\"/></svg>",
                    $"<svg x=\"10\" width=\"10\" height=\"20\"><rect width=\"10\" height=\"20\" {use}=\"url(#a)\"/></svg>"
                );
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Shared))]
    public void What_two_elements_name_is_measured_for_each(string what, string shared, string first, string second)
    {
        using PixelBuffer both = Draw(shared + first + second);
        using PixelBuffer alone = Draw(shared + second);

        string[] expected = [.. Enumerable.Range(10, 10).Select(x => alone.At(x, 5))];
        Assert.True(expected[0] != Clear, what);
        Assert.Equal(expected, Enumerable.Range(10, 10).Select(x => both.At(x, 5)));
    }

    [Theory]
    [InlineData("<feGaussianBlur stdDeviation=\"1\"/>")]
    [InlineData("<feGaussianBlur stdDeviation=\"9\"/>")]
    [InlineData("<feMorphology radius=\"1\"/>")]
    [InlineData("<feConvolveMatrix kernelMatrix=\"1 1 1 1 1 1 1 1 1\"/>")]
    [InlineData("<feTile/>")]
    [InlineData("<feTurbulence baseFrequency=\"1\"/>")]
    [InlineData("<feDiffuseLighting><feDistantLight/></feDiffuseLighting>")]
    public void A_filter_out_of_sight_draws_nothing(string step)
    {
        using PixelBuffer drawn = Draw(
            $"<filter id=\"a\">{step}</filter><rect x=\"900\" width=\"9\" height=\"9\" filter=\"url(#a)\"/>"
                + "<svg x=\"900\" width=\"5\" height=\"5\"><rect width=\"9\" height=\"9\" filter=\"url(#a)\"/></svg>"
        );

        Assert.Equal(Clear, drawn.At(10, 10));
    }

    [Theory]
    [InlineData("<rect width=\"20\" height=\"20\"/><rect width=\"20\" height=\"20\"/><rect width=\"20\" height=\"20\"/>")]
    [InlineData("<filter id=\"a\"><feFlood/></filter><rect width=\"20\" height=\"20\" filter=\"url(#a)\"/>")]
    [InlineData("<g opacity=\"0.5\"><rect width=\"20\" height=\"20\"/><path d=\"M0 0h9v9\"/></g>")]
    public void A_drawing_past_a_limit_is_refused(string content)
    {
        var rasterizer = new SvgRasterizer(
            new SvgOptions
            {
                Fonts = new FontCollectionBuilder().Build(),
                Limits = new SvgLimits
                {
                    MaxElements = 3,
                    MaxFilterPixels = 100,
                    MaxWork = 500,
                },
            }
        );

        Assert.Throws<ImageLimitExceededException>(() => SvgPictures.Draw(Open + content + "</svg>", rasterizer: rasterizer));
    }

    [Fact]
    public void A_cancelled_drawing_stops()
    {
        byte[] document = Encoding.UTF8.GetBytes(Open + "<rect width=\"20\" height=\"20\"/></svg>");
        SvgDocumentInfo info = SvgDocument.Read(document, TestContext.Current.CancellationToken);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            NoFonts.Rasterize(document, info, SvgRasterRequest.Whole(info, 20), new CancellationToken(canceled: true))
        );
    }

    [Fact]
    public void A_text_without_a_font_draws_nothing()
    {
        using PixelBuffer drawn = Draw("<text y=\"15\">Text</text>");

        Assert.All(Enumerable.Range(0, 20), x => Assert.Equal(Clear, drawn.At(x, 10)));
    }

    [Fact]
    public void The_reader_s_language_chooses_in_a_switch()
    {
        const string Content =
            "<switch><rect systemLanguage=\"de\" width=\"20\" height=\"20\" fill=\"red\"/><rect width=\"20\" height=\"20\" fill=\"blue\"/></switch>";
        var german = new SvgRasterizer(new SvgOptions { Fonts = new FontCollectionBuilder().Build(), Languages = ["de"] });

        using PixelBuffer usual = Draw(Content);
        using PixelBuffer drawn = SvgPictures.Draw(Open + Content + "</svg>", rasterizer: german);

        Assert.Equal(("0000ffff", Red), (usual.At(10, 10), drawn.At(10, 10)));
    }

    [Fact]
    public void One_rasterizer_draws_on_many_threads()
    {
        using PixelBuffer once = Draw("<circle cx=\"10\" cy=\"10\" r=\"8\" fill=\"red\"/>");
        string[] pictures = new string[64];

        Parallel.For(
            0,
            pictures.Length,
            i =>
            {
                using PixelBuffer drawn = Draw("<circle cx=\"10\" cy=\"10\" r=\"8\" fill=\"red\"/>");
                pictures[i] = Convert.ToHexString(drawn.GetRow(0, 3));
            }
        );

        Assert.All(pictures, picture => Assert.Equal(Convert.ToHexString(once.GetRow(0, 3)), picture));
    }

    private static PixelBuffer Draw(string content) => SvgPictures.Draw(Open + content + "</svg>", rasterizer: NoFonts);

    private static string Nest(string content, bool isPacked)
    {
        byte[] document = Encoding.UTF8.GetBytes(Open + content + "</svg>");
        if (isPacked)
        {
            var packed = new MemoryStream();
            using (var stream = new GZipStream(packed, CompressionLevel.Fastest))
                stream.Write(document);
            document = packed.ToArray();
        }

        return $"<image width=\"20\" height=\"20\" xlink:href=\"data:image/svg+xml;base64,{Convert.ToBase64String(document)}\"/>";
    }

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    // Every filter draws the next twice, and all of them are kept, since none depends on what it is used on.
    private static string FilterChain(int length) =>
        string.Concat(
            Enumerable
                .Range(0, length)
                .Select(i =>
                    $"<filter id=\"f{i}\" filterUnits=\"userSpaceOnUse\" width=\"20\" height=\"20\"><feImage href=\"#g{i + 1}\"/></filter>"
                    + $"<g id=\"g{i}\"><rect width=\"9\" height=\"9\" filter=\"url(#f{i})\"/><rect width=\"9\" height=\"9\" filter=\"url(#f{i})\"/></g>"
                )
        );
}
