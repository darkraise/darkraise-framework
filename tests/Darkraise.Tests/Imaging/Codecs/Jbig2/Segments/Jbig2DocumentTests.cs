using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

public sealed class Jbig2DocumentTests
{
    [Fact]
    public void Every_file_of_the_corpus_has_the_pages_its_row_gives()
    {
        List<string> wrong = [];
        int pages = 0;
        foreach (Row row in Rows().Where(row => row.Refuse is null))
        {
            IReadOnlyList<Jbig2Page> found = row.Open().Pages;
            pages += found.Count;
            if (
                !found
                    .Select(page => (page.Width, page.Height))
                    .SequenceEqual(row.Pages.Select(page => (page.Width, page.Height)))
            )
            {
                wrong.Add(row.Id);
            }
        }

        Assert.Empty(wrong);
        Assert.Equal(273, pages);
    }

    [Fact]
    public void A_page_gives_its_resolution_in_pixels_per_metre()
    {
        byte[] page = PageInformation(0, 1, 8, 2);
        Jbig2TestStream.U32(11812).CopyTo(page, 11 + 8);
        Jbig2TestStream.U32(5906).CopyTo(page, 11 + 12);
        Assert.Equal(new Jbig2Page(8, 2, 11812, 5906), Assert.Single(Open(File(page)).Pages));
    }

    [Fact]
    public void A_page_of_unknown_height_ends_with_its_last_stripe()
    {
        byte[] file = File(
            PageInformation(0, 1, 8, uint.MaxValue, striped: true),
            Generic(1, 1, Region(8, 90, 0, 0, Or), []),
            EndOfStripe(2, 1, 3),
            EndOfStripe(3, 1, 20)
        );
        Assert.Equal(21, Assert.Single(Open(file).Pages).Height);
    }

    // 7.4.10 ends every page of unknown height with a stripe. Where the last one is missing, what is drawn below the one
    // before it still shows.
    [Fact]
    public void A_region_drawn_after_the_last_stripe_and_below_it_makes_the_page_higher()
    {
        byte[] stripe = File(
            PageInformation(0, 1, 8, uint.MaxValue, striped: true),
            Generic(1, 1, Region(8, 90, 0, 0, Or), []),
            EndOfStripe(2, 1, 11)
        );
        Assert.Equal(24, Height(Generic(3, 1, Region(8, 12, 0, 12, Or), [])));
        Assert.Equal(12, Height(Generic(3, 1, Region(8, 5, 0, 2, Or), [])));
        Assert.Equal(12, Height(Generic(3, 1, Region(8, 12, 0, 12, Or), [], 36)));

        int Height(byte[] region) => Assert.Single(Open([.. stripe, .. region]).Pages).Height;
    }

    // The intermediate region is not drawn, and the last one ends at the 12 rows it codes.
    [Fact]
    public void Without_a_stripe_it_ends_with_the_lowest_region_drawn()
    {
        byte[] unknownLength =
        [
            .. Header(3, 38, 1, [], uint.MaxValue),
            .. Region(8, 90, 0, 5, Or),
            .. Convert.FromHexString("010000" + "0000000C"),
        ];
        byte[] page = PageInformation(0, 1, 8, uint.MaxValue, striped: true);
        byte[] region = Generic(1, 1, Region(8, 9, 0, 2, Or), []);
        byte[] intermediate = Generic(2, 1, Region(8, 50, 0, 0, Or), [], 36);
        Assert.Equal(11, Assert.Single(Open(File(page, region, intermediate)).Pages).Height);
        Assert.Equal(17, Assert.Single(Open(File(page, region, intermediate, unknownLength)).Pages).Height);
    }

    [Theory]
    [InlineData(-9)]
    [InlineData(-10)]
    public void A_page_of_unknown_height_without_a_row_is_malformed(int y)
    {
        byte[] page = PageInformation(0, 1, 8, uint.MaxValue, striped: true);
        Assert.Throws<MalformedFileException>(() => Open(File(page, Generic(1, 1, Region(8, 9, 0, y, Or), []))));
        Assert.Throws<MalformedFileException>(() => Open(File(page)));
    }

    [Fact]
    public void A_stripe_that_ends_past_the_limits_fails_the_file()
    {
        byte[] page = PageInformation(0, 1, 8, uint.MaxValue, striped: true);
        Assert.Throws<LimitExceededException>(() => Open(File(page, EndOfStripe(1, 1, uint.MaxValue))));
        Assert.Throws<LimitExceededException>(() => Open(File(page, EndOfStripe(1, 1, 65_535))));
        Assert.Equal(65_535, Assert.Single(Open(File(page, EndOfStripe(1, 1, 65_534))).Pages).Height);
    }

    // As several encoders write their files: the page's symbols first, one number for every end of page, and the wrong
    // page in it.
    [Fact]
    public void Dictionaries_may_precede_their_page_and_ends_of_page_may_name_another()
    {
        byte[] file = File(
            Symbols(1, 1, [], 1, 1),
            PageInformation(2, 1, 8, 2),
            TextRegion(3, 1, [1], Region(8, 2, 0, 0, Or), 1),
            Segment(0, 49, 0, []),
            PageInformation(5, 2, 9, 3),
            Segment(0, 49, 1, []),
            Segment(6, 51, 1, [])
        );
        Jbig2Document document = Open(file);
        Assert.Equal([(8, 2), (9, 3)], document.Pages.Select(page => (page.Width, page.Height)));
        document.Decode(0, new Jbig2StandIn().Procedures, CancellationToken.None);
    }

    [Fact]
    public void More_pages_than_MaxFrames_fail_the_file()
    {
        byte[] file = File([.. Enumerable.Range(1, 4).Select(page => PageInformation((uint)page, (uint)page, 8, 2))]);
        Assert.Equal(4, Open(file, new DecodeLimits { MaxFrames = 4 }).Pages.Count);
        Assert.Throws<LimitExceededException>(() => Open(file, new DecodeLimits { MaxFrames = 3 }));
    }

    [Fact]
    public void A_second_page_information_or_one_of_no_page_is_malformed()
    {
        Assert.Throws<MalformedFileException>(() => Open(File(PageInformation(0, 1, 8, 2), PageInformation(1, 1, 8, 2))));
        Assert.Throws<MalformedFileException>(() => Open(File(PageInformation(0, 0, 8, 2))));
        Assert.Throws<MalformedFileException>(() => Open(File()));
    }

    [Fact]
    public void Comments_and_other_extensions_not_marked_necessary_are_skipped()
    {
        byte[] file = File(
            PageInformation(0, 1, 8, 2),
            Segment(1, 62, 1, [], U32(0x2000_0000)),
            Segment(2, 62, 1, [77], U32(0x6000_0009), [1, 2, 3]),
            Segment(3, 52, 1, [], U32(1), U32(1))
        );
        List<long> decoded = [];
        try
        {
            Jbig2Document document = Open(file);
            Jbig2Checkpoints.Hook = (_, number) => decoded.Add(number);
            Assert.Equal(new byte[2], document.Decode(0, CancellationToken.None).Data);
        }
        finally
        {
            Jbig2Checkpoints.Hook = null;
        }

        Assert.Equal([0], decoded);
    }

    // The comment, the profiles and the ends of the first page have the number of the dictionary after them.
    [Fact]
    public void A_segment_with_nothing_to_decode_does_not_take_a_number()
    {
        byte[] file = File(
            Segment(2, 62, 1, [], U32(0x2000_0000)),
            Segment(2, 52, 0, [], U32(0)),
            Segment(2, 49, 1, []),
            PageInformation(1, 1, 8, 2),
            Symbols(2, 1, [], 3, 3),
            TextRegion(3, 1, [2], Region(8, 2, 0, 0, Or), 1)
        );
        var standIn = new Jbig2StandIn();
        Open(file).Decode(0, standIn.Procedures, CancellationToken.None);
        Assert.Equal(3, standIn.Parameters<Jbig2TextParameters>().Symbols.Count);
    }

    [Fact]
    public void An_embedded_stream_is_whole_without_an_end_of_page_and_ends_at_one()
    {
        byte[] page = PageInformation(0, 1, 8, 2);
        Assert.Equal(new Jbig2Page(8, 2, 0, 0), Assert.Single(OpenEmbedded([], page).Pages));

        // The line end a writer counted into the stream's length.
        Assert.Single(OpenEmbedded([], [.. page, 0x0D, 0x0A]).Pages);

        // Enough bytes for a segment's header, which they do not make: of a reserved type, with data past the end.
        byte[] rest = [.. Enumerable.Repeat((byte)0xFF, 16)];
        byte[] end = Segment(1, 49, 1, []);
        Assert.ThrowsAny<FileFormatException>(() => OpenEmbedded([], [.. page, .. rest]));
        Assert.Single(OpenEmbedded([], [.. page, .. end, .. rest]).Pages);
        Assert.Single(OpenEmbedded([.. Symbols(2, 0, [], 3, 3), .. end, .. rest], page).Pages);
    }

    // PDFium, jbig2dec and poppler look at no page in the streams of a PDF image: rows embedded-region-of-page-2,
    // embedded-region-of-page-0 and embedded-dictionary-of-page-2.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(2, 70_000)]
    public void Every_segment_of_an_embedded_image_belongs_to_its_page(uint dictionaryPage, uint regionPage)
    {
        byte[] region = TextRegion(3, regionPage, [2], Region(8, 2, 0, 0, Or), 1);
        byte[] dictionary = Symbols(2, dictionaryPage, [], 3, 3);
        byte[][] streams =
        [
            [.. PageInformation(1, 2, 8, 2), .. dictionary, .. region],
            [.. PageInformation(1, 1, 8, 2), .. region],
        ];
        for (int shared = 0; shared < streams.Length; shared++)
        {
            var standIn = new Jbig2StandIn();
            Jbig2Document document = OpenEmbedded(shared == 0 ? [] : dictionary, streams[shared]);
            document.Decode(0, standIn.Procedures, CancellationToken.None);
            Assert.Equal(3, standIn.Parameters<Jbig2TextParameters>().Symbols.Count);
        }

        // A file's segments belong to the pages they name.
        if (regionPage != 1)
        {
            Assert.Throws<MalformedFileException>(() => Open(File(PageInformation(1, 1, 8, 2), dictionary, region)));
        }
    }

    // What the globals hold belongs to no page, whatever it says.
    [Fact]
    public void A_region_in_the_globals_is_malformed() =>
        Assert.Throws<MalformedFileException>(() =>
            OpenEmbedded(Generic(1, 1, Region(8, 1, 0, 0, Or), [0x80]), PageInformation(2, 1, 8, 2))
        );

    // As PDFium does: no segment is shorter than 11 bytes.
    [Fact]
    public void Up_to_ten_bytes_after_a_streams_last_segment_are_passed_over()
    {
        byte[] globals = Symbols(1, 0, [], 3, 3);
        byte[] page = [.. PageInformation(2, 1, 8, 2), .. TextRegion(3, 1, [1], Region(8, 2, 0, 0, Or), 1)];
        byte[] rest = [.. "0123456789ab"u8];
        for (int length = 0; length <= 10; length++)
        {
            Assert.Single(OpenEmbedded([.. globals, .. rest[..length]], [.. page, .. rest[..length]]).Pages);
        }

        Assert.Throws<MalformedFileException>(() => OpenEmbedded(globals, [.. page, .. rest[..11]]));
        Assert.Throws<MalformedFileException>(() => OpenEmbedded([.. globals, .. rest[..11]], page));
    }

    [Fact]
    public void An_embedded_stream_holds_one_page()
    {
        byte[] first = PageInformation(0, 1, 8, 2);
        Assert.Throws<MalformedFileException>(() => OpenEmbedded([], [.. first, .. PageInformation(1, 2, 8, 2)]));
        Assert.Throws<MalformedFileException>(() => OpenEmbedded(first, PageInformation(1, 2, 8, 2)));
    }

    // Two segments of one number: the globals come before the page.
    [Fact]
    public void The_first_segment_of_a_number_is_the_one_referred_to()
    {
        byte[] page =
        [
            .. PageInformation(1, 1, 8, 2),
            .. Symbols(2, 1, [], 5, 5),
            .. TextRegion(3, 1, [2], Region(8, 2, 0, 0, Or), 1),
        ];
        var standIn = new Jbig2StandIn();
        OpenEmbedded(Symbols(2, 0, [], 3, 3), page).Decode(0, standIn.Procedures, CancellationToken.None);
        Assert.Equal(3, standIn.Parameters<Jbig2TextParameters>().Symbols.Count);
    }

    // Annex H's stream with every byte cut off its end: what is left either opens or fails with its own exception, and
    // the pages that open decode or fail so too.
    [Fact]
    public void A_cut_file_fails_with_a_format_exception()
    {
        byte[] file = Case("suite-annex-h.jb2");
        int opened = 0;
        for (int length = 0; length < file.Length; length++)
        {
            try
            {
                Jbig2Document document = Open(file[..length]);
                opened++;
                for (int page = 0; page < document.Pages.Count; page++)
                {
                    document.Decode(page, new Jbig2StandIn().Procedures, CancellationToken.None);
                }
            }
            catch (MalformedFileException) { }
        }

        // The 19 ends of a segment, from the first page information to the last end of page, and the ten bytes after each,
        // which hold no whole header.
        Assert.Equal(19 * 11, opened);
    }

    [Fact]
    public void A_changed_byte_gives_a_page_or_a_format_exception()
    {
        byte[][] files = [Case("suite-annex-h.jb2"), Case("pages-interleaved-random.jb2")];
        var limits = new DecodeLimits { MaxDecompressedBytes = 1 << 20, MaxPixels = 1 << 20 };
        foreach (byte[] file in files)
        {
            for (int i = 0; i < file.Length; i++)
            {
                foreach (byte value in (byte[])[0x00, 0x01, 0x7F, 0x80, 0xFF])
                {
                    byte[] changed = [.. file];
                    changed[i] = value;
                    try
                    {
                        Jbig2Document document = Open(changed, limits);
                        for (int page = 0; page < document.Pages.Count; page++)
                        {
                            document.Decode(page, Blank(), CancellationToken.None);
                        }
                    }
                    catch (FileFormatException) { }
                }
            }
        }

        // As the procedures do, the stand-ins charge a declared count before they allocate for it.
        static Jbig2SegmentProcedures Blank()
        {
            Jbig2SegmentProcedures procedures = new Jbig2StandIn().Procedures;
            return procedures with
            {
                SymbolDictionary = (parameters, data, work) =>
                {
                    work.ChargeSteps(parameters.Exported);
                    return procedures.SymbolDictionary(parameters, data, work);
                },
                Patterns = (parameters, data, work) =>
                {
                    work.ChargeSteps(parameters.Count, 65_536);
                    return procedures.Patterns(parameters, data, work);
                },
            };
        }
    }

    [Fact]
    public void Cancellation_is_seen_before_each_segment()
    {
        byte[] file = Case("suite-annex-h.jb2");
        using var cancelled = new CancellationTokenSource();
        List<long> seen = [];
        try
        {
            Jbig2Checkpoints.Hook = (checkpoint, value) =>
            {
                Assert.Equal(Jbig2Checkpoint.Segment, checkpoint);
                seen.Add(value);
                if (seen.Count == 3)
                {
                    cancelled.Cancel();
                }
            };
            Assert.Throws<OperationCanceledException>(() => Jbig2Document.Open(file, DecodeLimits.Default, cancelled.Token));
            Assert.Equal([0, 1, 2], seen);

            Jbig2Checkpoints.Hook = null;
            Jbig2Document document = Open(file);
            using var second = new CancellationTokenSource();
            Jbig2Checkpoints.Hook = (_, value) =>
            {
                seen.Add(value);
                if (value == 10)
                {
                    second.Cancel();
                }
            };
            seen.Clear();
            Assert.Throws<OperationCanceledException>(() => document.Decode(1, new Jbig2StandIn().Procedures, second.Token));

            // Page 2 is segments 8 to 14, and its text region also uses dictionary 0, of no page.
            Assert.Equal([0, 8, 9, 10], seen);
        }
        finally
        {
            Jbig2Checkpoints.Hook = null;
        }
    }

    [Fact]
    public void A_page_outside_the_document_is_refused()
    {
        Jbig2Document document = Open(File(PageInformation(0, 1, 8, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.Decode(1, CancellationToken.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.Decode(-1, CancellationToken.None));
    }

    private static Jbig2Document OpenEmbedded(byte[] globals, byte[] page) =>
        Jbig2Document.OpenEmbedded(globals, page, DecodeLimits.Default, CancellationToken.None);
}
