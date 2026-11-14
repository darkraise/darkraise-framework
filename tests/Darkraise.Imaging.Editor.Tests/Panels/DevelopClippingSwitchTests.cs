using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>Spec §7.4: the Develop histogram's triangles as the overlay switch, and the Develop session carrying the
/// clipping display to the canvas.</summary>
[Collection("ThemeManager")]
public sealed class DevelopClippingSwitchTests
{
    public DevelopClippingSwitchTests() => ThemeInitializer.Initialize();

    [EditorFact]
    public void EitherTriangle_RaisesTheSwitch_AndTheRestOfThePlotDoesNot()
    {
        var view = new DevelopHistogramView { Width = EditorMetrics.PanelWidth };
        int clicks = 0;
        view.TriangleClicked += () => clicks++;

        view.PressForTest(2, 2);
        view.PressForTest(EditorMetrics.PanelWidth / 2, 2);
        view.PressForTest(EditorMetrics.PanelWidth - 2, 2);
        view.PressForTest(2, EditorMetrics.DevelopHistogramH / 2);

        Assert.Equal(2, clicks);
    }

    /// <summary>A lit triangle names the colour the overlay paints: blue at the shadow end, red at the highlight end.</summary>
    [EditorFact]
    public void ALitTriangle_TakesTheOverlaysInk()
    {
        var view = new DevelopHistogramView { Width = EditorMetrics.PanelWidth };
        var black = new FrameAnalysisResult
        {
            PixelCount = 1000,
            Width = 1000,
            Height = 1,
        };
        black.R[0] = black.G[0] = black.B[0] = black.Luma[0] = 1000;
        view.ShowAnalysis(black);
        var ctx = new RecordingDrawingContext();

        view.PaintHistogram(ctx, new Rectangle(0, 0, EditorMetrics.PanelWidth, view.Height));

        Assert.Contains(ctx.Paths, p => p.Filled && p.Color.Equals(ClippingPixels.LowInk));
        Assert.DoesNotContain(ctx.Paths, p => p.Color.Equals(ClippingPixels.HighInk));
    }

    [EditorFact]
    public async Task InDevelop_TheCanvasAnalysesForTheTriangles_AndTheHistogramHeadsTheHost()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(NewSurface(), "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);

        Assert.Equal(ClippingDisplayMode.Stats, workspace.Canvas.ClippingDisplay);
        Assert.False(Histogram(workspace).OverlayOn);
    }

    [EditorFact]
    public async Task O_AndTheTriangles_SwitchTheOverlay_AndTheAltMapWinsWhileHeld()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(NewSurface(), "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var histogram = Histogram(workspace);

        await workspace.Commands.InvokeAsync(CommandId.ToggleClippingOverlay);
        Assert.Equal(ClippingDisplayMode.Overlay, workspace.Canvas.ClippingDisplay);
        Assert.True(histogram.OverlayOn);

        workspace.DevelopSessions.ShowClippingMap(true);
        Assert.Equal(ClippingDisplayMode.Map, workspace.Canvas.ClippingDisplay);
        workspace.DevelopSessions.ShowClippingMap(false);
        Assert.Equal(ClippingDisplayMode.Overlay, workspace.Canvas.ClippingDisplay);

        histogram.PressForTest(0, 0);
        Assert.False(document.ClippingOverlay);
        Assert.False(histogram.OverlayOn);
        Assert.Equal(ClippingDisplayMode.Stats, workspace.Canvas.ClippingDisplay);
    }

    [EditorFact]
    public async Task LeavingDevelop_TurnsTheDisplayOff()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(NewSurface(), "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        document.ClippingOverlay = true;

        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(ClippingDisplayMode.Off, workspace.Canvas.ClippingDisplay);
    }

    [EditorFact]
    public async Task AfterLeaving_TheOverlayFlag_DoesNotSwitchTheDisplayBackOn()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(NewSurface(), "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        await LeaveDevelopAsync(workspace);

        document.ClippingOverlay = true;

        Assert.Equal(ClippingDisplayMode.Off, workspace.Canvas.ClippingDisplay);
        Assert.Equal(FrameAnalysisRequest.None, workspace.Canvas.ClippingAnalysis);
    }

    [EditorFact]
    public async Task AfterLeaving_AStaleAltMap_DoesNotSwitchTheDisplayBackOn()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(NewSurface(), "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        await LeaveDevelopAsync(workspace);

        workspace.DevelopSessions.ShowClippingMap(true);

        Assert.Equal(ClippingDisplayMode.Off, workspace.Canvas.ClippingDisplay);
        Assert.Equal(FrameAnalysisRequest.None, workspace.Canvas.ClippingAnalysis);
    }

    [EditorFact]
    public async Task ReenteringDevelop_RestoresTheDocumentsOverlay()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(NewSurface(), "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        await LeaveDevelopAsync(workspace);
        document.ClippingOverlay = true;

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(ClippingDisplayMode.Overlay, workspace.Canvas.ClippingDisplay);
    }

    private static async Task LeaveDevelopAsync(ImageEditorWorkspace workspace)
    {
        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();
    }

    [EditorFact]
    public async Task AnAnalysedFrame_LightsTheHighlightTriangle()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.Canvas.AnalyseOnForTest = action => action();
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var white = new byte[800 * 600 * 4];
        Array.Fill(white, byte.MaxValue);

        // Spec §6.1: a shown frame's measurement reaches the histogram's clipping triangles.
        surface.Frames!.Emit(new FakeFramePayload(white, 800 * 4, new RectI(0, 0, 800, 600)));

        Assert.True(Histogram(workspace).HighlightsClipped);
        Assert.False(Histogram(workspace).ShadowsClipped);
    }

    // Large enough that the first-display fit lands below 100%, where a frame is the canvas's own 800 x 600.
    private static FakeDocumentSurface NewSurface() => new() { CanvasSize = new SizeI(1600, 1200) };

    private static DevelopHistogramView Histogram(ImageEditorWorkspace workspace) =>
        Assert.IsType<DevelopHistogramView>(workspace.Panels.DevelopHost.Children[0]);

    private static async Task EnterDevelopAsync(EditorTestHost h, ImageEditorWorkspace workspace, EditorDocument document)
    {
        h.Documents.Add(document);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(workspace.DevelopSessions.IsDeveloping(document));
    }
}
