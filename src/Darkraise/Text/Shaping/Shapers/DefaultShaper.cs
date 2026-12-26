// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-default.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.Shapers;

// _hb_ot_shaper_default: the common pipeline alone, marks zeroed by GDEF late and fallback positioning on.
internal sealed class DefaultShaper : ComplexShaper
{
    public static DefaultShaper Instance { get; } = new();

    private DefaultShaper() { }

    public override string Name => "default";
}
