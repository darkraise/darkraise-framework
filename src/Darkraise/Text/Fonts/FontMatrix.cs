namespace Darkraise.Text.Fonts;

/// <summary>
/// The transform from glyph space to text space, in PostScript order: <c>x' = A·x + C·y + E</c> and
/// <c>y' = B·x + D·y + F</c>.
/// </summary>
/// <param name="A">The horizontal scale.</param>
/// <param name="B">The vertical skew.</param>
/// <param name="C">The horizontal skew.</param>
/// <param name="D">The vertical scale.</param>
/// <param name="E">The horizontal offset.</param>
/// <param name="F">The vertical offset.</param>
public readonly record struct FontMatrix(double A, double B, double C, double D, double E, double F)
{
    internal (double X, double Y) Apply(double x, double y) => ((A * x) + (C * y) + E, (B * x) + (D * y) + F);

    // This matrix applied first, then the other.
    internal FontMatrix Then(in FontMatrix next)
    {
        (double e, double f) = next.Apply(E, F);
        return new FontMatrix(
            (A * next.A) + (B * next.C),
            (A * next.B) + (B * next.D),
            (C * next.A) + (D * next.C),
            (C * next.B) + (D * next.D),
            e,
            f
        );
    }

    // Null for a matrix that flattens the plane.
    internal FontMatrix? Invert()
    {
        double determinant = (A * D) - (B * C);
        var inverse = new FontMatrix(
            D / determinant,
            -B / determinant,
            -C / determinant,
            A / determinant,
            ((C * F) - (D * E)) / determinant,
            ((B * E) - (A * F)) / determinant
        );
        return determinant != 0 && double.IsFinite(inverse.A + inverse.B + inverse.C + inverse.D + inverse.E + inverse.F)
            ? inverse
            : null;
    }
}
