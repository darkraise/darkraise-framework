using System.Numerics;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>How much of each pixel is painted.</summary>
internal interface IPlacedMask
{
    /// <summary>The pixels of the page it may paint.</summary>
    RectI Area { get; }

    /// <summary>The share of the pixels of a row, four times each.</summary>
    ReadOnlySpan<Vector4> GetRow(int y);
}

/// <summary>
/// The picture of a glyph, which is not moved to whole pixels as others are: each pixel gets the share of it that is covered.
/// </summary>
internal sealed class GlyphMask : IPlacedMask
{
    private readonly Vector4[] _pixels;

    /// <param name="image">The picture, a mask.</param>
    /// <param name="box">Where it stands upright, in pixels whose rows go down.</param>
    /// <param name="isMirrored">Whether its left side is on the right.</param>
    /// <param name="isTurnedOver">Whether its first row is at the bottom.</param>
    /// <param name="visible">The pixels that can be seen.</param>
    /// <param name="work">What making it counts for.</param>
    internal GlyphMask(PdfImage image, ContentBox box, bool isMirrored, bool isTurnedOver, RectI visible, PdfWork work)
    {
        Area = RectI.Intersect(Pixels.Around(box), visible);
        _pixels = [];
        if (Area.IsEmpty)
            return;
        work.Charge((image.Height * ((long)image.Width + Area.Width)) + (4L * Area.Width * Area.Height));
        _pixels = new Vector4[Area.Width * Area.Height];
        var row = new float[Area.Width];
        var bytes = new byte[image.Width];
        double across = box.Width / (double)image.Width,
            down = box.Height / (double)image.Height;
        for (int line = 0; line < image.Height; line++)
        {
            double top = box.Bottom + ((isTurnedOver ? image.Height - 1 - line : line) * down) - Area.Y,
                bottom = Math.Min(top + down, Area.Height);
            top = Math.Max(top, 0);
            if (top >= bottom)
                continue;
            image.ReadRow(line, bytes);
            Array.Clear(row);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == 0)
                    continue;
                double left = box.Left + ((isMirrored ? image.Width - 1 - i : i) * across) - Area.X;
                AddShares(row, left, left + across, bytes[i] / 255f);
            }

            for (int y = (int)top; y < bottom; y++)
            {
                float share = (float)(Math.Min(bottom, y + 1) - Math.Max(top, y));
                Span<Vector4> pixels = _pixels.AsSpan(y * Area.Width, Area.Width);
                for (int x = 0; x < pixels.Length; x++)
                    pixels[x] += new Vector4(row[x] * share);
            }
        }
    }

    public RectI Area { get; }

    public ReadOnlySpan<Vector4> GetRow(int y) => _pixels.AsSpan((y - Area.Y) * Area.Width, Area.Width);

    private static void AddShares(float[] row, double left, double right, float level)
    {
        right = Math.Min(right, row.Length);
        left = Math.Max(left, 0);
        for (int x = (int)left; x < right; x++)
            row[x] += (float)(Math.Min(right, x + 1) - Math.Max(left, x)) * level;
    }
}
