namespace Darkraise.Win32UI.Graphics;

/// <summary>Per-corner border radius, matching CSS border-radius shorthand.</summary>
public readonly record struct CornerRadius(
    float TopLeft, float TopRight, float BottomRight, float BottomLeft)
{
    public CornerRadius(float uniform) : this(uniform, uniform, uniform, uniform) { }

    public bool HasRounding => TopLeft > 0 || TopRight > 0 || BottomRight > 0 || BottomLeft > 0;
    public float Uniform => TopLeft;

    /// <summary>Compute inner radius after border inset: max(0, outer - borderWidth).</summary>
    public CornerRadius Inner(float borderWidth) => new(
        MathF.Max(0, TopLeft - borderWidth),
        MathF.Max(0, TopRight - borderWidth),
        MathF.Max(0, BottomRight - borderWidth),
        MathF.Max(0, BottomLeft - borderWidth));

    public static CornerRadius Zero => new(0);
}
