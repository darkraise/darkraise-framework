using Darkraise.Imaging.Editor;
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
}
