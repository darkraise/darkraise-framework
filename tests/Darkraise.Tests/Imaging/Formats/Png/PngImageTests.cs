using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

[Portable]
public sealed class PngImageTests
{
    private const int W = 23;
    private const int H = 19;

    // The engine decoder's own output, which PngDecoderTests pins to the PNG specification, as straight RGBA8.
    private static byte[] Reference(byte[] file)
    {
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(file, sink, CancellationToken.None);
        int width = sink.Size.Width;
        int pixels = width * sink.Size.Height;
        var rgba = new byte[pixels * 4];
        for (int i = 0; i < pixels; i++)
        {
            if (sink.Format == TileFormat.Bgra16)
            {
                ushort[] p = sink.Pixel16At(i % width, i / width);
                rgba[i * 4] = DepthMath.Reduce16To8(p[2]);
                rgba[(i * 4) + 1] = DepthMath.Reduce16To8(p[1]);
                rgba[(i * 4) + 2] = DepthMath.Reduce16To8(p[0]);
                rgba[(i * 4) + 3] = DepthMath.Reduce16To8(p[3]);
            }
            else
            {
                rgba[i * 4] = sink.Pixels[(i * 4) + 2];
                rgba[(i * 4) + 1] = sink.Pixels[(i * 4) + 1];
                rgba[(i * 4) + 2] = sink.Pixels[i * 4];
                rgba[(i * 4) + 3] = sink.Pixels[(i * 4) + 3];
            }
        }
        return rgba;
    }

    [Theory]
    [MemberData(nameof(PngFixture.EveryTypeDepthAndInterlace), MemberType = typeof(PngFixture))]
    public void DecodeRgba8_EveryColourTypeAndDepth_MatchesTheEngineDecode(int colorType, int depth, bool interlaced)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[] file = PngFixture.Encode(
            W,
            H,
            depth,
            colorType,
            interlaced,
            samples,
            palette: PngFixture.PaletteFor(colorType, depth)
        );

        var image = PngImage.DecodeRgba8(file);

        Assert.Equal((W, H), (image.Width, image.Height));
        Assert.Equal(Reference(file), image.Rgba);
    }

    [Theory]
    [MemberData(nameof(PngFixture.TransparencyVariants), MemberType = typeof(PngFixture))]
    public void DecodeRgba8_WithTransparency_MatchesTheEngineDecode(int colorType, int depth, bool interlaced, string kind)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);
        byte[] transparency = PngFixture.Transparency(colorType, kind, samples, palette);
        byte[] file = PngFixture.Encode(
            W,
            H,
            depth,
            colorType,
            interlaced,
            samples,
            palette: palette,
            transparency: transparency
        );

        Assert.Equal(Reference(file), PngImage.DecodeRgba8(file).Rgba);
    }

    [Fact]
    public void DecodeRgba8_SixteenBitSamples_RoundToNearest()
    {
        var image = PngImage.DecodeRgba8(PngFixture.Encode(1, 1, 16, 6, false, [0xFFFF, 0x8000, 0x0101, 0x0000]));

        Assert.Equal(new byte[] { 255, 128, 1, 0 }, image.Rgba);
    }

    [Fact]
    public void DecodeRgba8_SixteenBitGreyKey_IsComparedBeforeTheReduction()
    {
        // 0x1234 and 0x1235 both reduce to 18; only the first matches the key.
        var image = PngImage.DecodeRgba8(PngFixture.Encode(2, 1, 16, 0, false, [0x1234, 0x1235], transparency: [0x12, 0x34]));

        Assert.Equal(new byte[] { 18, 18, 18, 0, 18, 18, 18, 255 }, image.Rgba);
    }

    [Fact]
    public void DecodeRgba8_Adam7_GivesTheSamplesInRasterOrder()
    {
        int[] samples = PngFixture.Samples(W, H, 8, 6);

        var image = PngImage.DecodeRgba8(PngFixture.Encode(W, H, 8, 6, true, samples));

        Assert.Equal(samples.Select(s => (byte)s).ToArray(), image.Rgba);
    }

    [Fact]
    public void DecodeRgba8_LeavesAnEmbeddedProfileUnapplied()
    {
        int[] samples = PngFixture.Samples(3, 2, 8, 6);
        var plain = PngImage.DecodeRgba8(PngFixture.Encode(3, 2, 8, 6, false, samples));

        var profiled = PngImage.DecodeRgba8(
            PngFixture.Encode(3, 2, 8, 6, false, samples, extra: [PngFixture.Iccp(new byte[132])])
        );

        Assert.Equal(samples.Select(s => (byte)s).ToArray(), plain.Rgba);
        Assert.Equal(plain.Rgba, profiled.Rgba);
    }

    [Fact]
    public void DecodeRgba8_NotAPng_Throws() =>
        Assert.Throws<MalformedFileException>(() => PngImage.DecodeRgba8(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0 }));

    [Fact]
    public void DecodeRgba8_SizePastTheDocumentLimits_Throws() =>
        Assert.Throws<MalformedFileException>(() =>
            PngImage.DecodeRgba8(
                PngFixture.File(
                    PngFixture.Ihdr(40_000, 1, 8, 6),
                    PngFixture.Chunk("IDAT", PngFixture.Zlib([0])),
                    PngFixture.Iend()
                )
            )
        );
}
