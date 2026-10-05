namespace Darkraise.Imaging.Primitives;

// Column-vector affine transform: p' = M·p, where M is the augmented 3×3
// [[M11, M12, Tx], [M21, M22, Ty], [0, 0, 1]]. Six doubles; the engine-wide geometry primitive.
public readonly record struct Matrix3x2D(
    double M11,
    double M12,
    double M21,
    double M22,
    double Tx,
    double Ty
)
{
    public static Matrix3x2D Identity => new(1, 0, 0, 1, 0, 0);

    public static Matrix3x2D Translation(double dx, double dy) => new(1, 0, 0, 1, dx, dy);

    public static Matrix3x2D Scale(double sx, double sy) => new(sx, 0, 0, sy, 0, 0);

    public static Matrix3x2D Scale(double sx, double sy, PointD center) =>
        Translation(center.X, center.Y) * Scale(sx, sy) * Translation(-center.X, -center.Y);

    public static Matrix3x2D Rotation(double radians)
    {
        double cos = Math.Cos(radians),
            sin = Math.Sin(radians);
        return new(cos, -sin, sin, cos, 0, 0);
    }

    public static Matrix3x2D Rotation(double radians, PointD center) =>
        Translation(center.X, center.Y) * Rotation(radians) * Translation(-center.X, -center.Y);

    public double Determinant => M11 * M22 - M12 * M21;

    public PointD Transform(PointD p) =>
        new(M11 * p.X + M12 * p.Y + Tx, M21 * p.X + M22 * p.Y + Ty);

    public Matrix3x2D Invert()
    {
        double det = Determinant;
        if (Math.Abs(det) < 1e-12)
            throw new InvalidOperationException("Matrix3x2D is singular and cannot be inverted.");
        double inv = 1.0 / det;
        double i11 = M22 * inv,
            i12 = -M12 * inv,
            i21 = -M21 * inv,
            i22 = M11 * inv;
        return new(i11, i12, i21, i22, -(i11 * Tx + i12 * Ty), -(i21 * Tx + i22 * Ty));
    }

    // Composition: (a * b)·p = a·(b·p) — b is applied first, then a.
    public static Matrix3x2D operator *(Matrix3x2D a, Matrix3x2D b) =>
        new(
            a.M11 * b.M11 + a.M12 * b.M21,
            a.M11 * b.M12 + a.M12 * b.M22,
            a.M21 * b.M11 + a.M22 * b.M21,
            a.M21 * b.M12 + a.M22 * b.M22,
            a.M11 * b.Tx + a.M12 * b.Ty + a.Tx,
            a.M21 * b.Tx + a.M22 * b.Ty + a.Ty
        );
}
