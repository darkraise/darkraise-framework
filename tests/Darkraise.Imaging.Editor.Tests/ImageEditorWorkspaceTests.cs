using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class ImageEditorWorkspaceTests
{
    [Fact]
    public async Task ASessionHoldsOneWorkspace()
    {
        await using var h = new EditorTestHost();
        h.AddWorkspace();

        Assert.Throws<InvalidOperationException>(() => new ImageEditorWorkspace(h.Session));
    }

    [Fact]
    public async Task CreateViewComposesThePartsInDockOrder_Once()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var view = workspace.CreateView();

        Control[] expected =
        [
            workspace.Options.Root,
            workspace.Panels.Pane,
            workspace.Rail.Root,
            workspace.RulerLeft,
            workspace.RulerTop,
            workspace.Canvas,
        ];
        Assert.Equal(expected, view.Children);
        Assert.Same(view, workspace.CreateView());
    }

    [Fact]
    public async Task AWorkspaceOverItsOwnRegistry_ShowsAndActsOnThatRegistrysDocument()
    {
        await using var h = new EditorTestHost();
        var own = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(own);

        var elsewhere = await h.OpenAsync(MinimalHostTests.Fixture());
        Assert.Null(workspace.ActiveDocument);

        var mine = await h.OpenAsync(MinimalHostTests.Fixture(), own);
        Assert.Same(own, workspace.Documents);
        Assert.Same(mine, workspace.ActiveDocument);
        Assert.Same(mine, workspace.Canvas.Workspace);

        await workspace.Commands.InvokeAsync(CommandId.SelectAll);
        for (int i = 0; i < 200 && !mine.Surface.Selection.HasSelection; i++)
            await Task.Delay(25, TestContext.Current.CancellationToken);

        Assert.True(mine.Surface.Selection.HasSelection);
        Assert.False(elsewhere.Surface.Selection.HasSelection);
    }

    [Fact]
    public async Task TheWorkspaceCarriesItsCommandsAndExportAs()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.True(workspace.Commands.IsRegistered(CommandId.ZoomFit));
        Assert.True(workspace.Commands.IsRegistered(CommandId.ImageSize));
        await workspace.ShowExportDialogAsync(TestContext.Current.CancellationToken);
        Assert.Empty(h.Errors);
    }
}
