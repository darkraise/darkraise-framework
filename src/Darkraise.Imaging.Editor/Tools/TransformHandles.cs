using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Tools;

public enum TransformHandleId
{
    None,
    TopLeft,
    Top,
    TopRight,
    Right,
    BottomRight,
    Bottom,
    BottomLeft,
    Left,

    /// <summary>Outside a corner: rotates about the bounds centre rather than scaling.</summary>
    Rotate,
}

/// <summary>
/// Free-Transform handle geometry (FR-XFRM-05), kept pure — no drawing context, no document, no session
/// — so every modifier case is assertable on its own. The controller that drives it does the plumbing;
/// this does the arithmetic.
/// </summary>
public static class TransformHandles
{
    /// <summary>Rotation is picked up beyond this many DOCUMENT pixels outside a corner.</summary>
    public const double RotateBandDoc = 12.0;

    public static readonly TransformHandleId[] Scaling =
    [
        TransformHandleId.TopLeft,
        TransformHandleId.Top,
        TransformHandleId.TopRight,
        TransformHandleId.Right,
        TransformHandleId.BottomRight,
        TransformHandleId.Bottom,
        TransformHandleId.BottomLeft,
        TransformHandleId.Left,
    ];

    /// <summary>The four edge handles: the only ones with a single edge to shear along under Ctrl.</summary>
    public static readonly IReadOnlyList<TransformHandleId> Skew =
    [
        TransformHandleId.Top,
        TransformHandleId.Right,
        TransformHandleId.Bottom,
        TransformHandleId.Left,
    ];

    /// <summary>The eight scaling handles' centres, in document space.</summary>
    public static IReadOnlyDictionary<TransformHandleId, PointD> Positions(RectD bounds)
    {
        double x0 = bounds.X,
            x1 = bounds.X + (bounds.Width / 2),
            x2 = bounds.X + bounds.Width;
        double y0 = bounds.Y,
            y1 = bounds.Y + (bounds.Height / 2),
            y2 = bounds.Y + bounds.Height;
        return new Dictionary<TransformHandleId, PointD>
        {
            [TransformHandleId.TopLeft] = new(x0, y0),
            [TransformHandleId.Top] = new(x1, y0),
            [TransformHandleId.TopRight] = new(x2, y0),
            [TransformHandleId.Right] = new(x2, y1),
            [TransformHandleId.BottomRight] = new(x2, y2),
            [TransformHandleId.Bottom] = new(x1, y2),
            [TransformHandleId.BottomLeft] = new(x0, y2),
            [TransformHandleId.Left] = new(x0, y1),
        };
    }

    /// <summary>
    /// Which handle a document point grabs. A point within <paramref name="toleranceDoc"/> of a handle
    /// centre takes that handle; a point outside the bounds but within the rotation band beyond a corner
    /// rotates; anything else is <see cref="TransformHandleId.None"/>.
    /// </summary>
    public static TransformHandleId HitTest(RectD bounds, PointD documentPoint, double toleranceDoc) =>
        HitTest(Corners(bounds), documentPoint, toleranceDoc);

    /// <summary>
    /// The affine matrix a drag of <paramref name="handle"/> from <paramref name="from"/> to
    /// <paramref name="to"/> produces, relative to <paramref name="source"/>.
    ///
    /// <para>
    /// Built as translate(fixed) · scale · translate(−fixed): the fixed point is the opposite corner or
    /// edge midpoint, or the bounds centre when Alt is held. Shift constrains the aspect by taking the
    /// larger of the two factors, and snaps a rotation to 15°. Ctrl on an edge shears along that edge
    /// instead of scaling; it has no effect on a corner or on the rotate band.
    /// </para>
    /// </summary>
    public static Matrix3x2D MatrixFor(RectD source, TransformHandleId handle, PointD from, PointD to, KeyModifiers modifiers)
    {
        if (handle is TransformHandleId.None)
            return Matrix3x2D.Identity;

        var centre = new PointD(source.X + (source.Width / 2), source.Y + (source.Height / 2));

        if (handle is TransformHandleId.Rotate)
        {
            double angle = Angle(centre, to) - Angle(centre, from);
            if ((modifiers & KeyModifiers.Shift) != 0)
                angle = SnapRotation(angle * 180.0 / Math.PI) * Math.PI / 180.0;
            return Matrix3x2D.Rotation(angle, centre);
        }

        bool alt = (modifiers & KeyModifiers.Alt) != 0;
        var fixedPoint = alt ? centre : OppositeOf(source, handle);

        // A corner has no single edge to shear along, so Ctrl+corner falls through to the ordinary
        // scale below, unaffected. Shift has no meaning for a skew either — it already only constrains
        // a corner's aspect (below), so it stays a no-op here too; neither is special-cased.
        if ((modifiers & KeyModifiers.Ctrl) != 0 && IsEdge(handle))
            return SkewFor(handle, from, to, fixedPoint);

        double denominatorX = from.X - fixedPoint.X;
        double denominatorY = from.Y - fixedPoint.Y;
        // A zero denominator is a handle that does not move on that axis (an edge midpoint) or a
        // degenerate source; leaving the factor at 1 is what makes an edge handle scale one axis only.
        double sx = Math.Abs(denominatorX) < 1e-9 ? 1.0 : (to.X - fixedPoint.X) / denominatorX;
        double sy = Math.Abs(denominatorY) < 1e-9 ? 1.0 : (to.Y - fixedPoint.Y) / denominatorY;

        if ((modifiers & KeyModifiers.Shift) != 0 && IsCorner(handle))
        {
            double factor = Math.Max(Math.Abs(sx), Math.Abs(sy));
            sx = factor * (sx < 0 ? -1 : 1);
            sy = factor * (sy < 0 ? -1 : 1);
        }

        return Matrix3x2D.Scale(sx, sy, fixedPoint);
    }

    /// <summary>Shift snaps rotation to 15° increments (FR-XFRM-05), in degrees.</summary>
    public static double SnapRotation(double degrees) => Math.Round(degrees / 15.0) * 15.0;

    private static bool IsEdge(TransformHandleId handle) =>
        handle is TransformHandleId.Top or TransformHandleId.Right or TransformHandleId.Bottom or TransformHandleId.Left;

    /// <summary>
    /// The Ctrl+edge shear: the dragged edge slides along its own line by the drag distance while
    /// <paramref name="fixedPoint"/> stays put. Top/Bottom slide horizontally (their own y is
    /// unchanged); Left/Right slide vertically (their own x is unchanged) — so exactly one of the two
    /// shear components below is ever non-zero.
    /// </summary>
    private static Matrix3x2D SkewFor(TransformHandleId handle, PointD from, PointD to, PointD fixedPoint)
    {
        bool horizontal = handle is TransformHandleId.Top or TransformHandleId.Bottom;
        double denominator = horizontal ? from.Y - fixedPoint.Y : from.X - fixedPoint.X;
        if (Math.Abs(denominator) < 1e-9)
            return Matrix3x2D.Identity;

        return horizontal
            ? ShearAbout((to.X - from.X) / denominator, 0, fixedPoint)
            : ShearAbout(0, (to.Y - from.Y) / denominator, fixedPoint);
    }

    /// <summary>
    /// A shear fixed at <paramref name="fixedPoint"/> rather than the origin — the same
    /// translate-shear-translate shape as <see cref="Matrix3x2D.Scale(double, double, PointD)"/>, but
    /// built from the positional constructor because <see cref="Matrix3x2D"/> (an engine primitive) has
    /// no shear factory of its own.
    /// </summary>
    private static Matrix3x2D ShearAbout(double m12, double m21, PointD fixedPoint) =>
        Matrix3x2D.Translation(fixedPoint.X, fixedPoint.Y)
        * new Matrix3x2D(1, m12, m21, 1, 0, 0)
        * Matrix3x2D.Translation(-fixedPoint.X, -fixedPoint.Y);

    /// <summary>The point a drag of <paramref name="handle"/> holds still: the opposite corner, or the opposite edge.</summary>
    private static PointD OppositeOf(RectD b, TransformHandleId handle)
    {
        double x0 = b.X,
            x1 = b.X + (b.Width / 2),
            x2 = b.X + b.Width;
        double y0 = b.Y,
            y1 = b.Y + (b.Height / 2),
            y2 = b.Y + b.Height;
        return handle switch
        {
            TransformHandleId.TopLeft => new PointD(x2, y2),
            TransformHandleId.Top => new PointD(x1, y2),
            TransformHandleId.TopRight => new PointD(x0, y2),
            TransformHandleId.Right => new PointD(x0, y1),
            TransformHandleId.BottomRight => new PointD(x0, y0),
            TransformHandleId.Bottom => new PointD(x1, y0),
            TransformHandleId.BottomLeft => new PointD(x2, y0),
            TransformHandleId.Left => new PointD(x2, y1),
            _ => new PointD(x1, y1),
        };
    }

    public static QuadD Corners(RectD b) =>
        new(
            new PointD(b.X, b.Y),
            new PointD(b.X + b.Width, b.Y),
            new PointD(b.X + b.Width, b.Y + b.Height),
            new PointD(b.X, b.Y + b.Height)
        );

    public static QuadD Apply(in Matrix3x2D m, in QuadD q) =>
        new(m.Transform(q.TopLeft), m.Transform(q.TopRight), m.Transform(q.BottomRight), m.Transform(q.BottomLeft));

    public static RectD BoundsOf(in QuadD q)
    {
        double minX = Math.Min(Math.Min(q.TopLeft.X, q.TopRight.X), Math.Min(q.BottomRight.X, q.BottomLeft.X));
        double minY = Math.Min(Math.Min(q.TopLeft.Y, q.TopRight.Y), Math.Min(q.BottomRight.Y, q.BottomLeft.Y));
        double maxX = Math.Max(Math.Max(q.TopLeft.X, q.TopRight.X), Math.Max(q.BottomRight.X, q.BottomLeft.X));
        double maxY = Math.Max(Math.Max(q.TopLeft.Y, q.TopRight.Y), Math.Max(q.BottomRight.Y, q.BottomLeft.Y));
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>The eight handles on a quad: its corners and the midpoints of its edges.</summary>
    public static IReadOnlyDictionary<TransformHandleId, PointD> Positions(in QuadD q) =>
        new Dictionary<TransformHandleId, PointD>
        {
            [TransformHandleId.TopLeft] = q.TopLeft,
            [TransformHandleId.Top] = Mid(q.TopLeft, q.TopRight),
            [TransformHandleId.TopRight] = q.TopRight,
            [TransformHandleId.Right] = Mid(q.TopRight, q.BottomRight),
            [TransformHandleId.BottomRight] = q.BottomRight,
            [TransformHandleId.Bottom] = Mid(q.BottomRight, q.BottomLeft),
            [TransformHandleId.BottomLeft] = q.BottomLeft,
            [TransformHandleId.Left] = Mid(q.BottomLeft, q.TopLeft),
        };

    /// <summary>As <see cref="HitTest(RectD, PointD, double)"/>, against a transformed frame.</summary>
    public static TransformHandleId HitTest(in QuadD quad, PointD documentPoint, double toleranceDoc)
    {
        var best = TransformHandleId.None;
        double bestDistance = double.MaxValue;
        foreach (var (id, centre) in Positions(quad))
        {
            double distance = Distance(centre, documentPoint);
            if (distance <= toleranceDoc && distance < bestDistance)
            {
                best = id;
                bestDistance = distance;
            }
        }
        if (best != TransformHandleId.None)
            return best;

        // Rotation lives in a band just OUTSIDE each corner, which is where Photoshop puts it and where
        // a pointer that missed the corner handle naturally ends up.
        foreach (var corner in quad)
        {
            double distance = Distance(corner, documentPoint);
            if (distance > toleranceDoc && distance <= toleranceDoc + RotateBandDoc)
                return TransformHandleId.Rotate;
        }
        return TransformHandleId.None;
    }

    /// <summary>Ctrl+corner, or a corner in Distort mode: that corner follows the pointer and nothing else moves.</summary>
    public static QuadD Distort(in QuadD q, TransformHandleId corner, PointD delta) =>
        corner switch
        {
            TransformHandleId.TopLeft => q with { TopLeft = Add(q.TopLeft, delta) },
            TransformHandleId.TopRight => q with { TopRight = Add(q.TopRight, delta) },
            TransformHandleId.BottomRight => q with { BottomRight = Add(q.BottomRight, delta) },
            TransformHandleId.BottomLeft => q with { BottomLeft = Add(q.BottomLeft, delta) },
            _ => q,
        };

    /// <summary>
    /// Ctrl+Alt+Shift+corner, or a corner in Perspective mode: the corner moves along the given axis, and its
    /// neighbour across that edge moves the opposite way, so the edge pinches or spreads symmetrically, the
    /// trapezoid of a perspective pull. The drag's component across the axis is dropped.
    /// </summary>
    public static QuadD Perspective(in QuadD q, TransformHandleId corner, PointD delta, bool horizontal)
    {
        var along = horizontal ? new PointD(delta.X, 0) : new PointD(0, delta.Y);
        var back = new PointD(-along.X, -along.Y);
        return (corner, horizontal) switch
        {
            (TransformHandleId.TopLeft, true) => q with { TopLeft = Add(q.TopLeft, along), TopRight = Add(q.TopRight, back) },
            (TransformHandleId.TopRight, true) => q with { TopRight = Add(q.TopRight, along), TopLeft = Add(q.TopLeft, back) },
            (TransformHandleId.BottomRight, true) => q with
            {
                BottomRight = Add(q.BottomRight, along),
                BottomLeft = Add(q.BottomLeft, back),
            },
            (TransformHandleId.BottomLeft, true) => q with
            {
                BottomLeft = Add(q.BottomLeft, along),
                BottomRight = Add(q.BottomRight, back),
            },
            (TransformHandleId.TopLeft, false) => q with
            {
                TopLeft = Add(q.TopLeft, along),
                BottomLeft = Add(q.BottomLeft, back),
            },
            (TransformHandleId.BottomLeft, false) => q with
            {
                BottomLeft = Add(q.BottomLeft, along),
                TopLeft = Add(q.TopLeft, back),
            },
            (TransformHandleId.TopRight, false) => q with
            {
                TopRight = Add(q.TopRight, along),
                BottomRight = Add(q.BottomRight, back),
            },
            (TransformHandleId.BottomRight, false) => q with
            {
                BottomRight = Add(q.BottomRight, along),
                TopRight = Add(q.TopRight, back),
            },
            _ => q,
        };
    }

    /// <summary>
    /// Any other drag on a quad frame: the same scale, skew or rotation <see cref="MatrixFor"/> gives for the
    /// quad's bounding box, applied to all four corners.
    /// </summary>
    public static QuadD AffineDrag(in QuadD grabbed, TransformHandleId handle, PointD from, PointD to, KeyModifiers modifiers) =>
        Apply(MatrixFor(BoundsOf(grabbed), handle, from, to, modifiers), grabbed);

    /// <summary>Whether <paramref name="point"/> lies inside <paramref name="quad"/>, by the even-odd crossing rule.</summary>
    public static bool Contains(in QuadD quad, PointD point)
    {
        Span<PointD> corners = [quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft];
        bool inside = false;
        for (int i = 0, j = corners.Length - 1; i < corners.Length; j = i++)
        {
            var a = corners[i];
            var b = corners[j];
            if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < ((b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) + a.X)
                inside = !inside;
        }
        return inside;
    }

    public static bool IsCorner(TransformHandleId handle) =>
        handle
            is TransformHandleId.TopLeft
                or TransformHandleId.TopRight
                or TransformHandleId.BottomRight
                or TransformHandleId.BottomLeft;

    private static PointD Mid(PointD a, PointD b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private static PointD Add(PointD a, PointD d) => new(a.X + d.X, a.Y + d.Y);

    private static double Distance(PointD a, PointD b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private static double Angle(PointD centre, PointD point) => Math.Atan2(point.Y - centre.Y, point.X - centre.X);

    // Scale and rotation are deliberately left to Matrix3x2D's own Scale(sx, sy, centre) and
    // Rotation(radians, centre) factories rather than assembled here: the type's column-vector
    // convention (Transform is M11*x + M12*y + Tx) is not the one a hand-rolled rotation naturally lands
    // on, and a transposed matrix would rotate the right amount in the wrong direction. Shear has no
    // such factory to defer to (Matrix3x2D is an engine primitive; adding one would be an engine change
    // for an app-only gesture), so ShearAbout above hand-builds it against that same column-vector
    // convention instead.
}
