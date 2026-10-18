using System.Reflection;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §6.5 at the canvas: frames reach the capture before the screen, and the view tells it when it moved.</summary>
public sealed class CanvasCompareCaptureTests
{
    private const int LogicalWidth = 800;
    private const int LogicalHeight = 600;

    [Fact]
    public async Task WhileTheCaptureHoldsBefore_TheFirstExactFullFrameGoesToTheCache()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;

        capture.Enabled = true;
        await capture.DrainForTest();
        Assert.Equal(CompareCapturePhase.Capturing, capture.Phase);

        surface.Frames!.Emit(FullFrame());
        await capture.DrainForTest();

        Assert.Equal(1, capture.Revision);
        Assert.Equal(new SizeI(LogicalWidth, LogicalHeight), capture.FrameSize);
        Assert.Same(workspace.View, capture.View);
        Assert.Equal(DevelopCompareMode.Off, port.CompareMode);
        Assert.Equal(CompareCapturePhase.Resuming, capture.Phase);
    }

    [Fact]
    public async Task AWithheldFrameIsNotPresented()
    {
        var withheld = await PanOffsetAfterAFrameAndAPan(withCapture: true);
        var presented = await PanOffsetAfterAFrameAndAPan(withCapture: false);

        // A presented frame is what the stale-but-instant pan offsets against; a withheld one leaves nothing to offset.
        Assert.Equal(new PointD(0, 0), withheld);
        Assert.Equal(new PointD(-10, 0), presented);
    }

    [Fact]
    public async Task AWithheldFrame_LeavesTheLatestAnalysisUnchanged()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.RequestAnalysis(this, FrameAnalysisRequest.Histogram | FrameAnalysisRequest.IncludePreviewFrames);
        surface.Frames!.Emit(new FakeFramePayload([0, 0, 30, 255], 4, new RectI(0, 0, 1, 1)));
        var presented = canvas.LatestAnalysis!;
        Assert.NotNull(presented);
        int updates = 0;
        canvas.AnalysisUpdated += (_, _) => updates++;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        capture.Enabled = true;
        await capture.DrainForTest();

        // Measured on the render lane (preview frames are asked for), then withheld as the before picture.
        surface.Frames.Emit(new FakeFramePayload([0, 0, 200, 255], 4, new RectI(0, 0, 1, 1), preview: true));

        Assert.Same(presented, canvas.LatestAnalysis);
        Assert.Equal(1, presented.R[30]);
        Assert.Equal(0, presented.R[200]);
        Assert.Equal(0, updates);
    }

    [Fact]
    public async Task AWithheldFramesAnalysis_GoesBackToThePumpsPool()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.RequestAnalysis(this, FrameAnalysisRequest.Histogram | FrameAnalysisRequest.IncludePreviewFrames);
        surface.Frames!.Emit(new FakeFramePayload([0, 0, 30, 255], 4, new RectI(0, 0, 1, 1)));
        Assert.Equal(1, ResultsCreated(canvas));
        var presented = canvas.LatestAnalysis;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        capture.Enabled = true;
        await capture.DrainForTest();

        surface.Frames.Emit(new FakeFramePayload([0, 0, 200, 255], 4, new RectI(0, 0, 1, 1), preview: true));
        Assert.Equal(2, ResultsCreated(canvas));
        Assert.Same(presented, canvas.LatestAnalysis);
        surface.Frames.Emit(new FakeFramePayload([0, 0, 90, 255], 4, new RectI(0, 0, 1, 1), preview: true));

        // The first withheld frame's result was rented again for the second, not a third object built.
        Assert.Equal(2, ResultsCreated(canvas));
    }

    [Fact]
    public async Task APresentedFrame_StillPublishesItsAnalysis_WithTheCaptureSet()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.RequestAnalysis(this, FrameAnalysisRequest.Histogram);
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        int updates = 0;
        canvas.AnalysisUpdated += (_, _) => updates++;

        surface.Frames!.Emit(new FakeFramePayload([0, 0, 30, 255], 4, new RectI(0, 0, 1, 1)));

        Assert.Equal(1, updates);
        Assert.NotNull(canvas.LatestAnalysis);
        Assert.Equal(1, canvas.LatestAnalysis.R[30]);
    }

    [Fact]
    public async Task APanDuringTheCapture_RearmsItFromStepTwo()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        capture.Enabled = true;
        await capture.DrainForTest();

        canvas.ApplyView(new CanvasViewState(1.0, new PointD(10, 0)));
        await capture.DrainForTest();

        Assert.Equal(CompareCapturePhase.Capturing, capture.Phase);
        Assert.Equal(1, port.CompareChangeCount);
        Assert.Equal(2, surface.Frames!.FullFrameCount);
    }

    [Fact]
    public async Task APanAfterTheCapture_MarksTheCacheStale_AndCapturesAgain()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        capture.Enabled = true;
        await capture.DrainForTest();
        surface.Frames!.Emit(FullFrame());
        await capture.DrainForTest();
        surface.Frames.Emit(FullFrame());
        Assert.Equal(CompareCapturePhase.Idle, capture.Phase);
        Assert.True(capture.IsCurrent);

        canvas.ApplyView(new CanvasViewState(1.0, new PointD(20, 0)));
        await capture.DrainForTest();

        Assert.False(capture.IsCurrent);
        Assert.True(capture.HasFrame);
        Assert.Equal(CompareCapturePhase.Capturing, capture.Phase);
        Assert.Equal(3, port.CompareChangeCount);
    }

    [Theory]
    [InlineData("zoom")]
    [InlineData("resize")]
    [InlineData("fit")]
    public async Task EveryRespecPath_MarksTheCacheStale(string path)
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        await MakeCurrent(capture, surface);

        switch (path)
        {
            case "zoom":
                canvas.ZoomTo(2.0);
                break;
            case "resize":
                canvas.ArrangeOverride(new Rectangle(0, 0, LogicalWidth - 100, LogicalHeight - 100));
                break;
            default:
                canvas.FitToWindow();
                break;
        }

        Assert.False(capture.IsCurrent);
    }

    [Fact]
    public async Task APresentedFrame_LeavesTheCacheCurrent()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        await MakeCurrent(capture, surface);

        surface.Frames!.Emit(FullFrame());

        Assert.True(capture.IsCurrent);
        Assert.Equal(CompareCapturePhase.Idle, capture.Phase);
    }

    [Fact]
    public async Task AssigningTheSameCaptureAgain_LeavesTheCacheCurrent()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        await MakeCurrent(capture, surface);

        canvas.CompareCapture = capture;

        Assert.True(capture.IsCurrent);
    }

    [Fact]
    public async Task DetachingTheWorkspace_IsNoRespec_AndLeavesTheCacheCurrent()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        await MakeCurrent(capture, surface);

        canvas.Workspace = null;

        Assert.True(capture.IsCurrent);
        Assert.Equal(CompareCapturePhase.Idle, capture.Phase);
    }

    [Fact]
    public async Task ClearingTheCapture_StopsRoutingFrames()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        capture.Enabled = true;
        await capture.DrainForTest();

        canvas.CompareCapture = null;
        surface.Frames!.Emit(FullFrame());

        Assert.Null(canvas.CompareCapture);
        Assert.Equal(0, capture.Revision);
    }

    [Fact]
    public async Task ClearingTheCapture_StopsTellingItTheViewMoved()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;
        await MakeCurrent(capture, surface);

        canvas.CompareCapture = null;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(30, 0)));

        Assert.True(capture.IsCurrent);
    }

    [Fact]
    public async Task ReplacingTheCapture_RoutesToTheNewOneOnly()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var first = NewCapture(port, canvas);
        using var second = NewCapture(port, canvas);
        canvas.CompareCapture = first;
        await MakeCurrent(first, surface);
        canvas.CompareCapture = second;
        second.Enabled = true;
        await second.DrainForTest();

        surface.Frames!.Emit(FullFrame());
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(30, 0)));

        Assert.Equal(1, second.Revision);
        Assert.Equal(1, first.Revision);
        Assert.True(first.IsCurrent);
    }

    [Fact]
    public async Task DisposingTheCanvas_ReleasesTheCapture()
    {
        var surface = new FakeDocumentSurface();
        var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        canvas.CompareCapture = capture;

        canvas.Dispose();

        Assert.Null(canvas.CompareCapture);
    }

    private static async Task MakeCurrent(CompareCapture capture, FakeDocumentSurface surface)
    {
        capture.Enabled = true;
        await capture.DrainForTest();
        surface.Frames!.Emit(FullFrame());
        await capture.DrainForTest();
        surface.Frames.Emit(FullFrame());
        Assert.Equal(CompareCapturePhase.Idle, capture.Phase);
        Assert.True(capture.IsCurrent);
    }

    private static int ResultsCreated(CanvasControl canvas)
    {
        var field = typeof(CanvasControl).GetField("_pump", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return ((ViewportFramePump)field.GetValue(canvas)!).ResultsCreatedForTest;
    }

    private static async Task<PointD> PanOffsetAfterAFrameAndAPan(bool withCapture)
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var port = new FakeDevelopPort();
        using var capture = NewCapture(port, canvas);
        if (withCapture)
        {
            canvas.CompareCapture = capture;
            capture.Enabled = true;
            await capture.DrainForTest();
        }

        surface.Frames!.Emit(new FakeFramePayload(new byte[16], 8, new RectI(0, 0, 2, 2), preview: true));
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(10, 0)));

        return canvas.PendingPanOffset;
    }

    private static FakeFramePayload FullFrame() =>
        new(new byte[LogicalWidth * LogicalHeight * 4], LogicalWidth * 4, new RectI(0, 0, LogicalWidth, LogicalHeight));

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

    private static CanvasControl NewCanvas() =>
        new(post: action => action())
        {
            Width = LogicalWidth,
            Height = LogicalHeight,
            AnalyseOnForTest = action => action(),
        };

    private static EditorDocument NewWorkspace(FakeDocumentSurface surface) =>
        new(surface, "photo.jpg", post: action => action());
}
