using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Adjustments;

public sealed class HistogramServiceTests
{
    [Fact]
    public async Task Composite_WhiteBackground_AllPixelsInTopBin()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = EngineRuntime.Create(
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
        var h = await doc.ComputeHistogramAsync(
            new HistogramRequest(HistogramScope.Composite, null, false, true),
            ct
        );
        Assert.Equal(64L * 64, h.PixelCount);
        Assert.Equal(64 * 64, h.Red.Span[255]); // all white
        Assert.Equal(0, h.Red.Span[0]);
    }

    [Fact]
    public async Task LayerContent_UniformWhiteBackground_AllPixelsInTopBin()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var e = EngineRuntime.Create(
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
        var h = await doc.ComputeHistogramAsync(
            new HistogramRequest(HistogramScope.LayerContent, bgId, false, true),
            ct
        );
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
        await using var e = EngineRuntime.Create(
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
        var result = await doc.ExecuteAsync(
            new AddLayerCommand(adj, LayerInsertion.AboveTop),
            null,
            ct
        );
        Assert.True(result.Succeeded);

        var h = await doc.ComputeHistogramAsync(
            new HistogramRequest(HistogramScope.AdjustmentInput, new LayerId(40), false, true),
            ct
        );
        Assert.Equal(64L * 64, h.PixelCount);
        Assert.Equal(64 * 64, h.Red.Span[255]); // tap sees the UN-inverted white backdrop
        Assert.Equal(0, h.Red.Span[0]);
    }
}
