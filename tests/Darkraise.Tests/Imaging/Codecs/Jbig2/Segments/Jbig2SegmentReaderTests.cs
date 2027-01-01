using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

public sealed class Jbig2SegmentReaderTests
{
    // T.88 7.2.8.
    [Fact]
    public void The_two_example_headers_of_the_standard_read_as_it_says()
    {
        Jbig2Segment segment = Assert.Single(ReadSegments(File(Hex("00000020 86 6B 02 1E 05 04 00000000"))));
        Assert.Equal(32u, segment.Number);
        Assert.Equal(Jbig2SegmentType.ImmediateText, segment.Type);
        Assert.Equal([2u, 30u, 5u], References(segment));
        Assert.Equal(4u, segment.Page);

        segment = Assert.Single(
            ReadSegments(
                File(Hex("00000234 40 E0000009 02FD 0100 0002 001E 0005 0200 0201 0202 0203 0204 00000401 00000002 ABCD"))
            )
        );
        Assert.Equal(564u, segment.Number);
        Assert.Equal(Jbig2SegmentType.SymbolDictionary, segment.Type);
        Assert.Equal([256u, 2u, 30u, 5u, 512u, 513u, 514u, 515u, 516u], References(segment));
        Assert.Equal(1025u, segment.Page);
        Assert.Equal([0xAB, 0xCD], segment.Data.ToArray());
    }

    [Theory]
    [InlineData("00000100 00 20 FF 00 00000000", 0xFFu)]
    [InlineData("00000101 00 20 0100 00 00000000", 0x100u)]
    [InlineData("00010000 00 20 FFFF 00 00000000", 0xFFFFu)]
    [InlineData("00010001 00 20 00010000 00 00000000", 0x10000u)]
    public void The_segments_number_sets_the_size_of_its_references(string header, uint reference) =>
        Assert.Equal([reference], References(Assert.Single(ReadSegments(File(Hex(header))))));

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(300)]
    public void Both_forms_of_the_reference_count_leave_the_data_where_it_is(int count)
    {
        uint[] references = [.. Enumerable.Range(0, count).Select(i => (uint)i)];
        Jbig2Segment segment = Assert.Single(ReadSegments(File(Segment(1000, 0, 1, references, [7, 8, 9]))));
        Assert.Equal(references, References(segment));
        Assert.Equal([7, 8, 9], segment.Data.ToArray());
    }

    [Theory]
    [InlineData("00000001 00 A0")]
    [InlineData("00000001 00 C0")]
    public void The_count_forms_5_and_6_are_malformed(string header) =>
        Assert.Throws<MalformedFileException>(() => ReadSegments(File(Hex(header), new byte[16])));

    [Fact]
    public void A_count_past_the_end_fails_before_anything_is_allocated_for_it()
    {
        byte[] file = File(Hex("00010001 00 FFFFFFFF"), new byte[64]);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<MalformedFileException>(() => ReadSegments(file));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 65_536);
    }

    // The list jbig2_reference.py prints for the file.
    [Fact]
    public void A_random_access_file_holds_all_headers_and_then_all_data()
    {
        List<Jbig2Segment> segments = ReadSegments(Case("pages-interleaved-random.jb2"));
        Assert.Equal(
            [
                (0u, 16, 0u, 19),
                (1u, 48, 1u, 19),
                (2u, 48, 2u, 19),
                (3u, 38, 1u, 126),
                (4u, 38, 2u, 137),
                (5u, 22, 1u, 59),
                (6u, 49, 2u, 0),
                (7u, 49, 1u, 0),
                (8u, 51, 0u, 0),
            ],
            segments.Select(segment => (segment.Number, (int)segment.Type, segment.Page, segment.Data.Length))
        );
        Assert.Equal([0u], References(segments[5]));
        Assert.Equal(Hex("02 04 04 00000004 5723"), segments[0].Data[..9].ToArray());
        Assert.Equal(Hex("00000017 00000033"), segments[2].Data[..8].ToArray());
    }

    // The last is an end of page segment without its last byte.
    [Theory]
    [InlineData("")]
    [InlineData("00")]
    [InlineData("0A")]
    [InlineData("00000002 31 00 01 000000")]
    public void A_file_without_an_end_of_file_segment_ends_where_no_segment_fits_any_more(string rest)
    {
        byte[] page = PageInformation(0, 1, 8, 2);
        byte[] region = Generic(1, 1, Region(8, 2, 0, 0, Or), [0x12, 0x34]);
        byte[] sequential = File(page, region, Hex(rest));
        byte[] randomAccess = [.. File()[..8], 2, .. page[..11], .. region[..11], .. page[11..], .. region[11..], .. Hex(rest)];
        foreach (byte[] file in new[] { sequential, randomAccess })
        {
            List<Jbig2Segment> segments = ReadSegments(file);
            Assert.Equal(2, segments.Count);
            Assert.Equal(page[11..], segments[0].Data.ToArray());
            Assert.Equal(region[11..], segments[1].Data.ToArray());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(18)]
    public void Data_cut_short_is_malformed_in_both_organisations(int cut)
    {
        byte[] page = PageInformation(0, 1, 8, 2);
        byte[] region = Generic(1, 1, Region(8, 2, 0, 0, Or), [0x12, 0x34]);
        byte[] headers = [.. File()[..8], 2, .. page[..11], .. region[..11]];
        byte[] data = [.. page[11..], .. region[11..]];
        Assert.Throws<MalformedFileException>(() => ReadSegments(File(page, region)[..^cut]));
        Assert.Throws<MalformedFileException>(() => ReadSegments([.. headers, .. data[..^cut]]));
        Assert.Throws<MalformedFileException>(() => ReadSegments([.. headers, .. Segment(2, 51, 0, []), .. data[..^cut]]));
    }

    [Fact]
    public void What_follows_the_end_of_file_segment_is_not_read()
    {
        byte[] page = PageInformation(0, 1, 8, 2);
        Assert.Equal(2, ReadSegments(File(page, Segment(1, 51, 0, []), [1, 2, 3])).Count);
    }

    // 7.2.7. The adaptive pixels (-1, -84) read as FF AC, the mark that ends the coded data.
    [Fact]
    public void A_region_of_unknown_length_ends_at_the_mark_after_its_own_fields()
    {
        byte[] fields = [.. Region(8, 9, 0, 0, Or), 0, .. Hex("FFAC FFAC FFAC FFAC")];
        byte[] header = Header(0, 38, 1, [], uint.MaxValue);
        List<Jbig2Segment> segments = ReadSegments(
            File([.. header, .. fields, .. Hex("11 22 FF AC 00000007")], Segment(1, 49, 1, []))
        );
        Assert.Equal(2, segments.Count);
        Assert.Equal([.. fields, .. Hex("11 22 FF AC")], segments[0].Data.ToArray());
        Assert.Equal(7u, segments[0].RowCount);
        Assert.Null(segments[1].RowCount);
    }

    [Fact]
    public void An_MMR_region_of_unknown_length_ends_at_two_zero_bytes()
    {
        byte[] fields = [.. Region(8, 9, 0, 0, Or), 1];
        byte[] file = File([.. Header(0, 39, 1, [], uint.MaxValue), .. fields, .. Hex("FF AC 10 0000 00000003")]);
        Jbig2Segment segment = Assert.Single(ReadSegments(file));
        Assert.Equal([.. fields, .. Hex("FF AC 10 0000")], segment.Data.ToArray());
        Assert.Equal(3u, segment.RowCount);
    }

    [Theory]
    [InlineData(38, "11 22 33 FF AC 000000")]
    [InlineData(38, "11 22 33 44 55 66 77 88")]
    [InlineData(36, "11 22 FF AC 00000007")]
    [InlineData(6, "11 22 FF AC 00000007")]
    public void An_unknown_length_without_its_end_or_of_another_type_is_malformed(int type, string coded)
    {
        byte[] fields = [.. Region(8, 9, 0, 0, Or), 2, 2, 0xFF];
        byte[] file = File([.. Header(0, type, 1, [], uint.MaxValue), .. fields, .. Hex(coded)]);
        Assert.Throws<MalformedFileException>(() => ReadSegments(file));
    }

    [Fact]
    public void Segments_cost_work_before_they_are_kept()
    {
        byte[] file = File([.. Enumerable.Range(0, 11).Select(i => Segment((uint)i, 52, 0, []))]);
        Assert.Equal(11, Count(11 * 2_048));
        Assert.Throws<LimitExceededException>(() => Count(11 * 2_048 - 1));

        int Count(long bytes) =>
            Jbig2SegmentReader
                .ReadFile(file, new Jbig2Work(new DecodeLimits { MaxDecompressedBytes = bytes }, CancellationToken.None))
                .Count;
    }

    // Eleven bytes of file each, 2,048 units, which stand for 256 bytes of memory. Stripes, because every kind of segment
    // that a page may need is kept with the document.
    [Fact]
    public void Opening_a_file_allocates_no_more_than_it_charges()
    {
        const int count = 100_000;
        byte[] stripes = new byte[count * 11];
        for (int i = 0; i < count; i++)
        {
            Header((uint)i + 1, 50, 1, [], 0).CopyTo(stripes, i * 11);
        }

        byte[] file = File(PageInformation(0, 1, 8, 2), stripes);
        Assert.Throws<LimitExceededException>(() => Open(file, new DecodeLimits { MaxDecompressedBytes = count * 2_048 }));
        long before = GC.GetAllocatedBytesForCurrentThread();
        Open(file, new DecodeLimits { MaxDecompressedBytes = (count + 1) * 2_048 });
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, (count + 1) * 256);
    }

    private static uint[] References(Jbig2Segment segment) =>
        [.. Enumerable.Range(0, segment.ReferenceCount).Select(segment.Reference)];

    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));
}
