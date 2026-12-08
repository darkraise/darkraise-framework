using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Resampling;

// The vector forms of the two passes. A vector lane does what the scalar loop does to its sample: the products are
// added one tap at a time from zero, with a separate multiply and add, so the bits are the scalar path's.
internal static partial class ResamplePasses
{
    private const int VectorLanes = 4;

    // A pixel's first four channels (or all of them, when it has fewer) fill one 128-bit vector; one channel alone
    // has nothing to share a vector with, and a fifth channel onwards is summed as the scalar path sums it.
    internal static void HorizontalV128(ReadOnlySpan<float> source, Span<float> target, int channels, ResampleWeights weights)
    {
        if (channels == 1)
        {
            HorizontalScalar(source, target, channels, weights);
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
            Vector128<float> sum = Vector128<float>.Zero;
            for (int k = 0; k < taps.Length; k++)
            {
                sum += Vector128.Create(taps[k]) * Lanes(source, start + (k * channels), lanes);
            }

            Store(sum, target.Slice(x * channels, channels), lanes);
            LaterChannels(pixels, target.Slice(x * channels, channels), taps);
        }
    }

    // Two neighbouring target pixels share one 256-bit vector for the taps both have; the longer one finishes in its
    // 128-bit half.
    internal static void HorizontalV256(ReadOnlySpan<float> source, Span<float> target, int channels, ResampleWeights weights)
    {
        if (channels == 1)
        {
            HorizontalScalar(source, target, channels, weights);
            return;
        }

        ReadOnlySpan<int> firsts = weights.Firsts;
        ReadOnlySpan<int> counts = weights.Counts;
        ReadOnlySpan<float> table = weights.Weights;
        int stride = weights.Stride;
        int lanes = Math.Min(channels, VectorLanes);
        for (int x = 0; x < firsts.Length; x += 2)
        {
            bool paired = x + 1 < firsts.Length;
            ReadOnlySpan<float> tapsA = table.Slice(x * stride, counts[x]);
            ReadOnlySpan<float> tapsB = paired ? table.Slice((x + 1) * stride, counts[x + 1]) : default;
            int startA = firsts[x] * channels;
            int startB = paired ? firsts[x + 1] * channels : 0;
            ReadOnlySpan<float> pixelsA = source.Slice(startA, tapsA.Length * channels);
            ReadOnlySpan<float> pixelsB = source.Slice(startB, tapsB.Length * channels);

            int shared = Math.Min(tapsA.Length, tapsB.Length);
            Vector256<float> sums = Vector256<float>.Zero;
            for (int k = 0; k < shared; k++)
            {
                Vector256<float> pair = Vector256.Create(
                    Lanes(source, startA + (k * channels), lanes),
                    Lanes(source, startB + (k * channels), lanes)
                );
                sums += Vector256.Create(Vector128.Create(tapsA[k]), Vector128.Create(tapsB[k])) * pair;
            }

            Vector128<float> sumA = sums.GetLower();
            for (int k = shared; k < tapsA.Length; k++)
            {
                sumA += Vector128.Create(tapsA[k]) * Lanes(source, startA + (k * channels), lanes);
            }

            Store(sumA, target.Slice(x * channels, channels), lanes);
            LaterChannels(pixelsA, target.Slice(x * channels, channels), tapsA);
            if (!paired)
            {
                break;
            }

            Vector128<float> sumB = sums.GetUpper();
            for (int k = shared; k < tapsB.Length; k++)
            {
                sumB += Vector128.Create(tapsB[k]) * Lanes(source, startB + (k * channels), lanes);
            }

            Store(sumB, target.Slice((x + 1) * channels, channels), lanes);
            LaterChannels(pixelsB, target.Slice((x + 1) * channels, channels), tapsB);
        }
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

    // The pixel at offset as one vector. With fewer than four channels the load takes the next pixel's samples into
    // the lanes nobody reads; the row's last pixel has none to take and is built from its own samples.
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
            float sum = 0f;
            for (int k = 0; k < taps.Length; k++)
            {
                sum += taps[k] * pixels[(k * channels) + c];
            }

            pixel[c] = sum;
        }
    }
}
