using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The Slice tool's pixel arithmetic, kept pure so every rule is assertable on its own. Slices cover whole pixels:
/// a draw covers both end pixels, and a move or resize shifts edges by whole pixels.
/// </summary>
public static class SliceDrag
{
    /// <summary>How near a handle a press must land to grab it, in screen pixels.</summary>
    public const double GrabRadiusScreenPx = 6.0;

    /// <summary>A drag shorter than this on both axes, in screen pixels, is a click.</summary>
    public const double MinDragScreenPx = 3.0;

    /// <summary>
    /// The rectangle a draw from <paramref name="anchor"/> to <paramref name="current"/> covers: the pixel under each
    /// point and everything between, clipped to the canvas. Empty when the drag lies wholly off the canvas.
    /// </summary>
    public static RectI Draw(PointD anchor, PointD current, SizeI canvas)
    {
        int ax = (int)Math.Floor(anchor.X),
            ay = (int)Math.Floor(anchor.Y);
        int cx = (int)Math.Floor(current.X),
            cy = (int)Math.Floor(current.Y);
        int x0 = Math.Min(ax, cx),
            y0 = Math.Min(ay, cy);
        int x1 = Math.Max(ax, cx) + 1,
            y1 = Math.Max(ay, cy) + 1;
        return RectI.Intersect(new RectI(x0, y0, x1 - x0, y1 - y0), new RectI(0, 0, canvas.Width, canvas.Height));
    }

    /// <summary><paramref name="bounds"/> shifted by whole pixels; it may leave the canvas.</summary>
    public static RectI Move(RectI bounds, int dx, int dy) => new(bounds.X + dx, bounds.Y + dy, bounds.Width, bounds.Height);

    /// <summary>
    /// <paramref name="bounds"/> with the edges <paramref name="handle"/> names shifted by whole pixels. The opposite
    /// edge stays put and the result keeps at least one pixel on each axis, so a drag past it never inverts.
    /// <see cref="TransformHandleId.None"/> and <see cref="TransformHandleId.Rotate"/> change nothing.
    /// </summary>
    public static RectI Resize(RectI bounds, TransformHandleId handle, int dx, int dy)
    {
        int left = bounds.X,
            top = bounds.Y,
            right = bounds.Right,
            bottom = bounds.Bottom;
        bool moveLeft = handle is TransformHandleId.TopLeft or TransformHandleId.Left or TransformHandleId.BottomLeft;
        bool moveRight = handle is TransformHandleId.TopRight or TransformHandleId.Right or TransformHandleId.BottomRight;
        bool moveTop = handle is TransformHandleId.TopLeft or TransformHandleId.Top or TransformHandleId.TopRight;
        bool moveBottom = handle is TransformHandleId.BottomLeft or TransformHandleId.Bottom or TransformHandleId.BottomRight;

        if (moveLeft)
            left = Math.Min(left + dx, right - 1);
        if (moveRight)
            right = Math.Max(right + dx, left + 1);
        if (moveTop)
            top = Math.Min(top + dy, bottom - 1);
        if (moveBottom)
            bottom = Math.Max(bottom + dy, top + 1);
        return new RectI(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// The handle of <paramref name="bounds"/> nearest <paramref name="point"/> within the tolerance, or
    /// <see cref="TransformHandleId.None"/>. The tolerance shrinks to a third of the slice's smaller side, so a tiny
    /// slice keeps an inside that moves it.
    /// </summary>
    public static TransformHandleId HitHandle(RectI bounds, PointD point, double toleranceDoc)
    {
        double radius = Math.Min(toleranceDoc, Math.Min(bounds.Width, bounds.Height) / 3.0);
        var best = TransformHandleId.None;
        double bestDistance = double.MaxValue;
        foreach (var (id, centre) in TransformHandles.Positions(new RectD(bounds.X, bounds.Y, bounds.Width, bounds.Height)))
        {
            double distance = Math.Sqrt(
                ((centre.X - point.X) * (centre.X - point.X)) + ((centre.Y - point.Y) * (centre.Y - point.Y))
            );
            if (distance <= radius && distance < bestDistance)
            {
                best = id;
                bestDistance = distance;
            }
        }
        return best;
    }

    /// <summary>The topmost slice over the pixel under <paramref name="point"/>: the last in list order, or null.</summary>
    public static Slice? SliceAt(ImmutableArray<Slice> slices, PointD point)
    {
        if (slices.IsDefaultOrEmpty)
            return null;
        var pixel = new PointI((int)Math.Floor(point.X), (int)Math.Floor(point.Y));
        for (int i = slices.Length - 1; i >= 0; i--)
            if (slices[i].Bounds.Contains(pixel))
                return slices[i];
        return null;
    }
}
