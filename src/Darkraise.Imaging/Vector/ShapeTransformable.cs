using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;

namespace Darkraise.Imaging.Vector;

// Free-Transform adapter math for vector shapes (doc 07 §Transform adapter). An affine BAKES into the shape.
// A positive axis-aligned scale+translate folds losslessly into the geometry parameters so the shape stays
// crisp and re-editable (D25); a uniform similarity additionally scales corner radius, stroke width, and the
// dash pattern. Any residual rotation, shear, reflection, or a non-uniform scale that a rounded/stroked shape
// cannot represent with scalar parameters composes into ShapeContent.Transform instead (parameters
// untouched) — the fold and the compose render bit-identically, so the choice only affects editability. A
// projective/mesh map is rejected so the caller offers a rasterize.
internal static class ShapeTransformable
{
    private const double Eps = 1e-9;

    internal static bool TryBake(
        ShapeContent content,
        in TransformModel model,
        [NotNullWhen(true)] out ITransformableContent? transformed
    )
    {
        if (model is not AffineTransform affine)
        {
            transformed = null; // homography/warp: only affines bake into a shape
            return false;
        }
        // The whole new geometry→canvas map: the content's existing transform applies first, then the affine.
        var combined = affine.Matrix * content.Transform;
        transformed = TryFold(content, combined, out var folded)
            ? folded
            : content with
            {
                Transform = combined,
            }; // compose the residual; parameters unchanged
        return true;
    }

    // Folds `m` (the whole new map) into the geometry parameters when it is a positive axis-aligned
    // scale+translate AND the fold is lossless for this geometry, leaving Transform at Identity. Returns
    // false to signal "compose the full matrix instead": rotation/shear/reflection, or a non-uniform scale a
    // rounded-corner or stroked shape cannot fold into scalar parameters.
    private static bool TryFold(ShapeContent content, in Matrix3x2D m, out ShapeContent folded)
    {
        folded = content;
        bool axisAligned = Math.Abs(m.M12) < Eps && Math.Abs(m.M21) < Eps && m.M11 > 0 && m.M22 > 0;
        if (!axisAligned)
            return false;
        double sx = m.M11,
            sy = m.M22;
        bool uniform = Math.Abs(sx - sy) < Eps;
        bool hasStroke = content.Stroke is not null;

        switch (content.Geometry)
        {
            case RectangleGeometry r:
                // A non-uniform scale of a rounded or stroked rectangle can't fold losslessly (elliptical
                // corners / anisotropic stroke width) — compose instead.
                if (!uniform && (r.CornerRadius > 0 || hasStroke))
                    return false;
                folded = content with
                {
                    Geometry = new RectangleGeometry(
                        MapRect(r.Rect, m),
                        uniform ? r.CornerRadius * sx : r.CornerRadius
                    ),
                    Stroke = ScaleStroke(content.Stroke, uniform, sx),
                    Transform = Matrix3x2D.Identity,
                };
                return true;
            case EllipseGeometry e:
                if (!uniform && hasStroke)
                    return false;
                folded = content with
                {
                    Geometry = new EllipseGeometry(MapRect(e.Rect, m)),
                    Stroke = ScaleStroke(content.Stroke, uniform, sx),
                    Transform = Matrix3x2D.Identity,
                };
                return true;
            case LineGeometry l:
                // A line's stroke width and arrowheads (multiples of that width) stay well-defined only under
                // a uniform scale; a non-uniform scale composes.
                if (!uniform)
                    return false;
                folded = content with
                {
                    Geometry = new LineGeometry(
                        m.Transform(l.Start),
                        m.Transform(l.End),
                        l.StartCap,
                        l.EndCap
                    ),
                    Stroke = ScaleStroke(content.Stroke, uniform: true, sx),
                    Transform = Matrix3x2D.Identity,
                };
                return true;
            default:
                return false; // future path/polygon geometries: compose until a bake exists
        }
    }

    // Maps an axis-aligned rect through a positive axis-aligned scale+translate: the two opposite corners map
    // to opposite corners of the new axis-aligned rect (no flip, since sx, sy > 0).
    private static RectD MapRect(RectD r, in Matrix3x2D m)
    {
        var p0 = m.Transform(new PointD(r.X, r.Y));
        var p1 = m.Transform(new PointD(r.X + r.Width, r.Y + r.Height));
        return new RectD(
            Math.Min(p0.X, p1.X),
            Math.Min(p0.Y, p1.Y),
            Math.Abs(p1.X - p0.X),
            Math.Abs(p1.Y - p0.Y)
        );
    }

    private static ShapeStroke? ScaleStroke(ShapeStroke? stroke, bool uniform, double s)
    {
        if (stroke is null || !uniform || Math.Abs(s - 1.0) < Eps)
            return stroke;
        var dash = stroke.DashPattern;
        if (!dash.IsDefaultOrEmpty)
        {
            var b = ImmutableArray.CreateBuilder<double>(dash.Length);
            for (int i = 0; i < dash.Length; i++)
                b.Add(dash[i] * s);
            dash = b.MoveToImmutable();
        }
        return stroke with
        {
            Width = stroke.Width * s,
            DashPattern = dash,
            DashOffset = stroke.DashOffset * s,
        };
    }
}
