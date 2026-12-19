// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComTrQuant.cpp, source/Lib/TLibCommon/TComRom.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

// The scaling process for transform coefficients, 8.6.3, as HM's xDeQuantBlock computes it in 32-bit arithmetic:
// each level is first clipped to the widest value whose product cannot overflow, then scaled, shifted and clipped to
// the 16-bit coefficient range.
internal static class HevcDequantizer
{
    private const int DynamicRange = 15;
    private const int InverseQuantShift = 6;
    private const int ScalingListShift = 4;
    private const int ScalingListBits = 8;

    private static ReadOnlySpan<int> LevelScale => [40, 45, 51, 57, 64, 72];

    // qp is Qp'Y or Qp'Cb/Cr (QpBdOffset included); factors is the TU's ScalingFactor block, or empty when m is 16
    // throughout (scaling lists off).
    internal static void Dequantize(
        ReadOnlySpan<int> levels,
        Span<int> coefficients,
        int log2Size,
        int bitDepth,
        int qp,
        ReadOnlySpan<int> factors
    )
    {
        int count = 1 << (2 * log2Size);
        int transformShift = DynamicRange - bitDepth - log2Size;
        int scale = LevelScale[qp % 6];
        bool scaled = !factors.IsEmpty;
        int rightShift = InverseQuantShift - (transformShift + (qp / 6)) + (scaled ? ScalingListShift : 0);
        int scaleBits = scaled ? 1 + InverseQuantShift + ScalingListBits : InverseQuantShift + 1;
        int inputBits = Math.Min(DynamicRange + 1, 32 + rightShift - scaleBits);
        int inputMinimum = -(1 << (inputBits - 1));
        int inputMaximum = (1 << (inputBits - 1)) - 1;
        int add = rightShift > 0 ? 1 << (rightShift - 1) : 0;
        for (int n = 0; n < count; n++)
        {
            int level = Math.Clamp(levels[n], inputMinimum, inputMaximum);
            int product = level * (scaled ? factors[n] * scale : scale);
            int value = rightShift > 0 ? (product + add) >> rightShift : product << -rightShift;
            coefficients[n] = Math.Clamp(value, -(1 << DynamicRange), (1 << DynamicRange) - 1);
        }
    }
}
