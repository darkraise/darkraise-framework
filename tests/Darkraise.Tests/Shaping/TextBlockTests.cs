using Darkraise.Imaging;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// Line layout (shaping plan D9 and D11) over synthetic fonts at size 10, so a font unit is 0.01 line units: letters are
/// 5 units wide, spaces 2.5 and Hebrew letters 6, the ascent 8 and the descent 2.
/// </summary>
public sealed class TextBlockTests
{
    private static readonly (int, int, int)[] Ranges = [(0x20, 0x20, 250), (0x61, 0x7A, 500), (0x5D0, 0x5EA, 600)];
    private static readonly ShapingFont Font = LineFonts.Create(Ranges);

    [Fact]
    public void Lines_break_at_the_last_opportunity_that_fits()
    {
        IReadOnlyList<TextLine> lines = Block("aaaa bbbb cccc").BreakLines(45);

        Assert.Equal([(0, 10, 42.5f), (10, 4, 20f)], lines.Select(line => (line.Start, line.Length, line.Width)));
        Assert.All(lines, line => Assert.False(line.EndsInEmergencyBreak));
        Assert.All(lines, line => Assert.Equal((8f, 2f), (line.Ascent, line.Descent)));
        AssertShapedAlone(Block("aaaa bbbb cccc"), lines);
    }

    [Fact]
    public void Trailing_white_space_does_not_count_against_the_width()
    {
        IReadOnlyList<TextLine> lines = Block("aa    bb").BreakLines(10);

        Assert.Equal([(0, 6, 10f), (6, 2, 10f)], lines.Select(line => (line.Start, line.Length, line.Width)));
        Assert.Equal(4, lines[0].Runs.Sum(run => run.Run.Glyphs.Length) - 2);
    }

    [Fact]
    public void A_line_cut_at_an_unsafe_glyph_is_reshaped()
    {
        // The space kerns with b, so the break before b is unsafe: shaped alone, b keeps its whole advance.
        ShapingFont kerned = LineFonts.Create(Ranges, null, ("kern", LineFonts.Kern((1, 3, -100), (2, 2, -40))));
        TextBlock block = Block("aa ba bb ab", kerned);

        IReadOnlyList<TextLine> lines = block.BreakLines(10);

        Assert.Equal(["aa ", "ba ", "bb ", "ab"], lines.Select(line => block.Text.Substring(line.Start, line.Length)));
        ShapedGlyph b = lines[1].Runs[0].Run.Glyphs.Span[0];
        Assert.Equal((500f, 0f), (b.XAdvance, b.XOffset));
        AssertShapedAlone(block, lines);
    }

    // Kerning makes a line wider once reshaped than its items' advances said: one that still does not fit at its first
    // opportunity is cut between clusters (BreakClusters) or kept and flagged (Overflow).
    [Fact]
    public void A_line_wider_than_asked_is_an_emergency_break()
    {
        ShapingFont kerned = LineFonts.Create(Ranges, null, ("kern", LineFonts.Kern((1, 3, -100), (2, 2, -40), (3, 1, 30))));
        TextBlock block = Block("aa ba bb ab a b ba", kerned);
        for (float width = 0; width <= 80; width += 2.5f)
        {
            foreach (LineOverflow overflow in Enum.GetValues<LineOverflow>())
            {
                foreach (TextLine line in block.BreakLines(width, overflow))
                {
                    if (line.Width <= width + 1e-3)
                    {
                        continue;
                    }

                    Assert.True(line.EndsInEmergencyBreak, $"{overflow} at {width}: a line of width {line.Width} is not flagged");
                    if (overflow == LineOverflow.BreakClusters)
                    {
                        string content = block.Text.Substring(line.Start, line.Length).TrimEnd();
                        int clusters = 0;
                        foreach (TextRange _ in Graphemes.Enumerate(content, CancellationToken.None))
                        {
                            clusters++;
                        }

                        Assert.Equal(1, clusters);
                    }
                }
            }
        }

        TextLine bb = block
            .BreakLines(10)
            .Single(line => block.Text.Substring(line.Start, line.Length).StartsWith("bb", StringComparison.Ordinal));
        Assert.True(bb.Width <= 10 + 1e-3 || bb.EndsInEmergencyBreak);
    }

    // A block caches each glyph's metrics across its items, so it costs no more metric work than one Shape over its text.
    [Fact]
    public void A_block_reads_each_glyph_s_metrics_once()
    {
        ShapingFont font = LineFonts.Create(Ranges, new ShapingLimits { MaxMetricWork = 1_000 });
        string text = string.Concat(Enumerable.Repeat("ab\n", 600));

        Assert.Equal(1_800, TextShaper.Shape(font, text, 0, text.Length, ShapingOptions.Default).Glyphs.Length);
        Assert.Equal(text.Length, Block(text, font).BreakLines(1_000).Sum(line => line.Length));
    }

    [Fact]
    public void Lines_equal_what_shaping_each_line_alone_gives()
    {
        ShapingFont kerned = LineFonts.Create(Ranges, null, ("kern", LineFonts.Kern((1, 3, -100), (2, 2, -40), (3, 1, 30))));
        string[] texts = ["aa ba bb ab a b ba", "\u05D0\u05D1 \u05D2\u05D3 abc \u05D4 ab", "a\u2028bb ba\u2029\u05D0 b a"];
        foreach (string text in texts)
        {
            foreach (BidiDirection direction in Enum.GetValues<BidiDirection>())
            {
                TextBlock block = Block(text, kerned, direction);
                for (float width = 0; width <= 80; width += 2.5f)
                {
                    foreach (LineOverflow overflow in Enum.GetValues<LineOverflow>())
                    {
                        IReadOnlyList<TextLine> lines = block.BreakLines(width, overflow);
                        Assert.Equal(text.Length, lines.Sum(line => line.Length));
                        AssertShapedAlone(block, lines);
                    }
                }
            }
        }
    }

    [Fact]
    public void A_paragraph_separator_starts_a_paragraph_with_its_own_level()
    {
        TextBlock block = Block("abc\u2029\u05D0\u05D1 abc", Font, BidiDirection.Auto);

        IReadOnlyList<TextLine> lines = block.BreakLines(1_000);

        Assert.Equal([(0, 4), (4, 6)], lines.Select(line => (line.Start, line.Length)));
        LineRun only = Assert.Single(lines[0].Runs);
        Assert.Equal((0, 3, (byte)0), (only.Run.Start, only.Run.Length, only.Level));

        // The right-to-left paragraph's Latin word is at level 2, left of the Hebrew word and the space after it.
        Assert.Equal(
            [(7, 3, (byte)2, 0f), (4, 3, (byte)1, 15f)],
            lines[1].Runs.Select(run => (run.Run.Start, run.Run.Length, run.Level, run.X))
        );
        Assert.Equal(29.5f, lines[1].Width);
    }

    [Fact]
    public void A_line_separator_ends_a_line_inside_a_paragraph()
    {
        IReadOnlyList<TextLine> lines = Block("ab\u2028cd").BreakLines(1_000);

        Assert.Equal([(0, 3), (3, 2)], lines.Select(line => (line.Start, line.Length)));
        Assert.Equal(2, Assert.Single(lines[0].Runs).Run.Length);
    }

    [Fact]
    public void Too_long_a_word_is_cut_between_clusters()
    {
        IReadOnlyList<TextLine> lines = Block("abcdefgh").BreakLines(12);

        Assert.Equal([(0, 2), (2, 2), (4, 2), (6, 2)], lines.Select(line => (line.Start, line.Length)));
        Assert.Equal([true, true, true, false], lines.Select(line => line.EndsInEmergencyBreak));
    }

    [Fact]
    public void Every_line_holds_at_least_one_cluster()
    {
        IReadOnlyList<TextLine> lines = Block("ae\u0301b").BreakLines(0);

        Assert.Equal([(0, 1), (1, 2), (3, 1)], lines.Select(line => (line.Start, line.Length)));
    }

    [Fact]
    public void Overflow_keeps_a_long_word_whole_on_a_wider_line()
    {
        IReadOnlyList<TextLine> lines = Block("abcdefgh ij").BreakLines(12, LineOverflow.Overflow);

        Assert.Equal(
            [(0, 9, 40f, true), (9, 2, 10f, false)],
            lines.Select(line => (line.Start, line.Length, line.Width, line.EndsInEmergencyBreak))
        );
    }

    [Fact]
    public void Style_runs_set_size_and_split_the_runs()
    {
        var fonts = new FontFallback([Font]);
        TextBlock block = TextBlock.Create(
            "aabb",
            [new TextStyleRun(0, 2, fonts, 10, [], null), new TextStyleRun(2, 2, fonts, 20, [], null)],
            BidiDirection.LeftToRight
        );

        TextLine line = Assert.Single(block.BreakLines(1_000));

        Assert.Equal(
            [(0, 10f, 0f, 10f), (2, 20f, 10f, 20f)],
            line.Runs.Select(run => (run.Run.Start, run.Size, run.X, run.Width))
        );
        Assert.Equal((30f, 16f, 4f), (line.Width, line.Ascent, line.Descent));
    }

    [Fact]
    public void The_block_shares_one_glyph_budget_across_its_items()
    {
        // Each paragraph starts with a mark, so shaping it inserts a dotted circle: three glyphs for two characters.
        // Alone, each paragraph is far below the floor of 65,536 glyphs; together they pass the block's cap.
        ShapingFont font = LineFonts.Create([(0x301, 0x301, 0), (0x25CC, 0x25CC, 500)], new ShapingLimits { MaxGlyphFactor = 1 });
        string text = string.Concat(Enumerable.Repeat("\u0301\n", 35_000));

        Assert.Equal(
            3,
            TextShaper.Shape(font, "\u0301\n", 0, 2, new ShapingOptions { Flags = ShapingFlags.BeginningOfText }).Glyphs.Length
        );
        Assert.Throws<ImageLimitExceededException>(() => Block(text, font));
        Assert.Equal(17_500, Block(text[..35_000], font).BreakLines(1_000).Count);
    }

    [Fact]
    public void A_canceled_token_stops_both_calls()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        TextBlock block = Block("aa bb");

        Assert.ThrowsAny<OperationCanceledException>(() =>
            TextBlock.Create(
                "aa",
                [new TextStyleRun(0, 2, new FontFallback([Font]), 10, [], null)],
                BidiDirection.Auto,
                source.Token
            )
        );
        Assert.ThrowsAny<OperationCanceledException>(() => block.BreakLines(10, LineOverflow.BreakClusters, source.Token));
    }

    [Fact]
    public void Arguments_are_checked_before_any_font_is_read()
    {
        var fonts = new FontFallback([Font]);

        Assert.Throws<ArgumentException>(() =>
            TextBlock.Create("abc", [new TextStyleRun(0, 2, fonts, 10, [], null)], BidiDirection.Auto)
        );
        Assert.Throws<ArgumentException>(() =>
            TextBlock.Create(
                "abc",
                [new TextStyleRun(0, 2, fonts, 10, [], null), new TextStyleRun(1, 2, fonts, 10, [], null)],
                BidiDirection.Auto
            )
        );
        Assert.Throws<ArgumentException>(() =>
            TextBlock.Create("a", [new TextStyleRun(0, 1, fonts, 0, [], null)], BidiDirection.Auto)
        );
        Assert.Throws<ArgumentException>(() =>
            TextBlock.Create("a", [new TextStyleRun(0, 1, fonts, float.NaN, [], null)], BidiDirection.Auto)
        );
        Assert.Throws<ArgumentException>(() =>
            TextBlock.Create("a", [new TextStyleRun(0, 1, fonts, 10, [default], null)], BidiDirection.Auto)
        );
        Assert.Throws<ArgumentException>(() =>
            TextBlock.Create("a", [new TextStyleRun(0, 1, fonts, 10, [], new string('x', 65))], BidiDirection.Auto)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TextBlock.Create("a", [new TextStyleRun(0, 1, fonts, 10, [], null)], (BidiDirection)7)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => Block("a").BreakLines(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => Block("a").BreakLines(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Block("a").BreakLines(1, (LineOverflow)5));
        Assert.Empty(TextBlock.Create("", [], BidiDirection.Auto).BreakLines(10));
    }

    // No break follows an opening bracket and its spaces, so at width 0 each space is a cluster tried against the line: the
    // trailing white space is found in constant time, where a scan back over it made the call quadratic.
    [Fact]
    public void A_bracket_and_a_long_run_of_spaces_break_in_linear_time()
    {
        string text = "(" + new string(' ', 100_000) + "abc";

        IReadOnlyList<TextLine> lines = Block(text).BreakLines(0);

        Assert.Equal([1, 100_000, 1, 1, 1], lines.Select(line => line.Length));
    }

    private static TextBlock Block(string text, ShapingFont? font = null, BidiDirection direction = BidiDirection.LeftToRight) =>
        TextBlock.Create(text, [new TextStyleRun(0, text.Length, new FontFallback([font ?? Font]), 10, [], null)], direction);

    // Each run equals its text shaped alone, as the block shapes an item: its paragraph as context, and beginning or
    // end of text where it starts or ends its paragraph.
    private static void AssertShapedAlone(TextBlock block, IReadOnlyList<TextLine> lines)
    {
        string text = block.Text;
        var paragraphs = new List<TextRange>();
        foreach (TextRange paragraph in BidiParagraph.Split(text))
        {
            paragraphs.Add(paragraph);
        }

        foreach (TextLine line in lines)
        {
            TextRange paragraph = paragraphs.Single(range => range.Start <= line.Start && line.Start < range.End);
            Assert.True(line.Start + line.Length <= paragraph.End);
            string own = text.Substring(paragraph.Start, paragraph.Length);
            foreach (LineRun run in line.Runs)
            {
                GlyphRun glyphs = run.Run;
                ShapingFlags flags =
                    (glyphs.Start == paragraph.Start ? ShapingFlags.BeginningOfText : 0)
                    | (glyphs.Start + glyphs.Length == paragraph.End ? ShapingFlags.EndOfText : 0);
                GlyphRun alone = TextShaper.Shape(
                    glyphs.Font,
                    own,
                    glyphs.Start - paragraph.Start,
                    glyphs.Length,
                    new ShapingOptions
                    {
                        Direction = glyphs.Direction,
                        Script = glyphs.Script,
                        Flags = flags,
                    }
                );
                ShapedGlyph[] expected =
                [
                    .. alone
                        .Glyphs.ToArray()
                        .Select(glyph => glyph with { Cluster = glyph.Cluster + paragraph.Start, Flags = 0 }),
                ];
                ShapedGlyph[] actual = [.. glyphs.Glyphs.ToArray().Select(glyph => glyph with { Flags = 0 })];
                Assert.Equal(expected, actual);
            }
        }
    }
}
