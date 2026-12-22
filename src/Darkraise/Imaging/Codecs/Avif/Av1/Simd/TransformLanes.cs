// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/av1_txfm.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// The arithmetic of the 1-D transforms over one column (or row) per lane, so one copy of each kernel serves the scalar,
// 128-bit and 256-bit paths. Every operation is exact integer arithmetic: 32-bit products and sums wrap as libaom's
// int32_t ones do, and the round shifts sum in 64 bits and truncate to 32 as half_btf and round_shift do.
internal interface ITransformLane<T>
    where T : unmanaged, ITransformLane<T>
{
    static abstract int Count { get; }

    static abstract T Load(ReadOnlySpan<int> values);

    static abstract void Store(T value, Span<int> values);

    static abstract T operator +(T a, T b);

    static abstract T operator -(T a, T b);

    static abstract T operator -(T a);

    static abstract T operator *(int w, T a);

    static abstract T operator *(T a, int w);

    // half_btf: (w0·in0 + w1·in1) with wrapping 32-bit products, summed in 64 bits and rounded right by bit.
    static abstract T HalfBtf(int w0, T in0, int w1, T in1, int bit);

    // round_shift of a 32-bit value.
    static abstract T RoundShift(T value, int bit);

    // round_shift(factor · value) with the product in 64 bits.
    static abstract T MulRoundShift(T value, long factor, int bit);

    // round_shift(w0·a + w1·b + w2·c + w3·d) with every product and sum in 64 bits.
    static abstract T Dot4RoundShift(long w0, T a, long w1, T b, long w2, T c, long w3, T d, int bit);

    // clamp_value.
    static abstract T Clamp(T value, int bit);
}

internal static class TransformLanes
{
    internal static void RoundShiftArray<T>(Span<T> values, int bit)
        where T : unmanaged, ITransformLane<T> => TransformSimd.RoundShiftArray(MemoryMarshal.Cast<T, int>(values), bit);

    internal static void ClampBuffer<T>(Span<T> values, int bit)
        where T : unmanaged, ITransformLane<T> => TransformSimd.ClampBuffer(MemoryMarshal.Cast<T, int>(values), bit);

    internal static (int Min, int Max) ClampBounds(int bit) =>
        ((int)Math.Max(-(1L << (bit - 1)), int.MinValue), (int)Math.Min((1L << (bit - 1)) - 1, int.MaxValue));
}

internal readonly struct ScalarLane(int value) : ITransformLane<ScalarLane>
{
    private readonly int _value = value;

    public static int Count => 1;

    public static ScalarLane Load(ReadOnlySpan<int> values) => new(values[0]);

    public static void Store(ScalarLane value, Span<int> values) => values[0] = value._value;

    public static ScalarLane operator +(ScalarLane a, ScalarLane b) => new(a._value + b._value);

    public static ScalarLane operator -(ScalarLane a, ScalarLane b) => new(a._value - b._value);

    public static ScalarLane operator -(ScalarLane a) => new(-a._value);

    public static ScalarLane operator *(int w, ScalarLane a) => new(w * a._value);

    public static ScalarLane operator *(ScalarLane a, int w) => new(a._value * w);

    public static ScalarLane HalfBtf(int w0, ScalarLane in0, int w1, ScalarLane in1, int bit)
    {
        long result = (long)unchecked(w0 * in0._value) + unchecked(w1 * in1._value);
        return new((int)((result + (1L << (bit - 1))) >> bit));
    }

    public static ScalarLane RoundShift(ScalarLane value, int bit) => new((int)((value._value + (1L << (bit - 1))) >> bit));

    public static ScalarLane MulRoundShift(ScalarLane value, long factor, int bit) =>
        new((int)((value._value * factor + (1L << (bit - 1))) >> bit));

    public static ScalarLane Dot4RoundShift(
        long w0,
        ScalarLane a,
        long w1,
        ScalarLane b,
        long w2,
        ScalarLane c,
        long w3,
        ScalarLane d,
        int bit
    )
    {
        long sum = w0 * a._value + w1 * b._value + w2 * c._value + w3 * d._value;
        return new((int)((sum + (1L << (bit - 1))) >> bit));
    }

    public static ScalarLane Clamp(ScalarLane value, int bit)
    {
        if (bit <= 0)
            return value;
        (int min, int max) = TransformLanes.ClampBounds(bit);
        return new(Math.Clamp(value._value, min, max));
    }
}

internal readonly struct Vector128Lane(Vector128<int> value) : ITransformLane<Vector128Lane>
{
    private readonly Vector128<int> _value = value;

    public static int Count => Vector128<int>.Count;

    public static Vector128Lane Load(ReadOnlySpan<int> values) => new(Vector128.Create(values));

    public static void Store(Vector128Lane value, Span<int> values) => value._value.CopyTo(values);

    public static Vector128Lane operator +(Vector128Lane a, Vector128Lane b) => new(a._value + b._value);

    public static Vector128Lane operator -(Vector128Lane a, Vector128Lane b) => new(a._value - b._value);

    public static Vector128Lane operator -(Vector128Lane a) => new(-a._value);

    public static Vector128Lane operator *(int w, Vector128Lane a) => new(a._value * w);

    public static Vector128Lane operator *(Vector128Lane a, int w) => new(a._value * w);

    public static Vector128Lane HalfBtf(int w0, Vector128Lane in0, int w1, Vector128Lane in1, int bit)
    {
        (Vector128<long> lo0, Vector128<long> hi0) = Vector128.Widen(in0._value * w0);
        (Vector128<long> lo1, Vector128<long> hi1) = Vector128.Widen(in1._value * w1);
        return Shift(lo0 + lo1, hi0 + hi1, bit);
    }

    public static Vector128Lane RoundShift(Vector128Lane value, int bit)
    {
        (Vector128<long> lo, Vector128<long> hi) = Vector128.Widen(value._value);
        return Shift(lo, hi, bit);
    }

    public static Vector128Lane MulRoundShift(Vector128Lane value, long factor, int bit)
    {
        (Vector128<long> lo, Vector128<long> hi) = Vector128.Widen(value._value);
        return Shift(lo * factor, hi * factor, bit);
    }

    public static Vector128Lane Dot4RoundShift(
        long w0,
        Vector128Lane a,
        long w1,
        Vector128Lane b,
        long w2,
        Vector128Lane c,
        long w3,
        Vector128Lane d,
        int bit
    )
    {
        (Vector128<long> aLo, Vector128<long> aHi) = Vector128.Widen(a._value);
        (Vector128<long> bLo, Vector128<long> bHi) = Vector128.Widen(b._value);
        (Vector128<long> cLo, Vector128<long> cHi) = Vector128.Widen(c._value);
        (Vector128<long> dLo, Vector128<long> dHi) = Vector128.Widen(d._value);
        return Shift(aLo * w0 + bLo * w1 + cLo * w2 + dLo * w3, aHi * w0 + bHi * w1 + cHi * w2 + dHi * w3, bit);
    }

    public static Vector128Lane Clamp(Vector128Lane value, int bit)
    {
        if (bit <= 0)
            return value;
        (int min, int max) = TransformLanes.ClampBounds(bit);
        return new(Vector128.Min(Vector128.Max(value._value, Vector128.Create(min)), Vector128.Create(max)));
    }

    private static Vector128Lane Shift(Vector128<long> lo, Vector128<long> hi, int bit)
    {
        Vector128<long> round = Vector128.Create(1L << (bit - 1));
        return new(
            Vector128.Narrow(Vector128.ShiftRightArithmetic(lo + round, bit), Vector128.ShiftRightArithmetic(hi + round, bit))
        );
    }
}

internal readonly struct Vector256Lane(Vector256<int> value) : ITransformLane<Vector256Lane>
{
    private readonly Vector256<int> _value = value;

    public static int Count => Vector256<int>.Count;

    public static Vector256Lane Load(ReadOnlySpan<int> values) => new(Vector256.Create(values));

    public static void Store(Vector256Lane value, Span<int> values) => value._value.CopyTo(values);

    public static Vector256Lane operator +(Vector256Lane a, Vector256Lane b) => new(a._value + b._value);

    public static Vector256Lane operator -(Vector256Lane a, Vector256Lane b) => new(a._value - b._value);

    public static Vector256Lane operator -(Vector256Lane a) => new(-a._value);

    public static Vector256Lane operator *(int w, Vector256Lane a) => new(a._value * w);

    public static Vector256Lane operator *(Vector256Lane a, int w) => new(a._value * w);

    public static Vector256Lane HalfBtf(int w0, Vector256Lane in0, int w1, Vector256Lane in1, int bit)
    {
        (Vector256<long> lo0, Vector256<long> hi0) = Vector256.Widen(in0._value * w0);
        (Vector256<long> lo1, Vector256<long> hi1) = Vector256.Widen(in1._value * w1);
        return Shift(lo0 + lo1, hi0 + hi1, bit);
    }

    public static Vector256Lane RoundShift(Vector256Lane value, int bit)
    {
        (Vector256<long> lo, Vector256<long> hi) = Vector256.Widen(value._value);
        return Shift(lo, hi, bit);
    }

    public static Vector256Lane MulRoundShift(Vector256Lane value, long factor, int bit)
    {
        (Vector256<long> lo, Vector256<long> hi) = Vector256.Widen(value._value);
        return Shift(lo * factor, hi * factor, bit);
    }

    public static Vector256Lane Dot4RoundShift(
        long w0,
        Vector256Lane a,
        long w1,
        Vector256Lane b,
        long w2,
        Vector256Lane c,
        long w3,
        Vector256Lane d,
        int bit
    )
    {
        (Vector256<long> aLo, Vector256<long> aHi) = Vector256.Widen(a._value);
        (Vector256<long> bLo, Vector256<long> bHi) = Vector256.Widen(b._value);
        (Vector256<long> cLo, Vector256<long> cHi) = Vector256.Widen(c._value);
        (Vector256<long> dLo, Vector256<long> dHi) = Vector256.Widen(d._value);
        return Shift(aLo * w0 + bLo * w1 + cLo * w2 + dLo * w3, aHi * w0 + bHi * w1 + cHi * w2 + dHi * w3, bit);
    }

    public static Vector256Lane Clamp(Vector256Lane value, int bit)
    {
        if (bit <= 0)
            return value;
        (int min, int max) = TransformLanes.ClampBounds(bit);
        return new(Vector256.Min(Vector256.Max(value._value, Vector256.Create(min)), Vector256.Create(max)));
    }

    private static Vector256Lane Shift(Vector256<long> lo, Vector256<long> hi, int bit)
    {
        Vector256<long> round = Vector256.Create(1L << (bit - 1));
        return new(
            Vector256.Narrow(Vector256.ShiftRightArithmetic(lo + round, bit), Vector256.ShiftRightArithmetic(hi + round, bit))
        );
    }
}
