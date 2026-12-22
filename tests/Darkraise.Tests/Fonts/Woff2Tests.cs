using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Sfnt;
using Xunit;
using static Darkraise.Tests.Fonts.GlyphBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Fonts.Woff2Builder;

namespace Darkraise.Tests.Fonts;

/// <summary>How WOFF2 fonts are unpacked and rebuilt, and how damaged and hostile ones are refused.</summary>
public sealed class Woff2Tests
{
    // A point on the curve two right and three up of the last one, in the one byte of flag 23.
    private static readonly (int Flag, byte[] Step) RightAndUp = (23, [0x12]);

    private static readonly byte[] Filler = [.. Enumerable.Range(0, 3_001).Select(i => (byte)(i / 100))];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TransformedGlyf Sound() =>
        new TransformedGlyf()
            .Simple([3], [RightAndUp, RightAndUp, RightAndUp], [1, 2, 3])
            .Empty()
            .Composite(Part(Offsets, 0, 5, 6), [1, 2, 3, 4]);

    [Fact]
    public async Task A_font_gives_its_tables_back()
    {
        byte[] font = new SfntBuilder()
            .Glyphs([], Simple([2], (0, 0, true), (9, 0, true), (9, 9, true)))
            .Set("name", Names((3, 1, 0x0409, 1, Utf16("Family"))))
            .Set("GSUB", Filler)
            .Set("GPOS", [])
            .Build();
        byte[] packed = new Woff2Builder
        {
            Tables = Plain(font),
            Metadata = [1, 2, 3],
            PrivateData = [4, 5],
        }.Build();
        FontFace original = FontFile.Load(font, cancellationToken: Token).Faces[0];

        FontFile loaded = FontFile.Load(packed, cancellationToken: Token);
        FontFile read = await FontFile.ReadAsync(new MemoryStream(packed), cancellationToken: Token);
        foreach (FontFace face in (FontFace[])[Assert.Single(loaded.Faces), Assert.Single(read.Faces)])
        {
            Assert.Empty(face.Warnings);
            Assert.Equal("Family", face.Names.Family);
            Assert.Equal(original.Sfnt.Tables.Length, face.Sfnt.Tables.Length);
            foreach (string tag in (string[])["maxp", "hhea", "hmtx", "glyf", "loca", "name", "GSUB", "GPOS"])
                Assert.Equal(Table(original, tag), Table(face, tag));
            // All of head but the checksum of the file.
            Assert.Equal(Table(original, "head")[12..], Table(face, "head")[12..]);
        }

        FontInfo info = Assert.Single(await Describe(packed));
        Assert.Equal(("Family", FontFormat.TrueType), (info.Names.Family, info.Format));
    }

    // The whole file's words add up to a constant when the tables are written out in tag order after their directory.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_checksum_in_head_is_that_of_the_rebuilt_font(bool isPlain)
    {
        Woff2Entry[] tables = isPlain ? Plain(new SfntBuilder().Set("GSUB", [1, 2, 3, 4, 5]).Build()) : Sound().Font();
        tables[0].Data.AsSpan(8, 4).Fill(0xAB);
        FontFace face = Load(tables);
        TableRecord[] records = face.Sfnt.Tables.ToArray();
        if (!isPlain)
        {
            // The rebuilt loca follows the glyf table it was rebuilt with.
            int glyf = Array.FindIndex(records, record => record.Tag == SfntTag.Glyf);
            int loca = Array.FindIndex(records, record => record.Tag == SfntTag.Loca);
            records = [.. records[..(glyf + 1)], records[loca], .. records[(glyf + 1)..loca], .. records[(loca + 1)..]];
        }

        (int range, int selector) = (records.Length >= 8 ? 128 : 64, records.Length >= 8 ? 3 : 2);
        var directory = new SortedDictionary<uint, byte[]>();
        var data = new List<byte>();
        int start = 12 + (16 * records.Length);
        foreach (TableRecord record in records)
        {
            byte[] table = Table(face, SfntTag.ToText(record.Tag));
            byte[] summed = [.. table];
            if (record.Tag == SfntTag.Head)
                summed.AsSpan(8, 4).Clear();
            directory.Add(
                record.Tag,
                [.. Long(record.Tag), .. Long(Sum(summed)), .. Long(start + data.Count), .. Long(table.Length)]
            );
            data.AddRange(table);
            data.AddRange(new byte[-data.Count & 3]);
        }

        byte[] font =
        [
            .. Words(1, 0, records.Length, range, selector, (16 * records.Length) - range),
            .. directory.Values.SelectMany(entry => entry),
            .. data,
        ];

        Assert.Equal(0xB1B0AFBAu, Sum(font));
        Assert.Single(FontFile.Load(font, cancellationToken: Token).Faces);

        static uint Sum(byte[] bytes)
        {
            uint sum = 0;
            for (int i = 0; i < bytes.Length; i++)
                sum += (uint)bytes[i] << (24 - (8 * (i % 4)));
            return sum;
        }
    }

    // One point per form of the WOFF2 triplet encoding, at both ends of each range of flags.
    [Theory]
    [InlineData(0, new byte[] { 5 }, 0, -5)]
    [InlineData(1, new byte[] { 5 }, 0, 5)]
    [InlineData(9, new byte[] { 255 }, 0, 1_279)]
    [InlineData(10, new byte[] { 5 }, -5, 0)]
    [InlineData(13, new byte[] { 5 }, 261, 0)]
    [InlineData(19, new byte[] { 255 }, 1_279, 0)]
    [InlineData(20, new byte[] { 0x00 }, -1, -1)]
    [InlineData(23, new byte[] { 0x12 }, 2, 3)]
    [InlineData(83, new byte[] { 0xFF }, 64, 64)]
    [InlineData(84, new byte[] { 0, 0 }, -1, -1)]
    [InlineData(97, new byte[] { 1, 2 }, 258, -3)]
    [InlineData(119, new byte[] { 255, 255 }, 768, 768)]
    [InlineData(120, new byte[] { 0x12, 0x34, 0x56 }, -0x123, -0x456)]
    [InlineData(123, new byte[] { 0xFF, 0xFF, 0xFF }, 4_095, 4_095)]
    [InlineData(124, new byte[] { 0x12, 0x34, 0x05, 0x67 }, -0x1234, -0x0567)]
    [InlineData(126, new byte[] { 0x12, 0x34, 0x05, 0x67 }, -0x1234, 0x0567)]
    [InlineData(127, new byte[] { 0x7F, 0xFF, 0x00, 0x00 }, 32_767, 0)]
    public void A_point_is_read_by_its_flag(int flag, byte[] step, int x, int y)
    {
        FontFace face = Load(new TransformedGlyf().Simple([2], [(flag, step), (flag | 0x80, step)]).Font());

        var glyph = face.Sfnt.TrueType!.Read(0, new GlyphWork(FontLimits.Default, Token));

        Assert.Equal([(x, y, true), (2f * x, 2f * y, false)], glyph.Points.Select(point => (point.X, point.Y, point.IsOnCurve)));
        Assert.Equal(
            new FontBounds(Math.Min(x, 2 * x), Math.Min(y, 2 * y), Math.Max(x, 2 * x), Math.Max(y, 2 * y)),
            x < 32_767 ? glyph.Bounds : new FontBounds(Math.Min(x, 2 * x), 0, Math.Max(x, 2 * x), 0)
        );
    }

    // A simple glyph byte by byte: contour count, box, contour ends, instructions, flags, x and y, padded to four bytes.
    [Fact]
    public void A_glyph_is_written_as_glyf_holds_it()
    {
        (int, byte[]) far = (127, [0x01, 0x00, 0x02, 0x00]);
        FontFace face = Load(
            new TransformedGlyf()
                .Simple([1, 2], [RightAndUp, RightAndUp, far], [0xA1, 0xA2], overlaps: true)
                .Simple([1], [(0x80, [5])], box: [-1, -2, 3, 4])
                .Composite([.. Part(Offsets | Instructions, 1, 5, 6)], [1, 2, 3, 4], [0xB1])
                .Font()
        );

        byte[] first =
        [
            .. Words(2, 2, 3, 260, 518, 0, 2, 2),
            0xA1,
            0xA2,
            // The first flag alone has the overlap bit, so it does not repeat.
            0x77,
            0x37,
            0x01,
            2,
            2,
            .. Words(256),
            3,
            3,
            .. Words(512),
            0,
            0,
            0,
        ];
        byte[] second = [.. Words(1, -1, -2, 3, 4, 0, 0), 0x14, 5];
        byte[] third = [.. Words(-1, 1, 2, 3, 4), .. Part(Offsets | Instructions, 1, 5, 6), .. Words(1), 0xB1, 0];
        Assert.Equal((byte[])[.. first, .. second, .. third], Table(face, "glyf"));
        Assert.Equal(
            Words(0, first.Length / 2, (first.Length + second.Length) / 2, (first.Length + second.Length + third.Length) / 2),
            Table(face, "loca")
        );
    }

    // How long a part is follows from its flags, and any part may say that instructions follow the last one.
    [Theory]
    [InlineData(Offsets, new int[0])]
    [InlineData(Offsets | Words16, new int[0])]
    [InlineData(Offsets | Scale, new int[] { 0x2000 })]
    [InlineData(Offsets | XAndYScale, new int[] { 0x2000, 0x1000 })]
    [InlineData(Offsets | Words16 | TwoByTwo, new int[] { 1, 2, 3, 4 })]
    [InlineData(Offsets | Instructions, new int[0])]
    public void The_parts_of_a_glyph_are_measured_by_their_flags(int flags, int[] transform)
    {
        byte[] parts = Composite(0, Part(flags, 0, 5, 6, transform), Part(Offsets, 0, 7, 8))[10..];
        bool hasInstructions = (flags & Instructions) != 0;
        TransformedGlyf glyphs = new TransformedGlyf()
            .Simple([1], [RightAndUp])
            .Composite(parts, [1, 2, 3, 4], hasInstructions ? [0xB1, 0xB2] : null)
            .Composite(Part(Offsets, 0, 9, 10), [5, 6, 7, 8]);

        byte[] glyf = Table(Load(glyphs.Font()), "glyf");

        byte[] first = [.. Words(-1, 1, 2, 3, 4), .. parts, .. hasInstructions ? [0, 2, 0xB1, 0xB2] : (byte[])[]];
        byte[] second = [.. Words(-1, 5, 6, 7, 8), .. Part(Offsets, 0, 9, 10)];
        Assert.Equal((byte[])[.. first, .. new byte[-first.Length & 3], .. second], glyf[20..]);
    }

    // Steps up to 255 take one byte.
    [Theory]
    [InlineData(11, 255, 0x32, new byte[] { 255 })]
    [InlineData(10, 255, 0x22, new byte[] { 255 })]
    [InlineData(13, 0, 0x20, new byte[] { 1, 0 })]
    [InlineData(12, 0, 0x20, new byte[] { 0xFF, 0 })]
    public void A_step_takes_as_few_bytes_as_it_needs(int flag, int size, int written, byte[] step)
    {
        FontFace face = Load(new TransformedGlyf().Simple([1], [(flag | 0x80, [(byte)size])]).Font());

        Assert.Equal((byte[])[(byte)written, .. step], Table(face, "glyf")[14..][..(1 + step.Length)]);
    }

    // A flag repeats at most 255 times after itself.
    [Theory]
    [InlineData(1, new byte[] { 0x31 })]
    [InlineData(2, new byte[] { 0x39, 1 })]
    [InlineData(3, new byte[] { 0x39, 2 })]
    [InlineData(256, new byte[] { 0x39, 255 })]
    [InlineData(257, new byte[] { 0x39, 255, 0x31 })]
    [InlineData(258, new byte[] { 0x39, 255, 0x39, 1 })]
    public void Equal_flags_are_written_once(int count, byte[] flags)
    {
        (int, byte[])[] points = [.. Enumerable.Repeat((0, (byte[])[0]), count)];
        FontFace face = Load(new TransformedGlyf().Simple([count], points).Font());

        Assert.Equal(flags, Table(face, "glyf")[14..][..flags.Length]);
        Assert.Equal(count, face.Sfnt.TrueType!.Read(0, new GlyphWork(FontLimits.Default, Token)).Points.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Offsets_are_written_in_the_width_the_font_asks_for(bool isLong)
    {
        FontFace face = Load(
            new TransformedGlyf { IsLong = isLong }
                .Simple([1], [RightAndUp])
                .Empty()
                .Font()
        );

        Assert.Equal(isLong ? [.. Long(0), .. Long(20), .. Long(20)] : Words(0, 10, 10), Table(face, "loca"));
        Assert.Equal(20, Table(face, "glyf").Length);
    }

    // Glyphs are padded to four bytes, so a short offset can name one only as far as 131,068.
    [Theory]
    [InlineData(65_535, 65_499, true)]
    [InlineData(65_535, 65_500, false)]
    public void An_outline_past_the_short_offsets_is_malformed(int first, int second, bool isSound)
    {
        TransformedGlyf glyphs = new TransformedGlyf()
            .Simple([1], [RightAndUp], new byte[first])
            .Simple([1], [RightAndUp], new byte[second]);
        Woff2Entry[] tables = glyphs.Font(length: 140_000);

        if (isSound)
            Assert.Equal(131_068, Table(Load(tables), "glyf").Length);
        else
            Refused(tables);
    }

    // The offset of its end would wrap to one that looks right.
    [Fact]
    public void One_outline_past_the_short_offsets_is_malformed()
    {
        (int, byte[])[] points = [.. Enumerable.Repeat((127, new byte[] { 1, 0, 1, 0 }), 20_000)];

        Refused(new TransformedGlyf().Simple([20_000], points, new byte[65_535]).Font(length: 200_000));
        Assert.NotNull(
            Load(
                new TransformedGlyf { IsLong = true }
                    .Simple([20_000], points, new byte[65_535])
                    .Font()
            )
        );
    }

    // What the packer says of the glyf table's length is only a hint.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(60)]
    [InlineData(1_000)]
    [InlineData(int.MaxValue)]
    public void A_wrong_length_of_the_outlines_does_not_matter(int declared)
    {
        TransformedGlyf glyphs = new();
        for (int i = 0; i < 50; i++)
            glyphs.Simple([3], [RightAndUp, RightAndUp, RightAndUp], [(byte)i]);
        byte[] expected = Table(Load(glyphs.Font()), "glyf");
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        FontFace face;
        try
        {
            face = Load(glyphs.Font(length: declared));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal(expected, Table(face, "glyf"));
        // The streams of each of these glyphs, which take 24 bytes, can hold 33.
        Assert.InRange(largest, expected.Length, 50 * 33);
    }

    [Fact]
    public void Buffers_do_not_grow_glyph_by_glyph()
    {
        TransformedGlyf glyphs = new() { IsLong = true };
        for (int i = 1; i <= 300; i++)
            glyphs.Simple([i], [.. Enumerable.Repeat(RightAndUp, i)]);
        byte[] packed = new Woff2Builder { Tables = glyphs.Font(length: 0) }.Build();
        int requests = 0;
        AllocationHook.Requested = _ => requests++;
        try
        {
            Assert.Single(FontFile.Load(packed, cancellationToken: Token).Faces);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requests, 1, 80);
    }

    [Fact]
    public void A_count_of_glyphs_does_not_decide_what_is_asked_for()
    {
        var glyphs = new TransformedGlyf { Count = 8_000 };
        byte[] packed = new Woff2Builder { Tables = glyphs.Font(metrics: 2) }.Build();
        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            Assert.Throws<MalformedFileException>(() => FontFile.Load(packed));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Contains(glyphs.Build().Length, requested);
        Assert.DoesNotContain(glyphs.LocaLength, requested);
    }

    // Side bearings that equal the left edge are left out: those beside an advance, those without one, or both.
    [Theory]
    [InlineData(1, new int[] { 600, 601, 33 })]
    [InlineData(2, new int[] { 600, 601, 31, 32 })]
    [InlineData(3, new int[] { 600, 601 })]
    public void Side_bearings_come_from_the_left_edges(int flags, int[] held)
    {
        TransformedGlyf glyphs = new TransformedGlyf()
            .Simple([1], [(13, [5])])
            .Empty()
            .Composite(Part(Offsets, 0, 5, 6), [-9, 2, 3, 4]);
        FontFace face = Load(glyphs.Font(metrics: 2, hmtx: [(byte)flags, .. Words(held)]));

        int[] bearings = flags switch
        {
            1 => [261, 0, 33],
            2 => [31, 32, -9],
            _ => [261, 0, -9],
        };
        Assert.Equal(Words(600, bearings[0], 601, bearings[1], bearings[2]), Table(face, "hmtx"));
    }

    [Theory]
    [InlineData(0, 3)] // leaves nothing out
    [InlineData(4, 3)] // an unknown flag
    [InlineData(7, 3)]
    [InlineData(3, 4)] // more metrics than glyphs
    public void Impossible_transformed_metrics_are_malformed(int flags, int metrics)
    {
        byte[] hmtx = [(byte)flags, .. Words([.. Enumerable.Range(0, 2 * metrics)])];

        Assert.NotNull(Load(Sound().Font(hmtx: [3, .. Words(1, 2, 3)])));
        Refused(Sound().Font(metrics: metrics, hmtx: hmtx));
    }

    [Theory]
    [InlineData(1, 2, 6)]
    [InlineData(2, 2, 8)]
    [InlineData(3, 2, 4)]
    public void Transformed_metrics_cut_short_are_malformed(int flags, int metrics, int length)
    {
        byte[] hmtx = [(byte)flags, .. new byte[length]];

        Assert.NotNull(Load(Sound().Font(metrics: metrics, hmtx: hmtx)));
        Refused(Sound().Font(metrics: metrics, hmtx: hmtx[..^1]));
    }

    [Fact]
    public void Transformed_metrics_need_transformed_outlines()
    {
        Woff2Entry[] plain = Plain(new SfntBuilder().Build());

        Refused([.. plain.Select(table => table.Tag == "hmtx" ? new Woff2Entry("hmtx", [3, 0, 1], Version: 1) : table)]);
        Refused([.. Sound().Font(hmtx: [3, .. Words(1, 2, 3)]).Where(table => table.Tag != "hhea")]);
    }

    // Each glyph is right except for what the name says of it.
    [Theory]
    [InlineData("an empty glyph with a box")]
    [InlineData("a composite glyph without a box")]
    [InlineData("a negative count of contours")]
    [InlineData("a first contour without points")]
    [InlineData("more points than contour ends can number")]
    public void An_impossible_glyph_is_malformed(string fault)
    {
        TransformedGlyf glyphs = fault switch
        {
            "an empty glyph with a box" => new TransformedGlyf().Empty(hasBox: true),
            "a composite glyph without a box" => Unboxed(),
            "a negative count of contours" => new TransformedGlyf().Simple(
                [.. Enumerable.Repeat(0, 32_768).Select((_, i) => i == 0 ? 1 : 0)],
                [RightAndUp]
            ),
            "a first contour without points" => new TransformedGlyf().Simple([0, 1], [RightAndUp]),
            _ => new TransformedGlyf().Simple([65_535, 2], [.. Enumerable.Repeat(RightAndUp, 65_537)]),
        };

        Refused(glyphs.Font(length: 400_000));

        // The stream of boxes still holds one that no glyph claims.
        static TransformedGlyf Unboxed()
        {
            TransformedGlyf glyphs = new TransformedGlyf().Composite(Part(Offsets, 0, 5, 6), null);
            glyphs.Boxes.AddRange(new byte[8]);
            return glyphs;
        }
    }

    [Fact]
    public void A_glyph_may_have_as_many_contours_and_points_as_it_can_number()
    {
        int[] contours =
        [
            .. Enumerable
                .Repeat(0, 32_767)
                .Select(
                    (_, i) =>
                        i == 0 ? 65_535
                        : i == 1 ? 1
                        : 0
                ),
        ];
        FontFace face = Load(
            new TransformedGlyf { IsLong = true }
                .Simple(contours, [.. Enumerable.Repeat((0, (byte[])[0]), 65_536)])
                .Font()
        );
        var work = new GlyphWork(new FontLimits { MaxPointsPerGlyph = 65_536 }, Token);

        var glyph = face.Sfnt.TrueType!.Read(0, work);

        Assert.Equal((32_767, 65_536), (glyph.ContourEnds.Length, glyph.Points.Length));
        Assert.Equal(65_535, glyph.ContourEnds[^1]);
    }

    // Each stream of the transformed glyf table, one byte short with everything else right.
    [Theory]
    [InlineData("contours")]
    [InlineData("points")]
    [InlineData("flags")]
    [InlineData("coordinates")]
    [InlineData("components")]
    [InlineData("boxes")]
    [InlineData("instructions")]
    public void A_stream_cut_short_is_malformed(string name)
    {
        TransformedGlyf glyphs = Sound();
        Assert.NotNull(Load(glyphs.Font()));
        List<byte> stream = name switch
        {
            "contours" => glyphs.Contours,
            "points" => glyphs.Points,
            "flags" => glyphs.Flags,
            "coordinates" => glyphs.Coordinates,
            "components" => glyphs.Components,
            "boxes" => glyphs.Boxes,
            _ => glyphs.Instructions,
        };
        stream.RemoveAt(stream.Count - 1);

        Refused(glyphs.Font());
    }

    // The bitmap that says which glyphs overlap comes last and can end too early, as can the header and the streams.
    [Fact]
    public void Every_cut_of_the_transformed_outlines_is_malformed()
    {
        TransformedGlyf glyphs = Sound();
        glyphs.HasOverlaps = true;
        Woff2Entry[] tables = glyphs.Font();
        Assert.NotNull(Load(tables));
        int glyf = Array.FindIndex(tables, table => table.Tag == "glyf");
        Woff2Entry whole = tables[glyf];

        for (int length = 0; length < whole.Data.Length; length++)
        {
            tables[glyf] = whole with { Data = whole.Data[..length] };
            Refused(tables);
        }
    }

    // A stream whose length passes 31 bits must not wrap.
    [Fact]
    public void A_stream_longer_than_the_table_is_malformed()
    {
        Woff2Entry[] tables = Sound().Font();
        byte[] glyf = tables.Single(table => table.Tag == "glyf").Data;
        for (int stream = 0; stream < 7; stream++)
        {
            byte[] kept = glyf[(8 + (4 * stream))..][..4];
            Long(0x80000000).CopyTo(glyf, 8 + (4 * stream));
            Refused(tables);
            kept.CopyTo(glyf, 8 + (4 * stream));
        }

        Assert.NotNull(Load(tables));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-2)]
    public void The_glyph_offsets_declare_their_own_length(int change)
    {
        Refused(Change(Sound().Font(), "loca", table => table with { Length = table.Length + change }));
    }

    [Fact]
    public void Outlines_and_their_offsets_come_together()
    {
        Woff2Entry[] transformed = Sound().Font();
        Woff2Entry[] plain = Plain(new SfntBuilder().Build());

        foreach (Woff2Entry[] tables in (Woff2Entry[][])[transformed, plain])
        {
            Refused([.. tables.Where(table => table.Tag != "glyf")]);
            Refused([.. tables.Where(table => table.Tag != "loca")]);
        }

        Refused(Change(transformed, "loca", _ => new Woff2Entry("loca", Words(0, 0, 0, 0), Version: 3)));
        Refused(Change(plain, "loca", _ => new Woff2Entry("loca", [], Length: 6)));
        // Elsewhere in the directory is no fault in a font of its own.
        Assert.NotNull(
            Load([.. transformed.Where(table => table.Tag == "loca"), .. transformed.Where(table => table.Tag != "loca")])
        );
    }

    // The table is what the version that is known would have it be.
    [Theory]
    [InlineData("glyf", 1)]
    [InlineData("glyf", 2)]
    [InlineData("loca", 1)]
    [InlineData("loca", 2)]
    [InlineData("hmtx", 2)]
    [InlineData("hmtx", 3)]
    [InlineData("head", 1)]
    [InlineData("name", 3)]
    public void An_unknown_transformation_is_malformed(string tag, int version)
    {
        bool isPlain = tag is "glyf" or "loca" or "head" or "name";
        Woff2Entry[] tables = isPlain
            ? Plain(new SfntBuilder().Set("name", Names()).Build())
            : Sound().Font(hmtx: [3, .. Words(1, 2, 3)]);
        Assert.NotNull(Load(tables));

        Refused(
            Change(
                tables,
                tag,
                table =>
                    table with
                    {
                        Version = version,
                        Lengths = isPlain
                            ? Base128(table.Data.Length)
                            : [.. Base128(table.Length!.Value), .. Base128(table.Data.Length)],
                    }
            )
        );
    }

    [Fact]
    public void Transformed_offsets_hold_no_bytes()
    {
        Refused(Change(Sound().Font(), "loca", table => table with { Data = new byte[4] }));
    }

    // Every way to write the length that is not its shortest, and each adds up to the right one if it is let through.
    [Theory]
    [InlineData(new byte[] { 0x80, 0x36 })] // starts with zeros
    [InlineData(new byte[] { 0x90, 0x80, 0x80, 0x80, 0x36 })] // passes 32 bits
    [InlineData(new byte[] { 0xA0, 0x80, 0x80, 0x80, 0x80, 0x36 })] // takes six bytes
    public void A_length_has_one_way_to_be_written(byte[] lengths)
    {
        Woff2Entry[] tables = Plain(new SfntBuilder().Build());
        Assert.Equal((54, 0x36), (tables[0].Data.Length, Base128(54)[0]));

        Refused(Change(tables, "head", table => table with { Lengths = lengths }));
    }

    [Fact]
    public void A_table_named_twice_is_malformed()
    {
        Refused(Plain(new SfntBuilder().Set("name", Names()).Add("name", Names()).Build()));
    }

    // The second table is transformed and the first is not, or the other way round.
    [Theory]
    [InlineData("glyf")]
    [InlineData("loca")]
    public void Outlines_named_twice_are_malformed(string tag)
    {
        Woff2Entry[] transformed = Sound().Font();
        Woff2Entry[] plain = Plain(new SfntBuilder().Build());

        Refused([.. plain, .. transformed.Where(table => table.Tag == tag)]);
        Refused([.. transformed, .. plain.Where(table => table.Tag == tag)]);
    }

    // Every field the header and the blocks must agree on, one step off.
    [Theory]
    [InlineData(8, 1)] // the file's length
    [InlineData(8, -1)]
    [InlineData(12, 0x10000)] // the count of tables
    [InlineData(12, -0x10000)]
    [InlineData(20, 4)] // the stream's length
    [InlineData(20, -4)]
    [InlineData(20, 0x7FFFFF00)]
    [InlineData(28, 4)] // the metadata's place and length
    [InlineData(28, -4)]
    [InlineData(32, 4)]
    [InlineData(32, -4)]
    [InlineData(40, 4)] // the private data's
    [InlineData(40, -4)]
    [InlineData(44, 1)]
    [InlineData(44, -4)]
    public void Fields_that_do_not_add_up_are_malformed(int field, int change)
    {
        byte[] packed = new Woff2Builder
        {
            Tables = Sound().Font(),
            Metadata = [1, 2, 3, 4, 5, 6, 7],
            PrivateData = [1, 2, 3, 4, 5],
        }.Build();
        Assert.Single(FontFile.Load(packed, cancellationToken: Token).Faces);

        Span<byte> value = packed.AsSpan(field);
        BinaryPrimitives.WriteInt32BigEndian(value, BinaryPrimitives.ReadInt32BigEndian(value) + change);

        Assert.Throws<MalformedFileException>(() => FontFile.Load(packed, cancellationToken: Token));
        using IByteSource source = ByteSource.FromMemory(packed);
        Assert.Throws<MalformedFileException>(() => FontFile.ReadInfo(source, new FontLoadOptions(), Token));
    }

    [Fact]
    public void A_head_table_too_short_for_its_checksum_is_malformed()
    {
        Refused(Change(Sound().Font(), "head", table => table with { Data = table.Data[..11] }));
    }

    [Fact]
    public void A_file_has_at_least_one_table()
    {
        Refused([]);
    }

    // A WOFF2 font and a signature no one knows.
    [Theory]
    [InlineData("wOF2")]
    [InlineData("abcd")]
    public void Only_an_sfnt_font_is_unpacked(string flavor)
    {
        byte[] packed = new Woff2Builder { Tables = Sound().Font(), Flavor = flavor }.Build();

        Assert.Throws<UnsupportedFormatException>(() => FontFile.Load(packed));
    }

    [Fact]
    public void Every_cut_is_malformed()
    {
        byte[] packed = new Woff2Builder { Tables = Sound().Font() }.Build();

        for (int length = 4; length < packed.Length; length++)
        {
            byte[] cut = packed[..length];
            Assert.Throws<MalformedFileException>(() => FontFile.Load(cut));
            if (length < 12)
                continue;
            // The header may agree with the cut.
            BinaryPrimitives.WriteInt32BigEndian(cut.AsSpan(8), length);
            Assert.Throws<MalformedFileException>(() => FontFile.Load(cut));
        }
    }

    // The stream holds one byte too few or too many, or ends before Brotli says it is over.
    [Fact]
    public void The_stream_holds_the_tables_and_no_more()
    {
        Woff2Entry[] tables = Sound().Font();
        Assert.NotNull(Load(tables));

        Assert.Throws<MalformedFileException>(() => Load(tables, data => Pack(data[..^1])));
        Assert.Throws<MalformedFileException>(() => Load(tables, data => Pack([.. data, 0])));
        Assert.Throws<MalformedFileException>(() => Load(tables, data => Pack(data)[..^1]));
        Assert.Throws<MalformedFileException>(() => Load(tables, _ => []));
        Assert.Throws<MalformedFileException>(() => Load(tables, data => data));
        // What follows the end of the stream is not looked at, as Google's decoder has it.
        Assert.NotNull(Load(tables, data => [.. Pack(data), 1, 2, 3]));
    }

    // The stream is padded to four bytes even at the end of the file. Of four lengths in a row one needs no padding.
    [Fact]
    public void The_stream_is_padded()
    {
        int padded = 0;
        for (int more = 1; more <= 4; more++)
        {
            byte[] rest = [.. Enumerable.Repeat((byte)0xEE, more)];
            byte[] packed = new Woff2Builder { Tables = Sound().Font(), Compress = data => [.. Pack(data), .. rest] }.Build();
            Assert.Single(FontFile.Load(packed, cancellationToken: Token).Faces);
            byte[] bare = packed[..(Array.LastIndexOf(packed, (byte)0xEE) + 1)];
            if (bare.Length == packed.Length)
                continue;

            BinaryPrimitives.WriteInt32BigEndian(bare.AsSpan(8), bare.Length);
            Assert.Throws<MalformedFileException>(() => FontFile.Load(bare));
            padded++;
        }

        Assert.Equal(3, padded);
    }

    [Fact]
    public void A_collection_shares_what_its_members_both_name()
    {
        Woff2Entry[] shared = Sound().Font(hmtx: [3, .. Words(600, 601, 602)]);
        Woff2Entry[] tables = [.. shared, new("name", Names((3, 1, 0x0409, 1, Utf16("Other")))), new("GSUB", Filler)];
        byte[] members = [2, .. Member(0, 1, 2, 3, 4, 5, 6), .. Member(8, 7, 5, 4, 3, 2, 1, 0)];
        byte[] packed = new Woff2Builder { Tables = tables, Collection = members }.Build();

        FontFile font = FontFile.Load(packed, cancellationToken: Token);
        using IByteSource source = ByteSource.FromMemory(packed);
        IReadOnlyList<FontInfo> infos = FontFile.ReadInfo(source, new FontLoadOptions(), Token);

        Assert.Equal(["Family", "Other"], font.Faces.Select(face => face.Names.Family));
        Assert.Equal(["Family", "Other"], infos.Select(info => info.Names.Family));
        Assert.Equal([7, 8], font.Faces.Select(face => face.Sfnt.Tables.Length));
        // What is parsed is shared by the tables' records.
        Assert.Equal(
            ["glyf", "head", "hhea", "hmtx", "loca", "maxp"],
            font.Faces[0].Sfnt.Tables.ToArray().Intersect(font.Faces[1].Sfnt.Tables.ToArray()).Select(r => SfntTag.ToText(r.Tag))
        );

        // The last member's directory has another name table and a GSUB one, so its checksum is not the first one's.
        FontFile alone = FontFile.Load(
            new Woff2Builder { Tables = tables, Collection = [1, .. Member(0, 1, 2, 3, 4, 5, 6)] }.Build(),
            cancellationToken: Token
        );
        Assert.NotEqual(Table(alone.Faces[0], "head"), Table(font.Faces[0], "head"));
    }

    // The same transformed table gives each member metrics for its own outlines and its own count of them.
    [Fact]
    public void Members_rebuild_shared_metrics_for_their_own_outlines()
    {
        Woff2Entry[] first = new TransformedGlyf()
            .Simple([1], [(13, [5])])
            .Empty()
            .Font(metrics: 2, hmtx: [3, .. Words(600, 601)]);
        Woff2Entry[] second = new TransformedGlyf().Simple([1], [(13, [6])]).Empty().Font();
        Woff2Entry[] tables = [.. first, .. second[4..6], new("hhea", Header(800, -200, 90, 1))];
        // The second member has other outlines, the third another count of metrics.
        byte[] members = [3, .. Member(0, 1, 2, 3, 4, 5, 6), .. Member(0, 1, 2, 3, 7, 8, 6), .. Member(0, 1, 9, 3, 4, 5, 6)];

        FontFile font = FontFile.Load(
            new Woff2Builder { Tables = tables, Collection = members }.Build(),
            cancellationToken: Token
        );

        Assert.Equal(
            [Words(600, 261, 601, 0), Words(600, 262, 601, 0), Words(600, 261, 0)],
            font.Faces.Select(face => Table(face, "hmtx"))
        );
    }

    [Theory]
    [InlineData(0x00010000)]
    [InlineData(0x00020000)]
    public void Both_versions_of_collections_are_read(int version)
    {
        byte[] member = Member(0, 1, 2, 3, 4, 5, 6);
        var builder = new Woff2Builder
        {
            Tables = Sound().Font(),
            Collection = [1, .. member],
            CollectionVersion = version,
        };

        FontFace face = Assert.Single(FontFile.Load(builder.Build(), cancellationToken: Token).Faces);
        // Each of the seven tables lies further back than alone, behind a header of 16 bytes, or 28 in version 2.
        int shift = version == 0x00010000 ? 16 : 28;
        Assert.Equal(Adjustment(Load(Sound().Font())) - (uint)(7 * shift), Adjustment(face));
        builder = new Woff2Builder
        {
            Tables = Sound().Font(),
            Collection = [1, .. member],
            CollectionVersion = version + 1,
        };
        Assert.Throws<UnsupportedFormatException>(() => FontFile.Load(builder.Build()));

        static uint Adjustment(FontFace face) => BinaryPrimitives.ReadUInt32BigEndian(Table(face, "head").AsSpan(8));
    }

    // A count and a place may take one, two or three bytes.
    [Theory]
    [InlineData(new byte[] { 253, 0, 7 })]
    [InlineData(new byte[] { 7 })]
    public void A_number_may_be_written_in_more_bytes_than_it_needs(byte[] count)
    {
        byte[] members = [253, 0, 1, .. count, 0, 1, 0, 0, 0, 1, 253, 0, 2, 3, 4, 5, 6];

        Assert.Single(LoadCollection(Sound().Font(), members).Faces);
    }

    [Theory]
    [InlineData(252)]
    [InlineData(253)]
    [InlineData(505)]
    [InlineData(506)]
    [InlineData(761)]
    [InlineData(762)]
    public void A_count_of_points_is_read_in_each_of_its_forms(int count)
    {
        (int, byte[])[] points = [.. Enumerable.Repeat((0, (byte[])[0]), count)];

        FontFace face = Load(new TransformedGlyf().Simple([count], points).Font());

        Assert.Equal(count, face.Sfnt.TrueType!.Read(0, new GlyphWork(FontLimits.Default, Token)).Points.Length);
    }

    [Fact]
    public void Impossible_collections_are_malformed()
    {
        Woff2Entry[] tables = Sound().Font();
        byte[] member = Member(0, 1, 2, 3, 4, 5, 6);
        Assert.Single(LoadCollection(tables, [1, .. member]).Faces);

        // No member, more than there are bytes for, and one that is missing.
        foreach (
            byte[] members in (byte[][])
                [
                    [0],
                    [200, .. member],
                    [2, .. member],
                ]
        )
            Assert.Throws<MalformedFileException>(() => LoadCollection(tables, members));
        // A signature that is not a font's, a table past the last one, one named twice, and a count past the end.
        byte[][] damaged =
        [
            [7, 0, 2, .. member[3..]],
            [.. member[..^1], 7],
            [8, .. member[1..], 6],
            [250, .. member[1..]],
        ];
        foreach (byte[] one in damaged)
            Assert.Throws<MalformedFileException>(() => LoadCollection(tables, [1, .. one]));
        // The offsets lie before the outlines, or not right after them.
        foreach (
            int[] order in (int[][])
                [
                    [0, 1, 2, 3, 5, 4, 6],
                    [0, 1, 2, 3, 4, 6, 5],
                ]
        )
        {
            byte[] places = Member([.. Enumerable.Range(0, 7).Select(place => Array.IndexOf(order, place))]);
            Assert.Throws<MalformedFileException>(() => LoadCollection([.. order.Select(i => tables[i])], [1, .. places]));
        }
    }

    // The table that is not asked for lies last and is damaged, which only the load notices.
    [Fact]
    public async Task The_description_unpacks_the_stream_as_far_as_it_needs()
    {
        byte[] noise = new byte[1_000_000];
        new Random(1).NextBytes(noise);
        Woff2Entry[] tables = [.. Sound().Font(), new("GSUB", noise)];
        byte[] packed = new Woff2Builder { Tables = tables }.Build();
        packed.AsSpan(packed.Length - 1_000).Clear();
        int needed = tables[..^1].Sum(table => table.Data.Length);
        int kept = tables.Where(table => table.Tag is "head" or "name").Sum(table => table.Data.Length);
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            using IByteSource source = ByteSource.FromMemory(packed);
            var limits = new FontLimits { MaxDecompressedBytes = needed + 100 };
            FontInfo info = Assert.Single(FontFile.ReadInfo(source, new FontLoadOptions { Limits = limits }, Token));
            Assert.Equal("Family", info.Names.Family);
            limits = new FontLimits { MaxDecompressedBytes = needed - 1 };
            Assert.Throws<ImageLimitExceededException>(() =>
                FontFile.ReadInfo(source, new FontLoadOptions { Limits = limits }, Token)
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        // Two reads, each of the directory's reach, one piece of the stream and the tables that are kept.
        Assert.InRange(requested, 2 * 65_536, 2 * (65_536 + 20_000 + kept));
        Assert.Throws<MalformedFileException>(() => FontFile.Load(packed, cancellationToken: Token));
        Assert.Equal("Family", Assert.Single(await Describe(packed)).Names.Family);
    }

    // A skipped table longer than the piece it is passed over in.
    [Fact]
    public void The_description_passes_over_long_tables()
    {
        Woff2Entry[] tables = [new("GSUB", new byte[200_001]), .. Sound().Font()];

        using IByteSource source = ByteSource.FromMemory(new Woff2Builder { Tables = tables }.Build());
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Equal("Family", Assert.Single(FontFile.ReadInfo(source, new FontLoadOptions(), Token)).Names.Family);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(largest, 1, 200_000);
    }

    [Fact]
    public void A_font_without_tables_to_describe_is_not_unpacked()
    {
        byte[] packed = new Woff2Builder { Tables = [new("glyf", [1], Version: 3)], Compress = _ => [0xFF] }.Build();
        using IByteSource source = ByteSource.FromMemory(packed);

        MalformedFileException failure = Assert.Throws<MalformedFileException>(() =>
            FontFile.ReadInfo(source, new FontLoadOptions(), Token)
        );

        Assert.Contains("head", failure.Message, StringComparison.Ordinal);
    }

    // The stream, the rebuilt outlines, their offsets and the rebuilt metrics, each charged before it is asked for.
    [Fact]
    public void The_unpacked_and_rebuilt_bytes_share_one_budget()
    {
        TransformedGlyf glyphs = Sound();
        byte[] hmtx = [3, .. Words(600, 601, 602)];
        int rebuilt = Table(Load(glyphs.Font()), "glyf").Length;
        Woff2Entry[] tables = [.. glyphs.Font(length: rebuilt, hmtx: hmtx).Where(table => table.Tag != "name")];
        byte[] packed = new Woff2Builder { Tables = tables }.Build();
        int total = tables.Sum(table => table.Data.Length) + rebuilt + glyphs.LocaLength + 12;

        Assert.Single(FontFile.Load(packed, Limits(total), Token).Faces);
        Assert.Throws<ImageLimitExceededException>(() => FontFile.Load(packed, Limits(total - 1), Token));
        int count = tables.Length;
        Assert.Single(FontFile.Load(packed, new() { Limits = new FontLimits { MaxTables = count } }, Token).Faces);
        Assert.Throws<ImageLimitExceededException>(() =>
            FontFile.Load(packed, new() { Limits = new FontLimits { MaxTables = count - 1 } }, Token)
        );

        static FontLoadOptions Limits(int bytes) => new() { Limits = new FontLimits { MaxDecompressedBytes = bytes } };
    }

    // A short file may declare a great table, which is refused before its memory is asked for.
    [Fact]
    public void A_table_past_the_budget_is_not_asked_for()
    {
        Woff2Entry[] tables = [.. Sound().Font(), new("GSUB", [], Lengths: Base128(int.MaxValue))];
        byte[] packed = new Woff2Builder { Tables = tables }.Build();
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => FontFile.Load(packed, cancellationToken: Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(largest, 1, packed.Length);
    }

    [Fact]
    public void Faces_and_the_tables_of_each_are_capped()
    {
        Woff2Entry[] tables = Sound().Font();
        byte[] member = Member(0, 1, 2, 3, 4, 5, 6);
        byte[] packed = new Woff2Builder
        {
            Tables = [.. tables, new("GSUB", [])],
            Collection = [2, .. member, .. member],
        }.Build();

        Assert.Equal(2, Load(new FontLimits { MaxFaces = 2, MaxTables = 7 }).Faces.Count);
        Assert.Throws<ImageLimitExceededException>(() => Load(new FontLimits { MaxFaces = 1 }));
        Assert.Throws<ImageLimitExceededException>(() => Load(new FontLimits { MaxTables = 6 }));

        // The directory is capped before it is read, by as many tables as the faces may hold.
        byte[] spare = new Woff2Builder { Tables = [.. tables, new("GSUB", [])], Collection = [1, .. member] }.Build();
        Assert.Throws<ImageLimitExceededException>(() =>
            FontFile.Load(
                spare,
                new FontLoadOptions
                {
                    Limits = new FontLimits { MaxFaces = 1, MaxTables = 7 },
                },
                Token
            )
        );

        FontFile Load(FontLimits limits) => FontFile.Load(packed, new FontLoadOptions { Limits = limits }, Token);
    }

    // Counts that the file has no bytes for: of tables in the directory, and of those one face names.
    [Theory]
    [InlineData(12, ushort.MaxValue)]
    [InlineData(-1, 1_000)]
    public void Counts_do_not_decide_what_is_asked_for(int field, int count)
    {
        byte[] members = [1, 253, .. Words(field < 0 ? count : 1), 0, 1, 0, 0, 0];
        byte[] packed = new Woff2Builder { Tables = Sound().Font(), Collection = members }.Build();
        if (field >= 0)
            BinaryPrimitives.WriteUInt16BigEndian(packed.AsSpan(field), (ushort)count);
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<MalformedFileException>(() => FontFile.Load(packed, cancellationToken: Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(largest, 1, packed.Length);
    }

    // What follows the buffer at whose request the load is cancelled is damaged, and is not looked at any more.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cancelled_token_stops_the_unpacking_and_the_rebuilding(bool isRebuilding)
    {
        TransformedGlyf glyphs = Sound().Empty(hasBox: true);
        Woff2Entry[] tables = [.. glyphs.Font(length: 77), new("GSUB", new byte[2_000_000])];
        byte[] packed = new Woff2Builder { Tables = tables, Compress = data => Pack(isRebuilding ? data : data[..^1]) }.Build();
        Assert.Throws<MalformedFileException>(() => FontFile.Load(packed, cancellationToken: Token));
        long last = isRebuilding ? glyphs.LocaLength : 2_000_000;
        using var source = new CancellationTokenSource();
        AllocationHook.Requested = bytes =>
        {
            if (bytes == last)
                source.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => FontFile.Load(packed, cancellationToken: source.Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Damaged_fonts_fail_in_the_expected_ways()
    {
        FontCorpusCase row = FontCorpus.Case("small-sans-woff2");
        FontCorpus.Require(row);
        byte[] sound = FontCorpus.Read(row.File);
        Woff2Entry[] tables = Sound().Font(hmtx: [1, .. Words(600, 601, 602)]);
        var random = new Random(20261215);
        (int loaded, int refused) = (0, 0);
        for (int round = 0; round < 6_000; round++)
        {
            byte[] damaged;
            if (round % 2 == 0)
            {
                // The header and the directory get half of the damage.
                damaged = [.. sound];
                Damage(damaged.AsSpan(4, random.Next(2) == 0 ? 120 : damaged.Length - 4));
            }
            else
            {
                // Damage inside the stream, which is packed again.
                damaged = new Woff2Builder
                {
                    Tables = tables,
                    Compress = data =>
                    {
                        Damage(data);
                        return Pack(data);
                    },
                }.Build();
            }

            using IByteSource source = ByteSource.FromMemory(damaged);
            foreach (Action read in (Action[])[() => FontFile.Load(damaged), () => FontFile.ReadInfo(source, new(), Token)])
            {
                try
                {
                    read();
                    loaded++;
                }
                catch (FileFormatException e)
                    when (e is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException)
                {
                    refused++;
                }
            }
        }

        Assert.InRange(loaded, 1_000, int.MaxValue);
        Assert.InRange(refused, 1_000, int.MaxValue);

        void Damage(Span<byte> data)
        {
            for (int i = random.Next(3); i >= 0; i--)
                data[random.Next(data.Length)] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));
        }
    }

    private static FontFace Load(IReadOnlyList<Woff2Entry> tables, Func<byte[], byte[]>? compress = null) =>
        Assert.Single(
            FontFile
                .Load(new Woff2Builder { Tables = tables, Compress = compress ?? Pack }.Build(), cancellationToken: Token)
                .Faces
        );

    private static FontFile LoadCollection(IReadOnlyList<Woff2Entry> tables, byte[] members) =>
        FontFile.Load(new Woff2Builder { Tables = tables, Collection = members }.Build(), cancellationToken: Token);

    private static void Refused(IReadOnlyList<Woff2Entry> tables) =>
        Assert.Throws<MalformedFileException>(() => FontFile.Load(new Woff2Builder { Tables = tables }.Build()));

    private static Woff2Entry[] Change(Woff2Entry[] tables, string tag, Func<Woff2Entry, Woff2Entry> change) =>
        [.. tables.Select(table => table.Tag == tag ? change(table) : table)];

    private static async Task<IReadOnlyList<FontInfo>> Describe(byte[] packed)
    {
        using IByteSource source = ByteSource.FromMemory(packed);
        return await FontFile.ReadInfoAsync(source, cancellationToken: Token);
    }

    private static byte[] Table(FontFace face, string tag)
    {
        Assert.True(face.TryGetTable(tag, out ReadOnlyMemory<byte> table), $"no {tag} table");
        return table.ToArray();
    }
}
