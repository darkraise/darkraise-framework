using Darkraise.Imaging.Pixels;
using Darkraise.Video;

namespace Darkraise.Tests.Video.Encoders;

/// <summary>Pictures of a pattern that moves, with a square that moves the other way.</summary>
internal static class MovingPictures
{
    /// <summary>Makes one, whose planes are whole squares.</summary>
    /// <param name="width">How wide it is.</param>
    /// <param name="height">How high.</param>
    /// <param name="number">Its place in the video.</param>
    /// <param name="bitDepth">How many bits a sample has.</param>
    /// <param name="scene">Another number gives another pattern.</param>
    /// <param name="square">How many rows and columns the squares have.</param>
    internal static Picture<ushort> Make(int width, int height, int number, int bitDepth = 8, int scene = 0, int square = 64)
    {
        (int Width, int Height) bright = (width + square - 1 & -square, height + square - 1 & -square),
            color = (bright.Width / 2, bright.Height / 2);
        var picture = new Picture<ushort>(bright, color, color);
        for (int plane = 0; plane < 3; plane++)
        {
            (int stride, int rows) = picture.Sizes[plane];
            int scale = plane == 0 ? 1 : 2;
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < stride; column++)
                {
                    int x = Math.Min(column, (width - 1) / scale) * scale,
                        y = Math.Min(row, (height - 1) / scale) * scale;
                    picture.Planes[plane][row * stride + column] = (ushort)(ValueOf(x, y, number, plane, scene) << bitDepth - 8);
                }
            }
        }

        return picture;
    }

    /// <summary>Makes one as a frame of a decoder.</summary>
    internal static VideoFrame MakeFrame(int width, int height, int number, double rate, int bitDepth = 8, int scene = 0) =>
        new(Make(width, height, number, bitDepth, scene), width, height, bitDepth, ChromaFormat.Yuv420, null)
        {
            Time = TimeSpan.FromSeconds(number / rate),
        };

    private static int ValueOf(int x, int y, int number, int plane, int scene)
    {
        int left = 40 - number,
            top = 8 + number;
        if (x >= left && x < left + 24 && y >= top && y < top + 24)
            return plane == 0 ? 210 - (x - left) * 3 : 90 + 60 * plane;
        double across = (x + 1.5 * number) / (9 + 4 * scene),
            down = (y - 0.5 * number) / (13 - 3 * scene);
        double wave = Math.Sin(across) * Math.Cos(down) + 0.3 * Math.Sin(across * 3.7 + scene);
        return (int)(plane == 0 ? 120 + 60 * wave : 128 + 25 * wave * (plane == 1 ? 1 : -1));
    }

    /// <summary>The mean of the squares of the differences of a frame's brightness from what it was made of, with 8 bits.</summary>
    internal static double ErrorOf(VideoFrame frame, int number, int scene = 0)
    {
        ushort[] samples = frame.ReadPlane(0);
        double sum = 0,
            unit = 1 << frame.BitDepth - 8;
        for (int y = 0; y < frame.Height; y++)
        {
            for (int x = 0; x < frame.Width; x++)
            {
                double difference = samples[y * frame.Width + x] / unit - ValueOf(x, y, number, 0, scene);
                sum += difference * difference;
            }
        }

        return sum / samples.Length;
    }

    /// <summary>A picture of one colour.</summary>
    internal static PixelBuffer Fill(int width, int height, byte red, byte green, byte blue)
    {
        PixelBuffer pixels = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = pixels.GetRow(0, y);
            for (int x = 0; x < width; x++)
                (row[3 * x], row[3 * x + 1], row[3 * x + 2]) = (red, green, blue);
        }

        return pixels;
    }
}
