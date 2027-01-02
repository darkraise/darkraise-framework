// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/prob.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Entropy;

// A CDF of n symbols is stored as libaom stores it: n - 1 values of 32768 minus the cumulative probability, then 0,
// then the adaptation counter (CDF_SIZE(n) = n + 1 words).
internal static class Cdf
{
    internal const int ProbabilityBits = 15;

    internal const int ProbabilityTop = 1 << ProbabilityBits;

    // One value of update_cdf: before is all ones for a value before the symbol's, 0 from there on.
    internal static ushort Adapted(uint value, int before, int rate) =>
        (ushort)(value + (((ProbabilityTop - value) >> rate) & (uint)before) - ((value >> rate) & ~(uint)before));

    // update_cdf: the rate is 4 + (count > 15) + (count > 31) + (nsymbs > 3), and the counter stops at 32.
    internal static void Update(Span<ushort> cdf, int symbol, int count)
    {
        int counter = cdf[count];
        int rate = 4 + (counter >> 4) + (count > 3 ? 1 : 0);
        int i = 0;
        do
        {
            if (i < symbol)
                cdf[i] += (ushort)((ProbabilityTop - cdf[i]) >> rate);
            else
                cdf[i] -= (ushort)(cdf[i] >> rate);
        } while (++i < count - 1);
        if (counter < 32)
            cdf[count]++;
    }
}
