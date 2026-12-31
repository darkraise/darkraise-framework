using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;

namespace Darkraise.Video.Hevc.Encoding;

internal enum HevcBlockKind : byte
{
    /// <summary>Made from other pictures, with motion that follows its neighbours, and nothing added.</summary>
    Skipped,

    /// <summary>Made from other pictures.</summary>
    Inter,

    /// <summary>Made from the samples beside it.</summary>
    Intra,
}

/// <summary>How the motion of a part of a block is told.</summary>
internal record struct HevcPart
{
    internal HevcMotion Motion { get; set; }

    /// <summary>Which of the motions near it it takes; -1 when it has its own.</summary>
    internal sbyte Merged { get; set; }

    /// <summary>For the first list how far the vector is from the expected one, and which of two that is.</summary>
    internal HevcVector Difference0 { get; set; }

    internal HevcVector Difference1 { get; set; }

    internal bool IsSecond0 { get; set; }

    internal bool IsSecond1 { get; set; }
}

/// <summary>What was found for a block (a coding unit), but for its values.</summary>
internal struct HevcCodingBlock
{
    /// <summary>How often the block of 64 pixels is cut until this one.</summary>
    internal byte Depth;

    internal HevcBlockKind Kind;

    /// <summary>Its parts; one that is made from the samples beside it has one or four.</summary>
    internal HevcPartMode Parts;

    internal HevcPart First;

    internal HevcPart Second;

    /// <summary>The directions of up to four parts that are made from the samples beside them, eight bits each.</summary>
    internal uint Modes;

    /// <summary>How the direction of the colours is told: 4 when it is that of the brightness.</summary>
    internal byte ColorCode;

    internal readonly int Mode(int part) => (int)(Modes >> 8 * part & 0xFF);
}

/// <summary>The values that are added to a block, in the order in which its smallest parts are coded (z-order).</summary>
/// <param name="pixels">How many pixels it has at most.</param>
internal sealed class HevcValues(int pixels)
{
    // Of the flags of a transform: which planes have values.
    internal const byte Brightness = 1,
        Blue = 2,
        Red = 4;

    /// <summary>For the first 4 by 4 pixels of a transform how often the block is cut until it.</summary>
    internal byte[] Depths { get; } = new byte[pixels / 16];

    /// <summary>For the same pixels which planes have values. Four of 4 by 4 pixels have their colours in the first.</summary>
    internal byte[] Coded { get; } = new byte[pixels / 16];

    /// <summary>For each plane the values, those of a transform one row after the other.</summary>
    internal short[][] Levels { get; } = [new short[pixels], new short[pixels / 4], new short[pixels / 4]];

    /// <summary>Takes the values of a block of so many pixels.</summary>
    internal void CopyFrom(HevcValues other, int from, int to, int count)
    {
        int parts = count / 16;
        other.Depths.AsSpan(from, parts).CopyTo(Depths.AsSpan(to));
        other.Coded.AsSpan(from, parts).CopyTo(Coded.AsSpan(to));
        int planes = 0;
        foreach (byte coded in other.Coded.AsSpan(from, parts))
            planes |= coded;
        for (int plane = 0; plane < 3; plane++)
        {
            int each = plane == 0 ? 16 : 4;
            if ((planes >> plane & 1) != 0)
                other.Levels[plane].AsSpan(from * each, parts * each).CopyTo(Levels[plane].AsSpan(to * each));
        }
    }

    internal void Clear(int from, int count)
    {
        Depths.AsSpan(from, count / 16).Clear();
        Coded.AsSpan(from, count / 16).Clear();
    }
}

/// <summary>What was found for 64 by 64 pixels.</summary>
internal sealed class HevcTree
{
    /// <summary>The blocks, each at the place of its first 8 by 8 pixels in z-order.</summary>
    internal HevcCodingBlock[] Blocks { get; } = new HevcCodingBlock[64];

    internal HevcValues Values { get; } = new(64 * 64);
}
