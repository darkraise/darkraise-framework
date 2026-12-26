using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

public sealed class SfntTests
{
    [Fact]
    public void A_font_with_only_the_required_tables_loads()
    {
        FontFace face = Load(new SfntBuilder());

        Assert.Empty(face.Warnings);
        Assert.Equal(FontFormat.TrueType, face.Format);
        Assert.Equal(1000, face.UnitsPerEm);
        Assert.Equal(new FontBounds(-5, -6, 7, 8), face.Bounds);
        Assert.Equal(2, face.GlyphCount);
        Assert.Null(face.Names.Family);
        Assert.Null(face.Names.GetName(1));
        Assert.Equal(new FontStyle(), face.Style);
        FontMetrics metrics = face.DefaultInstance.Metrics;
        Assert.Equal((800, -200, 90), (metrics.Ascender, metrics.Descender, metrics.LineGap));
        Assert.Null(metrics.CapHeight);
        Assert.Null(metrics.UnderlinePosition);
        Assert.Null(metrics.StrikeoutPosition);
    }

    [Fact]
    public void The_last_advance_repeats_and_an_unknown_glyph_has_none()
    {
        FontInstance instance = Load(new SfntBuilder()).DefaultInstance;

        Assert.Equal([500f, 500f, 0f], Glyphs(instance.GetAdvanceWidth));
        Assert.Equal([10f, 20f, 0f], Glyphs(instance.GetLeftSideBearing));
        Assert.Null(instance.GetAdvanceHeight(0));
        Assert.Null(instance.GetVerticalOrigin(0));

        float[] Glyphs(Func<ushort, float> read) => [read(0), read(1), read(2)];
    }

    [Fact]
    public void Missing_side_bearings_are_zero_with_a_warning()
    {
        FontFace face = Load(new SfntBuilder().Set("hmtx", Words(500, 10)));

        Assert.Equal("hmtx", Assert.Single(face.Warnings).Table);
        Assert.Equal(500, face.DefaultInstance.GetAdvanceWidth(1));
        Assert.Equal(0, face.DefaultInstance.GetLeftSideBearing(1));
    }

    [Fact]
    public void Vertical_metrics_come_from_vmtx_and_VORG()
    {
        SfntBuilder builder = new SfntBuilder()
            .Set("vhea", Header(500, -500, 0, 1))
            .Set("vmtx", Words(1000, 30, 40))
            .Set("VORG", Words(1, 0, 880, 1, 1, 700));
        FontInstance instance = Load(builder).DefaultInstance;

        Assert.Equal(1000, instance.GetAdvanceHeight(1));
        Assert.Equal(40, instance.GetTopSideBearing(1));
        Assert.Equal(880, instance.GetVerticalOrigin(0));
        Assert.Equal(700, instance.GetVerticalOrigin(1));
        Assert.Null(instance.GetAdvanceHeight(2));
        Assert.Null(instance.GetVerticalOrigin(2));

        FontFace withoutHeader = Load(builder.Remove("vhea"));
        Assert.Equal("vmtx", Assert.Single(withoutHeader.Warnings).Table);
        Assert.Null(withoutHeader.DefaultInstance.GetAdvanceHeight(0));
    }

    public static TheoryData<int, int, int, int, (float, float, float)> LineMetrics =>
        new()
        {
            // version, fsSelection, hhea ascender, hhea descender
            { 4, 0x80, 800, -200, (700, -300, 50) },
            { 3, 0x80, 800, -200, (800, -200, 90) },
            { 4, 0, 800, -200, (800, -200, 90) },
            { 4, 0, 0, 0, (700, -300, 50) },
        };

    [Theory]
    [MemberData(nameof(LineMetrics))]
    public void Typographic_metrics_apply_when_asked_for_or_when_hhea_is_empty(
        int version,
        int selection,
        int ascender,
        int descender,
        (float, float, float) expected
    )
    {
        FontMetrics metrics = Load(
            new SfntBuilder().Set("hhea", Header(ascender, descender, 90, 1)).Set("OS/2", Os2(version, selection, 700, -300, 50))
        ).DefaultInstance.Metrics;

        Assert.Equal(expected, (metrics.Ascender, metrics.Descender, metrics.LineGap));
    }

    [Fact]
    public void Windows_metrics_are_the_last_resort()
    {
        FontMetrics metrics = Load(
            new SfntBuilder().Set("hhea", Header(0, 0, 90, 1)).Set("OS/2", Os2(4, 0, 0, 0, 50))
        ).DefaultInstance.Metrics;

        Assert.Equal((950, -250, 0), (metrics.Ascender, metrics.Descender, metrics.LineGap));
    }

    [Fact]
    public void Style_comes_from_OS2_and_else_from_macStyle()
    {
        FontStyle declared = Load(new SfntBuilder().Set("OS/2", Os2(4, 0x221, 0, 0, 0))).Style;
        Assert.Equal((650, 4, 8), (declared.WeightClass, declared.WidthClass, declared.EmbeddingFlags));
        Assert.True(declared.IsItalic && declared.IsBold && declared.IsOblique);
        Assert.False(Load(new SfntBuilder().Set("OS/2", Os2(3, 0x200, 0, 0, 0))).Style.IsOblique);

        FontStyle derived = Load(new SfntBuilder().Set("head", Head(macStyle: 0x23))).Style;
        Assert.Equal((700, 3), (derived.WeightClass, derived.WidthClass));
        Assert.True(derived.IsItalic && derived.IsBold);
    }

    [Fact]
    public void Post_gives_the_underline_and_the_fixed_pitch()
    {
        FontFace face = Load(new SfntBuilder().Set("post", Words([3, 0, 0, 0, -100, 50, 0, 1, .. new int[8]])));

        Assert.True(face.Style.IsMonospaced);
        Assert.Equal(-100, face.DefaultInstance.Metrics.UnderlinePosition);
        Assert.Equal(50, face.DefaultInstance.Metrics.UnderlineThickness);
    }

    [Fact]
    public void Names_prefer_Windows_English_then_Macintosh_English_then_the_last()
    {
        byte[] macintosh = [(byte)'C', (byte)'a', (byte)'f', 0x8E];
        FontNames names = Load(
            new SfntBuilder().Set(
                "name",
                Names(
                    (1, 0, 0, 1, macintosh),
                    (3, 1, 0x0407, 1, Utf16("Deutsch")),
                    (3, 1, 0x0409, 1, Utf16("English")),
                    (1, 0, 0, 2, macintosh),
                    (3, 1, 0x0407, 2, Utf16("Fett")),
                    (3, 1, 0x0407, 4, Utf16("Voll")),
                    (3, 1, 0x040C, 4, Utf16("Complet")),
                    (3, 1, 0x0409, 6, [0xD8, 0x00]),
                    (3, 1, 0x0407, 6, Utf16("PostScript")),
                    (3, 1, 0x0407, 16, Utf16("Familie")),
                    (3, 1, 0x0409, 16, []),
                    (1, 0, 0, 17, macintosh),
                    (3, 1, 0x0409, 17, [])
                )
            )
        ).Names;

        Assert.Equal("English", names.Family);
        Assert.Equal("Café", names.Subfamily);
        Assert.Equal("Complet", names.FullName);
        Assert.Equal("PostScript", names.PostScriptName);
        Assert.Null(names.Version);
        Assert.Null(names.TypographicFamily);
        Assert.Equal("Café", names.TypographicSubfamily);
        Assert.Equal("Deutsch", names.GetName(1, 0x0407));
        Assert.Null(names.GetName(1, 0x040C));
        Assert.Null(names.GetName(6, 0x0409));
    }

    [Fact]
    public void Names_decode_in_their_platform_encoding()
    {
        byte[] japanese = [0x93, 0xFA, 0x96, 0x7B];
        byte[] korean = [0xC7, 0xD1];
        FontNames names = Load(
            new SfntBuilder().Set(
                "name",
                Names(
                    (1, 1, 11, 1, japanese),
                    (3, 2, 0x0411, 2, japanese),
                    (3, 5, 0x0412, 4, korean),
                    (2, 2, 0, 5, [0xE9]),
                    (2, 0, 0, 6, [0xE9]),
                    (0, 3, 0, 16, Utf16("Unicode")),
                    (3, 1, 0x0409, 17, [.. Utf16("Odd"), 0])
                )
            )
        ).Names;

        Assert.Equal("日本", names.Family);
        Assert.Equal("日本", names.Subfamily);
        Assert.Equal("한", names.FullName);
        Assert.Equal("é", names.Version);
        Assert.Null(names.PostScriptName);
        Assert.Equal("Unicode", names.TypographicFamily);
        Assert.Equal("Odd", names.TypographicSubfamily);
    }

    // Version 1 puts its language tags after the records.
    [Fact]
    public void A_version_1_name_table_reads_its_records()
    {
        byte[] text = Utf16("Family");
        byte[] table = [.. Words(1, 1, 24, 3, 1, 0x0409, 1, text.Length, 0, 1, 2, 12), .. text];

        Assert.Equal("Family", Load(new SfntBuilder().Set("name", table)).Names.Family);
    }

    // Every record names the same 64 KiB run of records, whose offset field reads as a lone surrogate.
    [Fact]
    public void A_flood_of_undecodable_names_costs_bounded_work()
    {
        const int count = 65_535;
        byte[] records = [.. Enumerable.Repeat(Words(3, 1, 0x0409, 1, 65_532, 0xD800), count).SelectMany(bytes => bytes)];
        byte[] font = new SfntBuilder().Set("name", [.. Words(0, count, 6), .. records]).Build();
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            FontFile loaded = FontFile.Load(font, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Null(loaded.Faces[0].Names.Family);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        // The copy of the font, and at most 1 MiB of string bytes decoded, two bytes a character.
        Assert.InRange(requested, font.Length, font.Length + (3 * 1024 * 1024));
    }

    // Members whose name tables differ share nothing, so only a budget over the whole load bounds them.
    [Fact]
    public void Overlapping_name_tables_of_a_collection_share_one_budget()
    {
        const int count = 65_535;
        int[] ids = [1, 2, 4, 5, 6, 16, 17];
        byte[] records =
        [
            .. Enumerable.Range(0, count).SelectMany(i => Words(3, 1, 0x0409, ids[i % ids.Length], 65_532, 0xD800)),
        ];
        byte[] font = new SfntBuilder()
            .Set("name", [.. Words(0, count, 6), .. records, .. new byte[256]])
            .BuildOverlappingCollection(256, "name");
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => FontFile.Load(font));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, font.Length, font.Length + FontLimits.Default.MaxDecompressedBytes + (3L * 1024 * 1024));
    }

    [Fact]
    public void Tables_are_found_in_any_directory_order()
    {
        FontFace face = Load(new SfntBuilder().Set("cvt ", [1, 2]).Set("GSUB", [3]));

        Assert.True(face.TryGetTable("cvt ", out ReadOnlyMemory<byte> control));
        Assert.Equal([1, 2], control.ToArray());
        Assert.True(face.TryGetTable("GSUB", out ReadOnlyMemory<byte> substitution));
        Assert.Equal([3], substitution.ToArray());
        Assert.False(face.TryGetTable("GPOS", out _));
        Assert.False(face.TryGetTable("GSUł", out _));
        Assert.Throws<ArgumentException>(() => face.TryGetTable("cvt", out _));
    }

    [Fact]
    public void A_repeated_table_is_malformed()
    {
        Assert.Throws<MalformedFileException>(() => Load(new SfntBuilder().Add("hmtx", Words(1, 2, 3))));
    }

    [Theory]
    [InlineData("hhea")]
    [InlineData("hmtx")]
    public void A_font_without_horizontal_metrics_loads_with_zero_advances(string tag)
    {
        FontFace face = Load(new SfntBuilder().Remove(tag));
        FontInstance instance = face.DefaultInstance;

        Assert.Equal(tag, Assert.Single(face.Warnings).Table);
        Assert.False(face.HasHorizontalMetrics);
        Assert.Equal([0f, 0f], [instance.GetAdvanceWidth(0), instance.GetAdvanceWidth(1)]);
        Assert.Equal([0f, 0f], [instance.GetLeftSideBearing(0), instance.GetLeftSideBearing(1)]);
        Assert.True(Load(new SfntBuilder()).HasHorizontalMetrics);
    }

    [Fact]
    public void A_font_without_outlines_loads_with_metrics_and_no_outline()
    {
        FontFace face = Load(new SfntBuilder().Remove("glyf"));
        FontInstance instance = face.DefaultInstance;

        Assert.Equal(FontFormat.NoOutlines, face.Format);
        Assert.Equal([500f, 500f], [instance.GetAdvanceWidth(0), instance.GetAdvanceWidth(1)]);
        Assert.Null(instance.GetOutline(0, new OutlineRecorder()));
        Assert.Null(instance.GetOutline(1, new OutlineRecorder()));
    }

    [Fact]
    public void A_collection_shares_tables_at_the_same_offset()
    {
        byte[] data = new SfntBuilder().Set("name", Names((3, 1, 0x0409, 1, Utf16("Shared")))).BuildCollection(3);

        FontFile font = FontFile.Load(data, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, font.Faces.Count);
        Assert.Equal("Shared", font.Faces[2].Names.Family);
        Assert.Same(font.Faces[0].Names, font.Faces[2].Names);
    }

    [Fact]
    public void A_collection_inside_a_collection_is_malformed()
    {
        byte[] data = [.. "ttcf"u8, .. Words(1, 0, 0, 1, 0, 0)];

        Assert.Throws<MalformedFileException>(() => FontFile.Load(data));
    }

    private static FontFace Load(SfntBuilder builder) =>
        Assert.Single(FontFile.Load(builder.Build(), cancellationToken: TestContext.Current.CancellationToken).Faces);

    // Weight 650, width 4, fsType 8, Windows ascent 950 and descent 250.
    private static byte[] Os2(int version, int selection, int ascender, int descender, int lineGap) =>
        Words([version, 0, 650, 4, 8, .. new int[26], selection, 0, 0, ascender, descender, lineGap, 950, 250, .. new int[12]]);
}
