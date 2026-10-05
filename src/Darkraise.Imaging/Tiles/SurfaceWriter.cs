using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tiles;

public sealed class SurfaceWriter : IDisposable
{
    private readonly TileSurface _source;
    private readonly TileStore _store;
    private readonly Dictionary<
        TileIndex,
        (TileRef Before, TileRef After, TileBuffer? Buffer)
    > _touched = new();
    private bool _completed;

    internal SurfaceWriter(TileSurface source, TileStore store)
    {
        _source = source;
        _store = store;
    }

    public TileFormat Format => _source.Format;

    public Span<byte> GetTileSpan(TileIndex index)
    {
        ObjectDisposedException.ThrowIf(_completed, this);
        if (_touched.TryGetValue(index, out var t) && t.Buffer is not null)
            return t.Buffer.Data!;

        var before = _source.GetRef(index);
        var (handle, buffer) = _store.Pool.Rent(_source.Format);
        if (before.Kind == TileRefKind.Buffer)
        {
            using var src = _store.Pool.Lease(before.BufferHandle);
            src.Pixels.CopyTo(buffer.Data!);
        }
        else
        {
            TileSurface.FillUniform(
                buffer.Data!,
                _source.Format,
                before.ResolveUniform(_store.Interns)
            );
        }
        _store.Diagnostics.AddTileBuffersCloned(1);
        ReleasePendingAfter(index);
        _touched[index] = (before, TileRef.Buffer(handle), buffer);
        return buffer.Data!;
    }

    public void SetUniform(TileIndex index, ulong value)
    {
        ObjectDisposedException.ThrowIf(_completed, this);
        var before = _touched.TryGetValue(index, out var t) ? t.Before : _source.GetRef(index);
        ReleasePendingAfter(index);
        TileRef after =
            value <= (1ul << 62) - 1
                ? TileRef.InlineUniform(value)
                : TileRef.InternedUniform(_store.Interns.Intern(value));
        _touched[index] = (before, after, null);
    }

    private void ReleasePendingAfter(TileIndex index)
    {
        if (_touched.TryGetValue(index, out var prev) && prev.Buffer is not null)
            _store.Pool.Release(prev.After); // overwritten before publication
    }

    public TileSurface Complete(out TileDeltaSet delta)
    {
        ObjectDisposedException.ThrowIf(_completed, this);
        _completed = true;
        var pages = (TileRef[][])_source.Pages.Clone();
        var copiedPages = new HashSet<int>();
        var deltas = new TileDelta[_touched.Count];
        int i = 0;
        foreach (var (index, t) in _touched)
        {
            t.Buffer?.Seal(); // sealed once published (doc 01)
            int pageIdx =
                (index.Y >> TileSurface.PageBits) * _source.PagesX
                + (index.X >> TileSurface.PageBits);
            if (copiedPages.Add(pageIdx))
                pages[pageIdx] = (TileRef[])pages[pageIdx].Clone();
            pages[pageIdx][((index.Y & 31) << TileSurface.PageBits) | (index.X & 31)] = t.After;
            deltas[i++] = new TileDelta(index, t.Before, t.After);
        }
        delta = new TileDeltaSet(deltas, _store.Pool);
        return new TileSurface(_source.Size, _source.Format, pages, _store);
    }

    public void Dispose()
    {
        if (_completed)
            return; // abandoned writer: release un-published clones
        _completed = true;
        foreach (var (_, t) in _touched)
            if (t.Buffer is not null)
                _store.Pool.Release(t.After);
    }
}
