namespace Darkraise.Video.Vp9.Encoding;

/// <summary>What everything costs that a block can say, with the odds a frame begins with, in 1/512 of a bit.</summary>
internal sealed class Vp9Costs
{
    /// <summary>What a bit costs that is as likely 0 as 1.</summary>
    internal const int Bit = 512;

    /// <summary>
    /// How many costs there are for each context of the values: those of the kinds of values, and from <see cref="End"/> on what it
    /// costs that no value follows, and that one does.
    /// </summary>
    internal const int PerContext = 16,
        End = 12,
        More = 13;

    /// <summary>The largest difference of two vectors.</summary>
    internal const int MostLength = 1 << 14;

    private const int Kinds = 11,
        FirstLarge = 67;

    private static readonly int[] Bits = MakeBits();
    private static readonly byte[] KindOfValue = MakeKinds();
    private static readonly int[] Rests = MakeRests();
    private static readonly int[] KeyBright = MakeTrees(Vp9Trees.Within, Vp9Tables.KeyBrightModes);
    private static readonly int[] KeyColour = MakeTrees(Vp9Trees.Within, Vp9Tables.KeyColourModes);
    private static readonly int[] KeyCuts = MakeTrees(Vp9Trees.Cuts, Vp9Tables.KeyPartitions);
    private readonly int[] _values = new int[4 * 2 * 2 * 6 * 6 * PerContext];
    private readonly int[] _lengths = new int[4 * (2 * MostLength + 1)];
    private readonly int[] _directions = new int[4];
    private readonly int[] _bright = new int[4 * 10];
    private readonly int[] _colour = new int[10 * 10];
    private readonly int[] _cuts = new int[16 * 4];
    private readonly int[] _moved = new int[7 * 4];
    private readonly int[] _filters = new int[4 * 3];
    private readonly int[] _transforms = new int[3 * 2 * 4];
    private byte[] _odds = [];
    private bool _isStill;

    /// <summary>What a bit costs that is as likely as this, of 256.</summary>
    internal static int Of(int odds) => Bits[odds];

    /// <summary>Works out the costs of a frame, whose odds stay as they are meanwhile.</summary>
    internal void Prepare(Vp9Frame frame)
    {
        _odds = frame.Odds.All;
        _isStill = frame.Header.IsStill;
        for (int context = 0; context < _values.Length / PerContext; context++)
        {
            // The first band has three contexts only.
            if (context % 36 is < 3 or > 5)
                PrepareValues(_odds.AsSpan(3 * context, 3), _values.AsSpan(PerContext * context, PerContext));
        }

        for (int most = 1; most < 4; most++)
            PrepareTransforms(most);
        Fill(_colour, Vp9Trees.Within, _odds.AsSpan(Vp9Odds.ColourModes));
        if (_isStill)
            return;
        Fill(_bright, Vp9Trees.Within, _odds.AsSpan(Vp9Odds.BrightModes));
        Fill(_cuts, Vp9Trees.Cuts, _odds.AsSpan(Vp9Odds.Cuts));
        Fill(_moved, Vp9Trees.Moved, _odds.AsSpan(Vp9Odds.MovedModes));
        Fill(_filters, Vp9Trees.Filters, _odds.AsSpan(Vp9Odds.Filters));
        Fill(_directions, Vp9Trees.Directions, _odds.AsSpan(Vp9Odds.Directions));
        for (int i = 0; i < 4; i++)
        {
            int direction = i & 1;
            PrepareLengths(
                _odds.AsSpan(Vp9Odds.Down + direction * Vp9Odds.Direction, Vp9Odds.Direction),
                _lengths.AsSpan(i * (2 * MostLength + 1), 2 * MostLength + 1),
                i >= 2
            );
        }
    }

    /// <summary>The costs of the values of a transform, for each band and context.</summary>
    internal ReadOnlySpan<int> ValuesOf(int size, bool isColour, bool isWithin) =>
        _values.AsSpan(((size * 2 + (isColour ? 1 : 0)) * 2 + (isWithin ? 0 : 1)) * 36 * PerContext, 36 * PerContext);

    /// <summary>What a value costs in a context, whose costs these are, and its sign.</summary>
    internal static int OfValue(ReadOnlySpan<int> context, int size) =>
        size < FirstLarge ? context[KindOfValue[size]] + Rests[size] : context[Kinds - 1] + OfLarge(size);

    internal int OfChoice(int odds, bool value) => Bits[value ? 256 - _odds[odds] : _odds[odds]];

    internal int OfCut(int context, int cut) => (_isStill ? KeyCuts : _cuts)[4 * context + cut];

    /// <summary>What a way to make a block costs in a frame without others.</summary>
    internal static int OfKeyMode(int above, int left, int mode) => KeyBright[(above * 10 + left) * 10 + mode];

    /// <summary>What it costs in any other.</summary>
    internal int OfMode(int size, int mode) => _bright[10 * Math.Min(size / 3, 3) + mode];

    internal int OfColourMode(int brightMode, int mode) => (_isStill ? KeyColour : _colour)[10 * brightMode + mode];

    internal int OfMoved(int context, int mode) => _moved[4 * context + mode - Vp9Mode.Nearest];

    internal int OfFilter(int context, int filter) => _filters[3 * context + filter];

    internal int OfTransform(int most, int context, int transform) => _transforms[8 * (most - 1) + 4 * context + transform];

    /// <summary>What it costs to say how a vector differs.</summary>
    internal int OfVector(int down, int across, bool isFine)
    {
        int at = isFine ? 2 * (2 * MostLength + 1) : 0;
        int cost = _directions[(down != 0 ? 2 : 0) | (across != 0 ? 1 : 0)];
        return cost + _lengths[at + MostLength + down] + _lengths[at + 2 * MostLength + 1 + MostLength + across];
    }

    private static void PrepareValues(ReadOnlySpan<byte> odds, Span<int> costs)
    {
        ReadOnlySpan<byte> tails = Vp9Tables.Tails.Slice((odds[2] - 1) * 8, 8);
        (costs[More], costs[End]) = (Of(256 - odds[0]), Of(odds[0]));
        costs[0] = Of(odds[1]);
        int some = Of(256 - odds[1]) + Bit,
            large = some + Of(256 - odds[2]),
            four = large + Of(tails[0]),
            more = large + Of(256 - tails[0]),
            ten = more + Of(tails[3]);
        costs[1] = some + Of(odds[2]);
        costs[2] = four + Of(tails[1]);
        costs[3] = four + Of(256 - tails[1]) + Of(tails[2]);
        costs[4] = four + Of(256 - tails[1]) + Of(256 - tails[2]);
        costs[5] = ten + Of(tails[4]);
        costs[6] = ten + Of(256 - tails[4]);
        more += Of(256 - tails[3]);
        costs[7] = more + Of(tails[5]) + Of(tails[6]);
        costs[8] = more + Of(tails[5]) + Of(256 - tails[6]);
        costs[9] = more + Of(256 - tails[5]) + Of(tails[7]);
        costs[10] = more + Of(256 - tails[5]) + Of(256 - tails[7]);
    }

    private void PrepareTransforms(int most)
    {
        int odds = most switch
        {
            1 => Vp9Odds.Transforms8,
            2 => Vp9Odds.Transforms16,
            _ => Vp9Odds.Transforms32,
        };
        for (int context = 0; context < 2; context++)
        {
            int cost = 0;
            for (int transform = 0; transform <= most; transform++)
            {
                byte odd = transform < most ? _odds[odds + context * most + transform] : (byte)0;
                _transforms[8 * (most - 1) + 4 * context + transform] = cost + (transform < most ? Of(odd) : 0);
                cost += Of(256 - odd);
            }
        }
    }

    // Everything but the last three bits is the same for eight differences that follow each other.
    private static void PrepareLengths(ReadOnlySpan<byte> odds, Span<int> costs, bool isFine)
    {
        Span<int> lengths = stackalloc int[11];
        Fill(lengths, Vp9Trees.Lengths, odds.Slice(Vp9Odds.Lengths, 10));
        Span<int> quarters = stackalloc int[4];
        for (int from = 0; from < MostLength; from += 8)
        {
            int length = Vp9Trees.LengthOf(from),
                whole = (length == 0 ? from : from - (2 << length + 2)) >> 3,
                cost = lengths[length];
            if (length == 0)
            {
                cost += Of(whole != 0 ? 256 - odds[Vp9Odds.Short] : odds[Vp9Odds.Short]);
            }
            else
            {
                for (int i = 0; i < length; i++)
                    cost += Of((whole >> i & 1) != 0 ? 256 - odds[Vp9Odds.Bits + i] : odds[Vp9Odds.Bits + i]);
            }

            if (from <= 16)
            {
                int at = length == 0 ? Vp9Odds.ShortQuarters + 3 * whole : Vp9Odds.Quarters;
                Fill(quarters, Vp9Trees.Quarters, odds.Slice(at, 3));
            }

            int eighth = odds[length == 0 ? Vp9Odds.ShortEighth : Vp9Odds.Eighth];
            for (int i = 0; i < 8; i++)
            {
                int own = cost + quarters[i >> 1];
                if (isFine)
                    own += Of((i & 1) != 0 ? 256 - eighth : eighth);
                costs[MostLength + 1 + from + i] = own + Of(odds[Vp9Odds.Sign]);
                costs[MostLength - 1 - from - i] = own + Of(256 - odds[Vp9Odds.Sign]);
            }
        }

        costs[MostLength] = 0;
    }

    private static void Fill(Span<int> costs, ReadOnlySpan<sbyte> tree, ReadOnlySpan<byte> odds)
    {
        int decisions = tree.Length / 2;
        for (int i = 0; i < costs.Length; i++)
        {
            (int own, int value) = Math.DivRem(i, decisions + 1);
            var cost = new Vp9Costing();
            Vp9Parts.WriteTree(ref cost, tree, odds.Slice(own * decisions, decisions), value);
            costs[i] = cost.Cost;
        }
    }

    private static int[] MakeTrees(ReadOnlySpan<sbyte> tree, ReadOnlySpan<byte> odds)
    {
        int decisions = tree.Length / 2;
        var costs = new int[odds.Length / decisions * (decisions + 1)];
        Fill(costs, tree, odds);
        return costs;
    }

    private static int[] MakeBits()
    {
        var bits = new int[257];
        for (int i = 1; i < bits.Length; i++)
            bits[i] = (int)Math.Round(-Math.Log2(i / 256.0) * Bit);
        bits[0] = bits[1];
        return bits;
    }

    private static byte[] MakeKinds()
    {
        var kinds = new byte[FirstLarge];
        for (int i = 0; i < kinds.Length; i++)
        {
            kinds[i] = (byte)(
                i switch
                {
                    < 5 => i,
                    < 7 => 5,
                    < 11 => 6,
                    < 19 => 7,
                    < 35 => 8,
                    _ => 9,
                }
            );
        }

        return kinds;
    }

    // What the bits cost behind the kind of a value, which are as likely in all contexts.
    private static int[] MakeRests()
    {
        var rests = new int[FirstLarge];
        Span<byte> even = stackalloc byte[8];
        even.Fill(128);
        for (int i = 5; i < rests.Length; i++)
        {
            var cost = new Vp9Costing();
            Vp9Parts.WriteLarge(ref cost, i, even, 8);
            int decisions = i < 11 ? 3 : 4;
            rests[i] = cost.Cost - decisions * Bit;
        }

        return rests;
    }

    private static int OfLarge(int size)
    {
        var cost = new Vp9Costing();
        Span<byte> even = stackalloc byte[8];
        even.Fill(128);
        Vp9Parts.WriteLarge(ref cost, size, even, 8);
        return cost.Cost - 4 * Bit;
    }
}
