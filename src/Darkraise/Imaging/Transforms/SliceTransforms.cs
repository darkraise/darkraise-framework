using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms.Commands;

namespace Darkraise.Imaging.Transforms;

// Maps a document's slices through a whole-canvas geometry change. Every surviving slice keeps its id, name and
// list position.
internal static class SliceTransforms
{
    public static ImmutableArray<Slice> Scale(ImmutableArray<Slice> slices, double sx, double sy)
    {
        if (slices.IsEmpty)
            return slices;
        var b = ImmutableArray.CreateBuilder<Slice>(slices.Length);
        foreach (var s in slices)
        {
            var r = s.Bounds;
            int left = RoundEdge(r.X * sx);
            int top = RoundEdge(r.Y * sy);
            int right = RoundEdge(r.Right * sx);
            int bottom = RoundEdge(r.Bottom * sy);
            if (right - left > 0 && bottom - top > 0)
                b.Add(s with { Bounds = new RectI(left, top, right - left, bottom - top) });
        }
        return b.ToImmutable();
    }

    public static ImmutableArray<Slice> Shift(ImmutableArray<Slice> slices, int dx, int dy)
    {
        if (slices.IsEmpty)
            return slices;
        var b = ImmutableArray.CreateBuilder<Slice>(slices.Length);
        foreach (var s in slices)
            b.Add(s with { Bounds = s.Bounds with { X = s.Bounds.X + dx, Y = s.Bounds.Y + dy } });
        return b.ToImmutable();
    }

    public static ImmutableArray<Slice> Crop(ImmutableArray<Slice> slices, int dx, int dy, SizeI newCanvas)
    {
        if (slices.IsEmpty)
            return slices;
        var canvas = new RectI(0, 0, newCanvas.Width, newCanvas.Height);
        var b = ImmutableArray.CreateBuilder<Slice>(slices.Length);
        foreach (var s in slices)
        {
            var clipped = RectI.Intersect(s.Bounds with { X = s.Bounds.X + dx, Y = s.Bounds.Y + dy }, canvas);
            if (!clipped.IsEmpty)
                b.Add(s with { Bounds = clipped });
        }
        return b.ToImmutable();
    }

    // The same maps OrthoTransform.RemapGuides applies to a guide position, applied to both edges of the rectangle.
    public static ImmutableArray<Slice> Ortho(OrthoOp op, ImmutableArray<Slice> slices, SizeI oldCanvas)
    {
        if (slices.IsEmpty)
            return slices;
        int cw = oldCanvas.Width,
            ch = oldCanvas.Height;
        var b = ImmutableArray.CreateBuilder<Slice>(slices.Length);
        foreach (var s in slices)
        {
            var (x, y, w, h) = s.Bounds;
            var mapped = op switch
            {
                OrthoOp.Cw90 => new RectI(ch - (y + h), x, h, w),
                OrthoOp.Ccw90 => new RectI(y, cw - (x + w), h, w),
                OrthoOp.Half => new RectI(cw - (x + w), ch - (y + h), w, h),
                OrthoOp.FlipH => new RectI(cw - (x + w), y, w, h),
                _ => new RectI(x, ch - (y + h), w, h),
            };
            b.Add(s with { Bounds = mapped });
        }
        return b.ToImmutable();
    }

    private static int RoundEdge(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
