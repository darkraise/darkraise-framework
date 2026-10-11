using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class AdjustmentCompositeTests
{
    [Fact]
    public void InvertAdjustment_OverGray_InvertsBackdrop()
    {
        var store = TileStore.CreateForTests(1L << 30);
        ulong gray = 100 | 100u << 8 | 100u << 16 | 0xFF000000u;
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
            TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, gray, store),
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
        new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTile(
            rev,
            new TileIndex(0, 0),
            dst
        );
        Assert.Equal(155, dst[0]); // 255 − 100
    }

    [Fact]
    public void MaskedAdjustment_ZeroCoverage_LeavesBackdrop()
    {
        var store = TileStore.CreateForTests(1L << 30);
        ulong gray = 100 | 100u << 8 | 100u << 16 | 0xFF000000u;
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
            TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, gray, store),
            new PointI(0, 0)
        );
        var mask = new LayerMask(MaskSurface.CreateUniform(new SizeI(256, 256), 0), 0, new PointI(0, 0), true, true);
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
                mask,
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
        new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTile(
            rev,
            new TileIndex(0, 0),
            dst
        );
        Assert.Equal(100, dst[0]); // masked out → backdrop unchanged
    }

    // Photoshop adjustments never change backdrop coverage: over a semi-transparent backdrop, the
    // output alpha must equal the backdrop's alpha exactly, not blend toward opaque.
    [Fact]
    public void SemiTransparentBackdrop_InvertAdjustment_PreservesBackdropAlpha()
    {
        var store = TileStore.CreateForTests(1L << 30);
        ulong grayHalfAlpha = 100 | 100u << 8 | 100u << 16 | 128u << 24;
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
            TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, grayHalfAlpha, store),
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
        new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTile(
            rev,
            new TileIndex(0, 0),
            dst
        );
        Assert.Equal(155, dst[0]); // B: 255 − 100
        Assert.Equal(128, dst[3]); // A: unchanged — adjustments never change backdrop coverage
    }

    // The decision task 6 rests on (doc 02 §Layer masks): AddAdjustmentLayerCommand now gives every new
    // adjustment layer an eager uniform-255 mask instead of none. That is only safe if composite genuinely
    // cannot tell the two apart — ApplyAdjustment's `a.Mask is null ? null : new MaskSampling.TileCache(...)`
    // fast path is bypassed once a mask exists, but MaskSampling resolves a uniform-255 tile to the same
    // coverage byte (255) the null branch assumes (`?? 255`), so the two paths must produce identical
    // pixels, not merely matching values at one probed offset. This is the actual proof; the fixed-value
    // assertions above are only the regression net.
    [Fact]
    public void RevealAllMask_CompositesIdenticallyToNoMask()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(256, 256);
        ulong distinctColor = 60 | 130u << 8 | 200u << 16 | 0xFF000000u; // B/G/R all different: a channel mixup would show

        byte[] Composite(LayerMask? mask)
        {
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
                TileSurface.CreateUniform(size, TileFormat.Bgra8, distinctColor, store),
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
                    mask,
                    LayerEffectStack.Empty,
                    2
                ),
                AdjustmentKind.Invert,
                new InvertParameters()
            );
            var rev = DocumentRevision.CreateInitial(
                new RevisionId(0),
                size,
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(bg, adj))
            );
            var dst = new byte[256 * 256 * 4];
            new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTile(
                rev,
                new TileIndex(0, 0),
                dst
            );
            return dst;
        }

        var withNoMask = Composite(null);
        var revealAll = new LayerMask(MaskSurface.CreateUniform(size, 255), 255, new PointI(0, 0), true, true);
        var withRevealAllMask = Composite(revealAll);

        Assert.Equal(withNoMask, withRevealAllMask);
    }
}
