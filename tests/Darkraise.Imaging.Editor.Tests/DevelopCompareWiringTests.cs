using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §6.5 between the Develop session, the canvas and the backslash toggle.</summary>
public sealed class DevelopCompareWiringTests
{
    // Large enough that the first-display fit lands below 100%, where a frame is the canvas's own 800 x 600.
    private static FakeDocumentSurface NewSurface() => new() { CanvasSize = new SizeI(1600, 1200) };

    [EditorFact]
    public async Task ChoosingSplit_StartsACaptureTheBadgeDoesNotReport_AndSingleEndsIt()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var capture = Assert.IsType<CompareCapture>(workspace.Canvas.CompareCapture);
        Assert.False(capture.Enabled);

        document.CompareView = DevelopCompareView.Split;

        Assert.True(capture.Enabled);
        Assert.Equal(CompareCapturePhase.Capturing, capture.Phase);
        Assert.Equal(DevelopCompareMode.Before, surface.DevelopPort.CompareMode);
        Assert.Null(workspace.Canvas.CompareBadge!());

        document.CompareView = DevelopCompareView.Single;
        await capture.DrainForTest();

        Assert.False(capture.Enabled);
        Assert.Equal(DevelopCompareMode.Off, surface.DevelopPort.CompareMode);
    }

    [EditorFact]
    public async Task Backslash_SettlesACaptureFirst_ThenShowsThePersonsBefore()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var capture = workspace.Canvas.CompareCapture!;
        document.CompareView = DevelopCompareView.Split;
        Assert.Equal(CompareCapturePhase.Capturing, capture.Phase);

        await workspace.Commands.InvokeAsync(CommandId.ToggleDevelopCompare);

        // The capture's Before, its Off, then the person's own Before: the press was not swallowed by the capture.
        Assert.Equal(3, surface.DevelopPort.CompareChangeCount);
        Assert.Equal(DevelopCompareMode.Before, surface.DevelopPort.CompareMode);
        Assert.False(capture.OwnsCompare);
        Assert.Equal("Before", workspace.Canvas.CompareBadge!());
    }

    [EditorFact]
    public async Task BackslashOff_LetsTheCaptureRunAgain_OncePresentingHasResumed()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var capture = workspace.Canvas.CompareCapture!;
        document.CompareView = DevelopCompareView.Split;
        await workspace.Commands.InvokeAsync(CommandId.ToggleDevelopCompare);

        await workspace.Commands.InvokeAsync(CommandId.ToggleDevelopCompare);

        Assert.Equal(DevelopCompareMode.Off, surface.DevelopPort.CompareMode);
        Assert.Equal(CompareCapturePhase.Resuming, capture.Phase);

        Present(workspace, FullFrame());
        await capture.DrainForTest();

        Assert.Equal(CompareCapturePhase.Capturing, capture.Phase);
        Assert.Equal(DevelopCompareMode.Before, surface.DevelopPort.CompareMode);
        Assert.Null(workspace.Canvas.CompareBadge!());
    }

    [EditorFact]
    public async Task EditInEditor_SettlesACaptureBeforeTheBakeStarts()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var capture = workspace.Canvas.CompareCapture!;
        document.CompareView = DevelopCompareView.SideBySide;
        Assert.True(capture.OwnsCompare);
        surface.DevelopPort.HoldCommit = true;

        var commit = workspace.Commands.InvokeAsync(CommandId.CommitDevelop);

        Assert.True(surface.DevelopPort.CommitIsPending);
        Assert.Equal(DevelopCompareMode.Off, surface.DevelopPort.CompareMode);
        Assert.False(capture.OwnsCompare);

        surface.DevelopPort.CompleteCommit();
        await commit;

        Assert.Null(workspace.Canvas.CompareCapture);
    }

    [EditorFact]
    public async Task EditInEditor_WaitsForTheCapturesOffBeforeTheBakeStarts()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        document.CompareView = DevelopCompareView.SideBySide;
        var port = surface.DevelopPort;
        port.HoldCompare = true;
        port.HoldCommit = true;

        var commit = workspace.Commands.InvokeAsync(CommandId.CommitDevelop);

        Assert.True(port.CompareIsPending);
        Assert.Equal(0, port.CommitCount);

        // Completed off the UI thread, the held gate lets its awaiter finish inline, so whatever it updates or posts
        // to this test's UI thread is done or queued before the test resumes.
        await Task.Run(port.CompleteCompare, TestContext.Current.CancellationToken);

        Assert.Equal(1, port.CommitCount);
        Assert.Equal(DevelopCompareMode.Off, port.CompareMode);

        port.CompleteCommit();
        await commit;
    }

    [EditorFact]
    public async Task LeavingDevelop_TakesTheCaptureAndTheBadgeOffTheCanvas()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        document.CompareView = DevelopCompareView.Split;

        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Null(workspace.Canvas.CompareCapture);
        Assert.Null(workspace.Canvas.CompareBadge);
        Assert.Equal(DevelopCompareMode.Off, surface.DevelopPort.CompareMode);
    }

    [EditorFact]
    public async Task SwitchingTheActiveDocument_TakesTheCaptureOffTheCanvas_AndTheOtherDocumentsFramesPass()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var capture = workspace.Canvas.CompareCapture!;
        document.CompareView = DevelopCompareView.Split;
        Assert.Equal(DevelopCompareMode.Before, surface.DevelopPort.CompareMode);
        var otherSurface = NewSurface();
        await using var other = new EditorDocument(otherSurface, "other.png", post: a => a());

        h.Documents.Add(other);

        Assert.Null(workspace.Canvas.CompareCapture);
        Assert.Equal(DevelopCompareMode.Off, surface.DevelopPort.CompareMode);
        Assert.Equal(CompareCapturePhase.Idle, capture.Phase);
        Present(workspace, new FakeFramePayload(new byte[16], 8, new RectI(0, 0, 2, 2), preview: true));
        // Only a presented frame gives a pan something to offset from, so a non-zero pending offset proves the other
        // document's frame reached the screen instead of being withheld by the old capture.
        var view = other.View;
        workspace.Canvas.ApplyView(
            new CanvasViewState(view.Scale, new PointD(view.DocumentOrigin.X + 10, view.DocumentOrigin.Y))
        );
        Assert.NotEqual(new PointD(0, 0), workspace.Canvas.PendingPanOffset);
    }

    [EditorFact]
    public async Task ComingBackToADevelopingDocument_GivesItAFreshCapture_FollowingItsCompareView()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var first = workspace.Canvas.CompareCapture!;
        document.CompareView = DevelopCompareView.SideBySide;
        await using var other = new EditorDocument(NewSurface(), "other.png", post: a => a());
        h.Documents.Add(other);

        h.Documents.SetActive(document);
        await workspace.DevelopSessions.DrainForTest();

        var second = Assert.IsType<CompareCapture>(workspace.Canvas.CompareCapture);
        Assert.NotSame(first, second);
        Assert.True(second.Enabled);
        Assert.Equal(CompareCapturePhase.Capturing, second.Phase);
    }

    [EditorFact]
    public async Task ASliderMove_RearmsACaptureInFlight_ButLeavesAFinishedCacheCurrent()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var capture = workspace.Canvas.CompareCapture!;
        var model = ModelOf(workspace);
        document.CompareView = DevelopCompareView.Split;
        int framesAsked = surface.Frames!.FullFrameCount;

        model.ExposureEv = 1.0;

        Assert.True(surface.Frames.FullFrameCount > framesAsked);
        Assert.Equal(CompareCapturePhase.Capturing, capture.Phase);

        Present(workspace, FullFrame());
        Present(workspace, FullFrame());
        Assert.True(capture.IsCurrent);

        model.ExposureEv = 2.0;

        Assert.True(capture.IsCurrent);
    }

    [EditorFact]
    public async Task ACropMove_MarksAFinishedCacheStale()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var capture = workspace.Canvas.CompareCapture!;
        var model = ModelOf(workspace);
        // Crop mode first: entering it refits the canvas, which would mark the cache stale for its own reasons.
        model.CropMode = true;
        document.CompareView = DevelopCompareView.Split;
        Present(workspace, FrameFor(surface));
        Present(workspace, FrameFor(surface));
        Assert.True(capture.IsCurrent);

        model.SetCrop(0, new RectD(10, 10, 300, 200));

        Assert.False(capture.IsCurrent);
    }

    [EditorFact]
    public async Task AnotherDocumentsCompareView_DoesNotSwitchTheShownCapture()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        await using var first = new EditorDocument(NewSurface(), "first.png", post: a => a());
        await EnterDevelopAsync(h, workspace, first);
        await using var second = new EditorDocument(NewSurface(), "second.png", post: a => a());
        await EnterDevelopAsync(h, workspace, second);
        var capture = workspace.Canvas.CompareCapture!;

        first.CompareView = DevelopCompareView.Split;

        Assert.False(capture.Enabled);
        Assert.Equal(CompareCapturePhase.Idle, capture.Phase);
    }

    [EditorFact]
    public async Task WhileACommitBakes_ACropMoveStartsNoCapture()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var capture = workspace.Canvas.CompareCapture!;
        var model = ModelOf(workspace);
        document.CompareView = DevelopCompareView.Split;
        surface.DevelopPort.HoldCommit = true;
        var commit = workspace.Commands.InvokeAsync(CommandId.CommitDevelop);
        Assert.True(surface.DevelopPort.CommitIsPending);
        int changes = surface.DevelopPort.CompareChangeCount;

        model.SetCrop(0, new RectD(10, 10, 300, 200));
        Present(workspace, FullFrame());
        await capture.DrainForTest();

        Assert.Equal(changes, surface.DevelopPort.CompareChangeCount);
        Assert.Equal(DevelopCompareMode.Off, surface.DevelopPort.CompareMode);

        surface.DevelopPort.CompleteCommit();
        await commit;
    }

    [EditorFact]
    public async Task WhileThePersonsBeforeIsUp_ChoosingSplitStartsNoCapture()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var capture = workspace.Canvas.CompareCapture!;
        await workspace.Commands.InvokeAsync(CommandId.ToggleDevelopCompare);
        int changes = surface.DevelopPort.CompareChangeCount;

        document.CompareView = DevelopCompareView.Split;
        await capture.DrainForTest();

        Assert.Equal(changes, surface.DevelopPort.CompareChangeCount);
        Assert.Equal(DevelopCompareMode.Before, surface.DevelopPort.CompareMode);
        Assert.Equal("Before", workspace.Canvas.CompareBadge!());
    }

    [EditorFact]
    public async Task ComingBackWhileThePersonsBeforeIsUp_TheFreshCaptureArmsNoDebounce()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        workspace.DevelopSessions.CompareDelayForTest = (_, ct) => Task.Delay(Timeout.Infinite, ct);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        await workspace.Commands.InvokeAsync(CommandId.ToggleDevelopCompare);
        Assert.Equal(DevelopCompareMode.Before, surface.DevelopPort.CompareMode);
        await using var other = new EditorDocument(NewSurface(), "other.png", post: a => a());
        h.Documents.Add(other);

        h.Documents.SetActive(document);
        await workspace.DevelopSessions.DrainForTest();
        var capture = Assert.IsType<CompareCapture>(workspace.Canvas.CompareCapture);

        document.CompareView = DevelopCompareView.Split;

        Assert.Equal(CompareCapturePhase.Idle, capture.Phase);
        Assert.Equal(DevelopCompareMode.Before, surface.DevelopPort.CompareMode);
        Assert.Equal("Before", workspace.Canvas.CompareBadge!());
    }

    [EditorFact]
    public async Task WhileTheCaptureHoldsBefore_PresetHoverIsWithheld_AndReleasedWhenItEnds()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var presets = PresetsOf(workspace);
        Assert.False(presets.SuppressPreview);

        document.CompareView = DevelopCompareView.Split;

        Assert.True(presets.SuppressPreview);

        document.CompareView = DevelopCompareView.Single;

        Assert.False(presets.SuppressPreview);
    }

    private static ImageEditorWorkspace NewWorkspace(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        workspace.DevelopSessions.CompareDelayForTest = (_, _) => Task.CompletedTask;
        return workspace;
    }

    private static async Task EnterDevelopAsync(EditorTestHost h, ImageEditorWorkspace workspace, EditorDocument document)
    {
        h.Documents.Add(document);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(workspace.DevelopSessions.IsDeveloping(document));
    }

    private static DevelopPanelViewModel ModelOf(ImageEditorWorkspace workspace) => workspace.DevelopSessions.ModelForTest!;

    // The workspace's canvas posts frames through the message loop, which a headless test does not run; this is the
    // pump's own last step.
    private static void Present(ImageEditorWorkspace workspace, FakeFramePayload payload) =>
        _ = workspace.Canvas.ApplyFrameForTest(payload, payload.DirtyRect);

    private static DevelopPresetsViewModel PresetsOf(ImageEditorWorkspace workspace) => workspace.DevelopSessions.PresetsForTest!;

    private static FakeFramePayload FullFrame() => new(new byte[800 * 600 * 4], 800 * 4, new RectI(0, 0, 800, 600));

    private static FakeFramePayload FrameFor(FakeDocumentSurface surface)
    {
        var size = surface.Frames!.LastSpec!.Value.OutputPixels;
        return new(new byte[size.Width * size.Height * 4], size.Width * 4, new RectI(0, 0, size.Width, size.Height));
    }
}
