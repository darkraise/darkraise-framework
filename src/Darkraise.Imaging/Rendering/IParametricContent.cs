using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Rendering;

// A rasterization request for one region of a parametric content unit at one scale (doc 07 §Vector
// rasterization into the compositor). The caller owns Target and its delta/publication lifecycle —
// Rasterize only writes straight RGBA into the tiles overlapping Region; it never completes the writer.
public readonly record struct ContentRasterRequest(
    RectI Region,
    double Scale,
    SurfaceWriter Target,
    CancellationToken Ct
);

// The single seam through which doc 01's renderer pulls text/shape/effect pixels (doc 07). Doc 01 caches
// the output per (ContentVersion, scale bucket); this contract is the rasterization primitive only.
public interface IParametricContent
{
    // Exact ink bounds in document space (glyph ink / stroke half-widths, excluding effects), used for
    // dirty-rect propagation and hit bounds.
    RectD ContentBoundsDoc { get; }

    // Fills the tiles overlapping request.Region with straight (non-premultiplied) RGBA at the target's
    // document depth, fully transparent outside coverage. Deterministic: identical content + scale +
    // region ⇒ identical pixels (cache correctness and golden-test stability depend on it).
    void Rasterize(in ContentRasterRequest request);
}
