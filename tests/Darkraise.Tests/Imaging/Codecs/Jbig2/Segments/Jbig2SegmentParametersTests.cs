using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// What each kind of segment's header fields become. The expected values are read by hand from the segments' bytes, as
// jbig2_reference.py lists them.
public sealed class Jbig2SegmentParametersTests
{
    private static readonly Jbig2At[] NominalPixels = [new(3, -1), new(-3, -1), new(2, -2), new(-2, -2)];

    [Fact]
    public void A_generic_region_with_moved_pixels()
    {
        Jbig2StandIn calls = Decode("generic-t0-at-far.jb2");
        var generic = calls.Parameters<Jbig2GenericParameters>();
        Assert.Equal((150, 40, false, 0, true), Shape(generic));
        Assert.Equal([new(-9, 0), new(-128, -1), new(127, -3), new(5, -128)], generic.Adaptive);
        AssertData(calls.Data<Jbig2GenericParameters>(), 567, "9B64FD4D");
    }

    [Fact]
    public void An_MMR_generic_region_and_templates_1_to_3()
    {
        Jbig2StandIn calls = Decode("suite-bitmap-mmr.jb2");
        var generic = calls.Parameters<Jbig2GenericParameters>();
        Assert.Equal((399, 400, true, 0, false), Shape(generic));
        Assert.Empty(generic.Adaptive);
        AssertData(calls.Data<Jbig2GenericParameters>(), 326, "FFFFFFFF");

        // Pages 1 and 2 hold the segments 3 and 4 of the list, of templates 2 and 1.
        calls = Decode("pages-interleaved-random.jb2");
        generic = calls.Parameters<Jbig2GenericParameters>();
        Assert.Equal((40, 30, false, 2, false), Shape(generic));
        Assert.Equal([new(2, -1)], generic.Adaptive);
        calls = Decode("pages-interleaved-random.jb2", 1);
        generic = calls.Parameters<Jbig2GenericParameters>();
        Assert.Equal((23, 51, false, 1, false), Shape(generic));
        Assert.Equal([new(3, -1)], generic.Adaptive);
    }

    // The region gives 450 rows and the count behind the data 400.
    [Fact]
    public void A_generic_region_of_unknown_length_has_the_rows_it_codes()
    {
        Jbig2StandIn calls = Decode("suite-bitmap-initially-unknown-size.jb2");
        var generic = calls.Parameters<Jbig2GenericParameters>();
        Assert.Equal((399, 400, false, 0, false), Shape(generic));
        Assert.Equal(NominalPixels, generic.Adaptive);
        byte[] data = calls.Data<Jbig2GenericParameters>();
        AssertData(data, 222, "ABF65B2F");
        Assert.Equal([0xFF, 0xAC], data[^2..]);
    }

    [Fact]
    public void A_refinement_of_an_intermediate_region()
    {
        Jbig2StandIn calls = Decode("suite-bitmap-refine-customat-tpgron.jb2");
        var refinement = calls.Parameters<Jbig2RefinementParameters>();
        Assert.Equal((399, 400), (refinement.Reference.Width, refinement.Reference.Height));
        Assert.Equal(0, refinement.Template);
        Assert.True(refinement.TypicalPrediction);
        Assert.Equal([new(17, -2), new(-8, 9)], refinement.Adaptive);
        AssertData(calls.Data<Jbig2RefinementParameters>(), 69, "B6C20DD0");
    }

    [Fact]
    public void An_arithmetic_symbol_dictionary()
    {
        // Segment 16 of the file, template 2, and 17, which refines segment 16's symbol, on page 3.
        Jbig2StandIn calls = Decode("suite-annex-h.jb2", 2);
        var symbols = calls.Parameters<Jbig2SymbolDictionaryParameters>();
        Assert.False(symbols.Huffman);
        Assert.False(symbols.RefinementAggregate);
        Assert.Empty(symbols.Input);
        Assert.Equal((1u, 1u, 2), (symbols.New, symbols.Exported, symbols.Template));
        Assert.Equal([new(2, -1)], symbols.Adaptive);
        Assert.Empty(symbols.RefinementAdaptive);
        Assert.Null(symbols.DeltaHeight);
        Assert.Null(symbols.DeltaWidth);
        Assert.Null(symbols.BitmapSize);
        Assert.Null(symbols.AggregateInstances);
        Assert.Null(symbols.Inherited);
        Assert.False(symbols.Retain);
        AssertData(calls.Data<Jbig2SymbolDictionaryParameters>(), 10, "4FE78D68");

        symbols = calls.Parameters<Jbig2SymbolDictionaryParameters>(1);
        Assert.True(symbols.RefinementAggregate);
        Assert.Single(symbols.Input);
        Assert.Equal((2u, 3u, 2, 0), (symbols.New, symbols.Exported, symbols.Template, symbols.RefinementTemplate));
        Assert.Equal([new(-1, -1), new(-1, -1)], symbols.RefinementAdaptive);
        AssertData(calls.Data<Jbig2SymbolDictionaryParameters>(1), 16, "4FE9D7D5");
    }

    // The dictionary's flags also choose a table for aggregation, which it does not use: of its four tables it takes three.
    [Fact]
    public void Custom_tables_are_taken_in_the_order_of_the_references()
    {
        Jbig2StandIn calls = Decode("suite-bitmap-symbol-symhuffcustom-texthuffcustom.jb2");
        Assert.Equal(7, calls.Tables.Count);
        var symbols = calls.Parameters<Jbig2SymbolDictionaryParameters>();
        Assert.True(symbols.Huffman);
        Assert.Equal((5u, 5u), (symbols.New, symbols.Exported));
        Assert.Empty(symbols.Adaptive);
        Assert.Same(calls.Tables[0], symbols.DeltaHeight);
        Assert.Same(calls.Tables[1], symbols.DeltaWidth);
        Assert.Same(calls.Tables[2], symbols.BitmapSize);
        Assert.Null(symbols.AggregateInstances);
        AssertData(calls.Data<Jbig2SymbolDictionaryParameters>(), 349, "F25B6FE2");

        var text = calls.Parameters<Jbig2TextParameters>();
        Assert.True(text.Huffman);
        Assert.False(text.Refinement);
        Assert.Equal((399, 400, 5u, 2), (text.Width, text.Height, text.Instances, text.Strips));
        Assert.Equal((Jbig2Corner.TopLeft, false, Jbig2Operator.Xor), (text.Corner, text.Transposed, text.Operator));
        Assert.Equal((false, 3), (text.Black, text.SOffset));
        Assert.Equal(5, text.Symbols.Count);
        Assert.Same(calls.Tables[4], text.FirstS);
        Assert.Same(calls.Tables[5], text.DeltaS);
        Assert.Same(calls.Tables[6], text.DeltaT);
        Assert.Null(text.RefinementDeltaWidth);
        Assert.Null(text.RefinementSize);
        AssertData(calls.Data<Jbig2TextParameters>(), 33, "00110000");
    }

    [Fact]
    public void A_refined_Huffman_text_region_takes_five_more_tables()
    {
        Jbig2StandIn calls = Decode("suite-bitmap-symbol-texthuffrefinecustom.jb2");
        var text = calls.Parameters<Jbig2TextParameters>();
        Assert.True(text.Refinement);
        Assert.Equal((4u, 2, Jbig2Corner.TopLeft, 0), (text.Instances, text.Strips, text.Corner, text.RefinementTemplate));
        Assert.Equal([new(-1, -1), new(-1, -1)], text.RefinementAdaptive);
        Assert.Same(Jbig2HuffmanTable.Standard(6), text.FirstS);
        Assert.Same(Jbig2HuffmanTable.Standard(8), text.DeltaS);
        Assert.Same(Jbig2HuffmanTable.Standard(11), text.DeltaT);
        Assert.Same(calls.Tables[0], text.RefinementDeltaWidth);
        Assert.Same(calls.Tables[1], text.RefinementDeltaHeight);
        Assert.Same(calls.Tables[2], text.RefinementX);
        Assert.Same(calls.Tables[3], text.RefinementY);
        Assert.Same(calls.Tables[4], text.RefinementSize);
        AssertData(calls.Data<Jbig2TextParameters>(), 63, "00100000");
    }

    [Fact]
    public void An_arithmetic_text_region_and_a_refined_one()
    {
        Jbig2StandIn calls = Decode("suite-annex-h.jb2", 1);
        var text = calls.Parameters<Jbig2TextParameters>();
        Assert.Equal((false, false, 5u, 4), (text.Huffman, text.Refinement, text.Instances, text.Strips));
        Assert.Equal((37, 8, Jbig2Corner.BottomLeft, 3), (text.Width, text.Height, text.Corner, text.SOffset));
        Assert.Null(text.FirstS);
        Assert.Null(text.DeltaT);

        // One symbol of dictionary 0 and two of dictionary 9.
        Assert.Equal(3, text.Symbols.Count);
        AssertData(calls.Data<Jbig2TextParameters>(), 8, "8D6E5A12");

        calls = Decode("suite-annex-h.jb2", 2);
        text = calls.Parameters<Jbig2TextParameters>();
        Assert.Equal((false, true, 4u, 1), (text.Huffman, text.Refinement, text.Instances, text.Strips));
        Assert.Equal((1, 3, Jbig2Corner.TopLeft), (text.RefinementTemplate, text.SOffset, text.Corner));
        Assert.Empty(text.RefinementAdaptive);

        calls = Decode("suite-bitmap-symbol-textrefine-customat.jb2");
        text = calls.Parameters<Jbig2TextParameters>();
        Assert.Equal([new(10, -1), new(4, 15)], text.RefinementAdaptive);
        AssertData(calls.Data<Jbig2TextParameters>(), 50, "732A7A05");
    }

    [Theory]
    [InlineData(0x0000, Jbig2Corner.BottomLeft, false, Jbig2Operator.Or, false, 0)]
    [InlineData(0x3E70, Jbig2Corner.TopRight, true, Jbig2Operator.Or, true, 15)]
    [InlineData(0x41A0, Jbig2Corner.BottomRight, false, Jbig2Operator.Xnor, false, -16)]
    [InlineData(0x7C80, Jbig2Corner.BottomLeft, false, Jbig2Operator.And, false, -1)]
    internal void The_text_regions_flags(int flags, Jbig2Corner corner, bool transposed, Jbig2Operator op, bool black, int offset)
    {
        var calls = new Jbig2StandIn();
        byte[] region = Region(8, 2, 0, 0, Or);
        Open(File(PageInformation(0, 1, 8, 2), Segment(1, 6, 1, [], region, [(byte)(flags >> 8), (byte)flags], new byte[4])))
            .Decode(0, calls.Procedures, CancellationToken.None);
        var text = calls.Parameters<Jbig2TextParameters>();
        Assert.Equal(
            (corner, transposed, op, black, offset),
            (text.Corner, text.Transposed, text.Operator, text.Black, text.SOffset)
        );
        Assert.Empty(text.Symbols);
    }

    [Fact]
    public void Pattern_dictionaries_and_halftone_regions()
    {
        Jbig2StandIn calls = Decode("suite-annex-h.jb2");
        Assert.Equal(new Jbig2PatternParameters(4, 4, 16, true, 0), calls.Parameters<Jbig2PatternParameters>());
        AssertData(calls.Data<Jbig2PatternParameters>(), 38, "20D18461");
        var halftone = calls.Parameters<Jbig2HalftoneParameters>();
        Assert.Equal(
            (32, 36, true, 0, 16),
            (halftone.Width, halftone.Height, halftone.Mmr, halftone.Template, halftone.Patterns.Count)
        );
        Assert.Equal((8u, 9u, 0, 0), (halftone.GridWidth, halftone.GridHeight, halftone.X, halftone.Y));
        Assert.Equal((1024, 0), (halftone.VectorX, halftone.VectorY));
        Assert.Equal((false, false, Jbig2Operator.Or), (halftone.Black, halftone.Skip, halftone.Operator));
        AssertData(calls.Data<Jbig2HalftoneParameters>(), 49, "AAAAAAAA");

        calls = Decode("suite-bitmap-halftone-skip-grid.jb2");
        Assert.Equal(new Jbig2PatternParameters(16, 16, 140, false, 0), calls.Parameters<Jbig2PatternParameters>());
        halftone = calls.Parameters<Jbig2HalftoneParameters>();
        Assert.Equal((false, true, 0), (halftone.Mmr, halftone.Skip, halftone.Template));
        Assert.Equal((43u, 41u, -29160, 10424), (halftone.GridWidth, halftone.GridHeight, halftone.X, halftone.Y));
        Assert.Equal((3072, 1024), (halftone.VectorX, halftone.VectorY));
        AssertData(calls.Data<Jbig2HalftoneParameters>(), 228, "AADFB42C");
    }

    // Flags C6: black, operator REPLACE and template 3; 50 names operator 5.
    [Fact]
    public void A_halftone_regions_flags()
    {
        Jbig2StandIn calls = Halftone(0xC6);
        var halftone = calls.Parameters<Jbig2HalftoneParameters>();
        Assert.Equal(
            (true, Jbig2Operator.Replace, 3, false),
            (halftone.Black, halftone.Operator, halftone.Template, halftone.Skip)
        );
        Assert.Throws<MalformedFileException>(() => Halftone(0x50));

        static Jbig2StandIn Halftone(byte flags)
        {
            var calls = new Jbig2StandIn();
            byte[] file = File(
                PageInformation(0, 1, 8, 2),
                Segment(1, 16, 1, [], [0, 4, 4], U32(1)),
                Segment(2, 22, 1, [1], Region(8, 2, 0, 0, Or), [flags], new byte[20])
            );
            Open(file).Decode(0, calls.Procedures, CancellationToken.None);
            return calls;
        }
    }

    [Fact]
    public void Contexts_pass_from_the_last_dictionary_referred_to()
    {
        Jbig2StandIn calls = Decode("suite-bitmap-symbol-context-reuse-refagg.jb2");
        var symbols = calls.Parameters<Jbig2SymbolDictionaryParameters>(1);
        Assert.Null(symbols.Inherited);
        Assert.True(symbols.Retain);
        symbols = calls.Parameters<Jbig2SymbolDictionaryParameters>(2);
        Assert.NotNull(symbols.Inherited);
        Assert.True(symbols.Retain);
        symbols = calls.Parameters<Jbig2SymbolDictionaryParameters>(3);
        Assert.NotNull(symbols.Inherited);
        Assert.False(symbols.Retain);
        Assert.Equal(3, symbols.Input.Count);
    }

    // 7.4.2.2 step 3. The first dictionary is arithmetic of template 1 with its pixel at (3, -1) and keeps its contexts.
    [Theory]
    [InlineData("0600 03FF", "0500 03FF", null)]
    [InlineData("0400 03FF", "0500 03FF", "did not retain")]
    [InlineData("0600 03FF", "0500 02FF", "other templates")]
    [InlineData("0600 03FF", "0900 03FF", "other templates")]
    [InlineData("0602 03FF FFFFFFFF", "0500 03FF", "other templates")]
    [InlineData("0602 03FF FFFFFFFF", "0502 03FF FFFFFFFE", "other templates")]
    [InlineData("0602 03FF FFFFFFFF", "1502 03FF", "other templates")]
    [InlineData("1602 03FF", "1502 03FF", null)]
    public void Contexts_pass_only_between_dictionaries_coded_alike(string first, string second, string? failure)
    {
        byte[] file = File(
            PageInformation(0, 1, 8, 2),
            Segment(1, 0, 1, [], Hex(first), U32(1), U32(1)),
            Segment(2, 0, 1, [1], Hex(second), U32(1), U32(1))
        );
        AssertOutcome(file, failure);
    }

    [Fact]
    public void Contexts_without_a_dictionary_to_take_them_from_are_malformed() =>
        AssertOutcome(File(PageInformation(0, 1, 8, 2), Segment(1, 0, 1, [], Hex("0500 03FF"), new byte[8])), "refers to none");

    // Huffman flags: 2 is no choice for the first S, the refinement's sizes and places or a dictionary's two deltas.
    [Theory]
    [InlineData(6, "0001 0002", "chooses Huffman table 2")]
    [InlineData(6, "0003 0080 FFFFFFFF", "chooses Huffman table 2")]
    [InlineData(6, "0001 0080", null)]
    [InlineData(6, "0001 0003", "more Huffman tables")]
    [InlineData(0, "0009", "chooses Huffman table 2")]
    [InlineData(0, "0021", "chooses Huffman table 2")]
    [InlineData(0, "0041", "more Huffman tables")]
    [InlineData(0, "0081", null)]
    [InlineData(0, "0083 FFFFFFFF", "more Huffman tables")]
    public void A_table_choice_the_field_does_not_define_is_malformed(int type, string fields, string? failure)
    {
        byte[] region = type == 6 ? Region(8, 2, 0, 0, Or) : [];
        AssertOutcome(File(PageInformation(0, 1, 8, 2), Segment(1, type, 1, [], region, Hex(fields), new byte[8])), failure);
    }

    // The two tables of the suite, the second with an out-of-band line. Only a width delta and an S delta have one.
    [Theory]
    [InlineData("000D", 1, null)]
    [InlineData("000D", 2, "with an out-of-band line")]
    [InlineData("0031", 2, null)]
    [InlineData("0031", 1, "without an out-of-band line")]
    public void A_custom_table_has_an_out_of_band_line_only_where_one_is_needed(string flags, uint table, string? failure)
    {
        byte[] file = File(
            PageInformation(0, 1, 8, 2),
            Segment(1, 53, 1, [], Hex("24000000010000004C4088D8B850")),
            Segment(2, 53, 1, [], Hex("25000000000000004B4088D8B86C")),
            Segment(3, 0, 1, [table], Hex(flags), new byte[8])
        );
        AssertOutcome(file, failure);
    }

    [Fact]
    public void A_region_without_pixels_is_malformed_and_one_past_the_limits_refused()
    {
        Assert.Throws<MalformedFileException>(() => Decode(0, 1));
        Assert.Throws<MalformedFileException>(() => Decode(1, 0));
        Assert.Throws<LimitExceededException>(() => Decode(uint.MaxValue, 1));
        Assert.Throws<LimitExceededException>(() => Decode(1, uint.MaxValue));
        Decode(1, 1);

        static void Decode(uint width, uint height) =>
            Open(File(PageInformation(0, 1, 8, 2), Generic(1, 1, Region(width, height, 0, 0, Or), [])))
                .Decode(0, new Jbig2StandIn().Procedures, CancellationToken.None);
    }

    // Bit 3 of a region's flags, which T.88's third amendment defines.
    [Fact]
    public void A_region_with_the_colour_extension_is_unsupported()
    {
        Jbig2Document document = Open(File(PageInformation(0, 1, 8, 2), Generic(1, 1, Region(8, 2, 0, 0, 8), [])));
        Assert.Throws<UnsupportedFormatException>(() => document.Decode(0, CancellationToken.None));
    }

    [Fact]
    public void Header_fields_that_end_early_are_malformed()
    {
        foreach (int length in Enumerable.Range(0, 38))
        {
            byte[] fields = [.. Region(8, 2, 0, 0, Or), 0, .. new byte[20]];
            byte[] file = File(
                PageInformation(0, 1, 8, 2),
                Segment(1, 16, 1, [], [0, 4, 4], U32(1)),
                Segment(2, 22, 1, [1], fields[..length])
            );
            AssertOutcome(file, "ends inside its header fields");
        }
    }

    private static void AssertOutcome(byte[] file, string? failure)
    {
        void Decode() => Open(file).Decode(0, new Jbig2StandIn().Procedures, CancellationToken.None);
        if (failure is null)
        {
            Decode();
        }
        else
        {
            Assert.Contains(failure, Assert.Throws<MalformedFileException>(Decode).Message, StringComparison.Ordinal);
        }
    }

    private static Jbig2StandIn Decode(string name, int page = 0)
    {
        var calls = new Jbig2StandIn();
        Open(Case(name)).Decode(page, calls.Procedures, CancellationToken.None);
        return calls;
    }

    private static (int, int, bool, int, bool) Shape(Jbig2GenericParameters generic) =>
        (generic.Width, generic.Height, generic.Mmr, generic.Template, generic.TypicalPrediction);

    private static void AssertData(byte[] data, int length, string start)
    {
        Assert.Equal(length, data.Length);
        Assert.Equal(start, Convert.ToHexString(data[..4]));
    }

    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));
}
