using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// ECO-8: an offscreen capture context (Window.CaptureClient) cannot allocate or draw the canvas's retained bitmap.
/// With <see cref="CanvasControl.KeepPresentedFrameCopy"/> on, the canvas keeps the last shown frame on the CPU and
/// draws it there through DrawImageData. <see cref="RecordingDrawingContext"/> is such a context: IDrawingContext's
/// defaults refuse to allocate a retained bitmap and to draw one.
/// </summary>
[Collection("ThemeManager")]
public sealed class PresentedFrameCopyTests
{
    private const int Width = 800;
    private const int Height = 600;

    private static CanvasControl NewCanvas() => new(post: action => action()) { Width = Width, Height = Height };

    // Big enough that scale 1 shows only part of it, so the frame is the whole 800 x 600 viewport.
    private static EditorDocument NewDocument(FakeDocumentSurface surface) => new(surface, "photo.jpg", post: action => action());

    private static FakeDocumentSurface NewSurface() => new() { CanvasSize = new SizeI(4000, 3000) };

    private static byte[] Pixels(byte fill) => Enumerable.Repeat(fill, Width * 4 * Height).ToArray();

    private static FakeFramePayload FullFrame(byte[] pixels) => new(pixels, Width * 4, new RectI(0, 0, Width, Height));

    private static RecordingDrawingContext Paint(CanvasControl canvas)
    {
        var ctx = new RecordingDrawingContext();
        canvas.PaintContentForTest(ctx, new Rectangle(0, 0, Width, Height));
        return ctx;
    }

    // Every pixel clips high red and nothing else (red 255, green and blue mid-grey).
    private static byte[] ClippedRed() =>
        Enumerable.Repeat(new byte[] { 128, 128, 255, 255 }, Width * Height).SelectMany(pixel => pixel).ToArray();

    private static CompareCapture NewCapture(FakeDevelopPort port, CanvasControl canvas) =>
        new(
            mode => port.SetCompareAsync(mode),
            () => port.CompareMode,
            _ => { },
            () => canvas.Workspace?.Frames?.RequestFullFrame(),
            canvas.Invalidate,
            ex => Assert.Fail(ex.Message),
            (_, _) => Task.CompletedTask
        );

    [Fact]
    public async Task WithTheCopyKept_AContextWithoutTheBitmap_DrawsTheLastShownFrame()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        Assert.Equal(new SizeI(Width, Height), surface.LastSpec!.Value.OutputPixels);

        surface.Frames!.Emit(FullFrame(Pixels(0x11)));
        var latest = Pixels(0x5A);
        surface.Frames.Emit(FullFrame(latest));

        var image = Assert.Single(Paint(canvas).Images);
        Assert.Equal((Width, Height), (image.Width, image.Height));
        Assert.Equal((0f, 0f, (float)Width, (float)Height), (image.X, image.Y, image.W, image.H));
        Assert.True(Array.TrueForAll(image.Pixels, b => b == 0x5A));
        // A copy, not the engine's pooled buffer, which the next frame overwrites.
        Assert.NotSame(latest, image.Pixels);
        Assert.True(canvas.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task AStaleFramePannedByAFraction_IsDrawnOnTheDevicePixelTheCheckerboardStartsOn()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));

        // Panned 0.4 and 0.6 of a device pixel before the next frame arrives.
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-0.4, -0.6)));
        var ctx = Paint(canvas);

        var image = Assert.Single(ctx.Images);
        Assert.Equal((1f, 1f), (image.X, image.Y));
        Assert.Equal((1f, 1f), (ctx.Fills[1].X, ctx.Fills[1].Y));
    }

    [Fact]
    public async Task WithoutTheCopy_TheContextStillDrawsNoFrame_AndAsksForNone()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.Workspace = document;
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));

        var ctx = Paint(canvas);

        Assert.Empty(ctx.Images);
        Assert.Equal(0, surface.Frames.FullFrameCount);
        Assert.False(canvas.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task WithTheCopyKept_ButNoFrameYet_APaintAsksForAFullFrame()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true; // before the document: there is nothing to ask yet
        canvas.Workspace = document;
        Assert.Equal(0, surface.Frames!.FullFrameCount);

        var ctx = Paint(canvas);

        Assert.Empty(ctx.Images);
        Assert.Equal(1, surface.Frames.FullFrameCount);
    }

    [Fact]
    public async Task TurningTheCopyOn_AsksForAFullFrame_AndTurningItOff_DropsTheCopy()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.Workspace = document;

        canvas.KeepPresentedFrameCopy = true;
        Assert.Equal(1, surface.Frames!.FullFrameCount);
        surface.Frames.Emit(FullFrame(Pixels(0x5A)));
        Assert.True(canvas.HasPresentedFrameCopy);

        canvas.KeepPresentedFrameCopy = false;

        Assert.False(canvas.HasPresentedFrameCopy);
        Assert.Empty(Paint(canvas).Images);
    }

    [Fact]
    public async Task AFrameOfAnotherSize_IsNotKept()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;

        // A superseded spec's frame: one pixel wide, so its stride is not the current frame's.
        surface.Frames!.Emit(new FakeFramePayload(new byte[4], 4, new RectI(0, 0, 1, 1)));

        Assert.False(canvas.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task DetachingTheDocument_DropsTheCopy()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));

        canvas.Workspace = null;

        Assert.False(canvas.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task ACopyOfAnOlderSpecSize_IsNotStretched_AndAFullFrameIsAskedFor()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));
        Assert.Equal(0, surface.Frames.FullFrameCount);

        // A re-spec, as a panel sliding open or a window resize makes one; the copy is still 800 x 600.
        canvas.ArrangeOverride(new Rectangle(0, 0, 1024, 768));
        var ctx = Paint(canvas);

        Assert.Empty(ctx.Images);
        Assert.Equal(1, surface.Frames.FullFrameCount);
    }

    [Fact]
    public async Task AfterARespec_TheCopyIsNotCurrent_UntilAFrameOfTheNewSizeLands()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));
        Assert.True(canvas.HasPresentedFrameCopy);

        canvas.ArrangeOverride(new Rectangle(0, 0, 1024, 768));
        Assert.False(canvas.HasPresentedFrameCopy);

        var spec = surface.Frames.LastSpec!.Value.OutputPixels;
        surface.Frames.Emit(
            new FakeFramePayload(new byte[spec.Width * 4 * spec.Height], spec.Width * 4, new RectI(0, 0, spec.Width, spec.Height))
        );
        Assert.True(canvas.HasPresentedFrameCopy);
    }

    [Fact]
    public async Task ThePanOffsetMovesTheCopy_AsItMovesTheBitmap()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(100, 50)));
        surface.Frames!.Emit(FullFrame(Pixels(0x5A)));

        canvas.ApplyView(new CanvasViewState(1.0, new PointD(90, 30)));

        var image = Assert.Single(Paint(canvas).Images);
        Assert.Equal((10f, 20f), (image.X, image.Y));
    }

    [Fact]
    public async Task WithTheCopyKept_TheClippingOverlay_IsDrawnOverTheFrame()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        canvas.AnalyseOnForTest = action => action();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        canvas.ClippingDisplay = ClippingDisplayMode.Overlay;
        surface.Frames!.Emit(FullFrame(ClippedRed()));

        var images = Paint(canvas).Images;

        Assert.Equal(2, images.Count);
        var overlay = images[1];
        Assert.Equal((Width, Height), (overlay.Width, overlay.Height));
        Assert.Equal((0f, 0f, (float)Width, (float)Height), (overlay.X, overlay.Y, overlay.W, overlay.H));
        var high = ClippingPixels.HighInk;
        Assert.Equal(new byte[] { high.B, high.G, high.R, 255 }, overlay.Pixels[0..4]);
    }

    [Fact]
    public async Task WithTheCopyKept_TheClippingMap_TakesTheFramesPlace()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        canvas.AnalyseOnForTest = action => action();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        canvas.ClippingDisplay = ClippingDisplayMode.Map;
        surface.Frames!.Emit(FullFrame(ClippedRed()));

        var map = Assert.Single(Paint(canvas).Images);

        Assert.Equal((Width, Height), (map.Width, map.Height));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, map.Pixels[0..4]);
    }

    [Fact]
    public async Task WithTheCopyKept_ASplitCompare_DrawsTheBeforePictureFromItsCapture()
    {
        var surface = NewSurface();
        using var canvas = NewCanvas();
        await using var document = NewDocument(surface);
        canvas.KeepPresentedFrameCopy = true;
        canvas.Workspace = document;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        capture.Enabled = true;
        await capture.DrainForTest();
        surface.Frames!.Emit(FullFrame(Pixels(0x11)));
        await capture.DrainForTest();
        Assert.Equal(1, capture.Revision);
        surface.Frames.Emit(FullFrame(Pixels(0x5A)));
        document.CompareView = DevelopCompareView.Split;

        var images = Paint(canvas).Images;

        Assert.Equal(2, images.Count);
        var before = images[1];
        Assert.Equal((Width, Height), (before.Width, before.Height));
        Assert.Equal((0f, 0f, (float)Width, (float)Height), (before.X, before.Y, before.W, before.H));
        Assert.True(Array.TrueForAll(before.Pixels, b => b == 0x11));
    }
}
