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
public readonly record struct FontMatrix(double A, double B, double C, double D, double E, double F);
