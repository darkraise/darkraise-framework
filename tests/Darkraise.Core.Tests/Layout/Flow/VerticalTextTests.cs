using System.Text;
using Darkraise.Layout;
using Darkraise.Layout.Text;

namespace Darkraise.Tests.Layout.Flow;

/// <summary>Text on vertical lines: which letters stand upright, in which order, and on which baseline.</summary>
[Trait("Category", "Webview")]
public sealed class VerticalTextTests
{
    // As in VerticalBoxTests.
    private const float Tolerance = 0.12f;

    [Theory]
    [InlineData("normal-lines")]
    [InlineData("text-baselines")]
    [InlineData("text-breaks")]
    [InlineData("justify-ideographs")]
    [InlineData("ruby")]
    [InlineData("ruby-lr")]
    [InlineData("text-order")]
    [InlineData("text-orientation")]
    public void Page_matches_Chrome(string page)
    {
        List<string> differences = WebUnitLayout.Compare($"units/vertical/{page}", "light-1280", Tolerance);

        Assert.True(differences.Count == 0, WebUnitLayout.Report(differences));
    }

    private static List<LineFragment> FragmentsOf(string html)
    {
        LayoutBox box = WebUnitLayout.Load($"<body style='writing-mode: vertical-rl'>{html}").Layout.Root!;
        while (box.Lines is null)
            box = box.Children[^1];
        return [.. box.Lines.SelectMany(line => line.Fragments)];
    }

    // UAX #50, and the quotation marks as Chrome 150 has them.
    [Theory]
    [InlineData("\u6F22\u3042\u30FC\u3001\u3002\u300C\uFF08\uFF11\u00A9\u201C\u2019\u2460", true)]
    [InlineData("a1(.\u2026\u2014\u2010\u05D0\u0627\uFF71\uFF0D", false)]
    public void Characters_stand_upright_or_are_turned(string text, bool isUpright)
    {
        LineFragment fragment = Assert.Single(FragmentsOf(text).Select(f => f with { Level = 0 }).DistinctBy(f => f.IsUpright));

        Assert.Equal(isUpright, fragment.IsUpright);
    }

    [Fact]
    public void What_shows_nothing_and_a_mark_stay_with_the_letter_before()
    {
        List<LineFragment> fragments = FragmentsOf("\u6F22\u00AD\u6F22\u0301\u200B\u6F22a\u0301\u200Bb");

        Assert.Equal([(0, 6, true), (6, 10, false)], fragments.Select(f => (f.Start, f.End, f.IsUpright)));
    }

    // Letters that stand upright are drawn downwards only, so that where the text goes up each is a fragment.
    [Fact]
    public void Upright_letters_that_go_up_are_fragments_of_their_own()
    {
        List<LineFragment> fragments = FragmentsOf("<bdo dir=rtl>\u6F22\u5B57ab</bdo>");

        Assert.Equal([(0, 1), (1, 2), (2, 4)], fragments.Select(f => (f.Start, f.End)));
        Assert.Equal([true, true, false], fragments.Select(f => f.IsUpright));
        Assert.True(fragments[0].Rect.Y > fragments[1].Rect.Y && fragments[1].Rect.Y > fragments[2].Rect.Y);
    }

    [Theory]
    [InlineData("mixed", false)]
    [InlineData("upright", true)]
    public void A_hyphen_is_turned_unless_everything_is_upright(string orientation, bool isUpright)
    {
        LineFragment hyphen = FragmentsOf($"<p style='height: 70px; text-orientation: {orientation}'>\u6F22ab\u00ADcdef</p>")
            .Single(f => f.Kind == LineFragmentKind.Hyphen);

        Assert.Equal(isUpright, hyphen.IsUpright);
    }

    // However often a text changes between upright and turned letters, it is measured in a bounded number of calls, and each letter
    // has the advance that it has alone.
    [Fact]
    public void Many_short_runs_are_measured_in_few_calls()
    {
        string text = string.Concat(Enumerable.Repeat("\u6F22a", 20_000));
        var measurer = new CountingMeasurer();

        LayoutBox paragraph = WebUnitLayout
            .Load($"<body style='writing-mode: vertical-rl; font-size: 23.4px'>{text}", measurer: measurer)
            .Layout.Root!.Children[^1];

        Assert.InRange(measurer.Runs, 1, 100);
        float[] advances = paragraph.Inline!.Advance;
        Assert.Equal(24, advances[0]);
        Assert.Equal(23.4f, advances[1], 0.01f);
        Assert.Equal(advances[0], advances[39_998]);
        Assert.Equal(advances[1], advances[39_999], 0.01f);
        Assert.Equal(40_000, paragraph.Lines!.Sum(line => line.Fragments.Sum(f => f.End - f.Start)));
    }

    // A line whose letters would take more memory than a pass may have is laid out in one piece.
    [Fact]
    public void A_line_of_too_many_short_runs_is_not_cut()
    {
        string text = string.Concat(Enumerable.Repeat("\u6F22a", 500_000));

        DocumentLayout layout = WebUnitLayout.Load($"<body style='writing-mode: vertical-rl; white-space: pre'>{text}").Layout;

        Assert.True(layout.Context!.Budget.AreLinesCut);
        Assert.Single(layout.Root!.Children[^1].Lines![0].Fragments);
    }

    [Theory]
    [InlineData("font-size: 1e9px")]
    [InlineData("letter-spacing: 1e30px")]
    [InlineData("line-height: 1e30px; vertical-align: -1e30px")]
    [InlineData("font-size: calc(1px / 0)")]
    [InlineData("font-size: 0; line-height: 0")]
    public void Upright_letters_without_measure_have_finite_places(string style)
    {
        foreach (LineFragment fragment in FragmentsOf($"<span style='{style}'>\u6F22a\u6F22</span>a"))
            Assert.All(
                [fragment.Rect.X, fragment.Rect.Y, fragment.Rect.Width, fragment.Rect.Height],
                value => Assert.True(float.IsFinite(value))
            );
    }

    private sealed class CountingMeasurer : ITextMeasurer
    {
        private readonly FontFileTextMeasurer _inner = WebUnitLayout.Measurer();

        internal int Runs { get; private set; }

        bool ITextMeasurer.ShapesVertically => true;

        public FontHandle ResolveFont(FontQuery query) => _inner.ResolveFont(query);

        public FontLineMetrics GetMetrics(FontHandle font) => _inner.GetMetrics(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
            MeasureRun(font, text, null, caretOffsets, out metrics);

        public void MeasureRun(
            FontHandle font,
            ReadOnlySpan<char> text,
            TextRunContext? context,
            Span<float> caretOffsets,
            out FontLineMetrics metrics
        )
        {
            Runs++;
            _inner.MeasureRun(font, text, context, caretOffsets, out metrics);
        }
    }
}
