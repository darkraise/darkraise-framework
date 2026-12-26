using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Pentax;
using Darkraise.Imaging.Formats.Raw.Samsung;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;
using static Darkraise.Tests.Imaging.Formats.Raw.CompactMakers;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Pentax;

public class PentaxPefReaderTests
{
    // The first of the four note entries with numbers: the crop of the camera counts from the frame's corner.
    [Fact]
    public void The_crop_counts_from_the_active_area()
    {
        using IByteSource source = Case("pentax-ist-d").Open();

        using RawFrame frame = ReaderOf(source).ReadFrame(source, Context());

        Assert.Equal(new RectI(19, 11, 3008, 13), frame.Facts.Crop);
        Assert.Equal([128, 128, 127, 128], frame.Facts.Levels.Black);
    }

    // A K-3 III Monochrome says so by its photometric interpretation.
    [Fact]
    public void A_monochrome_sensor_has_no_mosaic()
    {
        const int LinearRaw = 34892;
        byte[] file = Bytes("pentax-k10d");
        Patch(file, 262, LinearRaw, 259, 273);
        using IByteSource source = Source(file);

        using RawFrame frame = ReaderOf(source).ReadFrame(source, Context());

        Case("pentax-k10d").AssertSamples(frame);
        Assert.Null(frame.Facts.Mosaic);
        Assert.Equal(1, frame.Channels);
        // The balance the file states and the daylight gains of the camera's row would tint a grey picture.
        RawCameraColor color = frame.Facts.Color;
        Assert.Equal([0, 0, 0, 0], color.CamMul);
        Assert.Equal([1, 1, 1, 0], color.PreMul);
        Assert.Equal([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], color.RgbCam);
    }

    // The GX10 is a K10D, whose files are PEF with Samsung's name in them.
    [Fact]
    public void A_samsung_twin_is_read_as_its_pentax()
    {
        byte[] file = Bytes("pentax-k10d");
        Replace(file, "PENTAX Corporation "u8, "SAMSUNG TECHWIN\0\0\0\0"u8);
        Replace(file, "PENTAX K10D"u8, "GX10\0\0\0\0\0\0\0"u8);
        using IByteSource source = Source(file);
        IRawFormatReader reader = ReaderOf(source);
        Assert.IsType<SamsungSrwReader>(reader);

        using RawFrame frame = reader.ReadFrame(source, Context());

        Case("pentax-k10d").AssertSamples(frame);
        Assert.Equal(("Samsung", "GX10"), (frame.Facts.Color.Make, frame.Facts.Color.Model));
        Assert.Equal([13760, 8192, 9440, 0], frame.Facts.Color.CamMul);
        Assert.Equal(frame.Facts.Color.CamMul, reader.ReadColor(source, Context()).CamMul);
    }

    // The *ist DS calls its packed samples PackBits; words are told by their length.
    [Theory]
    [InlineData(1, "123456 789ABC DEF012 345678")]
    [InlineData(32773, "123456 789ABC DEF012 345678")]
    [InlineData(1, "0123 0456 0789 0ABC 0DEF 0012 0345 0678")]
    public void Uncompressed_samples_are_packed_or_words(int compression, string strip)
    {
        var tiff = new TiffTestFile(little: false);
        tiff.Add(
            tiff.NewDirectory()
                .Long(256, 4)
                .Long(257, 2)
                .Short(258, 12)
                .Short(259, compression)
                .Short(262, 32803)
                .Ascii(271, "PENTAX Corporation")
                .Ascii(272, "PENTAX K110D")
                .Strip(Hex(strip))
        );
        using IByteSource source = Source(tiff.Build());

        using RawFrame frame = new PentaxPefReader().ReadFrame(source, Context());

        Assert.Equal([0x123, 0x456, 0x789, 0xABC], frame.Row(0).ToArray());
        Assert.Equal([0xDEF, 0x012, 0x345, 0x678], frame.Row(1).ToArray());
    }

    [Fact]
    public void Another_compression_is_refused_by_name()
    {
        byte[] file = Bytes("pentax-k10d");
        Patch(file, 259, 34713, 273);
        using IByteSource source = Source(file);

        var refused = Assert.Throws<UnsupportedFormatException>(() => ReaderOf(source).ReadFrame(source, Context()));

        Assert.Contains("34713", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_previews_are_those_of_the_directories()
    {
        byte[] file = Bytes("pentax-k10d");

        // The cut leaves the picture out; its place and the start of any JPEG do.
        byte[] jpeg = Hex("FFD8 FFC0 000B 08 0078 00A0 01 011100 FFD9");
        jpeg.CopyTo(file, 78752);
        using IByteSource source = Source(file);

        RawPreview preview = Assert.Single(ReaderOf(source).ReadPreviews(source, Context()));

        Assert.Equal((78752, 6717, 160, 120), (preview.Offset, preview.Length, preview.Width, preview.Height));
    }

    private static void Replace(byte[] file, ReadOnlySpan<byte> from, ReadOnlySpan<byte> to)
    {
        int at = file.AsSpan(0, 1024).IndexOf(from);
        Assert.True(at > 0, string.Create(CultureInfo.InvariantCulture, $"{from.Length} bytes not found"));
        to.CopyTo(file.AsSpan(at));
    }
}
