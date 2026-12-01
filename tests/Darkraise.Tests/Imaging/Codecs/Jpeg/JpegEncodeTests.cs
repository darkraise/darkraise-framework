using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class JpegEncodeTests
{
    [Fact]
    public void Rgba_and_bgra_ignore_alpha()
    {
        const int width = 23,
            height = 17;
        var random = new Random(26);
        byte[] rgb = new byte[width * height * 3];
        random.NextBytes(rgb);
        using var rgbBuffer = Fill(PixelFormat.Rgb8, width, height, (x, y, c) => rgb[(((y * width) + x) * 3) + c]);
        using var rgbaBuffer = Fill(
            PixelFormat.Rgba8,
            width,
            height,
            (x, y, c) => c < 3 ? rgb[(((y * width) + x) * 3) + c] : (byte)random.Next(256)
        );
        using var bgraBuffer = Fill(
            PixelFormat.Bgra8,
            width,
            height,
            (x, y, c) => c < 3 ? rgb[(((y * width) + x) * 3) + (2 - c)] : (byte)random.Next(256)
        );

        byte[] expected = Encode(rgbBuffer);

        Assert.True(expected.Length > 2 && expected[0] == 0xFF && expected[1] == 0xD8);
        Assert.Equal(expected, Encode(rgbaBuffer));
        Assert.Equal(expected, Encode(bgraBuffer));
    }

    [Fact]
    public void Gen_optimal_table_matches_jchuff()
    {
        long[] frequencies = new long[257];
        frequencies[0] = 10;
        frequencies[1] = 5;
        frequencies[2] = 5;
        frequencies[3] = 1;
        byte[] bits = new byte[17];
        byte[] values = new byte[256];

        JpegGenOptimalTable.Build(frequencies, bits, values);

        Assert.Equal([0, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], bits);
        Assert.Equal([0, 1, 2, 3], values[..4]);
    }

    [Fact]
    public void Refuses_formats_and_frames()
    {
        var codec = new JpegCodec();
        using var wide = PixelBuffer.Allocate(8, 8, PixelFormat.Gray16);
        using var first = Fill(PixelFormat.Gray8, 8, 8, (x, y, _) => (byte)(x * y));
        using var second = Fill(PixelFormat.Gray8, 8, 8, (x, y, _) => (byte)(x + y));

        using var formatOutput = new MemoryStream();
        Assert.Throws<ArgumentException>(() =>
            codec.Encode([new EncodeFrame(wide)], formatOutput, new JpegEncoderOptions(), CancellationToken.None)
        );
        Assert.Equal(0, formatOutput.Length);

        using var framesOutput = new MemoryStream();
        Assert.Throws<ArgumentException>(() =>
            codec.Encode(
                [new EncodeFrame(first), new EncodeFrame(second)],
                framesOutput,
                new JpegEncoderOptions(),
                CancellationToken.None
            )
        );
        Assert.Equal(0, framesOutput.Length);
    }

    private static byte[] Encode(PixelBuffer buffer)
    {
        using var output = new MemoryStream();
        new JpegCodec().Encode([new EncodeFrame(buffer)], output, new JpegEncoderOptions(), CancellationToken.None);
        return output.ToArray();
    }

    private static PixelBuffer Fill(PixelFormat format, int width, int height, Func<int, int, int, byte> sample)
    {
        var buffer = PixelBuffer.Allocate(width, height, format);
        int channels = format.BytesPerPixel(0);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            for (int c = 0; c < channels; c++)
                row[(x * channels) + c] = sample(x, y, c);
        }
        return buffer;
    }
}
