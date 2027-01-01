using Darkraise.Graphics.Stroking;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>The pen that draws along a path.</summary>
public sealed record Stroke
{
    private readonly double[] _dashes = [];

    /// <summary>Creates a solid stroke one unit wide with butt caps and mitered corners.</summary>
    public Stroke() { }

    /// <summary>Creates a solid stroke with butt caps and mitered corners.</summary>
    /// <param name="width">The width, in the path's units; 0 is a line one pixel wide at every scale.</param>
    /// <exception cref="ArgumentOutOfRangeException">The width is negative or not a finite number.</exception>
    public Stroke(double width) => Width = width;

    /// <summary>The width, in the path's units; 0 is a line one pixel wide at every scale.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or not a finite number.</exception>
    public double Width
    {
        get;
        init => field = Checked(value, nameof(Width));
    } = 1;

    /// <summary>How the ends of open contours and of dashes look.</summary>
    public LineCap Cap { get; init; }

    /// <summary>How corners look.</summary>
    public LineJoin Join { get; init; }

    /// <summary>The longest miter, from the inner corner to the point, as a multiple of the width.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or not a finite number.</exception>
    public double MiterLimit
    {
        get;
        init => field = Checked(value, nameof(MiterLimit));
    } = 4;

    /// <summary>
    /// The lengths of the dashes and the gaps between them, in turn and in the path's units; an odd count is used twice over.
    /// No length, or only zeros, is a solid line.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A length is negative or not a finite number.</exception>
    public IReadOnlyList<double> Dashes
    {
        get => _dashes;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _dashes = [.. value];
            foreach (double length in _dashes)
                Checked(length, nameof(Dashes));
        }
    }

    /// <summary>How far into the dashes a contour starts, in the path's units.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a finite number.</exception>
    public double DashOffset
    {
        get;
        init
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(DashOffset), value, "The offset is a finite number.");
            field = value;
        }
    }

    /// <summary>
    /// The outline of what the pen draws, to be filled with <see cref="FillRule.NonZero"/>. The pen is moved by the matrix with
    /// the path, so an uneven scale gives a stroke of uneven width; a zero width stays one unit wide in the result.
    /// </summary>
    /// <param name="path">The path the pen follows.</param>
    /// <param name="matrix">Moves the path and the pen; the result is in the matrix's target space.</param>
    /// <param name="limits">What the outline may cost.</param>
    /// <exception cref="ImageLimitExceededException">The outline has more points than the limit.</exception>
    public GraphicsPath GetOutline(GraphicsPath path, Matrix3x2D matrix, GraphicsLimits? limits = null) =>
        GetOutline(path, matrix, limits ?? GraphicsLimits.Default, null);

    /// <summary>Whether another pen draws the same.</summary>
    /// <param name="other">The other pen.</param>
    public bool Equals(Stroke? other) =>
        other is not null
        && Width == other.Width
        && Cap == other.Cap
        && Join == other.Join
        && MiterLimit == other.MiterLimit
        && DashOffset == other.DashOffset
        && _dashes.AsSpan().SequenceEqual(other._dashes);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Width, Cap, Join, MiterLimit, DashOffset, _dashes.Length);

    // Dashes that lie outside visible, a rectangle in the target space, may be left out.
    internal GraphicsPath GetOutline(GraphicsPath path, Matrix3x2D matrix, GraphicsLimits limits, RectD? visible)
    {
        ArgumentNullException.ThrowIfNull(path);
        double scale = Math.Max(Length(matrix.M11, matrix.M21), Length(matrix.M12, matrix.M22));
        if (path.IsEmpty || !(scale > 0) || !double.IsFinite(scale))
            return GraphicsPath.Empty;

        if (_dashes.Any(length => length > 0))
        {
            RectD? around = visible is { } rectangle ? InPathSpace(rectangle, path.GetControlBounds(), matrix, scale) : null;
            path = Dasher.Dash(path, _dashes, DashOffset, scale, around, limits.MaxPathPoints);
        }

        if (Width > 0)
            return Outline(path, Width, scale, limits.MaxPathPoints).Transform(matrix);
        return Outline(path.Transform(matrix), 1, 1, limits.MaxPathPoints);
    }

    private static double Length(double x, double y) => Math.Sqrt((x * x) + (y * y));

    private static double Checked(double value, string name) =>
        double.IsFinite(value) && value >= 0
            ? value
            : throw new ArgumentOutOfRangeException(name, value, "The value is a finite number that is not negative.");

    private GraphicsPath Outline(GraphicsPath path, double width, double scale, int maxPoints) =>
        new Stroker(width / 2, Cap, Join, MiterLimit, scale, maxPoints).Stroke(path);

    // The target rectangle as the path sees it, wide enough for a dash whose edge reaches into it.
    private RectD? InPathSpace(RectD rectangle, RectD path, in Matrix3x2D matrix, double scale)
    {
        if (!Matrices.TryInvert(matrix, out Matrix3x2D inverse))
            return null;
        // A huge scale rounds the outline's points by more than a target unit, which may bring any dash into the rectangle.
        double reach =
            Math.Max(Math.Abs(path.X), Math.Abs(path.X + path.Width))
            + Math.Max(Math.Abs(path.Y), Math.Abs(path.Y + path.Height))
            + Width;
        double rounding = ((scale * reach) + Math.Abs(matrix.Tx) + Math.Abs(matrix.Ty)) * Math.Pow(2, -50);
        rectangle = new RectD(
            rectangle.X - rounding,
            rectangle.Y - rounding,
            rectangle.Width + (2 * rounding),
            rectangle.Height + (2 * rounding)
        );
        double right = rectangle.X + rectangle.Width,
            bottom = rectangle.Y + rectangle.Height;
        RectD around = new GraphicsPath(
            [PathVerb.Move, PathVerb.Line, PathVerb.Line, PathVerb.Line],
            [new(rectangle.X, rectangle.Y), new(right, rectangle.Y), new(right, bottom), new(rectangle.X, bottom)]
        )
            .Transform(inverse)
            .GetControlBounds();
        // A corner's miter reaches furthest; a hairline is one target unit wide.
        double margin = Math.Max(Width, 1 / scale) * Math.Max(MiterLimit, 2);
        double smallest = Math.Min(Length(matrix.M11, matrix.M21), Length(matrix.M12, matrix.M22));
        if (Width == 0)
            margin = smallest > 0 ? margin * scale / smallest : double.PositiveInfinity;
        return new RectD(around.X - margin, around.Y - margin, around.Width + (2 * margin), around.Height + (2 * margin));
    }
}
