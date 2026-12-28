using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Turns the values of a transform into steps, and tells what they cost.</summary>
internal sealed class Vp9Quantiser
{
    // For each order at which place in it every value comes.
    private static readonly int[][] Ranks = MakeRanks();
    private static readonly short[] SmallBands = MakeBands(0);
    private static readonly short[] Bands = MakeBands(1);
    private static readonly byte[] Classes = [0, 1, 2, 3, 3, 4, 4, 4, 4, 4, 4, 5];
    private readonly byte[] _classes = new byte[32 * 32 + 1];

    /// <summary>Divides the values by their steps.</summary>
    /// <param name="values">The values, of which there are 16 or more.</param>
    /// <param name="levels">Where the steps go.</param>
    /// <param name="mean">The step of the first value.</param>
    /// <param name="other">That of the others.</param>
    /// <param name="round">What is added before the fraction is left out.</param>
    /// <param name="order">The number of the order they are written in.</param>
    /// <param name="energy">The sum of the squares of the values.</param>
    /// <param name="error">The sum of the squares of what is lost.</param>
    /// <returns>Behind which value of the order there are only zeros.</returns>
    internal static int Divide(
        ReadOnlySpan<float> values,
        Span<int> levels,
        float mean,
        float other,
        float round,
        int order,
        out float energy,
        out float error
    )
    {
        ReadOnlySpan<int> ranks = Ranks[order];
        levels = levels[..values.Length];
        ranks = ranks[..values.Length];
        ref float from = ref MemoryMarshal.GetReference(values);
        ref int to = ref MemoryMarshal.GetReference(levels),
            rank = ref MemoryMarshal.GetReference(ranks);
        Vector256<float> steps = Vector256.Create(other).WithElement(0, mean),
            parts = Vector256.Create(1 / other).WithElement(0, 1 / mean),
            most = Vector256.Create(MathF.Floor(short.MaxValue / other)).WithElement(0, MathF.Floor(short.MaxValue / mean)),
            rounds = Vector256.Create(round),
            sum = default,
            lost = default;
        Vector256<int> last = default;
        for (nuint i = 0; i < (nuint)values.Length; i += 8)
        {
            Vector256<float> value = Vector256.LoadUnsafe(ref from, i),
                size = Vector256.Abs(value);
            Vector256<int> level = Vector256.ConvertToInt32(Vector256.Min(size * parts + rounds, most));
            Vector256<float> apart = size - Vector256.ConvertToSingle(level) * steps;
            sum += value * value;
            lost += apart * apart;
            last = Vector256.Max(
                last,
                Vector256.AndNot(Vector256.LoadUnsafe(ref rank, i), Vector256.Equals(level, Vector256<int>.Zero))
            );
            Vector256<int> sign = Vector256.ShiftRightArithmetic(value.AsInt32(), 31);
            ((level ^ sign) - sign).StoreUnsafe(ref to, i);
            if (i == 0)
            {
                steps = Vector256.Create(other);
                parts = Vector256.Create(1 / other);
                most = Vector256.Create(MathF.Floor(short.MaxValue / other));
            }
        }

        (energy, error) = (Vector256.Sum(sum), Vector256.Sum(lost));
        int count = 0;
        for (int i = 0; i < 8; i++)
            count = Math.Max(count, last[i]);
        return count;
    }

    /// <summary>Tells what values cost, in 1/512 of a bit.</summary>
    /// <param name="levels">The values, in steps.</param>
    /// <param name="count">Behind which there are only zeros.</param>
    /// <param name="costs">What each costs in every context.</param>
    /// <param name="size">The size of the transform.</param>
    /// <param name="order">The number of the order.</param>
    /// <param name="context">The context of the first.</param>
    internal int CostOf(ReadOnlySpan<int> levels, int count, ReadOnlySpan<int> costs, int size, int order, int context)
    {
        Vp9Order own = Vp9Scans.Of(order >> 2, order & 3);
        ReadOnlySpan<short> places = own.Places,
            neighbours = own.Neighbours;
        ReadOnlySpan<short> bands = size == 0 ? SmallBands : Bands;
        Span<byte> classes = _classes;
        int cost = 0;
        bool canEnd = true;
        for (int at = 0; at < count; at++)
        {
            ReadOnlySpan<int> here = costs.Slice(bands[at] + Vp9Costs.PerContext * context, Vp9Costs.PerContext);
            int place = places[at],
                level = Math.Abs(levels[place]);
            if (canEnd)
                cost += here[Vp9Costs.More];
            cost += Vp9Costs.OfValue(here, level);
            canEnd = level != 0;
            classes[place] = Classes[Math.Min(level, 11)];
            context = 1 + classes[neighbours[2 * at + 2]] + classes[neighbours[2 * at + 3]] >> 1;
        }

        if (count < 16 << 2 * size)
            cost += costs[bands[count] + Vp9Costs.PerContext * context + Vp9Costs.End];
        return cost;
    }

    /// <summary>Makes values smaller, and leaves out those at the end, where that saves more than is lost.</summary>
    /// <param name="values">The values.</param>
    /// <param name="levels">The same in steps, which are changed.</param>
    /// <param name="count">Behind which there are only zeros.</param>
    /// <param name="mean">The step of the first value.</param>
    /// <param name="other">That of the others.</param>
    /// <param name="price">How much may be lost for 1/512 of a bit, in squares of the values.</param>
    /// <param name="costs">What each costs in every context.</param>
    /// <param name="size">The size of the transform.</param>
    /// <param name="order">The number of the order.</param>
    /// <param name="context">The context of the first.</param>
    /// <param name="cost">What the values cost then.</param>
    /// <param name="error">The sum of the squares of what is lost; before, that of all values.</param>
    /// <returns>Behind which value there are only zeros then.</returns>
    internal int Improve(
        ReadOnlySpan<float> values,
        Span<int> levels,
        int count,
        float mean,
        float other,
        float price,
        ReadOnlySpan<int> costs,
        int size,
        int order,
        int context,
        out int cost,
        ref float error
    )
    {
        Vp9Order own = Vp9Scans.Of(order >> 2, order & 3);
        ReadOnlySpan<short> places = own.Places,
            neighbours = own.Neighbours;
        ReadOnlySpan<short> bands = size == 0 ? SmallBands : Bands;
        Span<byte> classes = _classes;
        int most = 16 << 2 * size,
            rate = 0,
            bestCount = 0,
            bestCost = costs[bands[0] + Vp9Costs.PerContext * context + Vp9Costs.End];
        float lost = error,
            bestLost = lost,
            best = lost + price * bestCost;
        bool canEnd = true;
        for (int at = 0; at < count; at++)
        {
            ReadOnlySpan<int> here = costs.Slice(bands[at] + Vp9Costs.PerContext * context, Vp9Costs.PerContext);
            int place = places[at],
                level = Math.Abs(levels[place]);
            if (canEnd)
                rate += here[Vp9Costs.More];
            if (level == 0)
            {
                rate += here[0];
                classes[place] = 0;
                canEnd = false;
                context = Next(classes, neighbours, at);
                continue;
            }

            float value = Math.Abs(values[place]),
                step = at == 0 ? mean : other,
                kept = value - level * step,
                less = kept + step;
            int costKept = Vp9Costs.OfValue(here, level),
                costLess = Vp9Costs.OfValue(here, level - 1);
            // How the next value fares behind each of the two.
            if (at + 1 < count)
            {
                int next = Math.Abs(levels[places[at + 1]]);
                classes[place] = Classes[Math.Min(level, 11)];
                ReadOnlySpan<int> behind = costs.Slice(
                    bands[at + 1] + Vp9Costs.PerContext * Next(classes, neighbours, at),
                    Vp9Costs.PerContext
                );
                costKept += Vp9Costs.OfValue(behind, next) + behind[Vp9Costs.More];
                classes[place] = Classes[Math.Min(level - 1, 11)];
                behind = costs.Slice(bands[at + 1] + Vp9Costs.PerContext * Next(classes, neighbours, at), Vp9Costs.PerContext);
                costLess += Vp9Costs.OfValue(behind, next) + (level > 1 ? behind[Vp9Costs.More] : 0);
            }

            if (less * less + price * costLess < kept * kept + price * costKept)
            {
                level--;
                kept = less;
                levels[place] = levels[place] < 0 ? -level : level;
            }

            rate += Vp9Costs.OfValue(here, level);
            lost += kept * kept - value * value;
            classes[place] = Classes[Math.Min(level, 11)];
            canEnd = level != 0;
            context = Next(classes, neighbours, at);
            if (!canEnd)
                continue;
            int whole = rate + (at + 1 < most ? costs[bands[at + 1] + Vp9Costs.PerContext * context + Vp9Costs.End] : 0);
            float all = lost + price * whole;
            if (all < best)
                (best, bestCount, bestCost, bestLost) = (all, at + 1, whole, lost);
        }

        for (int at = bestCount; at < count; at++)
            levels[places[at]] = 0;
        (cost, error) = (bestCost, Math.Max(bestLost, 0));
        return bestCount;

        static int Next(ReadOnlySpan<byte> classes, ReadOnlySpan<short> neighbours, int at) =>
            1 + classes[neighbours[2 * at + 2]] + classes[neighbours[2 * at + 3]] >> 1;
    }

    private static int[][] MakeRanks()
    {
        var ranks = new int[16][];
        for (int i = 0; i < ranks.Length; i++)
        {
            if (i > 12)
            {
                ranks[i] = ranks[12];
                continue;
            }

            ranks[i] = new int[16 << 2 * (i >> 2)];
            short[] places = Vp9Scans.Of(i >> 2, i & 3).Places;
            for (int at = 0; at < ranks[i].Length; at++)
                ranks[i][places[at]] = at + 1;
        }

        return ranks;
    }

    // For each value of an order where the costs of its band begin.
    private static short[] MakeBands(int size)
    {
        var bands = new short[(16 << 2 * (size == 0 ? 0 : 3)) + 1];
        for (int at = 0; at < bands.Length; at++)
            bands[at] = (short)(Vp9Tile.BandOf(Math.Min(at, bands.Length - 2), size) * 6 * Vp9Costs.PerContext);
        return bands;
    }
}
