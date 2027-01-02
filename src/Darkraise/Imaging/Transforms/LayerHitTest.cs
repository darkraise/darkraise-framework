using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms;

// Auto-select query for the Move tool (doc 08 §Move tool, FR-XFRM-09): the topmost leaf layer the document
// point hits. A raster is hit when its CONTENT alpha there meets the threshold; a text/shape carrier — which
// renders post-T6 — is hit when the point falls inside its document-space ink BOUNDS. Top-down early-out —
// the first hit wins, so a stack is probed from the visually front-most layer backward.
public static class LayerHitTest
{
    public static LayerId? TopmostAt(DocumentRevision revision, PointD documentPoint, ITextBackend? text, byte alphaThreshold = 1)
    {
        ArgumentNullException.ThrowIfNull(revision);
        // Document point maps to the integer canvas pixel that contains it (floor); a sub-pixel point
        // is inside the pixel cell it falls in.
        int cx = (int)Math.Floor(documentPoint.X);
        int cy = (int)Math.Floor(documentPoint.Y);
        bool is16 = revision.Format.Depth == PixelDepth.Unorm16;
        return HitChildren(revision.Root.Children, documentPoint, cx, cy, alphaThreshold, is16, revision.Ppi, text);
    }

    // Children are stored bottom→top (LayerCompositor convention), so the visually topmost is the last
    // element: iterate in reverse to probe front-to-back and return on the first hit.
    private static LayerId? HitChildren(
        System.Collections.Immutable.ImmutableArray<LayerNode> children,
        PointD point,
        int cx,
        int cy,
        byte threshold,
        bool is16,
        double ppi,
        ITextBackend? text
    )
    {
        for (int i = children.Length - 1; i >= 0; i--)
        {
            if (TreeOps.IsCutToNothing(children, i))
                continue;
            var hit = HitNode(children[i], point, cx, cy, threshold, is16, ppi, text);
            if (hit is not null)
                return hit;
        }
        return null;
    }

    private static LayerId? HitNode(
        LayerNode node,
        PointD point,
        int cx,
        int cy,
        byte threshold,
        bool is16,
        double ppi,
        ITextBackend? text
    )
    {
        // Invisible content contributes nothing to the composite, so it is not selectable (rule 1). A
        // zero-opacity layer is likewise invisible. A hidden group prunes all of its children.
        if (!node.IsVisible || node.Opacity <= 0f)
            return null;
        switch (node)
        {
            case GroupLayer g:
                return HitChildren(g.Children, point, cx, cy, threshold, is16, ppi, text);
            case RasterLayer r:
                return ContentAlphaAt(r, cx, cy, is16) >= threshold ? r.Id : null;
            // Text/shape carriers render post-T6, so auto-select must pick them. v1 approximation: hit by
            // document-space INK BOUNDS rather than per-pixel glyph/geometry alpha (an alpha-exact hit would
            // need a rasterization this single-tile pick loop deliberately avoids). Placed/fill/live-filter
            // carriers have no ink bounds and stay unpickable.
            default:
                return TransformGeometry.ParametricInkBounds(node, ppi, text) is { } ink && ContainsPoint(ink, point)
                    ? node.Id
                    : null;
        }
    }

    private static bool ContainsPoint(RectD r, PointD p) =>
        p.X >= r.X && p.X < r.X + r.Width && p.Y >= r.Y && p.Y < r.Y + r.Height;

    // Reads one canvas pixel's straight-alpha from a raster surface, honoring the integer Offset. The
    // uniform-tile fast path avoids a lease; otherwise exactly one tile is leased for the probe.
    private static int ContentAlphaAt(RasterLayer r, int cx, int cy, bool is16)
    {
        const int T = TileFormat.TileSize;
        int lx = cx - r.Offset.X,
            ly = cy - r.Offset.Y;
        var s = r.Surface;
        if (lx < 0 || ly < 0 || lx >= s.Size.Width || ly >= s.Size.Height)
            return 0; // outside the layer footprint is transparent
        var idx = new TileIndex(lx / T, ly / T);
        if (s.TryGetUniform(idx, out ulong u))
            return is16 ? (int)((u >> 48) & 0xFFFF) : (int)((u >> 24) & 0xFF);
        int inner = (ly % T) * T + (lx % T);
        using var lease = s.ReadTile(idx);
        if (is16)
            return MemoryMarshal.Cast<byte, ushort>(lease.Pixels)[inner * 4 + 3];
        return lease.Pixels[inner * 4 + 3];
    }
}
