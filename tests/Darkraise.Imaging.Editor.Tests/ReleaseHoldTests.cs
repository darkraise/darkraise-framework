using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §3.3's release seam: a live text edit or Free Transform is committed before its document is left.</summary>
public sealed class ReleaseHoldTests
{
    private static readonly LayerId Layer = new(3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static LayerRowInfo Row(LayerId id) =>
        new(id, new LayerId(0), 0, "Layer", true, 1f, BlendMode.Normal, LayerLocks.None, false, false, 0, false);

    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

    private static (ImageEditorWorkspace Workspace, EditorDocument Document, FakeDocumentSurface Surface) Open(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface();
        surface.LayerTree.Publish([Row(Layer)]);
        var document = new EditorDocument(surface, "a.png", post: action => action());
        h.Documents.Add(document);
        return (workspace, document, surface);
    }

    private static FakeTextEditHandle Type(ImageEditorWorkspace workspace, FakeDocumentSurface surface)
    {
        workspace.Tools.Select(ToolId.Type);
        workspace.Tools.Active.PointerDown(At(10, 10));
        workspace.Tools.Active.PointerUp(At(10, 10));
        workspace.Tools.Active.HandleChar('x');
        return ((FakeDocumentTextPort)surface.Text).LastHandle!;
    }

    [EditorFact]
    public async Task ATextEditIsCommitted_BeforeItsDocumentIsLeft()
    {
        await using var h = new EditorTestHost();
        var (workspace, document, surface) = Open(h);
        var handle = Type(workspace, surface);

        Assert.True(await workspace.TryReleaseHoldAsync(document, Ct));

        Assert.Equal(1, handle.Commits);
        Assert.Null(((TypeToolController)workspace.Tools.Active).LiveSession);
    }

    [EditorFact]
    public async Task AFailedTextCommit_RefusesTheLeave_AndTheStatusLineSaysWhy()
    {
        await using var h = new EditorTestHost();
        var (workspace, document, surface) = Open(h);
        var handle = Type(workspace, surface);
        handle.CommitRefusal = "The text could not be committed.";

        Assert.False(await workspace.TryReleaseHoldAsync(document, Ct));

        Assert.Equal("The text could not be committed.", workspace.Status.Message);
    }

    [EditorFact]
    public async Task AFailedTextCommit_StaysOnTheStatusLine_WhenTheNextCommandClearsRefusals()
    {
        await using var h = new EditorTestHost();
        var (workspace, document, surface) = Open(h);
        var handle = Type(workspace, surface);
        handle.CommitRefusal = "The text could not be committed.";
        Assert.False(await workspace.TryReleaseHoldAsync(document, Ct));

        workspace.Status.ClearMessage();

        Assert.Equal("The text could not be committed.", workspace.Status.Message);
    }

    [EditorFact]
    public async Task AFailedTransformCommit_StaysOnTheStatusLine_WhenTheNextCommandClearsRefusals()
    {
        await using var h = new EditorTestHost();
        var (workspace, document, surface) = Open(h);
        ((FakeTransformPort)surface.Transform).NextCommitRefusal = "The layer is locked.";
        await workspace.Commands.InvokeAsync(CommandId.FreeTransform);
        Assert.False(await workspace.TryReleaseHoldAsync(document, Ct));

        workspace.Status.ClearMessage();

        Assert.Equal("The layer is locked.", workspace.Status.Message);
    }

    [EditorFact]
    public async Task ALiveFreeTransformIsApplied_BeforeItsDocumentIsLeft()
    {
        await using var h = new EditorTestHost();
        var (workspace, document, surface) = Open(h);
        await workspace.Commands.InvokeAsync(CommandId.FreeTransform);
        Assert.True(workspace.IsTransformLive);

        Assert.True(await workspace.TryReleaseHoldAsync(document, Ct));

        Assert.False(workspace.IsTransformLive);
        Assert.Equal(1, Assert.Single(((FakeTransformPort)surface.Transform).Handles).Commits);
    }

    [EditorFact]
    public async Task ADocumentThatIsNotOnScreen_HoldsNothingToRelease()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, surface) = Open(h);
        var handle = Type(workspace, surface);
        var other = new EditorDocument(new FakeDocumentSurface(), "b.png", post: action => action());

        Assert.True(await workspace.TryReleaseHoldAsync(other, Ct));

        Assert.Equal(0, handle.Commits);
    }

    [EditorFact]
    public async Task EnteringDevelopWhileTyping_CommitsTheTextFirst()
    {
        await using var h = new EditorTestHost();
        var (workspace, document, surface) = Open(h);
        var handle = Type(workspace, surface);

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(1, handle.Commits);
        Assert.Equal(DocumentViewMode.Develop, document.ViewMode);
    }

    [EditorFact]
    public async Task EnteringDevelop_WhenTheTextWillNotCommit_StaysInLayers()
    {
        await using var h = new EditorTestHost();
        var (workspace, document, surface) = Open(h);
        var handle = Type(workspace, surface);
        handle.CommitRefusal = "The text could not be committed.";

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);

        Assert.Equal(DocumentViewMode.Layers, document.ViewMode);
    }
}
