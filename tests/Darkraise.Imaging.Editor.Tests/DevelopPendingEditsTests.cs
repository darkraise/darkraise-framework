using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>D133: a Develop session holding values other than the ones it opened with is unsaved work, per document.</summary>
public sealed class DevelopPendingEditsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ImageEditorWorkspace NewWorkspace(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        workspace.DevelopSessions.CompareDelayForTest = (_, _) => Task.CompletedTask;
        return workspace;
    }

    private static async Task<(EditorDocument Document, FakeDocumentSurface Surface)> EnterAsync(
        EditorTestHost h,
        ImageEditorWorkspace workspace,
        string title
    )
    {
        var surface = new FakeDocumentSurface();
        var document = new EditorDocument(surface, title, post: action => action());
        h.Documents.Add(document);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(workspace.DevelopSessions.IsDeveloping(document));
        return (document, surface);
    }

    [EditorFact]
    public async Task A5_ASliderMovedFromItsOpeningValue_MarksTheDocument_AndMovingItBackClearsIt()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, _) = await EnterAsync(h, workspace, "a.png");
        var develop = workspace.DevelopSessions;
        Assert.False(document.IsDirty);

        develop.ModelForTest!.ExposureEv = 1;
        Assert.True(develop.HasPendingEdits(document));
        Assert.True(document.IsDirty);

        develop.ModelForTest!.ExposureEv = 0;
        Assert.False(develop.HasPendingEdits(document));
        Assert.False(document.IsDirty);
    }

    [EditorFact]
    public async Task A36_ABackgroundDocument_KeepsItsPendingEdits_AndIsCommittedByName()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var develop = workspace.DevelopSessions;
        var (a, surfaceA) = await EnterAsync(h, workspace, "a.png");
        develop.ModelForTest!.ExposureEv = 1;
        var (b, surfaceB) = await EnterAsync(h, workspace, "b.png");

        Assert.Same(b, h.Documents.Active);
        Assert.True(develop.HasPendingEdits(a));
        Assert.True(a.IsDirty);
        Assert.False(develop.HasPendingEdits(b));

        await develop.CommitAsync(a, Ct);

        Assert.Equal(1, surfaceA.DevelopPort.CommitCount);
        Assert.Equal(0, surfaceB.DevelopPort.CommitCount);
        Assert.Equal(DocumentViewMode.Layers, a.ViewMode);
        Assert.Equal(DocumentViewMode.Develop, b.ViewMode);
        Assert.False(a.HasPendingDevelopEdits);
    }

    [EditorFact]
    public async Task DiscardAsync_EndsTheNamedSession_AndClearsItsMark()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, surface) = await EnterAsync(h, workspace, "a.png");
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;

        await workspace.DevelopSessions.DiscardAsync(document);

        Assert.Equal(1, surface.DevelopPort.CancelCount);
        Assert.Equal(0, surface.DevelopPort.CommitCount);
        Assert.Equal(DocumentViewMode.Layers, document.ViewMode);
        Assert.False(document.IsDirty);
    }

    [EditorFact]
    public async Task PendingEditsChanged_IsRaisedOnEachFlip_AndTheHoldEdgeWithIt()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, _) = await EnterAsync(h, workspace, "a.png");
        var flips = new List<EditorDocument>();
        int holdEdges = 0;
        workspace.DevelopSessions.PendingEditsChanged += flips.Add;
        workspace.HoldChanged += () => holdEdges++;

        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 2;
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 0;

        Assert.Equal([document, document], flips);
        Assert.Equal(2, holdEdges);
    }
}
