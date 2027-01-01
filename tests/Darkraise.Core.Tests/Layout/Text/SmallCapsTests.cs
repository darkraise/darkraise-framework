using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Text.Html.Core;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Layout.Text;

[Trait("Category", "Webview")]
public sealed class SmallCapsTests
{
    [Theory]
    [InlineData("<b style='font-variant:small-caps'>Aa a1.</b>", "0 0 800 16, 0 0 86 16")]
    [InlineData("<b style='font-variant-caps:all-small-caps'>Aa a1.</b>", "0 0 800 16, 0 0 66 16")]
    [InlineData("<b style='font:small-caps 15px serif'>Aaaa</b>", "0 0 800 16, 0 1 48 15")]
    [InlineData("<b style='font:small-caps 17px serif'>Aaaa</b>", "0 0 800 17, 0 0 53.02 17")]
    [InlineData("<b style='font-variant:small-caps'>aßb</b>", "0 0 800 16, 0 0 44 16")]
    [InlineData("<b style='font-variant:small-caps;letter-spacing:2px'>Aß\u00e9 b</b>", "0 0 800 16, 0 0 86 16")]
    [InlineData("<div style='font-variant:small-caps;width:60px'>Aa bb Cc</div>", "0 0 800 48, 0 0 60 48")]
    [InlineData("<div style='font-variant:small-caps;width:min-content'>Aaa bb</div>", "0 0 800 32, 0 0 38 32")]
    [InlineData("<b style='font-variant:small-caps;text-transform:lowercase'>ABC</b>", "0 0 800 16, 0 0 33 16")]
    [InlineData(
        "<b style='font-variant:small-caps'><i style='font-variant:normal'>aa</i>aa</b>",
        "0 0 800 16, 0 0 54.02 16, 0 0 32.02 16"
    )]
    [InlineData(
        "<ul style='font-variant:small-caps;margin:0;list-style:inside lower-alpha'><li><b>a</b></ul>",
        "0 0 800 16, 0 0 800 16, 40 0 760 16, 83 0 11 16"
    )]
    public void Small_capitals_are_as_wide_as_in_Chrome(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData("small-caps", "Aßb 1", "A 16 0, SSB 11 112, _1 16 34")]
    [InlineData("all-small-caps", "Ab 1", "AB_1 11 0123")]
    [InlineData("small-caps", "AB", "AB 16 01")]
    [InlineData("small-caps", "e\u0301E", "E\u0301 11 01, E 16 2")]
    [InlineData("titling-caps", "Ab", "Ab 16 01")]
    public void The_capitals_are_painted_in_a_smaller_font(string caps, string text, string expected)
    {
        FontFileTextMeasurer measurer = WebUnitLayout.Measurer();
        (_, DocumentLayout layout) = WebUnitLayout.Load(
            $"<!doctype html><body style='margin:0'><b style='font-variant-caps:{caps}'>{text}</b>",
            measurer: measurer
        );
        TextRunItem[] runs = [.. layout.Paint().Items.OfType<TextRunItem>()];
        Assert.Equal(
            expected,
            string.Join(
                ", ",
                runs.Select(run =>
                {
                    FontLineMetrics metrics = measurer.GetMetrics(run.Font);
                    return $"{run.Text.Replace(' ', '_')} {(int)MathF.Round(metrics.Ascent + metrics.Descent)} "
                        + string.Concat(run.Offsets!);
                })
            )
        );
        float x = 0;
        foreach (TextRunItem run in runs)
        {
            Assert.Equal(x, run.X, 0.01f);
            Assert.Equal(runs[0].Baseline, run.Baseline);
            Assert.Equal(run.Text.Length, run.Advances.Count);
            x += run.Width;
        }
    }

    [Fact]
    public void The_text_selected_and_found_keeps_its_letters()
    {
        (WebPage page, _) = Open("<style>body { margin: 0 }</style><p style='margin:0;font-variant:small-caps'>Aa bb</p>");
        using (page)
        {
            Drag(page, (17, 8), (55, 8));
            Assert.Equal("a b", page.SelectedText);
            Assert.Equal(1, page.Find("bb", matchCase: true).Count);
            Assert.Equal(0, page.Find("BB", matchCase: true).Count);
        }
    }

    [Fact]
    public void A_line_runs_unbroken_under_small_capitals()
    {
        (_, DocumentLayout layout) = WebUnitLayout.Load(
            "<!doctype html><b style='font-variant:small-caps;text-decoration:underline'>Ab</b>"
        );
        Assert.Equal(27, Assert.Single(layout.Paint().Items.OfType<DecorationItem>()).Bounds.Width, 0.05f);
    }

    // A list of fonts may name thousands: it is looked through for a style, not for each of its texts.
    [Fact]
    public void The_smaller_font_is_looked_up_once_for_a_style()
    {
        string texts = string.Concat(Enumerable.Repeat("<i></i>a", 300));
        var measurer = new CountingMeasurer(WebUnitLayout.Measurer());
        WebUnitLayout
            .LoadDocument(HtmlDocument.Parse($"<b style='font-variant:small-caps'>{texts}</b>"), measurer: measurer)
            .Paint();
        Assert.InRange(measurer.Resolved, 2, 20);
    }

    [Fact]
    public void Each_size_is_measured_from_right_to_left_as_it_is_painted()
    {
        var measurer = new CountingMeasurer(WebUnitLayout.Measurer());
        WebUnitLayout.LoadDocument(
            HtmlDocument.Parse("<bdo dir=rtl style='font-variant:small-caps'>Ab(</bdo>"),
            measurer: measurer
        );

        Assert.Equal(["A", "B", "("], measurer.FromRight);
    }

    private sealed class CountingMeasurer(ITextMeasurer inner) : ITextMeasurer
    {
        public int Resolved { get; private set; }

        public List<string> FromRight { get; } = [];

        public FontHandle ResolveFont(FontQuery query)
        {
            Resolved++;
            return inner.ResolveFont(query);
        }

        public FontLineMetrics GetMetrics(FontHandle font) => inner.GetMetrics(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
            inner.MeasureRun(font, text, caretOffsets, out metrics);

        public void MeasureRun(
            FontHandle font,
            ReadOnlySpan<char> text,
            TextRunContext? context,
            Span<float> caretOffsets,
            out FontLineMetrics metrics
        )
        {
            if (context is { IsRightToLeft: true })
                FromRight.Add(text.ToString());
            inner.MeasureRun(font, text, context, caretOffsets, out metrics);
        }
    }
}
