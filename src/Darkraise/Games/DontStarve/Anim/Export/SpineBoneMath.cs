namespace Darkraise.Games.DontStarve.Anim.Export;

/// <summary>A Spine bone's local transform: position, then rotation, scale and shear in degrees, Y up.</summary>
internal readonly record struct SpineBonePose(
    double X,
    double Y,
    double Rotation,
    double ScaleX,
    double ScaleY,
    double ShearX,
    double ShearY
);

internal static class SpineBoneMath
{
    private const double RadiansToDegrees = 180 / Math.PI;

    /// <summary>
    /// The pose whose Spine matrix is the element's matrix with Y flipped; null when the flipped matrix's first column
    /// is shorter than <see cref="AnimMatrix.DegenerateScale"/>.
    /// </summary>
    public static SpineBonePose? Decompose(AnimElement e)
    {
        // Flipping Y on both sides conjugates the matrix: the off-diagonal terms change sign. Adding 0.0 turns a
        // negative zero into a positive one, which would otherwise flip atan2 by 360 degrees.
        double a = e.A,
            b = -(double)e.B + 0.0,
            c = -(double)e.C + 0.0,
            d = e.D;
        double scaleX = Math.Sqrt(a * a + b * b);
        if (scaleX < AnimMatrix.DegenerateScale)
            return null;
        double rotation = Math.Atan2(b, a) * RadiansToDegrees;
        bool mirrored = (double)e.A * e.D - (double)e.B * e.C < 0;
        double scaleY = Math.Sqrt(c * c + d * d);
        // Spine's y axis points at rotation + 90 + shearY; a negative scaleY turns it round by 180 degrees.
        double shearY = Math.Atan2(d, c) * RadiansToDegrees - rotation + (mirrored ? 90 : -90);
        return new SpineBonePose(
            e.Tx,
            -(double)e.Ty + 0.0,
            rotation,
            scaleX,
            mirrored ? -scaleY : scaleY,
            0,
            Math.IEEERemainder(shearY, 360)
        );
    }
}
