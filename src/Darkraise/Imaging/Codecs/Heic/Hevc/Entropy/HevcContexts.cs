// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/ContextTables.h, source/Lib/TLibCommon/ContextModel.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;

// The context variables of an intra slice, one state byte each (HevcCabacDecoder's form), laid out as HM's TDecSbac
// lays out its context buffers so the syntax parser can use HM's indexes: each element's block holds HM's full count,
// including entries an intra Main slice never reads (HM's CNU, 154), such as the range extensions' fifth chroma cbf
// and transform-skip significance contexts. Only the I-slice row of each table is kept: a P or B slice is malformed
// (D2), so initType is always 0 and cabac_init_flag never applies.
internal static class HevcContexts
{
    internal const int SaoMergeFlag = 0;

    internal const int SaoTypeIdx = 1;

    internal const int SplitCuFlag = 2;

    internal const int CuTransquantBypassFlag = 5;

    internal const int PartSize = 6;

    internal const int IntraPredMode = 10;

    internal const int ChromaPredMode = 11;

    internal const int TransSubdivFlag = 13;

    internal const int QtCbf = 16;

    internal const int DeltaQp = 26;

    internal const int TransformSkipFlag = 29;

    internal const int LastX = 31;

    internal const int LastY = 61;

    internal const int SigCoeffGroupFlag = 91;

    internal const int SigFlag = 95;

    internal const int OneFlag = 139;

    internal const int AbsFlag = 163;

    internal const int Count = 169;

    // 9.3.2.2: every context of a slice (or of a substream without WPP inheritance) from its initValue at SliceQpY.
    internal static void Initialize(Span<byte> contexts, int sliceQpY)
    {
        ReadOnlySpan<byte> initValues = InitValues;
        for (int i = 0; i < Count; i++)
            contexts[i] = InitialState(sliceQpY, initValues[i]);
    }

    // 9.3.2.2: pStateIdx << 1 | valMps of one context from its initValue at SliceQpY, which is clipped to 0..51.
    internal static byte InitialState(int qp, int initValue)
    {
        qp = Math.Clamp(qp, 0, 51);
        int slope = ((initValue >> 4) * 5) - 45;
        int offset = ((initValue & 15) << 3) - 16;
        int initState = Math.Min(Math.Max(1, ((slope * qp) >> 4) + offset), 126);
        int mps = initState >= 64 ? 1 : 0;
        return (byte)(((mps == 1 ? initState - 64 : 63 - initState) << 1) + mps);
    }

    // csharpier-ignore
    private static ReadOnlySpan<byte> InitValues =>
    [
        153, // SaoMergeFlag
        200, // SaoTypeIdx
        139, 141, 157, // SplitCuFlag
        154, // CuTransquantBypassFlag
        184, 154, 154, 154, // PartSize
        184, // IntraPredMode
        63, 139, // ChromaPredMode
        153, 138, 138, // TransSubdivFlag
        111, 141, 154, 154, 154, 94, 138, 182, 154, 154, // QtCbf
        154, 154, 154, // DeltaQp
        139, 139, // TransformSkipFlag
        110, 110, 124, 125, 140, 153, 125, 127, 140, 109, 111, 143, 127, 111, 79, // LastX
        108, 123, 63, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154,
        110, 110, 124, 125, 140, 153, 125, 127, 140, 109, 111, 143, 127, 111, 79, // LastY
        108, 123, 63, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154,
        91, 171, 134, 141, // SigCoeffGroupFlag
        111, 111, 125, 110, 110, 94, 124, 108, 124, 107, 125, 141, 179, 153, 125, // SigFlag
        107, 125, 141, 179, 153, 125, 107, 125, 141, 179, 153, 125, 141, 140, 139,
        182, 182, 152, 136, 152, 136, 153, 136, 139, 111, 136, 139, 111, 111,
        140, 92, 137, 138, 140, 152, 138, 139, 153, 74, 149, 92, 139, 107, 122, // OneFlag
        152, 140, 179, 166, 182, 140, 227, 122, 197,
        138, 153, 136, 167, 152, 152, // AbsFlag
    ];
}
