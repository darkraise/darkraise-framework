using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Develop;

/// <summary>
/// The Develop crop frame's geometry in crop-mode coordinates (spec §3.5): the turned photograph on its
/// square, the frame kept inside it, the level tool and the drag-to-rotate angle. Pure, so every rule
/// is assertable without a canvas.
/// </summary>
internal static class CropFrameMath
{
    internal const double MinAngle = -44.99;
    internal const double MaxAngle = 45;
    private const double Epsilon = 1e-6;
    private const int Halvings = 30;

    internal static double ClampAngle(double degrees) =>
        double.IsFinite(degrees) ? Math.Clamp(degrees, MinAngle, MaxAngle) : 0;

    internal static RectD Whole(SizeI oriented)
    {
        var shift = DevelopCrop.SquareShift(oriented);
        return new RectD(shift.X, shift.Y, oriented.Width, oriented.Height);
    }

    /// <summary>A crop-mode point in the oriented photograph's own coordinates.</summary>
    internal static PointD ToPhoto(SizeI oriented, double angle, PointD q)
    {
        var shift = DevelopCrop.SquareShift(oriented);
        double cx = oriented.Width / 2.0,
            cy = oriented.Height / 2.0;
        double rad = -angle * Math.PI / 180.0;
        double cos = Math.Cos(rad),
            sin = Math.Sin(rad);
        double dx = q.X - cx - shift.X,
            dy = q.Y - cy - shift.Y;
        return new PointD(cos * dx - sin * dy + cx, sin * dx + cos * dy + cy);
    }

    internal static bool Inside(SizeI oriented, double angle, PointD q)
    {
        var p = ToPhoto(oriented, angle, q);
        return p.X >= -Epsilon
            && p.X <= oriented.Width + Epsilon
            && p.Y >= -Epsilon
            && p.Y <= oriented.Height + Epsilon;
    }

    internal static bool FrameInside(SizeI oriented, double angle, RectD f) =>
        Inside(oriented, angle, new PointD(f.X, f.Y))
        && Inside(oriented, angle, new PointD(f.X + f.Width, f.Y))
        && Inside(oriented, angle, new PointD(f.X + f.Width, f.Y + f.Height))
        && Inside(oriented, angle, new PointD(f.X, f.Y + f.Height));

    /// <summary>
    /// The frame shrunk about its centre by the smallest scale that brings every corner inside (spec
    /// §3.5). A centre outside the photograph is first moved to the photograph's centre: no scale about
    /// an outside point can bring a frame in.
    /// </summary>
    internal static RectD ShrinkToFit(SizeI oriented, double angle, RectD f)
    {
        if (FrameInside(oriented, angle, f))
            return f;
        var centre = new PointD(f.X + f.Width / 2, f.Y + f.Height / 2);
        if (!Inside(oriented, angle, centre))
        {
            var whole = Whole(oriented);
            centre = new PointD(whole.X + whole.Width / 2, whole.Y + whole.Height / 2);
        }
        var p0 = ToPhoto(oriented, angle, centre);
        double rad = -angle * Math.PI / 180.0;
        double cos = Math.Cos(rad),
            sin = Math.Sin(rad);
        double scale = 1;
        foreach (var (sx, sy) in new (double, double)[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
        {
            double hx = sx * f.Width / 2,
                hy = sy * f.Height / 2;
            double dx = cos * hx - sin * hy,
                dy = sin * hx + cos * hy;
            scale = Math.Min(scale, Limit(p0.X, dx, oriented.Width));
            scale = Math.Min(scale, Limit(p0.Y, dy, oriented.Height));
        }
        double w = f.Width * scale,
            h = f.Height * scale;
        return new RectD(centre.X - w / 2, centre.Y - h / 2, w, h);
    }

    // The largest s with 0 <= p0 + s*d <= extent.
    private static double Limit(double p0, double d, double extent) =>
        d > 0 ? (extent - p0) / d
        : d < 0 ? -p0 / d
        : double.PositiveInfinity;

    /// <summary>Moves the frame as far as the photograph allows, each axis on its own, so a frame
    /// pushed against one edge still slides along it.</summary>
    internal static RectD Move(SizeI oriented, double angle, RectD start, double dx, double dy)
    {
        if (!FrameInside(oriented, angle, start))
            return ShrinkToFit(oriented, angle, start with { X = start.X + dx, Y = start.Y + dy });
        var afterX = start with
        {
            X = start.X + Furthest(t => start with { X = start.X + dx * t }) * dx,
        };
        return afterX with
        {
            Y = afterX.Y + Furthest(t => afterX with { Y = afterX.Y + dy * t }) * dy,
        };

        double Furthest(Func<double, RectD> at)
        {
            if (FrameInside(oriented, angle, at(1)))
                return 1;
            double lo = 0,
                hi = 1;
            for (int i = 0; i < Halvings; i++)
            {
                double mid = (lo + hi) / 2;
                if (FrameInside(oriented, angle, at(mid)))
                    lo = mid;
                else
                    hi = mid;
            }
            return lo;
        }
    }

    internal static RectD Resize(
        SizeI oriented,
        double angle,
        RectD start,
        TransformHandleId handle,
        PointD delta,
        double? ratio
    )
    {
        var proposed = ResizeRaw(start, handle, delta, ratio);
        if (FrameInside(oriented, angle, proposed))
            return proposed;
        if (!FrameInside(oriented, angle, start))
            return ShrinkToFit(oriented, angle, proposed);
        double lo = 0,
            hi = 1;
        for (int i = 0; i < Halvings; i++)
        {
            double mid = (lo + hi) / 2;
            if (FrameInside(oriented, angle, Lerp(start, proposed, mid)))
                lo = mid;
            else
                hi = mid;
        }
        return Lerp(start, proposed, lo);
    }

    private static RectD Lerp(RectD a, RectD b, double t) =>
        new(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Width + (b.Width - a.Width) * t,
            a.Height + (b.Height - a.Height) * t
        );

    private static RectD ResizeRaw(RectD s, TransformHandleId handle, PointD d, double? ratio)
    {
        bool l =
            handle
            is TransformHandleId.TopLeft
                or TransformHandleId.Left
                or TransformHandleId.BottomLeft;
        bool r =
            handle
            is TransformHandleId.TopRight
                or TransformHandleId.Right
                or TransformHandleId.BottomRight;
        bool t =
            handle
            is TransformHandleId.TopLeft
                or TransformHandleId.Top
                or TransformHandleId.TopRight;
        bool b =
            handle
            is TransformHandleId.BottomLeft
                or TransformHandleId.Bottom
                or TransformHandleId.BottomRight;
        double left = s.X,
            top = s.Y,
            right = s.X + s.Width,
            bottom = s.Y + s.Height;
        if (l)
            left = Math.Min(left + d.X, right - 1);
        if (r)
            right = Math.Max(right + d.X, left + 1);
        if (t)
            top = Math.Min(top + d.Y, bottom - 1);
        if (b)
            bottom = Math.Max(bottom + d.Y, top + 1);
        double w = right - left,
            h = bottom - top;
        if (ratio is not { } k || k <= 0)
            return new RectD(left, top, w, h);
        if ((l || r) && (t || b))
        {
            if (Math.Abs(w - s.Width) / s.Width >= Math.Abs(h - s.Height) / s.Height)
                h = w / k;
            else
                w = h * k;
        }
        else if (l || r)
            h = w / k;
        else
            w = h * k;
        double x =
            l ? right - w
            : r ? left
            : s.X + s.Width / 2 - w / 2;
        double y =
            t ? bottom - h
            : b ? top
            : s.Y + s.Height / 2 - h / 2;
        return new RectD(x, y, w, h);
    }

    internal static RectD WithRatio(RectD f, double ratio)
    {
        double w = f.Width,
            h = f.Height;
        if (w / h > ratio)
            w = h * ratio;
        else
            h = w / ratio;
        return new RectD(f.X + (f.Width - w) / 2, f.Y + (f.Height - h) / 2, w, h);
    }

    /// <summary>Whole-pixel edges, each rounded toward the centre so snapping never pushes a frame
    /// that was inside the photograph out of it.</summary>
    internal static RectD SnapInward(RectD f)
    {
        double left = Math.Ceiling(f.X - Epsilon),
            top = Math.Ceiling(f.Y - Epsilon);
        double right = Math.Max(left + 1, Math.Floor(f.X + f.Width + Epsilon)),
            bottom = Math.Max(top + 1, Math.Floor(f.Y + f.Height + Epsilon));
        return new RectD(left, top, right - left, bottom - top);
    }

    /// <summary>The level tool: a line drawn along something that should be level or plumb turns the
    /// photograph by the negation of its angle, folded to the nearest horizontal or vertical.</summary>
    internal static double LevelAngle(double current, PointD a, PointD b)
    {
        double line = Math.Atan2(b.Y - a.Y, b.X - a.X) * 180.0 / Math.PI;
        double folded = line % 90;
        if (folded > 45)
            folded -= 90;
        else if (folded <= -45)
            folded += 90;
        return ClampAngle(current - folded);
    }

    /// <summary>Dragging outside the frame: the change in the pointer's angle about the frame centre,
    /// y-down, so dragging clockwise on screen turns the photograph clockwise.</summary>
    internal static double DragAngle(double start, PointD centre, PointD from, PointD to)
    {
        double a0 = Math.Atan2(from.Y - centre.Y, from.X - centre.X),
            a1 = Math.Atan2(to.Y - centre.Y, to.X - centre.X);
        double delta = (a1 - a0) * 180.0 / Math.PI;
        while (delta > 180)
            delta -= 360;
        while (delta <= -180)
            delta += 360;
        return ClampAngle(start + delta);
    }
}
