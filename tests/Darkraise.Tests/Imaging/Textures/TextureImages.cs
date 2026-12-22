using Darkraise.Imaging.Pixels;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Textures;

// Small images for the texture tool and DDS encoder tests.
internal static class TextureImages
{
    public static PixelBuffer Solid(int width, int height, byte r, byte g, byte b, byte a = 255) =>
        Make(width, height, (_, _) => (r, g, b, a));

    public static PixelBuffer Make(int width, int height, Func<int, int, (int R, int G, int B, int A)> pixel)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                (int r, int g, int b, int a) = pixel(x, y);
                row[x * 4] = (byte)r;
                row[(x * 4) + 1] = (byte)g;
                row[(x * 4) + 2] = (byte)b;
                row[(x * 4) + 3] = (byte)a;
            }
        }
        return buffer;
    }

    // A smooth colour image: three ramps and a gentle wave, opaque.
    public static PixelBuffer Smooth(int width, int height) =>
        Make(
            width,
            height,
            (x, y) =>
                (
                    (byte)(40 + (x * 170 / Math.Max(1, width - 1))),
                    (byte)(30 + (y * 190 / Math.Max(1, height - 1))),
                    (byte)(128 + (int)(60 * Math.Sin((x + y) * 0.15))),
                    255
                )
        );

    public static PixelBuffer Gray(int width, int height, Func<int, int, byte> value)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(width, height, PixelFormat.Gray8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
                row[x] = value(x, y);
        }
        return buffer;
    }

    public static PixelBuffer Convert(PixelBuffer source, PixelFormat format)
    {
        PixelBuffer result = PixelBuffer.Allocate(source.Width, source.Height, format);
        for (int y = 0; y < source.Height; y++)
        {
            ReadOnlySpan<byte> from = source.GetRow(0, y);
            Span<byte> to = result.GetRow(0, y);
            PixelConverter.ConvertRows(source.Format, from, from.Length, format, to, to.Length, source.Width, 1);
        }
        return result;
    }

    // The pixel at (x, y) of an Rgba8 buffer.
    public static (int R, int G, int B, int A) At(PixelBuffer buffer, int x, int y)
    {
        Assert.Equal(PixelFormat.Rgba8, buffer.Format);
        ReadOnlySpan<byte> row = buffer.GetRow(0, y);
        return (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]);
    }

    public static byte[] Bytes(PixelBuffer buffer)
    {
        int rowBytes = buffer.Format.MinStride(0, buffer.Width);
        byte[] bytes = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(bytes.AsSpan(y * rowBytes));
        return bytes;
    }

    // The largest difference between two buffers of one format and size, over the first `channels` bytes of a pixel.
    public static int MaxDifference(PixelBuffer a, PixelBuffer b, int channels = 4)
    {
        Assert.Equal((a.Width, a.Height, a.Format), (b.Width, b.Height, b.Format));
        int pixelBytes = a.Format.BytesPerPixel(0);
        int most = 0;
        for (int y = 0; y < a.Height; y++)
        {
            ReadOnlySpan<byte> rowA = a.GetRow(0, y);
            ReadOnlySpan<byte> rowB = b.GetRow(0, y);
            for (int x = 0; x < a.Width; x++)
            {
                for (int c = 0; c < Math.Min(channels, pixelBytes); c++)
                    most = Math.Max(most, Math.Abs(rowA[(x * pixelBytes) + c] - rowB[(x * pixelBytes) + c]));
            }
        }
        return most;
    }

    // Peak signal-to-noise ratio, in dB, over the first `channels` bytes of each pixel of two Rgba8 buffers.
    public static double Psnr(PixelBuffer a, PixelBuffer b, int channels)
    {
        Assert.Equal((a.Width, a.Height), (b.Width, b.Height));
        double squared = 0;
        for (int y = 0; y < a.Height; y++)
        {
            ReadOnlySpan<byte> rowA = a.GetRow(0, y);
            ReadOnlySpan<byte> rowB = b.GetRow(0, y);
            for (int x = 0; x < a.Width; x++)
            {
                for (int c = 0; c < channels; c++)
                {
                    int d = rowA[(x * 4) + c] - rowB[(x * 4) + c];
                    squared += d * d;
                }
            }
        }
        double mse = squared / ((double)a.Width * a.Height * channels);
        return mse == 0 ? double.PositiveInfinity : 10 * Math.Log10(255.0 * 255.0 / mse);
    }
}
