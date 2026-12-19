// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// hb_ot_shape_normalization_mode_t; Auto is HarfBuzz's default.
internal enum NormalizationMode
{
    None,
    Decomposed,
    ComposedDiacritics,
    ComposedDiacriticsNoShortCircuit,
    Auto,
}

// hb_ot_shape_zero_width_marks_type_t.
internal enum ZeroWidthMarks
{
    None,
    ByGdefEarly,
    ByGdefLate,
}

// hb_ot_shaper_t: what a script's shaper adds to the common pipeline. Each hook HarfBuzz leaves null is a Has* false
// here, so the pipeline can tell a shaper that does nothing from one that does.
internal abstract class ComplexShaper
{
    public abstract string Name { get; }

    public virtual bool HasCollectFeatures => false;

    public virtual bool HasPreprocessText => false;

    public virtual bool HasPostprocessGlyphs => false;

    public virtual bool HasSetupMasks => false;

    public virtual bool HasReorderMarks => false;

    // gpos_tag: when set, GPOS applies only where the font's chosen GPOS script is this tag.
    public virtual uint GposTag => 0;

    public virtual NormalizationMode NormalizationPreference => NormalizationMode.Auto;

    public virtual ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.ByGdefLate;

    public virtual bool FallbackPosition => true;

    public virtual void CollectFeatures(ShapePlanner planner) { }

    public virtual void OverrideFeatures(ShapePlanner planner) { }

    public virtual object? CreateData(ShapePlan plan) => null;

    public virtual void PreprocessText(ShapePlan plan, ShapingBuffer buffer, ShapingFont font) { }

    public virtual void PostprocessGlyphs(ShapePlan plan, ShapingBuffer buffer, ShapingFont font) { }

    public virtual bool Decompose(Normalizer.Context c, int ab, out int a, out int b) =>
        UnicodeProperties.TryDecompose(ab, out a, out b);

    public virtual bool Compose(Normalizer.Context c, int a, int b, out int ab) => UnicodeProperties.TryCompose(a, b, out ab);

    public virtual void SetupMasks(ShapePlan plan, ShapingBuffer buffer, ShapingFont font) { }

    public virtual void ReorderMarks(ShapePlan plan, ShapingBuffer buffer, int start, int end) { }
}
