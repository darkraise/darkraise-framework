using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Panasonic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;
using static Darkraise.Tests.Imaging.Formats.Raw.CompactMakers;

namespace Darkraise.Tests.Imaging.Formats.Raw.Panasonic;

public class PanasonicRw2ReaderTests
{
    // The areas are dcraw's; the FZ8's and the two of newer sizes are LibRaw's facts of whole files too.
    [Theory]
    [InlineData(3130, 2319, 7, 15, 2311, 3087, 4, 0, 3096, 2319)]
    [InlineData(3170, 2367, 0, 0, 2368, 3140, 18, 13, 3098, 2346)]
    [InlineData(3724, 2450, 0, 0, 2450, 3724, 0, 0, 3724, 2448)]
    [InlineData(4060, 2264, 4, 8, 2252, 4008, 0, 0, 4016, 2264)]
    [InlineData(6072, 4016, 8, 12, 4008, 6012, 0, 0, 6024, 4016)]
    [InlineData(5792, 4352, 8, 8, 4344, 5784, 0, 0, 5792, 4352)]
    [InlineData(3000, 2000, 0, 0, 0, 0, 0, 0, 3000, 2000)]
    public void The_lit_part_follows_from_the_crop(
        int width,
        int height,
        int cropTop,
        int cropLeft,
        int cropBottom,
        int cropRight,
        int left,
        int top,
        int across,
        int down
    )
    {
        VendorTiff tiff = Open(
            width,
            height,
            page => page.Short(4, cropTop).Short(5, cropLeft).Short(6, cropBottom).Short(7, cropRight)
        );

        (RectI area, _) = PanasonicSensor.Find(tiff, tiff.Directories[0], width, height);

        Assert.Equal(new RectI(left, top, across, down), area);
    }

    // dcraw's table `pana`: the left and top margins, and what a lit part of 3,000 columns and of 12 rows more than the crop
    // gains.
    [Theory]
    [InlineData(3130, 1743, 4, 0, -6, 0)]
    [InlineData(3130, 2055, 4, 0, -6, 0)]
    [InlineData(3130, 2319, 4, 0, -6, 0)]
    [InlineData(3170, 2103, 18, 0, -42, 20)]
    [InlineData(3170, 2367, 18, 13, -42, -21)]
    [InlineData(3177, 2367, 0, 0, -1, 0)]
    [InlineData(3304, 2458, 0, 0, -1, 0)]
    [InlineData(3330, 2463, 9, 0, -5, 0)]
    [InlineData(3330, 2479, 9, 0, -17, 4)]
    [InlineData(3370, 1899, 15, 0, -44, 20)]
    [InlineData(3370, 2235, 15, 0, -44, 20)]
    [InlineData(3370, 2511, 15, 10, -44, -21)]
    [InlineData(3690, 2751, 3, 0, -8, -3)]
    [InlineData(3710, 2751, 0, 0, -3, 0)]
    [InlineData(3724, 2450, 0, 0, 0, -2)]
    [InlineData(3770, 2487, 17, 0, -44, 19)]
    [InlineData(3770, 2799, 17, 15, -44, -19)]
    [InlineData(3880, 2170, 6, 0, -6, 0)]
    [InlineData(4060, 3018, 0, 0, 0, -2)]
    [InlineData(4290, 2391, 3, 0, -8, -1)]
    [InlineData(4330, 2439, 17, 15, -44, -19)]
    [InlineData(4508, 2962, 0, 0, -3, -4)]
    [InlineData(4508, 3330, 0, 0, -3, -6)]
    public void Each_sensor_has_its_margins(int width, int height, int left, int top, int columns, int rows)
    {
        VendorTiff tiff = Open(width, height, page => page.Short(4, 0).Short(5, 0).Short(6, height - 100).Short(7, 3000));

        (RectI area, _) = PanasonicSensor.Find(tiff, tiff.Directories[0], width, height);

        Assert.Equal(new RectI(left, top, 3000 + columns, height - 88 + rows), area);
    }

    [Theory]
    [InlineData(1, 0, 0, "0,1,1,2")]
    [InlineData(2, 0, 0, "1,0,2,1")]
    [InlineData(3, 0, 0, "1,2,0,1")]
    [InlineData(4, 0, 0, "2,1,1,0")]
    [InlineData(1, 17, 0, "1,0,2,1")]
    [InlineData(1, 0, 13, "1,2,0,1")]
    [InlineData(1, 17, 15, "2,1,1,0")]
    [InlineData(0, 0, 0, "0,1,1,2")]
    [InlineData(9, 0, 0, "0,1,1,2")]
    public void The_mosaic_starts_at_the_lit_part_s_corner(int pattern, int left, int top, string colors) =>
        Assert.Equal(colors, string.Join(',', PanasonicSensor.Mosaic(pattern, new RectI(left, top, 100, 100)).Colors));

    // What LibRaw reports for a DC-GH5S, DC-S5, DC-S5M2 and DC-GH6 without a row for any of them, and for a format 4.
    [Theory]
    [InlineData(4, 12, 4095, 127, 142, 4095)]
    [InlineData(5, 14, 16383, 511, 511, 16383)]
    [InlineData(6, 14, 16383, 510, 510, 16319)]
    [InlineData(8, 14, 16383, 512, 512, 16319)]
    [InlineData(8, 16, 65535, 2048, 2048, 65535)]
    public void The_levels_follow_from_the_format(
        int format,
        int bits,
        int limit,
        int black,
        int expectedBlack,
        int expectedWhite
    )
    {
        VendorTiff tiff = Open(
            2800,
            2000,
            page =>
                page.Short(9, 1)
                    .Short(10, bits)
                    .Short(14, limit)
                    .Short(15, limit)
                    .Short(16, limit)
                    .Short(28, black)
                    .Short(29, black)
                    .Short(30, black)
                    .Short(45, format)
        );

        RawLevels levels = PanasonicRw2Reader.Read(tiff).Facts.Levels;

        Assert.All(levels.Black, level => Assert.Equal(expectedBlack, level));
        Assert.Equal([expectedWhite], levels.White);
    }

    // A shape chosen in the camera; the numbers are a DC-GH6's of 1:1.
    [Fact]
    public void The_crop_is_that_of_the_chosen_shape()
    {
        VendorTiff tiff = Open(
            5792,
            4352,
            page =>
                page.Short(4, 8)
                    .Short(5, 8)
                    .Short(6, 4344)
                    .Short(7, 5784)
                    .Short(47, 8)
                    .Short(48, 728)
                    .Short(49, 4344)
                    .Short(50, 5064)
        );

        Assert.Equal(new RectI(728, 8, 4336, 4336), PanasonicRw2Reader.Read(tiff).Facts.Crop);
    }

    [Theory]
    [InlineData("gains", 496, 263, 446)]
    [InlineData("ratios", 480, 256, 384)]
    [InlineData("table", 475, 256, 433)]
    public void The_gains_are_read_from_three_generations_of_tags(string tags, float red, float green, float blue)
    {
        byte[] table = new byte[58];
        Hex("DB01 0001 B101").CopyTo(table, 12);
        VendorTiff tiff = Open(
            2800,
            2000,
            page =>
                _ = tags switch
                {
                    "gains" => page.Short(36, 496).Short(37, 263).Short(38, 446).Bytes(39, 7, table),
                    "ratios" => page.Short(17, 480).Short(18, 384).Bytes(39, 7, table),
                    _ => page.Bytes(39, 7, table),
                }
        );

        Assert.Equal([red, green, blue, 0], PanasonicRw2Reader.Read(tiff).Facts.Color.CamMul);
    }

    [Fact]
    public void An_unknown_format_is_refused_by_name()
    {
        byte[] file = Bytes("panasonic-dmc-gf1");
        Patch(file, 45, 9);
        using IByteSource source = Source(file);

        var refused = Assert.Throws<UnsupportedFormatException>(() => ReaderOf(source).ReadFrame(source, Context()));

        Assert.Contains("format 9", refused.Message, StringComparison.Ordinal);
    }

    // Older files have no tag of their packets: the length of the file tells them, which ends after the last one, and their
    // blocks are not turned.
    [Fact]
    public void A_file_of_old_packets_is_told_by_its_length()
    {
        const int Turn = 0x2008;
        const int Block = 0x4000;
        const int Rows = 35;
        VendorCase item = Case("panasonic-dmc-gf1");
        using IByteSource cut = item.Open();
        using RawFrame expected = ReaderOf(cut).ReadFrame(cut, Context());
        byte[] turned = Bytes("panasonic-dmc-gf1")[357888..(357888 + 10 * Block)];
        byte[] blocks = new byte[turned.Length];
        for (int i = 0; i < blocks.Length; i++)
            blocks[i / Block * Block + (i + Turn) % Block] = turned[i];
        var tiff = new TiffTestFile();
        tiff.Add(
            tiff.NewDirectory()
                .Short(2, 4060)
                .Short(3, Rows)
                .Short(9, 3)
                .Short(45, 3)
                .Ascii(271, "Panasonic")
                .Strip(blocks[..(Rows * 4640)])
        );
        byte[] file = tiff.Build();
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 0x55);
        using IByteSource source = Source(file);

        using RawFrame frame = new PanasonicRw2Reader().ReadFrame(source, Context());

        Assert.Equal(Rows, frame.Height);
        for (int y = 0; y < expected.Height; y++)
            Assert.Equal(expected.Row(y).ToArray(), frame.Row(y).ToArray());
    }

    [Theory]
    [InlineData("panasonic-dmc-lx7")]
    [InlineData("panasonic-dmc-gf1")]
    public void Packets_past_the_input_limit_are_refused(string id)
    {
        using IByteSource source = Case(id).Open();
        RawDecodeContext context = Context(limits: DecodeLimits.Default with { MaxInputBytes = 50_000 });

        long requested = Requested(() =>
            Assert.Throws<ImageLimitExceededException>(() => ReaderOf(source).ReadFrame(source, context))
        );

        Assert.InRange(requested, 0, 100_000);
    }

    [Fact]
    public void Words_hold_their_samples_in_the_high_bits()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.NewDirectory().Short(2, 2).Short(3, 2).Ascii(271, "Panasonic").Strip(Hex("1023 F0FF 0000 3012")));
        byte[] file = tiff.Build();
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 0x55);
        using IByteSource source = Source(file);

        using RawFrame frame = new PanasonicRw2Reader().ReadFrame(source, Context());

        Assert.Equal([0x231, 0xFFF], frame.Row(0).ToArray());
        Assert.Equal([0, 0x123], frame.Row(1).ToArray());
    }

    [Fact]
    public void The_jpeg_of_tag_46_is_a_preview()
    {
        byte[] jpeg = Hex("FFD8 FFC0 000B 08 0078 00A0 01 011100 FFD9");
        var tiff = new TiffTestFile();
        tiff.Add(tiff.NewDirectory().Short(2, 28).Short(3, 20).Short(274, 6).Bytes(46, 7, jpeg).Ascii(271, "Panasonic"));
        byte[] file = tiff.Build();
        using IByteSource source = Source(file);

        RawPreview preview = Assert.Single(new PanasonicRw2Reader().ReadPreviews(source, Context()));

        Assert.Equal(
            (RawPreviewKind.Jpeg, jpeg.Length, 160, 120, 6),
            (preview.Kind, preview.Length, preview.Width, preview.Height, preview.Orientation)
        );
        Assert.Equal(jpeg, file[(int)preview.Offset..(int)(preview.Offset + preview.Length)]);
    }

    private static VendorTiff Open(int width, int height, Action<TiffTestDirectory> fill)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory page = tiff.NewDirectory().Short(2, width).Short(3, height);
        fill(page);
        tiff.Add(page);
        byte[] file = tiff.Build();
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 0x55);
        return VendorTiff.Open(Source(file), 0, Context());
    }
}
