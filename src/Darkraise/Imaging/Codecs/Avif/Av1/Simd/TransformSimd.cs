// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/av1_txfm.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// The vector width the AV1 kernels dispatch on: the detected one unless a test forces another on its thread. Every
// width gives the scalar path's bytes.
internal static class Av1Simd
{
    [ThreadStatic]
    private static SimdWidth? _forced;

    internal static SimdWidth Width => _forced ?? SimdSupport.Detected;

    internal static IDisposable Force(SimdWidth width)
    {
        SimdWidth? previous = _forced;
        _forced = width;
        return new Restore(previous);
    }

    private sealed class Restore(SimdWidth? previous) : IDisposable
    {
        public void Dispose() => _forced = previous;
    }
}

// The element-wise stages shared by every transform size: av1_round_shift_array and clamp_buf. The 1-D butterflies run
// on TransformLanes, one column or row per lane.
internal static class TransformSimd
{
    // A positive bit rounds right, a negative one scales left saturated to int32. (v >> b) + ((v >> (b - 1)) & 1) is
    // the 64-bit round shift's value without its overflow.
    internal static void RoundShiftArray(Span<int> values, int bit)
    {
        if (bit == 0)
            return;
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                RoundShiftArrayV256(values, bit);
                break;
            case SimdWidth.V128:
                RoundShiftArrayV128(values, bit);
                break;
            default:
                RoundShiftArrayScalar(values, bit);
                break;
        }
    }

    internal static void RoundShiftArrayScalar(Span<int> values, int bit)
    {
        if (bit == 0)
            return;
        for (int i = 0; i < values.Length; i++)
        {
            values[i] =
                bit > 0
                    ? (int)((values[i] + (1L << (bit - 1))) >> bit)
                    : (int)Math.Clamp((long)values[i] << -bit, int.MinValue, int.MaxValue);
        }
    }

    internal static void RoundShiftArrayV128(Span<int> values, int bit)
    {
        int i = 0;
        if (bit > 0)
        {
            for (; i + 4 <= values.Length; i += 4)
            {
                Vector128<int> v = Vector128.Create((ReadOnlySpan<int>)values.Slice(i, 4));
                Vector128<int> r =
                    Vector128.ShiftRightArithmetic(v, bit) + (Vector128.ShiftRightArithmetic(v, bit - 1) & Vector128<int>.One);
                r.CopyTo(values[i..]);
            }
        }
        else if (bit < 0)
        {
            int left = -bit;
            Vector128<int> high = Vector128.Create(int.MaxValue >> left);
            Vector128<int> low = Vector128.Create(int.MinValue >> left);
            for (; i + 4 <= values.Length; i += 4)
            {
                Vector128<int> v = Vector128.Create((ReadOnlySpan<int>)values.Slice(i, 4));
                Vector128<int> shifted = Vector128.ShiftLeft(v, left);
                shifted = Vector128.ConditionalSelect(Vector128.GreaterThan(v, high), Vector128.Create(int.MaxValue), shifted);
                shifted = Vector128.ConditionalSelect(Vector128.LessThan(v, low), Vector128.Create(int.MinValue), shifted);
                shifted.CopyTo(values[i..]);
            }
        }
        RoundShiftArrayScalar(values[i..], bit);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void RoundShiftArrayV256(Span<int> values, int bit)
    {
        int i = 0;
        if (bit > 0)
        {
            for (; i + 8 <= values.Length; i += 8)
            {
                Vector256<int> v = Vector256.Create((ReadOnlySpan<int>)values.Slice(i, 8));
                Vector256<int> r =
                    Vector256.ShiftRightArithmetic(v, bit) + (Vector256.ShiftRightArithmetic(v, bit - 1) & Vector256<int>.One);
                r.CopyTo(values[i..]);
            }
        }
        else if (bit < 0)
        {
            int left = -bit;
            Vector256<int> high = Vector256.Create(int.MaxValue >> left);
            Vector256<int> low = Vector256.Create(int.MinValue >> left);
            for (; i + 8 <= values.Length; i += 8)
            {
                Vector256<int> v = Vector256.Create((ReadOnlySpan<int>)values.Slice(i, 8));
                Vector256<int> shifted = Vector256.ShiftLeft(v, left);
                shifted = Vector256.ConditionalSelect(Vector256.GreaterThan(v, high), Vector256.Create(int.MaxValue), shifted);
                shifted = Vector256.ConditionalSelect(Vector256.LessThan(v, low), Vector256.Create(int.MinValue), shifted);
                shifted.CopyTo(values[i..]);
            }
        }
        RoundShiftArrayV128(values[i..], bit);
    }

    // clamp_buf: to the signed range of bit bits; at 32 bits or more the range holds every int.
    internal static void ClampBuffer(Span<int> values, int bit)
    {
        if (bit <= 0 || bit >= 32)
            return;
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                ClampBufferV256(values, bit);
                break;
            case SimdWidth.V128:
                ClampBufferV128(values, bit);
                break;
            default:
                ClampBufferScalar(values, bit);
                break;
        }
    }

    internal static void ClampBufferScalar(Span<int> values, int bit)
    {
        if (bit <= 0)
            return;
        long low = -(1L << (bit - 1));
        long high = (1L << (bit - 1)) - 1;
        for (int i = 0; i < values.Length; i++)
            values[i] = (int)Math.Clamp(values[i], low, high);
    }

    internal static void ClampBufferV128(Span<int> values, int bit)
    {
        int i = 0;
        if (bit is > 0 and < 32)
        {
            Vector128<int> low = Vector128.Create(-(1 << (bit - 1)));
            Vector128<int> high = Vector128.Create((int)((1L << (bit - 1)) - 1));
            for (; i + 4 <= values.Length; i += 4)
                Vector128.Clamp(Vector128.Create((ReadOnlySpan<int>)values.Slice(i, 4)), low, high).CopyTo(values[i..]);
        }
        ClampBufferScalar(values[i..], bit);
    }

    internal static void ClampBufferV256(Span<int> values, int bit)
    {
        int i = 0;
        if (bit is > 0 and < 32)
        {
            Vector256<int> low = Vector256.Create(-(1 << (bit - 1)));
            Vector256<int> high = Vector256.Create((int)((1L << (bit - 1)) - 1));
            for (; i + 8 <= values.Length; i += 8)
                Vector256.Clamp(Vector256.Create((ReadOnlySpan<int>)values.Slice(i, 8)), low, high).CopyTo(values[i..]);
        }
        ClampBufferV128(values[i..], bit);
    }
}
