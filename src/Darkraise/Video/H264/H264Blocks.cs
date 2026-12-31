namespace Darkraise.Video.H264;

/// <summary>Where the blocks of a macroblock stand.</summary>
internal static class H264Blocks
{
    /// <summary>For the 16 blocks of the brightness in the order of the stream: their column, and four times their row.</summary>
    internal static ReadOnlySpan<byte> Places => [0, 1, 4, 5, 2, 3, 6, 7, 8, 9, 12, 13, 10, 11, 14, 15];
}
