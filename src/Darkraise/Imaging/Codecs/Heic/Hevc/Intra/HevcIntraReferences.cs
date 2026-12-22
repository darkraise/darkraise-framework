// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComPattern.cpp, source/Lib/TLibCommon/TComPrediction.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Intra;

// The neighbouring samples p[x][y] of an nTbS x nTbS block as one line of 4 * nTbS + 1 samples: index 0 is
// p[-1][2nTbS-1] (bottom of the left column), index 2nTbS - 1 - y is p[-1][y], index 2nTbS the corner p[-1][-1], and
// index 2nTbS + 1 + x is p[x][-1]. That is the order in which 8.4.4.2.2 substitutes and 8.4.4.2.3 filters.
internal static class HevcIntraReferences
{
    internal static int Length(int size) => (4 * size) + 1;

    // 8.4.4.2.2 (HM's fillReferenceSamples): with no sample available every sample is 1 << (bitDepth - 1); else an
    // unavailable first sample takes the first available one in line order, and every other unavailable sample takes
    // its predecessor's value.
    internal static void Substitute(Span<ushort> line, ReadOnlySpan<bool> available, int bitDepth)
    {
        int first = available.IndexOf(true);
        if (first < 0)
        {
            line.Fill((ushort)(1 << (bitDepth - 1)));
            return;
        }

        if (first > 0)
            line[0] = line[first];
        for (int i = 1; i < line.Length; i++)
        {
            if (!available[i])
                line[i] = line[i - 1];
        }
    }

    // filterFlag of 8.4.4.2.3 (HM's filteringIntraReferenceSamples): luma only in 4:2:0 and 4:0:0; never for DC or
    // 4x4; else when the mode is further from horizontal and vertical than intraHorVerDistThres[nTbS].
    internal static bool ShouldFilter(int mode, int log2Size, bool luma)
    {
        if (!luma || mode == HevcIntraPredictor.Dc || log2Size == 2)
            return false;
        int distance = Math.Min(Math.Abs(mode - HevcIntraPredictor.Vertical), Math.Abs(mode - HevcIntraPredictor.Horizontal));
        int threshold = log2Size switch
        {
            3 => 7,
            4 => 1,
            _ => 0,
        };
        return distance > threshold;
    }

    // biIntFlag of 8.4.4.2.3: strong_intra_smoothing_enabled_flag, a 32x32 luma block, and both edges within
    // 1 << (BitDepthY - 5) of a straight line from the corner.
    internal static bool UseStrongSmoothing(ReadOnlySpan<ushort> line, int log2Size, int bitDepth)
    {
        if (log2Size != 5)
            return false;
        int size = 1 << log2Size;
        int corner = line[2 * size];
        int threshold = 1 << (bitDepth - 5);
        return Math.Abs(corner + line[0] - (2 * line[size])) < threshold
            && Math.Abs(corner + line[4 * size] - (2 * line[3 * size])) < threshold;
    }

    // 8.4.4.2.3 (HM's initIntraPatternChType): the [1 2 1] filter along the line with both ends kept, or with strong
    // smoothing the two straight lines from the corner to each far end.
    internal static void Filter(ReadOnlySpan<ushort> line, Span<ushort> filtered, int log2Size, bool strong)
    {
        int size = 1 << log2Size;
        int last = 4 * size;
        filtered[0] = line[0];
        filtered[last] = line[last];
        if (strong)
        {
            int corner = line[2 * size];
            int shift = log2Size + 1;
            int round = size;
            filtered[2 * size] = (ushort)corner;
            for (int i = 1; i < 2 * size; i++)
            {
                filtered[i] = (ushort)((((2 * size) - i) * line[0] + (i * corner) + round) >> shift);
                filtered[(2 * size) + i] = (ushort)((((2 * size) - i) * corner + (i * line[last]) + round) >> shift);
            }

            return;
        }

        for (int i = 1; i < last; i++)
            filtered[i] = (ushort)((line[i - 1] + (2 * line[i]) + line[i + 1] + 2) >> 2);
    }
}
