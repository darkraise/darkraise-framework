using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class MergeCommandsTests
{
    [Fact]
    public async Task MergeDown_IsPixelIdenticalToPreMergeComposite()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            ct
        );
        var bg = doc.CurrentRevision.Root.Children[0].Id;
        RasterLayer Top(LayerId id) =>
            new(
                new LayerCommon(
                    id,
                    "top",
                    true,
                    0.5f,
                    1f,
                    BlendMode.Multiply,
                    LayerLocks.None,
                    false,
                    null,
                    LayerEffectStack.Empty,
                    0
                ),
                TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, 0xFF00FF00u),
                new PointI(0, 0)
            ); // storeless overload
        await doc.ExecuteAsync(new AddLayerCommand(Top(new LayerId(30)), new LayerInsertion(bg, InsertRelation.Above)), null, ct);

        var before = new byte[256 * 256 * 4];
        new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTile(
            doc.CurrentRevision,
            new TileIndex(0, 0),
            before
        );

        await doc.ExecuteAsync(new MergeDownCommand(new LayerId(30)), null, ct);
        Assert.Single(doc.CurrentRevision.Root.Children); // pair merged into one

        var after = new byte[256 * 256 * 4];
        new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTile(
            doc.CurrentRevision,
            new TileIndex(0, 0),
            after
        );
        Assert.Equal(before, after); // pixel-identical (FR-DOC-15 AC)
    }

    [Fact]
    public async Task Rasterize_Adjustment_Rejected()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var adj = new AdjustmentLayer(
            new LayerCommon(
                new LayerId(40),
                "inv",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            AdjustmentKind.Invert,
            new InvertParameters()
        );
        await doc.ExecuteAsync(new AddLayerCommand(adj, LayerInsertion.AboveTop), null, ct);
        var r = await doc.ExecuteAsync(new RasterizeLayerCommand(new LayerId(40)), null, ct);
        Assert.Equal(nameof(LayerOperationError.RasterizeUnsupported), r.Failure!.Code);
    }

    [Fact]
    public async Task Flatten_ComposesVisibleLayerOverOpaqueWhite()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            ct
        );
        var bg = doc.CurrentRevision.Root.Children[0].Id;

        // Straight BGRA8, little-endian packed: B=0, G=0, R=255, A=128 (storeless uniform).
        uint value = (128u << 24) | (255u << 16) | (0u << 8) | 0u;
        var raster = new RasterLayer(
            new LayerCommon(
                new LayerId(30),
                "red",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            TileSurface.CreateUniform(new SizeI(64, 64), TileFormat.Bgra8, value),
            new PointI(0, 0)
        );
        await doc.ExecuteAsync(new AddLayerCommand(raster, new LayerInsertion(bg, InsertRelation.Above)), null, ct);

        await doc.ExecuteAsync(new FlattenCommand(), null, ct);

        Assert.Single(doc.CurrentRevision.Root.Children);
        var flattened = Assert.IsType<RasterLayer>(doc.CurrentRevision.Root.Children[0]);
        using var lease = flattened.Surface.ReadTile(new TileIndex(0, 0));
        var p = lease.Pixels;
        // Straight red 255 at alpha 128 over opaque white: R stays 255 (already max);
        // B moves from 0 toward white, landing at 127 (round-half-up quantization); A becomes opaque.
        Assert.Equal(255, p[2]); // R
        Assert.InRange((int)p[0], 126, 128); // B
        Assert.Equal(255, p[3]); // A
    }

    [Fact]
    public async Task MergeVisible_KeepsInvisibleLayer_MergesVisiblePairIntoOne()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            ct
        );
        var bg = doc.CurrentRevision.Root.Children[0].Id; // visible, transparent

        var invisible = new RasterLayer(
            new LayerCommon(
                new LayerId(30),
                "hidden",
                false,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            TileSurface.CreateUniform(new SizeI(64, 64), TileFormat.Bgra8, 0xFFFFFFFFu),
            new PointI(0, 0)
        );
        await doc.ExecuteAsync(new AddLayerCommand(invisible, new LayerInsertion(bg, InsertRelation.Above)), null, ct);

        // Painted only in the top-left 32x32 quadrant so the opposite canvas corner stays transparent.
        var painted = new RasterLayer(
            new LayerCommon(
                new LayerId(31),
                "paint",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            TileSurface.CreateUniform(new SizeI(32, 32), TileFormat.Bgra8, 0xFFFFFFFFu),
            new PointI(0, 0)
        );
        await doc.ExecuteAsync(new AddLayerCommand(painted, new LayerInsertion(invisible.Id, InsertRelation.Above)), null, ct);

        await doc.ExecuteAsync(new MergeVisibleCommand(), null, ct);

        var children = doc.CurrentRevision.Root.Children;
        Assert.Equal(2, children.Length);
        var kept = Assert.IsType<RasterLayer>(children[0]);
        Assert.False(kept.IsVisible);
        Assert.Equal(new LayerId(30), kept.Id);
        var merged = Assert.IsType<RasterLayer>(children[1]);
        Assert.True(merged.IsVisible);
        Assert.Equal("Merged", merged.Name);

        using var lease = merged.Surface.ReadTile(new TileIndex(0, 0));
        int cornerAlphaOffset = (63 * TileFormat.TileSize + 63) * 4 + 3; // canvas corner (63,63)
        Assert.Equal(0, lease.Pixels[cornerAlphaOffset]);
    }
}
