using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Sony;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Sony;

public class SonyReaderTests
{
    private const int Lossy = 32767;

    [Fact]
    public void Words_of_a_picture_as_wide_as_the_DSC_R1s_are_big_endian_and_all_others_the_files()
    {
        byte[] row = new byte[2 * 3984];
        (row[0], row[1]) = (0x12, 0x34);

        using RawFrame early = Read(Picture(3984, 1, 14, 1, row));
        using RawFrame later = Read(Picture(4000, 1, 14, 1, [.. row, .. new byte[32]]));

        Assert.Equal((0x1234, 0x3412), (early.Row(0)[0], later.Row(0)[0]));
    }

    // Black is stated for 14 bits though the samples have 12.
    [Fact]
    public void Packed_samples_of_twelve_bits_lie_in_little_endian_units_of_three_bytes()
    {
        using RawFrame frame = Read(Picture(4, 1, 12, Lossy, Hex("214365 CBEDFA"), raw => raw.Short(0x7310, 512, 512, 512, 516)));

        Assert.Equal([0x321, 0x654, 0xDCB, 0xFAE], frame.Row(0).ToArray());
        Assert.Equal([128.0, 128, 128, 129], frame.Facts.Levels.Black);
        Assert.Equal([4095.0], frame.Facts.Levels.White);
    }

    // The first files give their levels by colour, the others by the place in the pattern.
    [Fact]
    public void Levels_and_gains_have_two_forms_each()
    {
        byte[] row = new byte[32];
        using RawFrame early = Read(
            Picture(
                32,
                1,
                8,
                Lossy,
                row,
                raw => raw.Bytes(33422, 1, [1, 0, 2, 1]).Short(0x7300, 514, 511, 512, 513).Short(0x7303, 256, 500, 385, 256)
            )
        );
        using RawFrame later = Read(
            Picture(32, 1, 8, Lossy, row, raw => raw.Short(0x7310, 509, 510, 511, 512).Short(0x7313, 2128, 1024, 1024, 1564))
        );

        Assert.Equal([511.0, 514, 512, 513], early.Facts.Levels.Black);
        Assert.Equal([500f, 256, 385, 0], early.Facts.Color.CamMul);
        Assert.Equal([509.0, 510, 511, 512], later.Facts.Levels.Black);
        Assert.Equal([2128f, 1024, 1564, 0], later.Facts.Color.CamMul);
    }

    // The rule for files that state no black level goes by the width.
    [Theory]
    [InlineData(3872, 0)]
    [InlineData(4000, 512)]
    [InlineData(4600, 0)]
    public void Without_a_statement_black_goes_by_the_width(int width, int black)
    {
        using RawFrame frame = Read(Picture(width, 1, 8, Lossy, new byte[width]));

        Assert.Equal([(double)black], frame.Facts.Levels.Black.Distinct());
        Assert.Equal([16383.0], frame.Facts.Levels.White);
        Assert.Equal([0f, 0, 0, 0], frame.Facts.Color.CamMul);
    }

    [Theory]
    [InlineData("SLT-A99V", 6048, 6018)]
    [InlineData("ILCE-7M3", 6048, 6024)]
    [InlineData("ILCE-7S", 2816, 2784)]
    [InlineData("NEX-5", 4928, 4920)]
    [InlineData("ILCE-7M3", 1024, 1024)]
    [InlineData("NEX-3", 4288, 4256)]
    [InlineData("DSC-RX100", 5504, 5472)]
    [InlineData("ILCE-7RM2", 8000, 7968)]
    [InlineData("ILCE-7RM4", 9600, 9568)]
    [InlineData("ILCE-7R", 7392, 7362)]
    public void The_lit_part_goes_by_the_width(string model, int width, int lit)
    {
        using RawFrame frame = Read(Picture(width, 1, 8, Lossy, new byte[width], model: model));

        Assert.Equal(new RectI(0, 0, lit, 1), frame.Facts.ActiveArea);
    }

    [Theory]
    [InlineData("DSLR-A350", 4600, 3064, 4600, 3060)]
    [InlineData("SLT-A65V", 5504, 3664, 5472, 3664)]
    [InlineData("DSC-RX100", 5504, 3672, 5496, 3672)]
    [InlineData("SLT-A55V", 4928, 3280, 4928, 3280)]
    public void The_lit_part_goes_by_the_height_too(string model, int width, int height, int litWidth, int litHeight) =>
        Assert.Equal(new RectI(0, 0, litWidth, litHeight), SonyArea.Read(model, width, height));

    [Fact]
    public void The_stated_crop_is_cut_to_the_lit_part()
    {
        using RawFrame frame = Read(Picture(64, 4, 8, Lossy, new byte[256], raw => raw.Long(0x74C7, 12, 1).Long(0x74C8, 100, 2)));

        Assert.Equal(new RectI(12, 1, 52, 2), frame.Facts.Crop);
    }

    [Theory]
    [InlineData("Lunar", "NEX-7", 6048, 6024)]
    [InlineData("HV", "SLT-A99V", 6048, 6018)]
    public void A_camera_that_Hasselblad_sold_is_Sonys_under_another_name(string name, string model, int width, int lit)
    {
        byte[] file = Picture(width, 1, 8, Lossy, new byte[width], model: name, make: "HASSELBLAD");
        using IByteSource source = Source(file);
        using RawFrame frame = new SonyReader().ReadFrame(source, Context());
        using RawFrame sonys = Read(Picture(width, 1, 8, Lossy, new byte[width], model: model));

        Assert.Equal(new RectI(0, 0, lit, 1), frame.Facts.ActiveArea);
        Assert.Equal(("Hasselblad", name), (frame.Facts.Color.Make, frame.Facts.Color.Model));
        Assert.NotEqual([1f, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], frame.Facts.Color.RgbCam);
        Assert.Equal(sonys.Facts.Color.RgbCam, frame.Facts.Color.RgbCam);
        Assert.Equal(sonys.Facts.Levels.Black, frame.Facts.Levels.Black);
        Assert.Equal(frame.Facts.Color.RgbCam, new SonyReader().ReadColor(source, Context()).RgbCam);
    }

    [Theory]
    [InlineData("DSC-F828", 14, 1, "four colours")]
    [InlineData("DSC-V3", 14, 1, "SRF")]
    [InlineData("ILCE-7M5", 14, 32766, "32766")]
    [InlineData("ILCE-7M5", 14, 8, "TIFF compression 8")]
    [InlineData("ILCE-7M5", 14, 1, "14 bits in 32 bytes")]
    [InlineData("ILCE-7M5", 14, Lossy, "14 bits")]
    [InlineData("ILCE-7M5", 14, 7, "tiles")]
    public void A_form_that_is_not_read_is_refused_by_name(string model, int bits, int compression, string named) =>
        AssertRefused(Picture(40, 4, bits, compression, new byte[32], model: model), named);

    [Fact]
    public void The_lossless_sizes_of_luma_and_chroma_are_refused_by_name()
    {
        AssertRefused(Picture(40, 4, 14, 7, new byte[32], raw => raw.Remove(262).Short(262, 6)), "YCbCr");
        AssertRefused(Picture(40, 4, 14, 7, new byte[32], raw => raw.Remove(277).Short(277, 3)), "YCbCr");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_picture_with_a_tile_missing_fails_with_a_format_exception(int tiles)
    {
        byte[][] data = [.. Enumerable.Repeat(new byte[100], tiles)];

        Assert.Throws<MalformedFileException>(() => Read(Tiles(40, 40, data)));
    }

    // Each tile is inside the file, but a decode would read the same bytes four times.
    [Fact]
    public void Tiles_that_share_their_bytes_fail_with_a_format_exception()
    {
        byte[] file = Tiles(32, 32, [new byte[1000], new byte[1000], new byte[1000], new byte[1000]]);
        int offsets = file.AsSpan().LastIndexOf(Hex("E8030000 E8030000 E8030000 E8030000")) - 16;
        int place = BitConverter.ToInt32(file, offsets);
        Assert.Equal(place + 1000, BitConverter.ToInt32(file, offsets + 4));
        for (int tile = 1; tile < 4; tile++)
            file.AsSpan(offsets, 4).CopyTo(file.AsSpan(offsets + 4 * tile));
        for (int tile = 0; tile < 4; tile++)
            BitConverter.TryWriteBytes(file.AsSpan(offsets + 16 + 4 * tile), 2000);

        Assert.Contains("more than the file", Assert.Throws<MalformedFileException>(() => Read(file)).Message);
    }

    [Theory]
    [InlineData(1, 14, 8192)]
    [InlineData(Lossy, 8, 4096)]
    [InlineData(Lossy, 12, 1000)]
    [InlineData(7, 14, 1000)]
    public void More_samples_than_a_decode_may_read_are_refused_before_the_frame_is_rented(int compression, int bits, int bytes)
    {
        const int Side = 64;
        byte[] file =
            compression == 7
                ? Tiles(Side, Side, [.. Enumerable.Range(0, 16).Select(_ => new byte[bytes])])
                : Picture(Side, Side, bits, compression, new byte[bytes]);
        using IByteSource source = Source(file);
        RawDecodeContext context = Context(limits: DecodeLimits.Default with { MaxInputBytes = 999 });
        long requested = 0;
        AllocationHook.Requested = size => requested += size;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => new SonyReader().ReadFrame(source, context));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, Side * Side * 2 - 1);

        // The first compression stores eight rows more than the file states.
        SizeI size = new SonyReader().ReadSize(source, context);
        Assert.Equal(new SizeI(Side, bits == 12 ? Side + 8 : Side), size);
    }

    // Fujifilm's two tags for the size count in any file.
    [Theory]
    [InlineData(256, 61441, 1)]
    [InlineData(257, 61442, 1)]
    [InlineData(256, 61441, Lossy)]
    [InlineData(257, 61442, Lossy)]
    [InlineData(256, 61441, 7)]
    [InlineData(257, 61442, 7)]
    public void A_picture_without_a_width_or_a_height_fails_with_a_format_exception(int missing, int instead, int compression)
    {
        byte[] file = Picture(
            32,
            32,
            14,
            compression,
            new byte[1024],
            raw => raw.Remove((ushort)missing).Long((ushort)instead, 32)
        );
        using IByteSource source = Source(file);

        Assert.Throws<MalformedFileException>(() => new SonyReader().ReadFrame(source, Context()));
        Assert.Throws<MalformedFileException>(() => new SonyReader().ReadSize(source, Context()));
    }

    // A baseline frame of one component where a lossless one of four belongs.
    [Fact]
    public void A_tile_of_another_kind_of_JPEG_is_refused()
    {
        byte[] jpeg = [.. Hex("FFD8 FFC0000B0800100010010111 00"), .. new byte[400]];

        AssertRefused(Tiles(32, 32, [jpeg, jpeg, jpeg, jpeg]), "not lossless");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(Lossy)]
    public void A_picture_of_60000_by_60000_is_refused_before_it_is_rented(int compression)
    {
        using IByteSource source = Source(Picture(60_000, 60_000, 14, compression, new byte[100]));
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => new SonyReader().ReadFrame(source, Context()));
            Assert.Throws<ImageLimitExceededException>(() => new SonyReader().ReadSize(source, Context()));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, 100_000);
    }

    // No directory describes the A100's picture; without Minolta's block its size is unknown.
    [Fact]
    public void A_DSLR_A100_without_its_block_fails_with_a_format_exception() =>
        Assert.Throws<MalformedFileException>(() => Read(Picture(3872, 1, 8, Lossy, new byte[3872], model: "DSLR-A100")));

    [Fact]
    public void A_file_without_a_raw_picture_is_refused()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.NewDirectory()).Ascii(271, "SONY").Ascii(272, "ILCE-7");

        AssertRefused(tiff.Build(), "no raw picture");
    }

    private static byte[] Tiles(int width, int height, byte[][] tiles) =>
        Picture(width, height, 14, 7, [], raw => raw.Short(322, 16).Short(323, 16).Segments(tiles, tiles: true));

    private static byte[] Picture(
        int width,
        int height,
        int bits,
        int compression,
        byte[] strip,
        Action<TiffTestDirectory>? change = null,
        string model = "ILCE-7",
        string make = "SONY"
    )
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory raw = tiff.NewDirectory()
            .Long(256, (uint)width)
            .Long(257, (uint)height)
            .Short(258, bits)
            .Short(259, compression)
            .Short(262, 32803)
            .Short(277, 1)
            .Strip(strip);
        change?.Invoke(raw);
        tiff.Add(tiff.NewDirectory()).Ascii(271, make).Ascii(272, model).Pointer(330, raw);
        return tiff.Build();
    }

    private static void AssertRefused(byte[] file, string named)
    {
        using IByteSource source = Source(file);
        var failure = Assert.Throws<UnsupportedFormatException>(() => new SonyReader().ReadFrame(source, Context()));
        Assert.Contains(named, failure.Message);
    }

    private static RawFrame Read(byte[] file)
    {
        using IByteSource source = Source(file);
        return new SonyReader().ReadFrame(source, Context());
    }
}
