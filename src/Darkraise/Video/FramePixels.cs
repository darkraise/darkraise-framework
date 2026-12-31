using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Video;

/// <summary>Makes red, green and blue of the samples of a frame.</summary>
internal static class FramePixels
{
    // What H.273 calls colours that are not told.
    private const int Untold = 2;

    internal static PixelBuffer Convert(VideoFrame frame)
    {
        bool isGrey = frame.Chroma == ChromaFormat.Monochrome;
        ushort[]? first = isGrey ? null : frame.ReadPlane(1),
            second = isGrey ? null : frame.ReadPlane(2);
        if (frame.Chroma == ChromaFormat.Yuv440)
            (first, second) = (DoubleRows(first!, frame.Width, frame.Height), DoubleRows(second!, frame.Width, frame.Height));
        YuvLayout layout = frame.Chroma switch
        {
            ChromaFormat.Monochrome => YuvLayout.Mono,
            ChromaFormat.Yuv420 => YuvLayout.Y420,
            ChromaFormat.Yuv422 => YuvLayout.Y422,
            _ => YuvLayout.Y444,
        };
        CicpColour color = frame.Color ?? new CicpColour(Untold, Untold, Untold, false);
        if (color.Matrix == Untold)
            color = color with { Matrix = frame.Height >= 720 ? 1 : 6 };
        int depth = frame.BitDepth;
        var planes = new YuvPlanes(
            frame.Width,
            frame.Height,
            layout,
            depth,
            depth,
            frame.ReadPlane(0),
            first,
            second,
            color,
            color.FullRange
        );
        PixelBuffer pixels = PixelBuffer.Allocate(
            frame.Width,
            frame.Height,
            YuvToRgb.OutputFormat(layout, depth, hasAlpha: false)
        );
        YuvToRgb.Convert(
            planes,
            null,
            false,
            color,
            new HeifTransforms(null, 1),
            null,
            null,
            new OrientingSink(pixels, 1),
            CancellationToken.None
        );
        return pixels;
    }

    // Each row of colours belongs to two of the brightness, and lies in the middle between them.
    private static ushort[] DoubleRows(ushort[] samples, int width, int height)
    {
        var doubled = new ushort[width * height];
        int rows = (height + 1) / 2;
        for (int row = 0; row < height; row++)
        {
            int near = row / 2,
                far = Math.Clamp((row & 1) == 0 ? near - 1 : near + 1, 0, rows - 1);
            ReadOnlySpan<ushort> own = samples.AsSpan(near * width, width),
                other = samples.AsSpan(far * width, width);
            Span<ushort> to = doubled.AsSpan(row * width, width);
            for (int i = 0; i < width; i++)
                to[i] = (ushort)(3 * own[i] + other[i] + 2 >> 2);
        }

        return doubled;
    }
}
