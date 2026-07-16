namespace Darkraise.Win32UI.Graphics;

/// <summary>Per-corner border radius, matching CSS border-radius shorthand.</summary>
public readonly record struct CornerRadius(float TopLeft, float TopRight, float BottomRight, float BottomLeft)
{
    public CornerRadius(float uniform)
        : this(uniform, uniform, uniform, uniform) { }

    /// <summary>Named zero — square corners, the absence of rounding.</summary>
    public static CornerRadius None => new(0);

    public bool HasRounding => TopLeft > 0 || TopRight > 0 || BottomRight > 0 || BottomLeft > 0;
    public bool IsUniform => TopLeft == TopRight && TopRight == BottomRight && BottomRight == BottomLeft;

    /// <summary>
    /// Returns the uniform radius (TopLeft). Only valid when all corners are equal.
    /// For non-uniform radii, use per-corner values directly.
    /// </summary>
    public float Uniform
    {
        get
        {
            System.Diagnostics.Debug.Assert(
                IsUniform || !HasRounding,
                "CornerRadius.Uniform used on non-uniform radii — only TopLeft is returned"
            );
            return TopLeft;
        }
    }

    /// <summary>Compute inner radius after border inset: max(0, outer - borderWidth).</summary>
    public CornerRadius Inner(float borderWidth) =>
        new(
            MathF.Max(0, TopLeft - borderWidth),
            MathF.Max(0, TopRight - borderWidth),
            MathF.Max(0, BottomRight - borderWidth),
            MathF.Max(0, BottomLeft - borderWidth)
        );

    public static CornerRadius Zero => new(0);

    /// <summary>Round the bottom corners only — for a rect whose top edge is not a frame edge.</summary>
    public static CornerRadius Bottom(float radius) => new(0, 0, radius, radius);
}
