using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tiles;

public readonly record struct TileDelta(TileIndex Index, TileRef Before, TileRef After);

public sealed class TileDeltaSet : IDisposable
{
    private readonly TileDelta[] _deltas;
    private readonly TileBufferPool _pool;
    private int _aftersReleased;
    private int _disposed;

    internal TileDeltaSet(TileDelta[] deltas, TileBufferPool pool)
    {
        _deltas = deltas;
        _pool = pool;
        foreach (var d in deltas)
            pool.AddRef(d.Before); // D13 pre-images stay alive for doc 11
    }

    public ReadOnlySpan<TileDelta> Deltas => _deltas;
    public int Count => _deltas.Length;

    // Resident bytes of the retained Before pre-images (buffer-backed tiles only; uniforms are free).
    // Valid while the set is undisposed — the AddRef in the ctor keeps each Before buffer alive.
    internal long RetainedBytes
    {
        get
        {
            long total = 0;
            foreach (var d in _deltas)
                if (!d.Before.IsUniform)
                    total += _pool.Get(d.Before.BufferHandle).Format.BytesPerTile;
            return total;
        }
    }

    // Ownership handoff (C1): drop the writer's transient Rent reference on every freshly-materialized
    // After tile. Called once, after the command's publish decision — the adopting revision (which
    // AddRef'd these tiles) is left sole owner, or an unpublished After frees outright. Uniform Afters
    // are release-no-ops. Separate from Dispose because Stage 5 keeps the Before pre-images for undo
    // history while the After handoff must still happen.
    internal void ReleaseAfters()
    {
        if (Interlocked.Exchange(ref _aftersReleased, 1) != 0)
            return;
        foreach (var d in _deltas)
            _pool.ReleaseWriterRef(d.After);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        foreach (var d in _deltas)
            _pool.Release(d.Before);
    }
}
