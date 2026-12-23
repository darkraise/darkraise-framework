using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// T.88 clause 8 with stand-ins for the procedures: a region's coded bytes are its rows, so each test's page is worked out
// by hand.
public sealed class Jbig2PageAssemblyTests
{
    // Also on pages whose flags say that every region uses the default operator, OR on the second and XOR on the third.
    [Theory]
    [InlineData(0, 0b1111_1010)]
    [InlineData(1, 0b1010_0000)]
    [InlineData(2, 0b0101_1010)]
    [InlineData(3, 0b1010_0101)]
    [InlineData(4, 0b1010_1010)]
    public void A_region_is_combined_with_its_own_operator(byte op, byte expected)
    {
        byte[] first = Draw(1, 8, 1, 0, 0, Or, 0b1111_0000);
        byte[] intermediate = Generic(2, 1, Region(8, 1, 0, 0, op), [0], 36);
        foreach (byte flags in new byte[] { 0x40, 0, 2 << 3 })
        {
            Assert.Equal([expected], Decode(Page(8, 1, flags), first, Draw(2, 8, 1, 0, 0, op, 0b1010_1010)));
            Assert.Equal(
                [expected],
                Decode(Page(8, 1, flags), first, intermediate, Refinement(3, 1, [2], Region(8, 1, 0, 0, op), [0b1010_1010]))
            );
        }
    }

    [Fact]
    public void The_page_begins_in_its_default_colour()
    {
        Assert.Equal([0xFF, 0xE0, 0xFF, 0xE0], Decode(Page(11, 2, 0x44)));
        Assert.Equal([0x0F, 0xE0, 0xFF, 0xE0], Decode(Page(11, 2, 0x44), Draw(1, 4, 1, 0, 0, And, 0)));
        Assert.Equal([0, 0, 0, 0], Decode(Page(11, 2)));
    }

    [Fact]
    public void A_region_may_lie_partly_or_wholly_outside_the_page()
    {
        byte[] square = [0xF0, 0xF0, 0xF0, 0xF0];
        Assert.Equal([0xC0, 0xC0, 0], Decode(Page(8, 3), Draw(1, 4, 4, -2, -2, Or, square)));
        Assert.Equal([0, 0, 0x03], Decode(Page(8, 3), Draw(1, 4, 4, 6, 2, Or, square)));
        foreach ((int x, int y) in new[] { (8, 0), (-4, 0), (0, 3), (0, -4), (int.MaxValue, 0), (int.MinValue, int.MinValue) })
        {
            Assert.Equal([0, 0, 0], Decode(Page(8, 3), Draw(1, 4, 4, x, y, Or, square)));
        }
    }

    [Fact]
    public void An_intermediate_region_is_drawn_only_through_a_refinement_of_it()
    {
        byte[] intermediate = Generic(1, 1, Region(8, 1, 0, 1, Or), [0xAA], 36);
        Assert.Equal([0, 0], Decode(Page(8, 2), intermediate));

        // A second intermediate refinement between the two; the reference of each is the bitmap before it.
        var calls = new Jbig2StandIn();
        byte[] file = File(
            Page(8, 2),
            intermediate,
            Refinement(2, 1, [1], Region(8, 1, 0, 1, Or), [0xCC], 40),
            Refinement(3, 1, [2], Region(8, 1, 0, 1, Or), [0x33])
        );
        Assert.Equal([0, 0x33], Open(file).Decode(0, calls.Procedures, CancellationToken.None).Data);
        Assert.Equal([0xAA], calls.Parameters<Jbig2RefinementParameters>().Reference.Data);
        Assert.Equal([0xCC], calls.Parameters<Jbig2RefinementParameters>(1).Reference.Data);
    }

    // The region's rectangle is 4 by 3 pixels at (6, 1) of a page 8 by 3: two of its columns and its last row are outside.
    // It asks for OR, and what it refined is replaced all the same.
    [Fact]
    public void A_refinement_without_a_reference_refines_what_the_page_holds()
    {
        var calls = new Jbig2StandIn();
        byte[] file = File(
            Page(8, 3, 4),
            Draw(1, 8, 2, 0, 0, And, 0xFF, 0xFD),
            Refinement(2, 1, [], Region(4, 3, 6, 1, Or), [0x90, 0x40, 0xF0])
        );
        Assert.Equal([0xFF, 0xFE, 0xFD], Open(file).Decode(0, calls.Procedures, CancellationToken.None).Data);
        Assert.Equal([0x40, 0xC0, 0x00], calls.Parameters<Jbig2RefinementParameters>().Reference.Data);

        calls = new Jbig2StandIn();
        file = File(Page(8, 1, 4), Refinement(1, 1, [], Region(8, 1, int.MinValue, int.MinValue, Replace), [0]));
        Assert.Equal([0xFF], Open(file).Decode(0, calls.Procedures, CancellationToken.None).Data);
        Assert.Equal([0], calls.Parameters<Jbig2RefinementParameters>().Reference.Data);
    }

    [Fact]
    public void A_region_of_unknown_length_draws_the_rows_it_codes()
    {
        Assert.Equal([0xF0, 0, 0, 0], Decode(Page(8, 4), UnknownLength(1, 0xF0)));
        Assert.Equal([0, 0, 0, 0], Decode(Page(8, 4), UnknownLength(0, 0xF0)));
        Assert.Throws<MalformedFileException>(() => Decode(Page(8, 4), UnknownLength(5, 0xF0)));

        static byte[] UnknownLength(byte rows, byte row) =>
            [.. Header(1, 38, 1, [], uint.MaxValue), .. Region(8, 4, 0, 0, Or), 1, row, 0, 0, 0, 0, 0, rows];
    }

    [Fact]
    public void A_page_of_stripes_is_drawn_whole()
    {
        byte[] file = File(
            PageInformation(0, 1, 8, uint.MaxValue, striped: true),
            Draw(1, 8, 2, 0, 0, Or, 0x11, 0x22),
            EndOfStripe(2, 1, 1),
            Draw(3, 8, 2, 0, 2, Or, 0x33, 0x44),
            EndOfStripe(4, 1, 2)
        );
        Assert.Equal([0x11, 0x22, 0x33], Open(file).Decode(0, new Jbig2StandIn().Procedures, CancellationToken.None).Data);
    }

    // 7.3.1 and 7.3.2.
    [Theory]
    [InlineData("missing", "which is missing or holds nothing to decode")]
    [InlineData("comment", "which is missing or holds nothing to decode")]
    [InlineData("self", "which does not come before it")]
    [InlineData("later number", "which does not come before it")]
    [InlineData("later place", "which does not come before it")]
    [InlineData("other page", "of page 2")]
    [InlineData("from no page", "of page 0 refers to segment 1 of page 1")]
    [InlineData("wrong type", "of type 6 refers to segment 1 of type 38")]
    [InlineData("two references", "refers to 2 segments, not one")]
    [InlineData("no reference", "refers to 0 segments, not one")]
    public void A_reference_the_standard_does_not_allow_is_malformed(string kind, string message)
    {
        byte[] region = Region(8, 1, 0, 0, Or);
        byte[][] segments = kind switch
        {
            "missing" => [TextRegion(4, 1, [3], region, 0)],
            "comment" => [Segment(3, 62, 1, [], U32(0x2000_0000)), TextRegion(4, 1, [3], region, 0)],
            "self" => [TextRegion(4, 1, [4], region, 0)],
            "later number" => [Symbols(7, 1, [], 0, 0), TextRegion(4, 1, [7], region, 0)],
            "later place" => [TextRegion(4, 1, [3], region, 0), Symbols(3, 1, [], 0, 0)],
            "other page" => [PageInformation(1, 2, 8, 1), Symbols(2, 2, [], 0, 0), TextRegion(4, 1, [2], region, 0)],
            "from no page" => [Symbols(1, 1, [], 0, 0), Symbols(2, 0, [1], 0, 0), TextRegion(4, 1, [2], region, 0)],
            "wrong type" => [Draw(1, 8, 1, 0, 0, Or), TextRegion(4, 1, [1], region, 0)],
            "two references" =>
            [
                Generic(1, 1, region, [], 36),
                Generic(2, 1, region, [], 36),
                Refinement(3, 1, [1, 2], region, []),
            ],
            _ => [Refinement(3, 1, [], region, [], 40)],
        };
        var failure = Assert.Throws<MalformedFileException>(() => Decode(Page(8, 1), segments));
        Assert.Contains(message, failure.Message, StringComparison.Ordinal);
    }

    // A chain of 20,000 dictionaries, each with the one before it as its only reference.
    [Fact]
    public void A_long_chain_of_references_does_not_recurse()
    {
        byte[][] chain = [.. Enumerable.Range(1, 20_000).Select(i => Symbols((uint)i, 0, i == 1 ? [] : [(uint)i - 1], 1, 1))];
        byte[] file = File([
            .. chain,
            PageInformation(20_001, 1, 8, 1),
            TextRegion(20_002, 1, [20_000], Region(8, 1, 0, 0, Or), 1),
        ]);
        var calls = new Jbig2StandIn();
        Open(file).Decode(0, calls.Procedures, CancellationToken.None);
        Assert.Equal(20_001, calls.Calls.Count);
    }

    // Two references of four symbols and one of three: the parts' order is the references', repeats included.
    [Fact]
    public void The_symbols_of_the_dictionaries_are_joined_in_the_order_of_the_references()
    {
        var calls = new Jbig2StandIn();
        List<Jbig2SymbolDictionary> dictionaries = [];
        Jbig2SegmentProcedures procedures = calls.Procedures with
        {
            SymbolDictionary = (parameters, data, work) =>
            {
                dictionaries.Add(calls.Procedures.SymbolDictionary(parameters, data, work));
                return dictionaries[^1];
            },
        };
        byte[] file = File(
            Page(8, 1),
            Symbols(1, 1, [], 4, 4),
            Symbols(2, 1, [], 3, 3),
            TextRegion(3, 1, [2, 1, 2], Region(8, 1, 0, 0, Or), 1)
        );
        Open(file).Decode(0, procedures, CancellationToken.None);
        IReadOnlyList<Jbig2Bitmap> first = dictionaries[0].Exported;
        IReadOnlyList<Jbig2Bitmap> second = dictionaries[1].Exported;
        Assert.Equal([.. second, .. first, .. second], calls.Parameters<Jbig2TextParameters>().Symbols);
    }

    // The symbols are charged although the text region places none.
    [Fact]
    public void Every_reference_and_every_symbol_it_brings_cost_a_step()
    {
        byte[] file = File(Page(8, 1), Symbols(1, 1, [], 5, 5), TextRegion(2, 1, [1, 1], Region(8, 1, 0, 0, Or), 0));

        // The page, its three segments twice, two references, the ten symbols they bring, and the region's row.
        const long cost = 640 + 16 + 2 * 3 * 2_048 + 2 * 64 + 10 * 512 + 17;
        Open(file, new DecodeLimits { MaxDecompressedBytes = cost })
            .Decode(0, new Jbig2StandIn().Procedures, CancellationToken.None);
        Jbig2Document tooSmall = Open(file, new DecodeLimits { MaxDecompressedBytes = cost - 1 });
        Assert.Throws<ImageLimitExceededException>(() =>
            tooSmall.Decode(0, new Jbig2StandIn().Procedures, CancellationToken.None)
        );
    }

    private static byte[] Page(uint width, uint height, byte flags = 0x40) => PageInformation(0, 1, width, height, flags);

    private static byte[] Draw(uint number, uint width, uint height, int x, int y, byte op, params byte[] rows) =>
        Generic(number, 1, Region(width, height, x, y, op), rows);

    private static byte[] Decode(byte[] page, params byte[][] segments) =>
        Open(File([page, .. segments])).Decode(0, new Jbig2StandIn().Procedures, CancellationToken.None).Data;
}
