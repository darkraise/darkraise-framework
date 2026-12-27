using Darkraise.Imaging.Primitives;

namespace Darkraise.Documents.Djvu.Content;

/// <summary>From places in a page as it is stored, counted from the lower left corner, to those in the page as it is shown.</summary>
internal readonly struct PagePlaces(PageInfo info)
{
    internal RectI Turn(long left, long bottom, long width, long height)
    {
        PointI one = Turn(left, bottom),
            other = Turn(left + width, bottom + height);
        return new RectI(
            Math.Min(one.X, other.X),
            Math.Min(one.Y, other.Y),
            Math.Abs(one.X - other.X),
            Math.Abs(one.Y - other.Y)
        );
    }

    internal PointI Turn(long x, long y)
    {
        // What is far outside is damaged, and must not overflow.
        const int Far = 1 << 20;
        (int left, int top) = ((int)Math.Clamp(x, -Far, Far), info.Height - (int)Math.Clamp(y, -Far, Far));
        return info.Rotation switch
        {
            90 => new PointI(info.Height - top, left),
            180 => new PointI(info.Width - left, info.Height - top),
            270 => new PointI(top, info.Width - left),
            _ => new PointI(left, top),
        };
    }
}
