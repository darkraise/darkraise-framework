using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// Spec §3.3 and §5.2: two workspaces on one session, each over a one-document registry, the shape the
/// modder's tabs take. Each act goes through a different registrar's commands, so a closure still reading
/// another registry would land on the wrong picture here.
/// </summary>
public sealed class SeveralWorkspacesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(ImageEditorWorkspace Workspace, EditorDocument Document)> TabAsync(EditorTestHost h)
    {
        var registry = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(registry);
        var document = await h.OpenAsync(MinimalHostTests.Fixture(), registry);
        Assert.Same(document, workspace.ActiveDocument);
        return (workspace, document);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
            await Task.Delay(25, Ct);
        Assert.True(condition());
    }

    [EditorFact]
    public async Task EachWorkspacesCommands_ActOnItsOwnDocument()
    {
        await using var h = new EditorTestHost();
        var (a, docA) = await TabAsync(h);
        var (b, docB) = await TabAsync(h);

        await a.Commands.InvokeAsync(CommandId.RotateCanvas90Cw);
        await UntilAsync(() => docA.Surface.History.CanUndo);
        Assert.False(docB.Surface.History.CanUndo);

        await b.Commands.InvokeAsync(CommandId.SelectAll);
        await UntilAsync(() => docB.Surface.Selection.HasSelection);
        Assert.False(docA.Surface.Selection.HasSelection);

        int layersB = docB.Surface.Layers.Rows.Length;
        await a.Commands.InvokeAsync(CommandId.NewLayer);
        await UntilAsync(() => docA.Surface.Layers.Rows.Length == layersB + 1);
        Assert.Equal(layersB, docB.Surface.Layers.Rows.Length);
    }

    [EditorFact]
    public async Task EachWorkspacesUndo_AndAvailability_FollowItsOwnHistory()
    {
        await using var h = new EditorTestHost();
        var (a, docA) = await TabAsync(h);
        var (b, docB) = await TabAsync(h);

        await a.Commands.InvokeAsync(CommandId.NewLayer);
        await UntilAsync(() => docA.Surface.History.CanUndo);

        Assert.True(a.Commands.CanExecute(CommandId.Undo));
        Assert.False(b.Commands.CanExecute(CommandId.Undo));

        await b.Commands.InvokeAsync(CommandId.Undo);
        Assert.True(docA.Surface.History.CanUndo);

        await a.Commands.InvokeAsync(CommandId.Undo);
        await UntilAsync(() => !docA.Surface.History.CanUndo);
        Assert.False(docB.Surface.History.CanRedo);
    }

    [EditorFact]
    public async Task EachWorkspacesRefusals_ReachOnlyItsOwnStatus()
    {
        await using var h = new EditorTestHost();
        var (a, _) = await TabAsync(h);
        var (b, _) = await TabAsync(h);

        Assert.False(a.Commands.CanExecute(CommandId.UngroupLayers));
        await a.Commands.InvokeAsync(CommandId.UngroupLayers);

        Assert.NotEqual("", a.Status.Message);
        Assert.Equal("", b.Status.Message);
    }

    [EditorFact]
    public async Task EnteringDevelopInOneWorkspace_LeavesTheOtherInLayers()
    {
        await using var h = new EditorTestHost();
        var (a, docA) = await TabAsync(h);
        var (b, docB) = await TabAsync(h);

        await a.Commands.InvokeAsync(CommandId.EnterDevelop);
        await a.DevelopSessions.DrainForTest();

        Assert.True(a.DevelopSessions.IsDeveloping(docA));
        Assert.False(b.DevelopSessions.IsDeveloping(docB));
        Assert.True(b.TryHandleKey(KeyChord.Parse("B")));
        Assert.False(a.TryHandleKey(KeyChord.Parse("B")));
    }

    [EditorFact]
    public async Task AToolSelectedInOneWorkspace_IsSelectedInEvery()
    {
        await using var h = new EditorTestHost();
        var (a, _) = await TabAsync(h);
        var (b, _) = await TabAsync(h);

        Assert.True(a.TryHandleKey(KeyChord.Parse("B")));
        await a.Shortcuts.LastInvocation!;

        Assert.Equal(ToolId.Brush, a.Tools.Active.Id);
        Assert.Equal(ToolId.Brush, b.Tools.Active.Id);
        Assert.NotSame(a.Tools.Active, b.Tools.Active);
        Assert.Same(b.Tools.Active, b.Canvas.ActiveTool);
    }

    [EditorFact]
    public async Task AToolOptionChangedInOneWorkspace_IsKeptByAWorkspaceBuiltLater()
    {
        await using var h = new EditorTestHost();
        var (a, _) = await TabAsync(h);
        var brush = Assert.IsType<BrushOptionsViewModel>(a.Tools.OptionsFor(ToolId.Brush));
        brush.Size = 77;

        var (late, _) = await TabAsync(h);

        Assert.Same(brush, late.Tools.OptionsFor(ToolId.Brush));
        Assert.Equal(77, brush.Size);
    }

    [EditorFact]
    public async Task DisposingOneWorkspace_LeavesTheOthersWorking()
    {
        await using var h = new EditorTestHost();
        var (a, _) = await TabAsync(h);
        var (b, docB) = await TabAsync(h);

        a.Dispose();
        h.Session.ToolSelection.Select(ToolId.Brush);

        Assert.Equal(ToolId.Move, a.Tools.Active.Id);
        Assert.Equal(ToolId.Brush, b.Tools.Active.Id);
        await b.Commands.InvokeAsync(CommandId.RotateCanvas90Cw);
        await UntilAsync(() => docB.Surface.History.CanUndo);
        Assert.Equal(new[] { b }, h.Session.OpenWorkspaces);
    }
}
