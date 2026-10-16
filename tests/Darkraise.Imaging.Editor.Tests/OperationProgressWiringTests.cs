using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §7.5 and §9: the canvas overlay draws the session's running operation unless the host opts out.</summary>
public sealed class OperationProgressWiringTests
{
    [Fact]
    public void DrawOperationProgress_DefaultsToTrue()
    {
        var options = new EditorSessionOptions
        {
            Clipboard = new ClipboardService(new FakeClipboardTransport(), new FakeClipboardPort()),
        };

        Assert.True(options.DrawOperationProgress);
    }

    [Fact]
    public async Task TheSession_CarriesTheOption()
    {
        await using var h = new EditorTestHost();

        Assert.True(h.Session.DrawOperationProgress);
    }

    [Fact]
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

    [Fact]
    public async Task DisposingTheWorkspace_TakesThePieceOut()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var overlay = workspace.CanvasHost.Overlay;

        workspace.Dispose();

        Assert.Empty(overlay.Children.OfType<OperationProgressOverlay>());
    }

    [Fact]
    public async Task DisposingTheWorkspace_ReleasesThePiecesSubscriptionToTheTracker()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var piece = Assert.Single(workspace.CanvasHost.Overlay.Children.OfType<OperationProgressOverlay>());

        workspace.Dispose();
        using var scope = h.Session.Operations.Begin("Export", cancel: null, longRunning: true);

        Assert.False(piece.Visible);
    }
}
