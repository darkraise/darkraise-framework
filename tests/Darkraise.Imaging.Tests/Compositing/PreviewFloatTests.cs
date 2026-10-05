using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using H = Darkraise.Imaging.Tests.Compositing.PreviewCompositeHarness;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class PreviewFloatTests
{
    private static readonly SizeI Canvas = new(512, 512);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AFloatedSelectionPreviewsAsItCommits()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var h = new H(engine.Store);
        var layer = new RasterLayer(
            H.Common(1),
            h.Paint(Canvas, (x, y) => ((byte)x, (byte)y, (byte)((x + y) / 2), 255)),
            default
        );
        var selection = new DocumentSelection(
            SelectionState.FromMask(
                H.RectMask(Canvas, new RectI(64, 64, 128, 128), engine.Store),
                1
            ),
            null,
            null
        );
        var baseline = H.SelectionRevision(Canvas, layer, selection);
        var floating = FloatingPixels.Lift(baseline, layer.Id, engine.Store);
        floating.BuildCut(baseline, engine.Store);
        var map = PreviewMap.Affine(Matrix3x2D.Translation(160, 96));
        var cache = new LevelTileCache(engine.Store);
        var preview = H.WithPreview(
            baseline,
            TransformPreview.ForFloat(Canvas, floating, 0, map, cache)
        );
        cache.Release();

        var doc = new Document(engine, DocumentId.New(), baseline);
        var result = await doc.ExecuteAsync(
            new FloatTransformCommand(floating, map.AffineForward, ResampleFilter.Bicubic),
            null,
            Ct
        );
        Assert.True(result.Succeeded);

        for (int ty = 0; ty < 2; ty++)
        for (int tx = 0; tx < 2; tx++)
            Assert.True(
                H.MaxDelta(
                    h.Composite(preview, 0, new TileIndex(tx, ty)),
                    H.Derive(doc.CurrentRevision, 0, new TileIndex(tx, ty))
                ) <= 2,
                $"tile {tx},{ty}"
            );
        preview.Release();
        floating.Dispose();
        await doc.CloseAsync();
    }

    [Fact]
    public async Task AFloatDraggedPastItsLayersEdgeIsClippedAsItCommits()
    {
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var h = new H(engine.Store);
        var layer = new RasterLayer(
            H.Common(1),
            h.Paint(Canvas, (x, y) => ((byte)x, (byte)y, (byte)((x + y) / 2), 255)),
            new PointI(100, 0)
        );
        var selection = new DocumentSelection(
            SelectionState.FromMask(
                H.RectMask(Canvas, new RectI(128, 64, 128, 128), engine.Store),
                1
            ),
            null,
            null
        );
        var baseline = H.SelectionRevision(Canvas, layer, selection);
        var floating = FloatingPixels.Lift(baseline, layer.Id, engine.Store);
        floating.BuildCut(baseline, engine.Store);
        // Lands at x 32..160, so its left part falls off the layer, which starts at x 100.
        var map = PreviewMap.Affine(Matrix3x2D.Translation(-96, 96));
        var cache = new LevelTileCache(engine.Store);
        var preview = H.WithPreview(
            baseline,
            TransformPreview.ForFloat(Canvas, floating, 0, map, cache)
        );
        cache.Release();

        var doc = new Document(engine, DocumentId.New(), baseline);
        var result = await doc.ExecuteAsync(
            new FloatTransformCommand(floating, map.AffineForward, ResampleFilter.Bicubic),
            null,
            Ct
        );
        Assert.True(result.Succeeded);

        for (int ty = 0; ty < 2; ty++)
        for (int tx = 0; tx < 2; tx++)
            Assert.True(
                H.MaxDelta(
                    h.Composite(preview, 0, new TileIndex(tx, ty)),
                    H.Derive(doc.CurrentRevision, 0, new TileIndex(tx, ty))
                ) <= 2,
                $"tile {tx},{ty}"
            );
        preview.Release();
        floating.Dispose();
        await doc.CloseAsync();
    }
}
