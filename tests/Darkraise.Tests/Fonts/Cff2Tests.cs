using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.CffBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Fonts.VariationBuilder;

namespace Darkraise.Tests.Fonts;

/// <summary>What fonts with a CFF2 table draw along their axis, and how damaged ones fail.</summary>
public sealed class Cff2Tests
{
    private const string Square = "100 0 rmoveto 300 hlineto 700 vlineto";

    private static readonly byte[] WeightAxis = Fvar(("wght", 100, 400, 900));

    // Region 0 grows to the heaviest, region 1 to the middle, region 2 to the lightest. List 0 names the first, list 1 the
    // first two, list 2 none, list 3 the last.
    private static readonly byte[] Regions = Store(
        [
            [(0, 1, 1)],
            [(0, 0.5f, 1)],
            [(-1, -1, 0)],
        ],
        ([0], 0, false, []),
        ([0, 1], 0, false, []),
        ([], 0, false, []),
        ([2], 0, false, [])
    );

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("10 20 1 blend hmoveto", 400, "M 10 0 Z")]
    [InlineData("10 20 1 blend hmoveto", 900, "M 30 0 Z")]
    [InlineData("10 20 1 blend hmoveto", 650, "M 20 0 Z")]
    [InlineData("10 20 1 blend hmoveto", 100, "M 10 0 Z")]
    [InlineData("10 1.5 1 blend hmoveto", 900, "M 11.5 0 Z")]
    [InlineData("10 20 3 4 2 blend rmoveto", 900, "M 13 24 Z")] // both values come first, then the deltas of each
    [InlineData("5 10 20 1 blend rmoveto", 900, "M 5 30 Z")] // what lies below the blended values stays
    [InlineData("10 20 1 blend 30 1 blend hmoveto", 900, "M 60 0 Z")]
    [InlineData("10 0 blend hmoveto", 900, "M 10 0 Z")]
    [InlineData("1 vsindex 10 20 30 1 blend hmoveto", 900, "M 30 0 Z")]
    [InlineData("1 vsindex 10 20 30 1 blend hmoveto", 650, "M 50 0 Z")]
    [InlineData("1 vsindex 10 20 30 4 5 6 2 blend rmoveto", 650, "M 29 28.5 Z")]
    [InlineData("2 vsindex 10 20 2 blend rmoveto", 900, "M 10 20 Z")]
    [InlineData("3 vsindex 10 20 1 blend hmoveto", 100, "M 30 0 Z")]
    [InlineData("3 vsindex 10 20 1 blend hmoveto", 900, "M 10 0 Z")]
    public void Blending_moves_the_operands(string program, float weight, string expected)
    {
        FontFace face = Load(new Cff2Builder { Glyphs = [Code(program)], Store = Regions });

        Assert.Empty(face.Warnings);
        Assert.Equal(expected, Draw(face.CreateInstance(new FontVariation("wght", weight)), 0));
    }

    [Theory]
    [InlineData("0 hmoveto 1 2 3 4 5 6 1 1 1 1 1 1 50 flex", "M 0 0 C 1 2 4 6 9 12 C 10 13 11 14 12 15 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 7 hflex", "M 0 0 C 1 0 3 3 7 3 C 12 3 18 0 25 0 Z")]
    [InlineData("1 2 hstem 3 4 vstem 1 2 hintmask #C0 5 hmoveto", "M 5 0 Z")]
    [InlineData("1 2 hstemhm 3 4 cntrmask #C0 5 hmoveto", "M 5 0 Z")]
    [InlineData("1 2 rmoveto 5 hlineto 1 2 rmoveto 5 vlineto", "M 1 2 L 6 2 Z M 7 4 L 7 9 Z")]
    [InlineData("", "")]
    public void A_program_ends_with_its_data(string program, string expected)
    {
        Assert.Equal(expected, Draw(Load(new Cff2Builder { Glyphs = [Code(program)] }).DefaultInstance, 0));
    }

    // The middle subroutine ends with its data, as the programs do, and the list a program names holds in what it calls.
    [Fact]
    public void Subroutines_share_the_operands_and_the_list()
    {
        FontFace face = Load(
            new Cff2Builder
            {
                Glyphs = [Code("3 vsindex 10 20 -107 callsubr -107 callgsubr"), Code("10 20 -107 callsubr -107 callgsubr")],
                GlobalSubroutines = [Code("5 hlineto")],
                Parts = [([], [Code("1 blend hmoveto")])],
                Store = Regions,
            }
        );

        Assert.Equal("M 30 0 L 35 0 Z", Draw(face.CreateInstance(new FontVariation("wght", 100)), 0));
        Assert.Equal("M 10 0 L 15 0 Z", Draw(face.CreateInstance(new FontVariation("wght", 900)), 0));
        Assert.Equal("M 30 0 L 35 0 Z", Draw(face.CreateInstance(new FontVariation("wght", 900)), 1));
    }

    // Glyph 0 is in the second dictionary, whose programs blend with list 3 unless they say otherwise; each has its own
    // subroutine.
    [Theory]
    [InlineData("#00 #01 #00")]
    [InlineData("#03 #0002 #0000 #01 #0001 #00 #0002")]
    [InlineData("#04 #00000002 #00000000 #0001 #00000001 #0000 #00000002")]
    [InlineData("#04 #00000002 #00000000 #0001 #00000001 #0000 #00010000")]
    public void Each_glyph_uses_its_font_dictionary(string selection)
    {
        FontFace face = Load(
            new Cff2Builder
            {
                Glyphs = [Code("10 20 1 blend -107 callsubr"), Code("10 20 1 blend -107 callsubr")],
                Parts = [([], [Code("hmoveto")]), (Code("3 #16"), [Code("vmoveto")])],
                Selection = Code(selection),
                Store = Regions,
            }
        );

        FontInstance light = face.CreateInstance(new FontVariation("wght", 100));
        FontInstance heavy = face.CreateInstance(new FontVariation("wght", 900));
        Assert.Equal(("M 0 30 Z", "M 10 0 Z"), (Draw(light, 0), Draw(light, 1)));
        Assert.Equal(("M 0 10 Z", "M 30 0 Z"), (Draw(heavy, 0), Draw(heavy, 1)));
    }

    // Hints in a private dictionary may be blended, which takes more operands than version 1 allows; a longer header and
    // a matrix are passed over.
    [Fact]
    public void What_the_parser_does_not_need_is_passed_over()
    {
        byte[] hints = Code(string.Join(' ', Enumerable.Repeat("1", 200)) + " 100 #17 #06");
        FontFace face = Load(
            new Cff2Builder
            {
                Glyphs = [Code(Square)],
                Parts = [(hints, [])],
                TopEnd = Matrix("0.0005", "0", "0", "0.0005", "0", "0"),
                ExtraHeader = 3,
                Store = Regions,
            }
        );

        Assert.Equal(FontFormat.Cff2, face.Format);
        Assert.Equal(1_000, face.UnitsPerEm);
        Assert.Equal("M 100 0 L 400 0 L 400 700 Z", Draw(face.DefaultInstance, 0));
        Assert.Null(face.GetGlyphName(0));
    }

    [Fact]
    public void The_stack_holds_513_operands()
    {
        string full = string.Join(' ', Enumerable.Repeat("1 0", 256));

        Assert.Equal(257, Draw(Load(Font($"0 hmoveto {full} rlineto")).DefaultInstance, 0).Split('L', 'M').Length - 1);
        Assert.NotEqual("", Draw(Load(Font($"0 hmoveto {full} 0 blend rlineto")).DefaultInstance, 0));
        Assert.Throws<MalformedFileException>(() => Draw(Load(Font($"0 hmoveto {full} 1 1 rlineto")).DefaultInstance, 0));

        static Cff2Builder Font(string program) => new() { Glyphs = [Code(program)], Store = Regions };
    }

    [Theory]
    [InlineData("0 hmoveto 5 hlineto endchar")] // operators version 2 does not have
    [InlineData("0 hmoveto 5 hlineto return")]
    [InlineData("0 hmoveto 2 3 add hlineto")]
    [InlineData("0 hmoveto 5 dup hlineto")]
    [InlineData("0 hmoveto dotsection 5 hlineto")]
    [InlineData("500 0 0 rmoveto 5 hlineto")] // a width
    [InlineData("500 0 hmoveto 5 hlineto")]
    [InlineData("5 hlineto")] // no first point
    [InlineData("0 hmoveto 4 vsindex 5 1 1 blend hlineto")] // lists the store does not hold
    [InlineData("0 hmoveto -1 vsindex 5 1 1 blend hlineto")]
    [InlineData("0 hmoveto 1 2 vsindex 5 hlineto")] // operands besides the list
    [InlineData("vsindex 0 hmoveto")]
    [InlineData("0 vsindex 1 vsindex 0 hmoveto")]
    [InlineData("0 1 1 blend hmoveto 1 vsindex")]
    [InlineData("0 hmoveto 5 1 blend hlineto")] // too few deltas
    [InlineData("0 hmoveto 5 1 -1 blend hlineto")]
    [InlineData("blend 0 hmoveto")]
    [InlineData("0 hmoveto 32767 32767 1 blend 16384 callgsubr")]
    public void A_damaged_program_sends_nothing(string program)
    {
        FontFace face = Load(new Cff2Builder { Glyphs = [Code(program), Code(Square)], Store = Regions });
        FontInstance heavy = face.CreateInstance(new FontVariation("wght", 900));
        var sink = new OutlineRecorder();

        foreach (FontInstance instance in (FontInstance[])[face.DefaultInstance, heavy])
        {
            var failure = Assert.Throws<MalformedFileException>(() => instance.GetOutline(0, sink, Token));
            Assert.StartsWith("Glyph 0 ", failure.Message, StringComparison.Ordinal);
            Assert.NotEqual("", Draw(instance, 1));
        }

        Assert.Empty(sink.Steps);
    }

    [Fact]
    public void Blending_needs_a_variation_store()
    {
        FontFace face = Load(new Cff2Builder { Glyphs = [Code("0 hmoveto 5 1 1 blend hlineto"), Code(Square)] });

        Assert.Throws<MalformedFileException>(() => Draw(face.DefaultInstance, 0));
        Assert.NotEqual("", Draw(face.CreateInstance(new FontVariation("wght", 900)), 1));
    }

    // Four numbers, three operators, and the one value with its one delta.
    [Fact]
    public void Blending_is_charged_to_the_glyph()
    {
        var font = new Cff2Builder { Glyphs = [Code("10 20 1 blend hmoveto 5 hlineto")], Store = Regions };

        Assert.NotEqual("", Draw(Load(font, new FontLimits { MaxGlyphWork = 9 }).DefaultInstance, 0));
        Assert.Throws<ImageLimitExceededException>(() =>
            Draw(Load(font, new FontLimits { MaxGlyphWork = 8 }).DefaultInstance, 0)
        );
    }

    // Blending 500 values by no region changes nothing, and takes as long as if it did.
    [Fact]
    public void Blending_by_no_region_is_charged_too()
    {
        string values = string.Join(' ', Enumerable.Repeat("0", 500));
        string blends = string.Join(' ', Enumerable.Repeat("500 blend", 100));
        var font = new Cff2Builder { Glyphs = [Code($"0 hmoveto 2 vsindex {values} {blends} rlineto")], Store = Regions };

        Assert.NotEqual("", Draw(Load(font).DefaultInstance, 0));
        Assert.Throws<ImageLimitExceededException>(() =>
            Draw(Load(font, new FontLimits { MaxGlyphWork = 50_000 }).DefaultInstance, 0)
        );
    }

    // The glyph is 100 to 400 wide and 700 high, and moves 50 to the right and up at the heaviest. Glyph 1 is empty.
    [Fact]
    public void Bearings_follow_the_outline_when_no_table_varies_them()
    {
        SfntBuilder tables = new Cff2Builder
        {
            Glyphs = [Code("100 0 50 50 2 blend rmoveto 300 hlineto 700 vlineto"), []],
            Store = Regions,
        }
            .Wrap()
            .Set("fvar", WeightAxis)
            .Set("vhea", Header(500, -500, 0, 1))
            .Set("vmtx", Words(1_000, 30, 40));
        FontFace measured = Load(tables);
        FontFace declared = Load(tables.Set("VORG", Words(1, 0, 880, 0)));

        foreach (FontFace face in (FontFace[])[measured, declared])
        {
            FontInstance heavy = face.CreateInstance(new FontVariation("wght", 900));
            Assert.Equal((7, 150), (face.DefaultInstance.GetLeftSideBearing(0), heavy.GetLeftSideBearing(0)));
            Assert.Equal((500, 1_000), (heavy.GetAdvanceWidth(0), heavy.GetAdvanceHeight(0)));
            Assert.Equal((7, 40), (heavy.GetLeftSideBearing(1), heavy.GetTopSideBearing(1)));
            Assert.Equal((0, null, null), (heavy.GetLeftSideBearing(2), heavy.GetTopSideBearing(2), heavy.GetVerticalOrigin(2)));
            Assert.Null(heavy.GetOutline(2, new OutlineRecorder(), Token));
        }

        FontInstance moved = measured.CreateInstance(new FontVariation("wght", 900));
        Assert.Equal((730, 780), (measured.DefaultInstance.GetVerticalOrigin(0), moved.GetVerticalOrigin(0)));
        Assert.Equal((30, 30), (measured.DefaultInstance.GetTopSideBearing(0), moved.GetTopSideBearing(0)));
        FontInstance kept = declared.CreateInstance(new FontVariation("wght", 900));
        Assert.Equal((880, 880), (declared.DefaultInstance.GetVerticalOrigin(0), kept.GetVerticalOrigin(0)));
        Assert.Equal((30, 130), (declared.DefaultInstance.GetTopSideBearing(0), kept.GetTopSideBearing(0)));
    }

    public static IEnumerable<TheoryDataRow<string, byte[]>> DamagedTables()
    {
        byte[] sound = Font().Build();
        yield return new("header cut short", sound[..4]);
        // The dictionary starts a byte early, with the last byte of its length, which no operator the parser reads has.
        yield return new("header too small", [2, 0, 4, 0, (byte)(sound[4] + 1), .. sound[5..]]);
        yield return new("top dictionary past the end", [2, 0, 5, 0xFF, 0xFF, .. sound[5..]]);
        yield return new("no glyphs", Font(glyphs: []).Build());
        yield return new("no glyph list", Font(top: "0 #11").Build());
        yield return new("glyph list past the end", Font(top: "30000 #11").Build());
        yield return new("no font dictionaries", Font(parts: []).Build());
        yield return new("no font dictionary list", Font(top: "0 #0C24").Build());
        yield return new("font dictionaries past the end", Font(top: "30000 #0C24").Build());
        yield return new("no choice between dictionaries", Font(parts: [([], []), ([], [])]).Build());
        yield return new("choice past the end", Font(top: "30000 #0C25").Build());
        yield return new("choice of an unknown format", Font(selection: "#05").Build());
        yield return new("choice of a missing dictionary", Font(selection: "#00 #01").Build());
        yield return new(
            "wide choice of a missing dictionary",
            Font(selection: "#04 #00000001 #00000000 #0100 #00000001").Build()
        );
        yield return new("choice that leaves glyphs out", Font(selection: "#04 #00000001 #00000001 #0000 #00000002").Build());
        yield return new("choice cut short", Font(selection: "#04 #FFFFFFFF #00000000").Build());
        yield return new("variations past the end", Font(top: "30000 #18").Build());
        yield return new("variations of an unknown format", Font(store: [0, 2, .. Regions[2..]]).Build());
        yield return new("variations cut short", Font(store: Regions[..20], parts: [([], [])]).Build()[..^20]);
        yield return new("list of the variations below zero", Font(parts: [(Code("-1 #16"), [])]).Build());

        // The count of a list is four bytes long: far more entries than the table has room for.
        byte[] counted = new Cff2Builder { Glyphs = [Code(Square)], TopEnd = Code("0 #11") }.Build();
        yield return new("glyph list that counts too far", [.. counted, 0xFF, 0xFF, 0xFF, 0xFF, 1]);

        static Cff2Builder Font(
            byte[][]? glyphs = null,
            string top = "",
            (byte[], byte[][])[]? parts = null,
            string? selection = null,
            byte[]? store = null
        ) =>
            new()
            {
                Glyphs = glyphs ?? [Code(Square)],
                TopEnd = Code(top),
                Parts = parts ?? [([], [])],
                Selection = selection is null ? null : Code(selection),
                Store = store,
            };
    }

    [Theory]
    [MemberData(nameof(DamagedTables))]
    public void A_damaged_table_fails_the_load(string damage, byte[] table)
    {
        SfntBuilder font = new Cff2Builder { Glyphs = [Code(Square)] }
            .Wrap()
            .Set("CFF2", table);

        Exception? raised = Record.Exception(() => Load(font));

        Assert.True(raised is MalformedFileException, $"{damage}: {raised}");
    }

    [Fact]
    public void Another_version_or_too_few_glyphs_fail_the_load()
    {
        var font = new Cff2Builder { Glyphs = [Code(Square)] };
        byte[] table = font.Build();

        Assert.Throws<UnsupportedFormatException>(() => Load(font.Wrap().Set("CFF2", [3, .. table[1..]])));
        Assert.Throws<UnsupportedFormatException>(() =>
            FontFile.Load(table, new FontLoadOptions { Format = FontFormat.Cff }, Token)
        );
        Assert.Throws<MalformedFileException>(() =>
            Load(font.Wrap().Set("maxp", [0, 0, 0x50, 0, 0, 2]).Set("hmtx", Words(500, 0, 0)))
        );
    }

    [Fact]
    public void Collection_members_share_the_outlines()
    {
        byte[] font = new Cff2Builder { Glyphs = [Code(Square)] }
            .Wrap()
            .BuildCollection(3);

        FontFile loaded = FontFile.Load(font, cancellationToken: Token);

        Assert.NotNull(loaded.Faces[0].Sfnt.Cff);
        Assert.Same(loaded.Faces[0].Sfnt.Cff, loaded.Faces[2].Sfnt.Cff);
    }

    // A count of entries is checked against the table before it sizes anything.
    [Fact]
    public void Lists_are_counted_before_anything_is_allocated()
    {
        byte[] table = new Cff2Builder { Glyphs = [Code(Square)], TopEnd = Code("60 #11") }.Build();
        byte[] damaged = [.. table, .. new byte[60 - Math.Min(60, table.Length)], 0x7F, 0xFF, 0xFF, 0xFF, 1];
        long largest = 0;
        byte[] font = new Cff2Builder { Glyphs = [Code(Square)] }
            .Wrap()
            .Set("CFF2", damaged)
            .Build();
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<MalformedFileException>(() => FontFile.Load(font, cancellationToken: Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(largest, 1, font.Length);
    }

    // Damage anywhere in the table fails the load or single glyphs, and never in another way.
    [Theory]
    [Trait("Category", "Conformance")]
    [InlineData("small-jp-cff2")]
    [InlineData("synth-cff2-vsindex")]
    public void Damaged_fonts_fail_in_the_expected_ways(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        FontFace sound = FontCorpus.LoadFont(row, Token).Faces[0];
        var tables = new SfntBuilder().Remove("glyf").Remove("loca");
        foreach (string tag in (string[])["head", "maxp", "hhea", "hmtx", "fvar"])
        {
            Assert.True(sound.TryGetTable(tag, out ReadOnlyMemory<byte> table));
            tables.Set(tag, table.ToArray());
        }

        Assert.True(sound.TryGetTable("CFF2", out ReadOnlyMemory<byte> outlines));
        var random = new Random(20261215);
        (int loaded, int drawn, int refused) = (0, 0, 0);
        for (int round = 0; round < 3_000; round++)
        {
            byte[] damaged = outlines.ToArray();
            for (int i = random.Next(6); i >= 0; i--)
                damaged[random.Next(damaged.Length)] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));
            FontFace face;
            try
            {
                face = Load(tables.Set("CFF2", damaged));
            }
            catch (FileFormatException e) when (IsExpected(e) || e is UnsupportedFormatException)
            {
                continue;
            }

            loaded++;
            FontInstance heavy = face.CreateInstance(new FontVariation("wght", 850));
            for (ushort glyph = 0; glyph < face.GlyphCount; glyph++)
            {
                var sink = new OutlineRecorder();
                try
                {
                    FontBounds? box = heavy.GetOutline(glyph, sink, Token);
                    Assert.Equal(sink.Steps.Count == 0, box is null);
                    Assert.All(sink.Steps.SelectMany(step => step.Values), value => Assert.True(float.IsFinite(value)));
                    Assert.True(float.IsFinite(heavy.GetLeftSideBearing(glyph)));
                    drawn++;
                }
                catch (FileFormatException e) when (IsExpected(e))
                {
                    Assert.Empty(sink.Steps);
                    refused++;
                }
            }
        }

        Assert.InRange(loaded, 300, 2_999);
        Assert.InRange(drawn, 500, int.MaxValue);
        Assert.InRange(refused, 100, int.MaxValue);

        static bool IsExpected(FileFormatException e) => e is MalformedFileException or ImageLimitExceededException;
    }

    private static FontFace Load(Cff2Builder font, FontLimits? limits = null) =>
        Load(font.Wrap().Set("fvar", WeightAxis), limits);

    private static FontFace Load(SfntBuilder font, FontLimits? limits = null) =>
        Assert.Single(FontFile.Load(font.Build(), new FontLoadOptions { Limits = limits ?? FontLimits.Default }, Token).Faces);

    private static string Draw(FontInstance instance, int glyph)
    {
        var sink = new OutlineRecorder();
        instance.GetOutline((ushort)glyph, sink, Token);
        return sink.ToString();
    }
}
