// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/dwt.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The lifting steps of the reversible wavelet: what a sample gains or loses by its two neighbours of the other band.
internal enum LiftingStep
{
    // source - ((left + right + 2) >> 2)
    SubtractQuarter,

    // source + ((left + right) >> 1)
    AddHalf,

    // source - ((left + right) >> 1)
    SubtractHalf,

    // source + ((left + right + 2) >> 2)
    AddQuarter,
}

// The arithmetic of both wavelets over a run of samples, a row's or several columns' alike. The spans of one call have
// target's length unless said otherwise, and target may be source. Every width gives the same bits: integers wrap, and
// floats are multiplied and added in two roundings, never fused.
internal static class WaveletKernels
{
    internal static void Lift(
        Span<int> target,
        ReadOnlySpan<int> source,
        ReadOnlySpan<int> left,
        ReadOnlySpan<int> right,
        LiftingStep step,
        SimdWidth width
    )
    {
        switch (step)
        {
            case LiftingStep.SubtractQuarter:
                Lift(target, source, left, right, quarter: true, subtract: true, width);
                break;
            case LiftingStep.AddHalf:
                Lift(target, source, left, right, quarter: false, subtract: false, width);
                break;
            case LiftingStep.SubtractHalf:
                Lift(target, source, left, right, quarter: false, subtract: true, width);
                break;
            default:
                Lift(target, source, left, right, quarter: true, subtract: false, width);
                break;
        }
    }

    // target = source + (left + right) * factor
    internal static void Lift(
        Span<float> target,
        ReadOnlySpan<float> source,
        ReadOnlySpan<float> left,
        ReadOnlySpan<float> right,
        float factor,
        SimdWidth width
    )
    {
        int count = target.Length;
        ref float to = ref MemoryMarshal.GetReference(target);
        ref float from = ref MemoryMarshal.GetReference(source[..count]);
        ref float before = ref MemoryMarshal.GetReference(left[..count]);
        ref float after = ref MemoryMarshal.GetReference(right[..count]);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            Vector256<float> factors = Vector256.Create(factor);
            for (; i <= count - Vector256<float>.Count; i += Vector256<float>.Count)
            {
                Vector256<float> sum = Vector256.LoadUnsafe(ref before, (nuint)i) + Vector256.LoadUnsafe(ref after, (nuint)i);
                (Vector256.LoadUnsafe(ref from, (nuint)i) + (sum * factors)).StoreUnsafe(ref to, (nuint)i);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            Vector128<float> factors = Vector128.Create(factor);
            for (; i <= count - Vector128<float>.Count; i += Vector128<float>.Count)
            {
                Vector128<float> sum = Vector128.LoadUnsafe(ref before, (nuint)i) + Vector128.LoadUnsafe(ref after, (nuint)i);
                (Vector128.LoadUnsafe(ref from, (nuint)i) + (sum * factors)).StoreUnsafe(ref to, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            float sum = Unsafe.Add(ref before, i) + Unsafe.Add(ref after, i);
            Unsafe.Add(ref to, i) = Unsafe.Add(ref from, i) + (sum * factor);
        }
    }

    internal static void Scale(Span<float> target, ReadOnlySpan<float> source, float factor, SimdWidth width)
    {
        int count = target.Length;
        ref float to = ref MemoryMarshal.GetReference(target);
        ref float from = ref MemoryMarshal.GetReference(source[..count]);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i <= count - Vector256<float>.Count; i += Vector256<float>.Count)
                (Vector256.LoadUnsafe(ref from, (nuint)i) * factor).StoreUnsafe(ref to, (nuint)i);
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i <= count - Vector128<float>.Count; i += Vector128<float>.Count)
                (Vector128.LoadUnsafe(ref from, (nuint)i) * factor).StoreUnsafe(ref to, (nuint)i);
        }

        for (; i < count; i++)
            Unsafe.Add(ref to, i) = Unsafe.Add(ref from, i) * factor;
    }

    // target: the samples of even in its even places and those of odd between them. even is as long as odd or one
    // longer.
    internal static void Interleave(ReadOnlySpan<uint> even, ReadOnlySpan<uint> odd, Span<uint> target, SimdWidth width)
    {
        int pairs = odd.Length;
        ref uint evens = ref MemoryMarshal.GetReference(even[..(target.Length - pairs)]);
        ref uint odds = ref MemoryMarshal.GetReference(odd);
        ref uint to = ref MemoryMarshal.GetReference(target);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i <= pairs - Vector256<uint>.Count; i += Vector256<uint>.Count)
            {
                Vector256<uint> e = Vector256.LoadUnsafe(ref evens, (nuint)i);
                Vector256<uint> o = Vector256.LoadUnsafe(ref odds, (nuint)i);
                Vector256<ulong> lower = Vector256.WidenLower(e) | (Vector256.WidenLower(o) << 32);
                Vector256<ulong> upper = Vector256.WidenUpper(e) | (Vector256.WidenUpper(o) << 32);
                lower.AsUInt32().StoreUnsafe(ref to, (nuint)(2 * i));
                upper.AsUInt32().StoreUnsafe(ref to, (nuint)(2 * i) + (nuint)Vector256<uint>.Count);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i <= pairs - Vector128<uint>.Count; i += Vector128<uint>.Count)
            {
                Vector128<uint> e = Vector128.LoadUnsafe(ref evens, (nuint)i);
                Vector128<uint> o = Vector128.LoadUnsafe(ref odds, (nuint)i);
                Vector128<ulong> lower = Vector128.WidenLower(e) | (Vector128.WidenLower(o) << 32);
                Vector128<ulong> upper = Vector128.WidenUpper(e) | (Vector128.WidenUpper(o) << 32);
                lower.AsUInt32().StoreUnsafe(ref to, (nuint)(2 * i));
                upper.AsUInt32().StoreUnsafe(ref to, (nuint)(2 * i) + (nuint)Vector128<uint>.Count);
            }
        }

        for (; i < pairs; i++)
        {
            Unsafe.Add(ref to, 2 * i) = Unsafe.Add(ref evens, i);
            Unsafe.Add(ref to, (2 * i) + 1) = Unsafe.Add(ref odds, i);
        }

        if (target.Length > 2 * pairs)
            Unsafe.Add(ref to, 2 * pairs) = Unsafe.Add(ref evens, pairs);
    }

    // The reverse of Interleave.
    internal static void Deinterleave(ReadOnlySpan<uint> source, Span<uint> even, Span<uint> odd, SimdWidth width)
    {
        int pairs = odd.Length;
        ref uint from = ref MemoryMarshal.GetReference(source);
        ref uint evens = ref MemoryMarshal.GetReference(even[..(source.Length - pairs)]);
        ref uint odds = ref MemoryMarshal.GetReference(odd);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i <= pairs - Vector256<uint>.Count; i += Vector256<uint>.Count)
            {
                Vector256<ulong> a = Vector256.LoadUnsafe(ref from, (nuint)(2 * i)).AsUInt64();
                Vector256<ulong> b = Vector256.LoadUnsafe(ref from, (nuint)(2 * i) + (nuint)Vector256<uint>.Count).AsUInt64();
                Vector256.Narrow(a, b).StoreUnsafe(ref evens, (nuint)i);
                Vector256.Narrow(a >> 32, b >> 32).StoreUnsafe(ref odds, (nuint)i);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i <= pairs - Vector128<uint>.Count; i += Vector128<uint>.Count)
            {
                Vector128<ulong> a = Vector128.LoadUnsafe(ref from, (nuint)(2 * i)).AsUInt64();
                Vector128<ulong> b = Vector128.LoadUnsafe(ref from, (nuint)(2 * i) + (nuint)Vector128<uint>.Count).AsUInt64();
                Vector128.Narrow(a, b).StoreUnsafe(ref evens, (nuint)i);
                Vector128.Narrow(a >> 32, b >> 32).StoreUnsafe(ref odds, (nuint)i);
            }
        }

        for (; i < pairs; i++)
        {
            Unsafe.Add(ref evens, i) = Unsafe.Add(ref from, 2 * i);
            Unsafe.Add(ref odds, i) = Unsafe.Add(ref from, (2 * i) + 1);
        }

        if (source.Length > 2 * pairs)
            Unsafe.Add(ref evens, pairs) = Unsafe.Add(ref from, 2 * pairs);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Lift(
        Span<int> target,
        ReadOnlySpan<int> source,
        ReadOnlySpan<int> left,
        ReadOnlySpan<int> right,
        [ConstantExpected] bool quarter,
        [ConstantExpected] bool subtract,
        SimdWidth width
    )
    {
        int count = target.Length;
        ref int to = ref MemoryMarshal.GetReference(target);
        ref int from = ref MemoryMarshal.GetReference(source[..count]);
        ref int before = ref MemoryMarshal.GetReference(left[..count]);
        ref int after = ref MemoryMarshal.GetReference(right[..count]);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i <= count - Vector256<int>.Count; i += Vector256<int>.Count)
            {
                Vector256<int> sum = Vector256.LoadUnsafe(ref before, (nuint)i) + Vector256.LoadUnsafe(ref after, (nuint)i);
                sum = quarter ? (sum + Vector256.Create(2)) >> 2 : sum >> 1;
                Vector256<int> value = Vector256.LoadUnsafe(ref from, (nuint)i);
                (subtract ? value - sum : value + sum).StoreUnsafe(ref to, (nuint)i);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i <= count - Vector128<int>.Count; i += Vector128<int>.Count)
            {
                Vector128<int> sum = Vector128.LoadUnsafe(ref before, (nuint)i) + Vector128.LoadUnsafe(ref after, (nuint)i);
                sum = quarter ? (sum + Vector128.Create(2)) >> 2 : sum >> 1;
                Vector128<int> value = Vector128.LoadUnsafe(ref from, (nuint)i);
                (subtract ? value - sum : value + sum).StoreUnsafe(ref to, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            int sum = Unsafe.Add(ref before, i) + Unsafe.Add(ref after, i);
            sum = quarter ? (sum + 2) >> 2 : sum >> 1;
            int value = Unsafe.Add(ref from, i);
            Unsafe.Add(ref to, i) = subtract ? value - sum : value + sum;
        }
    }
}
