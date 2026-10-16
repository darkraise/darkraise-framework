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

    [Fact]
    public void WithNoFeatures_TheGroupsAreTheBaselineFour()
    {
        var selection = new ToolSelection(EditorFeatures.None);

        Assert.Equal(["V", "C", "H", "Z"], selection.Groups.Select(g => g.Key));
        Assert.All(selection.Groups, g => Assert.Equal(g.Primary, Assert.Single(g.Variants)));
        Assert.True(selection.IsEnabled(ToolId.Crop));
        Assert.False(selection.IsEnabled(ToolId.Brush));
    }

    [Fact]
    public void AGroupsPrimary_IsItsFirstEnabledVariant()
    {
        var selection = new ToolSelection(EditorFeatures.Pencil);

        var brushGroup = selection.Groups.Single(g => g.Key == "B");
        Assert.Equal(ToolId.Pencil, brushGroup.Primary);
        Assert.Equal(ToolId.Pencil, Assert.Single(brushGroup.Variants));
        Assert.Equal(ToolId.Pencil, selection.LastUsedIn("B"));
        Assert.Null(selection.LastUsedIn("E"));
    }

    [Fact]
    public void SelectingADisabledTool_IsRefused_AndItsOptionsAreKept()
    {
        var selection = new ToolSelection(EditorFeatures.None);

        var ex = Assert.Throws<InvalidOperationException>(() => selection.Select(ToolId.Brush));

        Assert.Contains("Brush", ex.Message, StringComparison.Ordinal);
        Assert.Equal(ToolId.Move, selection.Selected);
        Assert.IsType<BrushOptionsViewModel>(selection.OptionsFor(ToolId.Brush));
    }

    [Fact]
    public void AManagerBuildsOnlyTheEnabledTools()
    {
        var dispatcher = new CommandDispatcher();
        var manager = new ToolManager(
            dispatcher,
            ToolContextTests.EmptyContext(),
            selection: new ToolSelection(EditorFeatures.Eraser)
        );
        manager.Attach();

        Assert.Equal(["V", "C", "E", "H", "Z"], manager.Rail.Select(g => g.Key));
        Assert.True(dispatcher.IsRegistered(CommandId.ToolEraser));
        Assert.True(dispatcher.IsRegistered(CommandId.BrushLarger));
        Assert.True(dispatcher.IsRegistered(CommandId.BrushSmaller));
        Assert.False(dispatcher.IsRegistered(CommandId.ToolBrush));
        Assert.Null(manager.OptionsFor(ToolId.Brush));
        Assert.NotNull(manager.OptionsFor(ToolId.Eraser));
        Assert.Throws<InvalidOperationException>(() => manager.Select(ToolId.Brush));

        manager.Dispose();

        Assert.False(dispatcher.IsRegistered(CommandId.BrushLarger));
        Assert.False(dispatcher.IsRegistered(CommandId.ToolEraser));
    }

    [Fact]
    public void AManagerWithNoBrushTool_BindsNoBracketCommand()
    {
        var dispatcher = new CommandDispatcher();
        var manager = new ToolManager(
            dispatcher,
            ToolContextTests.EmptyContext(),
            selection: new ToolSelection(EditorFeatures.None)
        );
        manager.Attach();

        Assert.Equal(4, manager.Rail.Count);
        Assert.True(dispatcher.IsRegistered(CommandId.ToolMove));
        Assert.False(dispatcher.IsRegistered(CommandId.BrushLarger));
        Assert.False(dispatcher.IsRegistered(CommandId.BrushSmaller));
    }

    [Fact]
    public void WithoutTheLayersPanel_MoveAutoSelectIsFixedOn_AndIgnoresTheSavedOption()
    {
        var without = Assert.IsType<MoveOptionsViewModel>(new ToolSelection(EditorFeatures.None).OptionsFor(ToolId.Move));
        var with = Assert.IsType<MoveOptionsViewModel>(new ToolSelection(EditorFeatures.LayersPanel).OptionsFor(ToolId.Move));

        without.Load(new ToolOptionsSettings());

        Assert.True(without.AutoSelectFixed);
        Assert.True(without.AutoSelect);
        Assert.False(with.AutoSelectFixed);
        Assert.False(with.AutoSelect);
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

    [Fact]
    public void TheRoundedMarqueeRadiusLoadsClampedAndPersists()
    {
        var selection = new ToolSelection();
        var options = Assert.IsType<RoundedMarqueeOptionsViewModel>(selection.OptionsFor(ToolId.MarqueeRoundedRect));
        Assert.Equal(16, options.Radius);

        selection.Load(new ToolOptionsSettings { RoundedMarquee = new RoundedMarqueeOptions(Radius: -5) });
        Assert.Equal(0, options.Radius);

        options.Radius = 24;
        var store = new InMemoryEditorSettingsStore();
        selection.Persist(store);
        Assert.Equal(24, store.Current.ToolOptions.RoundedMarquee.Radius);
    }
}
