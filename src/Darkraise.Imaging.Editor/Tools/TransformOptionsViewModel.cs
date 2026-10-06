using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// Free Transform's options strip (FR-XFRM-05, doc 12 §Options bar): the seven numbers a person types
/// instead of dragging a handle. <see cref="X"/> and <see cref="Y"/> are where the source rectangle's
/// top-left corner lands, <see cref="Width"/> and <see cref="Height"/> are the transformed size, all in
/// document pixels; the three angles are in DEGREES.
///
/// <para>
/// Seven numbers describe a six-value affine matrix, so one of them is redundant and
/// <see cref="Compose"/> and <see cref="ReadFrom"/> are deliberately not mirror images.
/// <see cref="Compose"/> honours all seven; <see cref="ReadFrom"/> always answers with
/// <see cref="SkewYDegrees"/> at zero, folding whatever vertical shear the matrix holds into the
/// rotation and the horizontal skew. The matrix survives that intact — composing what
/// <see cref="ReadFrom"/> produced reproduces the matrix it was given — so reading a gesture back and
/// then typing one field into it cannot disturb the other six.
/// </para>
/// </summary>
public sealed class TransformOptionsViewModel : ToolOptionsViewModel
{
    /// <summary>Beyond this the shear factor is tan(90°), which no longer fits in a double.</summary>
    public const double MaxSkewDegrees = 89.0;

    /// <summary>
    /// How near zero an extent may come. Zero itself makes the composed matrix singular, and both
    /// transform sessions drop a singular matrix without saying so — leaving the strip reading zero
    /// while the canvas keeps the old size and Enter commits the old size.
    ///
    /// <para>
    /// Deliberately far below any size a person could see or drag onto, rather than a usable minimum:
    /// <see cref="ReadFrom"/> writes through this same setter, so a floor a real drag could land on
    /// would rewrite that drag's own numbers and produce the very disagreement this prevents. It still
    /// leaves the determinant orders of magnitude clear of the 1e-12 the engine's sessions require,
    /// even with both extents down here and a source the size of the largest document.
    /// </para>
    /// </summary>
    public const double MinExtent = 0.1;

    private double _x,
        _y,
        _width,
        _height,
        _angleDegrees,
        _skewXDegrees,
        _skewYDegrees;

    public double X
    {
        get => _x;
        set => Set(ref _x, value);
    }

    public double Y
    {
        get => _y;
        set => Set(ref _y, value);
    }

    public double Width
    {
        get => _width;
        set => Set(ref _width, ClampExtent(value));
    }

    public double Height
    {
        get => _height;
        set => Set(ref _height, ClampExtent(value));
    }

    public double AngleDegrees
    {
        get => _angleDegrees;
        set => Set(ref _angleDegrees, value);
    }

    public double SkewXDegrees
    {
        get => _skewXDegrees;
        set => Set(ref _skewXDegrees, ClampSkew(value));
    }

    public double SkewYDegrees
    {
        get => _skewYDegrees;
        set => Set(ref _skewYDegrees, ClampSkew(value));
    }

    private bool _isNumericEntryEnabled = true;

    /// <summary>
    /// False once the frame is a perspective quad: seven affine numbers cannot describe it, and a typed value
    /// would silently flatten the distortion back into an affine.
    /// </summary>
    public bool IsNumericEntryEnabled
    {
        get => _isNumericEntryEnabled;
        set => Set(ref _isNumericEntryEnabled, value);
    }

    /// <summary>
    /// The total matrix these seven values describe, taking <paramref name="source"/> to the transformed
    /// result.
    /// </summary>
    public Matrix3x2D Compose(RectD source)
    {
        double sx = source.Width > 0 ? Width / source.Width : 1.0;
        double sy = source.Height > 0 ? Height / source.Height : 1.0;

        // Two shears multiplied, rather than one matrix carrying both off-diagonals: this product's
        // determinant is 1 whatever the two angles are, where [[1, tx], [ty, 1]] turns singular the
        // moment tx * ty reaches 1 — which two skews of 45° do, collapsing the layer onto a line.
        var skew =
            new Matrix3x2D(1, Math.Tan(Radians(SkewXDegrees)), 0, 1, 0, 0)
            * new Matrix3x2D(1, 0, Math.Tan(Radians(SkewYDegrees)), 1, 0, 0);

        return Matrix3x2D.Translation(X, Y)
            * Matrix3x2D.Rotation(Radians(AngleDegrees))
            * skew
            * Matrix3x2D.Scale(sx, sy)
            * Matrix3x2D.Translation(-source.X, -source.Y);
    }

    /// <summary>
    /// Rewrite all seven values so they describe <paramref name="total"/> applied to
    /// <paramref name="source"/>.
    /// </summary>
    public void ReadFrom(RectD source, in Matrix3x2D total)
    {
        // A QR split done by hand: turning the matrix's own x-axis back onto the document's leaves an
        // upper-triangular remainder, whose diagonal is the scale and whose single off-diagonal is the
        // horizontal shear. That zeroed lower-left corner is the vertical skew, which the class remarks
        // explain has nowhere left to go.
        double angle = Math.Atan2(total.M21, total.M11);
        // A mirror has two equally exact readings — half a turn with one extent negative, or the half
        // turn spent instead on the OTHER extent's sign — because rotating 180 degrees and negating both
        // extents is the identity. The split above always picks the first, so a plain horizontal flip
        // came out as 180 degrees with a negative HEIGHT, which is not the pair a person would write.
        // Taking whichever reading turns least leaves a horizontal flip at a negative width and a
        // vertical one at a negative height, both at zero degrees. Reflections only: with a positive
        // determinant both extents already share a sign, and turning towards zero there would report a
        // genuine 170-degree rotation as -10 degrees with the picture inside out.
        if (total.Determinant < 0 && Math.Abs(angle) > Math.PI / 2)
            angle -= Math.CopySign(Math.PI, angle);
        var upright =
            Matrix3x2D.Rotation(-angle)
            * new Matrix3x2D(total.M11, total.M12, total.M21, total.M22, 0, 0);
        var corner = total.Transform(new PointD(source.X, source.Y));

        X = corner.X;
        Y = corner.Y;
        Width = upright.M11 * source.Width;
        Height = upright.M22 * source.Height;
        AngleDegrees = Degrees(angle);
        SkewXDegrees =
            Math.Abs(upright.M22) > 1e-12 ? Degrees(Math.Atan(upright.M12 / upright.M22)) : 0.0;
        SkewYDegrees = 0.0;
    }

    /// <summary>
    /// Nothing here outlives the gesture: these numbers describe one transform of one layer's bounds, so
    /// there is no slot for them in <see cref="ToolOptionsSettings"/> and nothing to restore at launch.
    /// </summary>
    public override void Load(ToolOptionsSettings settings) { }

    /// <inheritdoc cref="Load"/>
    public override void Persist(IEditorSettingsStore prefs) { }

    // The sign is carried through rather than clamped away: a flipped transform reads back with a
    // negative extent, and forcing it positive here would break Compose against ReadFrom.
    private static double ClampExtent(double value) =>
        Math.Abs(value) >= MinExtent ? value
        : value < 0 ? -MinExtent
        : MinExtent;

    private static double ClampSkew(double degrees) =>
        Math.Clamp(degrees, -MaxSkewDegrees, MaxSkewDegrees);

    private static double Radians(double degrees) => degrees * Math.PI / 180.0;

    private static double Degrees(double radians) => radians * 180.0 / Math.PI;
}
