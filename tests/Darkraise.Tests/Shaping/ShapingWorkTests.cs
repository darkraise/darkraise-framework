using Darkraise.Imaging;
using Darkraise.Text.Shaping;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Shaping.LayoutTables;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// Work HarfBuzz leaves uncharged and plain text or a small table can make quadratic, each charged to the call's
/// operation cap (shaping plan D11): without the charge each flood here finishes, slowly and deaf to its token; with
/// it the call fails with <see cref="ImageLimitExceededException"/>.
/// </summary>
public sealed class ShapingWorkTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Hebrew is shaped right to left, so the ignorables before the letter come last and each one deleted merges its
    // cluster back into the letter's, walking the letter and its marks again.
    [Fact]
    public void Deleting_ignorables_after_a_long_cluster_is_charged()
    {
        ShapingFont font = LineFonts.Create((0x5B0, 0x5B0, 0), (0x5D0, 0x5D0, 500));
        var options = new ShapingOptions { Flags = ShapingFlags.RemoveDefaultIgnorables };

        Assert.Throws<ImageLimitExceededException>(() => Shape(font, Text(20_000), options));
        Assert.Equal(101, Shape(font, Text(100), options).Glyphs.Length);

        static string Text(int n) => new string('\u2060', n) + "\u05D0" + new string('\u05B0', n);
    }

    // KA and n pairs of AA and the pre-base I: one syllable, whose sort by position moves each I past every AA before it.
    [Fact]
    public void Sorting_a_long_Indic_syllable_is_charged()
    {
        ShapingFont font = LineFonts.Create((0x915, 0x915, 500), (0x93E, 0x93F, 200));

        Assert.Throws<ImageLimitExceededException>(() => Shape(font, Text(40_000)));
        Assert.Equal(201, Shape(font, Text(100)).Glyphs.Length);

        static string Text(int n) => "\u0915" + string.Concat(Enumerable.Repeat("\u093E\u093F", n));
    }

    // A Balinese consonant and n pre-base vowel signs: each sign moves to the syllable's start. At these cluster levels
    // the moves merge no cluster, so only the moves themselves are charged.
    [Theory]
    [InlineData(ShapingClusterLevel.MonotoneGraphemes)]
    [InlineData(ShapingClusterLevel.MonotoneCharacters)]
    [InlineData(ShapingClusterLevel.Characters)]
    [InlineData(ShapingClusterLevel.Graphemes)]
    public void Moving_USE_pre_base_vowels_is_charged_at_every_cluster_level(ShapingClusterLevel level)
    {
        ShapingFont font = LineFonts.Create((0x1B13, 0x1B13, 500), (0x1B3E, 0x1B3E, 200));
        var options = new ShapingOptions { ClusterLevel = level };

        Assert.Throws<ImageLimitExceededException>(() => Shape(font, Text(40_000), options));
        Assert.Equal(101, Shape(font, Text(100), options).Glyphs.Length);

        static string Text(int n) => "\u1B13" + new string('\u1B3E', n);
    }

    // KO KAI and n pairs of a tone mark and SARA AM: each SARA AM's NIKHAHIT merges the growing cluster before it, at the
    // monotone levels only (at the others nothing merges and NIKHAHIT moves past one mark).
    [Fact]
    public void Decomposing_Thai_SARA_AM_is_charged()
    {
        const ShapingClusterLevel level = ShapingClusterLevel.MonotoneGraphemes;
        ShapingFont font = LineFonts.Create((0xE01, 0xE01, 500), (0xE32, 0xE33, 300), (0xE48, 0xE48, 0), (0xE4D, 0xE4D, 0));
        var options = new ShapingOptions { ClusterLevel = level };

        Assert.Throws<ImageLimitExceededException>(() => Shape(font, Text(40_000), options));
        Assert.Equal(301, Shape(font, Text(100), options).Glyphs.Length);

        static string Text(int n) => "\u0E01" + string.Concat(Enumerable.Repeat("\u0E48\u0E33", n));
    }

    // Without a cap, the same floods stop soon after their token is cancelled.
    [Theory]
    [InlineData("\u0915", "\u093E\u093F", 0x93E, 0x93F, ShapingClusterLevel.MonotoneGraphemes)]
    [InlineData("\u1B13", "\u1B3E", 0x1B3E, 0x1B3E, ShapingClusterLevel.Characters)]
    public void A_cancelled_flood_stops(string first, string repeated, int low, int high, ShapingClusterLevel level)
    {
        var limits = new ShapingLimits { MaxOperationFactor = int.MaxValue };
        ShapingFont font = LineFonts.Create([(first[0], first[0], 500), (low, high, 200)], limits);
        string text = first + string.Concat(Enumerable.Repeat(repeated, 100_000));
        using var source = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        Assert.ThrowsAny<OperationCanceledException>(() =>
            TextShaper.Shape(font, text, 0, text.Length, new ShapingOptions { ClusterLevel = level }, source.Token)
        );
    }

    // A ContextSubst format 1 rule set of `rules` rules, each a then c, tried at every a of a text of a's.
    [Fact]
    public void A_rule_set_tried_at_each_glyph_is_charged()
    {
        string text = new('a', 100);

        Assert.Throws<ImageLimitExceededException>(() => Shape(Font(20_000), text));
        Assert.Equal(100, Shape(Font(1_000), text).Glyphs.Length);

        static ShapingFont Font(int rules)
        {
            int rule = 2 + (2 * rules);
            byte[] subtable =
            [
                .. Words(1, 8 + rule + 6, 1, 8),
                .. Words(rules),
                .. Words([.. Enumerable.Repeat(rule, rules)]),
                .. Words(2, 0, 3),
                .. Coverage(1),
            ];
            return ShapingLimitsTests.Font(ShapingLimitsTests.Gsub([0], new Lookup(5, 0, subtable)));
        }
    }

    private static GlyphRun Shape(ShapingFont font, string text, ShapingOptions? options = null) =>
        TextShaper.Shape(font, text, 0, text.Length, options ?? ShapingOptions.Default, Token);
}
