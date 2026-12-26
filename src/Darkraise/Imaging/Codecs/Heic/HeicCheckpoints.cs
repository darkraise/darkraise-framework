namespace Darkraise.Imaging.Codecs.Heic;

// Where the HEVC decoder and encoder check their cancellation token (D11, heic.*); the value is the progress the check
// reports: a NAL unit's index, a CTU row's index in the picture (FilterRow once per row in each deblocking pass and in
// SAO), or, before the encoder searches a CTU (EncodeCtu), its raster index in the picture.
internal enum HeicCheckpoint
{
    Nal,
    CtuRow,
    FilterRow,
    EncodeCtu,
}

// Tests record the cadence through Hook, which runs after the token is checked.
internal static class HeicCheckpoints
{
    [ThreadStatic]
    internal static Action<HeicCheckpoint, long>? Hook;

    internal static void Check(HeicCheckpoint checkpoint, long value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Hook?.Invoke(checkpoint, value);
    }
}
