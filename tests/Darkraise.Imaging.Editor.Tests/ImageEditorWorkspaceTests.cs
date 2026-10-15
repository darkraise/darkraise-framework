using System.Runtime.CompilerServices;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class ImageEditorWorkspaceTests
{
    [Fact]
    public async Task ASessionHoldsSeveralWorkspaces_EachWithItsOwnDispatcherAndStatus()
    {
        await using var h = new EditorTestHost();
        var a = h.AddWorkspace(new FakeEditorDocuments());
        var b = h.AddWorkspace(new FakeEditorDocuments());
        try
        {
            Assert.NotSame(a.Commands, b.Commands);
            Assert.NotSame(a.Status, b.Status);
            Assert.True(a.Commands.IsRegistered(CommandId.ImageSize));
            Assert.True(b.Commands.IsRegistered(CommandId.ImageSize));
            Assert.Equal(new[] { a, b }, h.Session.OpenWorkspaces);

            a.Dispose();

            Assert.Equal(new[] { b }, h.Session.OpenWorkspaces);
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }

    [Fact]
    public async Task DisposingAWorkspace_ReleasesItsImageAndColorCommands()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        CommandId[] owned = [.. ImageCommandRegistrar.Registered, CommandId.SwapColors, CommandId.ResetColors];
        foreach (var id in owned)
            Assert.True(workspace.Commands.IsRegistered(id), $"{id} is not held before Dispose");

        workspace.Dispose();

        foreach (var id in owned)
            Assert.False(workspace.Commands.IsRegistered(id), $"{id} is still held after Dispose");
    }

    [Fact]
    public async Task AWorkspacesUnavailableCommand_SaysWhyOnItsOwnStatus()
    {
        await using var h = new EditorTestHost();
        var a = h.AddWorkspace(new FakeEditorDocuments());
        var b = h.AddWorkspace(new FakeEditorDocuments());
        try
        {
            Assert.False(a.TryHandleKey(KeyChord.Parse("Ctrl+Z")));

            Assert.Equal(Unavailable.Message(CommandId.Undo, "with no picture open"), a.Status.Message);
            Assert.Equal("", b.Status.Message);
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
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
            workspace.StatusLine.Root,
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

    [Fact]
    public async Task TheStatusFollowsTheHeldKeysAndTheDrivingTool()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var held = KeyModifiers.None;
        workspace.Canvas.ModifierProbe = () => held;

        workspace.Tools.Select(ToolId.Zoom);
        Assert.Equal("Click to zoom in. Alt zooms out.", workspace.Status.Hint);

        held = KeyModifiers.Alt;
        workspace.Canvas.HandleKeyDown(0x12);

        Assert.Equal(KeyModifiers.Alt, workspace.Status.Modifiers);
        Assert.Equal("Click to zoom out.", workspace.Status.Hint);
        Assert.True(StatusLineView.ChipsForTest(workspace.StatusLine).Single(c => c.Key == KeyModifiers.Alt).IsHeld);
    }

    [Fact]
    public async Task ADisposedWorkspace_NoLongerFeedsOrFollowsTheStatus()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var held = KeyModifiers.None;
        workspace.Canvas.ModifierProbe = () => held;
        workspace.Tools.Select(ToolId.Zoom);
        var status = workspace.Status;
        var line = workspace.StatusLine;

        workspace.Dispose();
        held = KeyModifiers.Shift;
        workspace.Canvas.HandleKeyDown(0x10);
        status.Hint = "Elsewhere.";

        Assert.Equal(KeyModifiers.None, status.Modifiers);
        Assert.Equal("Click to zoom in. Alt zooms out.", StatusLineView.HintForTest(line).Text);
    }

    [Fact]
    public async Task CreateViewDocksEachPartWhereItBelongs()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var dock = Assert.IsType<DockLayout>(workspace.CreateView().Layout);

        Assert.Equal(DockPosition.Top, dock.GetDockPosition(workspace.Options.Root));
        Assert.Equal(DockPosition.Bottom, dock.GetDockPosition(workspace.StatusLine.Root));
        Assert.Equal(DockPosition.Right, dock.GetDockPosition(workspace.Panels.Pane));
        Assert.Equal(DockPosition.Left, dock.GetDockPosition(workspace.Rail.Root));
        Assert.Equal(DockPosition.Left, dock.GetDockPosition(workspace.RulerLeft));
        Assert.Equal(DockPosition.Top, dock.GetDockPosition(workspace.RulerTop));
        Assert.Equal(DockPosition.Fill, dock.GetDockPosition(workspace.Canvas));
    }

    [Fact]
    public async Task DisposingAWorkspaceTwiceIsHarmless()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.Dispose();
        workspace.Dispose();

        Assert.Empty(h.Session.OpenWorkspaces);
        Assert.False(workspace.Commands.IsRegistered(CommandId.ImageSize));
    }

    [Fact]
    public async Task ADisposedWorkspace_IsHeldByNothingTheSessionOrHostOwns()
    {
        await using var h = new EditorTestHost();

        var built = BuildAndDispose(h);
        Collect();

        Assert.False(built.IsAlive);
    }

    [Fact]
    public async Task AWorkspaceWhoseConstructorThrows_IsHeldByNothingTheSessionOrHostOwns()
    {
        await using var h = new EditorTestHost();

        var built = BuildFaulting(h);
        Collect();

        Assert.NotNull(built);
        Assert.Empty(h.Session.OpenWorkspaces);
        Assert.False(built.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference BuildAndDispose(EditorTestHost h)
    {
        var workspace = new ImageEditorWorkspace(h.Session, h.Documents);
        workspace.Dispose();
        return new WeakReference(workspace);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference? BuildFaulting(EditorTestHost h)
    {
        WeakReference? built = null;
        ImageEditorWorkspace.FaultBeforeAttachForTest = workspace =>
        {
            built = new WeakReference(workspace);
            throw new InvalidOperationException("late fault");
        };
        try
        {
            Assert.Throws<InvalidOperationException>(() => new ImageEditorWorkspace(h.Session, h.Documents));
        }
        finally
        {
            ImageEditorWorkspace.FaultBeforeAttachForTest = null;
        }
        return built;
    }

    private static void Collect()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
