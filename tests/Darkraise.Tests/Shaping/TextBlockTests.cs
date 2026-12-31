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

    // The a is narrower before the b that it kerns with, so "ca" seems to fit until it is shaped without the b.
    [Fact]
    public void A_piece_of_a_word_that_grows_when_it_is_cut_holds_fewer_clusters()
    {
        TextBlock block = Block("cab cab", LineFonts.Create(Ranges, null, ("kern", LineFonts.Kern((2, 3, -400)))));

        IReadOnlyList<TextLine> lines = block.BreakLines(9);

        Assert.Equal([(0, 1), (1, 3), (4, 1), (5, 2)], lines.Select(line => (line.Start, line.Length)));
        Assert.Equal([true, false, true, false], lines.Select(line => line.EndsInEmergencyBreak));
        Assert.All(lines, line => Assert.InRange(line.Width, 0, 9));
        AssertShapedAlone(block, lines);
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

    // The last feature over a character decides, in every script, direction and piece of a line.
    [Fact]
    public void Features_apply_to_the_characters_of_their_ranges()
    {
        const string text = "aaaa\u05D0\u05D0\u05D0\u05D0aaaa aaaa\u05D0\u05D0\u05D0\u05D0aa";
        ShapingFont font = Alternating();
        var random = new Random(5);
        for (int round = 0; round < 200; round++)
        {
            FontFeature[] features =
            [
                .. Enumerable
                    .Range(0, random.Next(1, 9))
                    .Select(_ =>
                    {
                        int start = random.Next(1, text.Length + 3);
                        int end = random.Next(8) == 0 ? FontFeature.GlobalEnd : random.Next(start, text.Length + 5);
                        return new FontFeature("ss01", (uint)random.Next(2), start, end);
                    }),
            ];
            var style = new TextStyleRun(0, text.Length, new FontFallback([font]), 10, features, null);

            IReadOnlyList<TextLine> lines = TextBlock.Create(text, [style], BidiDirection.LeftToRight).BreakLines(32);

            var changed = new bool[text.Length];
            foreach (ShapedGlyph glyph in lines.SelectMany(line => line.Runs).SelectMany(run => run.Run.Glyphs.ToArray()))
                changed[glyph.Cluster] = glyph.GlyphId is 3 or 29;
            bool[] expected =
            [
                .. text.Select(
                    (c, i) => c != ' ' && features.LastOrDefault(feature => feature.Start <= i && i < feature.End).Value == 1
                ),
            ];
            Assert.Equal(expected, changed);
        }
    }

    // A feature for each ideograph, as vertical text has: among letters each is an item, among digits all are one.
    [Theory]
    [InlineData('a', 150_000)]
    [InlineData('1', 200_000)]
    public void A_feature_for_every_second_character_is_applied_in_linear_time(char other, int pairs)
    {
        string text = string.Concat(Enumerable.Repeat($"\u4E00{other}", pairs));
        // The feature turns the ideograph, which is 10 wide, into the letter.
        byte[] table = LayoutTables.Table([("ss01", [0])], new LayoutTables.Lookup(1, 0, LayoutTables.Single((3, 2))));
        ShapingFont font = LineFonts.Create(
            [(0x31, 0x31, 500), (0x61, 0x61, 500), (0x4E00, 0x4E00, 1000)],
            null,
            ("GSUB", table)
        );
        FontFeature[] features = [.. Enumerable.Range(0, pairs).Select(i => new FontFeature("ss01", 1, 2 * i, (2 * i) + 1))];
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        TextBlock block = TextBlock.Create(
            text,
            [new TextStyleRun(0, text.Length, new FontFallback([font]), 10, features, null)],
            BidiDirection.LeftToRight,
            patience.Token
        );

        Assert.Equal(10f * pairs, Assert.Single(block.BreakLines(float.PositiveInfinity)).Width);
        Assert.False(patience.IsCancellationRequested);
    }

    // The feature ss01 turns a into b and alef into bet.
    private static ShapingFont Alternating() =>
        LineFonts.Create(
            Ranges,
            null,
            ("GSUB", LayoutTables.Table([("ss01", [0])], new LayoutTables.Lookup(1, 0, LayoutTables.Single((2, 3), (28, 29)))))
        );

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
