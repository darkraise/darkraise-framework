using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §7.5 and §9: the canvas overlay draws the session's running operation unless the host opts out.</summary>
public sealed class OperationProgressWiringTests
{
    [EditorFact]
    public void DrawOperationProgress_DefaultsToTrue()
    {
        var options = new EditorSessionOptions
        {
            Clipboard = new ClipboardService(new FakeClipboardTransport(), new FakeClipboardPort()),
        };

        Assert.True(options.DrawOperationProgress);
    }

    [EditorFact]
    public async Task TheSession_CarriesTheOption()
    {
        await using var h = new EditorTestHost();

        Assert.True(h.Session.DrawOperationProgress);
    }

    [EditorFact]
    public async Task TheCanvasOverlay_HoldsTheProgressPiece_AndShowsARunningOperation()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var piece = Assert.Single(workspace.CanvasHost.Overlay.Children.OfType<OperationProgressOverlay>());
        Assert.False(piece.Visible);

        using var scope = h.Session.Operations.Begin("Export", cancel: null, longRunning: true);

        Assert.True(piece.Visible);
        Assert.Equal("Export", piece.NameText);
    }

    [EditorFact]
    public async Task DisposingTheWorkspace_TakesThePieceOut()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var overlay = workspace.CanvasHost.Overlay;

        workspace.Dispose();

        Assert.Empty(overlay.Children.OfType<OperationProgressOverlay>());
    }

    [EditorFact]
    public async Task DisposingTheWorkspace_ReleasesThePiecesSubscriptionToTheTracker()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var piece = Assert.Single(workspace.CanvasHost.Overlay.Children.OfType<OperationProgressOverlay>());

        workspace.Dispose();
        using var scope = h.Session.Operations.Begin("Export", cancel: null, longRunning: true);

        Assert.False(piece.Visible);
    }

    /// <summary>How many progress pieces follow <paramref name="tracker"/>, read off its collection's own event.</summary>
    internal static int TrackerFollowers(OperationTracker tracker) =>
        (
            (NotifyCollectionChangedEventHandler?)
                typeof(ObservableCollection<RunningOperation>)
                    .GetField(
                        nameof(ObservableCollection<RunningOperation>.CollectionChanged),
                        BindingFlags.Instance | BindingFlags.NonPublic
                    )!
                    .GetValue(tracker.Running)
        )
            ?.GetInvocationList()
            .Count(d => d.Target is OperationProgressSource)
        ?? 0;

    [EditorFact]
    public async Task AWorkspaceWhoseConstructorThrows_LeavesNothingFollowingTheTracker()
    {
        await using var h = new EditorTestHost();
        ImageEditorWorkspace.FaultBeforeAttachForTest = _ => throw new InvalidOperationException("late fault");
        try
        {
            Assert.Throws<InvalidOperationException>(() => new ImageEditorWorkspace(h.Session, h.Documents));
        }
        finally
        {
            ImageEditorWorkspace.FaultBeforeAttachForTest = null;
        }

        Assert.Equal(0, TrackerFollowers(h.Session.Operations));
    }

    [EditorFact]
    public async Task WhenTheHostDrawsItsOwnProgress_TheOverlayHoldsNoPiece_AndNothingFollowsTheTracker()
    {
        await using var h = new EditorTestHost(drawOperationProgress: false);
        var workspace = h.AddWorkspace();

        Assert.False(h.Session.DrawOperationProgress);
        Assert.Empty(workspace.CanvasHost.Overlay.Children.OfType<OperationProgressOverlay>());
        Assert.Equal(0, TrackerFollowers(h.Session.Operations));
    }
}
