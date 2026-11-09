using System.ComponentModel;
using Darkraise.Imaging;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class EditorDocumentTests
{
    private static EditorDocument New(
        FakeDocumentSurface surface,
        Action<Action>? post = null,
        string? filePath = null,
        SourceContext? source = null
    ) => new(surface, filePath is null ? "Untitled-1" : Path.GetFileName(filePath), filePath, source, post ?? (a => a()));

    [Fact]
    public void EnsureFrames_BuildsTheSpecFromTheCurrentViewState()
    {
        var surface = new FakeDocumentSurface();
        var workspace = New(surface);
        workspace.View = new CanvasViewState(0.5, new PointD(10, 20));

        workspace.EnsureFrames(new SizeI(800, 600), MonitorProfileId.Default);

        Assert.NotNull(surface.LastSpec);
        var spec = surface.LastSpec!.Value;
        Assert.Equal(new RectD(10, 20, 1600, 1200), spec.DocumentRect);
        Assert.Equal(0.5, spec.Scale);
        Assert.Equal(new SizeI(800, 600), spec.OutputPixels);
        Assert.Equal(MonitorProfileId.Default, spec.Monitor);
    }

    [Fact]
    public void EnsureFrames_OnAnInactiveWorkspace_SuspendsTheNewSourceImmediately()
    {
        var surface = new FakeDocumentSurface();
        var workspace = New(surface);

        var frames = (TrackingFrameSource)workspace.EnsureFrames(new SizeI(320, 240), MonitorProfileId.Default);

        // A fresh ViewportView starts unsuspended with a full frame already pending
        // (Viewports/ViewportView.cs:14), so a background tab renders unless this suspends it.
        Assert.Equal(1, frames.SuspendCount);
        Assert.Equal(0, frames.ResumeCount);
    }

    [Fact]
    public void EnsureFrames_OnAnActiveWorkspace_LeavesTheNewSourceRunning()
    {
        var surface = new FakeDocumentSurface();
        var workspace = New(surface);
        workspace.Activate();

        var frames = (TrackingFrameSource)workspace.EnsureFrames(new SizeI(320, 240), MonitorProfileId.Default);

        Assert.Equal(0, frames.SuspendCount);
    }

    [Fact]
    public void EnsureFrames_Again_UpdatesTheExistingSource_WithoutASecondFullFrameRequest()
    {
        var surface = new FakeDocumentSurface();
        var workspace = New(surface);
        var first = workspace.EnsureFrames(new SizeI(320, 240), MonitorProfileId.Default);

        var second = workspace.EnsureFrames(new SizeI(640, 480), MonitorProfileId.Default);

        Assert.Same(first, second);
        Assert.Equal(1, surface.CreateFrameSourceCount);
        var frames = (TrackingFrameSource)second;
        Assert.Equal(1, frames.UpdateCount);
        Assert.NotNull(frames.LastSpec);
        Assert.Equal(new SizeI(640, 480), frames.LastSpec!.Value.OutputPixels);
        // ViewportView.Update already re-sizes the pool AND calls RequestFullFrame internally
        // (Viewports/ViewportView.cs:27-33). A second request here would double the work.
        Assert.Equal(0, frames.FullFrameCount);
    }

    [Fact]
    public void Activate_ResumesAndRequestsAFullFrame_AndIsIdempotent()
    {
        var surface = new FakeDocumentSurface();
        var workspace = New(surface);
        var frames = (TrackingFrameSource)workspace.EnsureFrames(new SizeI(320, 240), MonitorProfileId.Default);

        workspace.Activate();
        workspace.Activate();

        Assert.True(workspace.IsActive);
        Assert.Equal(1, frames.ResumeCount);
        Assert.Equal(1, frames.FullFrameCount); // doc 01's amended resume contract
    }

    [Fact]
    public void Deactivate_SuspendsTheSource_AndIsIdempotent()
    {
        var surface = new FakeDocumentSurface();
        var workspace = New(surface);
        var frames = (TrackingFrameSource)workspace.EnsureFrames(new SizeI(320, 240), MonitorProfileId.Default);
        workspace.Activate();

        workspace.Deactivate();
        workspace.Deactivate();

        Assert.False(workspace.IsActive);
        Assert.Equal(2, frames.SuspendCount); // one at creation while inactive, one here
    }

    [Fact]
    public void SurfaceDirtyChanged_IsMarshalled_NotAppliedOnTheRaisingThread()
    {
        var pending = new Queue<Action>();
        var surface = new FakeDocumentSurface();
        var workspace = New(surface, post: pending.Enqueue);
        var raised = new List<string?>();
        ((INotifyPropertyChanged)workspace).PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        surface.RaiseDirtyChanged(true);

        // HistoryLog raises Changed on an engine thread and swallows every handler exception
        // (History/HistoryLog.cs:634-638), so touching the view-model here is both a threading
        // violation (doc 00 rule 5) and silent when it goes wrong.
        Assert.False(workspace.IsDirty);
        Assert.Empty(raised);

        pending.Dequeue()();

        Assert.True(workspace.IsDirty);
        Assert.Equal(["IsDirty"], raised);
    }

    [Fact]
    public void HasPendingDevelopEdits_DrivesIsDirty_AndRaisesItOnlyWhenItMoves()
    {
        var surface = new FakeDocumentSurface();
        var document = new EditorDocument(surface, "a.png", post: action => action());
        var raised = new List<string?>();
        ((INotifyPropertyChanged)document).PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        document.HasPendingDevelopEdits = true;
        Assert.True(document.IsDirty);
        surface.RaiseDirtyChanged(true);
        document.HasPendingDevelopEdits = false;
        Assert.True(document.IsDirty);
        surface.RaiseDirtyChanged(false);

        Assert.False(document.IsDirty);
        Assert.Equal(
            [
                nameof(EditorDocument.HasPendingDevelopEdits),
                nameof(EditorDocument.IsDirty),
                nameof(EditorDocument.HasPendingDevelopEdits),
                nameof(EditorDocument.IsDirty),
            ],
            raised
        );
    }

    [Fact]
    public async Task DisposeAsync_SuspendsThenClosesThenDisposesFrames_InThatOrder()
    {
        var log = new List<string>();
        var surface = new FakeDocumentSurface(log);
        var workspace = New(surface);
        var frames = (TrackingFrameSource)workspace.EnsureFrames(new SizeI(320, 240), MonitorProfileId.Default);
        log.Clear();
        workspace.Activate();
        log.Clear();

        await workspace.DisposeAsync();
        await workspace.DisposeAsync();

        // Suspend first so the engine stops publishing; close next so RenderDirector.Dispose cancels
        // in-flight renders (Documents/Document.cs:703); dispose the source last so the ViewportView
        // is torn down only once nothing can schedule into it.
        Assert.Equal(["suspend", "close", "dispose"], log);
        Assert.Equal(1, surface.CloseCount);
        Assert.Equal(1, frames.DisposeCount);
    }

    [Fact]
    public async Task DisposeAsync_WhenEngineCloseFaults_StillDisposesTheFrameSource()
    {
        var surface = new FakeDocumentSurface { CloseThrows = new InvalidOperationException() };
        var workspace = New(surface);
        var frames = (TrackingFrameSource)workspace.EnsureFrames(new SizeI(320, 240), MonitorProfileId.Default);

        // DocumentRegistry.CloseAsync removes the workspace before disposing it, so a faulted
        // engine close is the last chance to release the ViewportView — a leak here pins three
        // full viewport buffers in MemoryManager for the rest of the session.
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await workspace.DisposeAsync());

        Assert.Equal(1, frames.DisposeCount);
        Assert.Null(workspace.Frames);
    }

    [Fact]
    public async Task DisposeAsync_StopsListeningToTheSurface()
    {
        var pending = new Queue<Action>();
        var surface = new FakeDocumentSurface();
        var workspace = New(surface, post: pending.Enqueue);

        await workspace.DisposeAsync();
        surface.RaiseDirtyChanged(true);

        Assert.Empty(pending);
        Assert.False(workspace.IsDirty);
    }

    [Fact]
    public void SettingDisplayTitleAndFilePath_RaisesPropertyChangedForEach()
    {
        var surface = new FakeDocumentSurface();
        var workspace = New(surface);
        var raised = new List<string?>();
        ((INotifyPropertyChanged)workspace).PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        // Save As turns "Untitled-1" into a real file: both must be observable or the tab
        // adapter would announce a change and re-read an unchanged value.
        workspace.DisplayTitle = "photo.dfp";
        workspace.FilePath = @"C:\Shoots\2026-07\photo.dfp";

        Assert.Equal("photo.dfp", workspace.DisplayTitle);
        Assert.Equal(@"C:\Shoots\2026-07\photo.dfp", workspace.FilePath);
        Assert.Equal(["DisplayTitle", "FilePath"], raised);
    }

    [Fact]
    public void SettingDisplayTitle_ToEmpty_Throws()
    {
        var surface = new FakeDocumentSurface();
        var workspace = New(surface);

        Assert.Throws<ArgumentException>(() => workspace.DisplayTitle = "");

        Assert.Equal("Untitled-1", workspace.DisplayTitle);
    }

    [Fact]
    public void Constructor_CarriesTitlePathAndSourceContext()
    {
        var surface = new FakeDocumentSurface();
        var context = new SourceContext(@"C:\Shoots\2026-07");

        var workspace = New(surface, filePath: @"C:\Shoots\2026-07\photo.png", source: context);

        Assert.Equal("photo.png", workspace.DisplayTitle);
        Assert.Equal(@"C:\Shoots\2026-07\photo.png", workspace.FilePath);
        Assert.Equal(context, workspace.Source);
        Assert.Same(surface, workspace.Surface);
        Assert.Equal(1.0, workspace.View.Scale); // opens at 100%
    }

    [Fact]
    public void SourceFingerprint_ComesFromTheSurface()
    {
        Assert.Null(New(new FakeDocumentSurface()).SourceFingerprint);
        Assert.Equal("fp", New(new FakeDocumentSurface { SourceFingerprint = "fp" }).SourceFingerprint);
    }
}
