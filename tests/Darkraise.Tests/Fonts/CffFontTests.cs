using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Cff;
using Xunit;
using static Darkraise.Tests.Fonts.CffBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

/// <summary>The dictionaries, charsets, encodings and matrices of CFF fonts, and how damaged ones fail.</summary>
public sealed class CffFontTests
{
    private const string Thousandth = "0.001";

    private static readonly byte[] Empty = Code("endchar");
    private static readonly byte[] Square = Code("10 20 rmoveto 100 hlineto 100 vlineto endchar");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void A_font_describes_itself_from_its_dictionary()
    {
        var font = new CffBuilder
        {
            Glyphs = [Empty],
            Strings = ["1.5", "Hand Sans Bold", "Hand Sans"],
            // version, FullName, FamilyName, Weight (standard string 384, Bold), isFixedPitch, ItalicAngle,
            // UnderlinePosition, UnderlineThickness and FontBBox
            Top = Code("391 #00 392 #02 393 #03 384 #04 1 #0C01 -12 #0C02 -120 #0C03 40 #0C04 -5 -200 900 800 #05"),
        };

        FontFace face = Load(font);

        Assert.Equal("Hand", face.Names.PostScriptName);
        Assert.Equal("Hand Sans", face.Names.Family);
        Assert.Equal("Hand Sans Bold", face.Names.FullName);
        Assert.Equal("1.5", face.Names.Version);
        Assert.Null(face.Names.Subfamily);
        Assert.Equal(
            ["Hand Sans", null, "Hand Sans Bold", "1.5", "Hand"],
            new[] { 1, 2, 4, 5, 6 }.Select(id => face.Names.GetName(id))
        );
        Assert.Null(face.Names.GetName(1, 0x0409));
        Assert.Equal(
            (700, true, true, true),
            (face.Style.WeightClass, face.Style.IsBold, face.Style.IsItalic, face.Style.IsMonospaced)
        );
        Assert.Equal(new FontBounds(-5, -200, 900, 800), face.Bounds);
        FontMetrics metrics = face.DefaultInstance.Metrics;
        Assert.Equal((800, -200, 0), (metrics.Ascender, metrics.Descender, metrics.LineGap));
        // The dictionary gives the middle of the line, 20 units below its top.
        Assert.Equal((-100f, 40f), (metrics.UnderlinePosition, metrics.UnderlineThickness));
        Assert.Null(metrics.CapHeight);
        Assert.Null(metrics.StrikeoutPosition);
        Assert.Equal(1000, face.UnitsPerEm);
        Assert.False(face.TryGetTable("CFF ", out _));
        Assert.Null(face.CharacterMap);
        Assert.Empty(face.Warnings);
    }

    // A string may be as long as the file and every glyph may name it, so a long one is never decoded.
    [Theory]
    [InlineData(1_024, true)]
    [InlineData(1_025, false)]
    public void A_string_past_1024_bytes_is_no_name(int length, bool isKept)
    {
        string text = new('x', length);
        string? expected = isKept ? text : null;

        FontFace face = Load(
            new CffBuilder
            {
                Glyphs = [Empty, Empty],
                Charset = [0, .. Words(391)],
                Name = text,
                Strings = [text],
                Top = Code("391 #00 391 #02 391 #03 391 #04"),
            }
        );

        Assert.Equal(expected, face.GetGlyphName(1));
        Assert.Equal(expected, face.Names.PostScriptName);
        Assert.Equal((expected, expected, expected), (face.Names.Family, face.Names.FullName, face.Names.Version));
        Assert.Equal(400, face.Style.WeightClass);
    }

    [Theory]
    [InlineData("Regular", 400)]
    [InlineData("Book", 400)]
    [InlineData("LIGHT", 300)]
    [InlineData("Semi-Bold", 600)]
    [InlineData("Extra Bold", 800)]
    [InlineData("Black", 900)]
    [InlineData("Nonsense", 400)]
    public void The_weight_class_comes_from_the_weights_name(string weight, int expected)
    {
        FontFace face = Load(
            new CffBuilder
            {
                Glyphs = [Empty],
                Strings = [weight],
                Top = Code("391 #04"),
            }
        );

        Assert.Equal(expected, face.Style.WeightClass);
        Assert.Equal(expected >= 700, face.Style.IsBold);
    }

    [Fact]
    public void A_font_alone_loads_only_when_asked_for()
    {
        byte[] font = new CffBuilder { Glyphs = [Empty] }.Build();
        var asked = new FontLoadOptions { Format = FontFormat.Cff };
        using IByteSource source = ByteSource.FromMemory(font);

        Assert.Throws<UnsupportedFormatException>(() => FontFile.Load(font, cancellationToken: Token));
        Assert.Throws<UnsupportedFormatException>(() => FontFile.ReadInfo(source, new FontLoadOptions(), Token));
        Assert.Equal("Hand", Assert.Single(FontFile.ReadInfo(source, asked, Token)).Names.PostScriptName);
        Assert.Throws<UnsupportedFormatException>(() => FontFile.Load(new SfntBuilder().Build(), asked, Token));
        Assert.Throws<ArgumentException>(() => new FontLoadOptions { Format = FontFormat.TrueType });
    }

    [Theory]
    [InlineData("0 #0F", 3, "space", "exclam", "quotedbl")]
    [InlineData("1 #0F", 3, "space", "exclamsmall", "Hungarumlautsmall")]
    [InlineData("2 #0F", 3, "space", "dollaroldstyle", "dollarsuperior")]
    [InlineData("", 230, "space", "exclam", "quotedbl")]
    public void A_predefined_charset_names_the_glyphs(string top, int glyphs, params string[] expected)
    {
        FontFace face = Load(new CffBuilder { Glyphs = [.. Enumerable.Repeat(Empty, glyphs + 1)], Top = Code(top) });

        Assert.Equal(".notdef", face.GetGlyphName(0));
        Assert.Equal(expected, Enumerable.Range(1, 3).Select(glyph => face.GetGlyphName((ushort)glyph)));
        // ISOAdobe ends at glyph 228.
        Assert.Equal(glyphs == 230 ? "zcaron" : null, face.GetGlyphName(228));
        Assert.Null(face.GetGlyphName(229));
    }

    // Each lists .notdef's successors: A, B and the font's first string, then an id past its strings.
    [Theory]
    [InlineData("#00 #0022 #0023 #0187 #0188")]
    [InlineData("#01 #0022 #01 #0187 #01")]
    [InlineData("#02 #0022 #0001 #0187 #0001")]
    [InlineData("#02 #0022 #0001 #0187 #FFFF")] // a range that runs on past the glyphs
    public void Every_charset_format_names_the_glyphs(string charset)
    {
        var font = new CffBuilder
        {
            Glyphs = [.. Enumerable.Repeat(Empty, 5)],
            Charset = Code(charset),
            Strings = ["own"],
        };

        FontFace face = Load(font);

        Assert.Equal(
            [".notdef", "A", "B", "own", null, null],
            Enumerable.Range(0, 6).Select(glyph => face.GetGlyphName((ushort)glyph))
        );
    }

    // The specification gives each glyph of the Expert charset one code.
    [Fact]
    public void The_Expert_encoding_reaches_every_glyph_of_the_Expert_charset()
    {
        FontFace face = Load(new CffBuilder { Glyphs = [.. Enumerable.Repeat(Empty, 166)], Top = Code("1 #0F 1 #10") });
        CffEncoding encoding = Font(face).Encoding!;

        int[] glyphs = [.. Enumerable.Range(0, 256).Select(code => encoding.GetGlyph((byte)code)).Where(glyph => glyph != 0)];

        Assert.Equal(Enumerable.Range(1, 165), glyphs.Order());
        Assert.Equal("zerooldstyle", face.GetGlyphName((ushort)encoding.GetGlyph(0x30)));
        Assert.Equal("Macronsmall", face.GetGlyphName((ushort)encoding.GetGlyph(0xAF)));
        Assert.Equal("Ydieresissmall", face.GetGlyphName((ushort)encoding.GetGlyph(0xFF)));
    }

    [Fact]
    public void The_Standard_encoding_reaches_its_149_glyphs()
    {
        FontFace face = Load(new CffBuilder { Glyphs = [.. Enumerable.Repeat(Empty, 229)] });
        CffEncoding encoding = Font(face).Encoding!;

        Assert.Equal(
            Enumerable.Range(1, 149),
            Enumerable.Range(0, 256).Select(code => encoding.GetGlyph((byte)code)).Where(glyph => glyph != 0).Order()
        );
        Assert.Equal("A", face.GetGlyphName((ushort)encoding.GetGlyph((byte)'A')));
        Assert.Equal("germandbls", face.GetGlyphName((ushort)encoding.GetGlyph(0xFB)));
    }

    // Glyph 1 is A, 2 is B and 3 is C.
    [Theory]
    [InlineData("#00 #02 #46 #41", "70:1 65:2")]
    [InlineData("#00 #05 #01 #02 #03 #04 #05", "1:1 2:2 3:3")] // codes for glyphs the font does not have
    [InlineData("#01 #02 #41 #01 #46 #00", "65:1 66:2 70:3")]
    [InlineData("#01 #01 #FF #02", "255:1")]
    [InlineData("#80 #01 #41 #02 #50 #0022 #51 #0024", "65:1 80:1 81:3")]
    [InlineData("#81 #01 #41 #01 #01 #50 #0099", "65:1 66:2")] // a name the font does not have
    public void Every_encoding_format_maps_the_codes(string data, string expected)
    {
        FontFace face = Load(
            new CffBuilder
            {
                Glyphs = [Empty, Empty, Empty, Empty],
                Charset = [0, .. Words(34, 35, 36)],
                Encoding = Code(data),
            }
        );
        CffEncoding encoding = Font(face).Encoding!;

        Assert.Equal(
            expected.Split(' ').Order(StringComparer.Ordinal),
            Enumerable
                .Range(0, 256)
                .Where(code => encoding.GetGlyph((byte)code) != 0)
                .Select(code => $"{code}:{encoding.GetGlyph((byte)code)}")
                .Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void The_matrix_gives_the_units_per_em()
    {
        FontFace face = Load(
            new CffBuilder { Glyphs = [Square], Top = Matrix("4.8828125E-4", "0", "0", ".00048828125", "0", "0") }
        );

        Assert.Equal(2048, face.UnitsPerEm);
        Assert.Equal(new FontMatrix(1 / 2048.0, 0, 0, 1 / 2048.0, 0, 0), face.FontMatrix);
        Assert.Equal("M 10 20 L 110 20 L 110 120 Z", Outline(face, 0));
    }

    // Glyph 0 uses the first font dictionary and glyph 1 the second, whose matrix differs.
    [Theory]
    // No top matrix: the first dictionary's units.
    [InlineData("", "0.001 0 0 0.001 0 0", "0.0005 0 0 0.0005 0 0", 1000, "M 5 10 L 55 10 L 55 60 Z", 250)]
    // A top matrix that only passes the others on.
    [InlineData("1 0 0 1 0 0", "0.0005 0 0 0.0005 0 0", "0.001 0 0 0.001 0 0", 2000, "M 20 40 L 220 40 L 220 240 Z", 1000)]
    // A top matrix with units of its own, which the dictionaries' are relative to.
    [InlineData("0.001 0 0 0.001 0 0", "1 0 0 1 0 0", "0.5 0 0 2 7 0", 1000, "M 12 40 L 62 40 L 62 240 Z", 250)]
    [InlineData("0.001 0 0 0.001 0 0", "", "1 0 0.5 1 0 0", 1000, "M 20 20 L 120 20 L 170 120 Z", 500)]
    // A top matrix that skews and moves every glyph alike, which the text's own transform does and not the outline.
    [InlineData("0.001 0.0002 0.0003 0.001 0.1 0.2", "1 0 0 1 0 0", "0.5 0 0 0.5 3 0", 1000, "M 8 10 L 58 10 L 58 60 Z", 250)]
    // One that says nothing uses the default.
    [InlineData("", "", "0.002 0 0 0.002 0 0", 1000, "M 20 40 L 220 40 L 220 240 Z", 1000)]
    public void The_matrix_of_a_font_dictionary_comes_before_the_top_one(
        string top,
        string first,
        string second,
        int units,
        string expected,
        float advance
    )
    {
        var font = new CffBuilder
        {
            Glyphs = [Square, Square],
            Top = Numbers(top),
            Private = Code("500 #14"),
            Parts = [(Numbers(first), []), (Numbers(second), [])],
            Selection = [0, 0, 1],
        };

        FontFace alone = Load(font);
        FontFace wrapped = FontFile.Load(font.Wrap().Build(), cancellationToken: Token).Faces[0];

        Assert.Equal(units, alone.UnitsPerEm);
        Assert.Equal("M 10 20 L 110 20 L 110 120 Z", Outline(alone, 0));
        Assert.Equal(expected, Outline(alone, 1));
        Assert.Equal(expected, Outline(wrapped, 1));
        Assert.Equal(500, alone.DefaultInstance.GetAdvanceWidth(0));
        Assert.Equal(advance, alone.DefaultInstance.GetAdvanceWidth(1), 1e-3);

        static byte[] Numbers(string matrix) => matrix.Length == 0 ? [] : Matrix(matrix.Split(' '));
    }

    [Theory]
    [InlineData("#00 #00 #01 #01 #00", "0 1 1 0")]
    [InlineData("#03 #0002 #0000 #01 #0003 #00 #0004", "1 1 1 0")]
    [InlineData("#03 #0001 #0000 #01 #0100", "1 1 1 1")] // a range that runs on past the glyphs
    public void Each_glyph_uses_the_subroutines_of_its_font_dictionary(string selection, string expected)
    {
        var font = new CffBuilder
        {
            Glyphs = [.. Enumerable.Repeat(Code("0 hmoveto -107 callsubr endchar"), 4)],
            Parts = [([], [Code("7 hlineto return")]), ([], [Code("8 hlineto return")])],
            Selection = Code(selection),
        };

        FontFace face = Load(font);

        string[] widths = [.. expected.Split(' ').Select(part => part == "0" ? "7" : "8")];
        Assert.Equal(
            widths.Select(width => $"M 0 0 L {width} 0 Z"),
            Enumerable.Range(0, 4).Select(glyph => Outline(face, glyph))
        );
        // Without a charset each glyph's id is its CID.
        Assert.Equal([0, 1, 2, 3, null], Enumerable.Range(0, 5).Select(Font(face).Charset.GetId));
        Assert.Null(face.GetGlyphName(1));
        Assert.Null(Font(face).Encoding);
    }

    [Fact]
    public void A_CID_keyed_font_builds_no_accented_letters()
    {
        var font = new CffBuilder
        {
            Glyphs = [.. Enumerable.Repeat(Empty, 130), Code("0 0 65 194 endchar")],
            Parts = [([], [])],
            Selection = new byte[132],
        };

        Assert.Throws<MalformedFileException>(() => Outline(Load(font), 130));
    }

    [Theory]
    [InlineData("#1D0001869F #0F")] // the charset past the end
    [InlineData("-1 #0F")]
    [InlineData("1.5 #0F")]
    [InlineData("#0F")]
    [InlineData("#1D0001869F #10")]
    [InlineData("#1D0001869F #11")]
    [InlineData("0 #11")]
    [InlineData("10 #1D0001869F #12")]
    [InlineData("#1D0001869F 0 #12")]
    [InlineData("5 #12")]
    [InlineData("0 0 0 0 0 0 #0C07")] // a matrix that gives no units
    [InlineData("#1E1D")] // a reserved digit
    [InlineData("#1C00")] // a number cut short
    [InlineData("#0C")] // an operator cut short
    public void A_damaged_dictionary_fails_the_load(string entry)
    {
        var font = new CffBuilder { Glyphs = [Empty], TopEnd = Code(entry) };

        Assert.Throws<MalformedFileException>(() => Load(font));
    }

    [Theory]
    [InlineData("#1EFF #0C02")] // no digit
    [InlineData("#1EEEFF #0C02")] // two signs
    [InlineData("#1E9B999F #0C02")] // 9E999
    [InlineData("#1E9B99FF #0C02")] // 9E99, past a float's range
    public void A_number_that_is_none_reads_as_zero(string entry)
    {
        FontFace face = Load(new CffBuilder { Glyphs = [Empty], TopEnd = Code(entry) });

        Assert.False(face.Style.IsItalic);
    }

    [Theory]
    [InlineData("#03 #0001 #0001 #00 #0002")]
    [InlineData("#03 #0001 #0000 #00 #0000")]
    [InlineData("#03 #0000 #0000 #00")]
    public void Glyphs_the_selection_leaves_out_use_the_first_dictionary(string selection)
    {
        var font = new CffBuilder
        {
            Glyphs = [Empty],
            Parts = [([], [])],
            Selection = Code(selection),
        };

        Assert.Equal(1, Load(font).GlyphCount);
    }

    [Fact]
    public void A_dictionary_entry_takes_48_operands()
    {
        byte[] Dict(int count) => [.. Enumerable.Repeat((byte)139, count), 13];

        Assert.NotNull(Load(new CffBuilder { Glyphs = [Empty], Top = Dict(48) }));
        Assert.Throws<MalformedFileException>(() => Load(new CffBuilder { Glyphs = [Empty], Top = Dict(49) }));
    }

    [Theory]
    [InlineData("#03")]
    [InlineData("#02 #FFFF #0001")]
    public void A_damaged_charset_fails_the_load(string charset)
    {
        var font = new CffBuilder { Glyphs = [Empty, Empty, Empty], Charset = Code(charset) };

        Assert.Throws<MalformedFileException>(() => Load(font));
    }

    [Fact]
    public void A_charset_cut_short_fails_the_load()
    {
        // The data ends with the subroutine's one byte, a charset format with no ids after it.
        CffBuilder Font(int charset) =>
            new()
            {
                Glyphs = [Empty, Empty],
                Subroutines =
                [
                    [0],
                ],
                TopEnd = [29, .. Long(charset), 15],
            };

        Assert.NotNull(Load(Font(0)));
        Assert.Throws<MalformedFileException>(() => Load(Font(Font(0).Build().Length - 1)));
    }

    [Theory]
    [InlineData("#02 #00", "#00 #00")] // an encoding format that does not exist
    [InlineData("#00 #00", "#01 #00")] // selection formats
    [InlineData("#00 #00", "#00 #01")] // a font dictionary that does not exist
    [InlineData("#00 #00", "#04 #00000001 #00000000 #0000 #00000001")] // the format only version 2 has
    public void A_damaged_encoding_or_selection_fails_the_load(string encoding, string selection)
    {
        bool damagesEncoding = encoding != "#00 #00";
        var font = new CffBuilder
        {
            Glyphs = [Empty],
            Encoding = damagesEncoding ? Code(encoding) : null,
            Parts = damagesEncoding ? null : [([], [])],
            Selection = Code(selection),
        };

        Assert.Throws<MalformedFileException>(() => Load(font));
        if (damagesEncoding)
            Assert.NotNull(FontFile.Load(font.Wrap().Build(), cancellationToken: Token));
    }

    [Fact]
    public void A_CID_keyed_font_needs_its_dictionaries_and_no_predefined_charset()
    {
        var font = new CffBuilder
        {
            Glyphs = [Empty],
            Parts = [],
            Selection = [0, 0],
        };
        var named = new CffBuilder
        {
            Glyphs = [Empty],
            Parts = [([], [])],
            Selection = [0, 0],
            Top = Code("1 #0F"),
        };
        var flat = new CffBuilder
        {
            Glyphs = [Empty, Empty],
            Parts = [([], []), (Matrix("2", "0", "0", "2", "0", "0"), [])],
            Selection = [0, 0, 1],
            Top = Matrix(Thousandth, "0", "0", "0", "0", "0"),
        };

        Assert.Throws<MalformedFileException>(() => Load(font));
        Assert.Throws<MalformedFileException>(() => Load(named));
        Assert.Throws<MalformedFileException>(() => Load(flat));
    }

    [Fact]
    public void Other_kinds_of_CFF_are_unsupported()
    {
        byte[] version2 = new CffBuilder { Glyphs = [Empty] }.Build();
        version2[0] = 2;
        byte[] shortHeader = new CffBuilder { Glyphs = [Empty] }.Build();
        shortHeader[2] = 3;

        Assert.Throws<UnsupportedFormatException>(() => Load(version2));
        Assert.Throws<UnsupportedFormatException>(() => Load(new CffBuilder { Glyphs = [Empty], Top = Code("1 #0C06") }));
        Assert.Throws<MalformedFileException>(() => Load(shortHeader));
        Assert.Throws<MalformedFileException>(() => Load(new CffBuilder { Glyphs = [] }));
        Assert.Throws<MalformedFileException>(() => Load([]));
    }

    [Fact]
    public void An_sfnt_font_needs_a_program_for_every_glyph()
    {
        var font = new CffBuilder { Glyphs = [Empty, Square], Top = Code("0 0 0 0 0 0 #0C07") };
        SfntBuilder tables = font.Wrap();

        // The matrix of a font without font dictionaries is not used in an sfnt font, whose head table rules.
        FontFace face = FontFile.Load(tables.Build(), cancellationToken: Token).Faces[0];
        Assert.Equal("M 10 20 L 110 20 L 110 120 Z", Outline(face, 1));
        Assert.Equal("space", face.GetGlyphName(1));
        Assert.Equal(
            1,
            FontFile.Load(tables.Set("maxp", [0, 0, 0x50, 0, 0, 1]).Build(), cancellationToken: Token).Faces[0].GlyphCount
        );
        tables.Set("maxp", [0, 0, 0x50, 0, 0, 3]).Set("hmtx", Words(500, 0, 0, 0));
        Assert.Throws<MalformedFileException>(() => FontFile.Load(tables.Build(), cancellationToken: Token));
    }

    [Fact]
    public void A_damaged_entry_of_a_list_fails_alone()
    {
        var font = new CffBuilder { Glyphs = [Square, Square, Square], Charset = [0, .. Words(34, 35)] };
        byte[] data = font.Build();
        int glyphs = data.AsSpan().LastIndexOf((ReadOnlySpan<byte>)[0, 3, 4, 0, 0, 0, 1]);
        Long(60_000).CopyTo(data, glyphs + 3 + 8);

        FontFace face = Load(data);

        Assert.NotNull(Outline(face, 0));
        Assert.Throws<MalformedFileException>(() => Outline(face, 1));
        Assert.Throws<MalformedFileException>(() => Outline(face, 2));
        Assert.Equal("B", face.GetGlyphName(2));
    }

    // Every font dictionary names its private one, and a hostile font could let all of them name the same long one.
    [Fact]
    public void Dictionaries_are_charged_to_the_load()
    {
        var font = new CffBuilder
        {
            Glyphs = [Empty],
            Private = [.. Enumerable.Repeat(Code("0 #06"), 2_500).SelectMany(code => code)],
            Parts = [.. Enumerable.Range(0, 50).Select(_ => (Array.Empty<byte>(), Array.Empty<byte[]>()))],
            Selection = [0, 0],
        };

        Assert.NotNull(Load(font.Build(), new FontLimits { MaxDecompressedBytes = 300_000 }));
        Assert.Throws<ImageLimitExceededException>(() => Load(font.Build(), new FontLimits { MaxDecompressedBytes = 200_000 }));
    }

    // Damage anywhere fails the load or one glyph with a format failure, or changes the shape, and nothing else.
    [Theory]
    [InlineData("small-sans-cff-bare")]
    [InlineData("synth-cid-fd-matrix-bare")]
    [InlineData("synth-cff-operators")]
    public void Damaged_fonts_fail_in_the_expected_ways(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        ReadOnlyMemory<byte> sound = FontCorpus.Read(row.File);
        if (!row.IsBareCff)
            Assert.True(FontFile.Load(sound, cancellationToken: Token).Faces[0].TryGetTable("CFF ", out sound));

        var random = new Random(20261215);
        (int loaded, int drawn, int refused) = (0, 0, 0);
        for (int round = 0; round < 3_000; round++)
        {
            byte[] damaged = sound.ToArray();
            for (int i = random.Next(6); i >= 0; i--)
                damaged[random.Next(damaged.Length)] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));
            FontFace face;
            try
            {
                face = Load(damaged, new FontLimits { MaxGlyphWork = 100_000, MaxDecompressedBytes = 16_777_216 });
            }
            catch (FileFormatException e) when (IsExpected(e) || e is UnsupportedFormatException)
            {
                continue;
            }

            loaded++;
            for (int glyph = 0; glyph < Math.Min(face.GlyphCount, 20); glyph++)
            {
                _ = face.GetGlyphName((ushort)glyph);
                Assert.True(float.IsFinite(face.DefaultInstance.GetAdvanceWidth((ushort)glyph)));
                var sink = new OutlineRecorder();
                try
                {
                    FontBounds? box = face.DefaultInstance.GetOutline((ushort)glyph, sink, Token);
                    Assert.Equal(sink.Steps.Count == 0, box is null);
                    Assert.All(sink.Steps.SelectMany(step => step.Values), value => Assert.True(float.IsFinite(value)));
                    drawn++;
                }
                catch (FileFormatException e) when (IsExpected(e))
                {
                    Assert.Empty(sink.Steps);
                    refused++;
                }
            }
        }

        Assert.InRange(loaded, 500, 2_999);
        Assert.InRange(drawn, 1_000, int.MaxValue);
        Assert.InRange(refused, 100, int.MaxValue);

        static bool IsExpected(FileFormatException e) => e is MalformedFileException or ImageLimitExceededException;
    }

    private static CffFont Font(FontFace face) => ((CffFace)face.Data).Font;

    private static FontFace Load(CffBuilder font) => Load(font.Build());

    private static FontFace Load(byte[] font, FontLimits? limits = null) =>
        FontFile.Load(font, new FontLoadOptions { Format = FontFormat.Cff, Limits = limits ?? FontLimits.Default }, Token).Faces[
            0
        ];

    private static string Outline(FontFace face, int glyph)
    {
        var sink = new OutlineRecorder();
        face.DefaultInstance.GetOutline((ushort)glyph, sink, Token);
        return sink.ToString();
    }
}
