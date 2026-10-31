using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class SliceSelectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SliceId Id(uint value) => new(value);

    private static Slice S(uint id) => new(Id(id), "s" + id, new RectI(0, 0, 2, 2));

    [Fact]
    public void SettingTheSameIdsRaisesNothing()
    {
        var state = new SliceSelectionState();
        int raised = 0;
        state.Changed += () => raised++;

        Assert.True(state.Set([Id(1), Id(2)]));
        Assert.False(state.Set([Id(2), Id(1)]));
        Assert.Equal(1, raised);
        Assert.True(state.Clear());
        Assert.False(state.Clear());
        Assert.Equal(2, raised);
    }

    [Fact]
    public void PruneDropsTheIdsADocumentNoLongerHas()
    {
        var state = new SliceSelectionState();
        state.Set([Id(1), Id(2), Id(3)]);

        Assert.True(state.Prune([S(2)]));
        Assert.Equal(Id(2), Assert.Single(state.Selected));
        Assert.False(state.Prune([S(2)]));
    }

    [Fact]
    public async Task TheWorkspaceExposesTheSelection_RaisesItsEvent_AndTheOverlayShowsIt()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        int raised = 0;
        workspace.SliceSelectionChanged += (_, _) => raised++;

        workspace.SliceSelection = ImmutableHashSet.Create(Id(4));

        Assert.Equal(Id(4), Assert.Single(workspace.SliceSelection));
        Assert.Equal(Id(4), Assert.Single(workspace.Canvas.Slices!.Selection()));
        Assert.Equal(1, raised);
        workspace.SliceSelection = ImmutableHashSet.Create(Id(4));
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task UndoingAnAddDropsTheNewSliceFromTheSelection()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        await document.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(1)), Ct);
        workspace.SliceSelection = ImmutableHashSet.Create(Id(1));

        await document.Surface.History.UndoAsync(Ct);

        Assert.Empty(workspace.SliceSelection);
    }

    [Fact]
    public async Task SwitchingDocumentsClearsTheSelection()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var first = await h.OpenAsync(MinimalHostTests.Fixture());
        await first.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(1)), Ct);
        workspace.SliceSelection = ImmutableHashSet.Create(Id(1));

        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.Empty(workspace.SliceSelection);
    }

    [Fact]
    public async Task TheKKeySelectsTheSliceTool()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("K")));
        await workspace.Shortcuts.LastInvocation!;

        Assert.Equal(ToolId.Slice, workspace.Tools.Active.Id);
    }

    [Fact]
    public async Task ADrawWiredThroughTheWorkspaceAddsTheSliceSelectsItAndRequestsTheRename()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var renames = new List<SliceId>();
        workspace.BeginSliceRename = renames.Add;
        workspace.Tools.Select(ToolId.Slice);
        var tool = Assert.IsType<SliceToolController>(workspace.Tools.Active);
        static CanvasPointerEvent At(double x, double y) =>
            new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

        tool.PointerDown(At(10.5, 10.5));
        tool.PointerMove(At(40.5, 40.5));
        tool.PointerUp(At(40.5, 40.5));
        await tool.LastOperation;

        var slice = Assert.Single(document.Surface.Slices);
        Assert.Equal(new RectI(10, 10, 31, 31), slice.Bounds);
        Assert.Equal(slice.Id, Assert.Single(workspace.SliceSelection));
        Assert.Equal(slice.Id, Assert.Single(renames));
    }
}
