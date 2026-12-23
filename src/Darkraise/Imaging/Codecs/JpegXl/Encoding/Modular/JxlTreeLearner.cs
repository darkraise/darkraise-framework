// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/encoding/enc_ma.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// FindBestSplit: grows a tree from its root, splitting a node's samples in two wherever the estimated bits saved exceed
// the threshold. A split keeps the samples of each side together, in no particular order, because no decision depends on
// it. The samples' arrays are permuted.
internal sealed class JxlTreeLearner
{
    private const int Ranges = 256;
    private const int Symbols = JxlTreeSamples.Symbols;
    private const int StaticProperties = 2;

    private static readonly int[] RawBits = [.. Enumerable.Range(0, Symbols).Select(JxlTreeSamples.RawBits)];

    private readonly JxlTreeSamples _samples;
    private readonly float _threshold;
    private readonly float _staticPreference;
    private readonly int _predictors;
    private readonly List<JxlTreeNode> _tree = [];

    // The node's tokens per predictor, how many raw bits follow them, and a histogram per range and predictor of the
    // property in hand, which is all zero between two properties.
    private readonly int[] _node;
    private readonly long[] _rawBits;
    private readonly int[] _ranges;
    private readonly int[] _above = new int[Symbols];
    private readonly int[] _below = new int[Symbols];
    private readonly Side[] _left = new Side[Ranges];
    private readonly Side[] _right = new Side[Ranges];
    private readonly int[] _weights = new int[Ranges];
    private readonly uint[] _moved;

    private JxlTreeLearner(JxlTreeSamples samples, float threshold, float staticPreference)
    {
        _samples = samples;
        _threshold = threshold;
        _staticPreference = staticPreference;
        _predictors = samples.Predictors.Length;
        _node = new int[_predictors * Symbols];
        _rawBits = new long[_predictors];
        int ranges = samples.Thresholds.Max(thresholds => Math.Min(thresholds.Length + 1, Ranges));
        _ranges = new int[ranges * _predictors * Symbols];
        _moved = new uint[samples.Count];
    }

    // The tree, children after their parent. A split takes away at least threshold bits; staticPreference is how many times
    // the cost of the best split one over a cheaper property may have to be taken instead.
    public static List<JxlTreeNode> Learn(
        JxlTreeSamples samples,
        float threshold,
        float staticPreference,
        CancellationToken cancellationToken
    )
    {
        var learner = new JxlTreeLearner(samples, threshold, staticPreference);
        learner.Grow(cancellationToken);
        return learner._tree;
    }

    private void Grow(CancellationToken cancellationToken)
    {
        _tree.Add(JxlFixedTrees.Leaf(_samples.Predictors[0]));
        var pending = new Stack<Pending>();
        pending.Push(new Pending(0, 0, _samples.Count, 0));
        while (pending.TryPop(out Pending node))
        {
            if (node.Begin == node.End || !TryFindSplit(node, out Split split, cancellationToken))
            {
                continue;
            }

            int left = _tree.Count;
            _tree[node.Position] = JxlFixedTrees.Split(
                _samples.Properties[split.Property],
                _samples.Thresholds[split.Property][split.Range],
                left,
                left + 1
            );
            _tree.Add(JxlFixedTrees.Leaf(split.Above));
            _tree.Add(JxlFixedTrees.Leaf(split.Below));
            int middle = Partition(node.Begin, node.End, split.Property, split.Range);
            uint used = node.Used;
            if (_samples.Properties[split.Property] >= StaticProperties)
            {
                used |= 1u << split.Property;
            }

            pending.Push(new Pending(left + 1, node.Begin, middle, used));
            pending.Push(new Pending(left, middle, node.End, used));
        }
    }

    private bool TryFindSplit(Pending node, out Split best, CancellationToken cancellationToken)
    {
        best = Split.None;
        JxlPredictor predictor = _tree[node.Position].Predictor;
        int symbols = CountNode(node.Begin, node.End, out int weight);
        int own = Array.IndexOf(_samples.Predictors, predictor);
        float bits = EstimateBits(_node.AsSpan(own * Symbols, symbols), weight) + _rawBits[own];
        if (!(bits > _threshold))
        {
            return false;
        }

        // The best split that starts to use the weighted predictor, which is the slowest to decode, the best that does not,
        // the best over a static property, and the best of those with a side that costs nothing.
        Split weighted = Split.None;
        Split plain = Split.None;
        Split fixedProperty = Split.None;
        Split constant = Split.None;
        for (int p = 0; p < _samples.Properties.Length; p++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (first, last) = Extent(_samples.Buckets[p].AsSpan(node.Begin, node.End - node.Begin));
            if (first == last)
            {
                continue;
            }

            CountRanges(node.Begin, node.End, p, symbols);
            PriceRanges(first, last, symbols, weight, predictor);
            for (int range = first; range < last; range++)
            {
                if (_weights[range] == 0)
                {
                    continue;
                }

                Side left = _left[range];
                Side right = _right[range];
                bool usesWeighted =
                    (_samples.Properties[p] == JxlNeighbours.WeightedProperty && (node.Used & (1u << p)) == 0)
                    || (
                        predictor != JxlPredictor.Weighted
                        && (left.Predictor == JxlPredictor.Weighted || right.Predictor == JxlPredictor.Weighted)
                    );
                bool free = left.Cost == 0 || right.Cost == 0;
                // libjxl compares the property's place in the list, not its number, so without the stream number the
                // property after the channel counts as static too.
                ref Split kind = ref weighted;
                if (p < StaticProperties)
                {
                    kind = ref free ? ref constant : ref fixedProperty;
                }
                else if (!usesWeighted)
                {
                    kind = ref plain;
                }

                float cost = left.Cost + right.Cost;
                if (cost < kind.Cost)
                {
                    kind = new Split(p, range, cost, left.Predictor, right.Predictor);
                }
            }
        }

        best = weighted;
        if (plain.Cost + _threshold < bits && plain.Cost <= _staticPreference * best.Cost)
        {
            best = plain;
        }

        if (fixedProperty.Cost + _threshold < bits && fixedProperty.Cost <= _staticPreference * best.Cost)
        {
            best = fixedProperty;
        }

        if (constant.Cost + _threshold < bits)
        {
            best = constant;
        }

        return best.Cost + _threshold < bits;
    }

    // Fills _node and _rawBits; the number of symbols that may occur, a multiple of a vector.
    private int CountNode(int begin, int end, out int weight)
    {
        Array.Clear(_node);
        ref int counts = ref MemoryMarshal.GetArrayDataReference(_node);
        long total = 0;
        if (_predictors == 1)
        {
            foreach (uint sample in _samples.Tokens.AsSpan(begin, end - begin))
            {
                int count = (int)(sample >> 16);
                total += count;
                Unsafe.Add(ref counts, (int)(byte)sample) += count;
            }
        }
        else
        {
            foreach (uint sample in _samples.Tokens.AsSpan(begin, end - begin))
            {
                int count = (int)(sample >> 16);
                total += count;
                Unsafe.Add(ref counts, (int)(byte)sample) += count;
                Unsafe.Add(ref counts, Symbols + (byte)(sample >> 8)) += count;
            }
        }

        weight = (int)total;
        int symbols = 0;
        for (int p = 0; p < _predictors; p++)
        {
            ReadOnlySpan<int> tokens = _node.AsSpan(p * Symbols, Symbols);
            symbols = Math.Max(symbols, tokens.LastIndexOfAnyExcept(0) + 1);
            long rawBits = 0;
            for (int i = 0; i < Symbols; i++)
            {
                rawBits += (long)tokens[i] * RawBits[i];
            }

            _rawBits[p] = rawBits;
        }

        return (symbols + JxlFloat8.Count - 1) & -JxlFloat8.Count;
    }

    // Adds the node's samples to _ranges: for each range of the property a histogram of symbols entries per predictor. The
    // indexes need no check: a range is below the property's and a token below symbols, which CountNode found.
    private void CountRanges(int begin, int end, int property, int symbols)
    {
        ref int counts = ref MemoryMarshal.GetArrayDataReference(_ranges);
        ReadOnlySpan<uint> tokens = _samples.Tokens.AsSpan(begin, end - begin);
        ReadOnlySpan<byte> ranges = _samples.Buckets[property].AsSpan(begin, end - begin);
        if (_predictors == 1)
        {
            for (int i = 0; i < tokens.Length && i < ranges.Length; i++)
            {
                uint sample = tokens[i];
                Unsafe.Add(ref counts, (ranges[i] * symbols) + (byte)sample) += (int)(sample >> 16);
            }

            return;
        }

        int stride = 2 * symbols;
        for (int i = 0; i < tokens.Length && i < ranges.Length; i++)
        {
            uint sample = tokens[i];
            int count = (int)(sample >> 16);
            ref int range = ref Unsafe.Add(ref counts, ranges[i] * stride);
            Unsafe.Add(ref range, (int)(byte)sample) += count;
            Unsafe.Add(ref range, symbols + (byte)(sample >> 8)) += count;
        }
    }

    // The cost of both sides of a split after each range from first to before last, with the predictor that makes it least,
    // to _left and _right. _ranges is zero again afterwards.
    private void PriceRanges(int first, int last, int symbols, int weight, JxlPredictor predictor)
    {
        int stride = _predictors * symbols;
        for (int range = first; range <= last; range++)
        {
            _weights[range] = Sum(_ranges.AsSpan(range * stride, symbols));
            _left[range] = Side.None;
            _right[range] = Side.None;
        }

        // A low threshold makes the estimate noisy, so changing the predictor costs more then.
        float change = 800.0f / (100.0f + _threshold);
        for (int p = 0; p < _predictors; p++)
        {
            JxlPredictor candidate = _samples.Predictors[p];
            float penalty = candidate != predictor && predictor != JxlPredictor.Weighted ? change : 0;
            if (candidate == JxlPredictor.Weighted)
            {
                penalty = (float)(penalty + 1e-8);
            }

            _node.AsSpan(p * Symbols, symbols).CopyTo(_above);
            Array.Clear(_below, 0, symbols);
            int weightBelow = 0;
            long rawBelow = 0;
            for (int range = first; range < last; range++)
            {
                if (_weights[range] == 0)
                {
                    continue;
                }

                weightBelow += _weights[range];
                Span<int> tokens = _ranges.AsSpan((range * stride) + (p * symbols), symbols);
                rawBelow += Move(tokens, weight - weightBelow, weightBelow, out float above, out float below);
                float right = above + _rawBits[p] - rawBelow;
                float left = below + rawBelow;
                if (right + penalty < _right[range].Total)
                {
                    _right[range] = new Side(right, penalty, candidate);
                }

                if (left + penalty < _left[range].Total)
                {
                    _left[range] = new Side(left, penalty, candidate);
                }
            }

            Array.Clear(_ranges, (last * stride) + (p * symbols), symbols);
        }
    }

    // Moves tokens from _above to _below, leaving them zero, and estimates the bits of both; the raw bits of the tokens.
    private uint Move(Span<int> tokens, int weightAbove, int weightBelow, out float bitsAbove, out float bitsBelow)
    {
        ref int moved = ref MemoryMarshal.GetReference(tokens);
        ref int above = ref MemoryMarshal.GetArrayDataReference(_above);
        ref int below = ref MemoryMarshal.GetArrayDataReference(_below);
        ref int raw = ref MemoryMarshal.GetArrayDataReference(RawBits);
        JxlFloat8 sumAbove = default;
        JxlFloat8 sumBelow = default;
        var rawBits = Vector256<int>.Zero;
        for (nuint i = 0; i < (nuint)tokens.Length; i += (nuint)JxlFloat8.Count)
        {
            Vector256<int> counts = Vector256.LoadUnsafe(ref moved, i);
            Vector256<int>.Zero.StoreUnsafe(ref moved, i);
            Vector256<int> countsAbove = Vector256.LoadUnsafe(ref above, i) - counts;
            Vector256<int> countsBelow = Vector256.LoadUnsafe(ref below, i) + counts;
            countsAbove.StoreUnsafe(ref above, i);
            countsBelow.StoreUnsafe(ref below, i);
            rawBits += counts * Vector256.LoadUnsafe(ref raw, i);
            sumAbove -= Bits(countsAbove, weightAbove);
            sumBelow -= Bits(countsBelow, weightBelow);
        }

        bitsAbove = JxlFloat8.Sum(sumAbove);
        bitsBelow = JxlFloat8.Sum(sumBelow);
        return (uint)Vector256.Sum(rawBits);
    }

    private static float EstimateBits(ReadOnlySpan<int> counts, int weight)
    {
        JxlFloat8 sum = default;
        for (; counts.Length >= JxlFloat8.Count; counts = counts[JxlFloat8.Count..])
        {
            sum -= Bits(Vector256.Create(counts), weight);
        }

        return JxlFloat8.Sum(sum);
    }

    // Counts times the logarithm of their share of weight, which is never taken as less than a code's smallest.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JxlFloat8 Bits(Vector256<int> counts, int weight)
    {
        var values = new JxlFloat8(Vector256.ConvertToSingle(counts));
        JxlFloat8 share = JxlFloat8.Max(values * JxlFloat8.Splat(1.0f / weight), JxlFloat8.Splat(1.0f / 4096));
        Vector256<float> whole = Vector256.Equals(counts, Vector256.Create(weight)).AsSingle();
        return values * new JxlFloat8(Vector256.AndNot(JxlFastMath.FastLog2f(share).Value, whole));
    }

    private static int Sum(ReadOnlySpan<int> values)
    {
        var sum = Vector256<int>.Zero;
        for (; values.Length >= Vector256<int>.Count; values = values[Vector256<int>.Count..])
        {
            sum += Vector256.Create(values);
        }

        return Vector256.Sum(sum);
    }

    private static (int First, int Last) Extent(ReadOnlySpan<byte> values)
    {
        byte first = byte.MaxValue;
        byte last = 0;
        if (values.Length >= Vector128<byte>.Count)
        {
            var low = Vector128.Create(byte.MaxValue);
            var high = Vector128<byte>.Zero;
            for (; values.Length >= Vector128<byte>.Count; values = values[Vector128<byte>.Count..])
            {
                var some = Vector128.Create(values);
                low = Vector128.Min(low, some);
                high = Vector128.Max(high, some);
            }

            for (int i = 0; i < Vector128<byte>.Count; i++)
            {
                first = Math.Min(first, low[i]);
                last = Math.Max(last, high[i]);
            }
        }

        foreach (byte value in values)
        {
            first = Math.Min(first, value);
            last = Math.Max(last, value);
        }

        return (first, last);
    }

    // Puts the samples whose property is in range or below it before the others; where the others start.
    private int Partition(int begin, int end, int property, int range)
    {
        ReadOnlySpan<byte> ranges = _samples.Buckets[property].AsSpan(begin, end - begin);
        Span<byte> moved = MemoryMarshal.AsBytes(_moved.AsSpan());
        int below = Partition(_samples.Tokens.AsSpan(begin, end - begin), ranges, range, _moved);
        for (int p = 0; p < _samples.Buckets.Length; p++)
        {
            if (p != property)
            {
                Partition(_samples.Buckets[p].AsSpan(begin, end - begin), ranges, range, moved);
            }
        }

        // The property that decides goes last: each of its values is read before the place it was in is written.
        Partition(_samples.Buckets[property].AsSpan(begin, end - begin), ranges, range, moved);
        return begin + below;
    }

    // Both destinations are written for every value, so that no branch depends on the data; neither gets ahead of i.
    private static int Partition<T>(Span<T> values, ReadOnlySpan<byte> ranges, int range, Span<T> moved)
        where T : unmanaged
    {
        ref T target = ref MemoryMarshal.GetReference(values);
        ref T other = ref MemoryMarshal.GetReference(moved);
        int below = 0;
        int above = 0;
        for (int i = 0; i < values.Length && i < ranges.Length; i++)
        {
            T value = values[i];
            int isBelow = ranges[i] <= range ? 1 : 0;
            Unsafe.Add(ref target, below) = value;
            Unsafe.Add(ref other, above) = value;
            below += isBelow;
            above += isBelow ^ 1;
        }

        moved[..above].CopyTo(values[below..]);
        return below;
    }

    // A node to split: its place in the tree, its samples and, by their place in the list, the properties above it.
    private readonly record struct Pending(int Position, int Begin, int End, uint Used);

    // One side of a possible split: its bits, what choosing the predictor costs beside them, and the predictor.
    private readonly record struct Side(float Cost, float Penalty, JxlPredictor Predictor)
    {
        public static Side None => new(float.MaxValue, 0, JxlPredictor.Zero);

        public float Total => Cost + Penalty;
    }

    // A split after a range of a property, both by their places in the lists.
    private readonly record struct Split(int Property, int Range, float Cost, JxlPredictor Below, JxlPredictor Above)
    {
        public static Split None => new(0, 0, float.PositiveInfinity, JxlPredictor.Zero, JxlPredictor.Zero);
    }
}
