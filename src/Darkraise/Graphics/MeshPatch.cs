using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// A square bent by cubic curves, with a colour at each corner. Its points are in the order of a PDF file's tensor-product
/// patch: twelve around the edge from the first corner, then the four inside.
/// </summary>
public sealed class MeshPatch
{
    /// <summary>Creates a patch.</summary>
    /// <param name="points">
    /// Sixteen points, or the twelve of the edge alone for a Coons patch, whose inner points follow from them.
    /// </param>
    /// <param name="colors">
    /// The colours of the corners at points 0, 3, 6 and 9: red, green, blue and alpha, 0 to 1, not multiplied by the alpha.
    /// </param>
    /// <exception cref="ArgumentException">There are not 12 or 16 points, or not 4 colours.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is not finite, or a colour out of range.</exception>
    public MeshPatch(ReadOnlySpan<PointD> points, ReadOnlySpan<Vector4> colors)
    {
        if (points.Length is not (12 or 16))
            throw new ArgumentException("A patch has 12 or 16 points.", nameof(points));
        if (colors.Length != 4)
            throw new ArgumentException("A patch has 4 colours.", nameof(colors));
        foreach (PointD point in points)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                throw new ArgumentOutOfRangeException(nameof(points), point, "A patch's points are finite.");
        }

        foreach (Vector4 color in colors)
            Paint.Checked(color, nameof(colors));
        Points = points.Length == 16 ? [.. points] : [.. points, .. Inner(points)];
        Colors = [.. colors];
    }

    /// <summary>The sixteen points.</summary>
    public ImmutableArray<PointD> Points { get; }

    /// <summary>The four colours.</summary>
    public ImmutableArray<Vector4> Colors { get; }

    // PDF 1.7, 8.7.4.5.8: the inner points for which a tensor-product patch is the Coons patch of the same edge.
    private static PointD[] Inner(ReadOnlySpan<PointD> p)
    {
        // Each corner with the two points beside it, the two corners next to it, the two points of the far edges, and the
        // corner across.
        return
        [
            At(p[0], p[1], p[11], p[3], p[9], p[8], p[4], p[6]),
            At(p[3], p[2], p[4], p[0], p[6], p[7], p[11], p[9]),
            At(p[6], p[5], p[7], p[3], p[9], p[10], p[2], p[0]),
            At(p[9], p[8], p[10], p[6], p[0], p[1], p[5], p[3]),
        ];

        static PointD At(PointD a, PointD b1, PointD b2, PointD c1, PointD c2, PointD d1, PointD d2, PointD e) =>
            new(
                ((-4 * a.X) + (6 * (b1.X + b2.X)) - (2 * (c1.X + c2.X)) + (3 * (d1.X + d2.X)) - e.X) / 9,
                ((-4 * a.Y) + (6 * (b1.Y + b2.Y)) - (2 * (c1.Y + c2.Y)) + (3 * (d1.Y + d2.Y)) - e.Y) / 9
            );
    }
}
