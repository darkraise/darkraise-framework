using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Rendering;

// The read-only compositor path's counterpart to IParametricContent.Rasterize (doc 07). The compositor
// composites tiles without a SurfaceWriter/TileStore, so parametric content fills a caller-owned, dense,
// region-local straight-BGRA buffer that the compositor blends per pixel — byte-identical to the
// SurfaceWriter path, with no transient tile or pool churn per composited frame. The dest span is laid out
// row-major over `region` (stride = region.Width * format.BytesPerPixel), transparent outside coverage.
internal interface IBufferParametricContent
{
    void RasterizeToBuffer(
        RectI region,
        double scale,
        Span<byte> dest,
        TileFormat format,
        CancellationToken ct
    );
}
