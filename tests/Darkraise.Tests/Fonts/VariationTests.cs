using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Variations;
using Xunit;
using static Darkraise.Tests.Fonts.CffBuilder;
using static Darkraise.Tests.Fonts.GlyphBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Fonts.VariationBuilder;

namespace Darkraise.Tests.Fonts;

public sealed class VariationTests
{
    private static readonly byte[] Square = Simple([3], (0, 0, true), (100, 0, true), (100, 100, true), (0, 100, true));

    private static readonly byte[] WeightAxis = Fvar(("wght", 100, 400, 900));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The axis runs from 100 over 400 to 900.
    [Theory]
    [InlineData(400, 0)]
    [InlineData(650, 0.5f)]
    [InlineData(250, -0.5f)]
    [InlineData(900, 1)]
    [InlineData(5_000, 1)]
    [InlineData(-5_000, -1)]
    [InlineData(float.PositiveInfinity, 1)]
    public void A_value_is_normalized_within_its_axis(float value, float expected)
    {
        FontFace face = Load(new SfntBuilder().Set("fvar", WeightAxis));

        Assert.Equal([expected], face.CreateInstance(new FontVariation("wght", value)).Location.ToArray());
    }

    [Fact]
    public void Settings_are_matched_by_tag_and_the_last_one_counts()
    {
        FontFace face = Load(new SfntBuilder().Set("fvar", Fvar(("wght", 100, 400, 900), ("wdth", 50, 100, 200))));

        FontInstance instance = face.CreateInstance(
            new FontVariation("wdth", 200),
            new FontVariation("opsz", 12),
            default,
            new FontVariation("wdth", 150)
        );

        Assert.Equal([0, 0.5f], instance.Location.ToArray());
        Assert.Same(face, instance.Face);
    }

    // Compared pair by pair, as many settings as axes would take minutes.
    [Fact]
    public void Every_axis_of_a_font_with_many_is_set_at_once()
    {
        FontFace face = Load(
            new SfntBuilder().Set("fvar", Fvar([.. Enumerable.Range(0, 65_535).Select(i => ($"{i:X4}", 0f, 0f, 2f))]))
        );

        FontInstance instance = face.CreateInstance([.. face.Axes.Select(axis => new FontVariation(axis.Tag, 1))]);

        Assert.Equal(65_535, instance.Location.Length);
        Assert.False(instance.Location.ContainsAnyExcept(0.5f));
    }

    [Fact]
    public void Nothing_set_is_the_default_instance()
    {
        FontFace face = Load(new SfntBuilder().Set("fvar", WeightAxis));
        FontFace still = Load(new SfntBuilder());

        Assert.Same(face.DefaultInstance, face.CreateInstance());
        Assert.Same(face.DefaultInstance, face.CreateInstance(new FontVariation("wght", 400)));
        Assert.Equal([0], face.DefaultInstance.Location.ToArray());
        Assert.Same(still.DefaultInstance, still.CreateInstance(new FontVariation("wght", 700)));
        Assert.Empty(still.Axes);
        Assert.Empty(still.NamedInstances);
        Assert.Throws<ArgumentException>(() => face.CreateInstance(new FontVariation("wght", float.NaN)));
    }

    // The axis record is followed by 4 bytes, the instance by a PostScript name, and the default lies past the maximum.
    [Fact]
    public void Fvar_records_may_be_longer_than_the_format_knows()
    {
        byte[] fvar =
        [
            .. Words(1, 0, 16, 2, 1, 24, 2, 10),
            .. "wght"u8,
            .. Words(100, 0, 400, 0, 300, 0x8000, 1, 256, 7, 7),
            .. Words(300, 0, 350, 0, 301),
            .. Words(302, 0, 200, 0, 0xFFFF),
        ];
        FontFace face = Load(new SfntBuilder().Set("fvar", fvar));

        Assert.Equal(
            new FontAxis
            {
                Tag = "wght",
                Minimum = 100,
                Default = 400,
                Maximum = 400,
                NameId = 256,
                IsHidden = true,
            },
            Assert.Single(face.Axes)
        );
        Assert.Equal(
            [(300, 301), (302, null)],
            face.NamedInstances.Select(named => (named.SubfamilyNameId, named.PostScriptNameId))
        );
        Assert.Equal([new FontVariation("wght", 350)], face.NamedInstances[0].Variations);
        Assert.Same(face.DefaultInstance, face.CreateInstance(new FontVariation("wght", 900)));
    }

    // With no axis the variation tables are not looked at, damaged or not.
    [Fact]
    public void A_font_without_axes_does_not_vary()
    {
        FontFace face = Load(new SfntBuilder().Set("fvar", Fvar()).Set("gvar", [1]).Set("HVAR", [1]).Set("avar", [1]));

        Assert.Empty(face.Axes);
        Assert.Empty(face.Warnings);
        Assert.Same(face.DefaultInstance, face.CreateInstance(new FontVariation("wght", 900)));
    }

    // 1/4 lies between the points (0, 0) and (1/2, 1/8), and 3/4 past the last one.
    [Theory]
    [InlineData(0.25f, 0.0625f)]
    [InlineData(0.5f, 0.125f)]
    [InlineData(0.75f, 0.375f)]
    [InlineData(-0.5f, -0.25f)]
    [InlineData(-1, -0.75f)]
    public void Avar_bends_the_axis(float normalized, float expected)
    {
        FontFace face = Load(
            new SfntBuilder()
                .Set("fvar", Fvar(("none", -1, 0, 1), ("bent", -1, 0, 1)))
                .Set("avar", Avar([], [(-0.5f, -0.25f), (0, 0), (0.5f, 0.125f)]))
        );

        FontInstance instance = face.CreateInstance(new("none", normalized), new("bent", normalized));

        Assert.Equal([normalized, expected], instance.Location.ToArray());
    }

    [Fact]
    public void Avar_neither_leaves_the_range_nor_moves_the_default()
    {
        FontFace face = Load(new SfntBuilder().Set("fvar", Fvar(("bent", -1, 0, 1))).Set("avar", Avar([(0, 0.5f)])));

        Assert.Equal([1], face.CreateInstance(new FontVariation("bent", 0.75f)).Location.ToArray());
        Assert.Equal([0.75f], face.CreateInstance(new FontVariation("bent", 0.25f)).Location.ToArray());
        Assert.Same(face.DefaultInstance, face.CreateInstance());
    }

    // Each case is one variation of the square at wght = 650, normalized 0.5.
    public static TheoryData<string, GlyphVariation, string> Variation =>
        new()
        {
            {
                "every point, half way to its peak",
                new([1], AllPoints, Deltas((20, 0), (40, 0), (40, 60), (20, 60), (0, 0), (0, 0), (0, 0), (0, 0))),
                "M 10 0 L 120 0 L 120 130 L 10 130 Z"
            },
            {
                "a shared peak",
                new(null, Points(0), Deltas((20, 0))) { SharedPeak = 1 },
                "M 10 0 L 110 0 L 110 100 L 10 100 Z"
            },
            { "the other side of the default", new([-1], Points(0), Deltas((20, 0))), "M 0 0 L 100 0 L 100 100 L 0 100 Z" },
            { "a peak that was passed", new([0.25f], Points(0), Deltas((20, 0))), "M 0 0 L 100 0 L 100 100 L 0 100 Z" },
            { "the peak", new([0.5f], Points(0), Deltas((20, 0))), "M 20 0 L 120 0 L 120 100 L 20 100 Z" },
            {
                "before the peak of a region",
                new([0.75f], Points(0), Deltas((20, 0))) { Ends = ([0.25f], [1]) },
                "M 10 0 L 110 0 L 110 100 L 10 100 Z"
            },
            {
                "after the peak of a region",
                new([0.25f], Points(0), Deltas((30, 0))) { Ends = ([0], [1]) },
                "M 20 0 L 120 0 L 120 100 L 20 100 Z"
            },
            {
                "the end of a region",
                new([0.25f], Points(0), Deltas((30, 0))) { Ends = ([0], [0.5f]) },
                "M 0 0 L 100 0 L 100 100 L 0 100 Z"
            },
            {
                "a region on both sides of the default, which counts in full",
                new([0.25f], Points(0), Deltas((30, 0))) { Ends = ([-1], [1]) },
                "M 30 0 L 130 0 L 130 100 L 30 100 Z"
            },
            { "a peak of 0, which counts in full", new([0], Points(0), Deltas((30, 0))), "M 30 0 L 130 0 L 130 100 L 30 100 Z" },
            {
                "a region that starts past its peak, which counts in full",
                new([0.25f], Points(0), Deltas((30, 0))) { Ends = ([0.75f], [1]) },
                "M 30 0 L 130 0 L 130 100 L 30 100 Z"
            },
            {
                "two corners, the others following along each side",
                new([0.5f], Points(0, 2), Deltas((10, 20), (30, 60))),
                "M 10 20 L 130 20 L 130 160 L 10 160 Z"
            },
            {
                "a point named twice and one the glyph does not have",
                new([0.5f], Points(1, 1, 90), Deltas((10, 0), (5, 1), (7, 7))),
                "M 15 1 L 115 1 L 115 101 L 15 101 Z"
            },
            {
                "points in words, in two runs",
                new([0.5f], [3, 0x81, 0, 0, 0, 1, 0x80, 0, 2], Deltas((1, 0), (2, 0), (3, 0))),
                "M 1 0 L 102 0 L 102 100 L 3 100 Z"
            },
            {
                "deltas as bytes, zeros and long numbers",
                new([0.5f], Points(0, 1, 2, 3), [0x00, 0xFF, 0x81, 0xC0, 0, 1, 0, 0, 0x40, 1, 0, 0x82]),
                "M -1 256 L 100 0 L 100 100 L 65536 100 Z"
            },
        };

    [Theory]
    [MemberData(nameof(Variation))]
    public void A_variation_moves_points(string label, GlyphVariation variation, string expected)
    {
        foreach (bool isLong in (bool[])[false, true])
        {
            FontFace face = Load(
                new SfntBuilder()
                    .Glyphs([], Square)
                    .Set("fvar", WeightAxis)
                    .Set(
                        "gvar",
                        Gvar(
                            1,
                            [
                                [0.5f],
                                [1],
                            ],
                            isLong,
                            [],
                            Variations(variation)
                        )
                    )
            );

            string actual = Draw(face.CreateInstance(new FontVariation("wght", 650)), 1);

            Assert.True(expected == actual, $"{label}: {actual}");
            Assert.Equal("M 0 0 L 100 0 L 100 100 L 0 100 Z", Draw(face.DefaultInstance, 1));
            Assert.Equal("", Draw(face.CreateInstance(new FontVariation("wght", 650)), 0));
        }
    }

    // The points are shared by the first and the third variation; the second has its own, and its region is elsewhere.
    [Fact]
    public void Variations_add_up_and_share_points()
    {
        byte[] variations = Variations(
            Points(0, 1, 2, 3),
            new GlyphVariation([1], null, Deltas((10, 0), (10, 0), (10, 0), (10, 0))),
            new GlyphVariation([-1], Points(0), Deltas((500, 0))),
            new GlyphVariation([0.5f], null, Deltas((0, 1), (0, 2), (0, 3), (0, 4)))
        );
        FontFace face = Load(new SfntBuilder().Glyphs(Square).Set("fvar", WeightAxis).Set("gvar", Gvar(1, [], variations)));

        Assert.Equal("M 5 1 L 105 2 L 105 103 L 5 104 Z", Draw(face.CreateInstance(new FontVariation("wght", 650)), 0));
    }

    // gvar may cover fewer glyphs than the font has.
    [Fact]
    public void A_glyph_past_the_variations_stays()
    {
        byte[] variations = Variations(new GlyphVariation([1], Points(0), Deltas((10, 0))));
        FontFace face = Load(
            new SfntBuilder().Glyphs(Square, Square).Set("fvar", WeightAxis).Set("gvar", Gvar(1, [], variations))
        );
        FontInstance instance = face.CreateInstance(new FontVariation("wght", 900));

        Assert.Empty(face.Warnings);
        Assert.Equal("M 10 0 L 110 0 L 110 100 L 10 100 Z", Draw(instance, 0));
        Assert.Equal("M 0 0 L 100 0 L 100 100 L 0 100 Z", Draw(instance, 1));
    }

    [Fact]
    public void Every_axis_weighs_in()
    {
        byte[] variations = Variations(new GlyphVariation([1, 1], Points(0), Deltas((80, 0))));
        FontFace face = Load(
            new SfntBuilder()
                .Glyphs(Square)
                .Set("fvar", Fvar(("wght", 0, 0, 1), ("wdth", 0, 0, 1)))
                .Set("gvar", Gvar(2, [], variations))
        );

        Assert.Equal("M 10 0 L 110 0 L 110 100 L 10 100 Z", Draw(face.CreateInstance(new("wght", 0.5f), new("wdth", 0.25f)), 0));
        Assert.Equal("M 0 0 L 100 0 L 100 100 L 0 100 Z", Draw(face.CreateInstance(new FontVariation("wght", 1)), 0));
    }

    // Points left out: before, between and after their neighbours on each axis, in a contour of their own, and in one
    // where nothing moves. The neighbours (0, 0) and (100, 0) share their y and move apart on it.
    [Fact]
    public void Points_left_out_follow_their_neighbours()
    {
        byte[] glyph = Simple(
            [4, 6, 8],
            (0, 0, true),
            (25, 10, true),
            (100, 0, true),
            (150, 0, true),
            (-50, 5, true),
            (0, 0, true),
            (9, 9, true),
            (5, 5, true),
            (6, 6, true)
        );
        byte[] variations = Variations(new GlyphVariation([1], Points(0, 2, 5), Deltas((10, 4), (50, 8), (1, 1))));
        FontFace face = Load(
            new SfntBuilder()
                .Glyphs(glyph)
                .Set("hmtx", Words(500, -50))
                .Set("fvar", WeightAxis)
                .Set("gvar", Gvar(1, [], variations))
        );

        Assert.Equal(
            "M 10 4 L 45 10 L 150 8 L 200 0 L -40 5 Z M 1 1 L 10 10 Z M 5 5 L 6 6 Z",
            Draw(face.CreateInstance(new FontVariation("wght", 900)), 0)
        );
    }

    // Glyph 1 is the square twice: the second part's offset moves by (40, 10), and the part itself varies too. Glyph 2
    // puts the part's corner 0 on corner 2 of the first, wherever that is, whatever the variation says of its offset.
    [Fact]
    public void Components_move_and_vary_themselves()
    {
        byte[] square = Variations(new GlyphVariation([1], Points(2), Deltas((20, 20))));
        byte[] offset = Variations(new GlyphVariation([1], Points(1), Deltas((40, 10))));
        FontFace face = Load(
            new SfntBuilder()
                .Glyphs(
                    Square,
                    Composite(0, Part(Offsets, 0, 0, 0), Part(Offsets | Words16, 0, 200, 0)),
                    Composite(0, Part(Offsets, 0, 0, 0), Part(0, 0, 2, 0))
                )
                .Set("fvar", WeightAxis)
                .Set("gvar", Gvar(1, [], square, offset, offset))
        );
        FontInstance instance = face.CreateInstance(new FontVariation("wght", 900));

        Assert.Equal("M 20 20 L 120 20 L 120 120 L 20 120 Z M 260 30 L 360 30 L 360 130 L 260 130 Z", Draw(instance, 1));
        Assert.Equal("M 20 20 L 120 20 L 120 120 L 20 120 Z M 120 120 L 220 120 L 220 220 L 120 220 Z", Draw(instance, 2));
    }

    // Without HVAR and VVAR the phantom points 4 to 7 move the origin, the advance, the top and the bottom.
    [Fact]
    public void Metrics_come_from_the_phantom_points()
    {
        byte[] variations = Variations(
            new GlyphVariation([1], Points(2, 3, 4, 5, 6, 7), Deltas((0, 50), (0, 50), (-10, 9), (30, 9), (9, 70), (9, -5)))
        );
        FontFace face = Load(Vertical(Square).Set("fvar", WeightAxis).Set("gvar", Gvar(1, [], variations)));
        FontInstance instance = face.CreateInstance(new FontVariation("wght", 900));

        Assert.Equal(540, instance.GetAdvanceWidth(0));
        Assert.Equal(10, instance.GetLeftSideBearing(0));
        Assert.Equal(1_075, instance.GetAdvanceHeight(0));
        Assert.Equal(850, instance.GetVerticalOrigin(0));
        Assert.Equal(700, instance.GetTopSideBearing(0));
        Assert.Equal("M 10 50 L 110 50 L 110 150 L 10 150 Z", Draw(instance, 0));
        Assert.Equal(500, face.DefaultInstance.GetAdvanceWidth(0));
        Assert.Equal(780, face.DefaultInstance.GetVerticalOrigin(0));
        Assert.Equal("", Draw(instance, 9));
        Assert.Equal((0, 0), (instance.GetAdvanceWidth(9), instance.GetLeftSideBearing(9)));
        Assert.Equal(
            (null, null, null),
            (instance.GetAdvanceHeight(9), instance.GetTopSideBearing(9), instance.GetVerticalOrigin(9))
        );
    }

    [Fact]
    public void A_font_without_vertical_metrics_gets_none()
    {
        FontFace face = Load(
            new SfntBuilder()
                .Glyphs(Square)
                .Set("fvar", WeightAxis)
                .Set(
                    "VVAR",
                    MetricsTable(
                        Store(
                            [
                                [(0, 1, 1)],
                            ],
                            (
                                [0],
                                1,
                                false,
                                [
                                    [5],
                                ]
                            )
                        ),
                        null,
                        null,
                        null,
                        null
                    )
                )
        );
        FontInstance instance = face.CreateInstance(new FontVariation("wght", 900));

        Assert.Null(instance.GetAdvanceHeight(0));
        Assert.Null(instance.GetTopSideBearing(0));
        Assert.Null(instance.GetVerticalOrigin(0));
    }

    // A font with axes may still have outlines that do not vary.
    [Fact]
    public void A_CFF_font_varies_its_advances_only()
    {
        SfntBuilder builder = new CffBuilder { Glyphs = [Code("endchar"), Code("10 0 rmoveto 100 700 rlineto endchar")] }
            .Wrap()
            .Set("vhea", Header(500, -500, 0, 1))
            .Set("vmtx", Words(1_000, 50, 60))
            .Set("fvar", WeightAxis)
            .Set(
                "HVAR",
                MetricsTable(
                    Store(
                        [
                            [(0, 1, 1)],
                        ],
                        (
                            [0],
                            1,
                            false,
                            [
                                [5],
                                [40],
                            ]
                        )
                    ),
                    null,
                    null,
                    null
                )
            );
        FontFace face = Load(builder);
        FontInstance instance = face.CreateInstance(new FontVariation("wght", 900));

        Assert.Equal(face.DefaultInstance.GetAdvanceWidth(1) + 40, instance.GetAdvanceWidth(1));
        Assert.Equal(face.DefaultInstance.GetLeftSideBearing(1), instance.GetLeftSideBearing(1));
        Assert.Equal(
            (1_000, 60, 760),
            (instance.GetAdvanceHeight(1), instance.GetTopSideBearing(1), instance.GetVerticalOrigin(1))
        );
        Assert.Equal(Draw(face.DefaultInstance, 1), Draw(instance, 1));
        Assert.NotEqual("", Draw(instance, 1));
    }

    // Glyph 0 uses row 0; the maps give glyph 1 and every later one their last entry. The store's second list holds long
    // numbers, its third has no rows.
    [Fact]
    public void Hvar_and_Vvar_change_advances_and_bearings()
    {
        byte[] store = Store(
            [
                [(0, 1, 1)],
                [(-1, -1, 0)],
            ],
            (
                [0, 1],
                1,
                false,
                [
                    [300, 7],
                    [-4, 7],
                ]
            ),
            (
                [0, 0, 1],
                1,
                true,
                [
                    [70_000, 2, 9],
                ]
            ),
            ([], 0, false, [])
        );
        byte[] advances = IndexMap((0, 1), (1, 0));
        byte[] bearings = IndexMap((0, 0), (2, 0), (9, 0));
        byte[] origins = IndexMap((0, 1));
        FontFace face = Load(
            Vertical(Square, Square, Square)
                .Set("fvar", WeightAxis)
                .Set("VORG", Words(1, 0, 880, 0))
                .Set("HVAR", MetricsTable(store, advances, bearings, null))
                .Set("VVAR", MetricsTable(store, null, bearings, null, origins))
        );
        FontInstance instance = face.CreateInstance(new FontVariation("wght", 650));

        Assert.Equal([498, 35_511, 35_521], Glyphs(instance.GetAdvanceWidth));
        Assert.Equal([150, 0, 0], Glyphs(instance.GetLeftSideBearing));
        Assert.Equal([1_150, 998, 1_000], Glyphs(instance.GetAdvanceHeight).Select(height => height!.Value));
        Assert.Equal([830, 680, 680], Glyphs(instance.GetTopSideBearing).Select(bearing => bearing!.Value));
        Assert.Equal([878, 878, 878], Glyphs(instance.GetVerticalOrigin).Select(origin => origin!.Value));

        T[] Glyphs<T>(Func<ushort, T> read) => [read(0), read(1), read(2)];
    }

    // A region reads an axis the font does not have at its default, and one of a list that names no region counts nothing.
    [Fact]
    public void A_store_may_name_more_axes_and_regions_than_there_are()
    {
        byte[] store = Store(
            [
                [(0, 1, 1), (0, 1, 1)],
                [(0, 1, 1), (0, 0, 0)],
            ],
            (
                [0, 1, 5],
                0,
                false,
                [
                    [100, 10, 100],
                ]
            )
        );
        FontFace face = Load(
            new SfntBuilder().Glyphs(Square).Set("fvar", WeightAxis).Set("HVAR", MetricsTable(store, null, null, null))
        );

        Assert.Empty(face.Warnings);
        Assert.Equal(510, face.CreateInstance(new FontVariation("wght", 900)).GetAdvanceWidth(0));
    }

    // The second list of the store has no place, so glyph 1, which names it, keeps its advance.
    [Fact]
    public void A_store_may_leave_a_list_out()
    {
        byte[] store = Store(
            [
                [(0, 1, 1)],
            ],
            (
                [0],
                1,
                false,
                [
                    [7],
                ]
            ),
            (
                [0],
                1,
                false,
                [
                    [7],
                ]
            )
        );
        Long(0).CopyTo(store, 12);
        FontFace face = Load(
            new SfntBuilder()
                .Glyphs(Square, Square)
                .Set("fvar", WeightAxis)
                .Set("HVAR", MetricsTable(store, IndexMap((0, 0), (1, 0)), null, null))
        );
        FontInstance instance = face.CreateInstance(new FontVariation("wght", 900));

        Assert.Empty(face.Warnings);
        Assert.Equal((507, 510), (instance.GetAdvanceWidth(0), instance.GetAdvanceWidth(1)));
    }

    [Fact]
    public void The_lists_of_a_store_are_charged_to_the_load()
    {
        byte[] store = Store([], [.. Enumerable.Repeat<(int[], int, bool, int[][])>(([], 0, false, []), 100)]);

        Assert.NotNull(Parse(2_400));
        Assert.Throws<ImageLimitExceededException>(() => Parse(2_399));

        ItemVariationStore Parse(int bytes) =>
            ItemVariationStore.Parse(store, new LoadContext(new FontLimits { MaxDecompressedBytes = bytes }, Token));
    }

    [Theory]
    [InlineData(0x13, 0x0A, 0x3B)]
    [InlineData(0x23, 0, 0x0A, 0x3B)]
    [InlineData(0x37, 0, 0, 0xA3, 0x0B)]
    public void An_index_map_splits_its_entries(int entryFormat, params int[] entry)
    {
        byte[] map = [1, (byte)entryFormat, .. Long(1), .. entry.Select(part => (byte)part)];

        Assert.Equal((0xA3, 0x0B), DeltaSetIndexMap.Parse(map).Find(40));
    }

    [Fact]
    public void An_empty_index_map_leaves_each_glyph_its_own_row()
    {
        Assert.Equal((0, 40), DeltaSetIndexMap.Parse(new byte[] { 0, 0, 0, 0 }).Find(40));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Mvar_changes_the_line_metrics(bool typographic)
    {
        (string Tag, int Delta)[] changes =
        [
            ("cpht", 1),
            ("hasc", 2),
            ("hcla", 3),
            ("hcld", 4),
            ("hdsc", 5),
            ("hlgp", 6),
            ("stro", 7),
            ("strs", 8),
            ("undo", 9),
            ("unds", 10),
            ("xhgt", 11),
        ];
        byte[] store = Store(
            [
                [(0, 1, 1)],
            ],
            ([0], 1, false, [.. changes.Select(change => (int[])[2 * change.Delta])])
        );
        byte[] mvar = Mvar(store, [.. changes.Select((change, i) => (change.Tag, 0, i))]);
        FontFace face = Load(
            new SfntBuilder()
                .Set("OS/2", Os2(typographic))
                .Set("post", Words([3, 0, 0, 0, -75, 50, .. new int[10]]))
                .Set("hhea", Header(typographic ? 800 : 0, typographic ? -200 : 0, 90, 1))
                .Set("fvar", WeightAxis)
                .Set("MVAR", mvar)
        );

        FontMetrics metrics = face.CreateInstance(new FontVariation("wght", 650)).Metrics;

        Assert.Empty(face.Warnings);
        Assert.Equal((typographic ? 702 : 903, typographic ? -295 : -254), (metrics.Ascender, metrics.Descender));
        Assert.Equal(typographic ? 106 : 0, metrics.LineGap);
        Assert.Equal((601, 411), (metrics.CapHeight, metrics.XHeight));
        Assert.Equal((-66, 60), (metrics.UnderlinePosition, metrics.UnderlineThickness));
        Assert.Equal((307, 58), (metrics.StrikeoutPosition, metrics.StrikeoutThickness));
        Assert.Equal(600, face.DefaultInstance.Metrics.CapHeight);
    }

    // The store has tags for OS/2's line values only, so a font that uses hhea's keeps them.
    [Fact]
    public void Mvar_leaves_the_hhea_values()
    {
        byte[] store = Store(
            [
                [(0, 1, 1)],
            ],
            (
                [0],
                1,
                false,
                [
                    [50],
                ]
            )
        );
        FontFace face = Load(
            new SfntBuilder()
                .Set("OS/2", Os2(typographic: false))
                .Set("fvar", WeightAxis)
                .Set("MVAR", Mvar(store, ("hasc", 0, 0), ("hdsc", 0, 0), ("hlgp", 0, 0)))
        );

        FontMetrics metrics = face.CreateInstance(new FontVariation("wght", 900)).Metrics;

        Assert.Equal((800, -200, 90), (metrics.Ascender, metrics.Descender, metrics.LineGap));
    }

    public static TheoryData<string, string, byte[]> DamagedTables
    {
        get
        {
            byte[] store = Store(
                [
                    [(0, 1, 1)],
                ],
                (
                    [0],
                    1,
                    false,
                    [
                        [5],
                    ]
                )
            );
            byte[] good = Variations(new GlyphVariation([1], Points(0), Deltas((1, 1))));
            byte[] peaks = Gvar(
                1,
                [
                    [1],
                ],
                good
            );
            byte[] backwards = Gvar(1, [], good, good);
            Words(40).CopyTo(backwards, 22);
            return new()
            {
                { "another version", "fvar", [0, 2, .. WeightAxis[2..]] },
                { "axes of 19 bytes", "fvar", [.. WeightAxis[..10], .. Words(19), .. WeightAxis[12..]] },
                {
                    "instances too short for a value",
                    "fvar",
                    [.. Words(1, 0, 16, 2, 1, 20, 1, 6), .. WeightAxis[16..], 0, 0, 0, 0, 0, 0]
                },
                {
                    "instances past the end",
                    "fvar",
                    [.. Words(1, 0, 16, 2, 1, 20, 1, 8), .. WeightAxis[16..], 0, 0, 0, 0, 0, 0, 0]
                },
                { "another version", "avar", Words(3, 0, 0, 1, 0) },
                { "maps past the end", "avar", Avar([(0, 0)])[..^1] },
                { "another number of axes", "avar", Avar([], []) },
                { "version 2", "avar", [0, 2, .. Avar([])[2..]] },
                { "another version", "gvar", [0, 2, .. peaks[2..]] },
                { "another number of axes", "gvar", Gvar(2, []) },
                { "shared peaks past the end", "gvar", [.. peaks[..6], 0xFF, 0xFF, .. peaks[8..]] },
                { "glyphs past the end", "gvar", [.. peaks[..12], 0xFF, 0xFF, .. peaks[14..]] },
                { "variations past the end", "gvar", [.. peaks[..16], 0xFF, 0xFF, 0xFF, 0xFF, .. peaks[20..]] },
                { "offsets past the end", "gvar", peaks[..^1] },
                { "offsets backwards", "gvar", backwards },
                { "another version", "HVAR", [0, 2, .. MetricsTable(store, null, null, null)[2..]] },
                { "a store past the end", "HVAR", [.. Words(1, 0, 1, 0, 0, 0, 0, 0, 0, 0)] },
                { "a map past the end", "HVAR", MetricsTable(store, [0, 0, 0, 9], null, null) },
                { "a map of an unknown format", "HVAR", MetricsTable(store, [2, 0, 0, 0, 0, 0], null, null) },
                { "a store of another format", "HVAR", MetricsTable([0, 2, .. store[2..]], null, null, null) },
                { "regions past the end", "HVAR", MetricsTable([.. store[..14], 0x0F, 0xFF, .. store[16..]], null, null, null) },
                { "lists past the end", "HVAR", MetricsTable([.. store[..6], 0xFF, 0xFF, .. store[8..]], null, null, null) },
                { "rows past the end", "HVAR", MetricsTable(store[..^1], null, null, null) },
                {
                    "more wide deltas than deltas",
                    "HVAR",
                    MetricsTable(
                        Store(
                            [
                                [(0, 1, 1)],
                            ],
                            (
                                [0],
                                2,
                                false,
                                [
                                    [1, 1],
                                ]
                            )
                        ),
                        null,
                        null,
                        null
                    )
                },
                { "cut short before its last map", "VVAR", MetricsTable(store, null, null, null)[..20] },
                { "another version", "MVAR", [0, 2, .. Mvar(store)[2..]] },
                { "values past the end", "MVAR", [.. Words(1, 0, 0, 8, 1, 0)] },
                { "values of 7 bytes", "MVAR", [.. Words(1, 0, 0, 7, 1, 0), 0, 0, 0, 0, 0, 0, 0] },
                { "a store past the end", "MVAR", [.. Words(1, 0, 0, 8, 0, 50)] },
            };
        }
    }

    [Theory]
    [MemberData(nameof(DamagedTables))]
    public void A_damaged_table_is_left_out_with_a_warning(string damage, string table, byte[] data)
    {
        FontFace face = Load(new SfntBuilder().Glyphs(Square).Set("fvar", WeightAxis).Set(table, data));

        Assert.True(face.Warnings.Count == 1 && face.Warnings[0].Table == table, $"{damage}: {string.Join(", ", face.Warnings)}");
        FontInstance instance = face.CreateInstance(new FontVariation("wght", 900));
        Assert.Equal(500, instance.GetAdvanceWidth(0));
        Assert.Equal("M 0 0 L 100 0 L 100 100 L 0 100 Z", Draw(instance, 0));
    }

    public static TheoryData<string, byte[]> DamagedVariations =>
        new()
        {
            { "a header cut short", [0, 1, 0] },
            { "bodies past the end", Words(1, 400, 0, 0) },
            { "fewer variations than declared", [0, 2, .. Variations(new GlyphVariation([1], Points(0), Deltas((1, 1))))[2..]] },
            { "a body past the end", Variations(new GlyphVariation([1], Points(0), Deltas((1, 1))))[..^1] },
            {
                "a shared peak the table does not hold",
                Variations(new GlyphVariation(null, Points(0), Deltas((1, 1))) { SharedPeak = 1 })
            },
            { "points past the body", Variations(new GlyphVariation([1], [9, 0, 1], [])) },
            { "more points than their count", Variations(new GlyphVariation([1], [2, 3, 0, 1, 1, 1], Deltas((1, 1), (1, 1)))) },
            { "fewer deltas than points", Variations(new GlyphVariation([1], Points(0, 1), Deltas((1, 1)))) },
            { "more deltas than points", Variations(new GlyphVariation([1], Points(0), Deltas((1, 1), (1, 1)))) },
            { "no shared points", Variations([], new GlyphVariation([1], null, [])) },
        };

    [Theory]
    [MemberData(nameof(DamagedVariations))]
    public void A_glyph_with_damaged_variations_is_named_and_sends_nothing(string damage, byte[] variations)
    {
        FontFace face = Load(
            Vertical(Square, Square)
                .Set("fvar", WeightAxis)
                .Set(
                    "gvar",
                    Gvar(
                        1,
                        [
                            [1],
                        ],
                        isLong: true,
                        variations,
                        []
                    )
                )
        );
        Assert.Empty(face.Warnings);
        FontInstance instance = face.CreateInstance(new FontVariation("wght", 900));
        var sink = new OutlineRecorder();

        foreach (
            Func<object?> ask in (Func<object?>[])
                [
                    () => instance.GetOutline(0, sink, Token),
                    () => instance.GetAdvanceWidth(0),
                    () => instance.GetLeftSideBearing(0),
                    () => instance.GetAdvanceHeight(0),
                    () => instance.GetTopSideBearing(0),
                    () => instance.GetVerticalOrigin(0),
                ]
        )
        {
            MalformedFileException failure = Assert.Throws<MalformedFileException>(ask);
            Assert.True(
                failure.Message.StartsWith("Glyph 0 is damaged: ", StringComparison.Ordinal),
                $"{damage}: {failure.Message}"
            );
        }

        Assert.Empty(sink.Steps);
        Assert.NotEqual("", Draw(face.DefaultInstance, 0));
        Assert.NotEqual("", Draw(instance, 1));
    }

    // One step for the glyph, one for its contour, four to read its points; then per variation one, and one for its axis;
    // for the second also one for its point, two for its deltas and nine to spread them over eight points and a contour.
    [Fact]
    public void Variations_are_charged_to_the_glyph()
    {
        const int cost = 6 + (2 * 2) + 1 + 2 + 9;
        byte[] variations = Variations(
            new GlyphVariation([-1], Points(0), Deltas((1, 1))),
            new GlyphVariation([1], Points(0), Deltas((1, 1)))
        );
        SfntBuilder builder = new SfntBuilder().Glyphs(Square).Set("fvar", WeightAxis).Set("gvar", Gvar(1, [], variations));

        Assert.NotEqual("", Draw(At(cost), 0));
        Assert.Throws<ImageLimitExceededException>(() => Draw(At(cost - 1), 0));

        FontInstance At(int work) =>
            Load(builder, new FontLimits { MaxGlyphWork = work }).CreateInstance(new FontVariation("wght", 900));
    }

    // 32,767 points are declared in two bytes.
    [Fact]
    public void Points_are_counted_before_they_are_allocated()
    {
        byte[] variations = Variations(new GlyphVariation([1], [0xFF, 0xFF], []));
        FontInstance instance = Load(
                new SfntBuilder().Glyphs(Square).Set("fvar", WeightAxis).Set("gvar", Gvar(1, [], variations))
            )
            .CreateInstance(new FontVariation("wght", 900));
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<MalformedFileException>(() => Draw(instance, 0));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(largest, 1, 1_000);
    }

    // 4,095 variations that each move 60,000 points by deltas of zero, which take 64 points a byte, in 8 MB; and as many
    // that share one peak of 16,000 axes, in under 1 MB, and apply nowhere; and as many that move the one point of a glyph
    // with 32,000 contours, in under 150 KB.
    [Fact]
    public void A_flood_of_variations_stops_at_the_work_limit()
    {
        byte[] zeros = [.. Enumerable.Repeat((byte)0xBF, 937), 0xA3];
        GlyphVariation wide = new([1], AllPoints, [.. zeros, .. zeros]);
        FontFace points = Load(
            new SfntBuilder()
                .Glyphs(Repeated(60_000))
                .Set("fvar", WeightAxis)
                .Set("gvar", Gvar(1, [], isLong: true, Variations([.. Enumerable.Repeat(wide, 4_095)])))
        );
        byte[] many = Fvar([.. Enumerable.Repeat(("wght", 100f, 400f, 900f), 16_000)]);
        var shared = new GlyphVariation(null, AllPoints, []);
        FontFace axes = Load(
            new SfntBuilder()
                .Glyphs(Square)
                .Set("fvar", many)
                .Set(
                    "gvar",
                    Gvar(
                        16_000,
                        [
                            [.. new float[15_999], -1],
                        ],
                        isLong: true,
                        Variations([.. Enumerable.Repeat(shared, 4_095)])
                    )
                )
        );

        var single = new GlyphVariation([1], Points(0), Deltas((1, 1)));
        FontFace contours = Load(
            new SfntBuilder()
                .Glyphs(Simple(new int[32_000], (0, 0, true)))
                .Set("fvar", WeightAxis)
                .Set("gvar", Gvar(1, [], isLong: true, Variations([.. Enumerable.Repeat(single, 4_095)])))
        );

        foreach (FontFace face in (FontFace[])[points, axes, contours])
        {
            Assert.Empty(face.Warnings);
            FontInstance instance = face.CreateInstance(new FontVariation("wght", 900));
            long requested = 0;
            AllocationHook.Requested = bytes => requested += bytes;
            try
            {
                Assert.Throws<ImageLimitExceededException>(() => Draw(instance, 0));
                Assert.Throws<ImageLimitExceededException>(() => instance.GetAdvanceWidth(0));
            }
            finally
            {
                AllocationHook.Requested = null;
            }

            Assert.InRange(requested, 1, 32L << 20);
        }
    }

    // 256 faces name fvar tables that overlap, so none is shared; each would keep 60,000 values.
    [Fact]
    public void Overlapping_axes_of_a_collection_share_one_budget()
    {
        (string, float, float, float)[] axes = [.. Enumerable.Repeat(("wght", 100f, 400f, 900f), 60)];
        byte[] fvar = [.. Fvar(axes, [.. Enumerable.Repeat(new float[60], 1_000)]), .. new byte[256]];
        byte[] font = new SfntBuilder().Set("fvar", fvar).BuildOverlappingCollection(256, "fvar");
        var options = new FontLoadOptions { Limits = new FontLimits { MaxDecompressedBytes = 16 << 20 } };
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => FontFile.Load(font, options));
            using IByteSource source = ByteSource.FromMemory(font);
            Assert.Throws<ImageLimitExceededException>(() =>
                FontFile.ReadInfo(source, options with { Limits = options.Limits with { MaxFileBytes = 1 << 28 } }, Token)
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 1, 128L << 20);
    }

    [Fact]
    public void Collection_members_share_variations_unless_their_axes_differ()
    {
        byte[] gvar = Gvar(1, [], Variations(new GlyphVariation([1], Points(0), Deltas((10, 0)))));
        byte[] font = new SfntBuilder().Glyphs(Square).Set("fvar", WeightAxis).Set("gvar", gvar).BuildCollection(3);

        FontFile loaded = FontFile.Load(font, cancellationToken: Token);

        Assert.All(
            loaded.Faces,
            face =>
                Assert.Equal("M 10 0 L 110 0 L 110 100 L 10 100 Z", Draw(face.CreateInstance(new FontVariation("wght", 900)), 0))
        );
        Assert.Same(loaded.Faces[0].Axes, loaded.Faces[2].Axes);
    }

    [Fact]
    public void Threads_share_an_instance()
    {
        FontCorpusCase row = FontCorpus.Case("small-flex");
        FontCorpus.Require(row);
        FontFace face = FontCorpus.LoadFont(row, Token).Faces[0];
        FontInstance instance = face.CreateInstance(new("wght", 633), new("wdth", 77), new("opsz", 99));
        string[] expected = [.. Enumerable.Range(0, face.GlyphCount).Select(glyph => Draw(instance, glyph))];

        Parallel.For(
            0,
            64,
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = Token },
            round => Assert.Equal(expected[round % expected.Length], Draw(instance, round % expected.Length))
        );
    }

    // Damage anywhere in the variation tables leaves a table out or fails single glyphs, and never in another way.
    [Fact]
    [Trait("Category", "Conformance")]
    public void Damaged_variations_fail_in_the_expected_ways()
    {
        FontCorpusCase row = FontCorpus.Case("small-flex");
        FontCorpus.Require(row);
        FontFace sound = FontCorpus.LoadFont(row, Token).Faces[0];
        string[] damagedTags = ["fvar", "avar", "gvar", "HVAR", "MVAR"];
        var random = new Random(20261215);
        (int warned, int refused, int drawn) = (0, 0, 0);
        for (int round = 0; round < 2_000; round++)
        {
            var builder = new SfntBuilder();
            string target = damagedTags[round % damagedTags.Length];
            foreach (string tag in (string[])["head", "maxp", "hhea", "hmtx", "loca", "glyf", "OS/2", .. damagedTags])
            {
                Assert.True(sound.TryGetTable(tag, out ReadOnlyMemory<byte> table));
                byte[] data = table.ToArray();
                // Headers are short, so half of the damage goes to the first bytes.
                int reach = random.Next(2) == 0 ? Math.Min(64, data.Length) : data.Length;
                for (int i = tag == target ? random.Next(6) : -1; i >= 0; i--)
                    data[random.Next(reach)] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));
                builder.Set(tag, data);
            }

            FontFace face = Load(builder);
            warned += face.Warnings.Count;
            Assert.All(face.Warnings, warning => Assert.Equal(target, warning.Table));
            FontInstance instance = face.CreateInstance(new("wght", 900), new("wdth", 60), new("GRAD", 100), new("slnt", -7));
            for (ushort glyph = 0; glyph < face.GlyphCount; glyph++)
            {
                var sink = new OutlineRecorder();
                try
                {
                    instance.GetOutline(glyph, sink, Token);
                    Assert.True(float.IsFinite(instance.GetAdvanceWidth(glyph)));
                    Assert.True(float.IsFinite(instance.GetLeftSideBearing(glyph)));
                    drawn++;
                }
                catch (FileFormatException e) when (e is MalformedFileException or ImageLimitExceededException)
                {
                    Assert.Empty(sink.Steps);
                    refused++;
                }
            }
        }

        Assert.InRange(warned, 100, int.MaxValue);
        Assert.InRange(refused, 100, int.MaxValue);
        Assert.InRange(drawn, 1_000, int.MaxValue);
    }

    // Every glyph is 1,000 high and hangs 680 below its origin.
    private static SfntBuilder Vertical(params byte[][] glyphs) =>
        new SfntBuilder()
            .Glyphs(glyphs)
            .Set("vhea", Header(500, -500, 0, glyphs.Length))
            .Set("vmtx", Words([.. glyphs.SelectMany(_ => (int[])[1_000, 680])]));

    private static byte[] Os2(bool typographic)
    {
        int[] words = new int[48];
        words[0] = 4;
        (words[13], words[14]) = (50, 300);
        words[31] = typographic ? 0x80 : 0;
        (words[34], words[35], words[36]) = typographic ? (700, -300, 100) : (0, 0, 0);
        (words[37], words[38]) = (900, 250);
        (words[43], words[44]) = (400, 600);
        return Words(words);
    }

    private static FontFace Load(SfntBuilder builder, FontLimits? limits = null) =>
        Assert.Single(FontFile.Load(builder.Build(), new FontLoadOptions { Limits = limits ?? FontLimits.Default }, Token).Faces);

    private static string Draw(FontInstance instance, int glyph)
    {
        var sink = new OutlineRecorder();
        instance.GetOutline((ushort)glyph, sink, Token);
        return sink.ToString();
    }
}
