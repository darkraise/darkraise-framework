using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class HistogramPanelViewTests
{
    public HistogramPanelViewTests() => ThemeInitializer.Initialize();

    private sealed class Rig : IAsyncDisposable
    {
        public Rig(SizeI documentSize, Func<TimeSpan, CancellationToken, Task>? delay = null, Action<Action>? post = null)
        {
            Canvas = new CanvasControl(Posted.Enqueue)
            {
                Width = 800,
                Height = 600,
                AnalyseOnForTest = Posted.Enqueue,
            };
            Surface = new FakeDocumentSurface { CanvasSize = documentSize };
            Workspace = new EditorDocument(Surface, "photo.jpg", post: action => action());
            Documents.Add(Workspace);
            Canvas.Workspace = Workspace;
            Attachment = HistogramPanelView.Attach(
                Host,
                Canvas,
                Documents,
                post ?? (action => action()),
                delay ?? ((_, _) => Task.CompletedTask)
            );
        }

        public Queue<Action> Posted { get; } = new();

        /// <summary>Runs what the canvas posted, including what that posts in turn: a drain, its analysis, the delivery.</summary>
        public void DrainPosted()
        {
            while (Posted.Count > 0)
                Posted.Dequeue()();
        }

        public CanvasControl Canvas { get; }
        public FakeDocumentSurface Surface { get; }
        public EditorDocument Workspace { get; }
        public FakeEditorDocuments Documents { get; } = new();
        public Panel Host { get; } = new();
        public HistogramPanelAttachment Attachment { get; }

        public async ValueTask DisposeAsync()
        {
            Attachment.Dispose();
            Canvas.Dispose();
            await Workspace.DisposeAsync();
        }
    }

    private static FakeFramePayload Frame(byte red) => new([0, 0, red, 255, 0, 0, 0, 0], 8, new RectI(0, 0, 2, 1));

    [Fact]
    public async Task ShowingTheHistogramTab_AsksTheCanvasForHistograms_AndNothingElseDoes()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        Assert.Equal(FrameAnalysisRequest.None, rig.Canvas.Analysis);

        rig.Attachment.IsShowing = true;
        Assert.Equal(FrameAnalysisRequest.Histogram, rig.Canvas.Analysis);

        rig.Attachment.Tab = HistogramPanelTab.Navigator;
        Assert.Equal(FrameAnalysisRequest.None, rig.Canvas.Analysis);

        rig.Attachment.Tab = HistogramPanelTab.Histogram;
        rig.Attachment.IsShowing = false;
        Assert.Equal(FrameAnalysisRequest.None, rig.Canvas.Analysis);
    }

    [Fact]
    public async Task TheRequestLeavesOtherOwnersRequestsAlone()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        var other = new object();
        rig.Canvas.RequestAnalysis(other, FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask);

        rig.Attachment.IsShowing = true;
        Assert.Equal(FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask, rig.Canvas.Analysis);
        rig.Attachment.IsShowing = false;

        // The other owner's Histogram bit survives this panel withdrawing its own.
        Assert.Equal(FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask, rig.Canvas.Analysis);
    }

    [Fact]
    public async Task DisposingWithdrawsTheRequest()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Attachment.IsShowing = true;

        rig.Attachment.Dispose();

        Assert.Equal(FrameAnalysisRequest.None, rig.Canvas.Analysis);
        Assert.Empty(rig.Host.Children);
    }

    [Fact]
    public async Task AMeasuredFrame_ReachesThePlot()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Attachment.IsShowing = true;

        rig.Surface.Frames!.Emit(Frame(200));
        rig.DrainPosted();

        var plot = rig.Attachment.PlotForTest;
        Assert.True(plot.HasData);
        var ctx = new RecordingDrawingContext();
        plot.PaintForTest(ctx, new Rectangle(0, 0, 256, 96));
        Assert.Contains(ctx.Fills, f => Math.Abs(f.X - 200) < 0.01f);
        Assert.Contains(ctx.Texts, t => t.Value == "View");
    }

    /// <summary>Under 256 px the bins are merged to whole-pixel columns. Width alone cannot show it, because every bar is
    /// at least a pixel wide anyway; the spacing between bar starts is what the merge changes.</summary>
    [Fact]
    public async Task APlotNarrowerThan256_DrawsNoBinNarrowerThanAPixel()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Attachment.IsShowing = true;
        // A ramp: every red value once, so every merged column has a bar.
        var ramp = new byte[256 * 4];
        for (int x = 0; x < 256; x++)
        {
            ramp[x * 4 + 2] = (byte)x;
            ramp[x * 4 + 3] = 255;
        }
        rig.Surface.Frames!.Emit(new FakeFramePayload(ramp, 256 * 4, new RectI(0, 0, 256, 1)));
        rig.DrainPosted();

        var ctx = new RecordingDrawingContext();
        rig.Attachment.PlotForTest.PaintForTest(ctx, new Rectangle(0, 0, 100, 96));

        // The first fill is the plot's own background.
        var starts = ctx.Fills.Skip(1).Select(f => f.X).Distinct().Order().ToList();
        Assert.Equal(100, starts.Count);
        for (int i = 1; i < starts.Count; i++)
            Assert.True(starts[i] - starts[i - 1] >= 0.99f, $"bars start {starts[i - 1]} and {starts[i]}");
    }

    [Fact]
    public async Task TheInfoRowNamesSizeDepthAndProfile()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));

        Assert.Equal("1600 × 1200 · 8-bit · sRGB", rig.Attachment.InfoRowForTest);
        Assert.Equal("1600 × 1200", rig.Attachment.Summary);
    }

    [Fact]
    public async Task HoveringReadsTheColorUnderThePointer_IntoTheRowAndTheSummary()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Surface.Paint = new RecordingPaintPort { SampleNext = new ColorRgba(255, 128, 0, 255) };
        int changed = 0;
        rig.Attachment.SummaryChanged += (_, _) => changed++;

        rig.Canvas.HandleMouseMove(10, 10);

        Assert.Equal("1600 × 1200 · 8-bit · sRGB · #FF8000", rig.Attachment.InfoRowForTest);
        Assert.Equal("#FF8000", rig.Attachment.Summary);
        Assert.Equal(1, changed);

        rig.Canvas.HandleMouseLeave();

        Assert.Equal("1600 × 1200", rig.Attachment.Summary);
    }

    [Fact]
    public async Task TheInfoTabShowsTheColorAndTheSelection()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Surface.Paint = new RecordingPaintPort { SampleNext = new ColorRgba(12, 34, 56, 255) };
        ((FakeSelectionPort)rig.Surface.Selection).SelectionBounds = new RectI(10, 20, 300, 200);

        rig.Attachment.Tab = HistogramPanelTab.Info;
        rig.Canvas.HandleMouseMove(10, 10);

        Assert.Equal("R 12  G 34  B 56  #0C2238", rig.Attachment.InfoColorForTest);
        Assert.Equal("Selection 300 × 200 at 10, 20", rig.Attachment.InfoSelectionForTest);
        Assert.True(rig.Attachment.PageVisibleForTest(HistogramPanelTab.Info));
        Assert.False(rig.Attachment.PageVisibleForTest(HistogramPanelTab.Histogram));
    }

    [Fact]
    public async Task AHistoryMove_RefreshesTheInfoSelection()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        Assert.Equal("No selection", rig.Attachment.InfoSelectionForTest);
        ((FakeSelectionPort)rig.Surface.Selection).SelectionBounds = new RectI(10, 20, 300, 200);

        rig.Surface.RaiseDirtyChanged(true);

        Assert.Equal("Selection 300 × 200 at 10, 20", rig.Attachment.InfoSelectionForTest);
    }

    [Fact]
    public async Task AHistoryMovePostedBeforeDisposal_RefreshesNothingAfterIt()
    {
        var deferred = new Queue<Action>();
        await using var rig = new Rig(new SizeI(1600, 1200), post: deferred.Enqueue);
        ((FakeSelectionPort)rig.Surface.Selection).SelectionBounds = new RectI(10, 20, 300, 200);
        rig.Surface.RaiseDirtyChanged(true);

        rig.Attachment.Dispose();
        while (deferred.Count > 0)
            deferred.Dequeue()();

        Assert.Equal("No selection", rig.Attachment.InfoSelectionForTest);
    }

    [Fact]
    public async Task TheTabsAreSquareIconButtons_AndTheActiveOneIsMarked()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));

        rig.Attachment.TabButtonForTest(HistogramPanelTab.Navigator).Command!.Execute(null);

        Assert.Equal(HistogramPanelTab.Navigator, rig.Attachment.Tab);
        foreach (var tab in Enum.GetValues<HistogramPanelTab>())
        {
            var button = rig.Attachment.TabButtonForTest(tab);
            Assert.Equal(EditorMetrics.SmallIconButton, button.Width);
            Assert.Equal(EditorMetrics.SmallIconButton, button.Height);
            Assert.NotNull(button.Icon);
            Assert.Equal(tab == HistogramPanelTab.Navigator ? ButtonVariant.Secondary : ButtonVariant.Ghost, button.Variant);
        }
    }

    [Fact]
    public async Task DraggingTheNavigator_PansTheCanvas()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        var navigator = rig.Attachment.NavigatorForTest;
        navigator.ArrangeOverride(new Rectangle(0, 0, 200, 150));

        navigator.PressForTest(100, 75); // the middle of a 4:3 document fitted exactly into 200 × 150
        Assert.Equal(new RectD(400, 300, 800, 600), rig.Canvas.VisibleDocumentRect);

        navigator.DragForTest(150, 75);
        navigator.ReleaseForTest(150, 75);
        Assert.Equal(new RectD(800, 300, 800, 600), rig.Canvas.VisibleDocumentRect);
    }

    [Fact]
    public async Task LosingCaptureMidDrag_StopsPanning()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        var navigator = rig.Attachment.NavigatorForTest;
        navigator.ArrangeOverride(new Rectangle(0, 0, 200, 150));

        navigator.PressForTest(100, 75);
        navigator.CaptureLostForTest();
        navigator.DragForTest(150, 75);

        Assert.Equal(new RectD(400, 300, 800, 600), rig.Canvas.VisibleDocumentRect);
    }

    [Fact]
    public async Task DisposingMidDrag_ReleasesTheCapture()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        var navigator = rig.Attachment.NavigatorForTest;
        navigator.ArrangeOverride(new Rectangle(0, 0, 200, 150));

        navigator.PressForTest(100, 75);
        Assert.True(navigator.HasMouseCapture);

        rig.Attachment.Dispose();

        Assert.False(navigator.HasMouseCapture);
    }

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private static ThumbnailBitmap Picture() =>
        new()
        {
            Width = 1,
            Height = 1,
            Bgra = new byte[] { 1, 2, 3, 255 },
            HasContent = true,
        };

    // Gates complete inline on the releasing thread only when no synchronization context is installed.
    private static void WithoutContext(Action body)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            body();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static void Dispose(Rig rig) => Assert.True(rig.DisposeAsync().AsTask().Wait(Bound));

    [Fact]
    public void HistoryMovesDuringARender_CoalesceIntoOneThrottledFollowUp()
    {
        WithoutContext(() =>
        {
            var delays = new List<TimeSpan>();
            var delayGate = new TaskCompletionSource();
            var first = new TaskCompletionSource<ThumbnailBitmap?>();
            var second = new TaskCompletionSource<ThumbnailBitmap?>();
            var rig = new Rig(
                new SizeI(1600, 1200),
                (t, _) =>
                {
                    delays.Add(t);
                    return delayGate.Task;
                }
            );
            rig.Surface.CompositeRender = (_, _) => rig.Surface.CompositeRenderCount == 1 ? first.Task : second.Task;

            rig.Attachment.Tab = HistogramPanelTab.Navigator;
            rig.Attachment.IsShowing = true;
            Assert.Equal(1, rig.Surface.CompositeRenderCount);
            Assert.Empty(delays);

            rig.Surface.RaiseDirtyChanged(true);
            rig.Surface.RaiseDirtyChanged(true);
            Assert.Equal(1, rig.Surface.CompositeRenderCount);

            first.SetResult(Picture());
            Assert.Equal([TimeSpan.FromMilliseconds(500)], delays);
            Assert.Equal(1, rig.Surface.CompositeRenderCount);

            delayGate.SetResult();
            Assert.Equal(2, rig.Surface.CompositeRenderCount);

            second.SetResult(Picture());
            Assert.Equal(2, rig.Surface.CompositeRenderCount);
            Assert.Single(delays);
            Dispose(rig);
        });
    }

    [Fact]
    public void TheNavigatorRendersNothingWhileHidden()
    {
        WithoutContext(() =>
        {
            var rig = new Rig(new SizeI(1600, 1200));
            rig.Attachment.IsShowing = true;

            rig.Surface.RaiseDirtyChanged(true);
            Assert.Equal(0, rig.Surface.CompositeRenderCount);

            rig.Attachment.Tab = HistogramPanelTab.Navigator;
            Assert.Equal(1, rig.Surface.CompositeRenderCount);
            Dispose(rig);
        });
    }

    [Fact]
    public void ARenderOvertakenByADocumentSwitch_IsDiscardedAndTheNewDocumentRenders()
    {
        WithoutContext(() =>
        {
            var gate = new TaskCompletionSource<ThumbnailBitmap?>();
            var otherGate = new TaskCompletionSource<ThumbnailBitmap?>();
            var rig = new Rig(new SizeI(1600, 1200));
            rig.Surface.CompositeRender = (_, _) => gate.Task;
            rig.Attachment.Tab = HistogramPanelTab.Navigator;
            rig.Attachment.IsShowing = true;
            var otherSurface = new FakeDocumentSurface
            {
                CanvasSize = new SizeI(300, 200),
                CompositeRender = (_, _) => otherGate.Task,
            };
            var other = new EditorDocument(otherSurface, "other.png", post: action => action());

            rig.Documents.Add(other);
            gate.SetResult(Picture()); // the first document's picture lands after the switch

            // The new document's render is still out, so nothing may stand in for it meanwhile.
            Assert.Null(rig.Attachment.NavigatorForTest.Thumbnail);
            Assert.Equal(1, otherSurface.CompositeRenderCount);

            var otherPicture = Picture();
            otherGate.SetResult(otherPicture);

            Assert.Same(otherPicture, rig.Attachment.NavigatorForTest.Thumbnail);
            Dispose(rig);
            Assert.True(other.DisposeAsync().AsTask().Wait(Bound));
        });
    }

    [Theory]
    [InlineData(typeof(ObjectDisposedException))]
    [InlineData(typeof(InvalidOperationException))]
    public void AFailedRender_LeavesTheNavigatorReadyForTheNextMove(Type failure)
    {
        WithoutContext(() =>
        {
            var rig = new Rig(new SizeI(1600, 1200));
            rig.Surface.CompositeRender = (_, _) =>
                Task.FromException<ThumbnailBitmap?>((Exception)Activator.CreateInstance(failure, "gone")!);
            rig.Attachment.Tab = HistogramPanelTab.Navigator;
            rig.Attachment.IsShowing = true;
            Assert.Equal(1, rig.Surface.CompositeRenderCount);

            rig.Surface.RaiseDirtyChanged(true);

            Assert.Equal(2, rig.Surface.CompositeRenderCount);
            Dispose(rig);
        });
    }

    [Fact]
    public async Task TheViewRectangleIsClippedToTheDocument()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Canvas.ApplyView(new CanvasViewState(1.0, new PointD(1200, 900)));

        var view = rig.Attachment.NavigatorForTest.ViewRect(new Rectangle(0, 0, 200, 150));

        Assert.Equal((150f, 112.5f, 50f, 37.5f), view);
    }

    [Fact]
    public async Task TheNavigatorDrawsTheViewRectangleOverTheDocument()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Canvas.ApplyView(new CanvasViewState(1.0, new PointD(400, 300)));
        var navigator = rig.Attachment.NavigatorForTest;

        var view = navigator.ViewRect(new Rectangle(0, 0, 200, 150));
        Assert.NotNull(view);

        Assert.Equal((50f, 37.5f, 100f, 75f), view.Value);
    }

    [Fact]
    public async Task TheNavigatorRendersTheWholeDocument_ThroughTheEngine()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await engine.Documents.CreateAsync(
            new SizeI(400, 200),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        using var canvas = new CanvasControl(_ => { }) { Width = 800, Height = 600 };
        var documents = new FakeEditorDocuments();
        await using var workspace = new EditorDocument(
            new DocumentSurface(engine.Documents, engine, document, a => a()),
            "white.png",
            post: action => action()
        );
        documents.Add(workspace);
        var host = new Panel();
        using var attachment = HistogramPanelView.Attach(
            host,
            canvas,
            documents,
            action => action(),
            (_, _) => Task.CompletedTask
        );

        attachment.Tab = HistogramPanelTab.Navigator;
        await attachment.RefreshNavigatorAsync(ct);

        var thumbnail = attachment.NavigatorForTest.Thumbnail;
        Assert.NotNull(thumbnail);
        Assert.Equal(EditorMetrics.NavigatorRender, thumbnail.Width);
        Assert.Equal(EditorMetrics.NavigatorRender / 2, thumbnail.Height);
        Assert.NotNull(attachment.NavigatorForTest.PixelsForTest);
    }

    [Fact]
    public async Task ANewActiveDocument_ResetsTheRowAndTheNavigator()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Attachment.NavigatorForTest.Thumbnail = new ThumbnailBitmap
        {
            Width = 1,
            Height = 1,
            Bgra = new byte[] { 1, 2, 3, 255 },
            HasContent = true,
        };
        await using var other = new EditorDocument(
            new FakeDocumentSurface { CanvasSize = new SizeI(300, 200), Depth = ColorDepth.Bpc16 },
            "other.png",
            post: action => action()
        );

        rig.Documents.Add(other);

        Assert.Equal("300 × 200 · 16-bit · sRGB", rig.Attachment.InfoRowForTest);
        Assert.Null(rig.Attachment.NavigatorForTest.Thumbnail);
    }
}
