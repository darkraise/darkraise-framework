namespace Darkraise.Imaging.Codecs.Jpeg2000;

internal enum Jpeg2000Checkpoint
{
    // Value: the index in the file of the marker segment or tile-part header about to be read.
    Marker,

    // Value: the index of the tile whose packets are about to be read or written.
    Tile,

    // Value: the number of packets read or written in the tile, once in 256 packets, and in a decode also once in 4,096
    // code-blocks and segments.
    Packet,

    // Value: the number of code-blocks decoded or encoded in the tile, before each block.
    Block,

    // Value: the first row or column of the group about to be transformed, once in 64 rows or columns.
    Wavelet,

    // Value: the first row of the band of delivered rows about to be mapped or read, or of the band of a tile's or the
    // palette's plane about to be cleared, transformed, converted or looked up.
    Rows,

    // Value: the number of rate-allocation trials made for the tile, before each.
    RateTrial,
}

// The codec's cancellation checks. Tests install Hook to see where each check falls and to cancel from inside one; it
// runs after the token is checked.
internal static class Jpeg2000Checkpoints
{
    [ThreadStatic]
    internal static Action<Jpeg2000Checkpoint, long>? Hook;

    internal static void Check(Jpeg2000Checkpoint checkpoint, long value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Hook?.Invoke(checkpoint, value);
    }
}
