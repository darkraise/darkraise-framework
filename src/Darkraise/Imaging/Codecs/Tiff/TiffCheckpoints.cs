namespace Darkraise.Imaging.Codecs.Tiff;

internal enum TiffCheckpoint
{
    // Value: the index in the main chain of the directory about to be read.
    Directory,

    // Value: the first row of the band of rows about to be decoded, counted from the top of the image; in a tile, from its
    // second band on, rows below the image are counted on.
    Band,

    // Value: the index in its plane of the tile about to be decoded.
    Tile,

    // Value: the line of CCITT data about to be decoded, counted from the first line of its strip or tile.
    FaxLine,

    // Value: the strip about to be encoded.
    EncodeStrip,
}

// The TIFF codec's cancellation checks: D14's, and one a strip in an encode. Tests install Hook to see where each check
// falls and to cancel from inside one; it runs after the token is checked.
internal static class TiffCheckpoints
{
    [ThreadStatic]
    internal static Action<TiffCheckpoint, long>? Hook;

    internal static void Check(TiffCheckpoint checkpoint, long value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Hook?.Invoke(checkpoint, value);
    }
}
