namespace Darkraise.Video.Vp9;

/// <summary>Counts what the blocks of a frame say, from which the odds of later ones are learned.</summary>
/// <remarks>After vp9_entropy.c, vp9_entropymode.c, vp9_entropymv.c and prob.h of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9Counts
{
    /// <summary>Where the numbers of each kind begin, in the order of <see cref="Vp9Odds"/>.</summary>
    internal const int BrightModes = 0,
        ColourModes = BrightModes + 4 * 10,
        Cuts = ColourModes + 10 * 10,
        MovedModes = Cuts + 16 * 4,
        Filters = MovedModes + 7 * 4,
        Moved = Filters + 4 * 3,
        Pairs = Moved + 4 * 2,
        PairReferences = Pairs + 5 * 2,
        References = PairReferences + 5 * 2,
        Transforms32 = References + 5 * 2 * 2,
        Transforms16 = Transforms32 + 2 * 4,
        Transforms8 = Transforms16 + 2 * 3,
        Empty = Transforms8 + 2 * 2,
        Directions = Empty + 3 * 2,
        Down = Directions + 4,
        Across = Down + Direction,
        Length = Across + Direction;

    /// <summary>Where the numbers of each kind begin in those of one direction of vectors.</summary>
    internal const int Sign = 0,
        Lengths = 2,
        Short = 13,
        Bits = 15,
        ShortQuarters = 35,
        Quarters = 43,
        ShortEighth = 47,
        Eighth = 49,
        Direction = 51;

    /// <summary>For each context of the coefficients: how many were 0, 1 or more, how often they ended, and how often they could.</summary>
    internal const int PerContext = 5;

    private static ReadOnlySpan<sbyte> Ladder4 => [0, 2, -1, 4, -2, -3];

    private static ReadOnlySpan<sbyte> Ladder3 => [0, 2, -1, -2];

    private static ReadOnlySpan<sbyte> Either => [0, -1];

    internal int[] Coefficients { get; } = new int[4 * 2 * 2 * 6 * 6 * PerContext];

    internal int[] Others { get; } = new int[Length];

    internal void Clear()
    {
        Array.Clear(Coefficients);
        Array.Clear(Others);
    }

    internal void Add(Vp9Counts other)
    {
        for (int i = 0; i < Coefficients.Length; i++)
            Coefficients[i] += other.Coefficients[i];
        for (int i = 0; i < Others.Length; i++)
            Others[i] += other.Others[i];
    }

    /// <summary>Counts a vector that is not 0.</summary>
    internal void Count(int down, int across)
    {
        Others[Directions + (down != 0 ? 2 : 0) + (across != 0 ? 1 : 0)]++;
        if (down != 0)
            CountOne(Others.AsSpan(Down, Direction), down);
        if (across != 0)
            CountOne(Others.AsSpan(Across, Direction), across);
    }

    /// <summary>Changes the odds to what was counted, the more the more there was.</summary>
    /// <param name="odds">Those of the frame, which are replaced.</param>
    /// <param name="before">Those it began with.</param>
    /// <param name="header">What the frame is.</param>
    /// <param name="modes">What holds for its blocks.</param>
    internal void Learn(Vp9Odds odds, Vp9Odds before, Vp9Header header, Vp9FrameModes modes)
    {
        byte[] now = odds.All,
            old = before.All;
        int most = !header.IsStill && header.WasKey ? 128 : 112;
        for (int context = 0; context < 4 * 2 * 2 * 6 * 6; context++)
        {
            // The first band has three contexts only.
            if (context % 36 is >= 3 and < 6)
                continue;
            ReadOnlySpan<int> counts = Coefficients.AsSpan(context * PerContext, PerContext);
            int at = context * 3;
            now[at] = Learned(old[at], counts[3], counts[4] - counts[3], most);
            now[at + 1] = Learned(old[at + 1], counts[0], counts[1] + counts[2], most);
            now[at + 2] = Learned(old[at + 2], counts[1], counts[2], most);
        }

        if (header.IsStill)
            return;
        Learn(now, old, Vp9Odds.Moved, Moved, 4, Either);
        Learn(now, old, Vp9Odds.Pairs, Pairs, 5, Either);
        Learn(now, old, Vp9Odds.PairReferences, PairReferences, 5, Either);
        Learn(now, old, Vp9Odds.References, References, 10, Either);
        Learn(now, old, Vp9Odds.MovedModes, MovedModes, 7, Vp9Trees.Moved);
        Learn(now, old, Vp9Odds.BrightModes, BrightModes, 4, Vp9Trees.Within);
        Learn(now, old, Vp9Odds.ColourModes, ColourModes, 10, Vp9Trees.Within);
        Learn(now, old, Vp9Odds.Cuts, Cuts, 16, Vp9Trees.Cuts);
        if (header.Filter == Vp9Header.ChosenFilter)
            Learn(now, old, Vp9Odds.Filters, Filters, 4, Vp9Trees.Filters);
        if (modes.Transform == Vp9Header.ChosenTransform)
        {
            Learn(now, old, Vp9Odds.Transforms8, Transforms8, 2, Either);
            Learn(now, old, Vp9Odds.Transforms16, Transforms16, 2, Ladder3);
            Learn(now, old, Vp9Odds.Transforms32, Transforms32, 2, Ladder4);
        }

        Learn(now, old, Vp9Odds.Empty, Empty, 3, Either);
        Learn(now, old, Vp9Odds.Directions, Directions, 1, Vp9Trees.Directions);
        for (int i = 0; i < 2; i++)
        {
            int at = Vp9Odds.Down + i * Vp9Odds.Direction,
                from = Down + i * Direction;
            Learn(now, old, at + Vp9Odds.Sign, from + Sign, 1, Either);
            Learn(now, old, at + Vp9Odds.Lengths, from + Lengths, 1, Vp9Trees.Lengths);
            Learn(now, old, at + Vp9Odds.Short, from + Short, 1, Either);
            Learn(now, old, at + Vp9Odds.Bits, from + Bits, 10, Either);
            Learn(now, old, at + Vp9Odds.ShortQuarters, from + ShortQuarters, 2, Vp9Trees.Quarters);
            Learn(now, old, at + Vp9Odds.Quarters, from + Quarters, 1, Vp9Trees.Quarters);
            if (!header.HasFinePrecision)
                continue;
            Learn(now, old, at + Vp9Odds.ShortEighth, from + ShortEighth, 1, Either);
            Learn(now, old, at + Vp9Odds.Eighth, from + Eighth, 1, Either);
        }
    }

    private static void CountOne(Span<int> counts, int value)
    {
        counts[Sign + (value < 0 ? 1 : 0)]++;
        int size = Math.Abs(value) - 1,
            length = size >= 8192 ? 10 : Math.Max(0, System.Numerics.BitOperations.Log2((uint)size | 1) - 3);
        int rest = length == 0 ? size : size - (2 << length + 2);
        int whole = rest >> 3,
            quarter = rest >> 1 & 3,
            eighth = rest & 1;
        counts[Lengths + length]++;
        if (length == 0)
        {
            counts[Short + whole]++;
            counts[ShortQuarters + 4 * whole + quarter]++;
            counts[ShortEighth + eighth]++;
            return;
        }

        for (int i = 0; i < length; i++)
            counts[Bits + 2 * i + (whole >> i & 1)]++;
        counts[Quarters + quarter]++;
        counts[Eighth + eighth]++;
    }

    private static byte Learned(int before, int zeros, int ones, int most)
    {
        if (zeros + ones == 0)
            return (byte)before;
        int weight = most * Math.Min(zeros + ones, 24) / 24;
        return Mixed(before, zeros, ones, weight);
    }

    private static byte Mixed(int before, int zeros, int ones, int weight)
    {
        int all = zeros + ones;
        var share = (int)Math.Clamp(((long)zeros * 256 + (all >> 1)) / all, 1, 255);
        return (byte)(before * (256 - weight) + share * weight + 128 >> 8);
    }

    private void Learn(byte[] now, byte[] old, int at, int from, int count, ReadOnlySpan<sbyte> tree)
    {
        int odds = tree.Length / 2;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<int> counts = Others.AsSpan(from + i * (odds + 1), odds + 1);
            Learn(now.AsSpan(at + i * odds, odds), old.AsSpan(at + i * odds, odds), counts, tree, 0);
        }
    }

    // Gives how many went through a decision.
    private static int Learn(Span<byte> now, ReadOnlySpan<byte> old, ReadOnlySpan<int> counts, ReadOnlySpan<sbyte> tree, int at)
    {
        int zeros = tree[at] > 0 ? Learn(now, old, counts, tree, tree[at]) : counts[-tree[at]],
            ones = tree[at + 1] > 0 ? Learn(now, old, counts, tree, tree[at + 1]) : counts[-tree[at + 1]];
        int all = zeros + ones;
        now[at >> 1] = all == 0 ? old[at >> 1] : Mixed(old[at >> 1], zeros, ones, 128 * Math.Min(all, 20) / 20);
        return all;
    }
}
