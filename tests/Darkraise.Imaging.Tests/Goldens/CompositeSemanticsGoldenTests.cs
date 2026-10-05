using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Goldens;

// FR-DOC-03/FR-DOC-09/FR-DOC-10: pass-through-vs-isolated groups, clipping chains (including a
// clipped adjustment), and layer-mask default/unlinked/disabled behavior, replicating
// SCENES.md §Composite-semantics scenes exactly against Photoshop reference renders.
public sealed class CompositeSemanticsGoldenTests
{
    private const int Size = 256;

    [Fact]
    public void PassThroughGroup_MatchesPhotoshopReference() =>
        AssertGroupScene(BlendMode.PassThrough, "passthrough.png");

    [Fact]
    public void IsolatedGroup_MatchesPhotoshopReference() =>
        AssertGroupScene(BlendMode.Normal, "isolated.png");

    // group(PassThrough|Normal) -> source(Multiply @50%) over backdrop(Normal). A Multiply child
    // (not Normal) is required for the two exports to differ at all — see SCENES.md's rationale.
    private static void AssertGroupScene(BlendMode groupMode, string refFile)
    {
        var assets = VerificationAssets.Locate();
        var backdropBuf = Png.Decode(assets.Resolve("golden.blend-modes", "inputs/backdrop.png"));
        var sourceBuf = Png.Decode(assets.Resolve("golden.blend-modes", "inputs/source.png"));
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(Size, Size);

        var backdrop = new RasterLayer(
            GoldenSurfaces.Layer(1, "backdrop", BlendMode.Normal, 1f),
            GoldenSurfaces.FromPixelBuffer(backdropBuf, ColorDepth.Bpc8, store),
            new PointI(0, 0)
        );
        var source = new RasterLayer(
            GoldenSurfaces.Layer(2, "source", BlendMode.Multiply, 0.5f),
            GoldenSurfaces.FromPixelBuffer(sourceBuf, ColorDepth.Bpc8, store),
            new PointI(0, 0)
        );
        var group = new GroupLayer(
            GoldenSurfaces.Layer(3, "group", groupMode, 1f),
            ImmutableArray.Create<LayerNode>(source)
        );

        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(backdrop, group))
        );
        var actual = GoldenSurfaces.CompositeToBuffer(rev);
        AssertMatches(assets, actual, refFile, "passthrough-vs-isolated");
    }

    // Invert(clipped) -> clip-solid(clipped, 50%) -> base(source, right half deleted) -> backdrop.
    // base/clip-solid/invert form one clip unit (doc 02 rule 2); the right half shows the
    // untouched backdrop since base has no footprint there.
    [Fact]
    public void ClippingChain_MatchesPhotoshopReference()
    {
        var assets = VerificationAssets.Locate();
        var backdropBuf = Png.Decode(assets.Resolve("golden.blend-modes", "inputs/backdrop.png"));
        var baseBuf = Png.Decode(assets.Resolve("golden.blend-modes", "inputs/source.png"));
        for (int y = 0; y < Size; y++)
        for (int x = Size / 2; x < Size; x++)
        for (int c = 0; c < baseBuf.Channels; c++)
            baseBuf.SetSample(x, y, c, 0); // [128,0]-[256,256] deleted to transparency

        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(Size, Size);

        var backdrop = new RasterLayer(
            GoldenSurfaces.Layer(1, "backdrop", BlendMode.Normal, 1f),
            GoldenSurfaces.FromPixelBuffer(backdropBuf, ColorDepth.Bpc8, store),
            new PointI(0, 0)
        );
        var baseLayer = new RasterLayer(
            GoldenSurfaces.Layer(2, "base", BlendMode.Normal, 1f),
            GoldenSurfaces.FromPixelBuffer(baseBuf, ColorDepth.Bpc8, store),
            new PointI(0, 0)
        );
        ulong solidOrange = 0ul | (96ul << 8) | (255ul << 16) | (255ul << 24); // BGRA (255,96,0)
        var clipSolid = new RasterLayer(
            GoldenSurfaces.Layer(3, "clip-solid", BlendMode.Normal, 0.5f, clip: true),
            TileSurface.CreateUniform(size, TileFormat.Bgra8, solidOrange, store),
            new PointI(0, 0)
        );
        var invert = new AdjustmentLayer(
            GoldenSurfaces.Layer(4, "invert", BlendMode.Normal, 1f, clip: true),
            AdjustmentKind.Invert,
            new InvertParameters()
        );

        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer
                .NewRoot(size)
                .WithChildren(
                    ImmutableArray.Create<LayerNode>(backdrop, baseLayer, clipSolid, invert)
                )
        );
        var actual = GoldenSurfaces.CompositeToBuffer(rev);
        AssertMatches(assets, actual, "clipping-chain.png", "clipping-chain");
    }

    // Reveal-all mask with one painted black rectangle; the three scenes vary only the rectangle
    // position, the linked flag, and the enabled flag (SCENES.md §Masks).
    [Fact]
    public void MaskDefault_MatchesPhotoshopReference() =>
        AssertMaskScene(
            64,
            64,
            192,
            192,
            enabled: true,
            linked: true,
            "mask-default.png",
            "mask-default"
        );

    [Fact]
    public void MaskUnlinked_MatchesPhotoshopReference() =>
        AssertMaskScene(
            96,
            96,
            224,
            224,
            enabled: true,
            linked: false,
            "mask-unlinked.png",
            "mask-unlinked"
        );

    [Fact]
    public void MaskDisabled_MatchesPhotoshopReference() =>
        AssertMaskScene(
            64,
            64,
            192,
            192,
            enabled: false,
            linked: true,
            "mask-disabled.png",
            "mask-disabled"
        );

    private static void AssertMaskScene(
        int x0,
        int y0,
        int x1,
        int y1,
        bool enabled,
        bool linked,
        string refFile,
        string op
    )
    {
        var assets = VerificationAssets.Locate();
        var backdropBuf = Png.Decode(assets.Resolve("golden.blend-modes", "inputs/backdrop.png"));
        var sourceBuf = Png.Decode(assets.Resolve("golden.blend-modes", "inputs/source.png"));
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(Size, Size);

        var backdrop = new RasterLayer(
            GoldenSurfaces.Layer(1, "backdrop", BlendMode.Normal, 1f),
            GoldenSurfaces.FromPixelBuffer(backdropBuf, ColorDepth.Bpc8, store),
            new PointI(0, 0)
        );
        var mask = new LayerMask(
            PaintedMask(store, size, x0, y0, x1, y1),
            255,
            new PointI(0, 0),
            enabled,
            linked
        );
        var source = new RasterLayer(
            GoldenSurfaces.Layer(2, "source", BlendMode.Normal, 1f, mask: mask),
            GoldenSurfaces.FromPixelBuffer(sourceBuf, ColorDepth.Bpc8, store),
            new PointI(0, 0)
        );

        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer
                .NewRoot(size)
                .WithChildren(ImmutableArray.Create<LayerNode>(backdrop, source))
        );
        var actual = GoldenSurfaces.CompositeToBuffer(rev);
        AssertMatches(assets, actual, refFile, op);
    }

    // Reveal-all (255) Alpha8 surface with a black (0) rectangle painted at the given bounds.
    private static MaskSurface PaintedMask(
        TileStore store,
        SizeI size,
        int x0,
        int y0,
        int x1,
        int y1
    )
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 255ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
            span[y * Size + x] = 0;
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(result);
    }

    private static void AssertMatches(
        VerificationAssets assets,
        in PixelBuffer actual,
        string refFile,
        string op
    )
    {
        var expected = Png.Decode(assets.Resolve("golden.compositing", $"ps-ref/{refFile}"));
        var tol = assets.Tolerances.For("compositing", op, BitDepth.Eight);
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(diff.Pass, $"{refFile}: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}");
    }
}
