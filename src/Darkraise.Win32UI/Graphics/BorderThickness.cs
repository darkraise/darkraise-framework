namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Per-edge border thickness, matching the CSS <c>border-width</c> shorthand. Float-valued so it
/// composes with the box model's fractional <see cref="BoxStyle.BorderWidth"/> (e.g. 1.5px). Order is
/// Left/Top/Right/Bottom to mirror <see cref="Darkraise.Win32UI.Layout.Padding"/>.
/// </summary>
public readonly record struct BorderThickness(float Left, float Top, float Right, float Bottom)
{
    /// <summary>Uniform thickness on all four edges.</summary>
    public BorderThickness(float uniform)
        : this(uniform, uniform, uniform, uniform) { }

    /// <summary>Symmetric thickness: <paramref name="horizontal"/> on left/right, <paramref name="vertical"/> on top/bottom.</summary>
    public BorderThickness(float horizontal, float vertical)
        : this(horizontal, vertical, horizontal, vertical) { }

    public float Horizontal => Left + Right;
    public float Vertical => Top + Bottom;

    /// <summary>True when no edge has a positive thickness.</summary>
    public bool IsZero => Left <= 0 && Top <= 0 && Right <= 0 && Bottom <= 0;

    /// <summary>True when at least one edge has a positive thickness.</summary>
    public bool HasBorder => Left > 0 || Top > 0 || Right > 0 || Bottom > 0;

    /// <summary>True when all four edges are equal — the renderer can then use the single rounded-rect stroke path.</summary>
    public bool IsUniform => Left == Top && Top == Right && Right == Bottom;

    /// <summary>The shared edge thickness; only meaningful when <see cref="IsUniform"/>.</summary>
    public float Uniform => Left;

    public static BorderThickness Zero => default;
}
