using System.Collections;
using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Transforms;

public enum TransformErrorReason
{
    NonInvertibleMatrix,
    DegenerateQuad,
    ScaleOutOfRange,
    TargetNotTransformable,
    EmptyTarget,
}

public sealed class InvalidTransformException(TransformErrorReason reason, string message) : ImagingException(message)
{
    public TransformErrorReason Reason { get; } = reason;
}

// 3×3 projective transform, h33 normalized to 1 by construction (Invert/operator* renormalize their
// result; a near-zero resulting h33 is left unnormalized rather than dividing by ~0).
public readonly record struct Homography(
    double H11,
    double H12,
    double H13,
    double H21,
    double H22,
    double H23,
    double H31,
    double H32,
    double H33
)
{
    private const double DeterminantEpsilon = 1e-12;
    private const double DenominatorEpsilon = 1e-12;

    public static Homography Identity => new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    public double Determinant => H11 * (H22 * H33 - H23 * H32) - H12 * (H21 * H33 - H23 * H31) + H13 * (H21 * H32 - H22 * H31);

    public PointD Project(PointD p)
    {
        double w = H31 * p.X + H32 * p.Y + H33;
        if (Math.Abs(w) < DenominatorEpsilon)
            throw new InvalidTransformException(
                TransformErrorReason.NonInvertibleMatrix,
                "Homography projection is undefined: the point maps to infinity (w ≈ 0)."
            );
        double invW = 1.0 / w;
        return new PointD((H11 * p.X + H12 * p.Y + H13) * invW, (H21 * p.X + H22 * p.Y + H23) * invW);
    }

    public Homography Invert()
    {
        double det = Determinant;
        if (Math.Abs(det) < DeterminantEpsilon)
            throw new InvalidTransformException(
                TransformErrorReason.NonInvertibleMatrix,
                "Homography is singular and cannot be inverted."
            );
        double invDet = 1.0 / det;
        return Normalize(
            new Homography(
                (H22 * H33 - H23 * H32) * invDet,
                (H13 * H32 - H12 * H33) * invDet,
                (H12 * H23 - H13 * H22) * invDet,
                (H23 * H31 - H21 * H33) * invDet,
                (H11 * H33 - H13 * H31) * invDet,
                (H13 * H21 - H11 * H23) * invDet,
                (H21 * H32 - H22 * H31) * invDet,
                (H12 * H31 - H11 * H32) * invDet,
                (H11 * H22 - H12 * H21) * invDet
            )
        );
    }

    public static Homography operator *(Homography a, Homography b) =>
        Normalize(
            new Homography(
                a.H11 * b.H11 + a.H12 * b.H21 + a.H13 * b.H31,
                a.H11 * b.H12 + a.H12 * b.H22 + a.H13 * b.H32,
                a.H11 * b.H13 + a.H12 * b.H23 + a.H13 * b.H33,
                a.H21 * b.H11 + a.H22 * b.H21 + a.H23 * b.H31,
                a.H21 * b.H12 + a.H22 * b.H22 + a.H23 * b.H32,
                a.H21 * b.H13 + a.H22 * b.H23 + a.H23 * b.H33,
                a.H31 * b.H11 + a.H32 * b.H21 + a.H33 * b.H31,
                a.H31 * b.H12 + a.H32 * b.H22 + a.H33 * b.H32,
                a.H31 * b.H13 + a.H32 * b.H23 + a.H33 * b.H33
            )
        );

    private static Homography Normalize(Homography h) =>
        Math.Abs(h.H33) < DeterminantEpsilon
            ? h
            : new Homography(
                h.H11 / h.H33,
                h.H12 / h.H33,
                h.H13 / h.H33,
                h.H21 / h.H33,
                h.H22 / h.H33,
                h.H23 / h.H33,
                h.H31 / h.H33,
                h.H32 / h.H33,
                1.0
            );
}

public readonly record struct QuadD(PointD TopLeft, PointD TopRight, PointD BottomRight, PointD BottomLeft) : IEnumerable<PointD>
{
    public IEnumerator<PointD> GetEnumerator()
    {
        yield return TopLeft;
        yield return TopRight;
        yield return BottomRight;
        yield return BottomLeft;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

// Pure geometry for app chrome (no pixel access; UI-safe per NFR-18, doc 08).
public static class TransformGeometry
{
    private const double CollinearEpsilonRelative = 1e-9;
    private const double PivotEpsilonRelative = 1e-9;
    private const double AngleZeroEpsilon = 1e-9;

    public static RectD GetContentBounds(DocumentRevision revision, ImmutableArray<LayerId> targets, ITextBackend? text)
    {
        ArgumentNullException.ThrowIfNull(revision);
        if (targets.IsDefaultOrEmpty)
            throw new InvalidTransformException(TransformErrorReason.EmptyTarget, "No transform targets were specified.");

        RectI union = default;
        bool any = false;
        foreach (var id in targets)
        {
            var node = revision.FindLayer(id);
            if (node is not null)
                AccumulateContentBounds(node, revision.Ppi, text, ref union, ref any);
        }
        if (!any)
            throw new InvalidTransformException(
                TransformErrorReason.EmptyTarget,
                "The transform targets resolve to no transformable content."
            );
        return new RectD(union.X, union.Y, union.Width, union.Height);
    }

    private static void AccumulateContentBounds(LayerNode node, double ppi, ITextBackend? text, ref RectI union, ref bool any)
    {
        switch (node)
        {
            case RasterLayer raster:
                var bounds = new RectI(raster.Offset.X, raster.Offset.Y, raster.Surface.Size.Width, raster.Surface.Size.Height);
                union = any ? RectI.Union(union, bounds) : bounds;
                any = true;
                break;
            case GroupLayer group:
                foreach (var child in group.Children)
                    AccumulateContentBounds(child, ppi, text, ref union, ref any);
                break;
            // Parametric carriers (T6 adapters): ink bounds from the content's own layout/geometry/placement,
            // so a text/shape/placed target gets a real handles box instead of the raster-only rejection.
            case TextLayer or ShapeLayer or PlacedLayer:
                if (ParametricInkBounds(node, ppi, text) is { } ink)
                    AccumulateRectD(ink, ref union, ref any);
                break;
        }
    }

    // Ink bounds of a parametric carrier in document space, or null for a node that has none (raster, group,
    // sourceless placed, or empty-ink text/shape). Text bounds come transform-free from the layout and are
    // mapped through the content transform here; a shape's bounds already include its transform; a placed
    // layer's are its source extent mapped through the placement. Shared by GetContentBounds (the
    // Free-Transform handles box) and LayerHitTest (bounds-hit auto-select).
    internal static RectD? ParametricInkBounds(LayerNode node, double ppi, ITextBackend? text)
    {
        switch (node)
        {
            case TextLayer textLayer when textLayer.Content.Text.Length > 0:
            {
                using var parametric = new TextParametricContent(textLayer.Content, ppi, text);
                var bounds = MapBounds(parametric.ContentBoundsDoc, textLayer.Content.Transform);
                return bounds.Width > 0 && bounds.Height > 0 ? bounds : null;
            }
            case ShapeLayer shape:
            {
                var bounds = new ShapeParametricContent(shape.Content).ContentBoundsDoc;
                return bounds.Width > 0 && bounds.Height > 0 ? bounds : null;
            }
            case PlacedLayer placed when placed.Content.Source is { } source:
            {
                var extent = new RectD(0, 0, source.Size.Width, source.Size.Height);
                var bounds = MapBounds(extent, placed.Content.Transform);
                return bounds.Width > 0 && bounds.Height > 0 ? bounds : null;
            }
            default:
                return null;
        }
    }

    private static void AccumulateRectD(RectD b, ref RectI union, ref bool any)
    {
        if (b.Width <= 0 || b.Height <= 0)
            return;
        var r = CoveringPixels(b);
        union = any ? RectI.Union(union, r) : r;
        any = true;
    }

    /// <summary>
    /// The whole pixels that bounds reach into by more than the rounding error of scaled coordinates, which alone
    /// would add a column to bounds that end at a whole pixel.
    /// </summary>
    internal static RectI CoveringPixels(RectD bounds)
    {
        const double Noise = 1e-6;
        int x = (int)Math.Floor(bounds.X + Noise),
            y = (int)Math.Floor(bounds.Y + Noise);
        return new RectI(
            x,
            y,
            Math.Max(1, (int)Math.Ceiling(bounds.X + bounds.Width - Noise) - x),
            Math.Max(1, (int)Math.Ceiling(bounds.Y + bounds.Height - Noise) - y)
        );
    }

    private static RectD MapBounds(RectD r, in Matrix3x2D m)
    {
        var p0 = m.Transform(new PointD(r.X, r.Y));
        var p1 = m.Transform(new PointD(r.X + r.Width, r.Y));
        var p2 = m.Transform(new PointD(r.X + r.Width, r.Y + r.Height));
        var p3 = m.Transform(new PointD(r.X, r.Y + r.Height));
        double minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        double minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        double maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        double maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>
    /// True for a strictly convex quad in either winding. A crossed (bow-tie) or concave quad solves to a
    /// homography whose horizon runs through the picture, which the preview and the commit both render as a
    /// torn image, so the app and the engine refuse it by this one rule.
    /// </summary>
    public static bool IsConvexQuad(in QuadD quad)
    {
        Span<PointD> p = [quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft];
        double scale = 0;
        foreach (var point in p)
            scale = Math.Max(scale, Math.Max(Math.Abs(point.X), Math.Abs(point.Y)));
        double epsilon = CollinearEpsilonRelative * Math.Max(1.0, scale * scale);
        int sign = 0;
        for (int i = 0; i < 4; i++)
        {
            var a = p[i];
            var b = p[(i + 1) % 4];
            var c = p[(i + 2) % 4];
            double cross = ((b.X - a.X) * (c.Y - b.Y)) - ((b.Y - a.Y) * (c.X - b.X));
            if (Math.Abs(cross) <= epsilon)
                return false;
            int s = Math.Sign(cross);
            if (sign != 0 && s != sign)
                return false;
            sign = s;
        }
        return true;
    }

    // DLT: 4 point correspondences give an exact 8×8 linear system for (h11..h32), h33 fixed to 1.
    // Gaussian elimination with partial pivoting; degeneracy (collinear points or a singular system)
    // is rejected before/during the solve rather than surfacing as a garbage projective result.
    public static Homography SolveHomography(in QuadD from, in QuadD to)
    {
        var src = new[] { from.TopLeft, from.TopRight, from.BottomRight, from.BottomLeft };
        var dst = new[] { to.TopLeft, to.TopRight, to.BottomRight, to.BottomLeft };

        if (HasThreeCollinearPoints(src) || HasThreeCollinearPoints(dst))
            throw new InvalidTransformException(
                TransformErrorReason.DegenerateQuad,
                "Homography solve requires no 3 points of either quad to be collinear."
            );

        // Hartley normalization: the raw DLT mixes O(1) translation columns with O(C^2) product
        // columns (C = coordinate magnitude), so the single global pivot floor below can't tell a
        // genuinely singular pivot from a legitimate O(1) one once C approaches the max canvas
        // size — a valid quad at C ~ 30000+ was falsely rejected as DegenerateQuad. Solving on
        // centroid-origin, mean-distance-sqrt(2) points keeps every column O(1) regardless of the
        // input scale; Invert()/operator* below then recover the original-space homography exactly.
        var fromNorm = NormalizationTransform(src);
        var toNorm = NormalizationTransform(dst);

        var a = new double[8, 8];
        var b = new double[8];
        for (int i = 0; i < 4; i++)
        {
            var sp = fromNorm.Project(src[i]);
            var dp = toNorm.Project(dst[i]);
            double x = sp.X,
                y = sp.Y,
                xp = dp.X,
                yp = dp.Y;
            int r0 = i * 2,
                r1 = i * 2 + 1;

            a[r0, 0] = x;
            a[r0, 1] = y;
            a[r0, 2] = 1;
            a[r0, 6] = -x * xp;
            a[r0, 7] = -y * xp;
            b[r0] = xp;

            a[r1, 3] = x;
            a[r1, 4] = y;
            a[r1, 5] = 1;
            a[r1, 6] = -x * yp;
            a[r1, 7] = -y * yp;
            b[r1] = yp;
        }

        var h = SolveLinearSystem(a, b);
        var hNorm = new Homography(h[0], h[1], h[2], h[3], h[4], h[5], h[6], h[7], 1.0);
        return toNorm.Invert() * hNorm * fromNorm;
    }

    // Similarity transform mapping a point set's centroid to the origin and scaling so the mean
    // distance from the origin is sqrt(2) (Hartley 1997). H31=H32=0 and H33=1 so Project always
    // has w=1 (no perspective divide risk) and Invert()'s determinant is scale^2 (never ~0 here,
    // since the collinearity/duplicate-point pre-check already excludes a zero-spread point set).
    private static Homography NormalizationTransform(PointD[] points)
    {
        double sumX = 0,
            sumY = 0;
        for (int i = 0; i < points.Length; i++)
        {
            sumX += points[i].X;
            sumY += points[i].Y;
        }
        double cx = sumX / points.Length;
        double cy = sumY / points.Length;

        double sumDist = 0;
        for (int i = 0; i < points.Length; i++)
        {
            double dx = points[i].X - cx,
                dy = points[i].Y - cy;
            sumDist += Math.Sqrt(dx * dx + dy * dy);
        }
        double meanDist = sumDist / points.Length;
        double scale = meanDist > 1e-12 ? Math.Sqrt(2.0) / meanDist : 1.0;

        return new Homography(scale, 0, -scale * cx, 0, scale, -scale * cy, 0, 0, 1.0);
    }

    private static bool HasThreeCollinearPoints(PointD[] points)
    {
        double minX = points[0].X,
            maxX = points[0].X,
            minY = points[0].Y,
            maxY = points[0].Y;
        for (int i = 1; i < points.Length; i++)
        {
            minX = Math.Min(minX, points[i].X);
            maxX = Math.Max(maxX, points[i].X);
            minY = Math.Min(minY, points[i].Y);
            maxY = Math.Max(maxY, points[i].Y);
        }
        double dx = maxX - minX,
            dy = maxY - minY;
        double epsilon = Math.Max(1e-12, (dx * dx + dy * dy) * CollinearEpsilonRelative);

        for (int i = 0; i < points.Length; i++)
        for (int j = i + 1; j < points.Length; j++)
        for (int k = j + 1; k < points.Length; k++)
        {
            double cross =
                (points[j].X - points[i].X) * (points[k].Y - points[i].Y)
                - (points[j].Y - points[i].Y) * (points[k].X - points[i].X);
            if (Math.Abs(cross) < epsilon)
                return true;
        }
        return false;
    }

    private static double[] SolveLinearSystem(double[,] a, double[] b)
    {
        int n = b.Length;
        double maxAbs = 0;
        for (int r = 0; r < n; r++)
        for (int c = 0; c < n; c++)
            maxAbs = Math.Max(maxAbs, Math.Abs(a[r, c]));
        double pivotFloor = Math.Max(1e-12, maxAbs * PivotEpsilonRelative);

        for (int col = 0; col < n; col++)
        {
            int pivotRow = col;
            double pivotMag = Math.Abs(a[col, col]);
            for (int row = col + 1; row < n; row++)
            {
                double mag = Math.Abs(a[row, col]);
                if (mag > pivotMag)
                {
                    pivotMag = mag;
                    pivotRow = row;
                }
            }
            if (pivotMag < pivotFloor)
                throw new InvalidTransformException(
                    TransformErrorReason.DegenerateQuad,
                    "Homography DLT system is singular for the given point correspondences."
                );
            if (pivotRow != col)
            {
                for (int k = 0; k < n; k++)
                    (a[col, k], a[pivotRow, k]) = (a[pivotRow, k], a[col, k]);
                (b[col], b[pivotRow]) = (b[pivotRow], b[col]);
            }
            for (int row = col + 1; row < n; row++)
            {
                double factor = a[row, col] / a[col, col];
                if (factor == 0)
                    continue;
                for (int k = col; k < n; k++)
                    a[row, k] -= factor * a[col, k];
                b[row] -= factor * b[col];
            }
        }

        var x = new double[n];
        for (int row = n - 1; row >= 0; row--)
        {
            double sum = b[row];
            for (int k = row + 1; k < n; k++)
                sum -= a[row, k] * x[k];
            x[row] = sum / a[row, row];
        }
        return x;
    }

    // Largest axis-aligned rectangle inscribed in the canvas rotated by angleRadians about its own
    // center, returned centered in that rotated bounds (doc 08 §Straighten auto-crop). The
    // unconstrained case (aspectRatio null) is the classic two-case rotated-rect formula (does the
    // optimum touch only the long sides, or all four sides); the fixed-aspect case reduces to picking
    // whichever of the two canvas-edge constraints binds first.
    public static RectD LargestInscribedRect(SizeD canvas, double angleRadians, double? aspectRatio)
    {
        if (aspectRatio is <= 0)
            throw new ArgumentOutOfRangeException(nameof(aspectRatio), aspectRatio, "Aspect ratio must be positive.");

        double w = canvas.Width,
            h = canvas.Height;
        double cx = w / 2.0,
            cy = h / 2.0;

        double theta = NormalizeAngle(angleRadians);
        if (theta < AngleZeroEpsilon)
        {
            bool aspectAlreadyMatchesCanvas = aspectRatio is double ratio && Math.Abs(w / h - ratio) < 1e-9;
            if (aspectRatio is null || aspectAlreadyMatchesCanvas)
                return new RectD(0, 0, w, h);
        }

        double sin = Math.Sin(theta),
            cos = Math.Cos(theta);
        double rectW,
            rectH;

        if (aspectRatio is double r)
        {
            double boundFromWidth = w / (2.0 * (r * cos + sin));
            double boundFromHeight = h / (2.0 * (r * sin + cos));
            double halfH = Math.Min(boundFromWidth, boundFromHeight);
            rectW = 2.0 * r * halfH;
            rectH = 2.0 * halfH;
        }
        else
        {
            bool widthIsLonger = w >= h;
            double longSide = widthIsLonger ? w : h;
            double shortSide = widthIsLonger ? h : w;

            if (shortSide <= 2.0 * sin * cos * longSide || Math.Abs(sin - cos) < 1e-10)
            {
                double x = 0.5 * shortSide;
                if (widthIsLonger)
                {
                    rectW = x / sin;
                    rectH = x / cos;
                }
                else
                {
                    rectW = x / cos;
                    rectH = x / sin;
                }
            }
            else
            {
                double cos2 = cos * cos - sin * sin;
                rectW = (w * cos - h * sin) / cos2;
                rectH = (h * cos - w * sin) / cos2;
            }
        }

        return new RectD(cx - rectW / 2.0, cy - rectH / 2.0, rectW, rectH);
    }

    // Rotation symmetry: ±θ, and θ vs π−θ, all inscribe the same rectangle in a rotated rectangle, so
    // fold everything into [0, π/2].
    private static double NormalizeAngle(double angleRadians)
    {
        double a = Math.Abs(angleRadians) % Math.PI;
        return a > Math.PI / 2.0 ? Math.PI - a : a;
    }

    // Forward source→destination corner map. Pattern-matches on the concrete model; the Perspective case
    // (X9) slots in as one more arm without touching the quad-assembly logic.
    public static QuadD MapQuad(in TransformModel model, in RectD sourceBounds)
    {
        var topLeft = new PointD(sourceBounds.X, sourceBounds.Y);
        var topRight = new PointD(sourceBounds.X + sourceBounds.Width, sourceBounds.Y);
        var bottomRight = new PointD(sourceBounds.X + sourceBounds.Width, sourceBounds.Y + sourceBounds.Height);
        var bottomLeft = new PointD(sourceBounds.X, sourceBounds.Y + sourceBounds.Height);
        return new QuadD(
            MapCorner(model, topLeft),
            MapCorner(model, topRight),
            MapCorner(model, bottomRight),
            MapCorner(model, bottomLeft)
        );
    }

    private static PointD MapCorner(TransformModel model, PointD point) =>
        model switch
        {
            AffineTransform affine => affine.Matrix.Transform(point),
            PerspectiveTransform perspective => perspective.Map(point),
            _ => throw new NotSupportedException($"MapQuad does not yet support transform model '{model.GetType().Name}'."),
        };
}
