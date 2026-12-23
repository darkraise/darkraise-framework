using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures.Jbig2CodedBits;
using static Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures.Jbig2ProcedureTests;

namespace Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures;

// What each procedure charges, where it can be cancelled, and that damaged data gives no other failure.
public sealed class Jbig2WorkLimitTests
{
    // Generic template 0 has 65,536 contexts, templates 1 to 3 have 8,192, 1,024 and 1,024.
    [Theory]
    [InlineData("generic-t0-33x6", 65536 + 256 + (33 * 6))]
    [InlineData("generic-t1-33x6", 8192 + 256 + (33 * 6))]
    [InlineData("generic-t2-33x6", 1024 + 256 + (33 * 6))]
    [InlineData("generic-t3-33x6-tpgd", 1024 + 256 + (33 * 6))]
    // Four units a pixel with adaptive pixels away from their nominal places.
    [InlineData("generic-t0-at-far", 65536 + 256 + (4 * 150 * 40))]
    // Both the reference's generic region, of template 0, and the refinement, at four units a pixel, whose templates have
    // 8,192 and 1,024 contexts.
    [InlineData("refine-t0-33x5", 65536 + 256 + (33 * 5) + 8192 + 256 + (4 * 33 * 5))]
    [InlineData("refine-t1-33x5-tpgr", 65536 + 256 + (33 * 5) + 1024 + 256 + (4 * 33 * 5))]
    // MMR takes two lines of run lengths in four bytes each for the fax decoder, up to two a pixel and 64 more.
    [InlineData("suite-bitmap-mmr", 256 + (399 * 400) + (2 * 4 * ((2 * 399) + 64)))]
    public void A_region_costs_its_pixels_and_its_contexts(string id, long expected)
    {
        Assert.Equal(expected, Cost(id));
        AssertEnds(id, expected);
    }

    // The three symbols of one height class, side by side in 5 by 2 pixels, and two export runs.
    [Fact]
    public void A_symbol_dictionary_costs_its_symbols_classes_and_export_runs()
    {
        const long expected = (3 * 64) + 1024 + (256 + 6) + 256 + (256 + 4) + (256 + 10) + (2 * 1024);
        Jbig2Work work = Work(expected);

        ThreeSymbolDictionary(work);

        Assert.Equal(expected, work.Spent);
        Assert.Throws<ImageLimitExceededException>(() => ThreeSymbolDictionary(Work(expected - 1)));
    }

    // The identifiers' 35 run codes and 3 lengths with a table each, 3 instances, the region, and the bytes the two
    // symbols with pixels cover: one a row each.
    [Fact]
    public void A_text_region_costs_its_identifiers_and_instances()
    {
        const long expected = ((35 + 3) * 64) + (2 * 4096) + (3 * 64) + (256 + 16) + 2 + 2;
        IReadOnlyList<Jbig2Bitmap> symbols = ThreeSymbolDictionary(Work()).Exported;
        Jbig2Work work = Work(expected);

        Jbig2Procedures.Text(TextParameters(symbols, 3), ThreeInstances(), work);

        Assert.Equal(expected, work.Spent);
        Assert.Throws<ImageLimitExceededException>(() =>
            Jbig2Procedures.Text(TextParameters(symbols, 3), ThreeInstances(), Work(expected - 1))
        );
    }

    // 17 patterns of 4 by 4 pixels in template 0, whose first adaptive pixel is never at its nominal place, then 61 by 43 pixels with a grid of 11 by 9 cells in five planes, each
    // cell four rows of one byte.
    [Fact]
    public void A_halftone_costs_its_patterns_cells_and_planes()
    {
        const long patterns = (17 * 64) + 65536 + (256 + (4 * 17 * 16)) + (17 * (256 + 16));
        const long halftone = (256 + (61 * 43)) + (99 * 64) + 65536 + (5 * (256 + 99)) + (99 * 4);

        Assert.Equal(patterns + halftone, Cost("halftone-t0-4x4"));
        AssertEnds("halftone-t0-4x4", patterns + halftone);
    }

    // Declared numbers the data cannot keep: refused before anything is allocated for them.
    [Theory]
    [InlineData("refuse-symbols-too-many")]
    [InlineData("refuse-patterns-too-many")]
    [InlineData("refuse-halftone-grid-too-large")]
    [InlineData("refuse-region-too-large")]
    public void A_declared_number_past_the_limit_is_refused_before_it_is_allocated(string id)
    {
        byte[] file = Jbig2Walker.ReadCase(id);
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Jbig2Walker.DecodePage(file));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, 200_000);
    }

    // 100,000 patterns of 255 by 1 pixels, all white in one bit: 3,187,500 bytes side by side and 32 each. The width
    // alone would have the fax decoder hold 51 million run lengths of each of two lines.
    [Fact]
    public void The_run_lengths_of_a_wide_MMR_bitmap_are_held_to_its_data()
    {
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Jbig2Procedures.Patterns(
                new Jbig2PatternParameters(255, 1, 100_000, Mmr: true, Template: 0),
                new byte[] { 0x80 },
                Work(1 << 30)
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 3_187_500 + 3_200_000, 3_187_500 + 3_200_000 + 1_000);
    }

    // What is kept between pages is bounded by its cost, so a table costs no less than its memory. 3 lines without a
    // code, and 3 whose codes are 255 bits long, which take the most arrays.
    [Theory]
    [InlineData("00 00000000 00000000 00")]
    [InlineData("0E 00000000 00000000 FF 7F FF 80")]
    public void A_code_table_costs_at_least_the_memory_it_takes(string hexadecimal)
    {
        byte[] data = Convert.FromHexString(hexadecimal.Replace(" ", "", StringComparison.Ordinal));
        Jbig2Work work = Work();
        Jbig2HuffmanTable.Read(data, Work());

        long before = GC.GetAllocatedBytesForCurrentThread();
        Jbig2HuffmanTable table = Jbig2HuffmanTable.Read(data, work);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.False(table.HasOutOfBand);
        Assert.InRange(allocated, 1, work.Spent);
    }

    // 8,000 runs of no symbols before the three are exported, each second one of them exported itself.
    [Fact]
    public void Empty_export_runs_allocate_nothing()
    {
        byte[] data = ThreeSymbolData(new string('0', 5 * 8_000));
        Jbig2Work work = Work(1 << 24);
        ThreeSymbolDictionary(Work());

        long before = GC.GetAllocatedBytesForCurrentThread();
        Jbig2SymbolDictionary dictionary = Jbig2Procedures.SymbolDictionary(DictionaryParameters(3), data, work);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(3, dictionary.Exported.Count);
        Assert.InRange(allocated, 0, 8_000);
    }

    [Fact]
    public void Instances_past_the_limit_are_refused()
    {
        IReadOnlyList<Jbig2Bitmap> symbols = ThreeSymbolDictionary(Work()).Exported;

        Assert.Throws<ImageLimitExceededException>(() =>
            Jbig2Procedures.Text(TextParameters(symbols, uint.MaxValue), ThreeInstances(), Work(1 << 30))
        );
    }

    // Arithmetic data past its end can give height classes and export runs of no symbols for ever.
    [Theory]
    [InlineData("refuse-symbols-empty-classes")]
    [InlineData("refuse-symbols-empty-export-runs")]
    public void Loops_without_output_end_at_the_limit(string id)
    {
        byte[] file = Jbig2Walker.ReadCase(id);

        Assert.Throws<ImageLimitExceededException>(() =>
            Jbig2Walker.DecodePage(file, new DecodeLimits { MaxDecompressedBytes = 1 << 26 })
        );
    }

    [Theory]
    [InlineData("refuse-symbols-exported-too-many")]
    [InlineData("refuse-text-no-symbols")]
    public void Symbols_that_are_not_there_are_malformed(string id)
    {
        byte[] file = Jbig2Walker.ReadCase(id);

        Assert.Throws<MalformedFileException>(() => Jbig2Walker.DecodePage(file));
    }

    // Symbols side by side may be wider than an image may be, but not hold more pixels.
    [Fact]
    public void A_height_class_is_held_to_the_pixel_limit_not_the_width()
    {
        var wide = new Jbig2Work(new DecodeLimits { MaxWidth = 4 }, TestContext.Current.CancellationToken);
        var many = new Jbig2Work(new DecodeLimits { MaxPixels = 9 }, TestContext.Current.CancellationToken);

        Assert.Equal(3, ThreeSymbolDictionary(wide).Exported.Count);
        Assert.Throws<ImageLimitExceededException>(() => ThreeSymbolDictionary(many));
    }

    // 17 patterns of 4 pixels are coded as one bitmap 68 wide, on a page 61 wide.
    [Fact]
    public void Patterns_are_held_to_the_pixel_limit_not_the_width()
    {
        byte[] file = Jbig2Walker.ReadCase("halftone-t0-4x4");

        Assert.Equal(61, Jbig2Walker.DecodePage(file, new DecodeLimits { MaxWidth = 61 }).Width);
        Assert.Throws<ImageLimitExceededException>(() => Jbig2Walker.DecodePage(file, new DecodeLimits { MaxWidth = 60 }));
    }

    [Fact]
    public void Every_step_is_a_checkpoint()
    {
        IReadOnlyList<Jbig2Bitmap> symbols = [];

        // The widths of three symbols of one class, their bitmaps, then a run of none and one of all.
        Assert.Equal(
            "HeightClass 0, Symbol 0, Symbol 1, Symbol 2, Symbol 0, Symbol 1, Symbol 2, ExportRun 0, ExportRun 0",
            Checkpoints(() => symbols = ThreeSymbolDictionary(Work()).Exported)
        );

        // The lengths of the symbols' identifiers come first.
        Assert.Equal(
            "Symbol 0, Symbol 1, Symbol 2, Instance 0, Instance 1, Instance 2",
            Checkpoints(() => Jbig2Procedures.Text(TextParameters(symbols, 3), ThreeInstances(), Work()))
        );
        Assert.Equal(
            "GridRow 0, GridRow 1, GridRow 2",
            Checkpoints(() => Jbig2Procedures.Halftone(HalftoneParameters([symbols[0]], 1, 3), default, Work()))
        );

        // The skipped cells, a plane, and the cells drawn.
        Assert.Equal(
            "GridRow 0, GridRow 1, Row 0, Row 1, GridRow 0, GridRow 1",
            Checkpoints(() =>
                Jbig2Procedures.Halftone(HalftoneParameters([symbols[0], symbols[0]], 1, 2) with { Skip = true }, default, Work())
            )
        );
        Assert.Equal("Row 0, Row 1, Row 2, Row 3, Row 4, Row 0, Row 1, Row 2, Row 3, Row 4", Checkpoints("refine-t0-33x5"));
        Assert.Equal(string.Join(", ", Enumerable.Range(0, 400).Select(row => $"Row {row}")), Checkpoints("suite-bitmap-mmr"));
    }

    // A row can hold millions of patterns, a table of any number of lines is one segment, and one pattern needs no bit
    // planes, so nothing else holds the grid's width.
    [Fact]
    public void Long_rows_lists_and_tables_are_checked_inside()
    {
        var wide = new Jbig2Work(new DecodeLimits { MaxWidth = 200_000 }, TestContext.Current.CancellationToken);
        Jbig2At[] nominal = [new(2, -1)];
        Jbig2At[] moved = [new(3, -1)];
        foreach (Jbig2At[] adaptive in (Jbig2At[][])[nominal, moved])
        {
            var parameters = new Jbig2GenericParameters(200_000, 1, Mmr: false, Template: 2, TypicalPrediction: false, adaptive);

            Assert.Equal("Row 0, Row 0, Row 0, Row 0", Checkpoints(() => Jbig2Procedures.Generic(parameters, default, wide)));
        }

        Assert.Equal(
            "Row 0, Symbol 0, Symbol 1, Symbol 2",
            Checkpoints(() =>
                Jbig2Procedures.Patterns(new Jbig2PatternParameters(1, 1, 3, Mmr: false, Template: 0), default, Work())
            )
        );
        Assert.Equal(
            "GridRow 0, GridRow 0, GridRow 1, GridRow 1",
            Checkpoints(() =>
                Jbig2Procedures.Halftone(HalftoneParameters([new Jbig2Bitmap(1, 1)], 70_000, 2), default, Work(1 << 24))
            )
        );

        // From 0 to 3 in lines of one value.
        byte[] table = [0, .. (byte[])[0, 0, 0, 0, 0, 0, 0, 3], 0, 0];
        Assert.Equal("Row 0, Row 1, Row 2", Checkpoints(() => Jbig2HuffmanTable.Read(table, Work())));
    }

    [Theory]
    [InlineData("generic-t0-33x6", "Row")]
    [InlineData("suite-bitmap-mmr", "Row")]
    [InlineData("refine-t0-33x5", "Row")]
    [InlineData("suite-bitmap-symbol", "Row, HeightClass, Symbol, ExportRun, Instance")]
    [InlineData("suite-bitmap-symbol-symhuff-texthuff", "Row, HeightClass, Symbol, ExportRun, Instance")]
    [InlineData("suite-bitmap-symbol-symhuffrefineseveral", "Row, HeightClass, Symbol, ExportRun, Instance")]
    [InlineData("suite-bitmap-halftone-skip-grid", "Row, GridRow")]
    public void Cancelling_at_a_checkpoint_stops_at_the_next(string id, string kinds)
    {
        byte[] file = Jbig2Walker.ReadCase(id);
        foreach (Jbig2Checkpoint kind in kinds.Split(", ").Select(Enum.Parse<Jbig2Checkpoint>))
        {
            using var source = new CancellationTokenSource();
            int after = 0;
            Jbig2Checkpoints.Hook = (checkpoint, _) =>
            {
                after += source.IsCancellationRequested ? 1 : 0;
                if (checkpoint == kind)
                {
                    source.Cancel();
                }
            };
            try
            {
                Assert.Throws<OperationCanceledException>(() => Jbig2Walker.DecodePage(file, token: source.Token));
            }
            finally
            {
                Jbig2Checkpoints.Hook = null;
            }

            Assert.Equal(0, after);
        }
    }

    // One segment for each procedure and coding, cut at each byte and with each byte changed.
    [Theory]
    [InlineData("generic-t0-33x6-tpgd", 1)]
    [InlineData("suite-bitmap-mmr", 1)]
    [InlineData("refine-t0-33x5-tpgr", 2)]
    [InlineData("suite-bitmap-symbol", 1)]
    [InlineData("suite-bitmap-symbol", 2)]
    [InlineData("suite-bitmap-symbol-textrefine", 2)]
    [InlineData("suite-bitmap-symbol-symbolrefineseveral", 2)]
    [InlineData("suite-bitmap-symbol-symhuffcustom-texthuffcustom", 1)]
    [InlineData("suite-bitmap-symbol-symhuff-texthuff", 1)]
    [InlineData("suite-bitmap-symbol-symhuff-texthuff", 2)]
    [InlineData("suite-bitmap-symbol-texthuffrefine", 2)]
    [InlineData("suite-bitmap-symbol-symhuffrefineseveral", 2)]
    [InlineData("halftone-t0-4x4", 1)]
    [InlineData("halftone-t0-4x4", 2)]
    [InlineData("suite-bitmap-halftone-10bpp-mmr", 1)]
    [InlineData("suite-bitmap-halftone-10bpp-mmr", 2)]
    public void Damaged_data_gives_a_result_or_a_typed_failure(string id, uint number)
    {
        byte[] file = Jbig2Walker.ReadCase(id);
        Jbig2Walker.Segment[] segments = [.. Jbig2Walker.Segments(file)];
        var walker = new Jbig2Walker(Work(1L << 40));
        foreach (Jbig2Walker.Segment before in segments.TakeWhile(segment => segment.Number != number))
        {
            walker.Decode(before);
        }

        Jbig2Walker.Segment target = segments.Single(segment => segment.Number == number);
        int length = 0;
        walker.Body = data =>
        {
            length = data.Length;
            return data;
        };
        walker.Decode(target);
        Assert.NotEqual(0, length);

        for (int i = 0; i < length; i++)
        {
            int at = i;
            Try(walker, target, data => data[..at], $"cut at {at}");
            foreach (byte change in (byte[])[0x01, 0x80, 0xFF])
            {
                Try(
                    walker,
                    target,
                    data =>
                    {
                        byte[] changed = data.ToArray();
                        changed[at] ^= change;
                        return changed;
                    },
                    $"byte {at} changed by {change:X2}"
                );
            }
        }
    }

    private static void Try(
        Jbig2Walker walker,
        Jbig2Walker.Segment segment,
        Func<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>> body,
        string change
    )
    {
        walker.Body = body;
        walker.Work = Work(1 << 22);
        Exception? exception = Record.Exception(() => walker.Decode(segment));
        Assert.True(exception is null or MalformedFileException or ImageLimitExceededException, $"{change}: {exception}");
    }

    private static long Cost(string id)
    {
        Jbig2Work work = Work(1L << 40);
        var walker = new Jbig2Walker(work);
        foreach (Jbig2Walker.Segment segment in Jbig2Walker.Segments(Jbig2Walker.ReadCase(id)))
        {
            walker.Decode(segment);
        }

        return work.Spent;
    }

    // The page decodes at its cost and not below.
    private static void AssertEnds(string id, long cost)
    {
        byte[] file = Jbig2Walker.ReadCase(id);
        Jbig2Walker.DecodePage(file, new DecodeLimits { MaxDecompressedBytes = cost });
        Assert.Throws<ImageLimitExceededException>(() =>
            Jbig2Walker.DecodePage(file, new DecodeLimits { MaxDecompressedBytes = cost - 1 })
        );
    }

    private static string Checkpoints(string id) => Checkpoints(() => Jbig2Walker.DecodePage(Jbig2Walker.ReadCase(id)));

    private static string Checkpoints(Action decode)
    {
        List<string> seen = [];
        Jbig2Checkpoints.Hook = (checkpoint, value) => seen.Add($"{checkpoint} {value}");
        try
        {
            decode();
        }
        finally
        {
            Jbig2Checkpoints.Hook = null;
        }

        return string.Join(", ", seen);
    }
}
