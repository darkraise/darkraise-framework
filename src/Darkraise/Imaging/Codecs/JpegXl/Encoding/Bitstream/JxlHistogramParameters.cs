// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_ans_params.h, enc_ans.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

internal enum JxlClustering
{
    Fastest,
    Fast,
    Best,
}

internal enum JxlUintMethod
{
    None,
    Fastest,
    Fast,
    ContextMap,
    Best,
}

internal enum JxlLz77Method
{
    None,
    RunLength,
    BackwardReferences,
    Optimal,
}

internal enum JxlHistogramStrategy
{
    Fast,
    Approximate,
    Precise,
}

// How BuildCodes searches, libjxl's HistogramParams. The members' order is libjxl's, so the values of a trace's
// "code/<n>/params" record cast to these enums. Defaults are libjxl's defaults.
internal sealed record JxlHistogramParameters
{
    public JxlClustering Clustering { get; init; } = JxlClustering.Best;

    public JxlUintMethod UintMethod { get; init; } = JxlUintMethod.Best;

    public JxlLz77Method Lz77 { get; init; } = JxlLz77Method.RunLength;

    public JxlHistogramStrategy Strategy { get; init; } = JxlHistogramStrategy.Precise;

    // The row length of the samples of each stream, for LZ77's row distances; empty where the tokens are not samples.
    public IReadOnlyList<int> ImageWidths { get; init; } = [];

    public int MaxHistograms { get; init; } = int.MaxValue;

    public bool ForceHuffman { get; init; }

    // The tree and the samples of a frame's modular streams (HistogramParams::ForModular at the efforts in scope).
    public static JxlHistogramParameters ForModular(JxlEncoderParameters parameters) =>
        new()
        {
            Clustering = JxlClustering.Fast,
            Strategy = JxlHistogramStrategy.Approximate,
            Lz77 = JxlLz77Method.None,
            UintMethod =
                parameters.ExtraDcPrecision != 0 || (parameters.Kind == JxlFrameKind.Lossless && parameters.Effort >= 5)
                    ? JxlUintMethod.Fast
                    : JxlUintMethod.None,
        };

    // The coefficients of a VarDCT frame, at every effort in scope.
    public static JxlHistogramParameters Coefficients { get; } =
        new()
        {
            Clustering = JxlClustering.Fast,
            Strategy = JxlHistogramStrategy.Approximate,
            Lz77 = JxlLz77Method.None,
            UintMethod = JxlUintMethod.None,
        };
}
