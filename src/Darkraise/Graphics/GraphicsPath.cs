using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// An immutable outline of contours made of lines and Bézier curves, built with <see cref="PathBuilder"/>. The y axis points
/// down. A contour that is not closed is filled as if it were, and stroked with caps at its ends.
/// </summary>
public sealed class GraphicsPath
{
    private readonly PathVerb[] _verbs;
    private readonly PointD[] _points;

    internal GraphicsPath(PathVerb[] verbs, PointD[] points)
    {
        _verbs = verbs;
        _points = points;
    }

    /// <summary>The path without a contour.</summary>
    public static GraphicsPath Empty { get; } = new([], []);

    /// <summary>The steps of the path, in order.</summary>
    public ReadOnlySpan<PathVerb> Verbs => _verbs;

    /// <summary>The points the steps take, in order.</summary>
    public ReadOnlySpan<PointD> Points => _points;

    /// <summary>Whether the path has no contour.</summary>
    public bool IsEmpty => _verbs.Length == 0;

    /// <summary>A closed rectangle, clockwise from its top left corner.</summary>
    /// <param name="rectangle">The rectangle.</param>
    public static GraphicsPath Rectangle(RectD rectangle) => new PathBuilder().AddRectangle(rectangle).ToPath();

    /// <summary>A closed ellipse, clockwise from its rightmost point.</summary>
    /// <param name="bounds">The rectangle the ellipse touches.</param>
    public static GraphicsPath Ellipse(RectD bounds) => new PathBuilder().AddEllipse(bounds).ToPath();

    /// <summary>
    /// The rectangle around every point, control points included, so the outline can be smaller; empty at the origin for an
    /// empty path. A coordinate that is not a finite number is left out.
    /// </summary>
    public RectD GetControlBounds()
    {
        double left = double.PositiveInfinity,
            top = double.PositiveInfinity,
            right = double.NegativeInfinity,
            bottom = double.NegativeInfinity;
        foreach (PointD point in _points)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                continue;
            left = Math.Min(left, point.X);
            top = Math.Min(top, point.Y);
            right = Math.Max(right, point.X);
            bottom = Math.Max(bottom, point.Y);
        }

        return left > right ? default : new RectD(left, top, right - left, bottom - top);
    }

    /// <summary>Makes the outline of this shape and another one combined. Curves stay curves.</summary>
    /// <param name="other">The other shape.</param>
    /// <param name="operation">What is kept of both.</param>
    /// <param name="rule">Which points are inside this shape.</param>
    /// <param name="otherRule">Which points are inside the other one.</param>
    /// <param name="limits">What the work may cost; null for <see cref="GraphicsLimits.Default"/>.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>
    /// Closed contours that do not cross themselves or each other: the same shape under either rule. A union with
    /// <see cref="Empty"/> gives that form of this path alone.
    /// </returns>
    /// <remarks>Points closer than a billionth of the shapes' size count as one, and a point that is not finite as none.</remarks>
    /// <exception cref="Darkraise.Imaging.ImageLimitExceededException">
    /// The result has more points than the limits allow, or the shapes cross too often.
    /// </exception>
    public GraphicsPath Combine(
        GraphicsPath other,
        PathOperation operation,
        FillRule rule = FillRule.NonZero,
        FillRule otherRule = FillRule.NonZero,
        GraphicsLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(other);
        if (operation is < PathOperation.Union or > PathOperation.Exclusion)
            throw new ArgumentOutOfRangeException(
                nameof(operation),
                operation,
                "The operation is one of the enumeration's values."
            );
        return PathCombiner.Combine(this, rule, other, otherRule, operation, limits ?? GraphicsLimits.Default, cancellationToken);
    }

    /// <summary>The path with every point moved by a matrix.</summary>
    /// <param name="matrix">The matrix.</param>
    public GraphicsPath Transform(Matrix3x2D matrix) =>
        IsEmpty ? this : new GraphicsPath(_verbs, Array.ConvertAll(_points, matrix.Transform));
}
