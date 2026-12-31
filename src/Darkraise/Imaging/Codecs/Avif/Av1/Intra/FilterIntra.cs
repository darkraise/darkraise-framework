// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/reconintra.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Intra;

// FILTER_INTRA_MODE, in libaom's order.
internal enum FilterIntraMode
{
    Dc,
    V,
    H,
    D157,
    Paeth,
}

// The recursive filter intra predictor (highbd_filter_intra_predictor): each 4x2 cell from its seven neighbours.
internal static class FilterIntra
{
    // av1_filter_intra_taps[mode][k][7 taps and a pad].
    // csharpier-ignore-start
    private static ReadOnlySpan<sbyte> Taps =>
    [
        -6, 10, 0, 0, 0, 12, 0, 0, -5, 2, 10, 0, 0, 9, 0, 0, -3, 1, 1, 10, 0, 7, 0, 0, -3, 1, 1, 2, 10, 5, 0, 0,
        -4, 6, 0, 0, 0, 2, 12, 0, -3, 2, 6, 0, 0, 2, 9, 0, -3, 2, 2, 6, 0, 2, 7, 0, -3, 1, 2, 2, 6, 3, 5, 0,
        -10, 16, 0, 0, 0, 10, 0, 0, -6, 0, 16, 0, 0, 6, 0, 0, -4, 0, 0, 16, 0, 4, 0, 0, -2, 0, 0, 0, 16, 2, 0, 0,
        -10, 16, 0, 0, 0, 0, 10, 0, -6, 0, 16, 0, 0, 0, 6, 0, -4, 0, 0, 16, 0, 0, 4, 0, -2, 0, 0, 0, 16, 0, 2, 0,
        -8, 8, 0, 0, 0, 16, 0, 0, -8, 0, 8, 0, 0, 16, 0, 0, -8, 0, 0, 8, 0, 16, 0, 0, -8, 0, 0, 0, 8, 16, 0, 0,
        -4, 4, 0, 0, 0, 0, 16, 0, -4, 0, 4, 0, 0, 0, 16, 0, -4, 0, 0, 4, 0, 0, 16, 0, -4, 0, 0, 0, 4, 0, 16, 0,
        -2, 8, 0, 0, 0, 10, 0, 0, -1, 3, 8, 0, 0, 6, 0, 0, -1, 2, 3, 8, 0, 4, 0, 0, 0, 1, 2, 3, 8, 2, 0, 0,
        -1, 4, 0, 0, 0, 3, 10, 0, -1, 3, 4, 0, 0, 4, 6, 0, -1, 2, 3, 4, 0, 4, 4, 0, -1, 2, 2, 3, 4, 3, 3, 0,
        -12, 14, 0, 0, 0, 14, 0, 0, -10, 0, 14, 0, 0, 12, 0, 0, -9, 0, 0, 14, 0, 11, 0, 0, -8, 0, 0, 0, 14, 10, 0, 0,
        -10, 12, 0, 0, 0, 0, 14, 0, -9, 1, 12, 0, 0, 0, 12, 0, -8, 0, 0, 12, 0, 1, 11, 0, -7, 0, 0, 1, 12, 1, 9, 0,
    ];
    // csharpier-ignore-end

    // fimode_to_intradir: the PREDICTION_MODE a filter intra block counts as for its transform type.
    internal static PredictionMode Direction(FilterIntraMode mode) =>
        mode switch
        {
            FilterIntraMode.V => PredictionMode.V,
            FilterIntraMode.H => PredictionMode.H,
            FilterIntraMode.D157 => PredictionMode.D157,
            _ => PredictionMode.Dc,
        };

    // above[aboveLeft] is the above-left sample, the above row follows it; left[leftStart] is the first left sample.
    [SkipLocalsInit]
    internal static void Predict(
        Span<ushort> dest,
        int offset,
        int stride,
        TxSize txSize,
        ReadOnlySpan<ushort> above,
        int aboveLeft,
        ReadOnlySpan<ushort> left,
        int leftStart,
        FilterIntraMode mode,
        int bitDepth
    )
    {
        int bw = TxSizes.Width(txSize);
        int bh = TxSizes.Height(txSize);
        Span<ushort> buffer = stackalloc ushort[33 * 33];
        for (int r = 0; r < bh; r++)
            buffer[(r + 1) * 33] = left[leftStart + r];
        above.Slice(aboveLeft, bw + 1).CopyTo(buffer);
        int max = (1 << bitDepth) - 1;
        ReadOnlySpan<sbyte> taps = Taps.Slice((int)mode * 64, 64);
        for (int r = 1; r < bh + 1; r += 2)
        {
            for (int c = 1; c < bw + 1; c += 4)
            {
                int p0 = buffer[(r - 1) * 33 + c - 1];
                int p1 = buffer[(r - 1) * 33 + c];
                int p2 = buffer[(r - 1) * 33 + c + 1];
                int p3 = buffer[(r - 1) * 33 + c + 2];
                int p4 = buffer[(r - 1) * 33 + c + 3];
                int p5 = buffer[r * 33 + c - 1];
                int p6 = buffer[(r + 1) * 33 + c - 1];
                for (int k = 0; k < 8; k++)
                {
                    ReadOnlySpan<sbyte> t = taps.Slice(k * 8, 8);
                    int pr = t[0] * p0 + t[1] * p1 + t[2] * p2 + t[3] * p3 + t[4] * p4 + t[5] * p5 + t[6] * p6;
                    buffer[(r + (k >> 2)) * 33 + c + (k & 3)] = (ushort)Math.Clamp((pr + 8) >> 4, 0, max);
                }
            }
        }

        for (int r = 0; r < bh; r++)
            buffer.Slice((r + 1) * 33 + 1, bw).CopyTo(dest.Slice(offset + r * stride, bw));
    }
}
