namespace Darkraise.Video.Vp9;

/// <summary>How likely everything is that a frame can say.</summary>
/// <remarks>After vp9_entropymode.c, vp9_dsubexp.c and vp9_decodeframe.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9Odds
{
    /// <summary>Where the odds of each kind begin.</summary>
    internal const int Coefficients = 0,
        BrightModes = 4 * 2 * 2 * 6 * 6 * 3,
        ColourModes = BrightModes + 4 * 9,
        Cuts = ColourModes + 10 * 9,
        MovedModes = Cuts + 16 * 3,
        Filters = MovedModes + 7 * 3,
        Moved = Filters + 4 * 2,
        Pairs = Moved + 4,
        PairReferences = Pairs + 5,
        References = PairReferences + 5,
        Transforms32 = References + 5 * 2,
        Transforms16 = Transforms32 + 2 * 3,
        Transforms8 = Transforms16 + 2 * 2,
        Empty = Transforms8 + 2,
        Directions = Empty + 3,
        Down = Directions + 3,
        Across = Down + Direction,
        Length = Across + Direction;

    /// <summary>Where the odds of each kind begin in those of one direction of vectors.</summary>
    internal const int Sign = 0,
        Lengths = 1,
        Short = 11,
        Bits = 12,
        ShortQuarters = 22,
        Quarters = 28,
        ShortEighth = 31,
        Eighth = 32,
        Direction = 33;

    // Which change of the odds a number stands for: first every thirteenth, then the rest.
    internal static readonly byte[] Changes =
    [
        .. Enumerable.Range(0, 20).Select(i => (byte)(7 + 13 * i)),
        .. Enumerable.Range(1, 253).Where(i => i % 13 != 7).Select(i => (byte)i),
        253,
    ];

    internal byte[] All { get; } = new byte[Length];

    internal void CopyFrom(Vp9Odds other)
    {
        other.All.CopyTo(All.AsSpan());
        IsSet = other.IsSet;
    }

    /// <summary>Whether a video began with them already.</summary>
    internal bool IsSet { get; private set; }

    /// <summary>Sets what a video begins with.</summary>
    internal void Begin()
    {
        Vp9Tables.Coefficients.CopyTo(All);
        Vp9Tables.Modes.CopyTo(All.AsSpan(BrightModes));
        Vp9Tables.Vectors.CopyTo(All.AsSpan(Directions));
        IsSet = true;
    }

    /// <summary>Reads what differs in a frame.</summary>
    /// <param name="bits">The part of the frame that says so.</param>
    /// <param name="header">What stands before it.</param>
    /// <param name="modes">Where to put what holds for all blocks.</param>
    internal void Read(ref BoolReader bits, Vp9Header header, Vp9FrameModes modes)
    {
        int transform = header.IsLossless ? 0 : bits.ReadNumber(2);
        if (transform == 3 && bits.Read())
            transform = Vp9Header.ChosenTransform;
        modes.Transform = transform;
        if (transform == Vp9Header.ChosenTransform)
        {
            Change(ref bits, Transforms8, 2);
            Change(ref bits, Transforms16, 4);
            Change(ref bits, Transforms32, 6);
        }

        for (int size = 0; size <= Math.Min(transform, 3); size++)
        {
            if (!bits.Read())
                continue;
            for (int band = 0; band < 4 * 6; band++)
                Change(ref bits, Coefficients + ((size * 4 * 6 + band) * 6 * 3), band % 6 == 0 ? 9 : 18);
        }

        Change(ref bits, Empty, 3);
        if (header.IsStill)
            return;
        Change(ref bits, MovedModes, 7 * 3);
        if (header.Filter == Vp9Header.ChosenFilter)
            Change(ref bits, Filters, 4 * 2);
        Change(ref bits, Moved, 4);
        ReadPairs(ref bits, header, modes);
        Change(ref bits, BrightModes, 4 * 9);
        Change(ref bits, Cuts, 16 * 3);
        Replace(ref bits, Directions, 3);
        Replace(ref bits, Down, ShortQuarters);
        Replace(ref bits, Across, ShortQuarters);
        Replace(ref bits, Down + ShortQuarters, 9);
        Replace(ref bits, Across + ShortQuarters, 9);
        if (header.HasFinePrecision)
        {
            Replace(ref bits, Down + ShortEighth, 2);
            Replace(ref bits, Across + ShortEighth, 2);
        }
    }

    private void ReadPairs(ref BoolReader bits, Vp9Header header, Vp9FrameModes modes)
    {
        modes.SetPairs(header.IsLater);
        modes.Pairs =
            !modes.CanHavePairs || !bits.Read() ? Vp9Pairs.None
            : bits.Read() ? Vp9Pairs.Some
            : Vp9Pairs.All;
        if (modes.Pairs == Vp9Pairs.Some)
            Change(ref bits, Pairs, 5);
        if (modes.Pairs != Vp9Pairs.All)
            Change(ref bits, References, 5 * 2);
        if (modes.Pairs != Vp9Pairs.None)
            Change(ref bits, PairReferences, 5);
    }

    private void Replace(ref BoolReader bits, int at, int count)
    {
        foreach (ref byte odds in All.AsSpan(at, count))
        {
            if (bits.Read(252))
                odds = (byte)(bits.ReadNumber(7) << 1 | 1);
        }
    }

    private void Change(ref BoolReader bits, int at, int count)
    {
        foreach (ref byte odds in All.AsSpan(at, count))
        {
            if (bits.Read(252))
                odds = Changed(odds, Changes[ReadChange(ref bits)]);
        }
    }

    private static int ReadChange(ref BoolReader bits)
    {
        if (!bits.Read())
            return bits.ReadNumber(4);
        if (!bits.Read())
            return bits.ReadNumber(4) + 16;
        if (!bits.Read())
            return bits.ReadNumber(5) + 32;
        int value = bits.ReadNumber(7);
        return 64 + (value < 65 ? value : (value << 1) - 65 + (bits.Read() ? 1 : 0));
    }

    internal static byte Changed(int odds, int change)
    {
        odds--;
        return (byte)(odds << 1 <= 255 ? 1 + Around(change, odds) : 255 - Around(change, 254 - odds));

        static int Around(int value, int middle) =>
            value > 2 * middle ? value
            : (value & 1) != 0 ? middle - (value + 1 >> 1)
            : middle + (value >> 1);
    }
}
