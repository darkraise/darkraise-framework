using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Type1;
using Xunit;
using static Darkraise.Tests.Fonts.Type1Builder;
using TextEncoding = System.Text.Encoding;

namespace Darkraise.Tests.Fonts;

/// <summary>The containers, dictionaries, encodings and lists of Type1 fonts, and how damaged ones fail.</summary>
public sealed class Type1FontTests
{
    private const string Square = "M 10 0 L 110 0 L 110 100 Z";

    private static readonly byte[] Empty = Code("0 250 hsbw endchar");
    private static readonly byte[] Letter = Code("10 600 hsbw 0 hmoveto 100 hlineto 100 vlineto closepath endchar");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Containers => ["bytes", "hex", "segments", "no trailer", "no closing segment"];

    [Theory]
    [MemberData(nameof(Containers))]
    public void Every_container_gives_the_same_font(string container)
    {
        (string, byte[])[] glyphs = [(".notdef", Empty), ("A", Letter)];
        var plain = new Type1Builder { Glyphs = glyphs };
        byte[] font = container switch
        {
            "bytes" => plain.Build(),
            "hex" => new Type1Builder { Glyphs = glyphs, IsHex = true }.Build(),
            "segments" => plain.BuildSegmented(),
            "no trailer" => new Type1Builder { Glyphs = glyphs, Trailer = "" }.Build(),
            _ => plain.BuildSegmented()[..^2],
        };

        FontFace face = Load(font);

        Assert.Equal(FontFormat.Type1, face.Format);
        Assert.Equal("Hand", face.Names.PostScriptName);
        Assert.Equal(2, face.GlyphCount);
        Assert.Equal(Square, Outline(face, 1));
        Assert.False(face.TryGetTable("CFF ", out _));
    }

    // White space never starts the encrypted bytes, so all of it belongs to the text before.
    [Theory]
    [InlineData(" ")]
    [InlineData("\r")]
    [InlineData("\r\n")]
    [InlineData("\n\n")]
    [InlineData(" \t\r\n ")]
    public void Any_line_end_may_stand_before_the_encrypted_part(string separator)
    {
        foreach (bool isHex in (bool[])[false, true])
        {
            var font = new Type1Builder
            {
                Separator = separator,
                IsHex = isHex,
                Glyphs = [(".notdef", Letter)],
            };

            Assert.Equal(Square, Outline(Load(font), 0));
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public void The_programs_follow_the_fonts_padding(int padding)
    {
        FontFace face = Load(
            new Type1Builder
            {
                Padding = padding,
                Subroutines = [(0, Code("100 hlineto return"))],
                Glyphs = [(".notdef", Code("10 600 hsbw 0 hmoveto 0 callsubr 100 vlineto closepath endchar"))],
            }
        );

        Assert.Equal(Square, Outline(face, 0));
        Assert.Equal(padding, Font(face).ProgramPadding);
    }

    [Fact]
    public void A_font_describes_itself_from_its_dictionary()
    {
        const string dictionary = """
            12 dict begin % a comment with ( and { and eexec
            /FontInfo 9 dict dup begin
            /version (1.5) readonly def
            /Notice (Copyright \(c\) (2026) eexec) readonly def
            /FullName (Hand Sans \102old) readonly def
            /FamilyName (Hand\
             Sans) readonly def
            /Weight (Bold) readonly def
            /ItalicAngle -12.5 def
            /isFixedPitch true def
            /UnderlinePosition -120 def
            /UnderlineThickness 40 def
            end readonly def
            /FontName /Hand-Bold def
            /FontType 1 def
            /PaintType 0 def
            /FontMatrix {.0005 0 0 5e-4 0 0} readonly def
            /FontBBox{-5 -200 900 800}readonly def
            /UniqueID 8#17 def
            systemdict /currentpacking known {currentpacking true setpacking /FontName /Wrong def} if
            """;
        byte[] font = new Type1Builder { Dictionary = dictionary, Glyphs = [(".notdef", Empty)] }.Build();
        using IByteSource source = ByteSource.FromMemory(font);

        FontFace face = Load(font);
        FontInfo info = Assert.Single(FontFile.ReadInfo(source, new FontLoadOptions(), Token));

        Assert.Equal(("Hand-Bold", "Hand Sans"), (face.Names.PostScriptName, face.Names.Family));
        Assert.Equal(("Hand Sans Bold", "1.5"), (face.Names.FullName, face.Names.Version));
        Assert.Equal(
            (700, true, true, true),
            (face.Style.WeightClass, face.Style.IsBold, face.Style.IsItalic, face.Style.IsMonospaced)
        );
        Assert.Equal((FontFormat.Type1, "Hand Sans Bold"), (info.Format, info.Names.FullName));
        Assert.Equal(face.Style, info.Style);
        Assert.Equal(2_000, face.UnitsPerEm);
        Assert.Equal(new FontMatrix(0.0005, 0, 0, 0.0005, 0, 0), face.FontMatrix);
        Assert.Equal(new FontBounds(-5, -200, 900, 800), face.Bounds);
        FontMetrics metrics = face.DefaultInstance.Metrics;
        Assert.Equal((800, -200, 0), (metrics.Ascender, metrics.Descender, metrics.LineGap));
        Assert.Equal((-100f, 40f), (metrics.UnderlinePosition, metrics.UnderlineThickness));
        Assert.Null(metrics.CapHeight);
    }

    // Programs in the plain text ask for an entry by its name and define nothing.
    [Fact]
    public void A_name_without_a_value_changes_nothing()
    {
        FontFace face = Load(
            new Type1Builder
            {
                Dictionary =
                    "/FontName /Hand def /Weight (Bold) def /ItalicAngle 5 def /FontBBox [1 2 3 4] def "
                    + "/FontName get /Weight get /ItalicAngle get /FontBBox get /FontMatrix get /FontType get /Weight {(Thin)}",
                Encoding = "/Encoding StandardEncoding def /Encoding get /Encoding {}",
                Glyphs = [(".notdef", Empty)],
            }
        );

        Assert.Equal(("Hand", 700, true), (face.Names.PostScriptName, face.Style.WeightClass, face.Style.IsItalic));
        Assert.Equal(new FontBounds(1, 2, 3, 4), face.Bounds);
        Assert.Equal(1_000, face.UnitsPerEm);
        Assert.Same(Type1Encoding.Standard, Font(face).Dictionary.Encoding);
    }

    [Theory]
    [InlineData(1_024, true)]
    [InlineData(1_025, false)]
    public void A_string_past_1024_bytes_is_no_name(int length, bool isKept)
    {
        string text = new('x', length);
        byte[] font = new Type1Builder { Dictionary = $"/FullName ({text}) def", Glyphs = [(text, Empty)] }.Build();

        if (isKept)
        {
            Assert.Equal((text, text), (Load(font).Names.FullName, Load(font).GetGlyphName(1)));
            return;
        }

        // A font without names is of use, and one whose glyphs cannot be told apart is not.
        using IByteSource source = ByteSource.FromMemory(font);
        Assert.Null(Assert.Single(FontFile.ReadInfo(source, new FontLoadOptions(), Token)).Names.FullName);
        Assert.Throws<MalformedFileException>(() => Load(font));
    }

    [Theory]
    [InlineData(@"a\nb\r\t\b\f\\\(\)\q", "a\nb\r\t\b\f\\()q")]
    [InlineData(@"\101\60\0601\777", "A001ÿ")]
    [InlineData("a\r\nb\rc\nd", "a\nb\nc\nd")]
    [InlineData("a\\\r\nb\\\rc\\\nd", "abcd")]
    [InlineData("(a(b))", "(a(b))")]
    [InlineData("é", "é")]
    public void Strings_follow_PostScripts_escapes(string written, string expected)
    {
        Assert.Equal(
            expected,
            Load(new Type1Builder { Dictionary = $"/FullName ({written}) def", Glyphs = [(".notdef", Empty)] }).Names.FullName
        );
    }

    [Theory]
    [InlineData(
        "256 array 0 1 255 {1 index exch /.notdef put} for dup 65 /A put dup 8#102/B put dup 16#43 /C put dup 67/.notdef put dup 8#108 /D put dup 99#1 /E put",
        "65=A 66=B"
    )]
    [InlineData("256 array dup 65 /A put dup 300 /B put dup -1 /C put dup /D put dup 66 /E put", "65=A 66=E")]
    [InlineData("256 array dup 65 /A put dup 65 /B put", "65=B")]
    [InlineData("[/A /.notdef /B 0 /C]", "0=A 2=B 4=C")]
    public void An_encoding_written_out_names_the_codes(string written, string expected)
    {
        IReadOnlyList<string?> encoding = Encoding($"/Encoding {written} readonly def")!;

        Assert.Equal(256, encoding.Count);
        Assert.Equal(
            expected,
            string.Join(' ', encoding.Select((name, code) => name is null ? "" : $"{code}={name}").Where(entry => entry != ""))
        );
    }

    // The glyph list gives the names' characters, which are the codes of ISO 8859-1 but where PostScript differs.
    [Fact]
    public void The_Latin1_encoding_is_PostScripts()
    {
        IReadOnlyList<string?> encoding = Encoding("/Encoding ISOLatin1Encoding def")!;
        string[] others = ["quoteright", "minus", "quoteleft"];

        Assert.Equal(256, encoding.Count);
        Assert.Equal(others, new[] { 39, 45, 96 }.Select(code => encoding[code]));
        foreach (int code in Enumerable.Range(32, 95).Except([39, 45, 96]).Concat(Enumerable.Range(160, 96)))
        {
            string expected =
                code == 160 ? " "
                : code == 173 ? "-"
                : ((char)code).ToString();
            Assert.Equal(expected, GlyphList.ToUnicode(encoding[code]!));
        }

        Assert.Equal(("dotlessi", null, "ring"), (encoding[144], encoding[153], encoding[154]));
        Assert.Equal((null, "hungarumlaut", "caron"), (encoding[156], encoding[157], encoding[159]));
        Assert.All(Enumerable.Range(0, 32).Concat(Enumerable.Range(127, 17)), code => Assert.Null(encoding[code]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/Encoding WinAnsiEncoding def")]
    public void An_encoding_that_is_missing_or_not_PostScripts_is_null(string entry)
    {
        Assert.Null(Encoding(entry));
    }

    [Fact]
    public void Glyph_0_is_the_missing_one()
    {
        FontFace moved = Load(new Type1Builder { Glyphs = [("A", Letter), ("B", Empty), (".notdef", Empty), ("C", Empty)] });
        FontFace added = Load(new Type1Builder { Glyphs = [("A", Letter), ("B", Empty)] });

        Assert.Equal([".notdef", "B", "A", "C", null], Names(moved, 5));
        Assert.Equal(Square, Outline(moved, 2));
        Assert.True(moved.CharacterMap!.TryGetGlyph('A', out ushort glyph));
        Assert.Equal(2, glyph);
        // An accented letter finds its parts where they moved to.
        FontFace accented = Load(
            new Type1Builder { Glyphs = [("A", Letter), ("B", Code("0 600 hsbw 0 0 0 65 65 seac")), (".notdef", Empty)] }
        );
        Assert.Equal("M 10 0 L 110 0 L 110 100 Z M 10 0 L 110 0 L 110 100 Z", Outline(accented, 1));
        // A font without one gets an empty one.
        Assert.Equal([".notdef", "B", "A", null], Names(added, 4));
        Assert.Equal((0, ""), (added.DefaultInstance.GetAdvanceWidth(0), Outline(added, 0)));
        Assert.Equal((600, Square), (added.DefaultInstance.GetAdvanceWidth(2), Outline(added, 2)));

        static IEnumerable<string?> Names(FontFace face, int count) =>
            Enumerable.Range(0, count).Select(glyph => face.GetGlyphName((ushort)glyph));
    }

    [Fact]
    public void The_glyph_names_give_the_character_map()
    {
        FontFace face = Load(
            new Type1Builder
            {
                Glyphs =
                [
                    (".notdef", Empty),
                    ("u1F600", Empty),
                    ("A", Empty),
                    ("uni0041", Empty),
                    ("f_i", Empty),
                    ("B.alt", Empty),
                    ("g7", Empty),
                ],
            }
        );

        CharacterMap map = Assert.Single(face.CharacterMaps);
        Assert.Same(map, face.CharacterMap);
        Assert.Equal((0, 4, 12), (map.PlatformId, map.EncodingId, map.Format));
        // The first of two glyphs has the character, and a name of two characters none.
        Assert.Equal([new('A', 2), new('B', 5), new(0x1F600, 1)], map.EnumerateMappings(Token));
        Assert.Null(Load(new Type1Builder { Glyphs = [(".notdef", Empty), ("g1", Empty)] }).CharacterMap);
    }

    [Fact]
    public void A_glyph_defined_twice_has_its_last_program()
    {
        FontFace face = Load(new Type1Builder { Glyphs = [(".notdef", Empty), ("A", Empty), ("B", Empty), ("A", Letter)] });

        Assert.Equal((3, "A", "B"), (face.GlyphCount, face.GetGlyphName(1), face.GetGlyphName(2)));
        Assert.Equal(Square, Outline(face, 1));
    }

    [Theory]
    [InlineData("NP", "ND")]
    [InlineData("|", "|-")]
    [InlineData("noaccess put", "noaccess def")]
    [InlineData("readonly put", "readonly def")]
    public void Entries_are_stored_by_any_operator(string storeSubroutine, string storeGlyph)
    {
        FontFace face = Load(
            new Type1Builder
            {
                StoreSubroutine = storeSubroutine,
                StoreGlyph = storeGlyph,
                // A subset keeps the numbers of the subroutines it keeps.
                Subroutines = [(3, Code("100 hlineto return")), (900, Code("100 vlineto return"))],
                Glyphs =
                [
                    (".notdef", Empty),
                    ("A", Code("10 600 hsbw 0 hmoveto 3 callsubr 900 callsubr closepath endchar")),
                    ("B", Empty),
                ],
            }
        );

        Assert.Equal((3, Square), (face.GlyphCount, Outline(face, 1)));
        Assert.Equal([3, 900], Font(face).Subroutines.Keys);
    }

    // Ways fonts are written that the plain layout above does not show.
    [Theory]
    [InlineData("/CharStrings 2 dict def Private begin CharStrings begin /A 3 RD abc ND end")]
    [InlineData("/Subrs [] def /CharStrings 1 dict dup begin /A 3 RD abc ND end")]
    [InlineData("/Subrs 0 array def /CharStrings 1 dict dup begin /A 3 RD abc ND end")]
    [InlineData(
        "/Subrs 1 array dup 0 3 RD xyz NP ND /Subrs 1 array dup 0 1 RD x NP ND /CharStrings 1 dict dup begin /A 3 RD abc ND end"
    )]
    [InlineData("/OtherSubrs [{} {(}) /CharStrings 5} {<7D>} %}\n {}] ND /CharStrings 1 dict dup begin /A 3 RD abc ND end")]
    [InlineData("/CharStrings 1 dict dup begin /A 3 RD abc ND end closefile ) } (")]
    [InlineData("/CharStrings 1 dict dup begin /A 3 RD abc ND end")]
    public void Other_layouts_are_read(string text)
    {
        Type1Font font = Font(LoadSecret("/Private 5 dict dup begin /lenIV -1 def " + text));

        Assert.Equal([".notdef", "A"], font.GlyphNames);
        Assert.Equal("abc"u8, font.Programs[1].Span);
        Assert.All(font.Subroutines, entry => Assert.Equal((0, "xyz"), (entry.Key, Text(entry.Value))));
    }

    [Fact]
    public void Glyphs_before_the_private_dictionary_are_read()
    {
        Type1Font font = Font(
            LoadSecret("/CharStrings 1 dict dup begin /A 3 RD abc ND end /Private 5 dict dup begin /lenIV -1 def end closefile")
        );

        Assert.Equal((-1, "abc"), (font.ProgramPadding, Text(font.Programs[1])));
    }

    [Theory]
    [InlineData("/Private 5 dict dup begin")]
    [InlineData("/Private 5 dict dup begin /CharStrings 0 dict dup begin end")]
    [InlineData("/CharStrings 1 dict dup begin /A 3 RD abc ND")]
    [InlineData("/CharStrings 1 dict dup begin /A 9 RD abc ND end")]
    [InlineData("/CharStrings 1 dict dup begin /A 2147483647 RD abc ND end")]
    [InlineData("/CharStrings 1 dict dup begin /A -1 RD abc ND end")]
    [InlineData("/CharStrings 1 dict dup begin /A 1.5 RD abc ND end")]
    [InlineData("/CharStrings 1 dict dup begin /A RD abc ND end")]
    [InlineData("/CharStrings 1 dict dup begin /A {} ND end")]
    // Shorter than its padding of four bytes.
    [InlineData("/CharStrings 1 dict dup begin /A 3 RD abc ND end /Private")]
    [InlineData("/lenIV -2 def /CharStrings 1 dict dup begin /A 3 RD abc ND end")]
    [InlineData("/lenIV 256 def /CharStrings 1 dict dup begin /A 3 RD abc ND end")]
    [InlineData("/lenIV /x def /CharStrings 1 dict dup begin /A 3 RD abc ND end")]
    [InlineData("/lenIV -1 def /Subrs 1 array dup 1 3 RD abc NP ND /CharStrings 1 dict dup begin /A 3 RD abc ND end")]
    [InlineData("/lenIV -1 def /Subrs 1 array dup -1 3 RD abc NP ND /CharStrings 1 dict dup begin /A 3 RD abc ND end")]
    [InlineData("/lenIV -1 def /Subrs 1 array dup 0 3")]
    [InlineData("/Private ) def")]
    [InlineData("/Private (abc")]
    [InlineData("/Private (abc\\")]
    [InlineData("/Private <abc")]
    [InlineData("/Private {{}")]
    public void A_damaged_encrypted_part_fails_the_load(string text)
    {
        Assert.Throws<MalformedFileException>(() => LoadSecret(text));
    }

    [Theory]
    [InlineData("/FontMatrix [0.001 0 0 0.001 0] def")]
    [InlineData("/FontMatrix [0.001 0 0 0.001 0 0 0] def")]
    [InlineData("/FontMatrix [0.001 0 0 0.001 0 /x] def")]
    [InlineData("/FontMatrix [0 0 0 0.001 0 0] def")]
    [InlineData("/FontMatrix [0.001 0 0 0.001 0 0")]
    [InlineData("/FontBBox {0 0 0} def")]
    [InlineData("/FontBBox {{0 0 0 0}} def")]
    [InlineData("/FontBBox {0 0 0 1e39} def")]
    [InlineData("/UnderlinePosition 1e39 def")]
    [InlineData("/Notice (abc")]
    public void A_damaged_dictionary_fails_the_load(string entry)
    {
        Assert.Throws<MalformedFileException>(() => Load(new Type1Builder { Dictionary = entry, Glyphs = [(".notdef", Empty)] }));
    }

    [Fact]
    public void Damaged_containers_fail_the_load()
    {
        byte[] segments = new Type1Builder { Glyphs = [(".notdef", Empty)] }.BuildSegmented();
        byte[] clear = Segment(1, "%!PS-AdobeFont-1.0: Hand\ncurrentfile eexec "u8.ToArray());

        Assert.Equal(1, Load(segments).GlyphCount);
        Assert.Equal(1, Load(segments[..^100]).GlyphCount);
        foreach (
            byte[] damaged in (byte[][])
                [
                    [0x80, 1],
                    [0x80, 1, 9, 0, 0, 0, 1],
                    [0x80, 1, 0xFF, 0xFF, 0xFF, 0xFF, 1],
                    [.. clear, 0x80],
                    [.. clear, 0x80, 4, 0, 0, 0, 0],
                    [.. clear, 7, 7, 7, 7, 7, 7, 7, 7],
                    // Nothing encrypted, less than its padding, and an odd digit.
                    clear,
                    [.. clear, .. Segment(2, [200, 201, 202])],
                    "%!PS-AdobeFont-1.0: Hand\ncurrentfile eexec ABCDEF0"u8.ToArray(),
                    "%!PS-AdobeFont-1.0: Hand\n/FontName /Hand def"u8.ToArray(),
                    "%!PS-AdobeFont"u8.ToArray(),
                ]
        )
        {
            Assert.Throws<MalformedFileException>(() => Load(damaged));
        }
    }

    [Fact]
    public void Procedures_nest_up_to_their_limit()
    {
        Assert.Equal(1, Nested(64, FontLimits.Default).GlyphCount);
        Assert.Throws<ImageLimitExceededException>(() => Nested(65, FontLimits.Default));
        Assert.Throws<ImageLimitExceededException>(() => Nested(3, new FontLimits { MaxPostScriptNesting = 2 }));
        Assert.Equal(256, new FontLimits { MaxPostScriptNesting = 256 }.MaxPostScriptNesting);
        Assert.Throws<ArgumentOutOfRangeException>(() => new FontLimits { MaxPostScriptNesting = 257 });

        static FontFace Nested(int depth, FontLimits limits) =>
            Load(
                new Type1Builder
                {
                    Dictionary = $"/Deep {new string('{', depth)}{new string('}', depth)} def",
                    Glyphs = [(".notdef", Empty)],
                }.Build(),
                limits
            );
    }

    // What the load decrypts and keeps is charged before it is allocated.
    [Fact]
    public void The_unpacked_bytes_are_capped()
    {
        byte[] font = new Type1Builder { Trailer = "", Glyphs = [(".notdef", [.. Empty, .. new byte[10_000]])] }.Build();

        Assert.Equal(1, Load(font, new FontLimits { MaxDecompressedBytes = 12_000 }).GlyphCount);
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Load(font, new FontLimits { MaxDecompressedBytes = 10_000 }));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal(font.Length, largest);
    }

    [Fact]
    public async Task A_font_as_long_as_the_file_cap_loads_everywhere()
    {
        byte[] font = new Type1Builder { Glyphs = [(".notdef", Empty)] }.Build();
        var exact = new FontLoadOptions { Limits = new FontLimits { MaxFileBytes = font.Length } };
        using IByteSource source = ByteSource.FromMemory(font);
        using var stream = new MemoryStream(font);

        Assert.Equal("Hand", Assert.Single(await FontFile.ReadInfoAsync(source, exact, Token)).Names.PostScriptName);
        Assert.Equal("Hand", (await FontFile.ReadAsync(stream, exact, Token)).Faces[0].Names.PostScriptName);
    }

    // The second buffer is the decrypted part, which is there before its text is read.
    [Fact]
    public void Cancelling_stops_a_load_under_way()
    {
        byte[] font = new Type1Builder { Glyphs = [(".notdef", Empty)] }.Build();
        using var cancelling = new CancellationTokenSource();
        int allocations = 0;
        AllocationHook.Requested = _ =>
        {
            if (++allocations == 2)
                cancelling.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => FontFile.Load(font, cancellationToken: cancelling.Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    // Damage anywhere fails the load or one glyph with a format failure, or changes the shape, and nothing else.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Damaged_fonts_fail_in_the_expected_ways(bool isSecretDamaged)
    {
        FontCorpusCase row = FontCorpus.Case("small-heros-pfa");
        FontCorpus.Require(row);
        byte[] sound = FontCorpus.Read(row.File);
        string secret = "";
        if (isSecretDamaged)
        {
            ReadOnlySpan<byte> cipher = sound.AsSpan(sound.AsSpan().IndexOf("eexec "u8) + 6);
            var context = new LoadContext(FontLimits.Default, Token);
            secret = TextEncoding.Latin1.GetString(Type1Data.DecryptPrivate(cipher, context).Span);
            secret = secret[..(secret.IndexOf("closefile", StringComparison.Ordinal) + 9)];
        }

        // The programs lie behind 700 subroutines, so half the damage goes to the last thousand bytes.
        var random = new Random(20261215);
        (int loaded, int drawn, int refused) = (0, 0, 0);
        for (int round = 0; round < 1_500; round++)
        {
            byte[] damaged = isSecretDamaged ? TextEncoding.Latin1.GetBytes(secret) : [.. sound];
            int length = isSecretDamaged ? damaged.Length : 1_200;
            for (int i = random.Next(8); i >= 0; i--)
            {
                int from = isSecretDamaged && random.Next(2) == 0 ? length - 1_000 : 0;
                damaged[random.Next(from, length)] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));
            }

            FontFace face;
            try
            {
                face = Load(
                    isSecretDamaged ? Secret(damaged) : damaged,
                    new FontLimits { MaxGlyphWork = 100_000, MaxDecompressedBytes = 16_777_216 }
                );
            }
            catch (FileFormatException e) when (IsExpected(e) || e is UnsupportedFormatException)
            {
                continue;
            }

            loaded++;
            for (int glyph = 0; glyph < face.GlyphCount; glyph++)
            {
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

        Assert.InRange(loaded, 100, 1_499);
        Assert.InRange(drawn, 500, int.MaxValue);
        Assert.InRange(refused, isSecretDamaged ? 20 : 0, int.MaxValue);

        static bool IsExpected(FileFormatException e) => e is MalformedFileException or ImageLimitExceededException;
    }

    private static IReadOnlyList<string?>? Encoding(string entry) =>
        Font(Load(new Type1Builder { Encoding = entry, Glyphs = [(".notdef", Empty)] })).Dictionary.Encoding;

    private static string Text(ReadOnlyMemory<byte> bytes) => TextEncoding.Latin1.GetString(bytes.Span);

    private static Type1Font Font(FontFace face) => ((Type1Face)face.Data).Font;

    private static FontFace Load(Type1Builder font) => Load(font.Build());

    private static FontFace Load(byte[] font, FontLimits? limits = null) =>
        FontFile.Load(font, new FontLoadOptions { Limits = limits ?? FontLimits.Default }, Token).Faces[0];

    // A font whose encrypted part is this text.
    private static FontFace LoadSecret(string text) => Load(Secret(text));

    private static byte[] Secret(string text) => Secret(TextEncoding.Latin1.GetBytes(text));

    private static byte[] Secret(byte[] text) =>
        [.. "%!PS-AdobeFont-1.0: Hand\ncurrentfile eexec\n"u8, .. Type1Builder.EncryptPart(text)];

    private static string Outline(FontFace face, int glyph)
    {
        var sink = new OutlineRecorder();
        face.DefaultInstance.GetOutline((ushort)glyph, sink, Token);
        return sink.ToString();
    }
}
