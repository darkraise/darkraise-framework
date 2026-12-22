// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/picklpf.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Quant;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Filters;

// av1_pick_filter_level as speeds 6 and 9 run it: their lpf_pick is LPF_PICK_FROM_Q, so the levels follow from the
// key frame's base_q_idx in closed form and no level is tried on the reconstruction. Sharpness is the all-intra
// default 0, one pass (no two-pass level cap) and no adaptive sharpness.
internal static class DeblockSearch
{
    private const int MaxLoopFilter = 63;

    internal static LoopFilterLevels Pick(int baseQIndex, int bitDepth)
    {
        int q = Quantizer.AcStep(baseQIndex, bitDepth);
        int guess = bitDepth switch
        {
            8 => (q * 17563 - 421574 + (1 << 17)) >> 18,
            10 => ((q * 20723 + 4060632 + (1 << 19)) >> 20) - 4,
            _ => ((q * 20723 + 16242526 + (1 << 21)) >> 22) - 4,
        };
        int level = Math.Clamp(guess, 0, MaxLoopFilter);
        return new LoopFilterLevels(level, level, level, level, Sharpness: 0);
    }
}
