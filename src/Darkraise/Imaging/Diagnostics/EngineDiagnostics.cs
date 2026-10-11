namespace Darkraise.Imaging.Diagnostics;

public sealed class EngineDiagnostics
{
    private long _fullResTileReads,
        _tilesRecomposited,
        _tileBuffersCloned,
        _rendersCancelled,
        _gpuOpsExecuted,
        _gpuFallbacks,
        _undoEntriesDropped,
        _compositeCacheHits,
        _compositesRefused;

    public long FullResTileReads => Volatile.Read(ref _fullResTileReads);
    public long TilesRecomposited => Volatile.Read(ref _tilesRecomposited);
    public long TileBuffersCloned => Volatile.Read(ref _tileBuffersCloned);
    public long RendersCancelled => Volatile.Read(ref _rendersCancelled);
    public long GpuOpsExecuted => Volatile.Read(ref _gpuOpsExecuted);
    public long GpuFallbacks => Volatile.Read(ref _gpuFallbacks);

    // Undo entries dropped under memory pressure or after a spill I/O failure (doc 11 §Budget
    // participation / §Error handling) — history depth lost to reclaim RAM, never a crash.
    public long UndoEntriesDropped => Volatile.Read(ref _undoEntriesDropped);

    // Composite-cache hits, the numerator of the hit rate that falls when an edit overlaps a render.
    public long CompositeCacheHits => Volatile.Read(ref _compositeCacheHits);

    // Composites the cache refused as superseded: work done and thrown away, which is what an
    // over-broad invalidate costs.
    public long CompositesRefused => Volatile.Read(ref _compositesRefused);

    internal void AddFullResTileReads(long n) => Interlocked.Add(ref _fullResTileReads, n);

    internal void AddTilesRecomposited(long n) => Interlocked.Add(ref _tilesRecomposited, n);

    internal void AddTileBuffersCloned(long n) => Interlocked.Add(ref _tileBuffersCloned, n);

    internal void AddRendersCancelled(long n) => Interlocked.Add(ref _rendersCancelled, n);

    internal void AddGpuOpsExecuted(long n) => Interlocked.Add(ref _gpuOpsExecuted, n);

    internal void AddGpuFallbacks(long n) => Interlocked.Add(ref _gpuFallbacks, n);

    internal void AddUndoEntriesDropped(long n) => Interlocked.Add(ref _undoEntriesDropped, n);

    internal void AddCompositeCacheHits(long n) => Interlocked.Add(ref _compositeCacheHits, n);

    internal void AddCompositesRefused(long n) => Interlocked.Add(ref _compositesRefused, n);

    public void ResetForTests()
    {
        _fullResTileReads = _tilesRecomposited = _tileBuffersCloned = 0;
        _rendersCancelled = _gpuOpsExecuted = _gpuFallbacks = 0;
        _undoEntriesDropped = 0;
        _compositeCacheHits = _compositesRefused = 0;
    }
}
