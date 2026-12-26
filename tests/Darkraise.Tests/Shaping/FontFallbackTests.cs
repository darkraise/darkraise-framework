using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Shaping;

/// <summary>The fallback order of shaping plan D12, over synthetic fonts that map only what each case needs.</summary>
public sealed class FontFallbackTests
{
    private static readonly ShapingFont Latin = LineFonts.Create((0x61, 0x7A, 500));

    [Fact]
    public void A_cluster_takes_the_first_font_that_maps_all_of_it()
    {
        ShapingFont baseOnly = LineFonts.Create((0x65, 0x65, 500));
        ShapingFont both = LineFonts.Create((0x65, 0x65, 500), (0x301, 0x301, 0));

        Assert.Equal(2, new FontFallback([Latin, baseOnly, both]).SelectFont("e\u0301"));
        Assert.Equal(0, new FontFallback([Latin, baseOnly, both]).SelectFont("e"));
    }

    [Fact]
    public void Without_a_font_for_the_whole_cluster_the_first_that_maps_its_base_wins()
    {
        ShapingFont x = LineFonts.Create((0x78, 0x78, 500));
        ShapingFont baseOnly = LineFonts.Create((0x65, 0x65, 500));

        Assert.Equal(1, new FontFallback([x, baseOnly]).SelectFont("e\u0301"));
    }

    [Fact]
    public void A_cluster_no_font_maps_takes_the_first_font()
    {
        ShapingFont x = LineFonts.Create((0x78, 0x78, 500));

        Assert.Equal(0, new FontFallback([x, Latin]).SelectFont("\u4E00"));
    }

    [Fact]
    public void Emoji_modifier_and_zwj_sequences_take_one_font()
    {
        ShapingFont thumbOnly = LineFonts.Create((0x1F44D, 0x1F44D, 1000), (0x1F468, 0x1F468, 1000));
        ShapingFont emoji = LineFonts.Create((0x1F3FB, 0x1F3FF, 1000), (0x1F44D, 0x1F44D, 1000), (0x1F466, 0x1F469, 1000));
        var fallback = new FontFallback([Latin, thumbOnly, emoji]);

        // A medium skin tone modifier, and a family joined by zero width joiners no font maps.
        Assert.Equal(2, fallback.SelectFont("\U0001F44D\U0001F3FD"));
        Assert.Equal(2, fallback.SelectFont("\U0001F468\u200D\U0001F469\u200D\U0001F467"));
        Assert.Equal(1, fallback.SelectFont("\U0001F44D"));
    }

    [Fact]
    public void A_flag_stays_whole_in_one_font()
    {
        ShapingFont oneIndicator = LineFonts.Create((0x1F1EB, 0x1F1EB, 1000));
        ShapingFont indicators = LineFonts.Create((0x1F1E6, 0x1F1FF, 1000));
        string flag = "\U0001F1EB\U0001F1F7";

        Assert.Equal(1, new FontFallback([oneIndicator, indicators]).SelectFont(flag));

        TextBlock block = Block(flag, new FontFallback([oneIndicator, indicators]));
        LineRun run = Assert.Single(Assert.Single(block.BreakLines(1_000)).Runs);
        Assert.Same(indicators, run.Run.Font);
        Assert.Equal(4, run.Run.Length);
    }

    [Fact]
    public void Variation_selectors_choose_between_colour_and_plain_fonts()
    {
        ShapingFont plain = LineFonts.Create((0x2764, 0x2764, 1000));
        ShapingFont colour = LineFonts.Create([(0x2764, 0x2764, 1000)], null, ("CBDT", Long(0x00030000)));

        Assert.Equal(1, new FontFallback([plain, colour]).SelectFont("\u2764\uFE0F"));
        Assert.Equal(1, new FontFallback([colour, plain]).SelectFont("\u2764\uFE0E"));
        Assert.Equal(0, new FontFallback([colour, plain]).SelectFont("\u2764"));
        Assert.Equal(0, new FontFallback([plain, plain]).SelectFont("\u2764\uFE0F"));
    }

    [Fact]
    public void Default_ignorables_never_force_a_switch()
    {
        ShapingFont x = LineFonts.Create((0x78, 0x78, 500));
        var fallback = new FontFallback([x, Latin]);

        Assert.Equal(-1, fallback.SelectFont("\u200B"));
        Assert.Equal(-1, fallback.SelectFont(""));

        LineRun run = Assert.Single(Assert.Single(Block("a\u200Bb", fallback).BreakLines(1_000)).Runs);
        Assert.Same(Latin, run.Run.Font);
        Assert.Equal(3, run.Run.Length);
    }

    [Fact]
    public void A_text_is_itemized_by_the_font_each_cluster_takes()
    {
        ShapingFont first = LineFonts.Create((0x61, 0x6D, 500));
        ShapingFont second = LineFonts.Create((0x6E, 0x7A, 500));
        TextBlock block = Block("abnna", new FontFallback([first, second]));

        IReadOnlyList<LineRun> runs = Assert.Single(block.BreakLines(1_000)).Runs;
        Assert.Equal([(0, 2), (2, 2), (4, 1)], runs.Select(run => (run.Run.Start, run.Run.Length)));
        Assert.Equal([first, second, first], runs.Select(run => run.Run.Font));
    }

    [Fact]
    public void A_fallback_list_needs_fonts()
    {
        Assert.Throws<ArgumentException>(() => new FontFallback([]));
        Assert.Throws<ArgumentNullException>(() => new FontFallback([Latin, null!]));
        Assert.Throws<ArgumentNullException>(() => new FontFallback(null!));
    }

    private static TextBlock Block(string text, FontFallback fonts) =>
        TextBlock.Create(text, [new TextStyleRun(0, text.Length, fonts, 10, [], null)], BidiDirection.LeftToRight);
}
