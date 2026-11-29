using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class SlicesPanelWiringTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Slice S(uint id, string name, int x = 0, int y = 0, int w = 2, int h = 2) =>
        new(new SliceId(id), name, new RectI(x, y, w, h));

    [EditorFact]
    public async Task TheSlicesGroupSitsAboveLayers_AndHasItsPanelOnlyWithTheFlag()
    {
        await using (var on = new EditorTestHost(features: EditorFeatures.Slices | EditorFeatures.LayersPanel))
        {
            var workspace = on.AddWorkspace();
            await on.OpenAsync(MinimalHostTests.Fixture());

            var groups = workspace.Panels.Groups.Children.ToList();
            Assert.Contains(workspace.Panels.SlicesGroup, groups);
            Assert.True(groups.IndexOf(workspace.Panels.SlicesGroup) < groups.IndexOf(workspace.Panels.LayersGroup));
            Assert.NotEmpty(workspace.Panels.SlicesHost.Children);
            Assert.Equal("Slices", workspace.Panels.SlicesGroup.Title);
        }

        await using var off = new EditorTestHost(features: FeatureExpectations.Without(EditorFeatures.Slices));
        var without = off.AddWorkspace();
        await off.OpenAsync(MinimalHostTests.Fixture());

        Assert.DoesNotContain(without.Panels.Groups.Children, c => ReferenceEquals(c, without.Panels.SlicesGroup));
        Assert.Empty(without.Panels.SlicesHost.Children);
    }

    [EditorFact]
    public async Task TogglePanelSlicesShowsAndHidesTheGroup_AndTheRowIsCheckedWhileItShows()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        var group = workspace.Panels.SlicesGroup;
        Assert.True(group.IsOpen);
        Assert.True(workspace.IsChecked(CommandId.TogglePanelSlices));

        await workspace.Commands.InvokeAsync(CommandId.TogglePanelSlices);

        Assert.False(group.IsOpen);
        Assert.False(workspace.IsChecked(CommandId.TogglePanelSlices));
        Assert.True(h.Settings.Current.PanelLayout.Collapsed[PanelRegionView.SlicesPanelId]);

        await workspace.Commands.InvokeAsync(CommandId.TogglePanelSlices);

        Assert.True(group.IsOpen);
    }

    [EditorFact]
    public async Task HostActionsReachTheToolbar_BeforeAndAfterTheDocumentOpens()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        workspace.SlicesPanel.AddAction(new SliceAction("Add from PNG…", null, true, true, () => true, () => { }));
        await h.OpenAsync(MinimalHostTests.Fixture());

        WrapPanel Toolbar() =>
            workspace.Panels.SlicesHost.Children.OfType<WrapPanel>().Single(w => w.Name == SlicesPanelView.ToolbarName);
        Assert.Equal(["Add from PNG…", "Rename", "Remove"], Toolbar().Children.OfType<Button>().Select(b => b.Text));

        workspace.SlicesPanel.AddAction(new SliceAction("Repack…", null, true, true, () => true, () => { }));

        Assert.Equal(["Add from PNG…", "Repack…", "Rename", "Remove"], Toolbar().Children.OfType<Button>().Select(b => b.Text));
    }

    [EditorFact]
    public async Task TheListFollowsTheActiveDocumentsSlices()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        SlicesTreeView Tree() => workspace.Panels.SlicesHost.Children.OfType<SlicesTreeView>().Single();

        await document.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(1, "hat.tex")), Ct);
        await document.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(2, "belt.tex", x: 2)), Ct);

        Assert.Equal(["hat.tex", "belt.tex"], Tree().Nodes.Select(n => n.Text));
    }

    [EditorFact]
    public async Task ADrawnSlicesRenameRequestOpensTheInlineRename()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        await document.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(1, "Slice 1")), Ct);

        workspace.BeginSliceRename!(new SliceId(1));

        Assert.True(workspace.Panels.SlicesHost.Children.OfType<SlicesTreeView>().Single().IsRenaming);
    }

    [EditorFact]
    public async Task ZoomToSliceReframesTheCanvasOnTheSlice_AndAnUnknownIdDoesNothing()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        await document.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(1, "a", w: 2, h: 2)), Ct);
        var before = workspace.Canvas.Workspace!.View;

        workspace.ZoomToSlice(new SliceId(99));
        Assert.Same(before, workspace.Canvas.Workspace.View);

        workspace.ZoomToSlice(new SliceId(1));

        var view = workspace.Canvas.Workspace.View;
        Assert.NotSame(before, view);
        var centre = view.DocumentToScreen(new PointD(1, 1));
        Assert.InRange(centre.X, 0, workspace.Canvas.Width);
        Assert.InRange(centre.Y, 0, workspace.Canvas.Height);
    }
}
