namespace Darkraise.Imaging.Codecs.Heic;

// Where the HEVC decoder checks its cancellation token (D11, heic.*); the value is the progress the check reports: a
// NAL unit's index, or a CTU row's index in the picture (FilterRow once per row in each deblocking pass and in SAO).
internal enum HeicCheckpoint
{
    Nal,
    CtuRow,
    FilterRow,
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
