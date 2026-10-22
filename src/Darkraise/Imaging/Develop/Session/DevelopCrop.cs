using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// A Develop crop, pending in the session until Edit in Editor (D115): the straighten angle and the
/// frame in crop-mode coordinates, where the turned photograph sits on a square whose side is its
/// diagonal (D116), shifted by a whole number of pixels so a crop with no angle copies exactly.
/// </summary>
public sealed record DevelopCrop(double AngleDegrees, RectD Frame)
{
    public static int SquareSide(SizeI oriented) =>
        (int)Math.Ceiling(Math.Sqrt((double)oriented.Width * oriented.Width + (double)oriented.Height * oriented.Height));

    public static PointI SquareShift(SizeI oriented)
    {
        int d = SquareSide(oriented);
        return new PointI((d - oriented.Width) / 2, (d - oriented.Height) / 2);
    }

    /// <summary>The crop the committed geometry and canvas already describe, so entering Develop on a
    /// document cropped in the editor opens with that crop.</summary>
    public static DevelopCrop FromCommitted(DevelopState state, SizeI canvas)
    {
        var g = state.Geometry;
        var shift = SquareShift(DevelopGeometry.OrientedSize(g.Orientation, state.Source.Pixels.Size));
        return new DevelopCrop(
            g.AngleDegrees,
            new RectD(shift.X - g.Origin.X, shift.Y - g.Origin.Y, canvas.Width, canvas.Height)
        );
    }

    /// <summary>Whole-pixel edges, each rounded toward the centre so snapping never pushes a frame
    /// that was inside the photograph out of it.</summary>
    public static RectD SnapInward(RectD f)
    {
        const double epsilon = 1e-6;
        double left = Math.Ceiling(f.X - epsilon),
            top = Math.Ceiling(f.Y - epsilon);
        double right = Math.Max(left + 1, Math.Floor(f.X + f.Width + epsilon)),
            bottom = Math.Max(top + 1, Math.Floor(f.Y + f.Height + epsilon));
        return new RectD(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// The geometry, canvas and vignette frame this crop publishes: the square in crop mode, the frame
    /// as the canvas otherwise. The orientation is the committed one; Develop never edits it.
    /// </summary>
    internal (DevelopGeometry Geometry, SizeI Canvas, RectD Frame) Resolve(DevelopState state, bool cropMode)
    {
        if (!double.IsFinite(AngleDegrees) || AngleDegrees <= -45 || AngleDegrees > 45)
            throw new ArgumentOutOfRangeException(null, AngleDegrees, "AngleDegrees: a straighten angle is held in (-45, 45].");
        var orientation = state.Geometry.Orientation;
        var oriented = DevelopGeometry.OrientedSize(orientation, state.Source.Pixels.Size);
        var shift = SquareShift(oriented);
        if (cropMode)
        {
            int d = SquareSide(oriented);
            var square = new SizeI(d, d);
            DocumentLimits.Validate(square);
            return (new DevelopGeometry(orientation, AngleDegrees, new PointD(shift.X, shift.Y)), square, Frame);
        }
        var canvas = new SizeI((int)Math.Round(Frame.Width), (int)Math.Round(Frame.Height));
        DocumentLimits.Validate(canvas);
        return (
            new DevelopGeometry(orientation, AngleDegrees, new PointD(shift.X - Frame.X, shift.Y - Frame.Y)),
            canvas,
            new RectD(0, 0, canvas.Width, canvas.Height)
        );
    }

    /// <summary>True when two geometries map the source identically to within rounding. A crop that
    /// round-trips through <see cref="FromCommitted"/> can differ from the committed record in the last
    /// bit of its origin, and treating that as a move would resample every layer for nothing.</summary>
    internal static bool SameMap(DevelopGeometry a, DevelopGeometry b, SizeI source)
    {
        var p = a.ToDocument(source);
        var q = b.ToDocument(source);
        return Math.Abs(p.M11 - q.M11) < 1e-9
            && Math.Abs(p.M12 - q.M12) < 1e-9
            && Math.Abs(p.M21 - q.M21) < 1e-9
            && Math.Abs(p.M22 - q.M22) < 1e-9
            && Math.Abs(p.Tx - q.Tx) < 1e-6
            && Math.Abs(p.Ty - q.Ty) < 1e-6;
    }
}

/// <summary>
/// What a Develop session scrubs: the parameters, the pending crop with whether crop mode is on, and the
/// Sharpening preview, if one is held. A null crop means the committed geometry and canvas, which is what
/// every parameter-only caller means; the implicit conversion keeps those callers as they were.
/// </summary>
public sealed record DevelopSessionValue(
    DevelopParameters Parameters,
    DevelopCrop? Crop = null,
    bool CropMode = false,
    SharpeningPreview Preview = SharpeningPreview.None
)
{
    public static implicit operator DevelopSessionValue(DevelopParameters parameters) => new(parameters);
}
