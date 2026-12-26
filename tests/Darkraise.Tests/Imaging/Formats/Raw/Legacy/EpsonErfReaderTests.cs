using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Legacy;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Legacy;

public class EpsonErfReaderTests
{
    private const int PackedInTens = 32769;

    [Fact]
    public void A_file_without_a_maker_note_has_neither_gains_nor_black()
    {
        using RawFrame frame = Read(PackedInTens);

        Assert.Equal([0, 0, 0, 0], frame.Facts.Color.CamMul);
        Assert.Equal([0], frame.Facts.Levels.Black);
        Assert.Equal(frame.Facts.ActiveArea, frame.Facts.Crop);
    }

    [Fact]
    public void Another_compression_is_refused_by_name()
    {
        var refusal = Assert.Throws<UnsupportedFormatException>(() => Read(32770));

        Assert.Contains("32770", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(14)]
    [InlineData(16)]
    public void Another_depth_is_refused_by_name(int bits)
    {
        var refusal = Assert.Throws<UnsupportedFormatException>(() => Read(PackedInTens, bits));

        Assert.Contains($"{bits} bits", refusal.Message, StringComparison.Ordinal);
    }

    private static RawFrame Read(int compression, int bits = 12)
    {
        const int Side = 20;
        var tiff = new TiffTestFile(little: false);
        tiff.Add(tiff.NewDirectory())
            .Long(256, Side)
            .Long(257, Side)
            .Short(258, bits)
            .Short(259, compression)
            .Ascii(271, "SEIKO EPSON CORP.")
            .Ascii(272, "R-D1")
            .Strip(new byte[Side * 3 / 2 * 16 / 15 * Side]);
        using IByteSource source = ByteSource.FromMemory(tiff.Build());
        return new EpsonErfReader().ReadFrame(source, Context());
    }
}
