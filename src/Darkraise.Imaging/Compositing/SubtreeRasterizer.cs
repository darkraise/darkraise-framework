using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Compositing;

internal static class SubtreeRasterizer
{
    public static TileSurface Render(
        ImmutableArray<LayerNode> nodes,
        CommandContext ctx,
        bool opaqueWhite
    )
    {
        var template = ctx.Revision;
        var store = ctx.Store;
        // A scratch revision is the only way to hand LayerCompositor a tree — its ctor addrefs
        // every node's surfaces/masks (the SAME objects the live tree already owns), so it must be
        // released here rather than left to Document.ExecuteAsync (which only tracks ctx.With
        // revisions), or every merge leaks the merged-away layers' buffers.
        var scratchRev = DocumentRevision.CreateInitial(
            new RevisionId(-1),
            template.CanvasSize,
            template.Ppi,
            template.Depth,
            template.Profile,
            GroupLayer.NewRoot(template.CanvasSize).WithChildren(nodes)
        );
        try
        {
            var comp = new LayerCompositor(template.Format);
            var surface = TileSurface.CreateUniform(
                template.CanvasSize,
                template.Format,
                0ul,
                store
            );
            using var writer = new SurfaceWriter(surface, store);
            int tx = surface.TilesX,
                ty = surface.TilesY;
            for (int y = 0; y < ty; y++)
            for (int x = 0; x < tx; x++)
            {
                var idx = new TileIndex(x, y);
                var span = writer.GetTileSpan(idx);
                bool any = comp.CompositeRootTile(scratchRev, idx, span);
                if (opaqueWhite)
                    OverWhite(span, template.Format); // a fully-transparent tile still turns white
                else if (!any)
                    writer.SetUniform(idx, 0ul); // dedupe an empty tile back to the canonical uniform
            }
            var result = writer.Complete(out var delta);
            // The merged surface is adopted by a revision created LATER in this same command, so its
            // newly-written After tiles must ride that command's deferred ownership handoff (do NOT
            // drop them here). Record the delta so Document.FinalizeDeltas releases the writer refs
            // after the publish decision; the fresh-surface Before pre-images are all uniform.
            ctx.RecordDelta(delta);
            return result;
        }
        finally
        {
            scratchRev.Release();
        }
    }

    // Straight-alpha composite onto opaque white (doc 02 §Flatten): c' = c·a + max·(1−a), a' = max.
    private static void OverWhite(Span<byte> tile, TileFormat fmt)
    {
        const int PixelCount = TileFormat.TileSize * TileFormat.TileSize;
        if (fmt.Depth == PixelDepth.Unorm16)
        {
            var px = MemoryMarshal.Cast<byte, ushort>(tile);
            for (int i = 0; i < PixelCount; i++)
            {
                int o = i * 4;
                float a = Depth16.ToUnit(px[o + 3]);
                px[o] = OverChannel16(px[o], a);
                px[o + 1] = OverChannel16(px[o + 1], a);
                px[o + 2] = OverChannel16(px[o + 2], a);
                px[o + 3] = Depth16.MaxValue;
            }
        }
        else
        {
            for (int i = 0; i < PixelCount; i++)
            {
                int o = i * 4;
                float a = Depth8.ToUnit(tile[o + 3]);
                tile[o] = OverChannel8(tile[o], a);
                tile[o + 1] = OverChannel8(tile[o + 1], a);
                tile[o + 2] = OverChannel8(tile[o + 2], a);
                tile[o + 3] = Depth8.MaxValue;
            }
        }
    }

    private static byte OverChannel8(byte c, float a) =>
        Depth8.FromUnit(Depth8.ToUnit(c) * a + (1f - a));

    private static ushort OverChannel16(ushort c, float a) =>
        Depth16.FromUnit(Depth16.ToUnit(c) * a + (1f - a));
}
