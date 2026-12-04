namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>A frame's region on the canvas.</summary>
/// <param name="X">The left column.</param>
/// <param name="Y">The top row.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
internal readonly record struct GifRegion(int X, int Y, int Width, int Height);

/// <summary>Comparisons of thresholded canvases (spec §5, frame optimisation).</summary>
internal static class GifFrameDiff
{
    /// <summary>The bounding box of the pixels where <paramref name="frame"/> differs from <paramref name="previous"/>,
    /// widened by every opaque pixel of <paramref name="frame"/> when <paramref name="withOpaque"/>; null when empty.</summary>
    public static GifRegion? Bounds(ReadOnlySpan<uint> previous, ReadOnlySpan<uint> frame, int width, int height, bool withOpaque)
    {
        int left = width,
            top = height,
            right = -1,
            bottom = -1;
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                uint pixel = frame[row + x];
                if (pixel == previous[row + x] && !(withOpaque && pixel != 0))
                    continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        }
        return right < 0 ? null : new GifRegion(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>Whether <paramref name="next"/> is transparent at a pixel <paramref name="frame"/> holds opaque.</summary>
    public static bool NeedsClearing(ReadOnlySpan<uint> frame, ReadOnlySpan<uint> next)
    {
        for (int i = 0; i < frame.Length; i++)
        {
            if (next[i] == 0 && frame[i] != 0)
                return true;
        }
        return false;
    }
}
