using System.Runtime.CompilerServices;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class ToolSelectionTests
{
    private static ToolManager Over(ToolSelection selection) =>
        new(new CommandDispatcher(), ToolContextTests.EmptyContext(), selection: selection);

    [Fact]
    public void SelectingAToolInOneManager_SelectsItInEveryManagerOverTheSameSelection()
    {
        var selection = new ToolSelection();
        var a = Over(selection);
        var b = Over(selection);
        int bChanges = 0;
        b.ActiveChanged += (_, _) => bChanges++;

        a.Select(ToolId.Brush);

        Assert.Equal(ToolId.Brush, selection.Selected);
        Assert.Equal(ToolId.Brush, a.Active.Id);
        Assert.Equal(ToolId.Brush, b.Active.Id);
        Assert.Equal(1, bChanges);
        Assert.NotSame(a.Active, b.Active);
    }

    [Fact]
    public void ManagersOverOneSelection_ShareItsOptionsAndSelectionModes()
    {
        var selection = new ToolSelection();
        var a = Over(selection);
        var b = Over(selection);

        Assert.Same(selection.OptionsFor(ToolId.Brush), a.OptionsFor(ToolId.Brush));
        Assert.Same(a.OptionsFor(ToolId.Brush), b.OptionsFor(ToolId.Brush));
        Assert.Same(a.OptionsFor(ToolId.Crop), b.OptionsFor(ToolId.Crop));
        Assert.Same(a.SelectionModes, b.SelectionModes);
        Assert.Null(selection.OptionsFor(ToolId.Hand));
    }

    [Fact]
    public void AManagerBuiltLate_StartsOnTheSelectedTool()
    {
        var selection = new ToolSelection();
        Over(selection).Select(ToolId.Eraser);

        var late = Over(selection);

        Assert.Equal(ToolId.Eraser, late.Active.Id);
    }

    [Fact]
    public void TheVariantAGroupWasLastLeftOn_IsShared()
    {
        var selection = new ToolSelection();
        var a = Over(selection);
        var b = Over(selection);

        a.Select(ToolId.PolygonLasso);
        a.Select(ToolId.Move);

        Assert.Equal(ToolId.PolygonLasso, b.CurrentInGroup("L"));
        b.SelectGroup("L");
        Assert.Equal(ToolId.PolygonLasso, a.Active.Id);
    }

    [Fact]
    public void ADisposedManager_StopsFollowing_AndReleasesItsCommands()
    {
        var selection = new ToolSelection();
        var dispatcher = new CommandDispatcher();
        var a = Over(selection);
        var b = new ToolManager(dispatcher, ToolContextTests.EmptyContext(), selection: selection);
        b.Attach();

        b.Dispose();
        a.Select(ToolId.Brush);

        Assert.Equal(ToolId.Move, b.Active.Id);
        Assert.False(dispatcher.IsRegistered(CommandId.ToolBrush));
        b.Dispose();
    }

    [Fact]
    public void ADisposedManager_IsNotKeptAliveByTheSelection()
    {
        var selection = new ToolSelection();
        var weak = DisposedManager(selection);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(weak.IsAlive);
        GC.KeepAlive(selection);
    }

    [Fact]
    public void AManagerWithNoSelection_KeepsItsOwn()
    {
        var a = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        var b = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());

        a.Select(ToolId.Brush);

        Assert.Equal(ToolId.Move, b.Active.Id);
        Assert.NotSame(a.OptionsFor(ToolId.Brush), b.OptionsFor(ToolId.Brush));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DisposedManager(ToolSelection selection)
    {
        var manager = Over(selection);
        manager.Dispose();
        return new WeakReference(manager);
    }

    [Theory]
    [InlineData(ToolId.Crop)]
    [InlineData(ToolId.Type)]
    public void ADisposedManagersControllers_AreNotKeptAliveByTheSharedOptions(ToolId tool)
    {
        var selection = new ToolSelection();
        var weak = DisposedControllerOf(selection, tool);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(weak.IsAlive);
        GC.KeepAlive(selection.OptionsFor(tool));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DisposedControllerOf(ToolSelection selection, ToolId tool)
    {
        var manager = Over(selection);
        manager.Select(tool);
        var controller = manager.Active;
        manager.Select(ToolId.Move);
        manager.Dispose();
        return new WeakReference(controller);
    }
}
