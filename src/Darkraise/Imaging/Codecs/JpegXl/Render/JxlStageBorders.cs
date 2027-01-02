// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/simple_render_pipeline.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// SimpleRenderPipeline's borders: a stage reads its whole input plane with `border` samples on every side mirrored from
// the image (image_ops.h's Mirror, the edge sample repeated), as the low-memory pipeline gives each group.
internal static class JxlStageBorders
{
    // Mirror: x reflected into [0, size).
    public static int Mirror(int x, int size)
    {
        while (x < 0 || x >= size)
        {
            x = x < 0 ? -x - 1 : (2 * size) - 1 - x;
        }

        return x;
    }

    // The plane, width x height, copied into one (width + 2 border) wide and (height + 2 border) high, charged to the
    // budget (the caller releases it).
    public static float[] Padded(float[] plane, int width, int height, int border, JxlDecodeBudget budget)
    {
        float[] padded = budget.Allocate<float>(PaddedSize(width, height, border), "filter plane");
        Pad(plane, width, height, border, padded);
        return padded;
    }

    public static long PaddedSize(int width, int height, int border) => (width + (2L * border)) * (height + (2L * border));

    // The rows a filter that writes over its own input takes at a time.
    public const int BandRows = 32;

    public static long BandSize(int width, int height, int border) => PaddedSize(width, Math.Min(height, BandRows), border);

    // The input of the band that starts at row first, its border included, in a buffer of BandSize samples that the bands
    // share from the top one down. The rows above the band are written over by now, so they come from the buffer, which
    // ends with them after the band before.
    public static void PadBand(float[] plane, int width, int height, int border, int first, float[] padded)
    {
        int stride = width + (2 * border);
        int load = 0;
        if (first > 0)
        {
            padded.AsSpan(BandRows * stride, 2 * border * stride).CopyTo(padded);
            load = first + border;
        }

        int end = Math.Min(first + BandRows + border, height);
        for (int y = load; y < end; y++)
        {
            Span<float> row = padded.AsSpan((y - first + border) * stride, stride);
            ReadOnlySpan<float> source = plane.AsSpan(y * width, width);
            source.CopyTo(row[border..]);
            for (int x = 1; x <= border; x++)
            {
                row[border - x] = source[Mirror(-x, width)];
                row[border + width - 1 + x] = source[Mirror(width - 1 + x, width)];
            }
        }

        for (int y = first - border; y < 0; y++)
            CopyRow(y);
        for (int y = height; y < Math.Min(first + BandRows, height) + border; y++)
            CopyRow(y);

        void CopyRow(int y)
        {
            int source = Mirror(y, height) - first + border;
            padded.AsSpan(source * stride, stride).CopyTo(padded.AsSpan((y - first + border) * stride));
        }
    }

    // The same into a plane the caller keeps, of PaddedSize samples or more.
    public static void Pad(float[] plane, int width, int height, int border, float[] padded)
    {
        int stride = width + (2 * border);
        for (int y = -border; y < height + border; y++)
        {
            int source = Mirror(y, height) * width;
            int target = ((y + border) * stride) + border;
            plane.AsSpan(source, width).CopyTo(padded.AsSpan(target, width));
            for (int x = 1; x <= border; x++)
            {
                padded[target - x] = plane[source + Mirror(-x, width)];
                padded[target + width - 1 + x] = plane[source + Mirror(width - 1 + x, width)];
            }
        }
    }
}
