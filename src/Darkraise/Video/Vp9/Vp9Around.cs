namespace Darkraise.Video.Vp9;

/// <summary>The blocks above a block and to its left, which tell how likely everything is that it can say.</summary>
/// <remarks>After vp9_pred_common.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal readonly ref struct Vp9Around
{
    /// <summary>What <see cref="Vp9Block.Filter"/> has where nothing is mixed.</summary>
    internal const int NoFilter = 3;

    internal readonly ref Vp9Block Above;
    internal readonly ref Vp9Block Left;
    internal readonly bool HasAbove;
    internal readonly bool HasLeft;

    /// <param name="none">What stands for a block that is not there.</param>
    /// <param name="grid">The blocks of the frame.</param>
    /// <param name="place">Where the block is.</param>
    /// <param name="hasAbove">Whether there is one above.</param>
    /// <param name="hasLeft">Whether there is one to the left.</param>
    internal Vp9Around(ref Vp9Block none, Vp9Grid grid, int place, bool hasAbove, bool hasLeft)
    {
        (HasAbove, HasLeft) = (hasAbove, hasLeft);
        Above = ref hasAbove ? ref grid.Blocks[grid.Places[place - grid.Columns]] : ref none;
        Left = ref hasLeft ? ref grid.Blocks[grid.Places[place - 1]] : ref none;
    }

    /// <summary>What stands for a block that is not there.</summary>
    internal static Vp9Block None => new() { Filter = NoFilter, Second = -1 };

    // The one that says the most, where only one does: that made from another picture.
    private ref Vp9Block One => ref HasAbove && (!HasLeft || !Above.IsWithin) ? ref Above : ref Left;

    /// <summary>Whether it has no values.</summary>
    internal int EmptyContext => (Above.IsEmpty ? 1 : 0) + (Left.IsEmpty ? 1 : 0);

    /// <summary>Whether its segment is guessed.</summary>
    internal int GuessContext => (Above.IsSegmentGuessed ? 1 : 0) + (Left.IsSegmentGuessed ? 1 : 0);

    /// <summary>Which transform it has.</summary>
    /// <param name="most">The largest that fits.</param>
    internal int TransformContext(int most)
    {
        int above = HasAbove && !Above.IsEmpty ? Above.Transform : most,
            left = HasLeft && !Left.IsEmpty ? Left.Transform : most;
        if (!HasLeft)
            left = above;
        if (!HasAbove)
            above = left;
        return above + left > most ? 1 : 0;
    }

    /// <summary>How it is mixed from the samples of the other picture.</summary>
    internal int FilterContext()
    {
        int above = Above.Filter,
            left = Left.Filter;
        return left == above ? left
            : left == NoFilter ? above
            : above == NoFilter ? left
            : NoFilter;
    }

    /// <summary>The way of the block above a quarter, for the odds of a frame without others.</summary>
    internal int ModeAbove(in Vp9Block block, int part) =>
        part >= 2 ? block.Modes[part - 2]
        : HasAbove ? Above.Modes[part + 2]
        : Vp9Mode.Mean;

    /// <summary>The way of the block to the left of a quarter.</summary>
    internal int ModeLeft(in Vp9Block block, int part) =>
        (part & 1) != 0 ? block.Modes[part - 1]
        : HasLeft ? Left.Modes[part + 1]
        : Vp9Mode.Mean;

    /// <summary>Whether it is made from another picture.</summary>
    internal int MovedContext()
    {
        bool isAboveWithin = Above.IsWithin,
            isLeftWithin = Left.IsWithin;
        if (HasAbove && HasLeft)
            return isAboveWithin && isLeftWithin ? 3
                : isAboveWithin || isLeftWithin ? 1
                : 0;
        return HasAbove && isAboveWithin || HasLeft && isLeftWithin ? 2 : 0;
    }

    /// <summary>Whether it is made from two.</summary>
    internal int PairContext(Vp9FrameModes modes)
    {
        int fixedOne = modes.Fixed;
        ref readonly Vp9Block above = ref Above,
            left = ref Left;
        if (!HasAbove && !HasLeft)
            return 1;
        if (!HasAbove || !HasLeft)
        {
            ref readonly Vp9Block one = ref One;
            return one.HasTwo ? 3
                : one.First == fixedOne ? 1
                : 0;
        }

        if (above.HasTwo && left.HasTwo)
            return 4;
        if (!above.HasTwo && !left.HasTwo)
            return above.First == fixedOne != (left.First == fixedOne) ? 1 : 0;
        ref readonly Vp9Block single = ref above.HasTwo ? ref left : ref above;
        return 2 + (single.First == fixedOne || single.IsWithin ? 1 : 0);
    }

    /// <summary>Which the other of the two is.</summary>
    internal int PairReferenceContext(Vp9FrameModes modes, bool isFixedSecond)
    {
        ref readonly Vp9Block above = ref Above,
            left = ref Left;
        if (!HasAbove && !HasLeft)
            return 2;
        if (!HasAbove || !HasLeft)
        {
            ref readonly Vp9Block one = ref One;
            if (one.IsWithin)
                return 2;
            return OtherOf(one) == modes.SecondOther ? 0
                : one.HasTwo ? 4
                : 3;
        }

        if (above.IsWithin && left.IsWithin)
            return 2;
        if (above.IsWithin || left.IsWithin)
            return OtherOf(above.IsWithin ? left : above) == modes.SecondOther ? 1 : 3;
        int aboveOther = OtherOf(above),
            leftOther = OtherOf(left);
        if (aboveOther == leftOther && aboveOther == modes.SecondOther)
            return 0;
        if (!above.HasTwo && !left.HasTwo)
        {
            if (
                aboveOther == modes.Fixed && leftOther == modes.FirstOther
                || leftOther == modes.Fixed && aboveOther == modes.FirstOther
            )
                return 4;
            return aboveOther == leftOther ? 3 : 1;
        }

        if (above.HasTwo && left.HasTwo)
            return aboveOther == leftOther ? 4 : 2;
        (int ofPair, int ofSingle) = above.HasTwo ? (aboveOther, leftOther) : (leftOther, aboveOther);
        if (ofPair == modes.SecondOther && ofSingle != modes.SecondOther)
            return 1;
        return ofSingle == modes.SecondOther && ofPair != modes.SecondOther ? 2 : 4;

        int OtherOf(in Vp9Block block) => block.HasTwo && !isFixedSecond ? block.Second : block.First;
    }

    private static bool Uses(in Vp9Block block, int reference) => block.First == reference || block.Second == reference;

    /// <summary>Whether it is made from the first of the pictures.</summary>
    internal int LastContext()
    {
        const int Last = 1;
        ref readonly Vp9Block above = ref Above,
            left = ref Left;
        if (!HasAbove && !HasLeft)
            return 2;
        if (!HasAbove || !HasLeft || above.IsWithin || left.IsWithin)
        {
            // Only one says something.
            ref readonly Vp9Block one = ref One;
            if (one.IsWithin)
                return 2;
            return one.HasTwo ? 1 + (Uses(one, Last) ? 1 : 0)
                : one.First == Last ? 4
                : 0;
        }

        if (above.HasTwo && left.HasTwo)
            return 1 + (Uses(above, Last) || Uses(left, Last) ? 1 : 0);
        if (!above.HasTwo && !left.HasTwo)
            return (above.First == Last ? 2 : 0) + (left.First == Last ? 2 : 0);
        ref readonly Vp9Block pair = ref above.HasTwo ? ref above : ref left;
        ref readonly Vp9Block single = ref above.HasTwo ? ref left : ref above;
        return (single.First == Last ? 3 : 0) + (Uses(pair, Last) ? 1 : 0);
    }

    /// <summary>Which of the other two it is made from.</summary>
    internal int GoldenContext()
    {
        const int Last = 1,
            Golden = 2,
            Alternative = 3;
        ref readonly Vp9Block above = ref Above,
            left = ref Left;
        if (!HasAbove && !HasLeft)
            return 2;
        if (!HasAbove || !HasLeft)
        {
            ref readonly Vp9Block one = ref One;
            if (one.IsWithin || one.First == Last && !one.HasTwo)
                return 2;
            return !Uses(one, Golden) ? 0
                : one.HasTwo ? 3
                : 4;
        }

        if (above.IsWithin || left.IsWithin)
        {
            ref readonly Vp9Block one = ref One;
            if (one.IsWithin)
                return 2;
            if (one.HasTwo)
                return 1 + (Uses(one, Golden) ? 2 : 0);
            return one.First == Last ? 3
                : one.First == Golden ? 4
                : 0;
        }

        if (above.HasTwo && left.HasTwo)
            return above.First == left.First && above.Second == left.Second
                ? Uses(above, Golden)
                    ? 3
                    : 0
                : 2;
        if (!above.HasTwo && !left.HasTwo)
        {
            if (above.First == Last && left.First == Last)
                return 3;
            if (above.First == Last || left.First == Last)
                return (above.First == Last ? left.First : above.First) == Golden ? 4 : 0;
            return (above.First == Golden ? 2 : 0) + (left.First == Golden ? 2 : 0);
        }

        ref readonly Vp9Block pair = ref above.HasTwo ? ref above : ref left;
        ref readonly Vp9Block single = ref above.HasTwo ? ref left : ref above;
        int has = Uses(pair, Golden) ? 1 : 0;
        return single.First switch
        {
            Golden => 3 + has,
            Alternative => has,
            _ => 1 + 2 * has,
        };
    }
}
