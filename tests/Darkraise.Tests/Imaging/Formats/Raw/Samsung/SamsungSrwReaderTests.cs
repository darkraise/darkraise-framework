using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Samsung;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Samsung;

// How the uncompressed samples lie in a strip, by the load flags of dcraw's apply_tiff and identify. The files are big-endian.
public class SamsungSrwReaderTests
{
    // A byte follows every ten samples of 12 bits.
    [Fact]
    public void Compression_32769_has_a_byte_after_ten_samples()
    {
        using RawFrame frame = Read(
            "NX5",
            10,
            2,
            12,
            32769,
            Hex("001002003004005006007008009010FF 123456789ABCDEF012345678900A00")
        );

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 16], frame.Row(0).ToArray());
        Assert.Equal([0x123, 0x456, 0x789, 0xABC, 0xDEF, 0x012, 0x345, 0x678, 0x900, 0xA00], frame.Row(1).ToArray());
    }

    // As many bytes as words have: the EX2F's, little-endian and one bit too high.
    [Fact]
    public void Compression_32769_of_two_bytes_a_sample_is_words()
    {
        using RawFrame frame = Read("NX5", 4, 1, 12, 32769, Hex("9F00 D100 BE00 AC1F"));

        Assert.Equal([79, 104, 95, 0xFD6], frame.Row(0).ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32770)]
    [InlineData(32773)]
    public void Twelve_bits_are_packed(int compression)
    {
        using RawFrame frame = Read("NX5", 4, 2, 12, compression, Hex("123456 789ABC DEF012 345678"));

        Assert.Equal([0x123, 0x456, 0x789, 0xABC], frame.Row(0).ToArray());
        Assert.Equal([0xDEF, 0x012, 0x345, 0x678], frame.Row(1).ToArray());
    }

    // The NX200, NX20 and NX1000: units of three bytes from the last one on, and two columns swapped.
    [Fact]
    public void A_sensor_of_5632_columns_has_pairs_of_12_bits()
    {
        const int Width = 5632;
        const int RowBytes = Width / 2 * 3;
        byte[] strip = new byte[RowBytes * 4];
        Hex("236145 896745").CopyTo(strip, 0);
        Hex("BCFADE").CopyTo(strip, RowBytes * 2 - 3);

        using RawFrame frame = Read("NX200", Width, 4, 12, 32770, strip);

        Assert.Equal([0x123, 0x456, 0x789, 0x456, 0, 0], frame.Row(0)[..6].ToArray());
        Assert.Equal([0, 0, 0xABC, 0xDEF], frame.Row(1)[^4..].ToArray());
    }

    [Fact]
    public void Fourteen_bits_are_packed_when_the_strip_is_as_long_as_that()
    {
        using RawFrame frame = Read("NX5", 4, 1, 14, 0, Hex("48D0567AAF3FFF"));

        Assert.Equal([0x1234, 0x0567, 0x2ABC, 0x3FFF], frame.Row(0).ToArray());
    }

    // Else they are words of the file's byte order, but for the two compacts and the sensors of 5,632 columns.
    [Theory]
    [InlineData("NX5", 16, 0x1234)]
    [InlineData("EX1", 16, 0x3412)]
    [InlineData("WB2000", 16, 0x3412)]
    [InlineData("NX200", 5632, 0x3412)]
    public void Fourteen_bits_of_two_bytes_are_words(string model, int width, int first)
    {
        byte[] strip = new byte[width * 2 * 24];
        Hex("1234").CopyTo(strip, 0);

        using RawFrame frame = Read(model, width, 24, 14, 0, strip);

        Assert.Equal([(ushort)first, 0], frame.Row(0)[..2].ToArray());
    }

    // Ten samples of 14 bits end inside a byte.
    [Fact]
    public void Packed_samples_of_14_bits_in_groups_are_refused()
    {
        var refused = Assert.Throws<UnsupportedFormatException>(() => Read("NX5", 100, 100, 14, 32769, new byte[17_500]));

        Assert.Contains("14 bits", refused.Message, StringComparison.Ordinal);
    }

    private static RawFrame Read(string model, int width, int height, int bits, int compression, byte[] strip)
    {
        var tiff = new TiffTestFile(little: false);
        tiff.Add(
            tiff.NewDirectory()
                .Long(256, (uint)width)
                .Long(257, (uint)height)
                .Short(258, bits)
                .Short(259, compression)
                .Short(262, 32803)
                .Ascii(271, "SAMSUNG")
                .Ascii(272, model)
                .Strip(strip)
        );
        using IByteSource source = Source(tiff.Build());
        return new SamsungSrwReader().ReadFrame(source, Context());
    }
}
