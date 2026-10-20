using System.Reflection;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §6.5's split divider and side-by-side panes: geometry, engine viewport, input and chrome.</summary>
[Collection("ThemeManager")]
public sealed class CompareLayoutTests
{
    private const int LogicalWidth = 800;
    private const int LogicalHeight = 600;

    [Fact]
    public void Single_IsTheWholeCanvasWithNoDivider()
    {
        var layout = CompareLayout.For(new SizeI(800, 600), DevelopCompareView.Single, 0.5);

        Assert.Equal(new CompareLayout(DevelopCompareView.Single, 0, new SizeI(800, 600), -1), layout);
        Assert.False(layout.NearDivider(0));
    }

    [Fact]
    public void Split_KeepsTheWholeCanvas_WithTheDividerAtItsFraction()
    {
        var layout = CompareLayout.For(new SizeI(800, 600), DevelopCompareView.Split, 0.25);

        Assert.Equal(new SizeI(800, 600), layout.Viewport);
        Assert.Equal(0, layout.ViewportOffset);
        Assert.Equal(200, layout.Divider);
        Assert.Equal(800, CompareLayout.For(new SizeI(800, 600), DevelopCompareView.Split, 1.5).Divider);
        Assert.True(layout.NearDivider(197));
        Assert.False(layout.NearDivider(205));
        Assert.Equal(0.5, layout.FractionAt(400));
        Assert.Equal(0.0, layout.FractionAt(-10));
        Assert.Equal(1.0, layout.FractionAt(900));
    }

    [Fact]
    public void Split_GrabsTheDividerExactlyWithinTheGrabDistance()
    {
        var layout = CompareLayout.For(new SizeI(800, 600), DevelopCompareView.Split, 0.25);
        double grab = CompareLayout.DividerGrabPhysicalPx;

        Assert.True(layout.NearDivider(layout.Divider - grab));
        Assert.True(layout.NearDivider(layout.Divider + grab));
        Assert.False(layout.NearDivider(layout.Divider - grab - 1));
        Assert.False(layout.NearDivider(layout.Divider + grab + 1));
    }

    [Fact]
    public void SideBySide_GivesTheEngineTheRightPane_AndTheBeforeFrameTheLeft()
    {
        var even = CompareLayout.For(new SizeI(800, 600), DevelopCompareView.SideBySide, 0.5);
        var odd = CompareLayout.For(new SizeI(801, 600), DevelopCompareView.SideBySide, 0.5);

        Assert.Equal(new CompareLayout(DevelopCompareView.SideBySide, 400, new SizeI(400, 600), 399), even);
        Assert.Equal(new CompareLayout(DevelopCompareView.SideBySide, 401, new SizeI(400, 600), 400), odd);
        Assert.False(even.NearDivider(400));
    }

    [Fact]
    public async Task SideBySide_SpecsTheEngineForTheRightPane_AndMapsBothPanesOntoIt()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        workspace.CompareView = DevelopCompareView.SideBySide;

        Assert.Equal(new SizeI(400, 600), surface.Frames!.LastSpec!.Value.OutputPixels);

        canvas.HandleMouseDown(MouseButton.Left, 410, 20);
        canvas.HandleMouseUp(MouseButton.Left, 410, 20);
        canvas.HandleMouseDown(MouseButton.Left, 10, 20);
        canvas.HandleMouseUp(MouseButton.Left, 10, 20);

        Assert.Equal(new PointD(10, 20), tool.Downs[0].Physical);
        Assert.Equal(new PointD(10, 20), tool.Downs[1].Physical);
    }

    [Fact]
    public async Task SideBySide_HoverInEitherPane_IsTheSameDocumentPoint()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(2000, 1000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        canvas.ApplyView(new CanvasViewState(0.5, new PointD(30, 40)));

        canvas.HandleMouseMove(410, 100);
        var right = canvas.HoverDocumentPoint;
        canvas.HandleMouseMove(10, 100);
        var left = canvas.HoverDocumentPoint;

        Assert.Equal(workspace.View.ScreenToDocument(new PointD(10, 100)), right);
        Assert.Equal(right, left);
    }

    [Fact]
    public async Task SideBySide_DoubleClickInEitherPane_ReachesTheToolInViewportCoordinates()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDoubleClick(MouseButton.Left, 410, 20);
        canvas.HandleMouseDoubleClick(MouseButton.Left, 10, 20);

        Assert.Equal([2, 2], tool.Downs.Select(e => e.ClickCount));
        Assert.Equal([new PointD(10, 20), new PointD(10, 20)], tool.Downs.Select(e => e.Physical));
    }

    [Fact]
    public async Task SideBySide_ADoubleClickLatchesItsPaneForTheReleaseThatFollows()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDoubleClick(MouseButton.Left, 10, 20);
        canvas.HandleMouseUp(MouseButton.Left, 401, 20);

        Assert.Equal(new PointD(401, 20), Assert.Single(tool.Ups).Physical);
    }

    [Fact]
    public async Task SideBySide_CtrlWheelInEitherPane_ZoomsAboutTheSameViewportPoint()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(2000, 1000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        var start = new CanvasViewState(1.0, new PointD(30, 40));

        canvas.ApplyView(start);
        var inRight = new MouseWheelInput(Delta: 120, Horizontal: false, Modifiers: KeyModifiers.Ctrl, X: 410, Y: 100);
        Assert.True(canvas.HandleMouseWheel(in inRight));
        var afterRight = workspace.View;

        canvas.ApplyView(start);
        var inLeft = new MouseWheelInput(Delta: 120, Horizontal: false, Modifiers: KeyModifiers.Ctrl, X: 10, Y: 100);
        Assert.True(canvas.HandleMouseWheel(in inLeft));

        Assert.NotEqual(start.Scale, afterRight.Scale);
        Assert.Equal(afterRight.Scale, workspace.View.Scale, 6);
        Assert.Equal(afterRight.DocumentOrigin.X, workspace.View.DocumentOrigin.X, 6);
        Assert.Equal(afterRight.DocumentOrigin.Y, workspace.View.DocumentOrigin.Y, 6);
        var anchor = new PointD(10, 100);
        Assert.Equal(start.ScreenToDocument(anchor).X, afterRight.ScreenToDocument(anchor).X, 6);
        Assert.Equal(start.ScreenToDocument(anchor).Y, afterRight.ScreenToDocument(anchor).Y, 6);
    }

    [Fact]
    public async Task SideBySide_RefitsAFittedPictureToThePane_AndBackToTheCanvas()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(2000, 1000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.FitToWindow();
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        double whole = ZoomLadder.Fit(surface.CanvasSize, new SizeI(800, 600));
        double pane = ZoomLadder.Fit(surface.CanvasSize, new SizeI(400, 600));
        Assert.NotEqual(whole, pane);
        Assert.Equal(whole, workspace.View.Scale);

        workspace.CompareView = DevelopCompareView.SideBySide;

        Assert.Equal(pane, workspace.View.Scale);
        Assert.Equal(new SizeI(400, 600), surface.Frames!.LastSpec!.Value.OutputPixels);

        workspace.CompareView = DevelopCompareView.Single;

        Assert.Equal(whole, workspace.View.Scale);
        Assert.Equal(new SizeI(LogicalWidth, LogicalHeight), surface.Frames.LastSpec!.Value.OutputPixels);
    }

    [Fact]
    public async Task SideBySide_LeavesAPictureTheUserPlaced_WhereItWas()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(2000, 1000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var chosen = new CanvasViewState(1.0, new PointD(30, 40));
        canvas.ApplyView(chosen);
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;

        workspace.CompareView = DevelopCompareView.SideBySide;

        Assert.Equal(chosen, workspace.View);
        Assert.Equal(new SizeI(400, 600), surface.Frames!.LastSpec!.Value.OutputPixels);
    }

    [Fact]
    public async Task ClearingTheCapture_GivesTheEngineTheWholeCanvasAgain()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;

        canvas.CompareCapture = null;

        Assert.Equal(new SizeI(LogicalWidth, LogicalHeight), surface.Frames!.LastSpec!.Value.OutputPixels);
    }

    [Fact]
    public async Task ClearingTheCapture_AfterTheDocumentClosed_DoesNotThrow()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        await workspace.DisposeAsync();

        var thrown = Record.Exception(() => canvas.CompareCapture = null);

        Assert.Null(thrown);
    }

    [Fact]
    public async Task AClearedCapture_PaintsNoChromeAndMapsNothing()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        canvas.CompareCapture = null;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        var ctx = new RecordingDrawingContext();
        canvas.PaintForegroundForTest(ctx, new Rectangle(0, 0, LogicalWidth, LogicalHeight));
        canvas.HandleMouseDown(MouseButton.Left, 410, 20);

        Assert.Empty(ctx.Texts);
        Assert.Equal(new PointD(410, 20), tool.Downs[0].Physical);
    }

    [Fact]
    public async Task ADisposedCanvas_StopsListeningToTheDocumentsCompareView()
    {
        var surface = new FakeDocumentSurface();
        var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        var frames = surface.Frames!;
        int updates = frames.UpdateCount;

        canvas.Dispose();
        workspace.CompareView = DevelopCompareView.SideBySide;

        Assert.Equal(updates, frames.UpdateCount);
    }

    [Fact]
    public async Task TheSplitDivider_DragsWithoutReachingTheTool_AndShowsTheResizeCursor()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseMove(401, 10);
        Assert.Equal(CursorType.SizeWE, canvas.Cursor);

        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseMove(200, 300);
        canvas.HandleMouseUp(MouseButton.Left, 200, 300);

        Assert.Equal(0.25, canvas.CompareDivider, 6);
        Assert.Empty(tool.Downs);
        Assert.Empty(tool.Ups);
    }

    [Fact]
    public async Task TheSecondClickOfADoubleClickOnTheSplitDivider_NeverReachesTheTool()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseUp(MouseButton.Left, 400, 300);
        canvas.HandleMouseDoubleClick(MouseButton.Left, 400, 300);
        canvas.HandleMouseUp(MouseButton.Left, 400, 300);

        Assert.Empty(tool.Downs);
        Assert.Empty(tool.Ups);
    }

    [Theory]
    [InlineData(-50, 0.0)]
    [InlineData(900, 1.0)]
    public async Task TheSplitDividerDrag_StopsAtTheCanvasEdges(int dragTo, double expected)
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;

        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseMove(dragTo, 300);
        canvas.HandleMouseUp(MouseButton.Left, dragTo, 300);

        Assert.Equal(expected, canvas.CompareDivider);
    }

    [Fact]
    public async Task APressAwayFromTheSplitDivider_ReachesTheTool_AndTheDividerStaysPut()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 300, 300);
        canvas.HandleMouseMove(100, 300);
        canvas.HandleMouseUp(MouseButton.Left, 100, 300);

        Assert.Single(tool.Downs);
        Assert.Equal(0.5, canvas.CompareDivider);
    }

    [Fact]
    public async Task APressWhereTheDividerWouldBe_ReachesTheTool_WhenTheViewIsSingle()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseUp(MouseButton.Left, 400, 300);

        Assert.Single(tool.Downs);
        Assert.Equal(0.5, canvas.CompareDivider);
    }

    [Fact]
    public async Task LeavingTheCanvas_EndsTheDividerHover()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        canvas.ActiveTool = new PointerLog();
        canvas.HandleMouseMove(400, 10);
        Assert.Equal(CursorType.SizeWE, canvas.Cursor);

        canvas.HandleMouseLeave();
        canvas.RefreshCursor();

        Assert.Equal(CursorType.Cross, canvas.Cursor);
    }

    [Fact]
    public async Task LosingFocusMidDrag_EndsTheDividerDrag()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        canvas.HandleMouseDown(MouseButton.Left, 400, 300);

        canvas.HandleLostFocus();
        canvas.HandleMouseMove(100, 300);

        Assert.Equal(0.5, canvas.CompareDivider);
    }

    [Fact]
    public async Task ResettingInputMidDrag_EndsTheDividerDrag()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        canvas.HandleMouseDown(MouseButton.Left, 400, 300);

        canvas.ResetInput();
        canvas.HandleMouseMove(100, 300);

        Assert.Equal(0.5, canvas.CompareDivider);
    }

    [Fact]
    public async Task TheSplit_LabelsBothSides_UnlessBackslashIsShowingBefore()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;

        var labelled = new RecordingDrawingContext();
        canvas.PaintForegroundForTest(labelled, new Rectangle(0, 0, LogicalWidth, LogicalHeight));
        canvas.CompareBadge = () => "Before";
        var backslash = new RecordingDrawingContext();
        canvas.PaintForegroundForTest(backslash, new Rectangle(0, 0, LogicalWidth, LogicalHeight));

        Assert.Contains(labelled.Texts, t => t.Value == ComparePainter.BeforeText);
        Assert.Contains(labelled.Texts, t => t.Value == ComparePainter.AfterText);
        Assert.DoesNotContain(backslash.Texts, t => t.Value == ComparePainter.AfterText);
        Assert.Single(backslash.Texts, t => t.Value == ComparePainter.BeforeText);
    }

    [Fact]
    public void TheSplitChrome_DrawsNoBadge_WhileBackslashShowsBefore_ButKeepsTheDivider()
    {
        var ctx = new RecordingDrawingContext();
        var layout = CompareLayout.For(new SizeI(800, 600), DevelopCompareView.Split, 0.25);

        ComparePainter.PaintChrome(ctx, new Rectangle(0, 0, 800, 600), layout, 1f, showAfter: false);

        Assert.Empty(ctx.Texts);
        Assert.Equal(2, ctx.Fills.Count(f => f.Y == 0 && f.H == 600 && f.X < 200 && f.X + f.W > 200));
    }

    [Fact]
    public void TheSideBySideChrome_KeepsItsBeforeBadge_WhileBackslashShowsBefore()
    {
        var ctx = new RecordingDrawingContext();
        var layout = CompareLayout.For(new SizeI(800, 600), DevelopCompareView.SideBySide, 0.5);

        ComparePainter.PaintChrome(ctx, new Rectangle(0, 0, 800, 600), layout, 1f, showAfter: false);

        var text = Assert.Single(ctx.Texts);
        Assert.Equal(ComparePainter.BeforeText, text.Value);
        Assert.True(text.X < 400);
    }

    [Fact]
    public void SideBySideBadges_SitAtEachPanesOwnCorner()
    {
        var ctx = new RecordingDrawingContext();
        var layout = CompareLayout.For(new SizeI(800, 600), DevelopCompareView.SideBySide, 0.5);

        ComparePainter.PaintChrome(ctx, new Rectangle(0, 0, 800, 600), layout, 1f, showAfter: true);

        var before = Assert.Single(ctx.Texts, t => t.Value == ComparePainter.BeforeText);
        var after = Assert.Single(ctx.Texts, t => t.Value == ComparePainter.AfterText);
        Assert.True(before.X < 400);
        Assert.True(after.X >= 400);
    }

    [Fact]
    public void TheSplitDivider_IsDrawnAtTheLayoutsDivider_InsideTheArea_AtAnyDpi()
    {
        var area = new Rectangle(10, 20, 800, 600);
        foreach (float dpi in new[] { 1f, 2f })
        {
            var ctx = new RecordingDrawingContext();
            var layout = CompareLayout.For(new SizeI((int)(800 * dpi), (int)(600 * dpi)), DevelopCompareView.Split, 0.25);

            ComparePainter.PaintChrome(ctx, area, layout, dpi, showAfter: true);

            float divider = area.X + (layout.Divider / dpi);
            Assert.Equal(200f, layout.Divider / dpi);
            var plate = Assert.Single(ctx.Fills, f => f.Color == EditorMetrics.ReadoutPlate);
            var line = Assert.Single(ctx.Fills, f => f.Color == EditorMetrics.ReadoutText);
            Assert.Equal(new[] { divider - 1.5f, area.Y, 3f, area.Height }, new[] { plate.X, plate.Y, plate.W, plate.H });
            Assert.Equal(new[] { divider - 0.5f, area.Y, 1f, area.Height }, new[] { line.X, line.Y, line.W, line.H });
            Assert.True(Assert.Single(ctx.Texts, t => t.Value == ComparePainter.BeforeText).X < divider);
            Assert.True(Assert.Single(ctx.Texts, t => t.Value == ComparePainter.AfterText).X > divider);
        }
    }

    [Fact]
    public void TheSideBySideGutter_FillsFromTheDividerToTheRightPane()
    {
        var area = new Rectangle(10, 20, 801, 600);
        var ctx = new RecordingDrawingContext();
        var layout = CompareLayout.For(new SizeI(801, 600), DevelopCompareView.SideBySide, 0.5);

        ComparePainter.PaintChrome(ctx, area, layout, 1f, showAfter: true);

        var gutter = Assert.Single(ctx.Fills);
        Assert.Equal(EditorMetrics.ReadoutPlate, gutter.Color);
        Assert.Equal(area.X + layout.Divider, gutter.X);
        Assert.Equal(layout.ViewportOffset - layout.Divider, gutter.W);
        Assert.Equal(area.Y, gutter.Y);
        Assert.Equal(area.Height, gutter.H);
    }

    [Fact]
    public void TheSideBySideGutter_AtAnEvenWidth_EndsWhereTheAfterPictureStarts()
    {
        var area = new Rectangle(0, 0, 800, 600);
        var ctx = new RecordingDrawingContext();
        var layout = CompareLayout.For(new SizeI(800, 600), DevelopCompareView.SideBySide, 0.5);

        ComparePainter.PaintChrome(ctx, area, layout, 1f, showAfter: true);

        var gutter = Assert.Single(ctx.Fills);
        Assert.Equal((399f, 1f), (gutter.X, gutter.W));
        Assert.True(gutter.X + gutter.W <= layout.ViewportOffset);
    }

    [Fact]
    public async Task SideBySide_ReleaseInEitherPane_ReachesTheToolInViewportCoordinates()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 410, 20);
        canvas.HandleMouseUp(MouseButton.Left, 410, 20);
        canvas.HandleMouseDown(MouseButton.Left, 10, 20);
        canvas.HandleMouseUp(MouseButton.Left, 10, 20);

        Assert.Equal([new PointD(10, 20), new PointD(10, 20)], tool.Ups.Select(e => e.Physical));
    }

    /// <summary>A window at <paramref name="scale"/>, with no HWND, holding <paramref name="canvas"/>. The canvas reads
    /// its DPI scale from this ancestor.</summary>
    private static Window WindowAt(float scale, CanvasControl canvas)
    {
        var window = new Window();
        typeof(Window)
            .GetMethod("SetScalesForTest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [scale, 1f]);
        window.Add(canvas);
        return window;
    }

    [Fact]
    public async Task SideBySide_AtOneAndAHalf_SpecsTheRightPane_AndMapsBothPanesOntoIt()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        using var window = WindowAt(1.5f, canvas);
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        workspace.CompareView = DevelopCompareView.SideBySide;

        Assert.Equal(new SizeI(600, 900), surface.Frames!.LastSpec!.Value.OutputPixels);

        canvas.HandleMouseDown(MouseButton.Left, 410, 20);
        canvas.HandleMouseUp(MouseButton.Left, 410, 20);
        canvas.HandleMouseDown(MouseButton.Left, 10, 20);
        canvas.HandleMouseUp(MouseButton.Left, 10, 20);

        Assert.Equal([new PointD(15, 30), new PointD(15, 30)], tool.Downs.Select(e => e.Physical));
    }

    [Fact]
    public async Task TheSplitDivider_AtOneAndAHalf_IsGrabbedAndDraggedInPhysicalPixels()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        using var window = WindowAt(1.5f, canvas);
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseMove(200, 300);
        canvas.HandleMouseUp(MouseButton.Left, 200, 300);

        Assert.Equal(0.25, canvas.CompareDivider, 6);
        Assert.Empty(tool.Downs);
    }

    [Fact]
    public async Task SideBySide_APressOnAnOddWidthsGutter_LandsOnTheBeforePanesLastColumn()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = new CanvasControl(post: action => action()) { Width = 801, Height = LogicalHeight };
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 400, 20);
        canvas.HandleMouseUp(MouseButton.Left, 400, 20);

        Assert.Equal(new PointD(399, 20), tool.Downs[0].Physical);
    }

    [Fact]
    public async Task LeavingSplitUnderAStillPointer_EndsTheDividerCursor()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        canvas.ActiveTool = new PointerLog();
        canvas.HandleMouseMove(400, 10);
        Assert.Equal(CursorType.SizeWE, canvas.Cursor);

        workspace.CompareView = DevelopCompareView.Single;

        Assert.Equal(CursorType.Cross, canvas.Cursor);
    }

    [Fact]
    public async Task SideBySide_ADragStartedInTheRightPane_KeepsThatPaneAcrossTheGutter()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 410, 20);
        canvas.HandleMouseMove(399, 20);
        canvas.HandleMouseUp(MouseButton.Left, 399, 20);

        Assert.Equal(new PointD(-1, 20), Assert.Single(tool.Ups).Physical);
    }

    [Fact]
    public async Task SideBySide_ADragStartedInTheLeftPane_KeepsThatPaneIntoTheRight_AndTheNextPressLatchesAgain()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        var tool = new PointerLog();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 10, 20);
        canvas.HandleMouseUp(MouseButton.Left, 401, 20);
        canvas.HandleMouseDown(MouseButton.Left, 410, 20);

        Assert.Equal(new PointD(401, 20), Assert.Single(tool.Ups).Physical);
        Assert.Equal(new PointD(10, 20), tool.Downs[1].Physical);
    }

    [Theory]
    [InlineData("release")]
    [InlineData("reset")]
    [InlineData("focus")]
    public async Task SideBySide_AReleaseAResetOrLostFocus_DropsTheLatchedPane(string ending)
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(2000, 1000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.SideBySide;
        canvas.ApplyView(new CanvasViewState(0.5, new PointD(30, 40)));
        canvas.ActiveTool = new PointerLog();
        canvas.HandleMouseDown(MouseButton.Left, 10, 20);

        switch (ending)
        {
            case "release":
                canvas.HandleMouseUp(MouseButton.Left, 10, 20);
                break;
            case "reset":
                canvas.ResetInput();
                break;
            default:
                canvas.HandleLostFocus();
                break;
        }
        canvas.HandleMouseMove(410, 100);

        Assert.Equal(workspace.View.ScreenToDocument(new PointD(10, 100)), canvas.HoverDocumentPoint);
    }

    [Fact]
    public async Task Split_SharesTheWholeCanvas_SoNothingIsRespecced()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var frames = surface.Frames!;
        int updates = frames.UpdateCount;
        using var capture = NewCapture(canvas);

        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;

        Assert.Equal(updates, frames.UpdateCount);
    }

    [Fact]
    public async Task ReleasingTheSplitDivider_EndsTheDrag()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseMove(200, 300);
        canvas.HandleMouseUp(MouseButton.Left, 200, 300);

        canvas.HandleMouseMove(100, 300);

        Assert.Equal(0.25, canvas.CompareDivider, 6);
    }

    [Fact]
    public async Task AModalGesture_KeepsAPressOnTheSplitDivider()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        var tool = new PointerLog();
        var gesture = new PointerLog();
        canvas.ActiveTool = tool;
        canvas.ActiveGesture = gesture;

        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseMove(100, 300);
        canvas.HandleMouseUp(MouseButton.Left, 100, 300);

        Assert.Single(gesture.Downs);
        Assert.Equal(0.5, canvas.CompareDivider);
    }

    [Fact]
    public async Task ASpaceHeldPress_PansInsteadOfGrabbingTheSplitDivider()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        workspace.CompareView = DevelopCompareView.Split;
        canvas.SpaceKeyProbe = () => true;

        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseMove(100, 300);

        Assert.True(canvas.Input.IsPanning);
        Assert.Equal(0.5, canvas.CompareDivider);
    }

    [Fact]
    public async Task EachPanesBackdrop_IsPaintedWithinItsOwnRectangle()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        using var capture = NewCapture(canvas);
        canvas.CompareCapture = capture;
        var whole = new Rectangle(0, 0, LogicalWidth, LogicalHeight);

        var split = new RecordingDrawingContext();
        workspace.CompareView = DevelopCompareView.Split;
        canvas.PaintContentForTest(split, whole);
        var sideBySide = new RecordingDrawingContext();
        workspace.CompareView = DevelopCompareView.SideBySide;
        canvas.PaintContentForTest(sideBySide, whole);

        var panes = CompareLayout.For(new SizeI(LogicalWidth, LogicalHeight), DevelopCompareView.SideBySide, 0.5);
        Assert.Equal([(0f, (float)LogicalWidth)], SurroundSpans(split));
        Assert.Equal(
            [(0f, (float)panes.ViewportOffset), ((float)panes.ViewportOffset, (float)panes.Viewport.Width)],
            SurroundSpans(sideBySide)
        );
    }

    private static List<(float X, float Width)> SurroundSpans(RecordingDrawingContext ctx) =>
        [.. ctx.Fills.Where(f => f.H == LogicalHeight).Select(f => (f.X, f.W))];

    private static CompareCapture NewCapture(CanvasControl canvas) =>
        new(
            _ => Task.CompletedTask,
            () => DevelopCompareMode.Off,
            _ => { },
            () => { },
            canvas.Invalidate,
            ex => Assert.Fail(ex.Message),
            (_, ct) => Task.Delay(Timeout.Infinite, ct)
        );

    private static CanvasControl NewCanvas() => new(post: action => action()) { Width = LogicalWidth, Height = LogicalHeight };

    private static EditorDocument NewWorkspace(FakeDocumentSurface surface) =>
        new(surface, "photo.jpg", post: action => action());

    private sealed class PointerLog : IToolController
    {
        public List<CanvasPointerEvent> Downs { get; } = [];

        public List<CanvasPointerEvent> Ups { get; } = [];

        public ToolId Id => ToolId.Hand;

        public CustomCursor? Cursor => null;

        public CursorType SystemCursor => CursorType.Cross;

        public ToolOptionsViewModel? Options => null;

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) => Downs.Add(e);

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e) => Ups.Add(e);

        public bool HandleKey(in KeyChord chord) => false;

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }
}
