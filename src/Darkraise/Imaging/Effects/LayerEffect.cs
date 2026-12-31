using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Effects;

// Layer-effect model (doc 07 §Layer-effect rendering, FR-DOC-14). The three concrete High effects are
// pure-data records carried on LayerNode.Effects; the compositor renders them from the layer's masked
// alpha (LayerEffectRenderer) and SetLayerEffectsCommand mutates them. Each effect owns an Enabled toggle
// (per-effect toggle AC) plus its own blend mode/opacity, applied inside the layer's own opacity/mode unit.
public abstract record LayerEffect
{
    /// <summary>
    /// The largest size, distance or width of an effect, in document pixels. A tile is rendered with everything that
    /// reaches into it, so the work and the memory of one tile grow with the square of these: at most about half a
    /// second and a hundred megabytes for one effect.
    /// </summary>
    public const double MaxLengthPx = 1_000;

    internal abstract LayerEffect WithEnabled(bool enabled);

    internal abstract void Validate();
}

// Below-content pass: alpha → translate(distance, angle) → dilate(spread × size) → Gaussian blur → tint →
// composite under the content with a content knockout (no shadow where content alpha is opaque; the shadow
// is scaled by 1 − contentAlpha, so a half-opaque pixel keeps half the shadow — PS default).
public sealed record DropShadowEffect(
    ColorRgba Color,
    float Opacity,
    double DistancePx,
    double AngleDeg,
    double SizePx,
    float SpreadPct,
    BlendMode Mode,
    bool Enabled
) : LayerEffect
{
    internal override LayerEffect WithEnabled(bool enabled) => this with { Enabled = enabled };

    internal override void Validate()
    {
        EffectValidation.Unit("DropShadow.Opacity", Opacity);
        EffectValidation.Length("DropShadow.DistancePx", DistancePx);
        EffectValidation.Finite("DropShadow.AngleDeg", AngleDeg);
        EffectValidation.Length("DropShadow.SizePx", SizePx);
        EffectValidation.Unit("DropShadow.SpreadPct", SpreadPct);
        EffectValidation.Defined("DropShadow.Mode", Mode);
    }
}

// Below-content pass: alpha → dilate(spread) → Gaussian blur(size) → clamp to outside the content
// (× 1 − alpha) → tint → composite under the content.
public sealed record OuterGlowEffect(ColorRgba Color, float Opacity, double SizePx, float SpreadPct, BlendMode Mode, bool Enabled)
    : LayerEffect
{
    internal override LayerEffect WithEnabled(bool enabled) => this with { Enabled = enabled };

    internal override void Validate()
    {
        EffectValidation.Unit("OuterGlow.Opacity", Opacity);
        EffectValidation.Length("OuterGlow.SizePx", SizePx);
        EffectValidation.Unit("OuterGlow.SpreadPct", SpreadPct);
        EffectValidation.Defined("OuterGlow.Mode", Mode);
    }
}

// Above-content pass: signed distance field of the α = 0.5 isocontour → band per alignment (Inside −w..0,
// Center −w/2..w/2, Outside 0..w) with 1 px anti-aliased edges → paint → composite over the content. Only
// SolidPaint is supported in v1; GradientPaint is rejected at validation with a seam note (doc 07 open
// issue 2 keeps effect parity self-basis, and the gradient-stroke path is a documented follow-up).
public sealed record StrokeEffect(
    PaintSpec Paint,
    double WidthPx,
    StrokeAlignment Alignment,
    BlendMode Mode,
    float Opacity,
    bool Enabled
) : LayerEffect
{
    internal override LayerEffect WithEnabled(bool enabled) => this with { Enabled = enabled };

    internal override void Validate()
    {
        EffectValidation.Unit("Stroke.Opacity", Opacity);
        EffectValidation.Length("Stroke.WidthPx", WidthPx);
        EffectValidation.Defined("Stroke.Alignment", Alignment);
        EffectValidation.Defined("Stroke.Mode", Mode);
        if (Paint is not SolidPaint)
            throw new NotSupportedException(
                "StrokeEffect supports SolidPaint only in v1; GradientPaint is a documented follow-up "
                    + "(doc 07 open issue 2, gradient-stroke seam)."
            );
    }
}

internal static class EffectValidation
{
    internal static void Unit(string name, double v)
    {
        if (double.IsNaN(v) || v < 0 || v > 1)
            throw new ArgumentOutOfRangeException(name, v, $"{name} must be in [0, 1]");
    }

    internal static void Length(string name, double v)
    {
        if (double.IsNaN(v) || v < 0 || v > LayerEffect.MaxLengthPx)
            throw new ArgumentOutOfRangeException(name, v, $"{name} must be in [0, {LayerEffect.MaxLengthPx}]");
    }

    internal static void Finite(string name, double v)
    {
        if (!double.IsFinite(v))
            throw new ArgumentOutOfRangeException(name, v, $"{name} must be a finite number");
    }

    internal static void Defined<T>(string name, T v)
        where T : struct, Enum
    {
        if (!Enum.IsDefined(v))
            throw new ArgumentOutOfRangeException(name, v, $"{name} is not a known value");
    }
}
