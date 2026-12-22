// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/var_store.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.Variations;

// The part of one axis in which a variation applies, fully at the peak and less towards both ends.
internal readonly record struct VariationRegion(float Start, float Peak, float End)
{
    // The region of a variation that states its peak only: it grows from the default to the peak and ends there.
    public static VariationRegion To(float peak) => new(Math.Min(peak, 0), peak, Math.Max(peak, 0));

    // A region that does not take part, or whose ends OpenType rules out, leaves the variation as it is.
    public float ScaleAt(float value)
    {
        if (Peak == 0 || value == Peak || Start > Peak || Peak > End || (Start < 0 && End > 0))
        {
            return 1;
        }

        if (value <= Start || value >= End)
        {
            return 0;
        }

        return value < Peak ? (value - Start) / (Peak - Start) : (End - value) / (End - Peak);
    }
}
