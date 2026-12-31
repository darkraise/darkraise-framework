using System.Runtime.CompilerServices;

namespace Darkraise.Video.Vp9;

/// <summary>What a block of a frame says of itself.</summary>
internal struct Vp9Block
{
    /// <summary>For each quarter of a block of 8 x 8 its vectors into two pictures; those of a larger block are the last.</summary>
    internal Eight Vectors;

    /// <summary>How each quarter is made; all are the same for a larger block.</summary>
    internal Four Modes;

    internal byte Size;
    internal byte Mode;
    internal byte ColourMode;

    /// <summary>The transform of the brightness, from 0 for 4 x 4 to 3 for 32 x 32.</summary>
    internal byte Transform;

    internal byte Segment;
    internal byte Filter;

    /// <summary>How strongly its edges are smoothed.</summary>
    internal byte Level;

    /// <summary>The picture it is made from: 0 for this one.</summary>
    internal sbyte First;

    /// <summary>The second picture it is made from; -1 for none.</summary>
    internal sbyte Second;

    /// <summary>Whether it has no values.</summary>
    internal bool IsEmpty;

    internal bool IsSegmentGuessed;

    internal readonly bool IsWithin => First <= 0;

    internal readonly bool HasTwo => Second > 0;

    internal readonly Vector FirstVector => Vectors[6];

    internal readonly Vector SecondVector => Vectors[7];

    [InlineArray(8)]
    internal struct Eight
    {
        private Vector _first;
    }

    [InlineArray(4)]
    internal struct Four
    {
        private byte _first;
    }
}

/// <summary>The sizes of blocks, from 4 x 4 (0) over 4 x 8, 8 x 4 and 8 x 8 (3) to 64 x 64 (12).</summary>
internal static class Vp9Sizes
{
    internal const int Smallest = 3,
        Count = 13;

    /// <summary>How often 4 pixels are doubled for the width.</summary>
    internal static ReadOnlySpan<byte> Widths => [0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4];

    internal static ReadOnlySpan<byte> Heights => [0, 1, 0, 1, 2, 1, 2, 3, 2, 3, 4, 3, 4];

    /// <summary>Tells whether a quarter of a block says something of its own; else it is as another.</summary>
    internal static bool IsOwnPart(int size, int part, out int same)
    {
        same = size switch
        {
            0 => part,
            1 => part & 1,
            2 => part & 2,
            _ => 0,
        };
        return same == part;
    }

    /// <summary>The largest transform that fits.</summary>
    internal static int Transform(int size) => Math.Min(size / 3, 3);

    /// <summary>The transform of the colours of a block.</summary>
    internal static int ColourTransform(in Vp9Block block, Vp9Format format)
    {
        int size = block.Size;
        if (size < Smallest)
            return 0;
        int width = Widths[size] - (format.IsHalfWide ? 1 : 0),
            height = Heights[size] - (format.IsHalfHigh ? 1 : 0);
        return Math.Min(block.Transform, Math.Min(width, height));
    }
}

/// <summary>The blocks of a frame, and what later frames need of them.</summary>
internal sealed class Vp9Grid(int columns, int rows)
{
    /// <summary>A vector into two pictures, for every 8 x 8 pixels.</summary>
    internal readonly record struct Trace(Vector FirstVector, Vector SecondVector, sbyte First, sbyte Second);

    internal int Columns => columns;

    internal int Rows => rows;

    /// <summary>The blocks, each at the place of its upper left corner.</summary>
    internal Vp9Block[] Blocks { get; } = new Vp9Block[columns * rows];

    /// <summary>For every 8 x 8 pixels the place of the block there.</summary>
    internal int[] Places { get; } = new int[columns * rows];

    internal Trace[] Traces { get; private set; } = new Trace[columns * rows];

    /// <summary>Those of the frame before.</summary>
    internal Trace[] FormerTraces { get; private set; } = new Trace[columns * rows];

    internal byte[] Segments { get; private set; } = new byte[columns * rows];

    internal byte[] FormerSegments { get; private set; } = new byte[columns * rows];

    internal void ForgetSegments()
    {
        Array.Clear(Segments);
        Array.Clear(FormerSegments);
    }

    internal void KeepTraces() => (Traces, FormerTraces) = (FormerTraces, Traces);

    internal void KeepSegments() => (Segments, FormerSegments) = (FormerSegments, Segments);
}
