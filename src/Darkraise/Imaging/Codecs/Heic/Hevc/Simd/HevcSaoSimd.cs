// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComSampleAdaptiveOffset.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// One row of offsetBlock. HM carries each row's signs into the next; a sign it carries is sign(c - n) of the same two
// deblocked samples, so a row is computed from the source alone. The vector paths work on 16-bit lanes, 8 or 16
// samples at a time: below 15 bits a sample and its offset, clamped to the sample range first (it saturates the same
// way), fit a short. Deeper samples take the scalar path.
internal static class HevcSaoSimd
{
    private const int MaxVectorDepth = 14;

    // Band offset: result = clip(c + offsets[c >> (depth - 5)]) for count samples.
    internal static void Band(
        ReadOnlySpan<ushort> source,
        int sourceAt,
        Span<ushort> result,
        int resultAt,
        int count,
        ReadOnlySpan<int> offsets,
        int bitDepth
    )
    {
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256:
                BandV256(source, sourceAt, result, resultAt, count, offsets, bitDepth);
                break;
            case SimdWidth.V128:
                BandV128(source, sourceAt, result, resultAt, count, offsets, bitDepth);
                break;
            default:
                BandScalar(source, sourceAt, result, resultAt, count, offsets, bitDepth);
                break;
        }
    }

    internal static void BandScalar(
        ReadOnlySpan<ushort> source,
        int sourceAt,
        Span<ushort> result,
        int resultAt,
        int count,
        ReadOnlySpan<int> offsets,
        int bitDepth
    )
    {
        int shift = bitDepth - 5;
        int maximum = (1 << bitDepth) - 1;
        for (int x = 0; x < count; x++)
        {
            int sample = source[sourceAt + x];
            result[resultAt + x] = (ushort)Math.Clamp(sample + offsets[sample >> shift], 0, maximum);
        }
    }

    internal static void BandV128(
        ReadOnlySpan<ushort> source,
        int sourceAt,
        Span<ushort> result,
        int resultAt,
        int count,
        ReadOnlySpan<int> offsets,
        int bitDepth
    )
    {
        if (bitDepth > MaxVectorDepth)
        {
            BandScalar(source, sourceAt, result, resultAt, count, offsets, bitDepth);
            return;
        }

        int shift = bitDepth - 5;
        int maximum = (1 << bitDepth) - 1;
        var high = Vector128.Create((short)maximum);
        int x = 0;
        for (; x + 8 <= count; x += 8)
        {
            Vector128<short> sample = Vector128.Create(source.Slice(sourceAt + x, 8)).AsInt16();
            Vector128<short> band = Vector128.ShiftRightLogical(sample, shift);
            Vector128<short> offset = Vector128<short>.Zero;
            for (int b = 0; b < 32; b++)
            {
                if (offsets[b] != 0)
                {
                    var value = Vector128.Create((short)Math.Clamp(offsets[b], -maximum, maximum));
                    offset = Vector128.ConditionalSelect(Vector128.Equals(band, Vector128.Create((short)b)), value, offset);
                }
            }

            Vector128.Clamp(sample + offset, Vector128<short>.Zero, high).AsUInt16().CopyTo(result[(resultAt + x)..]);
        }

        BandScalar(source, sourceAt + x, result, resultAt + x, count - x, offsets, bitDepth);
    }

    internal static void BandV256(
        ReadOnlySpan<ushort> source,
        int sourceAt,
        Span<ushort> result,
        int resultAt,
        int count,
        ReadOnlySpan<int> offsets,
        int bitDepth
    )
    {
        if (bitDepth > MaxVectorDepth)
        {
            BandScalar(source, sourceAt, result, resultAt, count, offsets, bitDepth);
            return;
        }

        int shift = bitDepth - 5;
        int maximum = (1 << bitDepth) - 1;
        var high = Vector256.Create((short)maximum);
        int x = 0;
        for (; x + 16 <= count; x += 16)
        {
            Vector256<short> sample = Vector256.Create(source.Slice(sourceAt + x, 16)).AsInt16();
            Vector256<short> band = Vector256.ShiftRightLogical(sample, shift);
            Vector256<short> offset = Vector256<short>.Zero;
            for (int b = 0; b < 32; b++)
            {
                if (offsets[b] != 0)
                {
                    var value = Vector256.Create((short)Math.Clamp(offsets[b], -maximum, maximum));
                    offset = Vector256.ConditionalSelect(Vector256.Equals(band, Vector256.Create((short)b)), value, offset);
                }
            }

            Vector256.Clamp(sample + offset, Vector256<short>.Zero, high).AsUInt16().CopyTo(result[(resultAt + x)..]);
        }

        BandV128(source, sourceAt + x, result, resultAt + x, count - x, offsets, bitDepth);
    }

    // Edge offset: result = clip(c + offsets[sign(c - a) + sign(c - b) + 2]) for count samples, where a and b are the
    // samples first and second away from c in the source.
    internal static void Edge(
        ReadOnlySpan<ushort> source,
        int sourceAt,
        int first,
        int second,
        Span<ushort> result,
        int resultAt,
        int count,
        ReadOnlySpan<int> offsets,
        int bitDepth
    )
    {
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256:
                EdgeV256(source, sourceAt, first, second, result, resultAt, count, offsets, bitDepth);
                break;
            case SimdWidth.V128:
                EdgeV128(source, sourceAt, first, second, result, resultAt, count, offsets, bitDepth);
                break;
            default:
                EdgeScalar(source, sourceAt, first, second, result, resultAt, count, offsets, bitDepth);
                break;
        }
    }

    internal static void EdgeScalar(
        ReadOnlySpan<ushort> source,
        int sourceAt,
        int first,
        int second,
        Span<ushort> result,
        int resultAt,
        int count,
        ReadOnlySpan<int> offsets,
        int bitDepth
    )
    {
        int maximum = (1 << bitDepth) - 1;
        for (int x = 0; x < count; x++)
        {
            int at = sourceAt + x;
            int sample = source[at];
            int edge = Math.Sign(sample - source[at + first]) + Math.Sign(sample - source[at + second]);
            result[resultAt + x] = (ushort)Math.Clamp(sample + offsets[edge + 2], 0, maximum);
        }
    }

    internal static void EdgeV128(
        ReadOnlySpan<ushort> source,
        int sourceAt,
        int first,
        int second,
        Span<ushort> result,
        int resultAt,
        int count,
        ReadOnlySpan<int> offsets,
        int bitDepth
    )
    {
        if (bitDepth > MaxVectorDepth)
        {
            EdgeScalar(source, sourceAt, first, second, result, resultAt, count, offsets, bitDepth);
            return;
        }

        int maximum = (1 << bitDepth) - 1;
        var high = Vector128.Create((short)maximum);
        Span<short> clamped = stackalloc short[5];
        for (int e = 0; e < 5; e++)
            clamped[e] = (short)Math.Clamp(offsets[e], -maximum, maximum);
        int x = 0;
        for (; x + 8 <= count; x += 8)
        {
            int at = sourceAt + x;
            Vector128<short> sample = Vector128.Create(source.Slice(at, 8)).AsInt16();
            Vector128<short> a = Vector128.Create(source.Slice(at + first, 8)).AsInt16();
            Vector128<short> b = Vector128.Create(source.Slice(at + second, 8)).AsInt16();
            Vector128<short> edge =
                Vector128.LessThan(sample, a)
                - Vector128.GreaterThan(sample, a)
                + Vector128.LessThan(sample, b)
                - Vector128.GreaterThan(sample, b);
            Vector128<short> offset = Vector128<short>.Zero;
            for (int e = 0; e < 5; e++)
            {
                if (clamped[e] != 0)
                {
                    offset = Vector128.ConditionalSelect(
                        Vector128.Equals(edge, Vector128.Create((short)(e - 2))),
                        Vector128.Create(clamped[e]),
                        offset
                    );
                }
            }

            Vector128.Clamp(sample + offset, Vector128<short>.Zero, high).AsUInt16().CopyTo(result[(resultAt + x)..]);
        }

        EdgeScalar(source, sourceAt + x, first, second, result, resultAt + x, count - x, offsets, bitDepth);
    }

    internal static void EdgeV256(
        ReadOnlySpan<ushort> source,
        int sourceAt,
        int first,
        int second,
        Span<ushort> result,
        int resultAt,
        int count,
        ReadOnlySpan<int> offsets,
        int bitDepth
    )
    {
        if (bitDepth > MaxVectorDepth)
        {
            EdgeScalar(source, sourceAt, first, second, result, resultAt, count, offsets, bitDepth);
            return;
        }

        int maximum = (1 << bitDepth) - 1;
        var high = Vector256.Create((short)maximum);
        Span<short> clamped = stackalloc short[5];
        for (int e = 0; e < 5; e++)
            clamped[e] = (short)Math.Clamp(offsets[e], -maximum, maximum);
        int x = 0;
        for (; x + 16 <= count; x += 16)
        {
            int at = sourceAt + x;
            Vector256<short> sample = Vector256.Create(source.Slice(at, 16)).AsInt16();
            Vector256<short> a = Vector256.Create(source.Slice(at + first, 16)).AsInt16();
            Vector256<short> b = Vector256.Create(source.Slice(at + second, 16)).AsInt16();
            Vector256<short> edge =
                Vector256.LessThan(sample, a)
                - Vector256.GreaterThan(sample, a)
                + Vector256.LessThan(sample, b)
                - Vector256.GreaterThan(sample, b);
            Vector256<short> offset = Vector256<short>.Zero;
            for (int e = 0; e < 5; e++)
            {
                if (clamped[e] != 0)
                {
                    offset = Vector256.ConditionalSelect(
                        Vector256.Equals(edge, Vector256.Create((short)(e - 2))),
                        Vector256.Create(clamped[e]),
                        offset
                    );
                }
            }

            Vector256.Clamp(sample + offset, Vector256<short>.Zero, high).AsUInt16().CopyTo(result[(resultAt + x)..]);
        }

        EdgeV128(source, sourceAt + x, first, second, result, resultAt + x, count - x, offsets, bitDepth);
    }
}
