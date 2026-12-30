using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// Identify against the libtiff corpus, both sets (D2, D3, D15): every decode row gives its reference's size, its manifest format
// and its page count, and the stored bit depth and orientation; every refusal of page 0's tags is an
// UnsupportedFormatException that names what the reference tool names, and a file refused only when its data is read
// identifies.
public sealed class TiffIdentifyTests
{
    public static TheoryData<string, string> DecodeRows() => TiffCorpus.Rows(c => c.Outcome == "decode");

    public static TheoryData<string, string> RefuseRows() => TiffCorpus.Rows(c => c.Outcome == "refuse");

    [Theory]
    [MemberData(nameof(DecodeRows))]
    public void A_decode_row_identifies_as_its_reference(string set, string id)
    {
        ConformanceCase row = TiffCorpus.Case(set, id);
        byte[] file = TiffCorpus.Input(set, row);
        ImageInfo info = Identify(file);

        Assert.Equal(ReferenceSize(set, row), (info.Width, info.Height));
        Assert.True(ConformancePixelFormats.TryParse(row.PixelFormat!, out PixelFormat format), row.PixelFormat);
        Assert.Equal(ConformancePixelFormats.Name(format), ConformancePixelFormats.Name(info.PixelFormat));
        Assert.Equal(row.Frames?.Count ?? 1, info.FrameCount);
        Assert.Equal(StoredDepthAndOrientation(file), (info.BitsPerSample, info.Orientation));
        Assert.Equal("tiff", info.FormatId);
        Assert.Empty(info.Warnings);
    }

    [Theory]
    [MemberData(nameof(RefuseRows))]
    public void A_refuse_row_is_refused_by_identify_unless_only_its_data_is_wrong(string set, string id)
    {
        ConformanceCase row = TiffCorpus.Case(set, id);
        byte[] file = TiffCorpus.Input(set, row);
        if (TiffCorpus.RefusedAtDecode(row))
        {
            ImageInfo info = Identify(file);
            Assert.True(info.Width > 0 && info.Height > 0);
            return;
        }

        var refused = Assert.Throws<UnsupportedFormatException>(() => Identify(file));
        string reference = row.ReferenceMessage!;
        const string Page0 = "page 0: ";
        // libtiff's own refusal of a directory quotes the tag it refuses.
        string expected = reference.StartsWith(Page0, StringComparison.Ordinal)
            ? reference[Page0.Length..]
            : reference.Split('"')[1];
        Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pages_are_the_main_chain_and_sub_ifds_are_not_pages()
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory first = tiff.Add(tiff.Page(4, 3));
        first.Pointer(330, tiff.Page(2, 2));
        tiff.Add(tiff.Page(5, 6, bitsPerSample: 16));
        tiff.Add(tiff.Page(7, 1, samples: 3, photometric: 2));

        ImageInfo info = Identify(tiff.Build());

        Assert.Equal(3, info.FrameCount);
        Assert.Equal((4, 3), (info.Width, info.Height));
        Assert.Equal(PixelFormat.Gray8, info.PixelFormat);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Both_byte_orders_of_classic_and_big_tiff_identify_and_decode(bool little, bool bigTiff)
    {
        var tiff = new TiffTestFile(little, bigTiff);
        tiff.Add(tiff.Page(300, 200, bitsPerSample: 16, samples: 3, photometric: 2)).Short(274, 6);
        tiff.Add(tiff.Page(3, 2)).Strip([1, 2, 3, 4, 5, 6]);
        byte[] file = tiff.Build();

        ImageInfo info = Identify(file);

        Assert.Equal((300, 200, 16, 2, 6), (info.Width, info.Height, info.BitsPerSample, info.FrameCount, info.Orientation));
        Assert.Equal(PixelFormat.Rgb16, info.PixelFormat);

        using IByteSource source = ByteSource.FromMemory(file);
        var second = new MemoryPixelSink();
        new TiffCodec().Decode(source, new DecodeRequest { Frame = 1 }, second, CancellationToken.None);
        Assert.Equal([1, 2, 3, 4, 5, 6], second.Pixels);
    }

    [Fact]
    public void A_damaged_second_directory_ends_the_chain_after_the_first_page()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 4)).NextOverride = 1_000_000;

        Assert.Equal(1, Identify(tiff.Build()).FrameCount);
    }

    [Fact]
    public void A_second_directory_with_more_than_4096_entries_ends_the_chain()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 4));
        TiffTestDirectory second = tiff.Add(tiff.Page(4, 4));
        second.CountOverride = 4097;
        byte[] file = tiff.Build();
        Array.Resize(ref file, file.Length + (4097 * 12));

        Assert.Equal(1, Identify(file).FrameCount);
    }

    [Fact]
    public void An_empty_later_directory_ends_the_chain_and_an_empty_first_one_fails_the_file()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 4));
        tiff.Add(tiff.NewDirectory());
        tiff.Add(tiff.Page(4, 4));
        Assert.Equal(1, Identify(tiff.Build()).FrameCount);

        var empty = new TiffTestFile();
        empty.Add(empty.NewDirectory());
        Assert.Throws<MalformedFileException>(() => Identify(empty.Build()));
    }

    [Fact]
    public void A_loop_ends_the_chain_where_it_closes()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 4));
        TiffTestDirectory second = tiff.Add(tiff.Page(4, 4));
        tiff.Build();
        second.NextOverride = (ulong)tiff.Chain[0].Offset;

        Assert.Equal(2, Identify(tiff.Build()).FrameCount);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(4UL)]
    [InlineData(1_000_000UL)]
    public void A_first_directory_that_cannot_be_read_fails_the_file(ulong first)
    {
        var tiff = new TiffTestFile { FirstOverride = first };
        tiff.Add(tiff.Page(4, 4));

        Assert.Throws<MalformedFileException>(() => Identify(tiff.Build()));
    }

    [Fact]
    public void A_refused_later_page_still_counts_as_a_page()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 4));
        tiff.Add(tiff.Page(4, 4)).Remove(259).Short(259, 34676);

        Assert.Equal(2, Identify(tiff.Build()).FrameCount);
    }

    [Theory]
    [InlineData(8, 3, "Rgb8")]
    [InlineData(8, 1, "Gray8")]
    [InlineData(4, 1, null)]
    public void A_palette_page_without_a_colour_map_reads_as_libtiff_reads_it(int bits, int samples, string? format)
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 4, bits, samples, photometric: 3));
        byte[] file = tiff.Build();
        if (format is null)
        {
            Assert.Throws<MalformedFileException>(() => Identify(file));
            return;
        }

        Assert.Equal(format, ConformancePixelFormats.Name(Identify(file).PixelFormat));
    }

    [Fact]
    public void Missing_strip_byte_counts_are_refused_for_more_than_one_strip()
    {
        var one = new TiffTestFile();
        one.Add(one.Page(4, 4)).Remove(279);
        Assert.Equal(4, Identify(one.Build()).Width);

        var two = new TiffTestFile();
        two.Add(two.Page(4, 4)).Remove(279).Remove(278).Long(278, 2);
        Assert.Throws<MalformedFileException>(() => Identify(two.Build()));
    }

    [Theory]
    [InlineData(273)]
    [InlineData(262)]
    public void A_page_without_its_strip_offsets_or_photometric_is_malformed(ushort tag)
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 4)).Remove(tag);

        Assert.Throws<MalformedFileException>(() => Identify(tiff.Build()));
    }

    [Fact]
    public void The_codec_sniffs_every_tiff_header()
    {
        var codec = new TiffCodec();
        Assert.True(codec.Sniff("II*\0"u8));
        Assert.True(codec.Sniff("MM\0*"u8));
        Assert.True(codec.Sniff("II+\0"u8));
        Assert.True(codec.Sniff("MM\0+"u8));
        Assert.False(codec.Sniff("II*"u8));
        Assert.False(codec.Sniff("IM*\0"u8));
    }

    internal static ImageInfo Identify(byte[] file, DecodeLimits? limits = null, CancellationToken cancellationToken = default)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new TiffCodec().Identify(source, limits ?? DecodeLimits.Default, cancellationToken);
    }

    private static (int Width, int Height) ReferenceSize(string set, ConformanceCase row)
    {
        if (row is { Width: { } width, Height: { } height })
            return (width, height);
        if (row.FrameSizes is { Count: > 0 } sizes)
            return (sizes[0].Width, sizes[0].Height);
        Darkraise.Imaging.Testing.PixelBuffer reference = PamFile.Read(TiffCorpus.PathOf(set, row.Reference!));
        return (reference.Width, reference.Height);
    }

    // The first page's stored BitsPerSample (its first value, 1 by default) and Orientation (1 unless 1 to 8).
    private static (int Bits, int Orientation) StoredDepthAndOrientation(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        var limits = new ContainerLimits(64, 10_000, long.MaxValue, long.MaxValue, 4096);
        TiffReader reader = TiffReader.Open(source, 0, limits, TiffHeaderRules.Tiff);
        TiffIfd first = reader.ReadIfd(reader.FirstIfdOffset);
        int bits = first.Find(258) is { } bps ? (int)reader.ReadInt64s(bps)[0] : 1;
        int orientation = first.Find(274) is { } o ? (int)reader.ReadInt64s(o)[0] : 1;
        return (bits, orientation is >= 1 and <= 8 ? orientation : 1);
    }
}
