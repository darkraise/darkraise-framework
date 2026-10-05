using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms;

// The Perspective TransformModel case (doc 08 §Distort & Perspective, task X9). Holds one projective map;
// Map/Inverse mirror AffineTransform's surface (a model's Map applies its own matrix; Inverse() returns the
// dest→source model). The projective divide is guarded: a point on the map's horizon line (w ≈ 0) maps to
// infinity and is reported as out-of-source rather than producing NaN/overflow.
internal sealed record PerspectiveTransform(Homography Homography) : TransformModel
{
    private const double HorizonEpsilon = 1e-9;

    internal override TransformModel Inverse() => new PerspectiveTransform(Homography.Invert());

    // Forward apply of this model's homography. Used by the corner-mapping/preview paths (finite quads);
    // the per-pixel sampler uses TryProject so a horizon crossing drops the pixel instead of throwing.
    internal override PointD Map(PointD point) => Homography.Project(point);

    // Position-independent base value (Jacobian at the dest origin). The homography's true local scale is
    // position-dependent, so the resampler re-queries SourceAxisScaleAt per tile; this exists only to
    // satisfy the abstract surface and is never used to size the projective kernel.
    internal override (double X, double Y) SourceAxisScale() =>
        HomographySampler.JacobianAxes(Homography, new PointD(0, 0));

    // The per-tile Jacobian query (doc 08 X9): local source-per-dest axis spans at a specific dest point,
    // the column norms of ∂source/∂dest. HomographySampler evaluates this at each tile center to widen the
    // minification kernel exactly as AffineTransform's constant SourceAxisScale does for the affine path.
    internal (double X, double Y) SourceAxisScaleAt(PointD destPoint) =>
        HomographySampler.JacobianAxes(Homography, destPoint);

    internal override bool IsPureAxisAlignedScale() => false;

    // s = H·d with a guarded perspective divide. Returns false when the point lies on the map's horizon
    // (denominator ≈ 0), i.e. it maps to infinity — the caller treats that as transparent/out-of-source.
    internal bool TryProject(PointD d, out PointD source)
    {
        double w = Homography.H31 * d.X + Homography.H32 * d.Y + Homography.H33;
        if (Math.Abs(w) < HorizonEpsilon)
        {
            source = default;
            return false;
        }
        double invW = 1.0 / w;
        source = new PointD(
            (Homography.H11 * d.X + Homography.H12 * d.Y + Homography.H13) * invW,
            (Homography.H21 * d.X + Homography.H22 * d.Y + Homography.H23) * invW
        );
        return true;
    }
}

// The projective arm of the X1 inverse-mapping resampler (doc 08 §Distort & Perspective). It reuses the
// shared Resampler primitives (SourceTileCache, premultiplied accumulate, Resolve, tile writer) and differs
// from the affine direct path in exactly two ways: source coordinates come from H⁻¹·d with a horizon guard,
// and the minification kernel is widened by a per-tile Jacobian estimate (re-queried at each tile center,
// since a homography's local scale varies with position where an affine's is constant).
internal static class HomographySampler
{
    private const double HorizonEpsilon = 1e-9;

    // Upper bound on the per-tile kernel-widening scale. The horizon line can cross the dest rect even when
    // every projected source corner is finite (an extreme or self-intersecting quad); a tile centre near it
    // yields an arbitrarily large Jacobian, and an unclamped scale would size an arbitrarily large weight
    // array. Beyond this bound the footprint already spans more source than any layer holds, so clamping
    // changes nothing visually while keeping allocation and per-pixel cost bounded.
    private const double MaxAxisScale = 512.0;

    // Analytic Jacobian of the projective map s(d) = (nx/w, ny/w), where
    //   w  = H31·u + H32·v + H33,  nx = H11·u + H12·v + H13,  ny = H21·u + H22·v + H23.
    // The quotient rule gives the four partials over a common w² denominator:
    //   ∂x/∂u = (H11·w − nx·H31)/w²   ∂x/∂v = (H12·w − nx·H32)/w²
    //   ∂y/∂u = (H21·w − ny·H31)/w²   ∂y/∂v = (H22·w − ny·H32)/w²
    // The returned axes are the column norms |∂s/∂u| and |∂s/∂v| — the source-space length each unit step
    // along a dest axis spans — matching AffineTransform.SourceAxisScale's column-norm convention. On the
    // horizon (w ≈ 0) the scale is unbounded, so (1,1) is returned rather than sizing a kernel from a
    // blow-up (per-pixel sampling drops those pixels via TryProject anyway).
    internal static (double X, double Y) JacobianAxes(in Homography h, PointD at)
    {
        double w = h.H31 * at.X + h.H32 * at.Y + h.H33;
        if (Math.Abs(w) < HorizonEpsilon)
            return (1.0, 1.0);
        double nx = h.H11 * at.X + h.H12 * at.Y + h.H13;
        double ny = h.H21 * at.X + h.H22 * at.Y + h.H23;
        double invW2 = 1.0 / (w * w);
        double dxdu = (h.H11 * w - nx * h.H31) * invW2;
        double dxdv = (h.H12 * w - nx * h.H32) * invW2;
        double dydu = (h.H21 * w - ny * h.H31) * invW2;
        double dydv = (h.H22 * w - ny * h.H32) * invW2;
        return (Math.Sqrt(dxdu * dxdu + dydu * dydu), Math.Sqrt(dxdv * dxdv + dydv * dydv));
    }

    internal static void ResamplePerspective(
        Resampler.SourceTileCache src,
        PerspectiveTransform inverse,
        ResampleFilter filter,
        RectI destBounds,
        TileSurface dest,
        SurfaceWriter writer,
        int maxVal,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        double invMax = 1.0 / maxVal;
        double scaleX = 1.0,
            scaleY = 1.0;
        double[] wx = [],
            wy = [];

        void OnTileBegin(int baseX, int baseY, int cols, int rows)
        {
            var center = new PointD(
                destBounds.X + baseX + cols / 2.0,
                destBounds.Y + baseY + rows / 2.0
            );
            var (axisX, axisY) = inverse.SourceAxisScaleAt(center);
            scaleX = Math.Min(MaxAxisScale, Math.Max(1.0, axisX));
            scaleY = Math.Min(MaxAxisScale, Math.Max(1.0, axisY));
            wx = new double[Resampler.MaxCount(filter, scaleX)];
            wy = new double[Resampler.MaxCount(filter, scaleY)];
        }

        Resampler.PixelSampler sampler = (dx, dy) =>
        {
            if (
                !inverse.TryProject(
                    new PointD(destBounds.X + dx + 0.5, destBounds.Y + dy + 0.5),
                    out var sp
                )
            )
                return (0, 0, 0, 0); // horizon crossing → maps to infinity → transparent

            if (filter == ResampleFilter.Nearest)
            {
                int nx = (int)Math.Floor(sp.X),
                    ny = (int)Math.Floor(sp.Y);
                return src.TryRead(nx, ny, out int r, out int g, out int b, out int a)
                    ? (r, g, b, a)
                    : (0, 0, 0, 0);
            }

            var (sx0, cntX) = ResampleKernels.BuildWeights(filter, sp.X - 0.5, scaleX, wx);
            var (sy0, cntY) = ResampleKernels.BuildWeights(filter, sp.Y - 0.5, scaleY, wy);
            double accR = 0,
                accG = 0,
                accB = 0,
                accA = 0;
            for (int j = 0; j < cntY; j++)
            {
                int iy = sy0 + j;
                double wyj = wy[j];
                for (int i = 0; i < cntX; i++)
                {
                    if (!src.TryRead(sx0 + i, iy, out int r, out int g, out int b, out int a))
                        continue;
                    double w = wyj * wx[i];
                    double an = a * invMax;
                    accR += w * r * an;
                    accG += w * g * an;
                    accB += w * b * an;
                    accA += w * a;
                }
            }
            return Resampler.Resolve(accR, accG, accB, accA, maxVal);
        };
        Resampler.WriteTiles(writer, dest, sampler, progress, ct, OnTileBegin);
    }
}
