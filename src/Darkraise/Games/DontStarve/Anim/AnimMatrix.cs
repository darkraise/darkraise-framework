namespace Darkraise.Games.DontStarve.Anim;

/// <summary>A 2D affine map in the element convention: x' = A·x + C·y + Tx, y' = B·x + D·y + Ty.</summary>
public readonly record struct AnimAffine(float A, float B, float C, float D, float Tx, float Ty)
{
    public static AnimAffine Identity => new(1, 0, 0, 1, 0, 0);

    public static AnimAffine Translation(float x, float y) => new(1, 0, 0, 1, x, y);

    /// <summary>Positive degrees turn +X towards +Y.</summary>
    public static AnimAffine RotationAbout(float degrees, float px, float py)
    {
        double theta = degrees * Math.PI / 180.0;
        double cos = Math.Cos(theta),
            sin = Math.Sin(theta);
        return AboutPivot(cos, sin, -sin, cos, px, py);
    }

    public static AnimAffine ScaleAbout(float sx, float sy, float px, float py) => AboutPivot(sx, 0, 0, sy, px, py);

    public static AnimAffine SkewAbout(float degreesX, float degreesY, float px, float py) =>
        AboutPivot(1, Math.Tan(degreesY * Math.PI / 180.0), Math.Tan(degreesX * Math.PI / 180.0), 1, px, py);

    /// <summary>This map followed by <paramref name="op"/>, that is op · this.</summary>
    public AnimAffine Then(AnimAffine op) =>
        new(
            (float)((double)op.A * A + (double)op.C * B),
            (float)((double)op.B * A + (double)op.D * B),
            (float)((double)op.A * C + (double)op.C * D),
            (float)((double)op.B * C + (double)op.D * D),
            (float)((double)op.A * Tx + (double)op.C * Ty + op.Tx),
            (float)((double)op.B * Tx + (double)op.D * Ty + op.Ty)
        );

    public AnimAffine? Inverse()
    {
        double det = (double)A * D - (double)B * C;
        if (Math.Abs(det) < 1e-12)
            return null;
        double a = D / det,
            b = -B / det,
            c = -C / det,
            d = A / det;
        return new((float)a, (float)b, (float)c, (float)d, (float)-(a * Tx + c * Ty), (float)-(b * Tx + d * Ty));
    }

    private static AnimAffine AboutPivot(double a, double b, double c, double d, float px, float py) =>
        new((float)a, (float)b, (float)c, (float)d, (float)(px - (a * px + c * py)), (float)(py - (b * px + d * py)));
}

public readonly record struct AnimDecomposition(float RotationDegrees, float ScaleX, float ScaleY, float SkewDegrees);

public static class AnimMatrix
{
    public const float DegenerateScale = 1e-6f;

    /// <summary>Splits the linear part as R(rotation) · [ScaleX, ScaleX·tan(skew); 0, ScaleY]; null when the first column is shorter than <see cref="DegenerateScale"/>.</summary>
    public static AnimDecomposition? Decompose(float a, float b, float c, float d)
    {
        double a2b2 = (double)a * a + (double)b * b;
        double sx = Math.Sqrt(a2b2);
        if (sx < DegenerateScale)
            return null;
        double rotation = Math.Atan2(b, a) * 180.0 / Math.PI;
        double sy = ((double)a * d - (double)b * c) / sx;
        double skew = Math.Atan(((double)a * c + (double)b * d) / a2b2) * 180.0 / Math.PI;
        return new((float)rotation, (float)sx, (float)sy, (float)skew);
    }

    public static (float A, float B, float C, float D) Compose(AnimDecomposition d)
    {
        double theta = d.RotationDegrees * Math.PI / 180.0;
        double cos = Math.Cos(theta),
            sin = Math.Sin(theta);
        double sx = d.ScaleX,
            sy = d.ScaleY;
        double shear = sx * Math.Tan(d.SkewDegrees * Math.PI / 180.0);
        return ((float)(sx * cos), (float)(sx * sin), (float)(shear * cos - sy * sin), (float)(shear * sin + sy * cos));
    }

    /// <summary>Premultiplies the element's matrix by <paramref name="op"/>; symbol, frame, layer and z are kept.</summary>
    public static AnimElement Apply(AnimElement element, AnimAffine op)
    {
        var m = new AnimAffine(element.A, element.B, element.C, element.D, element.Tx, element.Ty).Then(op);
        return element with { A = m.A, B = m.B, C = m.C, D = m.D, Tx = m.Tx, Ty = m.Ty };
    }
}
