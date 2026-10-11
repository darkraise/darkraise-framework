using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class CompositeBelowTests
{
    [Fact]
    public void CompositeBelow_AdjustmentSeesBackdropNotItself()
    {
        var store = TileStore.CreateForTests(1L << 30);
        ulong red = 0 | 0u << 8 | 255u << 16 | 0xFF000000u;
        var bg = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "bg",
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
            TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, red, store),
            new PointI(0, 0)
        );
        var adj = new AdjustmentLayer(
            new LayerCommon(
                new LayerId(2),
                "inv",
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
            AdjustmentKind.Invert,
            new InvertParameters()
        );
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(new SizeI(256, 256)).WithChildren(ImmutableArray.Create<LayerNode>(bg, adj))
        );
        var dst = new byte[256 * 256 * 4];
        new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTileBelow(
            rev,
            new TileIndex(0, 0),
            new LayerId(2),
            dst
        );
        Assert.Equal(255, dst[2]); // sees the un-inverted red backdrop
    }

    [Fact]
    public void CompositeBelow_ClippedMemberSeesBaseContentOnly()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var baseLayer = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "base",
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
            LeftHalfOpaqueWhite(store),
            new PointI(0, 0)
        );
        var clip = R(2, store, 0, 0, 255, 255, clip: true); // red, clipped to the base
        var dst = CompositeBelow(store, new LayerId(2), baseLayer, clip);
        // The clipped stop sees U = base content only: left half opaque white, right transparent.
        Assert.Equal(255, dst[(0 * 256 + 10) * 4 + 3]); // left: opaque
        Assert.Equal(255, dst[(0 * 256 + 10) * 4 + 2]); // left: white (not the red above)
        Assert.Equal(255, dst[(0 * 256 + 10) * 4 + 1]);
        Assert.Equal(255, dst[(0 * 256 + 10) * 4]);
        Assert.Equal(0, dst[(0 * 256 + 250) * 4 + 3]); // right: outside footprint, transparent
    }

    // Parity with CompositeClipUnit's opaque-base mechanism (commit 7086150): a fractional base
    // footprint (alpha 128/255) must weight the clipped member's straight RGB the same way for a
    // below-node read as it does for the real composite. Base black @128/255, first clipped white
    // @50% opacity blended over the base treated as OPAQUE gives straight gray 0.5 (≈127-128),
    // with the base's true 128/255 alpha reapplied afterward. The old per-member alpha-clamp
    // mechanism instead left straight ≈0.666 (≈170) here — it un-premultiplied color by the
    // fractional backdrop alpha (0.751) before clamping alpha back down to 128/255, the same
    // mis-weighting the composite path had before 7086150. A second clipped member acts as the
    // stop and is excluded from U entirely (rule 1).
    [Fact]
    public void CompositeBelow_ClippedMember_FractionalBaseFootprint_WeightsColorByCoverage()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var baseBlack = R(1, store, 0, 0, 0, 128); // black, alpha 128/255 ≈ 0.5 — fractional footprint
        var clipWhiteHalf = new RasterLayer(
            new LayerCommon(
                new LayerId(2),
                "clip1",
                true,
                0.5f, // 50% opacity ⇒ coverage 0.5
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                true, // clipped to the base below
                null,
                LayerEffectStack.Empty,
                2
            ),
            TileSurface.CreateUniform(
                new SizeI(256, 256),
                TileFormat.Bgra8,
                0xFFFFFFFFul, // opaque white
                store
            ),
            new PointI(0, 0)
        );
        var stop = R(3, store, 0, 0, 255, 255, clip: true); // second clipped member — the stop, excluded from U
        var dst = CompositeBelow(store, new LayerId(3), baseBlack, clipWhiteHalf, stop);
        Assert.Equal(128, dst[3]); // U alpha stays the base's fractional footprint, unaffected by the RGB bug
        Assert.InRange(dst[0], 127, 128); // B ≈ 0.5 gray (white @0.5 over opaque-treated black base)
        Assert.InRange(dst[1], 127, 128); // G
        Assert.InRange(dst[2], 127, 128); // R
    }

    [Fact]
    public void CompositeBelow_ClippedMemberUnderInvisibleBaseIsFullyTransparent()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var baseLayer = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "base",
                false, // invisible base — hides the whole clip unit (rule 1)
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                1
            ),
            LeftHalfOpaqueWhite(store),
            new PointI(0, 0)
        );
        var clip = R(2, store, 0, 0, 255, 255, clip: true); // red, clipped to the (hidden) base
        var dst = CompositeBelow(store, new LayerId(2), baseLayer, clip);
        for (int i = 3; i < dst.Length; i += 4)
            Assert.Equal(0, dst[i]); // alpha 0 everywhere: hidden base ⇒ U is empty
    }

    [Fact]
    public void CompositeBelow_StopInsideClippedMemberGroupSeesBasePlusGroupContent()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var baseLayer = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "base",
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
            LeftHalfOpaqueWhite(store), // partial footprint: opaque left half, transparent right half
            new PointI(0, 0)
        );
        var gray = R(2, store, 128, 128, 128, 255);
        var adj = new AdjustmentLayer(
            new LayerCommon(
                new LayerId(4),
                "inv",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                4
            ),
            AdjustmentKind.Invert,
            new InvertParameters()
        );
        var clippedGroup = new GroupLayer(
            new LayerCommon(
                new LayerId(3),
                "clippedGroup",
                true,
                1f,
                1f,
                BlendMode.PassThrough,
                LayerLocks.None,
                true, // clipped to the base below
                null,
                LayerEffectStack.Empty,
                3
            ),
            ImmutableArray.Create<LayerNode>(gray, adj)
        );
        var dst = CompositeBelow(store, new LayerId(4), baseLayer, clippedGroup);
        // U = base footprint (left half only) with the gray raster composited over it. Gray is
        // opaque everywhere, so without the footprint clamp it would paint the right half opaque
        // too — the clamp must confine the descended group's content back to the base's footprint.
        Assert.Equal(128, dst[(0 * 256 + 10) * 4]); // left: B
        Assert.Equal(128, dst[(0 * 256 + 10) * 4 + 1]); // left: G
        Assert.Equal(128, dst[(0 * 256 + 10) * 4 + 2]); // left: R
        Assert.Equal(255, dst[(0 * 256 + 10) * 4 + 3]); // left: alpha follows the base's footprint
        Assert.Equal(0, dst[(0 * 256 + 250) * 4 + 3]); // right: outside footprint — clamped to transparent
    }

    // Reviewer finding: the isolated group rebuilds its own internal backdrop from a cleared
    // accumulator (DescendGroup), so its right-half coverage is transparent even though the base
    // footprint below it is opaque everywhere. The final footprint reapply must floor acc's alpha
    // at that coverage rather than overwrite it with the base's — otherwise the transparent right
    // half misreports as fully opaque.
    [Fact]
    public void CompositeBelow_StopInsideIsolatedClippedMemberGroupFloorsAlphaAtGroupCoverage()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var baseLayer = R(1, store, 0, 0, 0, 255); // fully opaque base — footprint 1 everywhere
        var content = new RasterLayer(
            new LayerCommon(
                new LayerId(2),
                "content",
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
            LeftHalfOpaqueWhite(store), // partial footprint: opaque left half, transparent right half
            new PointI(0, 0)
        );
        var adj = new AdjustmentLayer(
            new LayerCommon(
                new LayerId(4),
                "inv",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                4
            ),
            AdjustmentKind.Invert,
            new InvertParameters()
        );
        var isolatedClippedGroup = new GroupLayer(
            new LayerCommon(
                new LayerId(3),
                "isolatedClippedGroup",
                true,
                1f,
                1f,
                BlendMode.Normal, // isolated (mode != pass-through)
                LayerLocks.None,
                true, // clipped to the base below
                null,
                LayerEffectStack.Empty,
                3
            ),
            ImmutableArray.Create<LayerNode>(content, adj)
        );
        var dst = CompositeBelow(store, new LayerId(4), baseLayer, isolatedClippedGroup);
        Assert.Equal(255, dst[(0 * 256 + 10) * 4 + 3]); // left: content's own opaque coverage
        Assert.Equal(0, dst[(0 * 256 + 250) * 4 + 3]); // right: isolated group left this transparent
    }

    [Fact]
    public void CompositeBelow_InsideIsolatedGroupIgnoresOuterBackdrop()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var blue = R(1, store, 255, 0, 0, 255); // opaque blue root background
        var white = R(2, store, 255, 255, 255, 255);
        var adj = new AdjustmentLayer(
            new LayerCommon(
                new LayerId(3),
                "inv",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                3
            ),
            AdjustmentKind.Invert,
            new InvertParameters()
        );
        var group = new GroupLayer(
            new LayerCommon(
                new LayerId(4),
                "iso",
                true,
                1f,
                1f,
                BlendMode.Normal, // isolated (mode ≠ pass-through)
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                4
            ),
            ImmutableArray.Create<LayerNode>(white, adj)
        );
        var dst = CompositeBelow(store, new LayerId(3), blue, group);
        // Group is isolated: the stop sees only the group-internal backdrop (white), not the blue.
        Assert.Equal(255, dst[0]); // B
        Assert.Equal(255, dst[1]); // G ⇒ white, not blue (blue would be G=0)
        Assert.Equal(255, dst[2]); // R ⇒ white, not blue (blue would be R=0)
        Assert.Equal(255, dst[3]); // A
    }

    [Fact]
    public void CompositeBelow_UnknownStopThrowsTypedException()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var bg = R(1, store, 0, 0, 255, 255);
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(new SizeI(256, 256)).WithChildren(ImmutableArray.Create<LayerNode>(bg))
        );
        var dst = new byte[256 * 256 * 4];
        var ex = Assert.Throws<InvalidLayerOperationException>(() =>
            new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTileBelow(
                rev,
                new TileIndex(0, 0),
                new LayerId(99),
                dst
            )
        );
        Assert.Equal(LayerOperationError.UnknownLayer, ex.Reason);
    }

    [Fact]
    public void CompositeSampler_BelowNodeSeam_MatchesDirectCompositorRender()
    {
        var store = TileStore.CreateForTests(1L << 30);
        ulong red = 0 | 0u << 8 | 255u << 16 | 0xFF000000u;
        var bg = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "bg",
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
            TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, red, store),
            new PointI(0, 0)
        );
        var adj = new AdjustmentLayer(
            new LayerCommon(
                new LayerId(2),
                "inv",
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
            AdjustmentKind.Invert,
            new InvertParameters()
        );
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(new SizeI(256, 256)).WithChildren(ImmutableArray.Create<LayerNode>(bg, adj))
        );

        var sampler = new CompositeSampler(
            new Compositor(new LayerTreeCompositeProvider(global::Darkraise.Imaging.Testing.TestEngines.Text), store),
            global::Darkraise.Imaging.Testing.TestEngines.Text
        );
        using var lease = sampler.ReadCompositeRegion(
            rev,
            sampler.TakeStamp(),
            new RectI(0, 0, 4, 4),
            belowNode: NodeId.FromLayer(new LayerId(2)),
            ct: TestContext.Current.CancellationToken
        );
        Assert.Equal(255, lease.Pixels[2]); // sees the un-inverted red backdrop

        var directTile = new byte[256 * 256 * 4];
        new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTileBelow(
            rev,
            new TileIndex(0, 0),
            new LayerId(2),
            directTile
        );
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
        for (int c = 0; c < 4; c++)
            Assert.Equal(directTile[(y * 256 + x) * 4 + c], lease.Pixels[(y * 4 + x) * 4 + c]);
    }

    private static byte[] CompositeBelow(TileStore store, LayerId stopBefore, params LayerNode[] children)
    {
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(new SizeI(256, 256)).WithChildren(children.ToImmutableArray())
        );
        var dst = new byte[256 * 256 * 4];
        new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTileBelow(
            rev,
            new TileIndex(0, 0),
            stopBefore,
            dst
        );
        return dst;
    }

    private static RasterLayer R(
        uint id,
        TileStore store,
        byte b,
        byte g,
        byte r,
        byte a,
        BlendMode mode = BlendMode.Normal,
        bool clip = false
    ) =>
        new(
            new LayerCommon(new LayerId(id), "L", true, 1f, 1f, mode, LayerLocks.None, clip, null, LayerEffectStack.Empty, id),
            TileSurface.CreateUniform(
                new SizeI(256, 256),
                TileFormat.Bgra8,
                (ulong)b | (ulong)g << 8 | (ulong)r << 16 | (ulong)a << 24,
                store
            ),
            new PointI(0, 0)
        );

    private static TileSurface LeftHalfOpaqueWhite(TileStore store)
    {
        var s = TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, 0ul, store);
        using var w = new SurfaceWriter(s, store);
        var span = w.GetTileSpan(new TileIndex(0, 0));
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 128; x++)
        {
            int o = (y * 256 + x) * 4;
            span[o] = span[o + 1] = span[o + 2] = span[o + 3] = 255;
        }
        var res = w.Complete(out var d);
        d.Dispose();
        return res;
    }
}
