using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tiles;
using Xunit;
using TextContent = Darkraise.Imaging.Text.TextContent;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class LayerCompositorTests
{
    private static RasterLayer Fill(
        uint id,
        TileStore store,
        byte b,
        byte g,
        byte r,
        byte a,
        float opacity = 1f,
        BlendMode mode = BlendMode.Normal,
        TileFormat? format = null
    )
    {
        var fmt = format ?? TileFormat.Bgra8;
        ulong v =
            fmt.Depth == PixelDepth.Unorm16
                ? (ulong)Depth16.From8(b)
                    | (ulong)Depth16.From8(g) << 16
                    | (ulong)Depth16.From8(r) << 32
                    | (ulong)Depth16.From8(a) << 48
                : (ulong)b | (ulong)g << 8 | (ulong)r << 16 | (ulong)a << 24;
        return new(
            new LayerCommon(
                new LayerId(id),
                "L",
                true,
                opacity,
                1f,
                mode,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                id
            ),
            TileSurface.CreateUniform(new SizeI(256, 256), fmt, v, store),
            new PointI(0, 0)
        );
    }

    private static DocumentRevision Rev(TileStore store, SizeI canvas, ColorDepth depth, params LayerNode[] children) =>
        DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72,
            depth,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren(children.ToImmutableArray())
        );

    private static DocumentRevision Rev(TileStore store, params LayerNode[] children) =>
        Rev(store, new SizeI(256, 256), ColorDepth.Bpc8, children);

    [Fact]
    public void OpaqueRedOverOpaqueBlue_TopWins()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var rev = Rev(store, Fill(1, store, 255, 0, 0, 255), Fill(2, store, 0, 0, 255, 255));
        var comp = new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text);
        var dst = new byte[256 * 256 * 4];
        Assert.True(comp.CompositeRootTile(rev, new TileIndex(0, 0), dst));
        Assert.Equal(0, dst[0]); // B
        Assert.Equal(255, dst[2]); // R (top layer)
        Assert.Equal(255, dst[3]); // A
    }

    [Fact]
    public void HalfOpacityWhiteOverBlack_IsMidGray()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var rev = Rev(store, Fill(1, store, 0, 0, 0, 255), Fill(2, store, 255, 255, 255, 255, 0.5f));
        var comp = new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text);
        var dst = new byte[256 * 256 * 4];
        comp.CompositeRootTile(rev, new TileIndex(0, 0), dst);
        Assert.InRange(dst[0], 127, 128);
    }

    [Fact]
    public void EmptyCanvas_ReturnsFalse()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var comp = new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text);
        Assert.False(comp.CompositeRootTile(Rev(store), new TileIndex(0, 0), new byte[256 * 256 * 4]));
    }

    // Buffer-backed, multi-tile mask AND raster color spanning a 512x512 (2x2 tile) canvas. Both
    // surfaces are touched through SurfaceWriter so every tile ref is Buffer-kind (never Uniform),
    // forcing both the compositor's own raster TileLeaseCache and MaskSampling.TileCache onto the
    // ReadTile lease path. The mask edge sits exactly on the tile boundary (x=256), so compositing
    // both canvas tiles exercises re-leasing across that boundary — a path no existing Task 10 test
    // touches, and the caller-mandated coverage gap this test closes.
    [Fact]
    public void BufferBackedMaskAcrossTileBoundary_SplitsCoverageAtTheEdge()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var canvas = new SizeI(512, 512);

        TileSurface maskSurface;
        var maskUniform = TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 0ul, store);
        using (var writer = new SurfaceWriter(maskUniform, store))
        {
            writer.GetTileSpan(new TileIndex(0, 0)).Clear(); // left tile: hidden
            writer.GetTileSpan(new TileIndex(1, 0)).Fill(255); // right tile: revealed
            maskSurface = writer.Complete(out var delta);
            delta.Dispose();
        }
        var mask = new LayerMask(
            MaskSurface.FromSurface(maskSurface),
            defaultValue: 0,
            offset: new PointI(0, 0),
            enabled: true,
            linkedToLayer: false
        );

        TileSurface colorSurface;
        var colorUniform = TileSurface.CreateUniform(canvas, TileFormat.Bgra8, 0xFF00FF00ul, store); // opaque green
        using (var writer = new SurfaceWriter(colorUniform, store))
        {
            writer.GetTileSpan(new TileIndex(0, 0)); // touch only: same pixels, now Buffer-kind
            writer.GetTileSpan(new TileIndex(1, 0));
            colorSurface = writer.Complete(out var delta);
            delta.Dispose();
        }

        var layer = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "L",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                mask,
                LayerEffectStack.Empty,
                1
            ),
            colorSurface,
            new PointI(0, 0)
        );
        var rev = Rev(store, canvas, ColorDepth.Bpc8, layer);
        var comp = new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text);

        var left = new byte[256 * 256 * 4];
        Assert.False(comp.CompositeRootTile(rev, new TileIndex(0, 0), left)); // fully masked out
        Assert.Equal(0, left[3]);

        var right = new byte[256 * 256 * 4];
        Assert.True(comp.CompositeRootTile(rev, new TileIndex(1, 0), right));
        Assert.Equal(0, right[0]); // B
        Assert.Equal(255, right[1]); // G
        Assert.Equal(255, right[3]); // A
    }

    // Bpc16 document depth end-to-end: exercises the compositor's 16-bit read/write path (the three
    // baseline tests above only ever run Bgra8).
    [Fact]
    public void Bpc16Document_OpaqueOverOpaque_WritesUshortChannels()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var bottom = Fill(1, store, 255, 0, 0, 255, format: TileFormat.Bgra16); // opaque blue
        var top = Fill(2, store, 0, 0, 255, 255, format: TileFormat.Bgra16); // opaque red
        var rev = Rev(store, new SizeI(256, 256), ColorDepth.Bpc16, bottom, top);
        var comp = new LayerCompositor(TileFormat.Bgra16, global::Darkraise.Imaging.Testing.TestEngines.Text);

        var dst = new byte[256 * 256 * 4 * 2];
        Assert.True(comp.CompositeRootTile(rev, new TileIndex(0, 0), dst));
        var px = MemoryMarshal.Cast<byte, ushort>(dst);
        Assert.Equal(0, px[0]); // B
        Assert.Equal(0, px[1]); // G
        Assert.Equal(65535, px[2]); // R (top layer wins)
        Assert.Equal(65535, px[3]); // A
    }

    // I1: dormant subtypes (TextLayer et al., LayerSubtypes.cs) render as empty content rather than
    // throwing — a visible TextLayer above an opaque raster must not change the composite.
    [Fact]
    public void VisibleDormantTextLayer_IsSkipped_RasterBelowShowsThrough()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var raster = Fill(1, store, 0, 0, 255, 255); // opaque red
        var text = new TextLayer(
            new LayerCommon(
                new LayerId(2),
                "T",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                2
            ),
            TextContent.Empty
        );
        var comp = new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text);

        var withText = new byte[256 * 256 * 4];
        Assert.True(comp.CompositeRootTile(Rev(store, raster, text), new TileIndex(0, 0), withText));

        var rasterOnly = new byte[256 * 256 * 4];
        Assert.True(comp.CompositeRootTile(Rev(store, raster), new TileIndex(0, 0), rasterOnly));

        Assert.Equal(rasterOnly, withText);
    }

    // I2: a reduced-opacity pass-through group is a distinct golden case (doc 02, Task 17) — its
    // children composite onto a copy of the backdrop, then the whole result lerps into acc by
    // groupOpacity, giving the same R-lerp semantics as a single half-opacity layer.
    [Fact]
    public void ReducedOpacityPassThroughGroup_LerpsToHalfGray()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var raster = Fill(1, store, 255, 255, 255, 255); // opaque white
        var group = new GroupLayer(
            new LayerCommon(
                new LayerId(2),
                "G",
                true,
                0.5f,
                1f,
                BlendMode.PassThrough,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                2
            ),
            ImmutableArray.Create<LayerNode>(raster)
        );
        var rev = Rev(store, Fill(3, store, 0, 0, 0, 255), group); // opaque black backdrop
        var comp = new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text);
        var dst = new byte[256 * 256 * 4];

        comp.CompositeRootTile(rev, new TileIndex(0, 0), dst);

        Assert.InRange(dst[0], 127, 128);
    }

    // I2b: a full-opacity, unmasked pass-through group must be byte-identical to compositing its
    // children directly against the same backdrop — proving plain PT recursion shares the backdrop
    // rather than isolating (the Multiply mode inside the group would differ if it didn't).
    [Fact]
    public void PlainPassThroughGroup_MatchesUngroupedComposite()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var backdrop = Fill(1, store, 128, 128, 128, 255); // mid-gray
        var multiplyRaster = Fill(2, store, 200, 200, 200, 255, mode: BlendMode.Multiply);
        var group = new GroupLayer(
            new LayerCommon(
                new LayerId(3),
                "G",
                true,
                1f,
                1f,
                BlendMode.PassThrough,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                3
            ),
            ImmutableArray.Create<LayerNode>(multiplyRaster)
        );
        var comp = new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text);

        var grouped = new byte[256 * 256 * 4];
        comp.CompositeRootTile(Rev(store, backdrop, group), new TileIndex(0, 0), grouped);

        var ungrouped = new byte[256 * 256 * 4];
        comp.CompositeRootTile(Rev(store, backdrop, multiplyRaster), new TileIndex(0, 0), ungrouped);

        Assert.Equal(ungrouped, grouped);
    }

    // I3: a non-tile-aligned offset can straddle up to 4 distinct layer tiles within one canvas tile
    // scan — exercise every TileLeaseCache slot and assert byte-exact values from each straddled tile.
    [Fact]
    public void NonAlignedOffset_StraddlesFourLeaseCacheSlots_SamplesEachTileExactly()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var canvas = new SizeI(512, 512);

        var surface = TileSurface.CreateUniform(canvas, TileFormat.Bgra8, 0ul, store);
        using (var writer = new SurfaceWriter(surface, store))
        {
            FillTile(writer.GetTileSpan(new TileIndex(0, 0)), 10, 20, 30, 255);
            FillTile(writer.GetTileSpan(new TileIndex(1, 0)), 40, 50, 60, 255);
            FillTile(writer.GetTileSpan(new TileIndex(0, 1)), 70, 80, 90, 255);
            FillTile(writer.GetTileSpan(new TileIndex(1, 1)), 100, 110, 120, 255);
            surface = writer.Complete(out var delta);
            delta.Dispose();
        }

        var layer = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "L",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                1
            ),
            surface,
            new PointI(100, 100)
        );
        var rev = Rev(store, canvas, ColorDepth.Bpc8, layer);
        var comp = new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text);

        var dst = new byte[256 * 256 * 4];
        Assert.True(comp.CompositeRootTile(rev, new TileIndex(1, 1), dst));

        AssertPixel(dst, cx: 300, cy: 300, 10, 20, 30, 255); // layer tile (0,0)
        AssertPixel(dst, cx: 400, cy: 300, 40, 50, 60, 255); // layer tile (1,0)
        AssertPixel(dst, cx: 300, cy: 400, 70, 80, 90, 255); // layer tile (0,1)
        AssertPixel(dst, cx: 400, cy: 400, 100, 110, 120, 255); // layer tile (1,1)
    }

    private static void FillTile(Span<byte> tile, byte b, byte g, byte r, byte a)
    {
        for (int i = 0; i < tile.Length; i += 4)
        {
            tile[i] = b;
            tile[i + 1] = g;
            tile[i + 2] = r;
            tile[i + 3] = a;
        }
    }

    // cx/cy are canvas coordinates within canvas tile (1,1), whose origin is (256,256).
    private static void AssertPixel(byte[] dst, int cx, int cy, byte b, byte g, byte r, byte a)
    {
        int px = cx - 256,
            py = cy - 256;
        int o = (py * 256 + px) * 4;
        Assert.Equal(b, dst[o]);
        Assert.Equal(g, dst[o + 1]);
        Assert.Equal(r, dst[o + 2]);
        Assert.Equal(a, dst[o + 3]);
    }

    private static GroupLayer Group(uint id, BlendMode mode, float opacity, LayerMask? mask, LayerNode child) =>
        new(
            new LayerCommon(
                new LayerId(id),
                "G",
                true,
                opacity,
                1f,
                mode,
                LayerLocks.None,
                false,
                mask,
                LayerEffectStack.Empty,
                id
            ),
            ImmutableArray.Create(child)
        );

    private static byte[] FirstTile(DocumentRevision revision, TileFormat format)
    {
        var tile = new byte[format.BytesPerTile];
        new LayerCompositor(format, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTile(
            revision,
            new TileIndex(0, 0),
            tile
        );
        return tile;
    }

    // Over nothing a pass-through group has no backdrop to see, so it is the same picture as an isolated one.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ReducedPassThroughGroup_OverTransparency_KeepsTheColourOfItsLayers(bool wide, bool masked)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        var depth = wide ? ColorDepth.Bpc16 : ColorDepth.Bpc8;
        var red = Fill(1, store, 0, 0, 255, 255, format: format);
        var mask = masked
            ? new LayerMask(
                MaskSurface.FromSurface(TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Alpha8, 128ul, store)),
                255,
                default,
                enabled: true,
                linkedToLayer: true
            )
            : null;
        float opacity = masked ? 1f : 0.5f;

        var passThrough = FirstTile(
            Rev(store, new SizeI(256, 256), depth, Group(2, BlendMode.PassThrough, opacity, mask, red)),
            format
        );
        var isolated = FirstTile(Rev(store, new SizeI(256, 256), depth, Group(2, BlendMode.Normal, opacity, mask, red)), format);

        if (!wide)
            Assert.Equal(new byte[] { 0, 0, 255, 128 }, passThrough[..4]);
        Assert.Equal(isolated, passThrough);
    }

    // 1/4 blue at half strength under an opaque red at half strength: the shares are those of premultiplied colour.
    [Fact]
    public void ReducedPassThroughGroup_OverASeeThroughBackdrop_MixesByAlpha()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var blue = Fill(1, store, 255, 0, 0, 51); // alpha 0.2
        var red = Fill(2, store, 0, 0, 255, 255);

        var tile = FirstTile(Rev(store, blue, Group(3, BlendMode.PassThrough, 0.5f, null, red)), TileFormat.Bgra8);

        // Alpha 0.5 * 0.2 + 0.5 * 1 = 0.6; blue 0.1 / 0.6, red 0.5 / 0.6.
        Assert.InRange(tile[0], 42, 43);
        Assert.InRange(tile[2], 212, 213);
        Assert.Equal(153, tile[3]);
    }
}
