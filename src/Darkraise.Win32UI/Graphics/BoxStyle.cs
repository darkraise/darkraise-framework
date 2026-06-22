namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Declarative visual properties for a control — equivalent to CSS computed style.
/// Value type to avoid per-frame GC allocation. Custom Equals avoids
/// ReadOnlyMemory comparison issues with record struct auto-generated equality.
/// </summary>
public struct BoxStyle : IEquatable<BoxStyle>
{
    public Color? Background { get; init; }

    /// <summary>
    /// Optional gradient fill painted instead of (or behind) <see cref="Background"/>.
    /// When both are set the gradient paints first and the solid Background
    /// layers on top — typically the Background alpha is zero so the gradient
    /// reads through, or it's used as a vignette layer for shadow tinting.
    /// </summary>
    public LinearGradient? BackgroundGradient { get; init; }
    public Color? BorderColor { get; init; }

    /// <summary>
    /// Uniform border thickness (CSS <c>border-width</c> with one value). Retained as the common case;
    /// for differing edges set <see cref="BorderThickness"/>, which takes precedence when present.
    /// </summary>
    public float BorderWidth { get; init; }

    /// <summary>
    /// Optional per-edge border thickness. When set it overrides <see cref="BorderWidth"/>; when null the
    /// effective thickness is uniform <see cref="BorderWidth"/> on all edges. Read through
    /// <see cref="EffectiveBorderThickness"/> rather than this field directly.
    /// </summary>
    public BorderThickness? BorderThickness { get; init; }

    /// <summary>Resolved per-edge thickness: <see cref="BorderThickness"/> if set, else uniform <see cref="BorderWidth"/>.</summary>
    public BorderThickness EffectiveBorderThickness => BorderThickness ?? new BorderThickness(BorderWidth);

    public CornerRadius Radius { get; init; }
    public ReadOnlyMemory<BoxShadow> Shadows { get; init; }
    public FocusRing? FocusRing { get; init; }
    public bool ClipChildren { get; init; } = true;
    public float Opacity { get; init; } = 1f;

    public BoxStyle() { }

    public static BoxStyle Default => new();

    public bool Equals(BoxStyle other) =>
        Background == other.Background
        && BorderColor == other.BorderColor
        && BorderWidth == other.BorderWidth
        && BorderThickness == other.BorderThickness
        && Radius == other.Radius
        && FocusRing == other.FocusRing
        && ClipChildren == other.ClipChildren
        && Opacity == other.Opacity
        && Shadows.Span.SequenceEqual(other.Shadows.Span);

    public override bool Equals(object? obj) => obj is BoxStyle other && Equals(other);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Background);
        h.Add(BorderColor);
        h.Add(BorderWidth);
        h.Add(BorderThickness);
        h.Add(Radius);
        h.Add(Opacity);
        h.Add(FocusRing);
        h.Add(ClipChildren);
        h.Add(Shadows.Length);
        return h.ToHashCode();
    }

    public static bool operator ==(BoxStyle left, BoxStyle right) => left.Equals(right);

    public static bool operator !=(BoxStyle left, BoxStyle right) => !left.Equals(right);
}
