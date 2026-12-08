namespace Darkraise.Imaging.Codecs.WebP;

// Where the codec checks its cancellation token; the value is the progress the check reports (an input offset, a row,
// a count or an index, as each name says).
internal enum WebPCheckpoint
{
    Walk,
    Vp8Row,
    Vp8LRows,
    Vp8LGroups,
    Vp8LTransform,
    AlphaRows,
    Frame,
    Composite,
    EncodeRows,
    EncodePixels,
    EncodeFrame,
    EncodeCandidate,
}

// Tests record the cadence through Hook, which runs after the token is checked.
internal static class WebPCheckpoints
{
    [ThreadStatic]
    internal static Action<WebPCheckpoint, long>? Hook;

    internal static void Check(WebPCheckpoint checkpoint, long value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Hook?.Invoke(checkpoint, value);
    }
}
