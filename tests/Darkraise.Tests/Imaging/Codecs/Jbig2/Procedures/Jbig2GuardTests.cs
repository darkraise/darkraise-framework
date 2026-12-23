using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Tests.Codecs.Jbig2;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;
using static Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures.Jbig2CodedBits;
using static Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures.Jbig2ProcedureTests;

namespace Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures;

// One hostile value for each check that only coded data, or a number a caller passes on unread, can reach. Each fails with
// the check's own message, since without it the value fails later, in another way or not at all.
public sealed class Jbig2GuardTests
{
    // The flags 7E: eight bits for each prefix length and each range length.
    [Theory]
    [InlineData("7E 00000000 00000000 01 20 01 01", "a range of 32 bits")]
    // The lengths 1, 1 and 40: the codes 0 and 1 leave none, and a code of 40 bits would be 2 to the 40th.
    [InlineData("7E 00000000 00000000 01 00 01 28", "codes past 32 bits")]
    public void A_code_table_past_32_bits_is_malformed(string hexadecimal, string message)
    {
        byte[] data = Convert.FromHexString(hexadecimal.Replace(" ", "", StringComparison.Ordinal));

        AssertMalformed(message, () => Jbig2HuffmanTable.Read(data, Work()));
    }

    // Written by the encoder of tools/conformance/jbig2_writer.py.
    [Fact]
    public void An_arithmetic_integer_past_31_bits_is_malformed()
    {
        Assert.Equal(int.MaxValue, Read("02B0F89EBFFFAC"));
        Assert.Equal(-int.MaxValue, Read("FD4F2E5F3FFFAC"));
        AssertMalformed("2147483648, past what T.88 codes", () => Read("02B0F89E7FFFAC"));
        AssertMalformed("2147483648, past what T.88 codes", () => Read("FD4F2E5F1FFFAC"));

        static int Read(string coded)
        {
            var decoder = new Jbig2ArithmeticDecoder(Convert.FromHexString(coded));
            Assert.True(new Jbig2IntegerDecoder(0, Work()).TryRead(ref decoder, Jbig2Integer.DeltaT, out int value));
            return value;
        }
    }

    // Table E.1 has 47 rows, so a context, its index twice plus a bit, is 93 at most.
    [Fact]
    public void Retained_contexts_past_the_state_table_are_malformed()
    {
        Assert.Empty(Reuse(93).Exported);
        AssertMalformed("reuses the contexts", () => Reuse(94));

        static Jbig2SymbolDictionary Reuse(byte state)
        {
            var generic = new byte[65536];
            generic[^1] = state;
            Jbig2SymbolDictionaryParameters parameters = DictionaryParameters(0) with
            {
                Huffman = false,
                Adaptive = [new Jbig2At(3, -1), new Jbig2At(-3, -1), new Jbig2At(2, -2), new Jbig2At(-2, -2)],
                Inherited = new Jbig2RetainedContexts(generic, []),
            };
            return Jbig2Procedures.SymbolDictionary(parameters, new byte[8], Work());
        }
    }

    // One class of height 2 with one symbol of width 3 (Tables B.4 and B.3), then -1, which is 100 in Table B.15.
    [Fact]
    public void A_symbol_of_fewer_than_no_instances_is_malformed()
    {
        Jbig2SymbolDictionaryParameters parameters = DictionaryParameters(1) with
        {
            RefinementAggregate = true,
            RefinementAdaptive = [new Jbig2At(-1, -1), new Jbig2At(-1, -1)],
            AggregateInstances = Jbig2HuffmanTable.Standard(15),
        };

        AssertMalformed(
            "made of -1 instances",
            () => Jbig2Procedures.SymbolDictionary(parameters, Bytes("10" + "1110 000" + "100"), Work())
        );
    }

    [Fact]
    public void A_collective_bitmap_of_fewer_than_no_bytes_is_malformed()
    {
        Jbig2SymbolDictionaryParameters parameters = DictionaryParameters(1) with { BitmapSize = Jbig2HuffmanTable.Standard(15) };

        AssertMalformed(
            "ends early",
            () => Jbig2Procedures.SymbolDictionary(parameters, Bytes("10" + "1110 000" + "111110" + "100"), Work())
        );
    }

    // DT 1 and 1 (B.11), then S 2048 and 2,147,481,599 more (B.6). The symbol is 3 pixels wide, so S goes on two past what
    // 32 bits hold.
    [Fact]
    public void A_symbol_placed_past_32_bits_is_malformed()
    {
        IReadOnlyList<Jbig2Bitmap> symbols = ThreeSymbolDictionary(Work()).Exported;

        // RUNCODE1 and RUNCODE2 have the codes 0 and 1, and the symbols' identifiers the lengths 1, 2 and 2.
        byte[] identifiers = Bytes("0000" + "0001" + "0001" + new string('0', 32 * 4) + "011");
        byte[] data = [.. identifiers, .. Bytes("0" + "0" + "111111" + Binary(int.MaxValue - 2048, 32) + "0" + "01")];

        AssertMalformed("places a symbol at 2147483649", () => Jbig2Procedures.Text(TextParameters(symbols, 1), data, Work()));
    }

    // As an int each is negative, and the grid's cells would give units back.
    [Theory]
    [InlineData(uint.MaxValue, 1)]
    [InlineData(1, uint.MaxValue)]
    [InlineData(1u << 31, 1)]
    public void A_grid_past_31_bits_is_past_the_limit(uint width, uint height)
    {
        Jbig2Work work = Work();

        var exception = Assert.Throws<ImageLimitExceededException>(() =>
            Jbig2Procedures.Halftone(HalftoneParameters([new Jbig2Bitmap(4, 1)], width, height), default, work)
        );
        Assert.Contains("in one direction", exception.Message, StringComparison.Ordinal);
    }

    // The widest symbol has 3 by 2 pixels.
    [Fact]
    public void A_symbol_is_held_to_the_widest_and_highest_image()
    {
        Assert.Equal(3, Decode(new DecodeLimits { MaxWidth = 3, MaxHeight = 2 }).Exported.Count);
        Assert.Throws<ImageLimitExceededException>(() => Decode(new DecodeLimits { MaxWidth = 2 }));
        Assert.Throws<ImageLimitExceededException>(() => Decode(new DecodeLimits { MaxHeight = 1 }));

        static Jbig2SymbolDictionary Decode(DecodeLimits limits) => ThreeSymbolDictionary(Limited(limits));
    }

    // Two patterns need a gray plane, a pixel a cell. The region is 8 by 1 pixels.
    [Fact]
    public void A_gray_plane_is_held_to_the_widest_and_highest_image()
    {
        Assert.Equal(1, Decode(9, 1, new DecodeLimits { MaxWidth = 9 }).Height);
        Assert.Throws<ImageLimitExceededException>(() => Decode(9, 1, new DecodeLimits { MaxWidth = 8 }));
        Assert.Throws<ImageLimitExceededException>(() => Decode(1, 2, new DecodeLimits { MaxHeight = 1 }));

        static Jbig2Bitmap Decode(uint width, uint height, DecodeLimits limits)
        {
            Jbig2Bitmap[] patterns = [new Jbig2Bitmap(4, 1), new Jbig2Bitmap(4, 1)];
            return Jbig2Procedures.Halftone(HalftoneParameters(patterns, width, height), default, Limited(limits));
        }
    }

    // The part of the page a refinement without a reference refines is a bitmap of the region's size: 640 units and 16 for
    // the page, 2,048 for each of its two segments, once when they are found and once here, 640 and 36 for the part, and 17
    // for the one row of the page that is drawn onto the part and then back.
    [Fact]
    public void The_part_of_the_page_a_region_refines_costs_its_pixels()
    {
        byte[] file = File(PageInformation(0, 1, 8, 1), Refinement(1, 1, [], Region(4, 3, 0, 0, Or), [0]));
        const long cost = (640 + 16) + (2 * 2 * 2_048) + (640 + (3 * 12)) + (2 * 17);

        Decode(cost);
        Assert.Throws<ImageLimitExceededException>(() => Decode(cost - 1));

        void Decode(long units) =>
            Open(file, new DecodeLimits { MaxDecompressedBytes = units })
                .Decode(0, new Jbig2StandIn().Procedures, TestContext.Current.CancellationToken);
    }

    // The hook runs after the last look at the token before the segment's references are followed.
    [Fact]
    public void Cancelling_stops_a_segment_among_its_references()
    {
        Jbig2Document document = Open(
            File(PageInformation(0, 1, 8, 1), Symbols(1, 1, [], 5, 5), TextRegion(2, 1, [1, 1], Region(8, 1, 0, 0, Or), 0))
        );
        var calls = new Jbig2StandIn();
        using var source = new CancellationTokenSource();
        Jbig2Checkpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == Jbig2Checkpoint.Segment && value == 2)
            {
                source.Cancel();
            }
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => document.Decode(0, calls.Procedures, source.Token));
        }
        finally
        {
            Jbig2Checkpoints.Hook = null;
        }

        Assert.IsType<Jbig2SymbolDictionaryParameters>(Assert.Single(calls.Calls).Parameters);
    }

    private static Jbig2Work Limited(DecodeLimits limits) => new(limits, TestContext.Current.CancellationToken);

    private static void AssertMalformed(string message, Action decode) =>
        Assert.Contains(message, Assert.Throws<MalformedFileException>(decode).Message, StringComparison.Ordinal);
}
