// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_cluster.cc, enc_cluster.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// How often each symbol occurs in a context or a cluster of contexts.
internal sealed class JxlHistogram
{
    private int[] _counts = [];

    // The counts up to the highest symbol, with zeros up to a multiple of eight. Costs depend on the length.
    public ReadOnlySpan<int> Counts => _counts;

    public long Total { get; private set; }

    // Shannon's entropy in bits as UpdateEntropy left it, or the cost the clustering keeps here.
    public float Entropy { get; set; }

    // One more than the highest symbol; 1 when there is none.
    public int AlphabetSize => Math.Max(1, Counts.LastIndexOfAnyExcept(0) + 1);

    public JxlHistogram Clone() =>
        new()
        {
            _counts = [.. _counts],
            Total = Total,
            Entropy = Entropy,
        };

    public void Clear()
    {
        _counts = [];
        Total = 0;
    }

    // Takes counts, whose length is a multiple of eight that ends with the highest symbol's eight.
    public void Replace(int[] counts)
    {
        _counts = counts;
        Total = 0;
        foreach (int count in counts)
        {
            Total += count;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(uint symbol)
    {
        if (symbol >= (uint)_counts.Length)
        {
            Array.Resize(ref _counts, checked((int)(symbol / 8) + 1) * 8);
        }

        _counts[symbol]++;
        Total++;
    }

    public void Add(JxlHistogram other)
    {
        if (other._counts.Length > _counts.Length)
        {
            Array.Resize(ref _counts, other._counts.Length);
        }

        for (int i = 0; i < other._counts.Length; i++)
        {
            _counts[i] += other._counts[i];
        }

        Total += other.Total;
    }

    // HistogramEntropy.
    public void UpdateEntropy()
    {
        if (Total == 0)
        {
            Entropy = 0;
            return;
        }

        var inverseTotal = JxlFloat8.Splat(1.0f / Total);
        var total = JxlFloat8.Splat(Total);
        var sum = JxlFloat8.Splat(0);
        ref int counts = ref MemoryMarshal.GetArrayDataReference(_counts);
        for (int i = 0; i < _counts.Length; i += 8)
        {
            sum += EntropyOf(Lanes(Vector256.LoadUnsafe(ref counts, (nuint)i)), inverseTotal, total);
        }

        Entropy = JxlFloat8.Sum(sum);
    }

    // HistogramDistance: the bits that coding both with one code costs over a code for each. Both entropies are kept.
    public static float Distance(JxlHistogram a, JxlHistogram b)
    {
        if (a.Total == 0 || b.Total == 0)
        {
            return 0;
        }

        var inverseTotal = JxlFloat8.Splat(1.0f / (a.Total + b.Total));
        var total = JxlFloat8.Splat(a.Total + b.Total);
        var sum = JxlFloat8.Splat(0);
        int[] longer = a._counts.Length >= b._counts.Length ? a._counts : b._counts;
        int[] shorter = a._counts.Length >= b._counts.Length ? b._counts : a._counts;
        ref int longerCounts = ref MemoryMarshal.GetArrayDataReference(longer);
        ref int shorterCounts = ref MemoryMarshal.GetArrayDataReference(shorter);
        int i = 0;
        for (; i < shorter.Length; i += 8)
        {
            Vector256<int> counts =
                Vector256.LoadUnsafe(ref longerCounts, (nuint)i) + Vector256.LoadUnsafe(ref shorterCounts, (nuint)i);
            sum += EntropyOf(Lanes(counts), inverseTotal, total);
        }

        for (; i < longer.Length; i += 8)
        {
            sum += EntropyOf(Lanes(Vector256.LoadUnsafe(ref longerCounts, (nuint)i)), inverseTotal, total);
        }

        return JxlFloat8.Sum(sum) - a.Entropy - b.Entropy;
    }

    // Entropy: the bits of eight symbols' counts under a code of total symbols, none for a symbol that is alone.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 EntropyOf(JxlFloat8 counts, JxlFloat8 inverseTotal, JxlFloat8 total)
    {
        var zero = JxlFloat8.Splat(0);
        return JxlFloat8.IfLess(counts, total, zero - (counts * JxlFastMath.FastLog2f(inverseTotal * counts)), zero);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JxlFloat8 Lanes(Vector256<int> counts) => new(Vector256.ConvertToSingle(counts));
}

// Groups contexts whose symbols are distributed alike, so that they share a code.
internal static class JxlHistogramClustering
{
    // kClustersLimit.
    public const int MaxClusters = 128;

    private const float MinDistanceForDistinct = 48.0f;

    // ClusterHistograms: the clusters' histograms and, for each context, the number of its cluster. Clusters are numbered in
    // the order the contexts first use them. A context without symbols joins the most used one's cluster.
    public static List<JxlHistogram> Cluster(
        JxlHistogramParameters parameters,
        JxlHistogram[] contexts,
        byte[] contextMap,
        CancellationToken cancellationToken
    )
    {
        int limit = Math.Min(Math.Min(MaxClusters, parameters.MaxHistograms), contexts.Length);
        if (parameters.Clustering == JxlClustering.Fastest)
        {
            limit = Math.Min(limit, 4);
        }

        var symbols = new int[contexts.Length];
        List<JxlHistogram> clusters = PickClusters(contexts, limit, symbols, cancellationToken);
        if (parameters.Clustering == JxlClustering.Best)
        {
            clusters = MergeClusters(clusters, symbols, cancellationToken);
        }

        // HistogramReindex.
        var numbers = new int[clusters.Count];
        Array.Fill(numbers, -1);
        var ordered = new List<JxlHistogram>(clusters.Count);
        for (int i = 0; i < symbols.Length; i++)
        {
            ref int number = ref numbers[symbols[i]];
            if (number < 0)
            {
                number = ordered.Count;
                ordered.Add(clusters[symbols[i]]);
            }

            contextMap[i] = (byte)number;
        }

        return ordered;
    }

    // FastClusterHistograms, the first step of a k-means clustering: the most used context, then each time the context
    // farthest from every cluster so far, start clusters; the others join the nearest.
    private static List<JxlHistogram> PickClusters(
        JxlHistogram[] contexts,
        int limit,
        int[] symbols,
        CancellationToken cancellationToken
    )
    {
        var clusters = new List<JxlHistogram>(limit);
        var distances = new float[contexts.Length];
        Array.Fill(distances, float.MaxValue);
        Array.Fill(symbols, limit);
        int farthest = 0;
        for (int i = 0; i < contexts.Length; i++)
        {
            if (contexts[i].Total == 0)
            {
                symbols[i] = 0;
                distances[i] = 0;
                continue;
            }

            contexts[i].UpdateEntropy();
            if (contexts[i].Total > contexts[farthest].Total)
            {
                farthest = i;
            }
        }

        while (clusters.Count < limit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            symbols[farthest] = clusters.Count;
            JxlHistogram cluster = contexts[farthest].Clone();
            clusters.Add(cluster);
            distances[farthest] = 0;
            farthest = 0;
            for (int i = 0; i < contexts.Length; i++)
            {
                if (distances[i] == 0)
                {
                    continue;
                }

                distances[i] = Math.Min(JxlHistogram.Distance(contexts[i], cluster), distances[i]);
                if (distances[i] > distances[farthest])
                {
                    farthest = i;
                }
            }

            if (distances[farthest] < MinDistanceForDistinct)
            {
                break;
            }
        }

        for (int i = 0; i < contexts.Length; i++)
        {
            if (symbols[i] != limit)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            int best = 0;
            float bestDistance = float.MaxValue;
            for (int j = 0; j < clusters.Count; j++)
            {
                float distance = JxlHistogram.Distance(contexts[i], clusters[j]);
                if (distance < bestDistance)
                {
                    best = j;
                    bestDistance = distance;
                }
            }

            clusters[best].Add(contexts[i]);
            clusters[best].UpdateEntropy();
            symbols[i] = best;
        }

        return clusters;
    }

    // Merges the two clusters whose union saves most until no union saves anything.
    private static List<JxlHistogram> MergeClusters(
        List<JxlHistogram> clusters,
        int[] symbols,
        CancellationToken cancellationToken
    )
    {
        foreach (JxlHistogram cluster in clusters)
        {
            cluster.Entropy = JxlAnsEncoder.PopulationCost(cluster.Counts);
        }

        // A cluster's version rises when it changes and is 0 once it is merged into another. A pair waits with the higher
        // version of its two; it is out of date when that is not the higher one any more. Equal costs are taken in the
        // order of the pairs' numbers, so the queue's order is a total one.
        var versions = new int[clusters.Count];
        Array.Fill(versions, 1);
        int nextVersion = 2;
        var numbers = new int[clusters.Count];
        for (int i = 0; i < numbers.Length; i++)
        {
            numbers[i] = i;
        }

        var pairs = new PriorityQueue<(int First, int Second, int Version), (float Cost, int First, int Second, int Version)>();
        for (int i = 0; i < clusters.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int j = i + 1; j < clusters.Count; j++)
            {
                Offer(i, j);
            }
        }

        while (pairs.TryDequeue(out var pair, out _))
        {
            var (first, second, version) = pair;
            if (version != Math.Max(versions[first], versions[second]) || versions[first] == 0 || versions[second] == 0)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            clusters[first].Add(clusters[second]);
            clusters[first].Entropy = JxlAnsEncoder.PopulationCost(clusters[first].Counts);
            for (int i = 0; i < numbers.Length; i++)
            {
                if (numbers[i] == second)
                {
                    numbers[i] = first;
                }
            }

            versions[second] = 0;
            versions[first] = nextVersion++;
            for (int j = 0; j < clusters.Count; j++)
            {
                if (j != first && versions[j] != 0)
                {
                    Offer(Math.Min(first, j), Math.Max(first, j));
                }
            }
        }

        var alive = new List<JxlHistogram>(clusters.Count);
        var newNumbers = new int[clusters.Count];
        for (int i = 0; i < clusters.Count; i++)
        {
            if (versions[i] != 0)
            {
                newNumbers[i] = alive.Count;
                alive.Add(clusters[i]);
            }
        }

        for (int i = 0; i < symbols.Length; i++)
        {
            symbols[i] = newNumbers[numbers[symbols[i]]];
        }

        return alive;

        void Offer(int first, int second)
        {
            var union = new JxlHistogram();
            union.Add(clusters[first]);
            union.Add(clusters[second]);
            float cost = JxlAnsEncoder.PopulationCost(union.Counts) - (clusters[first].Entropy + clusters[second].Entropy);
            if (cost < 0)
            {
                int version = Math.Max(versions[first], versions[second]);
                pairs.Enqueue((first, second, version), (cost, first, second, version));
            }
        }
    }
}
