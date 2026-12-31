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

    private const uint White = 0xFFFFFFFFu;
    private const uint Red = 0xFFFF0000u;
    private const uint Blue = 0xFF0000FFu;

    private static RasterLayer Solid(uint id, string name, uint bgra, bool visible = true, bool clips = false, int width = 64) =>
        new(
            new LayerCommon(
                new LayerId(id),
                name,
                visible,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                clips,
                null,
                LayerEffectStack.Empty,
                0
            ),
            TileSurface.CreateUniform(new SizeI(width, 64), TileFormat.Bgra8, bgra),
            new PointI(0, 0)
        );

    // A white background, then the given layers from below to above.
    private static async Task<Document> DocWith(EngineRuntime e, params RasterLayer[] layers)
    {
        var ct = TestContext.Current.CancellationToken;
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        foreach (var layer in layers)
            Assert.True((await doc.ExecuteAsync(new AddLayerCommand(layer, LayerInsertion.AboveTop), null, ct)).Succeeded);
        return doc;
    }

    private static byte[] CompositeTile(Document doc)
    {
        var tile = new byte[256 * 256 * 4];
        new LayerCompositor(TileFormat.Bgra8, global::Darkraise.Imaging.Testing.TestEngines.Text).CompositeRootTile(
            doc.CurrentRevision,
            new TileIndex(0, 0),
            tile
        );
        return tile;
    }

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    [Theory]
    [InlineData("visible")]
    [InlineData("flatten")]
    [InlineData("arrange")]
    public async Task ALayerClippedToAHiddenBase_StaysHidden(string how)
    {
        await using var e = NewEngine();
        var doc = await DocWith(e, Solid(30, "base", Blue, visible: false), Solid(31, "clipped", Red, clips: true));
        var before = CompositeTile(doc);

        DocumentCommand command = how switch
        {
            "visible" => new MergeVisibleCommand(),
            "flatten" => new FlattenCommand(),
            _ => new ArrangeSlicesCommand(new SizeI(64, 64), new Dictionary<SliceId, PointI>()),
        };
        if (how == "arrange")
            await doc.ExecuteAsync(
                new AddSliceCommand(new Slice(new SliceId(1), "all", new RectI(0, 0, 64, 64))),
                null,
                TestContext.Current.CancellationToken
            );
        var result = await doc.ExecuteAsync(command, null, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(before, CompositeTile(doc));
    }

    [Fact]
    public async Task MergeVisible_KeepsAHiddenBaseWithTheLayersClippedToIt()
    {
        await using var e = NewEngine();
        var doc = await DocWith(e, Solid(30, "base", Blue, visible: false), Solid(31, "clipped", Red, clips: true));

        await doc.ExecuteAsync(new MergeVisibleCommand(), null, TestContext.Current.CancellationToken);

        Assert.Equal(["base", "clipped", "Merged"], doc.CurrentRevision.Root.Children.Select(c => c.Name));
        Assert.True(doc.CurrentRevision.Root.Children[1].ClipsToBelow);
    }

    [Fact]
    public async Task MergeDown_OfTwoLayersClippedToOneBase_StaysClipped()
    {
        await using var e = NewEngine();
        var doc = await DocWith(
            e,
            Solid(30, "base", Blue, width: 32),
            Solid(31, "low", Red, clips: true),
            Solid(32, "top", 0xFF00FF00u, clips: true)
        );
        var before = CompositeTile(doc);

        await doc.ExecuteAsync(new MergeDownCommand(new LayerId(32)), null, TestContext.Current.CancellationToken);

        Assert.Equal(3, doc.CurrentRevision.Root.Children.Length);
        Assert.Equal(before, CompositeTile(doc));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task MergeDown_WithAHiddenLayer_IsRefused(bool lowVisible, bool topVisible)
    {
        await using var e = NewEngine();
        var doc = await DocWith(e, Solid(30, "low", Blue, lowVisible), Solid(31, "top", Red, topVisible));

        var result = await doc.ExecuteAsync(new MergeDownCommand(new LayerId(31)), null, TestContext.Current.CancellationToken);

        Assert.Equal(nameof(LayerOperationError.MergeTargetNotBakeable), result.Failure?.Code);
        Assert.Equal(3, doc.CurrentRevision.Root.Children.Length);
    }

    [Fact]
    public async Task MergeDown_OntoALayerClippedToAnotherBase_IsRefused()
    {
        await using var e = NewEngine();
        var doc = await DocWith(
            e,
            Solid(30, "base", Blue, width: 32),
            Solid(31, "clipped", Red, clips: true),
            Solid(32, "top", White)
        );

        var result = await doc.ExecuteAsync(new MergeDownCommand(new LayerId(32)), null, TestContext.Current.CancellationToken);

        Assert.Equal(nameof(LayerOperationError.MergeTargetNotBakeable), result.Failure?.Code);
    }
}
