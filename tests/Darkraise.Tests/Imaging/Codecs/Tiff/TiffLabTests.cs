using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// D4: a Lab page is offered as RGB too and converted to sRGB in the codec, so a sink that asks for an RGB format gets
// one, within 1 at 8 bits of what ColorConvertingSink makes of the Lab samples. ColorConvertingSink is asked for 16-bit
// RGB, which it computes pixel by pixel: from 8-bit to 8-bit samples it reads a table over the source cube, whose
// interpolation is up to 6 away from the exact value next to the edge of the gamut.
public sealed class TiffLabTests
{
    private const int Steps = 18;

    [Theory]
    [InlineData(8, 8)]
    [InlineData(8, 9)]
    [InlineData(16, 8)]
    [InlineData(16, 9)]
    public void The_sRGB_fallback_is_within_1_of_ColorConvertingSink_at_8_bits(int bits, int photometric)
    {
        byte[] file = Grid(bits, photometric);

        (PixelFormat format, byte[] fallback) = TiffMappingTests.Decode(file, target: PixelFormat.Rgb8);
        byte[] converted = ThroughColorConvertingSink(file);

        Assert.Equal(PixelFormat.Rgb8, format);
        Assert.Equal(converted.Length, fallback.Length);
        int worst = 0;
        for (int i = 0; i < fallback.Length; i++)
            worst = Math.Max(worst, Math.Abs(fallback[i] - converted[i]));
        Assert.True(worst <= 1, $"the fallback differs from ColorConvertingSink by {worst}");
    }

    [Fact]
    public void A_Lab_page_decodes_to_a_Bgra8_buffer_through_the_default_registry()
    {
        byte[] file = Grid(8, 8);
        (_, byte[] rgb) = TiffMappingTests.Decode(file, target: PixelFormat.Rgb8);

        using IByteSource source = ByteSource.FromMemory(file);
        using PixelBuffer buffer = CodecRegistry.CreateDefault().DecodeToBuffer(source, target: PixelFormat.Bgra8);

        Assert.Equal(PixelFormat.Bgra8, buffer.Format);
        int width = Steps * Steps;
        for (int y = 0; y < Steps; y++)
        {
            ReadOnlySpan<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                int at = ((y * width) + x) * 3;
                Assert.Equal((byte[])[rgb[at + 2], rgb[at + 1], rgb[at], 255], row.Slice(x * 4, 4).ToArray());
            }
        }
    }

    // Every L, a and b in 18 steps over the stored range, one pixel each, as 18 rows of 324.
    private static byte[] Grid(int bits, int photometric)
    {
        int width = Steps * Steps;
        int max = (1 << bits) - 1;
        var samples = new List<long>();
        for (int l = 0; l < Steps; l++)
        for (int a = 0; a < Steps; a++)
        for (int b = 0; b < Steps; b++)
            samples.AddRange([l * max / (Steps - 1), a * max / (Steps - 1), b * max / (Steps - 1)]);

        int size = bits / 8;
        var data = new byte[samples.Count * size];
        for (int i = 0; i < samples.Count; i++)
        for (int k = 0; k < size; k++)
            data[(i * size) + k] = (byte)(samples[i] >> (8 * k));

        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(width, Steps, bits, 3, photometric)).Strip(data);
        return tiff.Build();
    }

    // The sRGB samples ColorConvertingSink makes of the page, at 16 bits, rounded to 8.
    private static byte[] ThroughColorConvertingSink(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var buffer = new BufferSink();
        var sink = new ColorConvertingSink(
            buffer,
            ColorProfile.SRgb,
            new ColorConversionOptions { TargetFormat = PixelFormat.Rgb16 }
        );
        new TiffCodec().Decode(source, new DecodeRequest(), sink, CancellationToken.None);
        using PixelBuffer pixels = buffer.TakeBuffer();
        Assert.Equal(PixelFormat.Rgb16, pixels.Format);
        int samples = pixels.Width * 3;
        var bytes = new byte[samples * pixels.Height];
        for (int y = 0; y < pixels.Height; y++)
        {
            ReadOnlySpan<ushort> row = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(pixels.GetRow(0, y));
            for (int i = 0; i < samples; i++)
                bytes[(y * samples) + i] = (byte)Math.Round(row[i] / 257.0);
        }

        return bytes;
    }
}
