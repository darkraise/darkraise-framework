using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Content;

namespace Darkraise.Pdf.Rendering;

/// <summary>From places on the page to whole pixels.</summary>
internal static class Pixels
{
    private const float Far = 1 << 28;

    /// <summary>All the pixels a box touches.</summary>
    internal static RectI Around(ContentBox box) =>
        Between(
            (int)Math.Floor(Limit(box.Left)),
            (int)Math.Floor(Limit(box.Bottom)),
            (int)Math.Ceiling(Limit(box.Right)),
            (int)Math.Ceiling(Limit(box.Top))
        );

    /// <summary>As many pixels as a box is long, where they lie nearest to it.</summary>
    internal static RectI Nearest(ContentBox box)
    {
        (int left, int right) = Match(Limit(box.Left), Limit(box.Right));
        (int top, int bottom) = Match(Limit(box.Bottom), Limit(box.Top));
        return Between(left, top, right, bottom);
    }

    /// <summary>The pixels a filled rectangle paints, which are at least one across and one down.</summary>
    internal static RectI Filled(ContentBox box)
    {
        (int left, int right) = Fill(Limit(box.Left), Limit(box.Right));
        (int top, int bottom) = Fill(Limit(box.Bottom), Limit(box.Top));
        return Between(left, top, right, bottom);
    }

    internal static RectI Between(int left, int top, int right, int bottom) =>
        right > left && bottom > top ? new RectI(left, top, right - left, bottom - top) : default;

    internal static ContentBox ToBox(RectI pixels) => new(pixels.X, pixels.Y, pixels.Right, pixels.Bottom);

    private static float Limit(float value) => float.IsNaN(value) ? 0 : Math.Clamp(value, -Far, Far);

    private static (int From, int To) Match(float from, float to)
    {
        float length = MathF.Ceiling(to - from),
            before = MathF.Floor(from),
            after = MathF.Ceiling(from),
            first = from - before + Math.Abs(to - before - length),
            second = after - from + Math.Abs(to - after - length),
            start = first > second ? after : before;
        return ((int)start, (int)(start + length));
    }

    // Of two pixels at the ends that are covered in part, the one covered less is left out when there is one too many.
    private static (int From, int To) Fill(float from, float to)
    {
        int first = (int)MathF.Floor(from),
            last = (int)MathF.Ceiling(to),
            length = Math.Max(1, (int)MathF.Ceiling(to - from));
        if (last - first <= length)
            return (first, first == last ? last + 1 : last);
        return from - first > last - to ? (first + 1, last) : (first, last - 1);
    }
}
