// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/ContextTables.h, source/Lib/TLibCommon/ContextModel.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;

// The context variables of a slice, one state byte each (HevcCabacDecoder's form), laid out as HM's TDecSbac
// lays out its context buffers so the syntax parser can use HM's indexes: each element's block holds HM's full count,
// including entries a Main slice never reads (HM's CNU, 154), such as the range extensions' fifth chroma cbf
// and transform-skip significance contexts. The contexts of an intra slice come first; those that only P and B slices
// read follow them.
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

    internal const int CuSkipFlag = 169;

    internal const int PredModeFlag = 172;

    internal const int MergeFlag = 173;

    internal const int MergeIdx = 174;

    internal const int InterPredIdc = 175;

    internal const int RefIdx = 180;

    internal const int MvpFlag = 182;

    internal const int RqtRootCbf = 183;

    internal const int AbsMvdGreater0Flag = 184;

    internal const int AbsMvdGreater1Flag = 185;

    internal const int InterCount = 186;

    // 9.3.2.2: every context of a slice (or of a substream without WPP inheritance) from its initValue at SliceQpY.
    internal static void Initialize(Span<byte> contexts, int sliceQpY) => Initialize(contexts[..Count], sliceQpY, 0);

    // The same with the row of initType, which is 0 in an intra slice.
    internal static void Initialize(Span<byte> contexts, int sliceQpY, int initType)
    {
        ReadOnlySpan<byte> initValues = initType switch
        {
            0 => InitValues,
            1 => InitValuesOfType1,
            _ => InitValuesOfType2,
        };
        if (initType == 0)
            contexts = contexts[..Count];
        for (int i = 0; i < contexts.Length; i++)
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

    // initType 1: P slices, and B slices with cabac_init_flag.
    // csharpier-ignore
    private static ReadOnlySpan<byte> InitValuesOfType1 =>
    [
        153, // SaoMergeFlag
        185, // SaoTypeIdx
        107, 139, 126, // SplitCuFlag
        154, // CuTransquantBypassFlag
        154, 139, 154, 154, // PartSize
        154, // IntraPredMode
        152, 139, // ChromaPredMode
        124, 138, 94, // TransSubdivFlag
        153, 111, 154, 154, 154, 149, 107, 167, 154, 154, // QtCbf
        154, 154, 154, // DeltaQp
        139, 139, // TransformSkipFlag
        125, 110, 94, 110, 95, 79, 125, 111, 110, 78, 110, 111, 111, 95, 94, // LastX
        108, 123, 108, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154,
        125, 110, 94, 110, 95, 79, 125, 111, 110, 78, 110, 111, 111, 95, 94, // LastY
        108, 123, 108, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154,
        121, 140, 61, 154, // SigCoeffGroupFlag
        155, 154, 139, 153, 139, 123, 123, 63, 153, 166, 183, 140, 136, 153, 154, // SigFlag
        166, 183, 140, 136, 153, 154, 166, 183, 140, 136, 153, 154, 140, 170, 153,
        123, 123, 107, 121, 107, 121, 167, 151, 183, 140, 151, 183, 140, 140,
        154, 196, 196, 167, 154, 152, 167, 182, 182, 134, 149, 136, 153, 121, 136, // OneFlag
        137, 169, 194, 166, 167, 154, 167, 137, 182,
        107, 167, 91, 122, 107, 167, // AbsFlag
        197, 185, 201, // CuSkipFlag
        149, // PredModeFlag
        110, // MergeFlag
        122, // MergeIdx
        95, 79, 63, 31, 31, // InterPredIdc
        153, 153, // RefIdx
        168, // MvpFlag
        79, // RqtRootCbf
        140, 198, // AbsMvdGreater0Flag, AbsMvdGreater1Flag
    ];

    // initType 2: B slices, and P slices with cabac_init_flag.
    // csharpier-ignore
    private static ReadOnlySpan<byte> InitValuesOfType2 =>
    [
        153, // SaoMergeFlag
        160, // SaoTypeIdx
        107, 139, 126, // SplitCuFlag
        154, // CuTransquantBypassFlag
        154, 139, 154, 154, // PartSize
        183, // IntraPredMode
        152, 139, // ChromaPredMode
        224, 167, 122, // TransSubdivFlag
        153, 111, 154, 154, 154, 149, 92, 167, 154, 154, // QtCbf
        154, 154, 154, // DeltaQp
        139, 139, // TransformSkipFlag
        125, 110, 124, 110, 95, 94, 125, 111, 111, 79, 125, 126, 111, 111, 79, // LastX
        108, 123, 93, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154,
        125, 110, 124, 110, 95, 94, 125, 111, 111, 79, 125, 126, 111, 111, 79, // LastY
        108, 123, 93, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154, 154,
        121, 140, 61, 154, // SigCoeffGroupFlag
        170, 154, 139, 153, 139, 123, 123, 63, 124, 166, 183, 140, 136, 153, 154, // SigFlag
        166, 183, 140, 136, 153, 154, 166, 183, 140, 136, 153, 154, 140, 170, 153,
        138, 138, 122, 121, 122, 121, 167, 151, 183, 140, 151, 183, 140, 140,
        154, 196, 167, 167, 154, 152, 167, 182, 182, 134, 149, 136, 153, 121, 136, // OneFlag
        122, 169, 208, 166, 167, 154, 152, 167, 182,
        107, 167, 91, 107, 107, 167, // AbsFlag
        197, 185, 201, // CuSkipFlag
        134, // PredModeFlag
        154, // MergeFlag
        137, // MergeIdx
        95, 79, 63, 31, 31, // InterPredIdc
        153, 153, // RefIdx
        168, // MvpFlag
        79, // RqtRootCbf
        169, 198, // AbsMvdGreater0Flag, AbsMvdGreater1Flag
    ];
}
