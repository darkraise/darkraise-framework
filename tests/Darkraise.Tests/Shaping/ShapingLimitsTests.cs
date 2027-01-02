using System.Reflection;
using Darkraise.Documents.Rendering;
using Darkraise.IO;
using Darkraise.Layout.Text;
using Darkraise.Tests.Fonts;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;
using static Darkraise.Tests.Fonts.CffBuilder;
using static Darkraise.Tests.Fonts.GlyphBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Fonts.VariationBuilder;
using static Darkraise.Tests.Shaping.LayoutTables;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// Shaping's caps (shaping plan D11): each limit's range, and the floods each cap stops with
/// <see cref="LimitExceededException"/>, no partial run, while the input just inside it shapes. Glyphs: a, b and c
/// are 1 to 3, α is 4.
/// </summary>
public sealed class ShapingLimitsTests
{
    private static readonly (int, int, int)[] Ranges = [(0x61, 0x63, 500), (0x3B1, 0x3B1, 500)];

    private static readonly Dictionary<string, (int Default, int Maximum)> Expected = new()
    {
        [nameof(ShapingLimits.MaxNestingLevel)] = (64, 256),
        [nameof(ShapingLimits.MaxContextLength)] = (64, 1_024),
        [nameof(ShapingLimits.MaxGlyphFactor)] = (256, int.MaxValue),
        [nameof(ShapingLimits.MaxOperationFactor)] = (4_096, int.MaxValue),
        [nameof(ShapingLimits.MaxSanitizeFactor)] = (64, int.MaxValue),
        [nameof(ShapingLimits.MaxMetricWork)] = (16_777_216, int.MaxValue),
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Names() =>
        [
            .. typeof(ShapingLimits)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(property => property.PropertyType == typeof(int))
                .Select(property => property.Name),
        ];

    [Theory]
    [MemberData(nameof(Names))]
    public void Each_limit_has_HarfBuzz_s_value_and_refuses_values_past_its_range(string name)
    {
        Assert.True(Expected.TryGetValue(name, out (int Default, int Maximum) expected), $"{name} has no row here.");
        PropertyInfo property = typeof(ShapingLimits).GetProperty(name)!;
        Assert.Equal(expected.Default, property.GetValue(ShapingLimits.Default));

        Assert.Equal(1, Set(1).Value);
        Assert.Equal(expected.Maximum, Set(expected.Maximum).Value);
        Assert.IsType<ArgumentOutOfRangeException>(Set(0).Error);
        Assert.IsType<ArgumentOutOfRangeException>(Set(-1).Error);
        if (expected.Maximum < int.MaxValue)
        {
            Assert.IsType<ArgumentOutOfRangeException>(Set(expected.Maximum + 1).Error);
        }

        (int? Value, Exception? Error) Set(int value)
        {
            var limits = new ShapingLimits();
            try
            {
                property.SetMethod!.Invoke(limits, [value]);
                return ((int)property.GetValue(limits)!, null);
            }
            catch (TargetInvocationException error)
            {
                return (null, error.InnerException);
            }
        }
    }

    [Fact]
    public void A_contextual_lookup_that_calls_itself_stops_at_the_nesting_level()
    {
        ShapingFont font = Font(Gsub([0], new Lookup(5, 0, Context(1, 1, (0, 0)))));

        Assert.Throws<LimitExceededException>(() => Shape(font, "a"));
    }

    // HarfBuzz skips a rule longer than its context length and goes on (owner choice 5 in the shaping plan's Log): a cap
    // the font asks past is not one the call reaches.
    [Fact]
    public void A_context_longer_than_the_limit_is_skipped_as_HarfBuzz_skips_it()
    {
        byte[] gsub = Gsub([0], new Lookup(5, 0, Context(1, 65, (0, 1))), new Lookup(1, 0, Single((1, 2))));
        string text = new('a', 65);

        Assert.Equal(1, Shape(Font(gsub), text).Glyphs.Span[0].GlyphId);
        Assert.Equal(2, Shape(Font(gsub, new ShapingLimits { MaxContextLength = 65 }), text).Glyphs.Span[0].GlyphId);
    }

    [Fact]
    public void A_flood_of_multiple_substitutions_stops_at_the_glyph_cap()
    {
        ShapingFont flood = Font(Gsub([0], new Lookup(2, 0, Multiple((1, [.. Enumerable.Repeat(2, 1_000)])))));
        ShapingFont within = Font(Gsub([0], new Lookup(2, 0, Multiple((1, [.. Enumerable.Repeat(2, 100)])))));

        Assert.Throws<LimitExceededException>(() => Shape(flood, new string('a', 1_000)));
        Assert.Equal(100_000, Shape(within, new string('a', 1_000)).Glyphs.Length);
    }

    // Each lookup record of a glyph's context costs an operation: 8,000 a glyph pass the cap of 4,096 a glyph, 3,000 do not.
    [Fact]
    public void A_flood_of_nested_lookups_stops_at_the_operation_cap()
    {
        string text = new('a', 100);

        Assert.Throws<LimitExceededException>(() => Shape(Records(8_000), text));
        Assert.Equal(1, Shape(Records(3_000), text).Glyphs.Span[0].GlyphId);

        static ShapingFont Records(int count) =>
            Font(
                Gsub(
                    [0],
                    new Lookup(5, 0, Context(1, 1, [.. Enumerable.Repeat((0, 1), count)])),
                    new Lookup(1, 0, Single((2, 3)))
                )
            );
    }

    // Eight features share one Feature table of 65,535 lookups: building the plan visits each once per feature.
    [Fact]
    public void A_shared_feature_table_stops_the_plan_build_at_the_operation_cap()
    {
        int[] lookups = new int[65_535];
        (string, int[])[] features = [.. Enumerable.Range(1, 8).Select(i => ($"ss0{i}", lookups))];
        ShapingFont font = Font(Table(features, new Lookup(1, 0, Single((2, 3)))));
        string text = new('a', 100);

        Assert.Throws<LimitExceededException>(() =>
            Shape(font, text, new ShapingOptions { Features = [.. features.Select(feature => new FontFeature(feature.Item1))] })
        );
        Assert.Equal(100, Shape(font, text, new ShapingOptions { Features = [new FontFeature("ss01")] }).Glyphs.Length);
    }

    [Fact]
    public void A_variable_font_s_advances_stop_at_the_metric_work_cap()
    {
        byte[] variations = Variations(new GlyphVariation([1], Points(4, 5), Deltas((0, 0), (40, 0))));
        byte[] font = new SfntBuilder()
            .Glyphs([], Simple([3], (0, 0, true), (100, 0, true), (100, 100, true), (0, 100, true)))
            .Set("cmap", Cmap((3, 10, Groups(12, (0x61, 0x61, 1)))))
            .Set("fvar", Fvar(("wght", 100, 400, 900)))
            .Set("gvar", Gvar(1, [], [], variations))
            .Build();
        FontInstance heavy = FontFile
            .Read(font, cancellationToken: Token)
            .Faces[0]
            .CreateInstance(new FontVariation("wght", 900));

        Assert.Equal(550, Shape(ShapingFont.Create(heavy, cancellationToken: Token), "a").Glyphs.Span[0].XAdvance);
        Assert.Throws<LimitExceededException>(() =>
            Shape(ShapingFont.Create(heavy, new ShapingLimits { MaxMetricWork = 1 }, Token), "a")
        );
    }

    // Without VORG a CFF glyph's vertical origin centres its outline's extents in the line, and reading the extents
    // charges the outline's work: two fonts alike but for the length of that outline need different caps.
    [Fact]
    public void A_vertical_run_over_a_CFF_font_without_VORG_stops_at_the_metric_work_cap()
    {
        FontInstance square = Instance("0 700 rmoveto 5 hlineto 5 vlineto -5 hlineto endchar");
        FontInstance steps = Instance(
            "0 700 rmoveto " + string.Concat(Enumerable.Repeat("5 hlineto 5 vlineto ", 50)) + "endchar"
        );
        var vertical = new ShapingOptions { Direction = ShapingDirection.TopToBottom };

        Assert.Single(Shape(ShapingFont.Create(steps, cancellationToken: Token), "a", vertical).Glyphs.ToArray());
        int least = Enumerable.Range(1, 1_000).First(work => Shapes(square, work));
        Assert.False(Shapes(steps, least));

        FontInstance Instance(string outline)
        {
            var cff = new CffBuilder { Glyphs = [Code("endchar"), Code(outline)] };
            byte[] font = cff.Wrap().Set("cmap", Cmap((3, 10, Groups(12, (0x61, 0x61, 1))))).Build();
            return FontFile.Read(font, cancellationToken: Token).Faces[0].DefaultInstance;
        }

        bool Shapes(FontInstance face, int work)
        {
            try
            {
                Shape(ShapingFont.Create(face, new ShapingLimits { MaxMetricWork = work }, Token), "a", vertical);
                return true;
            }
            catch (LimitExceededException)
            {
                return false;
            }
        }
    }

    // Each item alone makes 1,000 glyphs, well inside its own cap; the block's 10,000 items make 10,000,000, past 256 times
    // its whole text.
    [Fact]
    public void A_block_of_many_items_stops_at_one_glyph_cap_for_its_whole_text()
    {
        int[] thousand = [.. Enumerable.Repeat(3, 1_000)];
        ShapingFont font = Font(Gsub([0], new Lookup(2, 0, Multiple((1, thousand), (4, thousand)))));
        string text = string.Concat(Enumerable.Repeat("a\u03B1", 5_000));

        Assert.Equal(1_000, Shape(font, "a").Glyphs.Length);
        Assert.Throws<LimitExceededException>(() =>
            TextBlock.Create(
                text,
                [new TextStyleRun(0, text.Length, new FontFallback([font]), 10, [], null)],
                BidiDirection.LeftToRight,
                Token
            )
        );
    }

    // A right-to-left cursive lookup chains each a to the next; then a left-to-right one attaches the first a to the b
    // before it, which turns that whole chain of 65,535 glyphs around: a loop here, where HarfBuzz recurses once a glyph.
    [Fact]
    public void Cursive_chains_over_65_536_glyphs_finish_on_a_small_stack()
    {
        byte[] gpos = Table(
            [("curs", [0, 1])],
            new Lookup(3, 1, Cursive((1, (0, 0), (500, 1)))),
            new Lookup(3, 0, Cursive((1, (0, 0), null), (2, null, (500, 10))))
        );
        ShapingFont font = LineFonts.Create(Ranges, null, ("GPOS", gpos));

        GlyphRun run = OnSmallStack(() => Shape(font, "b" + new string('a', 65_535)));

        Assert.Empty(font.Warnings);
        // The first a hangs from the b's exit anchor, 10 units up, and each later a one unit above the a before it.
        float[] expected = [0, .. Enumerable.Range(1, 65_535).Select(i => 9f + i)];
        Assert.Equal(expected, run.Glyphs.ToArray().Select(glyph => glyph.YOffset));
    }

    [Fact]
    public void Two_hundred_fifty_six_nesting_levels_finish_on_a_small_stack()
    {
        Lookup[] chain =
        [
            .. Enumerable.Range(0, 256).Select(i => new Lookup(5, 0, Context(1, 1, (0, i + 1)))),
            new Lookup(1, 0, Single((1, 2))),
        ];
        byte[] gsub = Gsub([0], chain);

        GlyphRun run = OnSmallStack(() => Shape(Font(gsub, new ShapingLimits { MaxNestingLevel = 256 }), "a"));

        Assert.Equal(2, run.Glyphs.Span[0].GlyphId);
        Assert.Throws<LimitExceededException>(() => Shape(Font(gsub), "a"));
    }

    [Fact]
    public void Up_to_32_bad_offsets_are_repaired_and_33_drop_the_table()
    {
        ShapingFont repaired = Font(BadLookups(32));
        ShapingFont dropped = Font(BadLookups(33));

        Assert.Equal("32 damaged offsets of the GSUB table were set to Null.", Assert.Single(repaired.Warnings).Reason);
        Assert.Equal(2, Shape(repaired, "a").Glyphs.Span[0].GlyphId);
        Assert.Equal("The GSUB table is damaged and was left out.", Assert.Single(dropped.Warnings).Reason);
        Assert.Equal(1, Shape(dropped, "a").Glyphs.Span[0].GlyphId);
    }

    // A store of 1,000 delta lists asks for 24,000 bytes; the GDEF table's budget at a sanitize factor of 1 is its floor,
    // 16,384 steps.
    [Fact]
    public void A_variation_store_past_its_table_s_budget_is_left_out_with_a_warning()
    {
        byte[] gdef = Gdef(1_000);
        FontInstance instance = VariableFont(("GDEF", gdef));

        Assert.Empty(ShapingFont.Create(instance, cancellationToken: Token).Warnings);
        ShapingWarning warning = Assert.Single(
            ShapingFont.Create(instance, new ShapingLimits { MaxSanitizeFactor = 1 }, Token).Warnings
        );
        Assert.Equal("GDEF", warning.Table);
        Assert.StartsWith("The variation store of the GDEF table was left out", warning.Reason, StringComparison.Ordinal);
    }

    // A letter makes 300 glyphs: each run of one letter is far below the floor of 65,536, and all 1,000 pass 256 a character.
    [Fact]
    public void Upright_letters_of_many_scripts_have_the_limits_of_one_text()
    {
        byte[] gsub = Gsub(
            [0],
            new Lookup(2, 0, Multiple((1, [.. Enumerable.Repeat(3, 300)]), (2, [.. Enumerable.Repeat(3, 300)])))
        );
        byte[] file = LineFonts.Build([('a', 'a', 500), ('\u0431', '\u0431', 500), ('z', 'z', 500)], ("GSUB", gsub));
        FontCollection fonts = new FontCollectionBuilder().Add(file).Build(Token);
        var measurer = new ShapedTextMeasurer(fonts);
        FontHandle handle = measurer.ResolveFont(new FontQuery([fonts.Fonts[0].Family], 16, 400, FontSlant.Normal));

        Assert.True(Measure(10) > 0);
        Assert.Throws<LimitExceededException>(() => Measure(500));

        float Measure(int pairs)
        {
            string text = string.Concat(Enumerable.Repeat("a\u0431", pairs));
            var carets = new float[text.Length + 1];
            measurer.MeasureRun(handle, text, TextRunContext.Upright, carets, out _);
            return carets[^1];
        }
    }

    internal static GlyphRun Shape(ShapingFont font, string text, ShapingOptions? options = null) =>
        TextShaper.Shape(font, text, 0, text.Length, options ?? ShapingOptions.Default, Token);

    internal static ShapingFont Font(byte[] gsub, ShapingLimits? limits = null) =>
        LineFonts.Create(Ranges, limits, ("GSUB", gsub));

    internal static byte[] Gsub(int[] ccmp, params Lookup[] lookups) => Table([("ccmp", ccmp)], lookups);

    // GDEF 1.3 whose ItemVariationStore holds `lists` delta lists that all point at one empty list of no region.
    internal static byte[] Gdef(int lists)
    {
        int store = 18;
        int regions = 8 + (4 * lists);
        int list = regions + 4;
        return
        [
            .. Words(1, 3, 0, 0, 0, 0, 0),
            .. Long(store),
            .. Words(1),
            .. Long(regions),
            .. Words(lists),
            .. Enumerable.Repeat(Long(list), lists).SelectMany(bytes => bytes),
            .. Words(1, 0),
            .. Words(0, 0, 0),
        ];
    }

    internal static FontInstance VariableFont(params (string Tag, byte[] Data)[] tables)
    {
        SfntBuilder builder = new SfntBuilder()
            .Glyphs([], [])
            .Set("cmap", Cmap((3, 10, Groups(12, (0x61, 0x61, 1)))))
            .Set("fvar", Fvar(("wght", 100, 400, 900)));
        foreach ((string tag, byte[] data) in tables)
        {
            builder.Set(tag, data);
        }

        FontFace face = FontFile.Read(builder.Build(), cancellationToken: Token).Faces[0];
        return face.CreateInstance(new FontVariation("wght", 900));
    }

    // A GSUB whose ccmp applies lookup 0 (a to b), with `bad` more lookups whose offsets point past the table.
    private static byte[] BadLookups(int bad)
    {
        Lookup[] lookups = [new Lookup(1, 0, Single((1, 2))), .. Enumerable.Repeat(new Lookup(1, 0), bad)];
        byte[] table = Gsub([0], lookups);
        int lookupList = 10 + 18 + 2;
        for (int i = 1; i <= bad; i++)
        {
            Words(0xFFF0).CopyTo(table, lookupList + 2 + (2 * i));
        }

        return table;
    }

    private static T OnSmallStack<T>(Func<T> work)
    {
        T? result = default;
        Exception? error = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    result = work();
                }
                catch (Exception caught)
                {
                    error = caught;
                }
            },
            1 << 20
        );
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw new InvalidOperationException("The work failed on its thread.", error);
        }

        return result!;
    }
}
