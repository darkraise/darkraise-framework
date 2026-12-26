using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

internal static class Matrices
{
    // Matrix3x2D.Invert refuses a small determinant, which a small scale has too; here only a matrix without an inverse fails.
    internal static bool TryInvert(in Matrix3x2D matrix, out Matrix3x2D inverse)
    {
        inverse = default;
        double determinant = matrix.Determinant;
        double size = Math.Abs(matrix.M11 * matrix.M22) + Math.Abs(matrix.M12 * matrix.M21);
        if (!(Math.Abs(determinant) > size * 1e-14) || !double.IsFinite(determinant))
            return false;
        double m11 = matrix.M22 / determinant,
            m12 = -matrix.M12 / determinant,
            m21 = -matrix.M21 / determinant,
            m22 = matrix.M11 / determinant;
        double tx = -((m11 * matrix.Tx) + (m12 * matrix.Ty)),
            ty = -((m21 * matrix.Tx) + (m22 * matrix.Ty));
        inverse = new Matrix3x2D(m11, m12, m21, m22, tx, ty);
        return double.IsFinite(m11 + m12 + m21 + m22 + tx + ty);
    }

    // The matrix that applies first and then second.
    internal static Matrix3x2D Then(in Matrix3x2D first, in Matrix3x2D second)
    {
        PointD offset = second.Transform(new PointD(first.Tx, first.Ty));
        return new Matrix3x2D(
            (second.M11 * first.M11) + (second.M12 * first.M21),
            (second.M11 * first.M12) + (second.M12 * first.M22),
            (second.M21 * first.M11) + (second.M22 * first.M21),
            (second.M21 * first.M12) + (second.M22 * first.M22),
            offset.X,
            offset.Y
        );
    }
}
