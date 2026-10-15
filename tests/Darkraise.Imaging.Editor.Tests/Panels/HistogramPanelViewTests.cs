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
        public Rig(SizeI documentSize)
        {
            Canvas = new CanvasControl(Posted.Enqueue) { Width = 800, Height = 600 };
            Surface = new FakeDocumentSurface { CanvasSize = documentSize };
            Workspace = new EditorDocument(Surface, "photo.jpg", post: action => action());
            Documents.Add(Workspace);
            Canvas.Workspace = Workspace;
            Attachment = HistogramPanelView.Attach(Host, Canvas, Documents, action => action(), (_, _) => Task.CompletedTask);
        }

        public Queue<Action> Posted { get; } = new();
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
        rig.Posted.Dequeue()();

        var plot = rig.Attachment.PlotForTest;
        Assert.True(plot.HasData);
        var ctx = new RecordingDrawingContext();
        plot.PaintForTest(ctx, new Rectangle(0, 0, 256, 96));
        Assert.Contains(ctx.Fills, f => Math.Abs(f.X - 200) < 0.01f);
        Assert.Contains(ctx.Texts, t => t.Value == "View");
    }

    [Fact]
    public async Task APlotNarrowerThan256_DrawsNoBinNarrowerThanAPixel()
    {
        await using var rig = new Rig(new SizeI(1600, 1200));
        rig.Attachment.IsShowing = true;
        rig.Surface.Frames!.Emit(Frame(200));
        rig.Posted.Dequeue()();

        var ctx = new RecordingDrawingContext();
        rig.Attachment.PlotForTest.PaintForTest(ctx, new Rectangle(0, 0, 100, 96));

        Assert.Contains(ctx.Fills, f => f.X > 0f);
        Assert.All(ctx.Fills.Skip(1), f => Assert.True(f.W >= 1f));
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
