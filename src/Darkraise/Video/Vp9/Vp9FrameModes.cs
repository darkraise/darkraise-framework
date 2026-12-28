namespace Darkraise.Video.Vp9;

/// <summary>Whether blocks are made from two pictures.</summary>
internal enum Vp9Pairs
{
    None,
    All,
    Some,
}

/// <summary>What holds for all blocks of a frame.</summary>
internal sealed class Vp9FrameModes
{
    /// <summary>The largest transform, from 0 for 4 x 4 to 3 for 32 x 32; 4 when each block says.</summary>
    internal int Transform { get; set; }

    internal Vp9Pairs Pairs { get; set; }

    /// <summary>Whether there are pictures from before and from behind.</summary>
    internal bool CanHavePairs { get; private set; }

    /// <summary>The reference that every pair has.</summary>
    internal int Fixed { get; private set; }

    internal int FirstOther { get; private set; }

    internal int SecondOther { get; private set; }

    internal void SetPairs(bool[] isLater)
    {
        CanHavePairs = isLater[2] != isLater[1] || isLater[3] != isLater[1];
        (Fixed, FirstOther, SecondOther) =
            isLater[1] == isLater[2] ? (3, 1, 2)
            : isLater[1] == isLater[3] ? (2, 1, 3)
            : (1, 2, 3);
    }
}
