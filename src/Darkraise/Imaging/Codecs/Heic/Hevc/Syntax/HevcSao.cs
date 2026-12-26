// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibDecoder/TDecSbac.cpp, source/Lib/TLibDecoder/TDecSlice.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

// One CTB's SAO parameters for one component (7.4.9.3): SaoTypeIdx, the band position or edge class, and
// SaoOffsetVal[1..4] with their signs (edge offsets 2 and 3 negative).
internal struct HevcSaoParameters
{
    internal const int Off = 0;
    internal const int Band = 1;
    internal const int Edge = 2;

    internal int Type;
    internal int BandPosition;
    internal int EdgeClass;
    internal int Offset0;
    internal int Offset1;
    internal int Offset2;
    internal int Offset3;
}

// sao() of 7.3.8.3, as HM's parseSAOBlkParam reads it.
internal static class HevcSao
{
    // parameters holds the picture's CTBs, three components each; left and up name the CTBs a merge may copy, or -1
    // when that neighbour is outside the slice or tile.
    internal static void Read(
        HevcCabacDecoder decoder,
        Span<byte> contexts,
        HevcSaoParameters[] parameters,
        int ctb,
        int left,
        int up,
        ReadOnlySpan<bool> enabled,
        int components,
        ReadOnlySpan<int> bitDepths,
        HevcCtuTrace? trace,
        int x,
        int y
    )
    {
        bool mergeLeft = left >= 0 && decoder.DecodeBin(ref contexts[HevcContexts.SaoMergeFlag]) != 0;
        bool mergeUp = !mergeLeft && up >= 0 && decoder.DecodeBin(ref contexts[HevcContexts.SaoMergeFlag]) != 0;
        if (mergeLeft || mergeUp)
        {
            int source = mergeLeft ? left : up;
            for (int c = 0; c < components; c++)
            {
                parameters[(ctb * 3) + c] = enabled[c] ? parameters[(source * 3) + c] : default;
                if (enabled[c])
                    trace?.Add("sao", x, y, $" {c} 2 {(mergeLeft ? 0 : 1)} 0 0,0,0,0");
                else
                    trace?.Add("sao", x, y, $" {c} 0 0 0 0,0,0,0");
            }

            return;
        }

        Span<int> offsets = stackalloc int[4];
        for (int c = 0; c < components; c++)
        {
            ref HevcSaoParameters p = ref parameters[(ctb * 3) + c];
            p = default;
            if (!enabled[c])
            {
                trace?.Add("sao", x, y, $" {c} 0 0 0 0,0,0,0");
                continue;
            }

            if (c == 2)
            {
                p.Type = parameters[(ctb * 3) + 1].Type;
            }
            else if (decoder.DecodeBin(ref contexts[HevcContexts.SaoTypeIdx]) != 0)
            {
                p.Type = decoder.DecodeBypass() == 0 ? HevcSaoParameters.Band : HevcSaoParameters.Edge;
            }

            if (p.Type == HevcSaoParameters.Off)
            {
                trace?.Add("sao", x, y, $" {c} 0 0 0 0,0,0,0");
                continue;
            }

            int maximum = (1 << (Math.Min(bitDepths[c], 10) - 5)) - 1;
            for (int i = 0; i < 4; i++)
                offsets[i] = ReadOffsetAbs(decoder, maximum);

            if (p.Type == HevcSaoParameters.Band)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (offsets[i] != 0 && decoder.DecodeBypass() != 0)
                        offsets[i] = -offsets[i];
                }

                p.BandPosition = (int)decoder.DecodeBypassBins(5);
            }
            else
            {
                offsets[2] = -offsets[2];
                offsets[3] = -offsets[3];
                p.EdgeClass = c == 2 ? parameters[(ctb * 3) + 1].EdgeClass : (int)decoder.DecodeBypassBins(2);
            }

            // SaoOffsetVal scales by log2_sao_offset_scale, a range extension: 0 here.
            p.Offset0 = offsets[0];
            p.Offset1 = offsets[1];
            p.Offset2 = offsets[2];
            p.Offset3 = offsets[3];
            if (trace is not null)
            {
                int typeIdc = p.Type == HevcSaoParameters.Band ? 4 : p.EdgeClass;
                trace.Add("sao", x, y, $" {c} 1 {typeIdc} {p.BandPosition} {p.Offset0},{p.Offset1},{p.Offset2},{p.Offset3}");
            }
        }
    }

    // sao_offset_abs: truncated unary in bypass bins, cMax (1 << (Min(bitDepth, 10) - 5)) - 1.
    private static int ReadOffsetAbs(HevcCabacDecoder decoder, int maximum)
    {
        int value = 0;
        while (value < maximum && decoder.DecodeBypass() != 0)
            value++;
        return value;
    }
}
