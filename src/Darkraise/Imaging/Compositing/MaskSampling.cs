using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Compositing;

/// <summary>
/// A mask read that is not the mask's own level-0 surface: a preview reading it at a pyramid level, or
/// through a transform's inverse map. Coordinates are the caller's canvas pixels at whatever level it draws.
/// </summary>
internal abstract class MaskCoverageView : IDisposable
{
    internal abstract byte Coverage8(int x, int y);

    public abstract void Dispose();
}

// Shared mask-coverage lookup: doc-space (x,y) maps into mask-space via mask.Offset. Lives here
// (not Documents.Commands) so both Task 10's bake and Task 13's live compositor sample masks the
// same way.
internal static class MaskSampling
{
    // Nullable mask parameter: reference-type overload resolution can't distinguish LayerMask from
    // LayerMask? (identical erased signature), so this one method covers both the "no mask" and
    // "sample this mask" call shapes callers reach for (e.g. MaskSampling.Coverage8(r.Mask, x, y)
    // where r.Mask is LayerMask?).
    internal static byte Coverage8(LayerMask? mask, int docX, int docY)
    {
        if (mask is null)
            return 255;
        using var sampler = new TileCache(mask);
        return sampler.Coverage8(docX, docY);
    }

    // Caches the most recently leased mask tile: a caller sampling many pixels in scan order (a
    // whole canvas tile, a scanline) pays ReadTile once per mask tile instead of once per pixel —
    // a per-pixel lease would be pathological for a 256x256 bake.
    internal sealed class TileCache(LayerMask mask, MaskCoverageView? view = null) : IDisposable
    {
        private TileReadLease? _lease;
        private TileIndex _leaseIndex;
        private bool _hasLease;

        internal byte Coverage8(int docX, int docY)
        {
            if (!mask.Enabled)
                return 255;
            if (view is not null)
                return view.Coverage8(docX, docY);

            var surface = mask.Surface.Surface;
            int mx = docX - mask.Offset.X;
            int my = docY - mask.Offset.Y;
            if (mx < 0 || my < 0 || mx >= surface.Size.Width || my >= surface.Size.Height)
                return mask.DefaultValue;

            var index = new TileIndex(mx / TileFormat.TileSize, my / TileFormat.TileSize);
            // Uniform masks (e.g. MaskSurface.CreateUniform with no TileStore) must never fall
            // through to ReadTile: a store-less uniform surface has no pool to lease from.
            if (surface.TryGetUniform(index, out ulong uniform))
                return (byte)uniform;

            if (!_hasLease || _leaseIndex != index)
            {
                _lease?.Dispose();
                _lease = surface.ReadTile(index);
                _leaseIndex = index;
                _hasLease = true;
            }

            int lx = mx % TileFormat.TileSize;
            int ly = my % TileFormat.TileSize;
            return _lease!.Pixels[ly * TileFormat.TileSize + lx];
        }

        public void Dispose()
        {
            _lease?.Dispose();
            view?.Dispose();
        }
    }
}
