using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §7.4's O: the clipping overlay on and off, in the Develop view only, and never while typing.</summary>
public sealed class ClippingOverlayCommandTests
{
    [EditorFact]
    public async Task O_TogglesTheActiveDocumentsOverlay_InDevelop()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(new FakeDocumentSurface(), "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("O")));
        Assert.True(document.ClippingOverlay);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("O")));
        Assert.False(document.ClippingOverlay);
    }

    [EditorFact]
    public async Task O_IsNoChordInTheLayersView()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(new FakeDocumentSurface(), "photo.png", post: a => a());
        h.Documents.Add(document);

        Assert.False(workspace.TryHandleKey(KeyChord.Parse("O")));
        Assert.False(document.ClippingOverlay);
    }

    [EditorFact]
    public async Task AnOTypedIntoATextField_StaysText()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(new FakeDocumentSurface(), "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);

        h.Focused = new TextBox();

        Assert.False(workspace.TryHandleKey(KeyChord.Parse("O")));
        Assert.False(document.ClippingOverlay);
    }

    [EditorFact]
    public async Task TheOverlayFlag_IsPerDocument_OffByDefault_AndNotifies()
    {
        await using var document = new EditorDocument(new FakeDocumentSurface(), "photo.png", post: a => a());
        var raised = new List<string?>();
        document.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.False(document.ClippingOverlay);

        document.ClippingOverlay = true;

        Assert.Equal([nameof(EditorDocument.ClippingOverlay)], raised);
    }

    [EditorFact]
    public async Task O_TogglesOnlyTheActiveDocumentsOverlay()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var first = new EditorDocument(new FakeDocumentSurface(), "first.png", post: a => a());
        await using var second = new EditorDocument(new FakeDocumentSurface(), "second.png", post: a => a());
        await EnterDevelopAsync(h, workspace, first);
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("O")));
        Assert.True(first.ClippingOverlay);

        await EnterDevelopAsync(h, workspace, second);
        Assert.False(second.ClippingOverlay);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("O")));

        Assert.True(second.ClippingOverlay);
        Assert.True(first.ClippingOverlay);
    }

    [EditorFact]
    public async Task O_StaysLive_WhileACommitBakes()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        surface.DevelopPort.HoldCommit = true;
        var commit = workspace.Commands.InvokeAsync(CommandId.CommitDevelop);
        Assert.True(surface.DevelopPort.CommitIsPending);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("O")));
        Assert.True(document.ClippingOverlay);

        surface.DevelopPort.CompleteCommit();
        await commit;
    }

    private static async Task EnterDevelopAsync(EditorTestHost h, ImageEditorWorkspace workspace, EditorDocument document)
    {
        h.Documents.Add(document);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(workspace.DevelopSessions.IsDeveloping(document));
    }
}
