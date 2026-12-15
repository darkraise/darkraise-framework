using System.Globalization;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.TrueType;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

public sealed class TrueTypeOutlineTests
{
    private const int Words16 = 0x0001;
    private const int Offsets = 0x0002;
    private const int Scale = 0x0008;
    private const int TwoByTwo = 0x0080;
    private const int Instructions = 0x0100;
    private const int MyMetrics = 0x0200;
    private const int ScaledOffset = 0x0800;
    private const int UnscaledOffset = 0x1000;

    private static readonly byte[] Triangle = Simple([2], (10, 0, true), (110, 0, true), (60, 100, true));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Every way a contour can begin: on a point, before one, with none at all, and with a single point.
    [Theory]
    [InlineData("0,0,1 10,0,1 10,10,1", "M 0 0 L 10 0 L 10 10 Z")]
    [InlineData("0,0,0 10,0,1 10,10,1", "M 10 0 L 10 10 Q 0 0 10 0 Z")]
    [InlineData("0,0,1 10,0,0 10,10,0", "M 0 0 Q 10 0 10 5 Q 10 10 0 0 Z")]
    [InlineData("0,0,0 10,0,0 10,11,0", "M 5 5.5 Q 0 0 5 0 Q 10 0 10 5.5 Q 10 11 5 5.5 Z")]
    [InlineData("3,4,1", "M 3 4 Z")]
    [InlineData("3,4,0", "M 3 4 Q 3 4 3 4 Z")]
    public void A_contour_starts_on_the_curve(string points, string expected)
    {
        (int, int, bool)[] contour =
        [
            .. points
                .Split(' ')
                .Select(point => point.Split(','))
                .Select(point =>
                    (
                        int.Parse(point[0], CultureInfo.InvariantCulture),
                        int.Parse(point[1], CultureInfo.InvariantCulture),
                        point[2] == "1"
                    )
                ),
        ];

        Assert.Equal(expected, Outline(Load(Simple([contour.Length - 1], contour)), 0).Text);
    }

    [Fact]
    public void The_box_holds_the_control_points()
    {
        (string _, FontBounds? box) = Outline(Load(Simple([2], (0, 0, true), (50, -80, false), (100, 0, true))), 0);

        Assert.Equal(new FontBounds(0, -80, 100, 0), box);
    }

    [Fact]
    public void A_contour_that_ends_where_the_last_did_is_empty()
    {
        byte[] glyph = Simple([1, 1, 2], (0, 0, true), (5, 5, true), (9, 9, true));

        Assert.Equal("M 0 0 L 5 5 Z M 9 9 Z", Outline(Load(glyph), 0).Text);
    }

    // Flags: on-curve with a positive short x and a repeated y, twice; a negative short x and y; long deltas.
    [Fact]
    public void Packed_flags_and_coordinates_unpack()
    {
        byte[] glyph =
        [
            .. Words(1, 0, 0, 0, 0, 3, 2),
            0xAA, // two bytes of instructions
            0xBB,
            0x01 | 0x02 | 0x10 | 0x20 | 0x08,
            1,
            0x01 | 0x02 | 0x04,
            0x01,
            7,
            8,
            20,
            .. Words(-1000),
            30,
            .. Words(2000),
        ];
        FontFace face = Load(glyph);

        Assert.Equal("M 7 0 L 15 0 L -5 -30 L -1005 1970 Z", Outline(face, 0).Text);
        Assert.Equal([0xAA, 0xBB], Read(face, 0).Instructions.ToArray());
    }

    [Fact]
    public void A_glyph_without_data_has_no_outline()
    {
        FontFace face = Load([], Triangle, Words(0, 1, 2, 3, 4));

        Assert.Equal(("", null), Outline(face, 0));
        Assert.Equal(("", null), Outline(face, 2));
        Assert.Equal(("", null), Outline(face, 3));
        Assert.Equal(("", null), Outline(face, ushort.MaxValue));
        Assert.NotNull(Outline(face, 1).Box);
    }

    [Fact]
    public void Long_glyph_offsets_are_read()
    {
        byte[] font = new SfntBuilder()
            .Glyphs(Triangle, [], Triangle)
            .Set("head", Head(offsetFormat: 1))
            .Set("glyf", [.. Triangle, .. Triangle])
            .Set("loca", [.. Long(0), .. Long(Triangle.Length), .. Long(Triangle.Length), .. Long(2 * Triangle.Length)])
            .Build();
        FontFace face = FontFile.Load(font, cancellationToken: Token).Faces[0];

        Assert.Equal("M 10 0 L 110 0 L 60 100 Z", Outline(face, 0).Text);
        Assert.Equal("", Outline(face, 1).Text);
        Assert.Equal(Outline(face, 0), Outline(face, 2));
    }

    // A side bearing of 30 puts the left edge, written at 10, at 30; a part is moved with the whole only.
    [Fact]
    public void The_side_bearing_places_the_glyph()
    {
        byte[] font = new SfntBuilder()
            .Glyphs(Triangle, Composite(10, Part(Offsets, 0, 0, 0)))
            .Set("hmtx", Words(500, 30, 600, 0))
            .Build();
        FontFace face = FontFile.Load(font, cancellationToken: Token).Faces[0];

        Assert.Equal("M 30 0 L 130 0 L 80 100 Z", Outline(face, 0).Text);
        Assert.Equal("M 0 0 L 100 0 L 50 100 Z", Outline(face, 1).Text);
    }

    [Fact]
    public void A_missing_side_bearing_moves_nothing()
    {
        byte[] font = new SfntBuilder()
            .Glyphs([], Triangle)
            .Set("hhea", Header(800, -200, 90, 1))
            .Set("hmtx", Words(500, 0))
            .Build();
        FontFace face = FontFile.Load(font, cancellationToken: Token).Faces[0];

        Assert.Equal("hmtx", Assert.Single(face.Warnings).Table);
        Assert.Equal("M 10 0 L 110 0 L 60 100 Z", Outline(face, 1).Text);
    }

    // The part's origin and advance replace the composite's; the advance the face answers stays the hmtx table's.
    [Fact]
    public void A_component_can_give_its_metrics()
    {
        byte[] font = new SfntBuilder()
            .Glyphs(
                Triangle,
                Composite(10, Part(Offsets | MyMetrics, 0, 0, 0)),
                Composite(10, Part(Offsets | MyMetrics, 1, 0, 0), Part(Offsets, 0, 100, 0))
            )
            .Set("hmtx", Words(500, 15, 600, 10, 700, 10))
            .Build();
        FontFace face = FontFile.Load(font, cancellationToken: Token).Faces[0];

        Assert.Equal("M 15 0 L 115 0 L 65 100 Z", Outline(face, 1).Text);
        Assert.Equal(500, face.Sfnt.TrueType!.Build(1, Token).Phantoms.Width);
        Assert.Equal(500, face.Sfnt.TrueType!.Build(2, Token).Phantoms.Width);
        Assert.Equal(700, face.DefaultInstance.GetAdvanceWidth(2));
    }

    // The matrix gives x' = -y and y' = -2·x, and the offset is (5, 0).
    [Theory]
    [InlineData(0, "M 5 -20 L 5 -220 L -95 -120 Z")]
    [InlineData(UnscaledOffset, "M 5 -20 L 5 -220 L -95 -120 Z")]
    [InlineData(ScaledOffset | UnscaledOffset, "M 5 -20 L 5 -220 L -95 -120 Z")]
    [InlineData(ScaledOffset, "M 0 -30 L 0 -230 L -100 -130 Z")]
    public void A_component_is_transformed_and_moved(int flags, string expected)
    {
        byte[] part = Part(Offsets | TwoByTwo | flags, 0, 5, 0, 0, -32_768, -16_384, 0);

        Assert.Equal(expected, Outline(Load(Triangle, Composite(0, part)), 1).Text);
    }

    // Point 1 of the second part lands on point 2 of the first. Inside a nested composite the numbers count from that
    // composite's own first point.
    [Fact]
    public void Components_match_points()
    {
        byte[] matched = Composite(10, Part(Offsets, 0, 0, 0), Part(0, 0, 2, 1));
        byte[] doubled = Composite(10, Part(Offsets, 0, 0, 0), Part(Scale, 0, 2, 1, 8_192));
        byte[] nested = Composite(10, Part(Offsets, 0, 0, 50), Part(Offsets | Words16, 1, 1_000, 0));
        FontFace face = Load(Triangle, matched, doubled, nested);

        Assert.Equal("M 10 0 L 110 0 L 60 100 Z M -40 100 L 60 100 L 10 200 Z", Outline(face, 1).Text);
        Assert.Equal("M 10 0 L 110 0 L 60 100 Z M 10 100 L 60 100 L 35 150 Z", Outline(face, 2).Text);
        Assert.Equal(
            "M 10 50 L 110 50 L 60 150 Z M 1010 0 L 1110 0 L 1060 100 Z M 960 100 L 1060 100 L 1010 200 Z",
            Outline(face, 3).Text
        );
    }

    [Fact]
    public void Composite_instructions_follow_the_components()
    {
        byte[] glyph = [.. Composite(0, Part(Offsets | Instructions, 0, 0, 0)), .. Words(3), 1, 2, 3];

        Assert.Equal([1, 2, 3], Read(Load(Triangle, glyph), 1).Instructions.ToArray());
    }

    public static TheoryData<string, byte[]> DamagedGlyphs =>
        new()
        {
            { "a header cut short", [0, 1, 0, 0] },
            { "contour ends cut short", Words(5, 0, 0, 0, 0, 1, 2) },
            { "contours that end backwards", Simple([2, 1], (0, 0, true), (1, 1, true), (2, 2, true)) },
            { "instructions past the end", Words(1, 0, 0, 0, 0, 0, 500, 0) },
            { "flags past the points", [.. Words(1, 0, 0, 0, 0, 1, 0), 0x31 | 0x08, 2, 0, 0] },
            { "no coordinates", [.. Words(1, 0, 0, 0, 0, 1, 0), 0x01, 0x01, 0, 0] },
            { "a component cut short", Words(-1, 0, 0, 0, 0, Words16 | Offsets, 0, 1) },
            { "a component after the last", Words(-1, 0, 0, 0, 0, 0x0020 | Offsets, 0, 0) },
            { "a component the font does not hold", Composite(0, Part(Offsets, 9, 0, 0)) },
            { "itself", Composite(0, Part(Offsets, 1, 0, 0)) },
            { "a match before any point", Composite(0, Part(0, 0, 0, 0)) },
            { "a match past the parent", Composite(0, Part(Offsets, 0, 0, 0), Part(0, 0, 3, 0)) },
            { "a match past the child", Composite(0, Part(Offsets, 0, 0, 0), Part(0, 0, 0, 3)) },
            { "composite instructions past the end", Composite(0, Part(Offsets | Instructions, 0, 0, 0)) },
        };

    [Theory]
    [MemberData(nameof(DamagedGlyphs))]
    public void A_damaged_glyph_is_named_and_sends_nothing(string damage, byte[] glyph)
    {
        FontFace face = Load(Triangle, glyph);
        var sink = new OutlineRecorder();

        MalformedFileException failure = Assert.Throws<MalformedFileException>(() => face.DefaultInstance.GetOutline(1, sink));

        Assert.True(failure.Message.StartsWith("Glyph 1 is damaged: ", StringComparison.Ordinal), $"{damage}: {failure.Message}");
        Assert.Empty(sink.Steps);
        Assert.NotNull(Outline(face, 0).Box);
    }

    public static TheoryData<string, string, byte[]?> DamagedLocations =>
        new()
        {
            { "missing", "loca", null },
            { "one offset short", "loca", Words(0, 0) },
            { "backwards", "loca", Words(0, Triangle.Length / 2, 0) },
            { "past glyf", "loca", Words(0, 0, (Triangle.Length / 2) + 2) },
            { "an unknown format", "head", Head(offsetFormat: 2) },
            { "long offsets in a short table", "head", Head(offsetFormat: 1) },
        };

    [Theory]
    [MemberData(nameof(DamagedLocations))]
    public void Damaged_glyph_offsets_fail_the_load(string damage, string table, byte[]? data)
    {
        SfntBuilder builder = new SfntBuilder().Glyphs(Triangle, []);
        builder = data is null ? builder.Remove(table) : builder.Set(table, data);

        Assert.True(Record.Exception(() => FontFile.Load(builder.Build())) is MalformedFileException, damage);
    }

    // Glyph k is a composite of glyph k - 1, so glyph k nests k levels.
    [Fact]
    public void Nesting_is_capped()
    {
        byte[][] chain = [Triangle, .. Enumerable.Range(0, 17).Select(k => Composite(10, Part(Offsets, k, 0, 0)))];

        Assert.Equal("M 10 0 L 110 0 L 60 100 Z", Outline(Load(chain), 16).Text);
        Assert.Throws<ImageLimitExceededException>(() => Outline(Load(chain), 17));
        Assert.NotNull(Outline(Load(new FontLimits { MaxCompositeDepth = 17 }, chain), 17).Box);
        Assert.Throws<ArgumentOutOfRangeException>(() => new FontLimits { MaxCompositeDepth = 257 });
    }

    [Fact]
    public void Points_are_capped_before_they_are_allocated()
    {
        byte[] many = Repeated(60_000);
        FontFace face = Load(Triangle, many, Composite(0, Part(Offsets, 1, 0, 0), Part(Offsets, 1, 0, 0)), Repeated(65_536));
        Assert.Equal(60_000, Read(face, 1).Points.Length);
        Assert.NotNull(Outline(face, 1).Box);
        Assert.Throws<ImageLimitExceededException>(() => Outline(face, 2));

        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Outline(face, 3));
            FontFace tight = Load(new FontLimits { MaxPointsPerGlyph = 2 }, Triangle);
            Assert.Throws<ImageLimitExceededException>(() => Outline(tight, 0));
            // A glyph that declares the points and does not hold them allocates no more than its contours.
            Assert.Throws<MalformedFileException>(() => Outline(Load(Words(1, 0, 0, 0, 0, 65_000, 0, 0)), 0));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(largest, 1, 1_000);
    }

    // Each of 16 levels names the one below 4 times, and the last names a glyph of 32,767 empty contours: 4^16 visits in
    // under 100 KB.
    [Fact]
    public void Repeated_components_are_capped()
    {
        byte[] contours = Words([0x7FFF, 0, 0, 0, 0, .. new int[0x7FFF], 0, 0x3100]);
        byte[][] glyphs =
        [
            contours,
            .. Enumerable.Range(0, 16).Select(k => Composite(0, [.. Enumerable.Repeat(Part(Offsets, k, 0, 0), 4)])),
        ];
        long requested = 0;
        FontFace face = Load(glyphs);
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Outline(face, 16));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 1, 32L << 20);
    }

    [Fact]
    public void Work_is_counted_per_visit()
    {
        // Two visits of a triangle, each one step for the glyph, one for its contour, three to read its points and three
        // to place them; and one step for the composite and one for each component.
        const int cost = (2 * 8) + 3;
        byte[][] glyphs = [Triangle, Composite(10, Part(Offsets, 0, 0, 0), Part(Offsets, 0, 9, 0))];

        Assert.NotNull(Outline(Load(new FontLimits { MaxGlyphWork = cost }, glyphs), 1).Box);
        Assert.Throws<ImageLimitExceededException>(() => Outline(Load(new FontLimits { MaxGlyphWork = cost - 1 }, glyphs), 1));
    }

    [Fact]
    public void A_cancelled_token_stops_the_outline()
    {
        using var source = new CancellationTokenSource();
        FontInstance instance = Load(
            Repeated(20_000),
            Composite(0, Part(Offsets, 0, 0, 0), Part(Offsets, 0, 0, 0))
        ).DefaultInstance;
        int requests = 0;
        AllocationHook.Requested = _ =>
        {
            if (++requests == 2)
                source.Cancel();
        };
        var sink = new OutlineRecorder();
        try
        {
            Assert.Throws<OperationCanceledException>(() => instance.GetOutline(1, sink, source.Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Empty(sink.Steps);
        Assert.Throws<OperationCanceledException>(() => instance.GetOutline(0, sink, source.Token));
        Assert.Throws<ArgumentNullException>(() => instance.GetOutline(0, null!, Token));
    }

    [Fact]
    public void The_vertical_origin_comes_from_the_top_edge_without_VORG()
    {
        byte[] tall = [.. Words(1, 10, 0, 110, 730), .. Triangle[10..]];
        SfntBuilder builder = new SfntBuilder()
            .Glyphs(tall, [], [0, 1, 0, 0])
            .Set("vhea", Header(500, -500, 0, 3))
            .Set("vmtx", Words(1000, 50, 1000, 40, 1000, 30));
        FontInstance instance = FontFile.Load(builder.Build(), cancellationToken: Token).Faces[0].DefaultInstance;

        Assert.Equal(780, instance.GetVerticalOrigin(0));
        Assert.Equal(40, instance.GetVerticalOrigin(1));
        Assert.Throws<MalformedFileException>(() => instance.GetVerticalOrigin(2));
        Assert.Null(instance.GetVerticalOrigin(3));
        Assert.Null(Load(tall).DefaultInstance.GetVerticalOrigin(0));
    }

    // PostScript outlines come with the next phase.
    [Fact]
    public void A_PostScript_face_is_not_outlined_yet()
    {
        FontFace face = FontFile.Load(new SfntBuilder().Set("CFF ", []).Build(), cancellationToken: Token).Faces[0];

        Assert.Throws<UnsupportedFormatException>(() => Outline(face, 0));
    }

    // Damage anywhere in the glyphs fails the outline with a format failure or changes the shape, and the box always holds
    // what was sent.
    [Fact]
    public void Damaged_glyphs_fail_in_the_expected_ways()
    {
        FontCorpusCase row = FontCorpus.Case("synth-composite");
        FontCorpus.Require(row);
        FontFace sound = FontFile.Load(FontCorpus.Read(row.File), cancellationToken: Token).Faces[0];
        string[] tags = ["head", "maxp", "hhea", "hmtx", "loca", "glyf"];
        var builder = new SfntBuilder();
        foreach (string tag in tags)
        {
            Assert.True(sound.TryGetTable(tag, out ReadOnlyMemory<byte> table));
            builder.Set(tag, table.ToArray());
        }

        Assert.True(sound.TryGetTable("glyf", out ReadOnlyMemory<byte> glyf));
        var random = new Random(20261215);
        int drawn = 0;
        int refused = 0;
        for (int round = 0; round < 3_000; round++)
        {
            byte[] damaged = glyf.ToArray();
            for (int i = random.Next(6); i >= 0; i--)
                damaged[random.Next(damaged.Length)] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));
            FontFace face = FontFile.Load(builder.Set("glyf", damaged).Build(), cancellationToken: Token).Faces[0];
            for (int glyph = 0; glyph < face.GlyphCount; glyph++)
            {
                var sink = new OutlineRecorder();
                FontBounds? box;
                try
                {
                    box = face.DefaultInstance.GetOutline((ushort)glyph, sink, Token);
                }
                catch (FileFormatException e) when (e is MalformedFileException or ImageLimitExceededException)
                {
                    Assert.Empty(sink.Steps);
                    refused++;
                    continue;
                }

                drawn++;
                Assert.Equal(sink.Steps.Count == 0, box is null);
                foreach (float[] values in sink.Steps.Select(step => step.Values))
                {
                    for (int i = 0; i < values.Length; i += 2)
                    {
                        Assert.InRange(values[i], box!.Value.XMin, box.Value.XMax);
                        Assert.InRange(values[i + 1], box.Value.YMin, box.Value.YMax);
                    }
                }
            }
        }

        Assert.InRange(drawn, 1_000, int.MaxValue);
        Assert.InRange(refused, 1_000, int.MaxValue);
    }

    private static FontFace Load(params byte[][] glyphs) => Load(FontLimits.Default, glyphs);

    private static FontFace Load(FontLimits limits, params byte[][] glyphs) =>
        FontFile.Load(new SfntBuilder().Glyphs(glyphs).Build(), new FontLoadOptions { Limits = limits }, Token).Faces[0];

    private static (string Text, FontBounds? Box) Outline(FontFace face, int glyph)
    {
        var sink = new OutlineRecorder();
        FontBounds? box = face.DefaultInstance.GetOutline((ushort)glyph, sink, Token);
        return (sink.ToString(), box);
    }

    private static TrueTypeGlyph Read(FontFace face, int glyph) =>
        face.Sfnt.TrueType!.Read(glyph, new GlyphWork(FontLimits.Default, Token));

    // Contours with one flag byte and two long deltas per point.
    private static byte[] Simple(int[] ends, params (int X, int Y, bool OnCurve)[] points) =>
        [
            .. Words([
                ends.Length,
                points.Min(point => point.X),
                points.Min(point => point.Y),
                points.Max(point => point.X),
                points.Max(point => point.Y),
                .. ends,
                0,
            ]),
            .. points.Select(point => (byte)(point.OnCurve ? 1 : 0)),
            .. Words([.. points.Select((point, i) => point.X - (i == 0 ? 0 : points[i - 1].X))]),
            .. Words([.. points.Select((point, i) => point.Y - (i == 0 ? 0 : points[i - 1].Y))]),
        ];

    // One contour of `count` points at the origin, which flags alone describe.
    private static byte[] Repeated(int count)
    {
        var glyph = new List<byte>(Words(1, 0, 0, 0, 0, count - 1, 0));
        for (int left = count; left > 0; left -= 256)
            glyph.AddRange([0x39, (byte)(Math.Min(left, 256) - 1)]);
        return [.. glyph];
    }

    private static byte[] Composite(int left, params byte[][] parts)
    {
        var glyph = new List<byte>(Words(-1, left, 0, 0, 0));
        for (int i = 0; i < parts.Length; i++)
        {
            byte[] part = [.. parts[i]];
            if (i < parts.Length - 1)
                part[1] |= 0x20;
            glyph.AddRange(part);
        }

        return [.. glyph];
    }

    private static byte[] Part(int flags, int glyph, int first, int second, params int[] transform) =>
        [
            .. Words(flags, glyph),
            .. (flags & Words16) != 0 ? Words(first, second) : [(byte)first, (byte)second],
            .. Words(transform),
        ];
}
