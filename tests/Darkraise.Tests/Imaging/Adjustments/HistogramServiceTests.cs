using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Adjustments;

public sealed class HistogramServiceTests
{
    [Fact]
    public async Task Composite_WhiteBackground_AllPixelsInTopBin()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var h = await doc.ComputeHistogramAsync(new HistogramRequest(HistogramScope.Composite, null, false, true), ct);
        Assert.Equal(64L * 64, h.PixelCount);
        Assert.Equal(64 * 64, h.Red.Span[255]); // all white
        Assert.Equal(0, h.Red.Span[0]);
    }

    [Fact]
    public async Task LayerContent_UniformWhiteBackground_AllPixelsInTopBin()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var bgId = doc.CurrentRevision.Root.Children[0].Id;
        var h = await doc.ComputeHistogramAsync(new HistogramRequest(HistogramScope.LayerContent, bgId, false, true), ct);
        Assert.Equal(64L * 64, h.PixelCount);
        Assert.Equal(64 * 64, h.Red.Span[255]);
        Assert.Equal(64 * 64, h.Green.Span[255]);
        Assert.Equal(64 * 64, h.Blue.Span[255]);
        Assert.Equal(0, h.Red.Span[0]);
    }

    [Fact]
    public async Task AdjustmentInput_InvertAboveWhiteBackground_SeesUninvertedBackdrop()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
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
        var result = await doc.ExecuteAsync(new AddLayerCommand(adj, LayerInsertion.AboveTop), null, ct);
        Assert.True(result.Succeeded);

        var h = await doc.ComputeHistogramAsync(
            new HistogramRequest(HistogramScope.AdjustmentInput, new LayerId(40), false, true),
            ct
        );
        Assert.Equal(64L * 64, h.PixelCount);
        Assert.Equal(64 * 64, h.Red.Span[255]); // tap sees the UN-inverted white backdrop
        Assert.Equal(0, h.Red.Span[0]);
    }

    // A white page with a red square of the left upper 100 x 100 pixels on a layer of its own, and a selection of
    // 300 pixels, half of them on the square. The page is wider than a tile.
    private static async Task<Document> SelectedDoc(EngineRuntime e, CancellationToken ct)
    {
        var doc = await e.Documents.CreateAsync(
            new SizeI(300, 280),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        var square = new RasterLayer(
            new LayerCommon(
                new LayerId(40),
                "square",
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
            TileSurface.CreateUniform(new SizeI(90, 90), TileFormat.Bgra8, 0xFFFF0000u),
            new PointI(10, 10)
        );
        Assert.True((await doc.ExecuteAsync(new AddLayerCommand(square, LayerInsertion.AboveTop), null, ct)).Succeeded);
        var select = new SetSelectionShapeCommand(
            new RectangleShape(new RectD(85, 20, 30, 10)),
            SelectionCombineMode.Replace,
            antiAlias: false
        );
        Assert.True((await doc.ExecuteAsync(select, null, ct)).Succeeded);
        return doc;
    }

    [Theory]
    [InlineData(HistogramScope.Composite, true, 300, 150)]
    [InlineData(HistogramScope.Composite, false, 300 * 280, (300 * 280) - (90 * 90))]
    [InlineData(HistogramScope.LayerContent, true, 150, 0)]
    [InlineData(HistogramScope.LayerContent, false, 90 * 90, 0)]
    [InlineData(HistogramScope.AdjustmentInput, true, 300, 300)]
    public async Task TheSelection_LimitsTheHistogram(HistogramScope scope, bool respect, int pixels, int white)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await SelectedDoc(e, ct);

        var h = await doc.ComputeHistogramAsync(new HistogramRequest(scope, new LayerId(40), respect, true), ct);

        Assert.Equal(pixels, h.PixelCount);
        Assert.Equal(white, h.Green.Span[255]);
        Assert.Equal(pixels - white, h.Green.Span[0]);
    }

    [Theory]
    [InlineData(ColorDepth.Bpc8, HistogramScope.Composite)]
    [InlineData(ColorDepth.Bpc16, HistogramScope.Composite)]
    [InlineData(ColorDepth.Bpc8, HistogramScope.LayerContent)]
    [InlineData(ColorDepth.Bpc16, HistogramScope.LayerContent)]
    public async Task TransparentPixels_AreNotCounted(ColorDepth depth, HistogramScope scope)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            depth,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            ct
        );
        var layer = doc.CurrentRevision.Root.Children[0].Id;
        var empty = await doc.ComputeHistogramAsync(new HistogramRequest(scope, layer, false, true), ct);
        Assert.Equal(0, empty.PixelCount);
        Assert.Equal(0, empty.Luma.Span[0]);

        var white = Enumerable.Repeat((byte)255, 10 * 10 * 4).ToArray();
        await doc.ExecuteAsync(new WriteRectCommand(layer, new RectI(5, 5, 10, 10), white), null, ct);
        var written = await doc.ComputeHistogramAsync(new HistogramRequest(scope, layer, false, true), ct);
        Assert.Equal(100, written.PixelCount);
        Assert.Equal(100, written.Luma.Span[255]);
        Assert.Equal(0, written.Luma.Span[0]);
    }
}
