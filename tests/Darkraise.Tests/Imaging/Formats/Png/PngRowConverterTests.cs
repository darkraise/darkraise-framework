using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

// One scanline at a time, against values worked out by hand from the PNG specification and the rules the
// engine pins (a 16-bit image is Bgra16; a grey key match below 16 bits is transparent black).
public sealed class PngRowConverterTests
{
    private static byte[] Convert(
        int colorType,
        int depth,
        int width,
        byte[] row,
        byte[]? palette = null,
        byte[]? transparency = null
    )
    {
        var converter = new PngRowConverter(
            new PngHeader(width, 1, depth, (PngColorType)colorType, Interlaced: false),
            palette,
            transparency
        );
        var destination = new byte[width * converter.OutputFormat.BytesPerPixel];
        converter.Convert(row, width, destination);
        return destination;
    }

    [Theory]
    [InlineData(0, 1, false)]
    [InlineData(0, 2, false)]
    [InlineData(0, 4, false)]
    [InlineData(0, 8, false)]
    [InlineData(0, 16, true)]
    [InlineData(2, 8, false)]
    [InlineData(2, 16, true)]
    [InlineData(3, 4, false)]
    [InlineData(3, 8, false)]
    [InlineData(4, 8, false)]
    [InlineData(4, 16, true)]
    [InlineData(6, 8, false)]
    [InlineData(6, 16, true)]
    public void OutputFormat_IsBgra16ExactlyForSixteenBitImages(int colorType, int depth, bool wide)
    {
        var converter = new PngRowConverter(new PngHeader(1, 1, depth, (PngColorType)colorType, false), [0, 0, 0], null);

        Assert.Equal(wide ? TileFormat.Bgra16 : TileFormat.Bgra8, converter.OutputFormat);
    }

    [Fact]
    public void Gray1_ScalesToBlackAndWhite() =>
        Assert.Equal(new byte[] { 255, 255, 255, 255, 0, 0, 0, 255, 255, 255, 255, 255 }, Convert(0, 1, 3, [0b1010_0000]));

    [Fact]
    public void Gray2_ScalesBy85() =>
        Assert.Equal(
            new byte[] { 0, 0, 0, 255, 85, 85, 85, 255, 170, 170, 170, 255, 255, 255, 255, 255 },
            Convert(0, 2, 4, [0b00_01_10_11])
        );

    [Fact]
    public void Gray4_ScalesBy17() =>
        Assert.Equal(new byte[] { 0, 0, 0, 255, 255, 255, 255, 255, 136, 136, 136, 255 }, Convert(0, 4, 3, [0x0F, 0x80]));

    [Fact]
    public void Gray8_CopiesTheSampleToEveryChannel() =>
        Assert.Equal(new byte[] { 7, 7, 7, 255, 200, 200, 200, 255 }, Convert(0, 8, 2, [7, 200]));

    [Fact]
    public void Gray8_AKeyMatchIsTransparentBlack() =>
        Assert.Equal(new byte[] { 0, 0, 0, 0, 8, 8, 8, 255 }, Convert(0, 8, 2, [7, 8], transparency: [0, 7]));

    [Fact]
    public void Gray4_AKeyMatchIsTransparentBlack() =>
        Assert.Equal(new byte[] { 0, 0, 0, 0, 68, 68, 68, 255 }, Convert(0, 4, 2, [0x34], transparency: [0, 3]));

    [Fact]
    public void Gray16_KeepsEverySampleBit_LittleEndian() =>
        Assert.Equal(new byte[] { 0x34, 0x12, 0x34, 0x12, 0x34, 0x12, 0xFF, 0xFF }, Convert(0, 16, 1, [0x12, 0x34]));

    [Fact]
    public void Gray16_AKeyMatchKeepsTheColour_WithAlphaZero() =>
        Assert.Equal(
            new byte[] { 0x34, 0x12, 0x34, 0x12, 0x34, 0x12, 0, 0, 0x35, 0x12, 0x35, 0x12, 0x35, 0x12, 0xFF, 0xFF },
            Convert(0, 16, 2, [0x12, 0x34, 0x12, 0x35], transparency: [0x12, 0x34])
        );

    [Fact]
    public void Rgb8_SwapsToBgra() => Assert.Equal(new byte[] { 3, 2, 1, 255 }, Convert(2, 8, 1, [1, 2, 3]));

    [Fact]
    public void Rgb8_AKeyMatchKeepsTheColour_WithAlphaZero() =>
        Assert.Equal(
            new byte[] { 3, 2, 1, 0, 3, 2, 9, 255 },
            Convert(2, 8, 2, [1, 2, 3, 9, 2, 3], transparency: [0, 1, 0, 2, 0, 3])
        );

    // The key is a 16-bit value even for an 8-bit image: 0x0101 is not the sample 1.
    [Fact]
    public void Rgb8_ComparesTheKeyAtItsFullWidth() =>
        Assert.Equal(new byte[] { 3, 2, 1, 255 }, Convert(2, 8, 1, [1, 2, 3], transparency: [1, 1, 0, 2, 0, 3]));

    [Fact]
    public void Rgb16_SwapsToBgra_LittleEndian() =>
        Assert.Equal(
            new byte[] { 0x03, 0x30, 0x02, 0x20, 0x01, 0x10, 0xFF, 0xFF },
            Convert(2, 16, 1, [0x10, 0x01, 0x20, 0x02, 0x30, 0x03])
        );

    [Fact]
    public void Rgb16_AKeyMatchKeepsTheColour_WithAlphaZero() =>
        Assert.Equal(
            new byte[] { 0x03, 0x30, 0x02, 0x20, 0x01, 0x10, 0, 0 },
            Convert(2, 16, 1, [0x10, 0x01, 0x20, 0x02, 0x30, 0x03], transparency: [0x10, 0x01, 0x20, 0x02, 0x30, 0x03])
        );

    [Fact]
    public void Palette8_LooksUpColourAndAlpha_AndPaintsAMissingEntryOpaqueBlack() =>
        Assert.Equal(
            new byte[] { 30, 20, 10, 128, 60, 50, 40, 255, 0, 0, 0, 255 },
            Convert(3, 8, 3, [0, 1, 2], palette: [10, 20, 30, 40, 50, 60], transparency: [128])
        );

    [Fact]
    public void Palette2_UnpacksTwoBitIndices() =>
        Assert.Equal(
            new byte[] { 30, 20, 10, 255, 60, 50, 40, 255, 0, 0, 0, 255, 30, 20, 10, 255 },
            Convert(3, 2, 4, [0b00_01_11_00], palette: [10, 20, 30, 40, 50, 60])
        );

    [Fact]
    public void Palette1_UnpacksOneBitIndices() =>
        Assert.Equal(
            new byte[] { 60, 50, 40, 255, 30, 20, 10, 255, 60, 50, 40, 255 },
            Convert(3, 1, 3, [0b1010_0000], palette: [10, 20, 30, 40, 50, 60])
        );

    [Fact]
    public void GrayAlpha8_CarriesTheAlphaSample() => Assert.Equal(new byte[] { 9, 9, 9, 100 }, Convert(4, 8, 1, [9, 100]));

    [Fact]
    public void GrayAlpha16_CarriesTheAlphaSample_LittleEndian() =>
        Assert.Equal(new byte[] { 9, 0, 9, 0, 9, 0, 0, 1 }, Convert(4, 16, 1, [0, 9, 1, 0]));

    [Fact]
    public void Rgba8_SwapsToBgra() => Assert.Equal(new byte[] { 3, 2, 1, 4 }, Convert(6, 8, 1, [1, 2, 3, 4]));

    [Fact]
    public void Rgba16_SwapsToBgra_LittleEndian() =>
        Assert.Equal(new byte[] { 3, 0, 2, 0, 1, 0, 4, 0 }, Convert(6, 16, 1, [0, 1, 0, 2, 0, 3, 0, 4]));

    [Fact]
    public void Gray2_AKeyMatchIsTransparentBlack() =>
        Assert.Equal(
            new byte[] { 0, 0, 0, 255, 85, 85, 85, 255, 0, 0, 0, 0, 255, 255, 255, 255 },
            Convert(0, 2, 4, [0b00_01_10_11], transparency: [0, 2])
        );

    [Fact]
    public void Palette4_UnpacksFourBitIndices() =>
        Assert.Equal(
            new byte[] { 60, 50, 40, 255, 90, 80, 70, 255, 30, 20, 10, 255 },
            Convert(3, 4, 3, [0x12, 0x00], palette: [10, 20, 30, 40, 50, 60, 70, 80, 90])
        );

    [Fact]
    public void Convert_ARowShorterThanTheWidth_IsRefused() =>
        Assert.Throws<ArgumentException>(() => Convert(2, 8, 2, [1, 2, 3]));

    [Fact]
    public void Convert_ADestinationShorterThanTheWidth_IsRefused()
    {
        var converter = new PngRowConverter(new PngHeader(2, 1, 8, PngColorType.Rgb, Interlaced: false), null, null);

        Assert.Throws<ArgumentException>(() => converter.Convert(new byte[6], 2, new byte[7]));
    }
}
