namespace Darkraise.Imaging.Codecs.Gif;

internal enum GifCheckpoint
{
    // Value: the input offset the walk has reached.
    Walk,

    // Value: the metadata bytes assembled so far.
    Metadata,

    // Value: the region rows decoded so far.
    FrameRows,

    // Value: the rows restored or cleared so far.
    Disposal,

    // Value: the frame index.
    Frame,

    // Value: the rows processed so far.
    EncodeRows,
}

// The GIF codec's cancellation checks. Tests install Hook to see where each check falls and to cancel from inside one.
internal static class GifCheckpoints
{
    [ThreadStatic]
    internal static Action<GifCheckpoint, long>? Hook;

    internal static void Check(GifCheckpoint point, long value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Hook?.Invoke(point, value);
    }
}
