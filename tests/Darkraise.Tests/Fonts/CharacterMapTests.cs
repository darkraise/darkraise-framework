using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

/// <summary>What the corpus cannot hold of character maps: formats 8 and 10, damaged subtables and hostile tables.</summary>
public sealed class CharacterMapTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Format_8_maps_its_groups()
    {
        byte[] subtable =
        [
            .. Words(8, 0),
            .. Long(8208 + 24),
            .. Long(0),
            .. new byte[8192],
            .. Long(2),
            .. ((long[])[0x41, 0x43, 5, 0x1F600, 0x1F601, 9]).SelectMany(Long),
        ];

        CharacterMap map = Map(subtable);

        Assert.Equal(8, map.Format);
        Assert.Equal([(0x41, 5), (0x42, 6), (0x43, 7), (0x1F600, 9), (0x1F601, 10)], Mappings(map));
        Assert.False(map.TryGetGlyph(0x44, out _));
    }

    [Fact]
    public void Format_10_maps_its_array_up_to_the_last_code_point()
    {
        byte[] subtable = [.. Words(10, 0), .. Long(28), .. Long(0), .. Long(0x10FFFE), .. Long(4), .. Words(3, 4, 5, 6)];

        CharacterMap map = Map(subtable);

        Assert.Equal(10, map.Format);
        Assert.Equal([(0x10FFFE, 3), (0x10FFFF, 4)], Mappings(map));
        Assert.False(map.TryGetGlyph(0x110000, out _));
        Assert.False(map.TryGetGlyph(-1, out _));
        Assert.False(map.TryGetGlyph(0x10FFFD, out _));
    }

    // 0x41 and 0xFF are whole codes and 0x81 leads the two-byte ones, so 0x4141 and 0x81 are no codes at all.
    [Fact]
    public void Format_2_keeps_one_and_two_byte_codes_apart()
    {
        int[] keys = new int[256];
        keys[0x81] = 8;
        int[] glyphs =
        [
            .. Enumerable
                .Range(0, 256)
                .Select(code =>
                    code is 0x41 ? 1
                    : code is 0xFF ? 2
                    : 0
                ),
            3,
            0,
            4,
        ];
        byte[] subtable =
        [
            .. Words(2, 0, 0),
            .. Words(keys),
            .. Words(0, 256, 0, 10),
            .. Words(0x40, 3, 10, 2 + 512),
            .. Words(glyphs),
        ];

        CharacterMap map = Map(subtable);

        Assert.Equal([(0x41, 1), (0xFF, 2), (0x8140, 13), (0x8142, 14)], Mappings(map));
        Assert.All((int[])[0x81, 0x4141, 0x8141, 0x8143, 0x1_0041], code => Assert.False(map.TryGetGlyph(code, out _)));
    }

    [Fact]
    public void Format_4_reaches_the_last_glyphs()
    {
        byte[] subtable = Segments((0x41, 0x42, 0xFFFD - 0x41, 0), (0x50, 0x51, 0xFFF0, 4), (0xFFFF, 0xFFFF, 1, 0));
        FontFace face = Load(new SfntBuilder(), [(3, 1, [.. subtable, .. Words(7, 0)])], glyphs: 0xFFFF);

        Assert.Equal([(0x41, 0xFFFD), (0x42, 0xFFFE)], Mappings(face.CharacterMap!).Take(2));
        Assert.Equal([(0x50, 0xFFF7)], Mappings(face.CharacterMap!).Skip(2));
    }

    [Fact]
    public void A_glyph_the_font_does_not_have_is_not_mapped()
    {
        FontFace face = Load(new SfntBuilder(), [(3, 10, Groups(12, (0x41, 0x44, 0), (0x50, 0x60, 0xFFFF)))], glyphs: 3);

        Assert.Equal([(0x42, 1), (0x43, 2)], Mappings(face.CharacterMap!));
    }

    [Fact]
    public void Overlapping_and_unsorted_ranges_give_each_code_once()
    {
        CharacterMap map = Map(
            Groups(13, (10, 20, 1), (15, 30, 2), (25, 28, 3), (5, 40, 4), (60, 50, 5), (0x10FFFF, 0xFFFFFFFF, 6))
        );

        (int Code, int Glyph)[] mappings = Mappings(map);

        Assert.Equal(mappings.Select(entry => entry.Code).Distinct().Order(), mappings.Select(entry => entry.Code));
        Assert.Equal(Enumerable.Range(10, 11), mappings.Where(entry => entry.Glyph == 1).Select(entry => entry.Code));
        Assert.Equal(Enumerable.Range(21, 10), mappings.Where(entry => entry.Glyph == 2).Select(entry => entry.Code));
        Assert.Equal((0x10FFFF, 6), mappings[^1]);
    }

    [Fact]
    public void The_whole_code_space_is_listed_once()
    {
        CharacterMap map = Map(Groups(13, [.. Enumerable.Repeat((0L, 0xFFFFFFFFL, 1L), 50)]));

        Assert.Equal(1_114_112, map.EnumerateMappings(Token).Count());
    }

    [Fact]
    public void The_best_map_follows_the_preference_order()
    {
        (int Platform, int Encoding)[] order = [(3, 10), (0, 6), (0, 4), (3, 1), (0, 3), (0, 2), (0, 1), (0, 0)];
        for (int first = 0; first < order.Length; first++)
        {
            (int, int, byte[])[] subtables =
            [
                (3, 0, Groups(12, (1, 1, 1))),
                (1, 0, Groups(12, (1, 1, 1))),
                .. order[first..].Reverse().Select(pair => (pair.Platform, pair.Encoding, Groups(12, (1, 1, 1)))),
            ];

            FontFace face = Load(new SfntBuilder(), subtables);

            Assert.Equal(order[first], (face.CharacterMap!.PlatformId, face.CharacterMap.EncodingId));
        }

        Assert.Null(Load(new SfntBuilder(), [(3, 0, Groups(12, (1, 1, 1)))]).CharacterMap);
    }

    [Fact]
    public void A_font_without_a_cmap_table_has_no_map_and_no_warning()
    {
        FontFace face = FontFile.Load(new SfntBuilder().Build(), cancellationToken: Token).Faces[0];

        Assert.Empty(face.CharacterMaps);
        Assert.Null(face.CharacterMap);
        Assert.Empty(face.Warnings);
    }

    [Fact]
    public void A_damaged_subtable_is_left_out_and_the_others_stay()
    {
        byte[] sound = Groups(12, (0x41, 0x41, 1));
        FontFace face = Load(new SfntBuilder(), [(3, 10, Words(5, 0)), (3, 1, sound), (0, 4, Words(99))]);

        CharacterMap map = Assert.Single(face.CharacterMaps);
        Assert.Same(map, face.CharacterMap);
        Assert.Equal((3, 1), (map.PlatformId, map.EncodingId));
        FontWarning warning = Assert.Single(face.Warnings);
        Assert.Equal("cmap", warning.Table);
        Assert.Contains("2 of the cmap table's 3", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_that_declares_more_subtables_than_it_holds_is_dropped()
    {
        FontFace face = FontFile
            .Load(new SfntBuilder().Set("cmap", Words(0, 2, 3, 1, 0, 12)).Build(), cancellationToken: Token)
            .Faces[0];

        Assert.Empty(face.CharacterMaps);
        Assert.Equal("cmap", Assert.Single(face.Warnings).Table);
    }

    // Selector 0xFE00 keeps 0x41 to 0x43 as they are and gives 0x50 glyph 9; 0xFE01's lists lie outside the table.
    [Fact]
    public void Variation_sequences_answer_by_selector()
    {
        byte[] subtable =
        [
            .. Words(14),
            .. Long(49),
            .. Long(2),
            .. (byte[])[0, 0xFE, 0, .. Long(32), .. Long(40)],
            .. (byte[])[0, 0xFE, 1, .. Long(0xFFFFFFF0), .. Long(48)],
            .. (byte[])[.. Long(1), 0, 0, 0x41, 2],
            .. (byte[])[.. Long(1), 0, 0, 0x50, 0, 9],
        ];
        FontFace face = Load(new SfntBuilder(), [(0, 5, subtable), (3, 1, Groups(12, (0x41, 0x42, 3), (0x50, 0x50, 1)))]);
        CharacterMap map = face.CharacterMaps[0];

        Assert.Equal([3, 4, 0, 9], ((int[])[0x41, 0x42, 0x43, 0x50]).Select(code => Glyph(code, 0xFE00)));
        Assert.Equal([0, 0, 0], ((int[])[0x40, 0x44, 0x51]).Select(code => Glyph(code, 0xFE00)));
        Assert.Equal(0, Glyph(0x41, 0xFE01));
        Assert.Equal(0, Glyph(0x41, 0xFE02));
        Assert.Equal(0, Glyph(-1, 0xFE00));

        FontFace alone = Load(new SfntBuilder(), [(0, 5, subtable)]);
        Assert.False(alone.CharacterMaps[0].TryGetGlyph(0x41, 0xFE00, out _));
        Assert.True(alone.CharacterMaps[0].TryGetGlyph(0x50, 0xFE00, out _));

        int Glyph(int code, int selector) => map.TryGetGlyph(code, selector, out ushort glyph) ? glyph : 0;
    }

    [Fact]
    public void A_cancelled_token_stops_the_enumeration()
    {
        CharacterMap map = Map(Groups(13, (0, 0x10FFFF, 1)));
        CharacterMap empty = Map(Groups(12, [.. Enumerable.Repeat((9L, 0L, 1L), 20_000)]));
        using var source = new CancellationTokenSource();
        int seen = 0;

        Assert.Throws<OperationCanceledException>(() =>
        {
            foreach (CharacterMapping _ in map.EnumerateMappings(source.Token))
            {
                if (++seen == 10)
                    source.Cancel();
            }
        });

        Assert.InRange(seen, 10, 5_000);
        Assert.Throws<OperationCanceledException>(() => empty.EnumerateMappings(source.Token).Any());
    }

    // The same 64 KB of records in 256 faces, naming a format 0 subtable of zeros or nothing.
    [Theory]
    [InlineData(4 + (8 * 8_000))]
    [InlineData(0x7FFFFFFF)]
    public void Overlapping_cmap_tables_of_a_collection_share_one_budget(int offset)
    {
        byte[] record = [.. Words(3, 1), .. Long(offset)];
        byte[] table = [.. Words(0, 8_000), .. Enumerable.Repeat(record, 8_000).SelectMany(b => b), .. new byte[600]];
        byte[] font = new SfntBuilder().Set("cmap", table).BuildOverlappingCollection(256, "cmap");
        var options = new FontLoadOptions { Limits = new FontLimits { MaxDecompressedBytes = 16 << 20 } };
        long requested = 0;

        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => FontFile.Load(font, options, Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 1, (17 << 20) + font.Length);
    }

    // Damage anywhere in the maps may lose characters, but no member throws and the enumeration stays in step with the
    // lookup.
    [Fact]
    public void Damaged_maps_never_throw()
    {
        FontCorpusCase row = FontCorpus.Case("synth-cmap-unicode");
        FontCorpus.Require(row);
        FontFace sound = FontFile.Load(FontCorpus.Read(row.File), cancellationToken: Token).Faces[0];
        Assert.True(sound.TryGetTable("cmap", out ReadOnlyMemory<byte> table));
        byte[] formats8And10 = Cmap(
            (3, 10, [.. Words(8, 0), .. new byte[8204 - 4], .. Long(1), .. Long(0x41), .. Long(0x45), .. Long(1)]),
            (0, 4, [.. Words(10, 0), .. Long(0), .. Long(0), .. Long(0x41), .. Long(3), .. Words(1, 2, 3)])
        );
        var random = new Random(20261215);

        foreach (byte[] original in (byte[][])[table.ToArray(), formats8And10])
        {
            for (int round = 0; round < 1_500; round++)
            {
                byte[] damaged = original[..(round % 3 == 0 ? random.Next(original.Length) : original.Length)];
                for (int i = random.Next(4); i >= 0 && damaged.Length > 0; i--)
                    damaged[random.Next(damaged.Length)] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));

                FontFace face = FontFile.Load(new SfntBuilder().Set("cmap", damaged).Build(), cancellationToken: Token).Faces[0];
                foreach (CharacterMap map in face.CharacterMaps)
                {
                    int previous = -1;
                    foreach (CharacterMapping entry in map.EnumerateMappings(Token).Take(300))
                    {
                        Assert.True(entry.Code > previous, $"round {round}: {entry.Code} follows {previous}");
                        Assert.True(map.TryGetGlyph(entry.Code, out ushort glyph) && glyph == entry.GlyphId);
                        previous = entry.Code;
                    }

                    foreach (int code in (int[])[0, 0x41, 0xFF, 0x8341, 0x845B, 0xFFFF, 0x1F600, 0x10FFFF])
                    {
                        map.TryGetGlyph(code, out _);
                        map.TryGetGlyph(code, 0xFE00, out _);
                        map.TryGetGlyph(code, 0xE0100, out _);
                    }
                }
            }
        }
    }

    private static CharacterMap Map(byte[] subtable) => Assert.Single(Load(new SfntBuilder(), [(3, 10, subtable)]).CharacterMaps);

    private static FontFace Load(SfntBuilder builder, (int, int, byte[])[] subtables, int glyphs = 100) =>
        FontFile
            .Load(
                builder
                    .Set("maxp", Words(1, 0, glyphs))
                    .Set("hmtx", Words([500, .. new int[glyphs]]))
                    .Set("loca", new byte[2 * (glyphs + 1)])
                    .Set("cmap", Cmap(subtables))
                    .Build(),
                cancellationToken: Token
            )
            .Faces[0];

    private static (int Code, int Glyph)[] Mappings(CharacterMap map) =>
        [.. map.EnumerateMappings(Token).Select(entry => (entry.Code, (int)entry.GlyphId))];

    private static byte[] Segments(params (int First, int Last, int Delta, int RangeOffset)[] segments) =>
        Words([
            4,
            0,
            0,
            2 * segments.Length,
            0,
            0,
            0,
            .. segments.Select(segment => segment.Last),
            0,
            .. segments.Select(segment => segment.First),
            .. segments.Select(segment => segment.Delta),
            .. segments.Select(segment => segment.RangeOffset),
        ]);
}
