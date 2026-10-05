using System.Collections.Immutable;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class GroupClipTests
{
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
            new LayerCommon(
                new LayerId(id),
                "L",
                true,
                1f,
                1f,
                mode,
                LayerLocks.None,
                clip,
                null,
                LayerEffectStack.Empty,
                id
            ),
            TileSurface.CreateUniform(
                new SizeI(256, 256),
                TileFormat.Bgra8,
                (ulong)b | (ulong)g << 8 | (ulong)r << 16 | (ulong)a << 24,
                store
            ),
            new PointI(0, 0)
        );

    private static byte[] Composite(TileStore store, params LayerNode[] children)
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
        new LayerCompositor(TileFormat.Bgra8).CompositeRootTile(rev, new TileIndex(0, 0), dst);
        return dst;
    }

    [Fact]
    public void IsolatedGroup_HalfOpacity_BlendsAsUnit()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var inner = new GroupLayer(
            new LayerCommon(
                new LayerId(9),
                "G",
                true,
                0.5f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                9
            ),
            ImmutableArray.Create<LayerNode>(R(2, store, 255, 255, 255, 255))
        );
        var dst = Composite(store, R(1, store, 0, 0, 0, 255), inner); // white group @50% over black
        Assert.InRange(dst[0], 127, 128);
    }

    // Base covers only the left half; the clipped red layer must be limited to that footprint —
    // transparent on the right, and opaque (fully covering the white base) on the left.
    // Containment, and more than a compositing detail: CompositeClipUnit reassigns the unit's alpha
    // from the base's own footprint AFTER the clipped layers have blended, so clipped ink can never
    // reach a pixel the base does not cover. Dirty-region marking for moving and duplicating a layer
    // bounds itself by the BASE's footprint on the strength of this. Turn the reassignment into a
    // blend or a union and those marks silently under-cover, leaving stale ink on screen.
    [Fact]
    public void ClippedLayer_LimitedToBaseFootprint()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var half = new RasterLayer(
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
        var clip = R(2, store, 0, 0, 255, 255, clip: true); // red, clipped to base
        var dst = Composite(store, half, clip);
        Assert.Equal(0, dst[(0 * 256 + 250) * 4 + 3]); // right half: no base footprint, stays transparent
        Assert.Equal(255, dst[(0 * 256 + 10) * 4 + 3]); // left half: opaque (red over opaque white)
        Assert.Equal(255, dst[(0 * 256 + 10) * 4 + 2]); // left half: red fully covers white
    }

    // A fractional base footprint (base alpha ~0.5) exercises rule-2's premultiply weighting: a
    // clipped Normal white at 50% coverage must resolve to straight 0.5 gray carried at the base's
    // own alpha (premultiplied contribution 0.25), not the ~0.665 straight the old alpha-only clamp
    // left behind (it un-premultiplied by the larger pre-clamp alpha, then slammed alpha back down).
    [Fact]
    public void ClippedLayer_FractionalBaseFootprint_WeightsColorByCoverage()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var baseBlack = R(1, store, 0, 0, 0, 128); // black, alpha 128/255 ≈ 0.5 — fractional footprint
        var clipWhite = new RasterLayer(
            new LayerCommon(
                new LayerId(2),
                "clip",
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
        var dst = Composite(store, baseBlack, clipWhite);
        Assert.Equal(128, dst[3]); // unit alpha stays the base footprint
        Assert.InRange(dst[0], 127, 128); // B ≈ 0.5 gray (white @0.5 over opaque-treated black base)
        Assert.InRange(dst[1], 127, 128); // G
        Assert.InRange(dst[2], 127, 128); // R
    }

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
