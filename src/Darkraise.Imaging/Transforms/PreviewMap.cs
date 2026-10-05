using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Transforms;

/// <summary>
/// The map a live transform preview samples through: document point to document point, affine or projective.
/// A preview reads every output pixel backward, so the inverse is what the compositor uses; the forward map
/// only sizes the region the preview dirties.
/// </summary>
internal readonly struct PreviewMap
{
    private const double HorizonEpsilon = 1e-9;

    private readonly Matrix3x2D _forward;
    private readonly Matrix3x2D _inverse;
    private readonly Homography _forwardH;
    private readonly Homography _inverseH;

    private PreviewMap(
        bool perspective,
        Matrix3x2D forward,
        Matrix3x2D inverse,
        Homography forwardH,
        Homography inverseH
    )
    {
        IsPerspective = perspective;
        _forward = forward;
        _inverse = inverse;
        _forwardH = forwardH;
        _inverseH = inverseH;
    }

    internal bool IsPerspective { get; }

    internal Matrix3x2D AffineForward => _forward;

    internal static PreviewMap Affine(in Matrix3x2D forward) =>
        new(false, forward, forward.Invert(), default, default);

    internal static PreviewMap Perspective(in Homography forward) =>
        new(true, default, default, forward, forward.Invert());

    /// <summary>False on the projective map's horizon, where the source point is at infinity.</summary>
    internal bool TryInverse(PointD dest, out PointD source)
    {
        if (!IsPerspective)
        {
            source = _inverse.Transform(dest);
            return true;
        }
        var h = _inverseH;
        double w = (h.H31 * dest.X) + (h.H32 * dest.Y) + h.H33;
        if (Math.Abs(w) < HorizonEpsilon)
        {
            source = default;
            return false;
        }
        double invW = 1.0 / w;
        source = new PointD(
            ((h.H11 * dest.X) + (h.H12 * dest.Y) + h.H13) * invW,
            ((h.H21 * dest.X) + (h.H22 * dest.Y) + h.H23) * invW
        );
        return true;
    }

    /// <summary>
    /// The canvas pixels the moved source can reach: the bounds of its four mapped corners, clamped to the
    /// canvas. A projective map whose horizon crosses the source sends part of it to infinity, and the only
    /// honest bound for that is the whole canvas.
    /// </summary>
    internal RectI MappedRegion(RectD source, SizeI canvas)
    {
        var whole = new RectI(0, 0, canvas.Width, canvas.Height);
        Span<PointD> corners =
        [
            new(source.X, source.Y),
            new(source.X + source.Width, source.Y),
            new(source.X + source.Width, source.Y + source.Height),
            new(source.X, source.Y + source.Height),
        ];
        double minX = double.MaxValue,
            minY = double.MaxValue,
            maxX = double.MinValue,
            maxY = double.MinValue;
        double sign = 0;
        foreach (var c in corners)
        {
            PointD p;
            if (IsPerspective)
            {
                double w = (_forwardH.H31 * c.X) + (_forwardH.H32 * c.Y) + _forwardH.H33;
                // A corner past the horizon, or corners on both sides of it, means the image of the source
                // is unbounded; so does a corner right on it.
                if (Math.Abs(w) < HorizonEpsilon || (sign != 0 && Math.Sign(w) != sign))
                    return whole;
                sign = Math.Sign(w);
                p = _forwardH.Project(c);
            }
            else
            {
                p = _forward.Transform(c);
            }
            minX = Math.Min(minX, p.X);
            minY = Math.Min(minY, p.Y);
            maxX = Math.Max(maxX, p.X);
            maxY = Math.Max(maxY, p.Y);
        }
        int x0 = (int)Math.Floor(minX),
            y0 = (int)Math.Floor(minY);
        int x1 = (int)Math.Ceiling(maxX),
            y1 = (int)Math.Ceiling(maxY);
        return RectI.Intersect(new RectI(x0, y0, x1 - x0, y1 - y0), whole);
    }
}
