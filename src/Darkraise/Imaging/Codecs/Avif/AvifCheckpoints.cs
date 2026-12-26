namespace Darkraise.Imaging.Codecs.Avif;

// Where the AV1 decoder and the AVIF codec check their cancellation token; the value is the progress the check reports:
// a superblock row (in mode-info rows for TileRow, Deblock and Cdef), a restoration stripe, a superres row, a
// film-grain band or a frame index. The grid tiles and converted bands are the shared HEIF layer's
// (CodecCheckpoints.HeifGridTile, HeifConvertBand).
internal enum AvifCheckpoint
{
    TileRow,
    Deblock,
    Cdef,
    Restoration,
    Superres,
    FilmGrain,
    Frame,
}

// Tests record the cadence through Hook, which runs after the token is checked.
internal static class AvifCheckpoints
{
    // The superres rows between two checks: one 64-row superblock row.
    internal const int SuperresRows = 64;

    [ThreadStatic]
    internal static Action<AvifCheckpoint, long>? Hook;

    internal static void Check(AvifCheckpoint checkpoint, long value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Hook?.Invoke(checkpoint, value);
    }
}
