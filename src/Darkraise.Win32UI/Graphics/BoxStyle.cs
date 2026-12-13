namespace Darkraise.Win32UI.Graphics;

internal enum FieldEdge : byte
{
    None,
    Rest,
    Focus,
    Error,
}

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

    /// <summary>
    /// The per-edge thickness actually painted: the effective thickness when a <see cref="BorderColor"/> is
    /// present, otherwise zero (no colour means no border is drawn, regardless of any thickness value).
    /// Geometry that must align with the painted box edge reads this rather than <see cref="EffectiveBorderThickness"/>.
    /// </summary>
    public BorderThickness PaintedBorderThickness => BorderColor.HasValue ? EffectiveBorderThickness : default(BorderThickness);

    /// <summary>
    /// The corner radius actually painted. A non-uniform (per-edge) border renders with SQUARE corners —
    /// mismatched edge widths make a rounded mitre ill-defined — so the effective radius collapses to zero
    /// there. Anything that must hug the painted box edge (the focus ring, outer clips) reads this, never
    /// the raw <see cref="Radius"/>.
    /// </summary>
    public CornerRadius EffectiveRadius => PaintedBorderThickness.IsUniform ? Radius : CornerRadius.Zero;

    /// <summary>
    /// The UNIFORM focus ring's painted stroke width. It is never thinner than the ring's designed width (so
    /// a borderless control keeps a visible focus indicator) and grows to match a uniform border (so a thick
    /// custom border yields an equally thick ring). Per-edge borders don't use this — they focus each
    /// bordered edge at that edge's own thickness instead. Zero when there is no ring.
    /// </summary>
    public float EffectiveFocusRingWidth
    {
        get
        {
            if (FocusRing is not { } ring)
                return 0f;
            var bt = PaintedBorderThickness;
            return MathF.Max(ring.Width, bt.IsUniform ? bt.Uniform : 0f);
        }
    }

    public CornerRadius Radius { get; init; }
    public ReadOnlyMemory<BoxShadow> Shadows { get; init; }
    public FocusRing? FocusRing { get; init; }
    public bool ClipChildren { get; init; } = true;

    /// <summary>
    /// Clip the control's OWN content painting (<c>OnPaintContent</c>) to its content box.
    /// <see cref="ClipChildren"/> bounds child controls only, so a host that draws past its content box —
    /// a scrolling ticker, a zoomed image, a transformed swap face — spills over its siblings unless this
    /// is set. Defaults to <c>false</c>: content painting stays unclipped unless a control opts in.
    /// </summary>
    public bool ClipContent { get; init; }

    internal FieldEdge FieldEdge { get; init; }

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
        && ClipContent == other.ClipContent
        && FieldEdge == other.FieldEdge
        && Opacity == other.Opacity
        && Shadows.Span.SequenceEqual(other.Shadows.Span)
        && GradientEquals(BackgroundGradient, other.BackgroundGradient);

    public override bool Equals(object? obj) => obj is BoxStyle other && Equals(other);

    // ReadOnlyMemory<GradientStop> equality is reference/offset-based, so relying on
    // LinearGradient's synthesized record equality would compare two content-identical stop
    // arrays as unequal — compare Start/End/Stops content-wise instead, mirroring the Shadows
    // SequenceEqual precedent above.
    private static bool GradientEquals(LinearGradient? a, LinearGradient? b)
    {
        if (a is null || b is null)
            return a is null && b is null;
        var ga = a.Value;
        var gb = b.Value;
        return ga.Start == gb.Start && ga.End == gb.End && ga.Stops.Span.SequenceEqual(gb.Stops.Span);
    }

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
        h.Add(ClipContent);
        h.Add(FieldEdge);
        h.Add(Shadows.Length);
        if (BackgroundGradient is { } gradient)
        {
            h.Add(gradient.Start);
            h.Add(gradient.End);
            h.Add(gradient.Stops.Length);
        }
        return h.ToHashCode();
    }

    public static bool operator ==(BoxStyle left, BoxStyle right) => left.Equals(right);

    public static bool operator !=(BoxStyle left, BoxStyle right) => !left.Equals(right);
}
