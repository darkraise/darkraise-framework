using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Resampling;

// The vector forms of the two passes. A lane does what the scalar loop does to its sample, in its order, so the bits
// are the scalar path's.
internal static partial class ResamplePasses
{
    private const int VectorLanes = 4;

    // A pixel's first four channels (or all of them, when it has fewer) fill one 128-bit vector, and each of the four
    // sums is one; a fifth channel onwards is summed as the scalar path sums it. One channel alone fills a vector with
    // four taps, whose lanes are the four sums.
    internal static void HorizontalV128(ReadOnlySpan<float> source, Span<float> target, int channels, ResampleWeights weights)
    {
        if (channels == 1)
        {
            HorizontalOne(source, target, weights);
            return;
        }

        ReadOnlySpan<int> firsts = weights.Firsts;
        ReadOnlySpan<int> counts = weights.Counts;
        ReadOnlySpan<float> table = weights.Weights;
        int stride = weights.Stride;
        int lanes = Math.Min(channels, VectorLanes);
        for (int x = 0; x < firsts.Length; x++)
        {
            ReadOnlySpan<float> taps = table.Slice(x * stride, counts[x]);
            int start = firsts[x] * channels;
            ReadOnlySpan<float> pixels = source.Slice(start, taps.Length * channels);
            Vector128<float> s0 = Vector128<float>.Zero,
                s1 = Vector128<float>.Zero,
                s2 = Vector128<float>.Zero,
                s3 = Vector128<float>.Zero;
            int k = 0;
            for (; k + VectorLanes <= taps.Length; k += VectorLanes)
            {
                s0 += Vector128.Create(taps[k]) * Lanes(source, start + (k * channels), lanes);
                s1 += Vector128.Create(taps[k + 1]) * Lanes(source, start + ((k + 1) * channels), lanes);
                s2 += Vector128.Create(taps[k + 2]) * Lanes(source, start + ((k + 2) * channels), lanes);
                s3 += Vector128.Create(taps[k + 3]) * Lanes(source, start + ((k + 3) * channels), lanes);
            }

            Vector128<float> sum = Finish(source, start, channels, lanes, taps, k, s0, s1, s2, s3);
            Store(sum, target.Slice(x * channels, channels), lanes);
            LaterChannels(pixels, target.Slice(x * channels, channels), taps);
        }
    }

    // Two sums share one 256-bit vector.
    internal static void HorizontalV256(ReadOnlySpan<float> source, Span<float> target, int channels, ResampleWeights weights)
    {
        if (channels == 1)
        {
            HorizontalOne(source, target, weights);
            return;
        }

        ReadOnlySpan<int> firsts = weights.Firsts;
        ReadOnlySpan<int> counts = weights.Counts;
        ReadOnlySpan<float> table = weights.Weights;
        int stride = weights.Stride;
        int lanes = Math.Min(channels, VectorLanes);
        for (int x = 0; x < firsts.Length; x++)
        {
            ReadOnlySpan<float> taps = table.Slice(x * stride, counts[x]);
            int start = firsts[x] * channels;
            ReadOnlySpan<float> pixels = source.Slice(start, taps.Length * channels);
            Vector256<float> s01 = Vector256<float>.Zero,
                s23 = Vector256<float>.Zero;
            int k = 0;
            for (; k + VectorLanes <= taps.Length; k += VectorLanes)
            {
                var four = Vector128.Create(taps.Slice(k, VectorLanes));
                var both = Vector256.Create(four, four);
                int at = start + (k * channels);
                s01 += Vector256.Shuffle(both, Vector256.Create(0, 0, 0, 0, 5, 5, 5, 5)) * Pair(source, at, channels, lanes);
                s23 +=
                    Vector256.Shuffle(both, Vector256.Create(2, 2, 2, 2, 7, 7, 7, 7))
                    * Pair(source, at + (2 * channels), channels, lanes);
            }

            Vector128<float> sum = Finish(
                source,
                start,
                channels,
                lanes,
                taps,
                k,
                s01.GetLower(),
                s01.GetUpper(),
                s23.GetLower(),
                s23.GetUpper()
            );
            Store(sum, target.Slice(x * channels, channels), lanes);
            LaterChannels(pixels, target.Slice(x * channels, channels), taps);
        }
    }

    private static void HorizontalOne(ReadOnlySpan<float> source, Span<float> target, ResampleWeights weights)
    {
        ReadOnlySpan<int> firsts = weights.Firsts;
        ReadOnlySpan<int> counts = weights.Counts;
        ReadOnlySpan<float> table = weights.Weights;
        int stride = weights.Stride;
        for (int x = 0; x < firsts.Length; x++)
        {
            ReadOnlySpan<float> taps = table.Slice(x * stride, counts[x]);
            ReadOnlySpan<float> pixels = source.Slice(firsts[x], taps.Length);
            Vector128<float> sums = Vector128<float>.Zero;
            int k = 0;
            for (; k + VectorLanes <= taps.Length; k += VectorLanes)
            {
                sums += Vector128.Create(taps.Slice(k, VectorLanes)) * Vector128.Create(pixels.Slice(k, VectorLanes));
            }

            float s0 = sums.ToScalar(),
                s1 = sums.GetElement(1),
                s2 = sums.GetElement(2);
            if (k < taps.Length)
                s0 += taps[k] * pixels[k];
            if (k + 1 < taps.Length)
                s1 += taps[k + 1] * pixels[k + 1];
            if (k + 2 < taps.Length)
                s2 += taps[k + 2] * pixels[k + 2];
            target[x] = (s0 + s2) + (s1 + sums.GetElement(3));
        }
    }

    // The last one to three taps, then the four sums as one.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> Finish(
        ReadOnlySpan<float> source,
        int start,
        int channels,
        int lanes,
        ReadOnlySpan<float> taps,
        int k,
        Vector128<float> s0,
        Vector128<float> s1,
        Vector128<float> s2,
        Vector128<float> s3
    )
    {
        if (k < taps.Length)
            s0 += Vector128.Create(taps[k]) * Lanes(source, start + (k * channels), lanes);
        if (k + 1 < taps.Length)
            s1 += Vector128.Create(taps[k + 1]) * Lanes(source, start + ((k + 1) * channels), lanes);
        if (k + 2 < taps.Length)
            s2 += Vector128.Create(taps[k + 2]) * Lanes(source, start + ((k + 2) * channels), lanes);
        return (s0 + s2) + (s1 + s3);
    }

    internal static void VerticalV128(ReadOnlySpan<float> source, Span<float> sums, float weight)
    {
        source = source[..sums.Length];
        ref float from = ref MemoryMarshal.GetReference(source);
        ref float into = ref MemoryMarshal.GetReference(sums);
        Vector128<float> weights = Vector128.Create(weight);
        int i = 0;
        for (; i + VectorLanes <= sums.Length; i += VectorLanes)
        {
            Vector128<float> sum = Vector128.LoadUnsafe(ref into, (nuint)i);
            (sum + (weights * Vector128.LoadUnsafe(ref from, (nuint)i))).StoreUnsafe(ref into, (nuint)i);
        }

        for (; i < sums.Length; i++)
        {
            sums[i] += weight * source[i];
        }
    }

    internal static void VerticalV256(ReadOnlySpan<float> source, Span<float> sums, float weight)
    {
        source = source[..sums.Length];
        ref float from = ref MemoryMarshal.GetReference(source);
        ref float into = ref MemoryMarshal.GetReference(sums);
        Vector256<float> weights = Vector256.Create(weight);
        int i = 0;
        for (; i + Vector256<float>.Count <= sums.Length; i += Vector256<float>.Count)
        {
            Vector256<float> sum = Vector256.LoadUnsafe(ref into, (nuint)i);
            (sum + (weights * Vector256.LoadUnsafe(ref from, (nuint)i))).StoreUnsafe(ref into, (nuint)i);
        }

        for (; i < sums.Length; i++)
        {
            sums[i] += weight * source[i];
        }
    }

    private static int VerticalFourV128(
        ReadOnlySpan<float> first,
        ReadOnlySpan<float> second,
        ReadOnlySpan<float> third,
        ReadOnlySpan<float> fourth,
        Span<float> sums,
        ReadOnlySpan<float> taps
    )
    {
        ref float r0 = ref MemoryMarshal.GetReference(first[..sums.Length]);
        ref float r1 = ref MemoryMarshal.GetReference(second[..sums.Length]);
        ref float r2 = ref MemoryMarshal.GetReference(third[..sums.Length]);
        ref float r3 = ref MemoryMarshal.GetReference(fourth[..sums.Length]);
        ref float into = ref MemoryMarshal.GetReference(sums);
        Vector128<float> w0 = Vector128.Create(taps[0]),
            w1 = Vector128.Create(taps[1]),
            w2 = Vector128.Create(taps[2]),
            w3 = Vector128.Create(taps[3]);
        int i = 0;
        for (; i + 4 <= sums.Length; i += 4)
        {
            nuint at = (nuint)i;
            Vector128<float> sum = Vector128.LoadUnsafe(ref into, at);
            sum += w0 * Vector128.LoadUnsafe(ref r0, at);
            sum += w1 * Vector128.LoadUnsafe(ref r1, at);
            sum += w2 * Vector128.LoadUnsafe(ref r2, at);
            sum += w3 * Vector128.LoadUnsafe(ref r3, at);
            sum.StoreUnsafe(ref into, at);
        }

        return i;
    }

    private static int VerticalFourV256(
        ReadOnlySpan<float> first,
        ReadOnlySpan<float> second,
        ReadOnlySpan<float> third,
        ReadOnlySpan<float> fourth,
        Span<float> sums,
        ReadOnlySpan<float> taps
    )
    {
        ref float r0 = ref MemoryMarshal.GetReference(first[..sums.Length]);
        ref float r1 = ref MemoryMarshal.GetReference(second[..sums.Length]);
        ref float r2 = ref MemoryMarshal.GetReference(third[..sums.Length]);
        ref float r3 = ref MemoryMarshal.GetReference(fourth[..sums.Length]);
        ref float into = ref MemoryMarshal.GetReference(sums);
        Vector256<float> w0 = Vector256.Create(taps[0]),
            w1 = Vector256.Create(taps[1]),
            w2 = Vector256.Create(taps[2]),
            w3 = Vector256.Create(taps[3]);
        int i = 0;
        for (; i + 8 <= sums.Length; i += 8)
        {
            nuint at = (nuint)i;
            Vector256<float> sum = Vector256.LoadUnsafe(ref into, at);
            sum += w0 * Vector256.LoadUnsafe(ref r0, at);
            sum += w1 * Vector256.LoadUnsafe(ref r1, at);
            sum += w2 * Vector256.LoadUnsafe(ref r2, at);
            sum += w3 * Vector256.LoadUnsafe(ref r3, at);
            sum.StoreUnsafe(ref into, at);
        }

        return i;
    }

    // Two neighbouring pixels.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Pair(ReadOnlySpan<float> source, int offset, int channels, int lanes) =>
        channels == VectorLanes
            ? Vector256.Create(source.Slice(offset, 2 * VectorLanes))
            : Vector256.Create(Lanes(source, offset, lanes), Lanes(source, offset + channels, lanes));

    // The pixel at offset as one vector. With fewer than four channels the load takes the next pixel's samples into
    // the lanes nobody reads; the row's last pixel has none to take and is built from its own samples.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> Lanes(ReadOnlySpan<float> source, int offset, int lanes)
    {
        if (offset + VectorLanes <= source.Length)
        {
            return Vector128.Create(source.Slice(offset, VectorLanes));
        }

        return lanes == 3
            ? Vector128.Create(source[offset], source[offset + 1], source[offset + 2], 0f)
            : Vector128.Create(source[offset], source[offset + 1], 0f, 0f);
    }

    private static void Store(Vector128<float> sum, Span<float> pixel, int lanes)
    {
        if (lanes == VectorLanes)
        {
            sum.CopyTo(pixel);
            return;
        }

        for (int c = 0; c < lanes; c++)
        {
            pixel[c] = sum.GetElement(c);
        }
    }

    // The channels past the fourth of one target pixel, summed as HorizontalScalar sums every channel.
    private static void LaterChannels(ReadOnlySpan<float> pixels, Span<float> pixel, ReadOnlySpan<float> taps)
    {
        int channels = pixel.Length;
        for (int c = VectorLanes; c < channels; c++)
        {
            pixel[c] = Channel(pixels, taps, channels, c);
        }
    }
}
