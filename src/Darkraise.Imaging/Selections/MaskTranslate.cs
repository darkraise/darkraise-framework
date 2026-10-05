using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections;

// Integer offset-copy of a canvas-sized coverage mask: result(x, y) = source(x − dx, y − dy), zero
// outside the shifted footprint (doc 04 §Selection representation).
//
// SEAM (S7): this is the float-branch selection translate the Move tool (doc 08) needs today, factored
// out so TranslateSelectionCommand (S7, still to be built) reuses this exact routine instead of
// reimplementing the shift math. Keep the signature stable for that consumer.
internal static class MaskTranslate
{
    public static MaskSurface Translate(
        MaskSurface source,
        PointI delta,
        TileStore store,
        Action<TileDeltaSet> recordDelta
    )
    {
        if (delta == default)
            return source;
        var srcBounds = MaskCombine.TightBounds(source);
        if (srcBounds.IsEmpty)
            return source; // nothing selected — the shift is a no-op

        var canvas = source.Size;
        var dstBounds = RectI.Intersect(
            new RectI(
                srcBounds.X + delta.X,
                srcBounds.Y + delta.Y,
                srcBounds.Width,
                srcBounds.Height
            ),
            new RectI(0, 0, canvas.Width, canvas.Height)
        );
        // A zero base means every tile the shifted footprint does NOT touch is already cleared — the
        // old occupied tiles fall away for free, only the destination tiles are written.
        var baseSurface = TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        using var sampler = new Sampler(source);
        const int T = TileFormat.TileSize;
        foreach (var tile in TileMath.TilesCovering(dstBounds))
        {
            var span = writer.GetTileSpan(tile);
            span.Clear();
            int baseX = tile.X * T,
                baseY = tile.Y * T;
            int w = Math.Min(T, canvas.Width - baseX);
            int h = Math.Min(T, canvas.Height - baseY);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                span[y * T + x] = sampler.At(baseX + x - delta.X, baseY + y - delta.Y);
        }
        var result = writer.Complete(out var producedDelta);
        recordDelta(producedDelta);
        return MaskSurface.FromSurface(result);
    }

    // Single-slot tile cache: a row-major destination scan with a constant delta reads source pixels in
    // ascending order, so re-leasing only ever happens at a source-tile boundary (not per pixel).
    private sealed class Sampler(MaskSurface mask) : IDisposable
    {
        private const int T = TileFormat.TileSize;
        private TileReadLease? _lease;
        private TileIndex _index = new(int.MinValue, int.MinValue);
        private bool _uniformTile;
        private byte _uniformValue;

        public byte At(int x, int y)
        {
            var m = mask.Surface;
            if (x < 0 || y < 0 || x >= m.Size.Width || y >= m.Size.Height)
                return 0;
            var idx = new TileIndex(x / T, y / T);
            if (idx != _index)
                Load(m, idx);
            if (_uniformTile)
                return _uniformValue;
            return _lease!.Pixels[(y % T) * T + (x % T)];
        }

        private void Load(TileSurface m, TileIndex idx)
        {
            _lease?.Dispose();
            _lease = null;
            _index = idx;
            if (m.TryGetUniform(idx, out ulong u))
            {
                _uniformTile = true;
                _uniformValue = (byte)u;
                return;
            }
            _uniformTile = false;
            _lease = m.ReadTile(idx);
        }

        public void Dispose() => _lease?.Dispose();
    }
}
