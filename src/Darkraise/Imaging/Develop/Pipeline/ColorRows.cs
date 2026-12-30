using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Eight-lane forms of the scalar operations the colour stages use. Each one mirrors
/// its scalar original bit for bit, signed zeros and NaN payloads included, so a row run through them gives
/// every pixel what <see cref="CompiledDevelopPlan.Front"/> and <c>Back</c> give it.
/// </summary>
internal static class ColorRows
{
    internal const int Lanes = 8;

    internal const int Lanes128 = 4;

    internal static Vector256<float> Load(ReadOnlySpan<float> source, int index) => Vector256.Create(source.Slice(index, Lanes));

    internal static void Store(Vector256<float> v, Span<float> destination, int index) =>
        v.CopyTo(destination.Slice(index, Lanes));

    // Load cannot be overloaded on its return type alone.
    internal static Vector128<float> Load128(ReadOnlySpan<float> source, int index) =>
        Vector128.Create(source.Slice(index, Lanes128));

    internal static void Store(Vector128<float> v, Span<float> destination, int index) =>
        v.CopyTo(destination.Slice(index, Lanes128));

    // Math.Max(float, float), IEEE 754:2019 maximum: unequal operands give x when x is NaN and otherwise the
    // greater by `<` (a NaN y wins that comparison's false arm); equal ones give x unless y is the -0 of a
    // ±0 pair. Vector256.Max is not used, so its NaN and zero rules never have to be trusted.
    internal static Vector256<float> Max(Vector256<float> x, Vector256<float> y) =>
        Vector256.ConditionalSelect(
            Vector256.Equals(x, y),
            Vector256.ConditionalSelect(SignBit(y), x, y),
            Vector256.ConditionalSelect(Vector256.Equals(x, x), Vector256.ConditionalSelect(Vector256.LessThan(y, x), x, y), x)
        );

    internal static Vector128<float> Max(Vector128<float> x, Vector128<float> y) =>
        Vector128.ConditionalSelect(
            Vector128.Equals(x, y),
            Vector128.ConditionalSelect(SignBit(y), x, y),
            Vector128.ConditionalSelect(Vector128.Equals(x, x), Vector128.ConditionalSelect(Vector128.LessThan(y, x), x, y), x)
        );

    // Math.Min(float, float), IEEE 754:2019 minimum, the mirror of Max.
    internal static Vector256<float> Min(Vector256<float> x, Vector256<float> y) =>
        Vector256.ConditionalSelect(
            Vector256.Equals(x, y),
            Vector256.ConditionalSelect(SignBit(x), x, y),
            Vector256.ConditionalSelect(Vector256.Equals(x, x), Vector256.ConditionalSelect(Vector256.LessThan(x, y), x, y), x)
        );

    internal static Vector128<float> Min(Vector128<float> x, Vector128<float> y) =>
        Vector128.ConditionalSelect(
            Vector128.Equals(x, y),
            Vector128.ConditionalSelect(SignBit(x), x, y),
            Vector128.ConditionalSelect(Vector128.Equals(x, x), Vector128.ConditionalSelect(Vector128.LessThan(x, y), x, y), x)
        );

    // The scalar form of Max, select for select. Math.Max is not used: on a host without x86-64-v3 it returns y's NaN
    // when both operands are NaN, which the vector forms do not.
    internal static float MaxScalar(float x, float y)
    {
        if (x == y)
            return BitConverter.SingleToInt32Bits(y) < 0 ? x : y;
        if (float.IsNaN(x))
            return x;
        return y < x ? x : y;
    }

    // The scalar form of Min, select for select.
    internal static float MinScalar(float x, float y)
    {
        if (x == y)
            return BitConverter.SingleToInt32Bits(x) < 0 ? x : y;
        if (float.IsNaN(x))
            return x;
        return x < y ? x : y;
    }

    // Math.Clamp, but for bounds that cross, which it refuses and an all-NaN neighbourhood leaves: -0 and NaN compare
    // neither below min nor above max, so they pass through.
    internal static float Clamp(float v, float min, float max) =>
        v < min ? min
        : v > max ? max
        : v;

    internal static Vector256<float> Clamp(Vector256<float> v, Vector256<float> min, Vector256<float> max) =>
        Vector256.ConditionalSelect(
            Vector256.LessThan(v, min),
            min,
            Vector256.ConditionalSelect(Vector256.GreaterThan(v, max), max, v)
        );

    internal static Vector128<float> Clamp(Vector128<float> v, Vector128<float> min, Vector128<float> max) =>
        Vector128.ConditionalSelect(
            Vector128.LessThan(v, min),
            min,
            Vector128.ConditionalSelect(Vector128.GreaterThan(v, max), max, v)
        );

    private static Vector256<float> SignBit(Vector256<float> v) =>
        Vector256.LessThan(v.AsInt32(), Vector256<int>.Zero).AsSingle();

    private static Vector128<float> SignBit(Vector128<float> v) =>
        Vector128.LessThan(v.AsInt32(), Vector128<int>.Zero).AsSingle();

    // Every index must already be inside the table: callers clamp them, and keep the gathered value only in
    // lanes the scalar code would have read.
    internal static unsafe Vector256<float> Gather(float[] table, Vector256<int> index)
    {
        if (Avx2.IsSupported)
        {
            fixed (float* p = table)
                return Avx2.GatherVector256(p, index, 4);
        }
        return Vector256.Create(
            table[index.GetElement(0)],
            table[index.GetElement(1)],
            table[index.GetElement(2)],
            table[index.GetElement(3)],
            table[index.GetElement(4)],
            table[index.GetElement(5)],
            table[index.GetElement(6)],
            table[index.GetElement(7)]
        );
    }

    // No hardware gather at this width on any target, so the four loads are always separate.
    internal static Vector128<float> Gather(float[] table, Vector128<int> index) =>
        Vector128.Create(
            table[index.GetElement(0)],
            table[index.GetElement(1)],
            table[index.GetElement(2)],
            table[index.GetElement(3)]
        );

    // CompiledDevelopPlan.SampleUnitLut: the input clamped to [0, 1], the last entry where i reaches it, and
    // the lerp with the unclamped i elsewhere (a NaN lane has i == 0 there, as (int)NaN does, and stays NaN).
    internal static Vector256<float> SampleUnitLut(float[] lut, Vector256<float> v)
    {
        int last = lut.Length - 1;
        var x = Clamp(v, Vector256<float>.Zero, Vector256.Create(1f)) * Vector256.Create((float)last);
        var i = Vector256.ConvertToInt32(x);
        var at = Vector256.Min(Vector256.Max(i, Vector256<int>.Zero), Vector256.Create(last - 1));
        var t0 = Gather(lut, at);
        var t1 = Gather(lut, at + Vector256<int>.One);
        var lerp = t0 + (t1 - t0) * (x - Vector256.ConvertToSingle(i));
        return Vector256.ConditionalSelect(
            Vector256.GreaterThanOrEqual(i, Vector256.Create(last)).AsSingle(),
            Vector256.Create(lut[last]),
            lerp
        );
    }

    internal static Vector128<float> SampleUnitLut(float[] lut, Vector128<float> v)
    {
        int last = lut.Length - 1;
        var x = Clamp(v, Vector128<float>.Zero, Vector128.Create(1f)) * Vector128.Create((float)last);
        var i = Vector128.ConvertToInt32(x);
        var at = Vector128.Min(Vector128.Max(i, Vector128<int>.Zero), Vector128.Create(last - 1));
        var t0 = Gather(lut, at);
        var t1 = Gather(lut, at + Vector128<int>.One);
        var lerp = t0 + (t1 - t0) * (x - Vector128.ConvertToSingle(i));
        return Vector128.ConditionalSelect(
            Vector128.GreaterThanOrEqual(i, Vector128.Create(last)).AsSingle(),
            Vector128.Create(lut[last]),
            lerp
        );
    }

    /// <summary>A scalar stage applied to each lane in turn, for the stages that stay scalar.</summary>
    internal static Vector256<float> PerLane(Vector256<float> v, Func<float, float> f)
    {
        Span<float> lanes = stackalloc float[Lanes];
        v.CopyTo(lanes);
        for (int k = 0; k < Lanes; k++)
            lanes[k] = f(lanes[k]);
        return Vector256.Create((ReadOnlySpan<float>)lanes);
    }

    internal static Vector128<float> PerLane(Vector128<float> v, Func<float, float> f)
    {
        Span<float> lanes = stackalloc float[Lanes128];
        v.CopyTo(lanes);
        for (int k = 0; k < Lanes128; k++)
            lanes[k] = f(lanes[k]);
        return Vector128.Create((ReadOnlySpan<float>)lanes);
    }

    // Pure functions of a constant, evaluated once: the flat-white develop.scrub frame sits at exactly 1.0,
    // so without these every one of its lanes would pay a Pow.
    private static readonly float DecodeOfOne = Srgb.Decode(1f);
    private static readonly float EncodeOfOne = Srgb.Encode(1f);

    internal static Vector256<float> Decode(Vector256<float> e) =>
        Transfer(e, SrgbTransfer.DecodeTable, SrgbTransfer.DecodeSize, DecodeOfOne, Srgb.Decode);

    internal static Vector256<float> Encode(Vector256<float> l) =>
        Transfer(l, SrgbTransfer.EncodeTable, SrgbTransfer.EncodeSize, EncodeOfOne, Srgb.Encode);

    internal static Vector128<float> Decode(Vector128<float> e) =>
        Transfer(e, SrgbTransfer.DecodeTable, SrgbTransfer.DecodeSize, DecodeOfOne, Srgb.Decode);

    internal static Vector128<float> Encode(Vector128<float> l) =>
        Transfer(l, SrgbTransfer.EncodeTable, SrgbTransfer.EncodeSize, EncodeOfOne, Srgb.Encode);

    // SrgbTransfer.Decode and Encode lane by lane: +0 at or below 0, the exact curve at or above 1, and the
    // table lerp between, NaN included (its i is 0, as the scalar (int)NaN is, and the lerp stays NaN). The
    // gather index is clamped so the out-of-range lanes read inside the table; their lerp is discarded.
    private static Vector256<float> Transfer(Vector256<float> v, float[] table, int size, float atOne, Func<float, float> exact)
    {
        var x = v * Vector256.Create((float)size);
        var i = Vector256.ConvertToInt32(x);
        var at = Vector256.Min(Vector256.Max(i, Vector256<int>.Zero), Vector256.Create(size - 1));
        var t0 = Gather(table, at);
        var t1 = Gather(table, at + Vector256<int>.One);
        var result = t0 + (t1 - t0) * (x - Vector256.ConvertToSingle(i));
        result = Vector256.ConditionalSelect(Vector256.LessThanOrEqual(v, Vector256<float>.Zero), Vector256<float>.Zero, result);
        uint tail = Vector256.GreaterThanOrEqual(v, Vector256.Create(1f)).ExtractMostSignificantBits();
        if (tail == 0)
            return result;
        Span<float> lanes = stackalloc float[Lanes];
        result.CopyTo(lanes);
        for (int k = 0; k < Lanes; k++)
        {
            if ((tail & (1u << k)) == 0)
                continue;
            float value = v.GetElement(k);
            lanes[k] = value == 1f ? atOne : exact(value);
        }
        return Vector256.Create((ReadOnlySpan<float>)lanes);
    }

    private static Vector128<float> Transfer(Vector128<float> v, float[] table, int size, float atOne, Func<float, float> exact)
    {
        var x = v * Vector128.Create((float)size);
        var i = Vector128.ConvertToInt32(x);
        var at = Vector128.Min(Vector128.Max(i, Vector128<int>.Zero), Vector128.Create(size - 1));
        var t0 = Gather(table, at);
        var t1 = Gather(table, at + Vector128<int>.One);
        var result = t0 + (t1 - t0) * (x - Vector128.ConvertToSingle(i));
        result = Vector128.ConditionalSelect(Vector128.LessThanOrEqual(v, Vector128<float>.Zero), Vector128<float>.Zero, result);
        uint tail = Vector128.GreaterThanOrEqual(v, Vector128.Create(1f)).ExtractMostSignificantBits();
        if (tail == 0)
            return result;
        Span<float> lanes = stackalloc float[Lanes128];
        result.CopyTo(lanes);
        for (int k = 0; k < Lanes128; k++)
        {
            if ((tail & (1u << k)) == 0)
                continue;
            float value = v.GetElement(k);
            lanes[k] = value == 1f ? atOne : exact(value);
        }
        return Vector128.Create((ReadOnlySpan<float>)lanes);
    }
}
