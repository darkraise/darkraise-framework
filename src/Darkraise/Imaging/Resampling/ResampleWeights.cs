using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Resampling;

// One axis's filter table: for every output index the first source tap, the tap count and the weights, which sum to
// one. Each output index owns Stride weight slots; the slots past its count are zero. Neither the first nor the last
// tap ever decreases from one output index to the next, which is what lets a streaming pass open and close its rows
// in order.
internal sealed class ResampleWeights
{
    private readonly byte[] _storage;

    private ResampleWeights(byte[] storage, int length, int stride)
    {
        _storage = storage;
        Length = length;
        Stride = stride;
    }

    internal int Length { get; }

    internal int Stride { get; }

    internal int WeightCount => Length * Stride;

    internal ReadOnlySpan<int> Firsts => MemoryMarshal.Cast<byte, int>(_storage.AsSpan(0, Length * sizeof(int)));

    internal ReadOnlySpan<int> Counts =>
        MemoryMarshal.Cast<byte, int>(_storage.AsSpan(Length * sizeof(int), Length * sizeof(int)));

    internal ReadOnlySpan<float> Weights =>
        MemoryMarshal.Cast<byte, float>(_storage.AsSpan(Length * 2 * sizeof(int), WeightCount * sizeof(float)));

    internal int First(int index) => Firsts[index];

    internal int Count(int index) => Counts[index];

    internal ReadOnlySpan<float> Row(int index) => Weights.Slice(index * Stride, Counts[index]);

    // The bytes Build needs: two integers per output index and Stride weights. Stride is at most 2r + 2 taps of the
    // stretched kernel, so the table never holds more than (2r + 2)·max(sourceLength, targetLength) weights.
    internal static int StorageLength(ResampleFilter filter, int sourceLength, int targetLength) =>
        checked((int)StorageBytes(filter, sourceLength, targetLength));

    // StorageLength without the int range: what a table would take, for a bound computed before anything is rented.
    internal static long StorageBytes(ResampleFilter filter, int sourceLength, int targetLength) =>
        (long)targetLength * (2 + StrideOf(filter, sourceLength, targetLength)) * sizeof(float);

    // The table for output indices 0 to targetLength − 1 over the source pixels sourceStart to
    // sourceStart + sourceLength − 1, written into storage, which the caller owns and keeps alive with the table. shift
    // moves every centre by source pixels, for samples that do not lie in the middle of the area they stand for. pace is
    // how many source pixels an output pixel covers when that is a little less than the lengths say, because the last
    // source pixel stands for less than a whole one.
    internal static ResampleWeights Build(
        ResampleFilter filter,
        int sourceStart,
        int sourceLength,
        int targetLength,
        byte[] storage,
        double shift = 0,
        double? pace = null
    )
    {
        if (filter == ResampleFilter.Nearest)
        {
            throw new ArgumentOutOfRangeException(nameof(filter), filter, "Nearest picks one pixel and has no weights.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(sourceStart);
        ArgumentOutOfRangeException.ThrowIfLessThan(sourceLength, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetLength, 1);
        ArgumentNullException.ThrowIfNull(storage);
        int stride = StrideOf(filter, sourceLength, targetLength);
        if (storage.Length < StorageLength(filter, sourceLength, targetLength))
        {
            throw new ArgumentException("The storage is smaller than StorageLength asks for.", nameof(storage));
        }

        Span<int> firsts = MemoryMarshal.Cast<byte, int>(storage.AsSpan(0, targetLength * sizeof(int)));
        Span<int> counts = MemoryMarshal.Cast<byte, int>(storage.AsSpan(targetLength * sizeof(int), targetLength * sizeof(int)));
        Span<float> weights = MemoryMarshal.Cast<byte, float>(
            storage.AsSpan(targetLength * 2 * sizeof(int), targetLength * stride * sizeof(float))
        );

        double scale = pace ?? (double)sourceLength / targetLength;
        double stretch = Math.Max(scale, 1.0);
        double reach = ResampleKernel.Radius(filter) * stretch;
        int last = sourceLength - 1;
        for (int i = 0; i < targetLength; i++)
        {
            double centre = ((i + 0.5) * scale) - 0.5 + shift;
            long low = (long)Math.Ceiling(centre - reach);
            long high = (long)Math.Floor(centre + reach);
            int from = (int)Math.Clamp(low, 0, last);
            int to = (int)Math.Clamp(high, 0, last);

            // Taps of weight zero at either end are left out, so a pixel the filter ignores is never read.
            double sum = 0;
            int firstTap = to;
            int lastTap = from;
            for (int tap = from; tap <= to; tap++)
            {
                double weight = Folded(filter, centre, stretch, tap, low, high, last);
                sum += weight;
                if (weight != 0.0)
                {
                    firstTap = Math.Min(firstTap, tap);
                    lastTap = tap;
                }
            }

            int count = lastTap - firstTap + 1;
            Span<float> row = weights.Slice(i * stride, stride);
            for (int k = 0; k < count; k++)
            {
                row[k] = (float)(Folded(filter, centre, stretch, firstTap + k, low, high, last) / sum);
            }

            row[count..].Clear();
            firsts[i] = sourceStart + firstTap;
            counts[i] = count;
        }

        KeepTapsInOrder(firsts, counts, weights, stride);
        return new ResampleWeights(storage, targetLength, stride);
    }

    // Dropping zero taps can leave a row ending before its predecessor or starting after its successor (a Catmull-Rom
    // row centred on a pixel is that pixel alone). Such a row takes the zero taps back, which never needs more slots
    // than its untrimmed taps did.
    private static void KeepTapsInOrder(Span<int> firsts, Span<int> counts, Span<float> weights, int stride)
    {
        int highest = -1;
        for (int i = 0; i < firsts.Length; i++)
        {
            int last = firsts[i] + counts[i] - 1;
            if (last < highest)
            {
                counts[i] += highest - last;
            }
            else
            {
                highest = last;
            }
        }

        int lowest = int.MaxValue;
        for (int i = firsts.Length - 1; i >= 0; i--)
        {
            int shift = firsts[i] - lowest;
            if (shift <= 0)
            {
                lowest = firsts[i];
                continue;
            }

            Span<float> row = weights.Slice(i * stride, stride);
            row[..counts[i]].CopyTo(row[shift..]);
            row[..shift].Clear();
            firsts[i] = lowest;
            counts[i] += shift;
        }
    }

    // The weight of one source pixel, an edge pixel taking every tap that falls outside the source on its side.
    private static double Folded(ResampleFilter filter, double centre, double stretch, int tap, long low, long high, int last)
    {
        long from = tap == 0 ? Math.Min(low, 0) : tap;
        long to = tap == last ? Math.Max(high, last) : tap;
        double weight = 0;
        for (long position = from; position <= to; position++)
        {
            weight += ResampleKernel.Evaluate(filter, (position - centre) / stretch);
        }

        return weight;
    }

    // An interval of width 2·reach holds at most floor(2·reach) + 1 integers; one more slot absorbs the rounding of
    // its two ends. Folding onto the edges never leaves more taps than the source has pixels.
    private static int StrideOf(ResampleFilter filter, int sourceLength, int targetLength)
    {
        double stretch = Math.Max((double)sourceLength / targetLength, 1.0);
        double taps = Math.Floor(2.0 * ResampleKernel.Radius(filter) * stretch) + 2.0;
        return (int)Math.Min(taps, sourceLength);
    }
}
