using System.Reflection;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class DevelopHistogramWiringTests
{
    [EditorFact]
    public async Task EnteringDevelop_PutsTheHistogramAboveThePanel_AndLeavingRemovesIt()
    {
        await using var h = new EditorTestHost();
        var registry = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(registry);
        await h.OpenAsync(MinimalHostTests.Fixture(), registry);

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        var host = workspace.Panels.DevelopHost;
        var histogram = Assert.IsType<DevelopHistogramView>(host.Children[0]);
        Assert.Matches(@"^\d+ × \d+ px · (8|16)-bit$", histogram.Info);

        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.DoesNotContain(host.Children, c => c is DevelopHistogramView);
    }

    [EditorFact]
    public async Task EnteringAndLeavingDevelop_WithTheColumnHistogramOpen_KeepsTheHistogramMeasured()
    {
        await using var h = new EditorTestHost();
        var registry = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(registry);
        await h.OpenAsync(MinimalHostTests.Fixture(), registry);
        Assert.True(workspace.Panels.HistogramGroup.IsOpen);
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();

        // The Develop histogram withdrew its own request; the column histogram's is still there.
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));
    }

    [EditorFact]
    public async Task WithTheColumnHistogramCollapsed_LeavingDevelopStopsTheMeasure()
    {
        await using var h = new EditorTestHost();
        var registry = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(registry);
        await h.OpenAsync(MinimalHostTests.Fixture(), registry);
        workspace.Panels.HistogramGroup.IsOpen = false;
        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));
    }

    private static int CoordinatorListeners(ImageEditorWorkspace workspace) =>
        (
            (EventHandler?)
                typeof(CanvasControl)
                    .GetField(nameof(CanvasControl.AnalysisUpdated), BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(workspace.Canvas)
        )
            ?.GetInvocationList()
            .Count(d => d.Target is DevelopSessionCoordinator)
        ?? 0;

    [EditorFact]
    public async Task LeavingDevelop_StopsTheCoordinatorListeningForAnalyses()
    {
        await using var h = new EditorTestHost();
        var registry = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(registry);
        await h.OpenAsync(MinimalHostTests.Fixture(), registry);

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.Equal(1, CoordinatorListeners(workspace));

        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(0, CoordinatorListeners(workspace));
    }
}
