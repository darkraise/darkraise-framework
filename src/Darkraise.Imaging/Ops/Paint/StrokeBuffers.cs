using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Ops.Paint;

// Tile-sparse per-stroke coverage buffer (doc 05 §Dab engine & stroke buffers, FR-TOOL-01). Coverage
// C is a Unorm16 alpha surface in layer-local space accumulated per dab as C ← C + f·T·(1−C). Unorm16
// is mandatory even on 8-bit documents: at flow ≤ 1% an 8-bit accumulator quantizes to zero and the
// stroke never builds. Only touched tiles materialize; a dirty rect tracks the composited region.
internal sealed class StrokeBuffers
{
    private const int TileSize = TileFormat.TileSize; // 256
    private readonly Dictionary<TileIndex, ushort[]> _coverage = new();
    private readonly Dictionary<TileIndex, byte[]> _content = new(); // straight BGRA, at target depth
    private readonly List<TileIndex> _touched = new();
    private bool _hasDirty;
    private int _minX,
        _minY,
        _maxX,
        _maxY; // layer-local, inclusive

    // Tiles that gained coverage since the last TakeChanged: what the next preview must re-composite.
    private readonly HashSet<TileIndex> _changed = new();
    private TileIndex _lastChanged;
    private bool _hasLastChanged; // a run of samples inside one tile costs one set lookup, not one each

    public bool HasChangedSincePreview => _changed.Count > 0;

    public TileIndex[] TakeChanged()
    {
        var changed = _changed.ToArray();
        _changed.Clear();
        _hasLastChanged = false;
        return changed;
    }

    private void MarkChanged(TileIndex tile)
    {
        if (_hasLastChanged && tile == _lastChanged)
            return;
        _changed.Add(tile);
        _lastChanged = tile;
        _hasLastChanged = true;
    }

    public IReadOnlyList<TileIndex> TouchedTiles => _touched;

    public ushort[] Tile(TileIndex index) => _coverage[index];

    // Optional per-pixel straight-BGRA content plane, parallel to the coverage plane (doc 05 §Dab
    // engine & stroke buffers): appliers whose composite reads a sampled source color per pixel
    // (Clone) write it here instead of relying on one constant foreground. Lazily allocated per tile,
    // at whatever TileFormat the applier is writing (always the target surface's own format in
    // practice, since a document's raster layers share one depth). A pixel's content is only ever
    // consumed where its coverage is non-zero, so an unwritten pixel inside a touched tile — which
    // cannot happen by construction (TipStamp fires its onCovered hook in lockstep with Accumulate) —
    // would read as transparent black rather than throw.
    // Last-write-wins: an overlapping later dab silently overwrites an earlier dab's content at the
    // same pixel. Safe only because a stroke's source offset is constant per stroke (CloneApplier
    // caches one _strokeOffset for its whole stroke), so every dab covering a given destination pixel
    // floors the SAME source coordinate — first-write and last-write are identical. Would need
    // first-write-wins if a future applier let the offset vary within one stroke.
    public void SetContent(int x, int y, TileFormat format, ReadOnlySpan<byte> pixel)
    {
        var buf = GetOrAddContent(new TileIndex(x >> 8, y >> 8), format);
        int bpp = format.BytesPerPixel;
        int idx = (((y & 255) << 8) | (x & 255)) * bpp;
        pixel.CopyTo(buf.AsSpan(idx, bpp));
    }

    public byte[]? ContentTile(TileIndex index) =>
        _content.TryGetValue(index, out var t) ? t : null;

    private byte[] GetOrAddContent(TileIndex index, TileFormat format)
    {
        if (_content.TryGetValue(index, out var t))
            return t;
        t = new byte[format.BytesPerTile];
        _content[index] = t;
        return t;
    }

    // Accumulate one tip sample at a layer-local pixel: C ← C + f·T·(1−C), saturating at Unorm16. The
    // read-modify-write over the existing coverage is what caps overlapping dabs — successive dabs at
    // the same pixel push C toward 1 but a single-pass composite from the pinned baseline never lets
    // the painted alpha exceed Opacity (FR-TOOL-01, by construction).
    //
    // The (float, analytic) tip and (float) flow are quantized to Unorm16 at this single well-defined
    // point; the accumulation itself is pure integer so coverage is bit-identical across the Debug and
    // Release JIT (float source-over would otherwise round differently per config — a golden trap).
    public void Accumulate(int x, int y, float flow, float tip)
    {
        if (tip <= 0f || flow <= 0f)
            return;
        int ti = (int)MathF.Round(tip * 65535f);
        int fi = (int)MathF.Round(flow * 65535f);
        if (ti <= 0 || fi <= 0)
            return;
        if (ti > 65535)
            ti = 65535;
        if (fi > 65535)
            fi = 65535;
        var tile = new TileIndex(x >> 8, y >> 8);
        var buf = GetOrAdd(tile);
        int idx = ((y & 255) << 8) | (x & 255);
        int c = buf[idx];
        // long products: fi·ti and ft·(65535−c) both reach 65535² ≈ 4.29e9, past int range.
        long ft = ((long)fi * ti + 32767) / 65535; // f·T
        long delta = (ft * (65535 - c) + 32767) / 65535; // f·T·(1 − C)
        long next = c + delta;
        buf[idx] = (ushort)(next > 65535 ? 65535 : next);
        MarkChanged(tile);
        MarkDirty(x, y);
    }

    // Layer-local bounding box of every accumulated pixel; empty when nothing was stamped.
    public RectI DirtyRect =>
        _hasDirty ? new RectI(_minX, _minY, _maxX - _minX + 1, _maxY - _minY + 1) : default;

    private ushort[] GetOrAdd(TileIndex index)
    {
        if (_coverage.TryGetValue(index, out var t))
            return t;
        t = new ushort[TileSize * TileSize];
        _coverage[index] = t;
        _touched.Add(index);
        return t;
    }

    private void MarkDirty(int x, int y)
    {
        if (!_hasDirty)
        {
            _minX = _maxX = x;
            _minY = _maxY = y;
            _hasDirty = true;
            return;
        }
        if (x < _minX)
            _minX = x;
        else if (x > _maxX)
            _maxX = x;
        if (y < _minY)
            _minY = y;
        else if (y > _maxY)
            _maxY = y;
    }
}
