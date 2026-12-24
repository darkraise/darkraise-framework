// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/strategies/generic/picture-generic.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// Block distortions. size is 4, 8, 16 or 32; the strides are in samples.
internal static class HevcDistortion
{
    // The sum of absolute Hadamard coefficients of the difference: (sum + 1) >> 1 for a 4x4 block, else the sum over the
    // 8x8 blocks of (sum + 2) >> 2, >> (bitDepth - 8). Kvazaar leaves a 4x4 block's at the scale of its samples, and its
    // mode decisions follow from that.
    internal static int Satd(
        ReadOnlySpan<ushort> source,
        int sourceStride,
        ReadOnlySpan<ushort> prediction,
        int predictionStride,
        int size,
        int bitDepth
    ) => HevcEncoderSimd.Satd(source, sourceStride, prediction, predictionStride, size) >> (size == 4 ? 0 : bitDepth - 8);

    // The sum of squared differences, >> (2 * (bitDepth - 8)). A 32x32 block's sum at 10 bits stays below 2^30.
    internal static int Ssd(
        ReadOnlySpan<ushort> source,
        int sourceStride,
        ReadOnlySpan<ushort> reconstruction,
        int reconstructionStride,
        int size,
        int bitDepth
    ) => HevcEncoderSimd.Ssd(source, sourceStride, reconstruction, reconstructionStride, size) >> (2 * (bitDepth - 8));
}
