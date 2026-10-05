using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging;

// The per-surface TileDeltaSets a single command produced (a command may write several surfaces:
// depth-conversion converts every raster layer, a merge rasterizes a subtree). Owned by one
// HistoryEntry: it is the accounting + spill unit and it supplies the dirty region undo/redo repaint.
// Disposing the bundle disposes its sets, releasing the D13 Before pre-images.
public sealed class TileDeltaBundle : IDisposable
{
    private readonly TileDeltaSet[] _sets;
    private int _disposed;

    public TileDeltaBundle(TileDeltaSet[] sets) => _sets = sets;

    // Merge unit for HistoryGroupScope (doc 11 §Step grouping mechanism 3): the raw sets, so
    // HistoryLog can concatenate several bundles' sets into one without disposing (and thereby
    // releasing) any of them. The merged bundle becomes sole owner of every set transplanted here.
    internal TileDeltaSet[] Sets => _sets;

    // Uniquely-retained pre-image bytes across all sets — what this entry charges against the budget.
    public long UniqueBytes
    {
        get
        {
            long total = 0;
            for (int i = 0; i < _sets.Length; i++)
                total += _sets[i].RetainedBytes;
            return total;
        }
    }

    // The union of every touched tile's SURFACE-LOCAL rect (no layer Offset applied). Undo/redo
    // publish the command's recorded canvas-space HistoryRecord.DirtyRegion instead; this is kept
    // only as their fallback for the case where that recorded region is empty — reachable, for one, when
    // a move leaves its targets entirely off-canvas and so records nothing — since it is still a correct
    // region for an offset-0 layer and cheaper than a whole-canvas repaint.
    public RectI DirtyRegion
    {
        get
        {
            var union = default(RectI);
            for (int i = 0; i < _sets.Length; i++)
            {
                var deltas = _sets[i].Deltas;
                for (int j = 0; j < deltas.Length; j++)
                {
                    var idx = deltas[j].Index;
                    var rect = new RectI(
                        idx.X * TileFormat.TileSize,
                        idx.Y * TileFormat.TileSize,
                        TileFormat.TileSize,
                        TileFormat.TileSize
                    );
                    union = union.IsEmpty ? rect : RectI.Union(union, rect);
                }
            }
            return union;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        for (int i = 0; i < _sets.Length; i++)
            _sets[i].Dispose();
    }
}
