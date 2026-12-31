// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/pickcdef.c, av1/encoder/pickcdef.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Filters;

// av1_cdef_search as all-intra speeds 6 and 9 run it with enable-cdef=1 (CDEF_ALL, no adaptive CDEF, no screen
// content model, one thread): speed 6 searches CDEF_FAST_SEARCH_LVL4's strengths (primary 0 or 11, secondary 0 or 2)
// over every 64x64 unit and picks the cdef_bits whose strength set costs least; speed 9 picks one strength from the
// quantizer (CDEF_PICK_FROM_Q, cdef_bits 0).
internal static class CdefSearch
{
    private const int StrengthBits = 6;
    private const int UnitMi = 16;
    private const int ProbCostShift = 9;
    private const int RdDivBits = 7;

    // priconv_lvl4 and secconv_lvl3.
    private static ReadOnlySpan<int> Primary => [0, 11];

    private static ReadOnlySpan<int> Secondary => [0, 2];

    private static int TotalStrengths => Primary.Length * Secondary.Length;

    // A test seam: called with each strength index before its unit's error is measured and the token checked.
    [ThreadStatic]
    internal static Action<int>? StrengthHook;

    // av1_pick_cdef_from_qp, skip_cdef 0: one strength from the AC quantizer step, index 0 everywhere.
    internal static CdefParams FromQ(int baseQIndex, int bitDepth, int units, bool isInter = false)
    {
        int q = Quantizer.AcStep(baseQIndex, bitDepth) >> (bitDepth - 8);
        (float yF1, float yF2, float uvF1, float uvF2) = isInter
            ? (
                q * q * -0.0000023593946f + q * 0.0068615186f + 0.02709886f,
                q * q * -0.00000057629734f + q * 0.0013993345f + 0.03831067f,
                q * q * -0.0000007095069f + q * 0.0034628846f + 0.00887099f,
                q * q * 0.00000023874085f + q * 0.00028223585f + 0.05576307f
            )
            : (
                q * q * 0.0000033731974f + q * 0.008070594f + 0.0187634f,
                q * q * 0.0000029167343f + q * 0.0027798624f + 0.0079405f,
                q * q * -0.0000130790995f + q * 0.012892405f - 0.00748388f,
                q * q * 0.0000032651783f + q * 0.00035520183f + 0.00228092f
            );
        return new CdefParams(Damping(baseQIndex), Bits: 0, [StrengthOf(yF1, yF2)], [StrengthOf(uvF1, uvF2)], new int[units]);
    }

    private static int StrengthOf(float first, float second) =>
        Math.Clamp(RoundF(first), 0, 15) * Cdef.SecStrengths + Math.Clamp(RoundF(second), 0, 3);

    // roundf: half away from zero.
    private static int RoundF(float value) => (int)MathF.Round(value, MidpointRounding.AwayFromZero);

    internal static int Damping(int baseQIndex) => 3 + (baseQIndex >> 6);

    // The search of speed 6 over the deblocked reconstruction against the source (both at the coded size), with the
    // frame's rdmult. A unit whose blocks all skip keeps index 0 and is never filtered.
    internal static CdefParams Search(
        Av1Plane[] source,
        Av1Plane[] reconstruction,
        int subX,
        int subY,
        Func<int, int, bool> skip,
        int miRows,
        int miCols,
        int bitDepth,
        int baseQIndex,
        int rdmult,
        CancellationToken cancellationToken
    )
    {
        int planes = reconstruction.Length;
        int coeffShift = Math.Max(bitDepth - 8, 0);
        int damping = Damping(baseQIndex);
        int nvfb = (miRows + UnitMi - 1) / UnitMi;
        int nhfb = (miCols + UnitMi - 1) / UnitMi;
        int total = TotalStrengths;
        var mse = new ulong[2][];
        mse[0] = AllocationHook.Allocate<ulong>((long)nvfb * nhfb * total);
        mse[1] = AllocationHook.Allocate<ulong>((long)nvfb * nhfb * total);
        var unitIndex = new int[nvfb * nhfb];
        ushort[] buffer = AllocationHook.Allocate<ushort>(Cdef.BufferSize);
        ushort[] filtered = AllocationHook.Allocate<ushort>(64 * 64);
        Span<CdefBlock> list = stackalloc CdefBlock[Cdef.Blocks * Cdef.Blocks];
        Span<int> dir = stackalloc int[Cdef.Blocks * Cdef.Blocks];
        Span<int> variance = stackalloc int[Cdef.Blocks * Cdef.Blocks];

        // cdef_mse_calc_frame: units whose blocks all skip are left out.
        int sbCount = 0;
        for (int fbr = 0; fbr < nvfb; fbr++)
        {
            for (int fbc = 0; fbc < nhfb; fbc++)
            {
                int count = Cdef.ComputeList(skip, miRows, miCols, fbr * UnitMi, fbc * UnitMi, list);
                if (count == 0)
                    continue;
                dir.Clear();
                variance.Clear();
                bool dirInit = false;
                for (int p = 0; p < planes; p++)
                {
                    int xdec = p == 0 ? 0 : subX;
                    int ydec = p == 0 ? 0 : subY;
                    int hsize = Math.Min(UnitMi, miCols - fbc * UnitMi) << (2 - xdec);
                    int vsize = Math.Min(UnitMi, miRows - fbr * UnitMi) << (2 - ydec);
                    int row = fbr * 64 >> ydec;
                    int col = fbc * 64 >> xdec;
                    Cdef.FillInput(buffer, reconstruction[p], row, col, hsize, vsize);
                    for (int gi = 0; gi < total; gi++)
                    {
                        StrengthHook?.Invoke(gi);
                        cancellationToken.ThrowIfCancellationRequested();
                        int level = Primary[gi / Secondary.Length];
                        int sec = Secondary[gi % Secondary.Length];
                        Cdef.FilterUnit(
                            filtered,
                            0,
                            0,
                            buffer,
                            xdec,
                            ydec,
                            dir,
                            variance,
                            search: true,
                            ref dirInit,
                            p,
                            list[..count],
                            level,
                            sec + (sec == 3 ? 1 : 0),
                            damping,
                            coeffShift
                        );
                        ulong error = Error(source[p], row, col, filtered, list[..count], xdec, ydec) >> (2 * coeffShift);
                        if (p < 2)
                            mse[p][sbCount * total + gi] = error;
                        else
                            mse[1][sbCount * total + gi] += error;
                    }
                }

                unitIndex[sbCount++] = fbr * nhfb + fbc;
            }
        }

        // The number of signalling bits whose joint strength search costs least.
        int joint = planes > 1 ? total * total : total;
        int maxBits = joint == 1 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)(joint - 1));
        ulong bestRd = ulong.MaxValue;
        int bits = 0;
        int[] luma = new int[8];
        int[] chroma = new int[8];
        for (int i = 0; i <= 3 && i <= maxBits; i++)
        {
            var bestLuma = new int[8];
            var bestChroma = new int[8];
            int strengths = 1 << i;
            ulong totalMse =
                planes > 1
                    ? JointSearchDual(bestLuma, bestChroma, strengths, mse, sbCount, total)
                    : JointSearch(bestLuma, strengths, mse[0], sbCount, total);
            int totalBits = sbCount * i + strengths * StrengthBits * (planes > 1 ? 2 : 1);
            long rate = (long)totalBits << ProbCostShift;
            ulong rd =
                (ulong)((rate * rdmult + (1L << (ProbCostShift - 1))) >> ProbCostShift) + totalMse * 16 * (1UL << RdDivBits);
            if (rd < bestRd)
            {
                bestRd = rd;
                bits = i;
                bestLuma.AsSpan(0, strengths).CopyTo(luma);
                if (planes > 1)
                    bestChroma.AsSpan(0, strengths).CopyTo(chroma);
            }
        }

        int count1 = 1 << bits;
        var units = new int[nvfb * nhfb];
        for (int i = 0; i < sbCount; i++)
        {
            ulong best = ulong.MaxValue;
            int bestGi = 0;
            for (int gi = 0; gi < count1; gi++)
            {
                ulong current = mse[0][i * total + luma[gi]];
                if (planes > 1)
                    current += mse[1][i * total + chroma[gi]];
                if (current < best)
                {
                    bestGi = gi;
                    best = current;
                }
            }

            units[unitIndex[i]] = bestGi;
        }

        var lumaStrengths = new int[count1];
        var chromaStrengths = new int[count1];
        for (int j = 0; j < count1; j++)
        {
            lumaStrengths[j] = Stored(luma[j]);
            chromaStrengths[j] = planes > 1 ? Stored(chroma[j]) : 0;
        }

        return new CdefParams(damping, bits, lumaStrengths, chromaStrengths, units);
    }

    // STORE_CDEF_FILTER_STRENGTH: a search index as the signalled primary * 4 + secondary.
    private static int Stored(int index) =>
        Primary[index / Secondary.Length] * Cdef.SecStrengths + Secondary[index % Secondary.Length];

    // The squared error of the packed filtered blocks against the source.
    private static ulong Error(
        Av1Plane source,
        int row,
        int col,
        ReadOnlySpan<ushort> filtered,
        ReadOnlySpan<CdefBlock> list,
        int xdec,
        int ydec
    )
    {
        int bw = 8 >> xdec;
        int bh = 8 >> ydec;
        ulong sum = 0;
        for (int bi = 0; bi < list.Length; bi++)
        {
            int y0 = row + list[bi].By * bh;
            int x0 = col + list[bi].Bx * bw;
            for (int y = 0; y < bh; y++)
            {
                for (int x = 0; x < bw; x++)
                {
                    int d = source.Samples[(y0 + y) * source.Width + x0 + x] - filtered[bi * bw * bh + y * bw + x];
                    sum += (ulong)(d * d);
                }
            }
        }

        return sum;
    }

    // search_one: the strength to add to the nbStrengths already chosen.
    private static ulong SearchOne(int[] lev, int nbStrengths, ulong[] mse, int sbCount, int total)
    {
        Span<ulong> totals = stackalloc ulong[total];
        totals.Clear();
        for (int i = 0; i < sbCount; i++)
        {
            ulong bestMse = 1UL << 63;
            for (int gi = 0; gi < nbStrengths; gi++)
                bestMse = Math.Min(bestMse, mse[i * total + lev[gi]]);
            for (int j = 0; j < total; j++)
                totals[j] += Math.Min(bestMse, mse[i * total + j]);
        }

        ulong bestTotal = 1UL << 63;
        int bestId = 0;
        for (int j = 0; j < total; j++)
        {
            if (totals[j] < bestTotal)
            {
                bestTotal = totals[j];
                bestId = j;
            }
        }

        lev[nbStrengths] = bestId;
        return bestTotal;
    }

    // search_one_dual: the luma and chroma strength pair to add.
    private static ulong SearchOneDual(int[] lev0, int[] lev1, int nbStrengths, ulong[][] mse, int sbCount, int total)
    {
        Span<ulong> totals = stackalloc ulong[total * total];
        totals.Clear();
        for (int i = 0; i < sbCount; i++)
        {
            ulong bestMse = 1UL << 63;
            for (int gi = 0; gi < nbStrengths; gi++)
                bestMse = Math.Min(bestMse, mse[0][i * total + lev0[gi]] + mse[1][i * total + lev1[gi]]);
            for (int j = 0; j < total; j++)
            {
                for (int k = 0; k < total; k++)
                    totals[j * total + k] += Math.Min(bestMse, mse[0][i * total + j] + mse[1][i * total + k]);
            }
        }

        ulong bestTotal = 1UL << 63;
        int best0 = 0;
        int best1 = 0;
        for (int j = 0; j < total; j++)
        {
            for (int k = 0; k < total; k++)
            {
                if (totals[j * total + k] < bestTotal)
                {
                    bestTotal = totals[j * total + k];
                    best0 = j;
                    best1 = k;
                }
            }
        }

        lev0[nbStrengths] = best0;
        lev1[nbStrengths] = best1;
        return bestTotal;
    }

    // joint_strength_search with a fast pick method: greedy, no refinement.
    private static ulong JointSearch(int[] best, int nbStrengths, ulong[] mse, int sbCount, int total)
    {
        ulong bestTotal = 1UL << 63;
        for (int i = 0; i < nbStrengths; i++)
            bestTotal = SearchOne(best, i, mse, sbCount, total);
        return bestTotal;
    }

    // joint_strength_search_dual: greedy, then each chosen pair reconsidered four times over.
    private static ulong JointSearchDual(int[] best0, int[] best1, int nbStrengths, ulong[][] mse, int sbCount, int total)
    {
        ulong bestTotal = 1UL << 63;
        for (int i = 0; i < nbStrengths; i++)
            bestTotal = SearchOneDual(best0, best1, i, mse, sbCount, total);
        for (int i = 0; i < 4 * nbStrengths; i++)
        {
            for (int j = 0; j < nbStrengths - 1; j++)
            {
                best0[j] = best0[j + 1];
                best1[j] = best1[j + 1];
            }

            bestTotal = SearchOneDual(best0, best1, nbStrengths - 1, mse, sbCount, total);
        }

        return bestTotal;
    }
}
