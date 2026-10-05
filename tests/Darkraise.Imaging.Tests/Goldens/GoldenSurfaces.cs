using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Tests.Goldens;

// Test-only bridge between the Verification.Core PixelBuffer/PNG world and the engine's tile
// surfaces/documents, shared by the blend-mode, composite-semantics, and curves golden suites
// (Task 23). Not part of the shipping engine — internal to this test assembly.
internal static class GoldenSurfaces
{
    /// <summary>
    /// Builds an opaque-BGRA <see cref="TileSurface"/> at <paramref name="depth"/> from a decoded
    /// PNG buffer, widening 8-bit source samples to 16-bit via <see cref="DepthMath.Expand8To16"/>
    /// when the target document is 16-bit (doc 03 depth rule).
    /// </summary>
    internal static TileSurface FromPixelBuffer(PixelBuffer buf, ColorDepth depth, TileStore store)
    {
        var format = DepthMath.ToTileFormat(depth, TileChannels.Bgra);
        var size = new SizeI(buf.Width, buf.Height);
        var surface = TileSurface.CreateUniform(size, format, 0ul, store);
        bool wide = depth == ColorDepth.Bpc16;
        using var writer = new SurfaceWriter(surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            var span16 = wide ? MemoryMarshal.Cast<byte, ushort>(span) : default;
            int baseX = tx * TileFormat.TileSize,
                baseY = ty * TileFormat.TileSize;
            for (int py = 0; py < TileFormat.TileSize; py++)
            for (int px = 0; px < TileFormat.TileSize; px++)
            {
                int x = baseX + px,
                    y = baseY + py;
                if (x >= buf.Width || y >= buf.Height)
                    continue; // outside the source image: leave the tile transparent
                int i = py * TileFormat.TileSize + px;
                int r = SampleChannel(buf, x, y, 0, wide);
                int g = SampleChannel(buf, x, y, 1, wide);
                int b = SampleChannel(buf, x, y, 2, wide);
                int a = buf.Channels > 3 ? SampleChannel(buf, x, y, 3, wide) : (wide ? 65535 : 255);
                if (wide)
                {
                    span16[i * 4] = (ushort)b;
                    span16[i * 4 + 1] = (ushort)g;
                    span16[i * 4 + 2] = (ushort)r;
                    span16[i * 4 + 3] = (ushort)a;
                }
                else
                {
                    span[i * 4] = (byte)b;
                    span[i * 4 + 1] = (byte)g;
                    span[i * 4 + 2] = (byte)r;
                    span[i * 4 + 3] = (byte)a;
                }
            }
        }
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return result;
    }

    // Widens 8-bit sources for a 16-bit target exactly (v*257, doc 03); reduces the reverse
    // combination for completeness even though the golden inputs never require it.
    private static int SampleChannel(in PixelBuffer buf, int x, int y, int channel, bool wide)
    {
        int v = buf.SampleAt(x, y, channel);
        if (wide && buf.Depth == BitDepth.Eight)
            return DepthMath.Expand8To16((byte)v);
        if (!wide && buf.Depth == BitDepth.Sixteen)
            return DepthMath.Reduce16To8((ushort)v);
        return v;
    }

    /// <summary>A single <see cref="LayerCommon"/> shared by every golden scene builder.</summary>
    internal static LayerCommon Layer(
        uint id,
        string name,
        BlendMode mode,
        float opacity,
        bool clip = false,
        LayerMask? mask = null
    ) =>
        new(
            new LayerId(id),
            name,
            true,
            opacity,
            1f,
            mode,
            LayerLocks.None,
            clip,
            mask,
            LayerEffectStack.Empty,
            id
        );

    /// <summary>Two-layer document: <paramref name="backdrop"/> (Normal) under <paramref name="source"/>
    /// at <paramref name="mode"/> — the blend-mode golden scene (SCENES.md §Blend-mode scenes).</summary>
    internal static DocumentRevision TwoLayer(
        PixelBuffer backdrop,
        PixelBuffer source,
        BlendMode mode,
        ColorDepth depth,
        TileStore store
    )
    {
        var size = new SizeI(backdrop.Width, backdrop.Height);
        var backdropLayer = new RasterLayer(
            Layer(1, "backdrop", BlendMode.Normal, 1f),
            FromPixelBuffer(backdrop, depth, store),
            new PointI(0, 0)
        );
        var sourceLayer = new RasterLayer(
            Layer(2, "source", mode, 1f),
            FromPixelBuffer(source, depth, store),
            new PointI(0, 0)
        );
        return DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            depth,
            ColorProfileId.SRgb,
            GroupLayer
                .NewRoot(size)
                .WithChildren(ImmutableArray.Create<LayerNode>(backdropLayer, sourceLayer))
        );
    }

    /// <summary>Flattens the whole document into an RGBA <see cref="PixelBuffer"/> at the
    /// document's own depth, tile by tile, via <see cref="LayerCompositor.CompositeRootTile"/>.</summary>
    internal static PixelBuffer CompositeToBuffer(DocumentRevision rev)
    {
        var compositor = new LayerCompositor(rev.Format);
        bool wide = rev.Format.Depth == PixelDepth.Unorm16;
        var buffer = PixelBuffer.Allocate(
            rev.CanvasSize.Width,
            rev.CanvasSize.Height,
            4,
            wide ? BitDepth.Sixteen : BitDepth.Eight
        );
        var (tilesX, tilesY) = TileMath.TileCount(rev.CanvasSize);
        var tile = new byte[rev.Format.BytesPerTile];
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            Array.Clear(tile);
            compositor.CompositeRootTile(rev, new TileIndex(tx, ty), tile);
            var tile16 = wide ? MemoryMarshal.Cast<byte, ushort>(tile) : default;
            int baseX = tx * TileFormat.TileSize,
                baseY = ty * TileFormat.TileSize;
            for (int py = 0; py < TileFormat.TileSize; py++)
            for (int px = 0; px < TileFormat.TileSize; px++)
            {
                int x = baseX + px,
                    y = baseY + py;
                if (x >= buffer.Width || y >= buffer.Height)
                    continue;
                int i = py * TileFormat.TileSize + px;
                if (wide)
                {
                    buffer.SetSample(x, y, 0, tile16[i * 4 + 2]); // R
                    buffer.SetSample(x, y, 1, tile16[i * 4 + 1]); // G
                    buffer.SetSample(x, y, 2, tile16[i * 4]); // B
                    buffer.SetSample(x, y, 3, tile16[i * 4 + 3]); // A
                }
                else
                {
                    buffer.SetSample(x, y, 0, tile[i * 4 + 2]);
                    buffer.SetSample(x, y, 1, tile[i * 4 + 1]);
                    buffer.SetSample(x, y, 2, tile[i * 4]);
                    buffer.SetSample(x, y, 3, tile[i * 4 + 3]);
                }
            }
        }
        return buffer;
    }
}
