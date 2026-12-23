// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/strategies/generic/quant-generic.c, src/rdo.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// The kernels around the quantisers. A coefficient's magnitude times a quantiser scale stays below 2^30.
internal static partial class HevcEncoderSimd
{
    // The bits of a double 2^52 + n are these plus n, for n below 2^52.
    private const ulong DoubleBias = 0x4330000000000000;

    // target = a - b, row by row without padding.
    internal static void Subtract(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        Span<short> target,
        int size
    )
    {
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256:
                SubtractV256(a, aStride, b, bStride, target, size);
                break;
            case SimdWidth.V128:
                SubtractV128(a, aStride, b, bStride, target, size);
                break;
            default:
                SubtractScalar(a, aStride, b, bStride, target, size);
                break;
        }
    }

    internal static void SubtractScalar(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        Span<short> target,
        int size
    )
    {
        for (int y = 0; y < size; y++)
        {
            ReadOnlySpan<ushort> aRow = a.Slice(y * aStride, size);
            ReadOnlySpan<ushort> bRow = b.Slice(y * bStride, size);
            Span<short> row = target.Slice(y * size, size);
            for (int x = 0; x < row.Length; x++)
                row[x] = (short)(aRow[x] - bRow[x]);
        }
    }

    internal static void SubtractV128(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        Span<short> target,
        int size
    )
    {
        ref ushort aStart = ref Block(a, aStride, size);
        ref ushort bStart = ref Block(b, bStride, size);
        ref short start = ref Block<short>(target, size, size);
        if (size == 4)
        {
            (Rows4(ref aStart, aStride) - Rows4(ref bStart, bStride)).StoreUnsafe(ref start);
            Vector128<short> bottom = Rows4(ref Unsafe.Add(ref aStart, 2 * aStride), aStride);
            (bottom - Rows4(ref Unsafe.Add(ref bStart, 2 * bStride), bStride)).StoreUnsafe(ref start, 8);
            return;
        }

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x += 8)
            {
                DifferenceV128(ref aStart, (y * aStride) + x, ref bStart, (y * bStride) + x)
                    .StoreUnsafe(ref start, (nuint)((y * size) + x));
            }
        }
    }

    internal static void SubtractV256(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        Span<short> target,
        int size
    )
    {
        if (size < 16)
        {
            SubtractV128(a, aStride, b, bStride, target, size);
            return;
        }

        ref ushort aStart = ref Block(a, aStride, size);
        ref ushort bStart = ref Block(b, bStride, size);
        ref short start = ref Block<short>(target, size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x += 16)
            {
                DifferenceV256(ref aStart, (y * aStride) + x, ref bStart, (y * bStride) + x)
                    .StoreUnsafe(ref start, (nuint)((y * size) + x));
            }
        }
    }

    // target = prediction + residual, clipped to 0..maximum. target may be prediction's samples.
    internal static void Add(
        ReadOnlySpan<ushort> prediction,
        int predictionStride,
        ReadOnlySpan<int> residual,
        Span<ushort> target,
        int targetStride,
        int size,
        int maximum
    )
    {
        if (HevcSimd.Width == SimdWidth.Scalar)
            AddScalar(prediction, predictionStride, residual, target, targetStride, size, maximum);
        else
            AddV128(prediction, predictionStride, residual, target, targetStride, size, maximum);
    }

    internal static void AddScalar(
        ReadOnlySpan<ushort> prediction,
        int predictionStride,
        ReadOnlySpan<int> residual,
        Span<ushort> target,
        int targetStride,
        int size,
        int maximum
    )
    {
        for (int y = 0; y < size; y++)
        {
            ReadOnlySpan<ushort> samples = prediction.Slice(y * predictionStride, size);
            ReadOnlySpan<int> differences = residual.Slice(y * size, size);
            Span<ushort> row = target.Slice(y * targetStride, size);
            for (int x = 0; x < row.Length; x++)
                row[x] = (ushort)Math.Clamp(samples[x] + differences[x], 0, maximum);
        }
    }

    internal static void AddV128(
        ReadOnlySpan<ushort> prediction,
        int predictionStride,
        ReadOnlySpan<int> residual,
        Span<ushort> target,
        int targetStride,
        int size,
        int maximum
    )
    {
        ref ushort samples = ref Block(prediction, predictionStride, size);
        ref int differences = ref Block(residual, size, size);
        ref ushort start = ref Block<ushort>(target, targetStride, size);
        var highest = Vector128.Create(maximum);
        for (int y = 0; y < size; y++)
        {
            ref ushort from = ref Unsafe.Add(ref samples, y * predictionStride);
            ref ushort to = ref Unsafe.Add(ref start, y * targetStride);
            for (int x = 0; x < size; x += 4)
            {
                Vector128<int> sum =
                    Vector128.WidenLower(Row4(ref Unsafe.Add(ref from, x)).AsUInt16()).AsInt32()
                    + Vector128.LoadUnsafe(ref differences, (nuint)((y * size) + x));
                Vector128<int> clipped = Vector128.Min(Vector128.Max(sum, Vector128<int>.Zero), highest);
                Unsafe.WriteUnaligned(
                    ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref to, x)),
                    Vector128.Narrow(clipped, clipped).AsUInt64().ToScalar()
                );
            }
        }
    }

    // The inverse of the quantiser with flat scaling lists: (level * scale + add) >> shift, clipped to 16 bits.
    internal static void Dequantize(ReadOnlySpan<short> levels, Span<int> coefficients, int scale, int shift)
    {
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256:
                DequantizeV256(levels, coefficients, scale, shift);
                break;
            case SimdWidth.V128:
                DequantizeV128(levels, coefficients, scale, shift);
                break;
            default:
                DequantizeScalar(levels, coefficients, scale, shift);
                break;
        }
    }

    internal static void DequantizeScalar(ReadOnlySpan<short> levels, Span<int> coefficients, int scale, int shift)
    {
        int add = 1 << (shift - 1);
        for (int i = 0; i < levels.Length; i++)
            coefficients[i] = Math.Clamp(((levels[i] * scale) + add) >> shift, short.MinValue, short.MaxValue);
    }

    internal static void DequantizeV128(ReadOnlySpan<short> levels, Span<int> coefficients, int scale, int shift)
    {
        var factor = Vector128.Create(scale);
        var add = Vector128.Create(1 << (shift - 1));
        var low = Vector128.Create((int)short.MinValue);
        var high = Vector128.Create((int)short.MaxValue);
        for (int i = 0; i < levels.Length; i += 8)
        {
            (Vector128<int> lower, Vector128<int> upper) = Vector128.Widen(Vector128.Create(levels.Slice(i, 8)));
            Vector128.Clamp(((lower * factor) + add) >> shift, low, high).CopyTo(coefficients[i..]);
            Vector128.Clamp(((upper * factor) + add) >> shift, low, high).CopyTo(coefficients[(i + 4)..]);
        }
    }

    internal static void DequantizeV256(ReadOnlySpan<short> levels, Span<int> coefficients, int scale, int shift)
    {
        var factor = Vector256.Create(scale);
        var add = Vector256.Create(1 << (shift - 1));
        var low = Vector256.Create((int)short.MinValue);
        var high = Vector256.Create((int)short.MaxValue);
        for (int i = 0; i < levels.Length; i += 16)
        {
            (Vector256<int> lower, Vector256<int> upper) = Vector256.Widen(Vector256.Create(levels.Slice(i, 16)));
            Vector256.Clamp(((lower * factor) + add) >> shift, low, high).CopyTo(coefficients[i..]);
            Vector256.Clamp(((upper * factor) + add) >> shift, low, high).CopyTo(coefficients[(i + 8)..]);
        }
    }

    // Plain rounding of a 4x4 block: signed levels (|c| * scale + add) >> shift, and in remainders what each magnitude
    // lost, in 1/256 of a level. Returns the sum of the levels' magnitudes.
    internal static int Quantize4x4(
        ReadOnlySpan<short> coefficients,
        Span<short> levels,
        Span<int> remainders,
        int scale,
        int add,
        int shift
    ) =>
        HevcSimd.Width == SimdWidth.Scalar
            ? Quantize4x4Scalar(coefficients, levels, remainders, scale, add, shift)
            : Quantize4x4V128(coefficients, levels, remainders, scale, add, shift);

    internal static int Quantize4x4Scalar(
        ReadOnlySpan<short> coefficients,
        Span<short> levels,
        Span<int> remainders,
        int scale,
        int add,
        int shift
    )
    {
        int sum = 0;
        for (int i = 0; i < 16; i++)
        {
            int scaled = Math.Abs((int)coefficients[i]) * scale;
            int level = (scaled + add) >> shift;
            sum += level;
            remainders[i] = (scaled - (level << shift)) >> (shift - 8);
            levels[i] = (short)(coefficients[i] < 0 ? -level : level);
        }

        return sum;
    }

    internal static int Quantize4x4V128(
        ReadOnlySpan<short> coefficients,
        Span<short> levels,
        Span<int> remainders,
        int scale,
        int add,
        int shift
    )
    {
        var factor = Vector128.Create(scale);
        var rounding = Vector128.Create(add);
        Vector128<int> sum = Vector128<int>.Zero;
        for (int i = 0; i < 16; i += 8)
        {
            Vector128<short> values = Vector128.Create(coefficients.Slice(i, 8));
            (Vector128<uint> lower, Vector128<uint> upper) = Vector128.Widen(Vector128.Abs(values).AsUInt16());
            Vector128<int> lowerScaled = lower.AsInt32() * factor;
            Vector128<int> upperScaled = upper.AsInt32() * factor;
            Vector128<int> lowerLevels = (lowerScaled + rounding) >> shift;
            Vector128<int> upperLevels = (upperScaled + rounding) >> shift;
            sum += lowerLevels + upperLevels;
            ((lowerScaled - (lowerLevels << shift)) >> (shift - 8)).CopyTo(remainders[i..]);
            ((upperScaled - (upperLevels << shift)) >> (shift - 8)).CopyTo(remainders[(i + 4)..]);
            Vector128<short> signs = values >> 15;
            ((Vector128.Narrow(lowerLevels, upperLevels) ^ signs) - signs).CopyTo(levels[i..]);
        }

        return Vector128.Sum(sum);
    }

    // Bit 8 * gy + gx for the 4x4 group (gx, gy) of a block of 8 to 32 samples a side when one of its magnitudes exceeds
    // limit.
    internal static ulong GroupsAbove(ReadOnlySpan<short> coefficients, int size, int limit) =>
        HevcSimd.Width switch
        {
            SimdWidth.V256 => GroupsAboveV256(coefficients, size, limit),
            SimdWidth.V128 => GroupsAboveV128(coefficients, size, limit),
            _ => GroupsAboveScalar(coefficients, size, limit),
        };

    internal static ulong GroupsAboveScalar(ReadOnlySpan<short> coefficients, int size, int limit)
    {
        ulong groups = 0;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (Math.Abs((int)coefficients[(y * size) + x]) > limit)
                    groups |= 1UL << (((y >> 2) << 3) + (x >> 2));
            }
        }

        return groups;
    }

    internal static ulong GroupsAboveV128(ReadOnlySpan<short> coefficients, int size, int limit)
    {
        ref short start = ref Block(coefficients, size, size);
        var high = Vector128.Create((short)limit);
        Vector128<short> low = -high;
        ulong groups = 0;
        for (int y = 0; y < size; y += 4)
        {
            for (int x = 0; x < size; x += 8)
            {
                ref short row = ref Unsafe.Add(ref start, (y * size) + x);
                Vector128<short> row0 = Vector128.LoadUnsafe(ref row);
                Vector128<short> row1 = Vector128.LoadUnsafe(ref row, (nuint)size);
                Vector128<short> row2 = Vector128.LoadUnsafe(ref row, (nuint)(2 * size));
                Vector128<short> row3 = Vector128.LoadUnsafe(ref row, (nuint)(3 * size));
                Vector128<short> largest = Vector128.Max(Vector128.Max(row0, row1), Vector128.Max(row2, row3));
                Vector128<short> smallest = Vector128.Min(Vector128.Min(row0, row1), Vector128.Min(row2, row3));
                Vector128<short> above = Vector128.GreaterThan(largest, high) | Vector128.GreaterThan(low, smallest);
                uint none = Vector128.Equals(above.AsUInt64(), Vector128<ulong>.Zero).ExtractMostSignificantBits();
                groups |= (ulong)(none ^ 0b11) << ((2 * y) + (x >> 2));
            }
        }

        return groups;
    }

    internal static ulong GroupsAboveV256(ReadOnlySpan<short> coefficients, int size, int limit)
    {
        if (size < 16)
            return GroupsAboveV128(coefficients, size, limit);

        ref short start = ref Block(coefficients, size, size);
        var high = Vector256.Create((short)limit);
        Vector256<short> low = -high;
        ulong groups = 0;
        for (int y = 0; y < size; y += 4)
        {
            for (int x = 0; x < size; x += 16)
            {
                ref short row = ref Unsafe.Add(ref start, (y * size) + x);
                Vector256<short> row0 = Vector256.LoadUnsafe(ref row);
                Vector256<short> row1 = Vector256.LoadUnsafe(ref row, (nuint)size);
                Vector256<short> row2 = Vector256.LoadUnsafe(ref row, (nuint)(2 * size));
                Vector256<short> row3 = Vector256.LoadUnsafe(ref row, (nuint)(3 * size));
                Vector256<short> largest = Vector256.Max(Vector256.Max(row0, row1), Vector256.Max(row2, row3));
                Vector256<short> smallest = Vector256.Min(Vector256.Min(row0, row1), Vector256.Min(row2, row3));
                Vector256<short> above = Vector256.GreaterThan(largest, high) | Vector256.GreaterThan(low, smallest);
                uint none = Vector256.Equals(above.AsUInt64(), Vector256<ulong>.Zero).ExtractMostSignificantBits();
                groups |= (ulong)(none ^ 0b1111) << ((2 * y) + (x >> 2));
            }
        }

        return groups;
    }

    // One 4x4 group before its rate-distortion optimised quantisation, row by row: scaled = |c| * scale, the rounded levels
    // (scaled + 2^(shift - 1)) >> shift, and the distortions scaled * scaled * errorScale of leaving a level zero.
    internal static void ScaleGroup(
        ReadOnlySpan<short> coefficients,
        int stride,
        int scale,
        int shift,
        double errorScale,
        Span<int> scaled,
        Span<int> rounded,
        Span<double> distortions
    )
    {
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256:
                ScaleGroupV256(coefficients, stride, scale, shift, errorScale, scaled, rounded, distortions);
                break;
            case SimdWidth.V128:
                ScaleGroupV128(coefficients, stride, scale, shift, errorScale, scaled, rounded, distortions);
                break;
            default:
                ScaleGroupScalar(coefficients, stride, scale, shift, errorScale, scaled, rounded, distortions);
                break;
        }
    }

    internal static void ScaleGroupScalar(
        ReadOnlySpan<short> coefficients,
        int stride,
        int scale,
        int shift,
        double errorScale,
        Span<int> scaled,
        Span<int> rounded,
        Span<double> distortions
    )
    {
        for (int i = 0; i < 16; i++)
        {
            int value = Math.Abs((int)coefficients[((i >> 2) * stride) + (i & 3)]) * scale;
            double error = value;
            scaled[i] = value;
            rounded[i] = (value + (1 << (shift - 1))) >> shift;
            distortions[i] = error * error * errorScale;
        }
    }

    internal static void ScaleGroupV128(
        ReadOnlySpan<short> coefficients,
        int stride,
        int scale,
        int shift,
        double errorScale,
        Span<int> scaled,
        Span<int> rounded,
        Span<double> distortions
    )
    {
        ref short start = ref Block(coefficients, stride, 4);
        var factor = Vector128.Create(scale);
        var half = Vector128.Create(1 << (shift - 1));
        var errorFactor = Vector128.Create(errorScale);
        for (int y = 0; y < 4; y++)
        {
            Vector128<short> values = Row4(ref Unsafe.Add(ref start, y * stride));
            Vector128<int> magnitudes = Vector128.WidenLower(Vector128.Abs(values).AsUInt16()).AsInt32() * factor;
            magnitudes.CopyTo(scaled[(4 * y)..]);
            ((magnitudes + half) >> shift).CopyTo(rounded[(4 * y)..]);
            Vector128<double> lower = ToDouble(Vector128.WidenLower(magnitudes.AsUInt32()));
            Vector128<double> upper = ToDouble(Vector128.WidenUpper(magnitudes.AsUInt32()));
            (lower * lower * errorFactor).CopyTo(distortions[(4 * y)..]);
            (upper * upper * errorFactor).CopyTo(distortions[((4 * y) + 2)..]);
        }
    }

    internal static void ScaleGroupV256(
        ReadOnlySpan<short> coefficients,
        int stride,
        int scale,
        int shift,
        double errorScale,
        Span<int> scaled,
        Span<int> rounded,
        Span<double> distortions
    )
    {
        ref short start = ref Block(coefficients, stride, 4);
        var factor = Vector256.Create(scale);
        var half = Vector256.Create(1 << (shift - 1));
        var errorFactor = Vector256.Create(errorScale);
        for (int y = 0; y < 4; y += 2)
        {
            Vector128<ushort> values = Vector128.Abs(Rows4(ref Unsafe.Add(ref start, y * stride), stride)).AsUInt16();
            Vector256<int> magnitudes =
                Vector256.Create(Vector128.WidenLower(values), Vector128.WidenUpper(values)).AsInt32() * factor;
            magnitudes.CopyTo(scaled[(4 * y)..]);
            ((magnitudes + half) >> shift).CopyTo(rounded[(4 * y)..]);
            Vector256<double> lower = ToDouble(Vector256.WidenLower(magnitudes.AsUInt32()));
            Vector256<double> upper = ToDouble(Vector256.WidenUpper(magnitudes.AsUInt32()));
            (lower * lower * errorFactor).CopyTo(distortions[(4 * y)..]);
            (upper * upper * errorFactor).CopyTo(distortions[((4 * y) + 4)..]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<double> ToDouble(Vector128<ulong> v) =>
        (v | Vector128.Create(DoubleBias)).AsDouble() - Vector128.Create(DoubleBias).AsDouble();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> ToDouble(Vector256<ulong> v) =>
        (v | Vector256.Create(DoubleBias)).AsDouble() - Vector256.Create(DoubleBias).AsDouble();
}
