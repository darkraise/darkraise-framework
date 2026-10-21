using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §7.4's two pictures, built from ClippingMask flags, and what each display asks the pump for.</summary>
public sealed class ClippingDisplayTests
{
    private static byte[] Pixel(byte b, byte g, byte r, byte a) => [b, g, r, a];

    [Fact]
    public void TheOverlay_IsRedForAnyHighClip_BlueForAnyLowClip_AndClearElsewhere()
    {
        byte[] flags = [(byte)ClippingMask.HighR, (byte)ClippingMask.LowB, 0, (byte)(ClippingMask.HighG | ClippingMask.LowR)];
        var bgra = new byte[16];

        ClippingPixels.Overlay(flags, bgra);

        var high = ClippingPixels.HighInk;
        var low = ClippingPixels.LowInk;
        Assert.Equal(Pixel(high.B, high.G, high.R, 255), bgra[0..4]);
        Assert.Equal(Pixel(low.B, low.G, low.R, 255), bgra[4..8]);
        Assert.Equal(Pixel(0, 0, 0, 0), bgra[8..12]);
        Assert.Equal(Pixel(high.B, high.G, high.R, 255), bgra[12..16]);
    }

    [Fact]
    public void TheMap_IsBlackExceptHighClips_InTheirOwnChannels()
    {
        byte[] flags =
        [
            (byte)ClippingMask.HighR,
            (byte)(ClippingMask.HighR | ClippingMask.HighG | ClippingMask.HighB),
            (byte)ClippingMask.LowB,
            (byte)(ClippingMask.HighG | ClippingMask.HighB),
        ];
        var bgra = new byte[16];

        ClippingPixels.Map(flags, bgra);

        Assert.Equal(Pixel(0, 0, 255, 255), bgra[0..4]);
        Assert.Equal(Pixel(255, 255, 255, 255), bgra[4..8]);
        Assert.Equal(Pixel(0, 0, 0, 255), bgra[8..12]);
        Assert.Equal(Pixel(255, 255, 0, 255), bgra[12..16]);
    }

    [Fact]
    public void ABufferShorterThanTheFlags_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => ClippingPixels.Overlay(new byte[2], new byte[4]));
        Assert.Throws<ArgumentException>(() => ClippingPixels.Map(new byte[2], new byte[4]));
    }

    [Theory]
    [InlineData((int)ClippingDisplayMode.Off, FrameAnalysisRequest.None)]
    [InlineData((int)ClippingDisplayMode.Stats, FrameAnalysisRequest.Histogram)]
    [InlineData((int)ClippingDisplayMode.Overlay, FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask)]
    [InlineData(
        (int)ClippingDisplayMode.Map,
        FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask | FrameAnalysisRequest.IncludePreviewFrames
    )]
    public void EachDisplay_AsksThePumpForWhatItDraws(int mode, FrameAnalysisRequest expected)
    {
        using var canvas = new CanvasControl(post: _ => { });

        canvas.ClippingDisplay = (ClippingDisplayMode)mode;

        Assert.Equal(expected, canvas.ClippingAnalysis);
        Assert.Equal(expected, canvas.Analysis); // the display's request is the whole union when nobody else asks
    }

    [Fact]
    public void TurningTheDisplayOff_WithdrawsOnlyItsOwnRequest()
    {
        using var canvas = new CanvasControl(post: _ => { });
        var histogramPanel = new object();
        canvas.RequestAnalysis(histogramPanel, FrameAnalysisRequest.Histogram);

        canvas.ClippingDisplay = ClippingDisplayMode.Overlay;
        Assert.Equal(FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask, canvas.Analysis);
        canvas.ClippingDisplay = ClippingDisplayMode.Off;

        Assert.Equal(FrameAnalysisRequest.Histogram, canvas.Analysis);
    }

    [Fact]
    public async Task GainingAMeasure_AsksForAFullFrame_SoNoStaleFlagsAreDrawn()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = new CanvasControl(post: action => action())
        {
            Width = 800,
            Height = 600,
            AnalyseOnForTest = action => action(),
        };
        await using var workspace = new EditorDocument(surface, "photo.jpg", post: action => action());
        canvas.Workspace = workspace;
        int before = surface.Frames!.FullFrameCount;

        canvas.ClippingDisplay = ClippingDisplayMode.Stats; // gains the histogram
        Assert.Equal(before + 1, surface.Frames.FullFrameCount);

        canvas.ClippingDisplay = ClippingDisplayMode.Overlay; // gains the clip mask
        Assert.Equal(before + 2, surface.Frames.FullFrameCount);

        canvas.ClippingDisplay = ClippingDisplayMode.Map; // gains only preview frames, no new measure
        Assert.Equal(before + 2, surface.Frames.FullFrameCount);
    }

    [Fact]
    public async Task TheOverlayAsTheOnlyRequest_StillPublishesClipResults()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = new CanvasControl(post: action => action())
        {
            Width = 800,
            Height = 600,
            AnalyseOnForTest = action => action(),
        };
        await using var workspace = new EditorDocument(surface, "photo.jpg", post: action => action());
        canvas.Workspace = workspace;

        canvas.ClippingDisplay = ClippingDisplayMode.Overlay;
        surface.Frames!.Emit(new FakeFramePayload([128, 128, 255, 255, 0, 128, 128, 255], 8, new RectI(0, 0, 2, 1)));

        var analysis = canvas.LatestAnalysis;
        Assert.NotNull(analysis);
        var flags = analysis.ClipFlags;
        Assert.NotNull(flags);
        Assert.Equal(ClippingMask.HighR, flags[0]);
        Assert.Equal(ClippingMask.LowB, flags[1]);
    }

    [Fact]
    public async Task ANewAnalysis_InvalidatesTheCachedClippingPicture_EvenWhenThePoolHandsBackTheSameObject()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = new CanvasControl(post: action => action())
        {
            Width = 800,
            Height = 600,
            AnalyseOnForTest = action => action(),
        };
        await using var workspace = new EditorDocument(surface, "photo.jpg", post: action => action());
        canvas.Workspace = workspace;
        canvas.ClippingDisplay = ClippingDisplayMode.Overlay;

        surface.Frames!.Emit(new FakeFramePayload([128, 128, 255, 255, 0, 128, 128, 255], 8, new RectI(0, 0, 2, 1)));
        canvas.ClipSourceForTest = canvas.LatestAnalysis; // stands in for a paint: no test context can make a RetainedBitmap

        surface.Frames.Emit(new FakeFramePayload([128, 128, 255, 255, 0, 128, 128, 255], 8, new RectI(0, 0, 2, 1)));
        Assert.Null(canvas.ClipSourceForTest);

        canvas.ClipSourceForTest = canvas.LatestAnalysis;
        surface.Frames.Emit(new FakeFramePayload([128, 128, 255, 255, 0, 128, 128, 255], 8, new RectI(0, 0, 2, 1)));
        Assert.Null(canvas.ClipSourceForTest);
    }
}
