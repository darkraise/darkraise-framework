using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Jbig2;
using static Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures.Jbig2CodedBits;

namespace Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures;

// What the corpus does not try: data written by hand, and where the origin departs from T.88.
public sealed class Jbig2ProcedureTests
{
    // Tables B.4 (height), B.3 (width) and B.1 (sizes and export runs). One class of height 2 with the widths 3, 0 and 2,
    // its bitmap as it is: 101 11 over 010 00. All three symbols are exported.
    private const string ThreeSymbols = "10" + "1110 000" + "11111110 11111101" + "110" + "111110" + "0 0000" + "00000000";

    private const string AllExported = "0 0000" + "0 0011";

    [Fact]
    public void A_symbol_without_pixels_counts_and_moves_the_next_instance()
    {
        Jbig2SymbolDictionary dictionary = ThreeSymbolDictionary(Work());

        Assert.Equal([(3, 2), (0, 2), (2, 2)], dictionary.Exported.Select(symbol => (symbol.Width, symbol.Height)));
        Assert.Equal([0b1010_0000, 0b0100_0000], dictionary.Exported[0].Data);
        Assert.Equal([0b1100_0000, 0b0000_0000], dictionary.Exported[2].Data);

        // The identifiers' codes are 0, 10 and 11. S goes 0, then 2 + 1, back one for the symbol of width 0 (6.4.5), on
        // one again, so the last symbol stands beside the first.
        Jbig2Bitmap region = Jbig2Procedures.Text(TextParameters(dictionary.Exported, 3), ThreeInstances(), Work());

        Assert.Equal([0b1011_1000, 0b0100_0000], region.Data);
    }

    // 6.5.8.2 with REFAGGNINST 0, which the origin reads as a text region of no instances too.
    [Fact]
    public void A_symbol_of_no_instances_is_white()
    {
        byte[] data = Bytes("10" + "1110 000" + "0 0000" + "111110" + "0 0000" + "0 0001");

        Jbig2SymbolDictionary dictionary = Jbig2Procedures.SymbolDictionary(
            DictionaryParameters(1) with
            {
                RefinementAggregate = true,
                RefinementAdaptive = [new Jbig2At(-1, -1), new Jbig2At(-1, -1)],
                AggregateInstances = Jbig2HuffmanTable.Standard(1),
            },
            data,
            Work()
        );

        Jbig2Bitmap symbol = Assert.Single(dictionary.Exported);
        Assert.Equal((3, 2), (symbol.Width, symbol.Height));
        Assert.Equal([0, 0], symbol.Data);
    }

    // 6.5.8.2 step 1 has no exception for a symbol without pixels, whose instances the origin does not read. A symbol 3
    // pixels wide of no instances, then one of width 0 made by refining it: the identifier 0, no offsets, one byte.
    [Fact]
    public void A_symbol_without_pixels_codes_its_instances()
    {
        byte[] data =
        [
            .. Bytes("10" + "1110 000" + "0 0000" + "11111110 11111101" + "0 0001" + "0" + "0" + "0" + "0 0001"),
            0x00,
            .. Bytes("111110" + "0 0000" + "0 0010"),
        ];

        Jbig2SymbolDictionary dictionary = Jbig2Procedures.SymbolDictionary(
            DictionaryParameters(2) with
            {
                RefinementAggregate = true,
                RefinementAdaptive = [new Jbig2At(-1, -1), new Jbig2At(-1, -1)],
                AggregateInstances = Jbig2HuffmanTable.Standard(1),
            },
            data,
            Work()
        );

        Assert.Equal([(3, 2), (0, 2)], dictionary.Exported.Select(symbol => (symbol.Width, symbol.Height)));
    }

    // Heights by B.4, widths by B.3, then B.1; a lone 0 after a size is the fill to the next byte.
    [Theory]
    [InlineData("10 111110 0 0001 000", "ends early")]
    [InlineData("10 11111111 00000000000000000000000000000000", "257 pixels")]
    [InlineData("11111 11111111111111111111111111111111", "past what T.88 codes")]
    [InlineData("10 0 0 0 0", "more than its 3 symbols")]
    [InlineData("0 0 0 0 111110 0 0000 0" + "0 0000 0 0100", "run 4 symbols on from 0 of 3")]
    [InlineData("0 0 0 0 111110 0 0000 0" + "0 0001 0 0011", "run 3 symbols on from 1 of 3")]
    public void A_damaged_symbol_dictionary_is_malformed(string bits, string message) =>
        Assert.Contains(
            message,
            Assert
                .Throws<MalformedFileException>(() =>
                    Jbig2Procedures.SymbolDictionary(DictionaryParameters(3), Bytes(bits), Work())
                )
                .Message,
            StringComparison.Ordinal
        );

    // The origin reads an out-of-band value as 0 wherever it does not look for one.
    [Fact]
    public void An_out_of_band_height_is_malformed()
    {
        Jbig2SymbolDictionaryParameters parameters = DictionaryParameters(3) with { DeltaHeight = Jbig2HuffmanTable.Standard(2) };

        Assert.Throws<MalformedFileException>(() =>
            Jbig2Procedures.SymbolDictionary(parameters, Bytes("111111" + ThreeSymbols), Work())
        );
    }

    [Theory]
    [InlineData("1111", "a code its table does not have")]
    [InlineData("0 0000", "ends early")]
    public void A_damaged_text_region_is_malformed(string bits, string message)
    {
        // Two symbols whose identifiers are 0 and 10: 11 is no code.
        IReadOnlyList<Jbig2Bitmap> symbols = [new Jbig2Bitmap(1, 1), new Jbig2Bitmap(1, 1)];
        byte[] data = [.. IdentifierTable("011"), .. Bytes("0 0 00 0000000" + bits)];

        MalformedFileException exception = Assert.Throws<MalformedFileException>(() =>
            Jbig2Procedures.Text(TextParameters(symbols, 9), data, Work())
        );
        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    // RUNCODE32 repeats the length before it, of which there is none at the first symbol. PDFium reads zeros there: the
    // fourth symbol alone has a code.
    [Fact]
    public void An_identifier_run_that_repeats_nothing_gives_symbols_without_a_code()
    {
        IReadOnlyList<Jbig2Bitmap> symbols = [new(1, 1), new(1, 1), new(1, 1), new(2, 1)];
        symbols[3].Fill(black: true);

        // The lengths 1 of RUNCODE1 and RUNCODE32: "1 00" repeats three times, and "0" is the length 1.
        byte[] identifiers = Bytes("0000 0001" + string.Concat(Enumerable.Repeat("0000", 30)) + "0001 0000 0000" + "1 00 0");
        byte[] data = [.. identifiers, .. Bytes("0" + "0" + "00 0000000" + "0" + "01")];

        Jbig2Bitmap region = Jbig2Procedures.Text(TextParameters(symbols, 1), data, Work());

        Assert.Equal([0b1100_0000, 0], region.Data);
    }

    // 7.4.3.1.7.
    [Fact]
    public void Identifier_runs_past_the_last_symbol_are_malformed()
    {
        // The lengths 1 of RUNCODE0 and RUNCODE34 alone: "1" is the latter, 11 zeros at least.
        byte[] data = Bytes("0001" + string.Concat(Enumerable.Repeat("0000", 33)) + "0001" + "1 0000000");

        Assert.Throws<MalformedFileException>(() =>
            Jbig2Procedures.Text(TextParameters([new Jbig2Bitmap(1, 1)], 1), data, Work())
        );
    }

    // 6.6.5 step 3: the logarithm of one pattern is 0. The origin decodes a plane there.
    [Fact]
    public void One_pattern_needs_no_data()
    {
        var pattern = new Jbig2Bitmap(4, 1);
        pattern.Data[0] = 0b1010_0000;

        Jbig2Bitmap region = Jbig2Procedures.Halftone(HalftoneParameters([pattern], 2, 1), default, Work());

        Assert.Equal([0b1010_1010], region.Data);
    }

    [Theory]
    [InlineData(int.MaxValue, int.MaxValue, ushort.MaxValue, ushort.MaxValue)]
    [InlineData(int.MinValue, int.MinValue, 0, ushort.MaxValue)]
    public void A_grid_far_outside_the_region_draws_nothing(int x, int y, int vectorX, int vectorY)
    {
        Jbig2HalftoneParameters parameters = HalftoneParameters([new Jbig2Bitmap(4, 1), new Jbig2Bitmap(4, 1)], 64, 64) with
        {
            X = x,
            Y = y,
            VectorX = vectorX,
            VectorY = vectorY,
            Skip = true,
            Operator = Jbig2Operator.Xnor,
        };

        Assert.Equal([0], Jbig2Procedures.Halftone(parameters, new byte[8], Work()).Data);
    }

    // Table 27 puts the first adaptive pixel a pattern's width to the left, which is past a signed byte here: poppler
    // reads these patterns, two of 130 by 3 pixels, as they were written, PDFium and jbig2dec do not.
    [Fact]
    public void Patterns_wider_than_an_adaptive_pixel_can_name_are_decoded()
    {
        byte[] data = Convert.FromHexString(
            "6DC9CABE9466AB430CC6C53FE584B6AA36FB3408A5A86B1E90D7E8231B4918827308C85C9F46B554D7A4E197A1E38BF9"
                + "38EEBC55FDBB53923319E65A3D39DEE453956A2DA84A517FFFAC"
        );

        IReadOnlyList<Jbig2Bitmap> patterns = Jbig2Procedures.Patterns(
            new Jbig2PatternParameters(130, 3, 2, Mmr: false, Template: 0),
            data,
            Work()
        );

        Assert.Equal(
            [
                "02108160000C805230022803100A4280001020000200000000204C40894010190000" + "00208001002080020404210486C4080040",
                "02100160000DC45230822903104A4280801028000200000000224C00894018190000" + "8024900100208003040421048EC4080040",
            ],
            patterns.Select(pattern => Convert.ToHexString(pattern.Data))
        );
    }

    // 7.4.2.2 step 7: a later dictionary goes on from the states the earlier one left, and leaves them as they are.
    [Fact]
    public void Retained_contexts_are_copied()
    {
        var walker = new Jbig2Walker(Work(1 << 24));
        Jbig2Walker.Segment[] segments =
        [
            .. Jbig2Walker.Segments(Jbig2Walker.ReadCase("suite-bitmap-symbol-context-reuse")).Where(s => s.Type == 0),
        ];
        var retained = (Jbig2SymbolDictionary)walker.Decode(segments[0])!;
        byte[] before = [.. retained.Contexts!.Generic];

        var first = (Jbig2SymbolDictionary)walker.Decode(segments[1])!;
        var second = (Jbig2SymbolDictionary)walker.Decode(segments[1])!;

        Assert.Null(first.Contexts);
        Assert.Equal(before, retained.Contexts.Generic);
        Assert.Equal(first.Exported.Select(Jbig2Walker.Hash), second.Exported.Select(Jbig2Walker.Hash));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65535)]
    [InlineData(65537)]
    public void Retained_contexts_of_another_size_are_malformed(int length)
    {
        Jbig2SymbolDictionaryParameters parameters = DictionaryParameters(1) with
        {
            Huffman = false,
            Adaptive = [new Jbig2At(3, -1), new Jbig2At(-3, -1), new Jbig2At(2, -2), new Jbig2At(-2, -2)],
            Inherited = new Jbig2RetainedContexts(new byte[length], []),
        };

        Assert.Throws<MalformedFileException>(() => Jbig2Procedures.SymbolDictionary(parameters, new byte[8], Work()));
    }

    internal static Jbig2SymbolDictionary ThreeSymbolDictionary(Jbig2Work work) =>
        Jbig2Procedures.SymbolDictionary(DictionaryParameters(3), ThreeSymbolData(), work);

    // The three symbols' dictionary with other export runs, in Table B.1's codes, before the ones that export them all.
    internal static byte[] ThreeSymbolData(string runs = "")
    {
        byte[] head = Bytes(ThreeSymbols);
        int whole = ThreeSymbols.Replace(" ", "", StringComparison.Ordinal).Length / 8;
        return [.. head.AsSpan(0, whole), 0b1011_1000, 0b0100_0000, .. Bytes(runs + AllExported)];
    }

    // Three instances in one strip at T 0: DT 1 and 1 (B.11), S 0 (B.6), then each DS 1 (B.8) and its out-of-band value.
    internal static byte[] ThreeInstances() =>
        [.. IdentifierTable("011"), .. Bytes("0" + "0" + "00 0000000" + "0" + "00 1" + "10" + "00 1" + "11" + "01")];

    internal static Jbig2TextParameters TextParameters(IReadOnlyList<Jbig2Bitmap> symbols, uint instances) =>
        new()
        {
            Width = 8,
            Height = 2,
            Huffman = true,
            Refinement = false,
            Symbols = symbols,
            Instances = instances,
            Strips = 1,
            Black = false,
            Operator = Jbig2Operator.Or,
            Transposed = false,
            Corner = Jbig2Corner.TopLeft,
            SOffset = 0,
            RefinementTemplate = 0,
            RefinementAdaptive = [],
            FirstS = Jbig2HuffmanTable.Standard(6),
            DeltaS = Jbig2HuffmanTable.Standard(8),
            DeltaT = Jbig2HuffmanTable.Standard(11),
        };

    internal static Jbig2SymbolDictionaryParameters DictionaryParameters(uint count) =>
        new()
        {
            Huffman = true,
            RefinementAggregate = false,
            Input = [],
            New = count,
            Exported = count,
            Template = 0,
            Adaptive = [],
            RefinementTemplate = 0,
            RefinementAdaptive = [],
            DeltaHeight = Jbig2HuffmanTable.Standard(4),
            DeltaWidth = Jbig2HuffmanTable.Standard(3),
            BitmapSize = Jbig2HuffmanTable.Standard(1),
            Retain = false,
        };

    internal static Jbig2HalftoneParameters HalftoneParameters(
        IReadOnlyList<Jbig2Bitmap> patterns,
        uint gridWidth,
        uint gridHeight
    ) =>
        new()
        {
            Width = 8,
            Height = 1,
            Mmr = false,
            Template = 0,
            Patterns = patterns,
            Black = false,
            Operator = Jbig2Operator.Or,
            Skip = false,
            GridWidth = gridWidth,
            GridHeight = gridHeight,
            X = 0,
            Y = 0,
            VectorX = 4 * 256,
            VectorY = 0,
        };

    // RUNCODE1 and RUNCODE2 have the codes 0 and 1; codes then gives each symbol's length.
    private static byte[] IdentifierTable(string codes) =>
        Bytes("0000" + "0001" + "0001" + string.Concat(Enumerable.Repeat("0000", 32)) + codes);
}
