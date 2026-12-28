namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Chooses which odds a frame changes, by what it has, and writes them as <see cref="Vp9Odds.Read"/> takes them.</summary>
/// <remarks>After vp9_subexp.c and vp9_bitstream.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9OddsWriter
{
    private const int Same = 252;

    // Which change makes one odds of another, by both.
    private static readonly byte[] Steps = MakeSteps();
    private readonly BoolWriter _bits = new();
    private readonly byte[] _wanted = new byte[Vp9Odds.BrightModes];

    /// <summary>Writes the changes, and makes them in the odds of the frame.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="counts">What it has.</param>
    internal ReadOnlySpan<byte> Write(Vp9Frame frame, Vp9Counts counts)
    {
        Vp9Header header = frame.Header;
        Vp9FrameModes modes = frame.Modes;
        byte[] odds = frame.Odds.All;
        int[] others = counts.Others;
        _bits.Begin();
        _bits.Write(false, 128);
        int transform = modes.Transform;
        if (!header.IsLossless)
        {
            _bits.WriteNumber(Math.Min(transform, 3), 2);
            if (transform >= 3)
                _bits.Write(transform == Vp9Header.ChosenTransform, 128);
        }

        if (transform == Vp9Header.ChosenTransform)
        {
            ChangeTree(odds, Vp9Odds.Transforms8, others, Vp9Counts.Transforms8, 2, Either);
            ChangeTree(odds, Vp9Odds.Transforms16, others, Vp9Counts.Transforms16, 2, Vp9Counts.Ladder3);
            ChangeTree(odds, Vp9Odds.Transforms32, others, Vp9Counts.Transforms32, 2, Vp9Counts.Ladder4);
        }

        for (int size = 0; size <= Math.Min(transform, 3); size++)
            ChangeCoefficients(odds, counts.Coefficients, size);
        ChangeTree(odds, Vp9Odds.Empty, others, Vp9Counts.Empty, 3, Either);
        if (!header.IsStill)
            WriteMoving(header, modes, odds, others);
        _bits.Finish();
        return _bits.Written;
    }

    private static ReadOnlySpan<sbyte> Either => [0, -1];

    private void WriteMoving(Vp9Header header, Vp9FrameModes modes, byte[] odds, int[] counts)
    {
        ChangeTree(odds, Vp9Odds.MovedModes, counts, Vp9Counts.MovedModes, 7, Vp9Trees.Moved);
        if (header.Filter == Vp9Header.ChosenFilter)
            ChangeTree(odds, Vp9Odds.Filters, counts, Vp9Counts.Filters, 4, Vp9Trees.Filters);
        ChangeTree(odds, Vp9Odds.Moved, counts, Vp9Counts.Moved, 4, Either);
        if (modes.CanHavePairs)
        {
            _bits.Write(modes.Pairs != Vp9Pairs.None, 128);
            if (modes.Pairs != Vp9Pairs.None)
                _bits.Write(modes.Pairs == Vp9Pairs.Some, 128);
        }

        if (modes.Pairs == Vp9Pairs.Some)
            ChangeTree(odds, Vp9Odds.Pairs, counts, Vp9Counts.Pairs, 5, Either);
        if (modes.Pairs != Vp9Pairs.All)
            ChangeTree(odds, Vp9Odds.References, counts, Vp9Counts.References, 10, Either);
        if (modes.Pairs != Vp9Pairs.None)
            ChangeTree(odds, Vp9Odds.PairReferences, counts, Vp9Counts.PairReferences, 5, Either);
        ChangeTree(odds, Vp9Odds.BrightModes, counts, Vp9Counts.BrightModes, 4, Vp9Trees.Within);
        ChangeTree(odds, Vp9Odds.Cuts, counts, Vp9Counts.Cuts, 16, Vp9Trees.Cuts);
        ReplaceTree(odds, Vp9Odds.Directions, counts, Vp9Counts.Directions, 1, Vp9Trees.Directions);
        for (int i = 0; i < 2; i++)
        {
            int at = Vp9Odds.Down + i * Vp9Odds.Direction,
                from = Vp9Counts.Down + i * Vp9Counts.Direction;
            ReplaceTree(odds, at + Vp9Odds.Sign, counts, from + Vp9Counts.Sign, 1, Either);
            ReplaceTree(odds, at + Vp9Odds.Lengths, counts, from + Vp9Counts.Lengths, 1, Vp9Trees.Lengths);
            ReplaceTree(odds, at + Vp9Odds.Short, counts, from + Vp9Counts.Short, 1, Either);
            ReplaceTree(odds, at + Vp9Odds.Bits, counts, from + Vp9Counts.Bits, 10, Either);
        }

        for (int i = 0; i < 2; i++)
        {
            int at = Vp9Odds.Down + i * Vp9Odds.Direction,
                from = Vp9Counts.Down + i * Vp9Counts.Direction;
            ReplaceTree(odds, at + Vp9Odds.ShortQuarters, counts, from + Vp9Counts.ShortQuarters, 2, Vp9Trees.Quarters);
            ReplaceTree(odds, at + Vp9Odds.Quarters, counts, from + Vp9Counts.Quarters, 1, Vp9Trees.Quarters);
        }

        for (int i = 0; i < 2 && header.HasFinePrecision; i++)
        {
            int at = Vp9Odds.Down + i * Vp9Odds.Direction,
                from = Vp9Counts.Down + i * Vp9Counts.Direction;
            ReplaceTree(odds, at + Vp9Odds.ShortEighth, counts, from + Vp9Counts.ShortEighth, 1, Either);
            ReplaceTree(odds, at + Vp9Odds.Eighth, counts, from + Vp9Counts.Eighth, 1, Either);
        }
    }

    // All changes of a size are left out when they do not pay together.
    private void ChangeCoefficients(byte[] odds, int[] counts, int size)
    {
        const int Contexts = 2 * 2 * 6 * 6;
        int first = size * Contexts;
        long saved = 0;
        for (int context = first; context < first + Contexts; context++)
        {
            if (context % 36 is >= 3 and < 6)
                continue;
            ReadOnlySpan<int> own = counts.AsSpan(context * Vp9Counts.PerContext, Vp9Counts.PerContext);
            int at = 3 * context;
            saved += Find(odds[at], own[3], own[4] - own[3], out _wanted[at]);
            saved += Find(odds[at + 1], own[0], own[1] + own[2], out _wanted[at + 1]);
            saved += Find(odds[at + 2], own[1], own[2], out _wanted[at + 2]);
        }

        // What it costs to say that the others stay is in it.
        _bits.Write(saved > 0, 128);
        if (saved <= 0)
            return;
        for (int context = first; context < first + Contexts; context++)
        {
            if (context % 36 is >= 3 and < 6)
                continue;
            for (int i = 3 * context; i < 3 * context + 3; i++)
                Change(ref odds[i], _wanted[i]);
        }
    }

    private void ChangeTree(byte[] odds, int at, int[] counts, int from, int count, ReadOnlySpan<sbyte> tree)
    {
        Span<int> both = stackalloc int[tree.Length];
        int decisions = tree.Length / 2;
        for (int i = 0; i < count; i++)
        {
            Count(counts.AsSpan(from + i * (decisions + 1), decisions + 1), tree, both, 0);
            for (int k = 0; k < decisions; k++)
            {
                ref byte own = ref odds[at + i * decisions + k];
                Find(own, both[2 * k], both[2 * k + 1], out byte wanted);
                Change(ref own, wanted);
            }
        }
    }

    // Counts how often each decision was made each way.
    private static int Count(ReadOnlySpan<int> counts, ReadOnlySpan<sbyte> tree, Span<int> both, int at)
    {
        for (int i = at; i < at + 2; i++)
            both[i] = tree[i] > 0 ? Count(counts, tree, both, tree[i]) : counts[-tree[i]];
        return both[at] + both[at + 1];
    }

    private void Change(ref byte odds, byte wanted)
    {
        bool changes = odds != wanted;
        _bits.Write(changes, Same);
        if (!changes)
            return;
        int step = Steps[odds << 8 | wanted];
        switch (step)
        {
            case < 16:
                _bits.WriteNumber(step, 5);
                break;
            case < 32:
                _bits.WriteNumber(2 << 4 | step - 16, 6);
                break;
            case < 64:
                _bits.WriteNumber(6 << 5 | step - 32, 8);
                break;
            case < 64 + 65:
                _bits.WriteNumber(7 << 7 | step - 64, 10);
                break;
            default:
                _bits.WriteNumber(7 << 8 | step - 64 + 65, 11);
                break;
        }

        odds = wanted;
    }

    private static int LengthOf(int step) =>
        step switch
        {
            < 16 => 5,
            < 32 => 6,
            < 64 => 8,
            < 64 + 65 => 10,
            _ => 11,
        };

    // Finds the odds with which the bits and the change cost the least, and what that saves.
    private static long Find(byte odds, int zeros, int ones, out byte wanted)
    {
        wanted = odds;
        long stays = CostOf(zeros, ones, odds) + Vp9Costs.Of(Same),
            least = stays;
        if (zeros + ones == 0)
            return 0;
        int best = (int)Math.Clamp((256L * zeros + (zeros + ones >> 1)) / (zeros + ones), 1, 255),
            step = Math.Sign(odds - best);
        for (int i = best; i != odds; i += step)
        {
            long cost = CostOf(zeros, ones, i) + Vp9Costs.Of(256 - Same) + LengthOf(Steps[odds << 8 | i]) * Vp9Costs.Bit;
            if (cost < least)
                (least, wanted) = (cost, (byte)i);
        }

        return stays - least;
    }

    private static long CostOf(int zeros, int ones, int odds) =>
        (long)zeros * Vp9Costs.Of(odds) + (long)ones * Vp9Costs.Of(256 - odds);

    private void ReplaceTree(byte[] odds, int at, int[] counts, int from, int count, ReadOnlySpan<sbyte> tree)
    {
        Span<int> both = stackalloc int[tree.Length];
        int decisions = tree.Length / 2;
        for (int i = 0; i < count; i++)
        {
            Count(counts.AsSpan(from + i * (decisions + 1), decisions + 1), tree, both, 0);
            for (int k = 0; k < decisions; k++)
                Replace(ref odds[at + i * decisions + k], both[2 * k], both[2 * k + 1]);
        }
    }

    private void Replace(ref byte odds, int zeros, int ones)
    {
        int wanted =
            zeros + ones == 0 ? odds : (int)Math.Clamp((256L * zeros + (zeros + ones >> 1)) / (zeros + ones), 1, 255) | 1;
        bool changes =
            CostOf(zeros, ones, wanted) + Vp9Costs.Of(256 - Same) + 7 * Vp9Costs.Bit
            < CostOf(zeros, ones, odds) + Vp9Costs.Of(Same);
        _bits.Write(changes, Same);
        if (!changes)
            return;
        _bits.WriteNumber(wanted >> 1, 7);
        odds = (byte)wanted;
    }

    private static byte[] MakeSteps()
    {
        var steps = new byte[1 << 16];
        for (int odds = 1; odds < 256; odds++)
        {
            for (int step = Vp9Odds.Changes.Length - 1; step >= 0; step--)
                steps[odds << 8 | Vp9Odds.Changed(odds, Vp9Odds.Changes[step])] = (byte)step;
        }

        return steps;
    }
}
