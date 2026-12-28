namespace Darkraise.Video.H264;

/// <summary>A picture while it is decoded: a frame or a field, and what its macroblocks need to know of one another.</summary>
internal sealed class H264Picture(H264Sequence sequence)
{
    internal const int BlocksOfAll = 48;

    private readonly int _count = sequence.Columns * sequence.Rows;

    internal H264Sequence Sequence => sequence;

    internal H264Frame Frame { get; private set; } = null!;

    /// <summary>Which part of the frame it is.</summary>
    internal int Fields { get; private set; }

    internal int Columns => sequence.Columns;

    internal int Rows => sequence.Rows;

    /// <summary>The slices, of which each macroblock names its own.</summary>
    internal List<H264Slice> Slices { get; } = [];

    /// <summary>The slice of each macroblock; -1 while it is not decoded.</summary>
    internal int[] SliceOf { get; } = new int[sequence.Columns * sequence.Rows];

    /// <summary>How many macroblocks are decoded.</summary>
    internal int Decoded { get; set; }

    internal int Wanted => Fields == H264Frame.Both ? _count : _count / 2;

    internal sbyte[] Quantizers { get; } = new sbyte[sequence.Columns * sequence.Rows];

    /// <summary>Which quarters of the brightness have coefficients, and above four bits what the colours have.</summary>
    internal byte[] Patterns { get; } = new byte[sequence.Columns * sequence.Rows];

    /// <summary>How many coefficients each block has: 16 of the brightness and of each colour.</summary>
    internal byte[] Counts { get; } = new byte[sequence.Columns * sequence.Rows * BlocksOfAll];

    /// <summary>Which of these blocks say that they have some; behind them come the first ones that are coded apart.</summary>
    internal ulong[] Coded { get; } = new ulong[sequence.Columns * sequence.Rows];

    /// <summary>Which blocks of the brightness have coefficients, for the edges.</summary>
    internal ushort[] Filled { get; } = new ushort[sequence.Columns * sequence.Rows];

    /// <summary>How each block of an intra macroblock is predicted.</summary>
    internal byte[] Modes { get; } = new byte[sequence.Columns * sequence.Rows * 16];

    internal byte[] ColorModes { get; } = new byte[sequence.Columns * sequence.Rows];

    /// <summary>For both lists how much the vector of each block differs from what was expected: across, and above 8 bits down.</summary>
    internal ushort[][] Differences { get; } =
    [new ushort[sequence.Columns * sequence.Rows * 16], new ushort[sequence.Columns * sequence.Rows * 16]];

    /// <summary>Which quarters take their motion from others.</summary>
    internal byte[] Directs { get; } = new byte[sequence.Columns * sequence.Rows];

    internal void Begin(H264Frame frame, int fields)
    {
        (Frame, Fields, Decoded) = (frame, fields, 0);
        Slices.Clear();
        // Macroblocks of the other field are of no slice of this one.
        SliceOf.AsSpan().Fill(-1);
    }
}
