using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §5.4: the saved layouts on screen, on Alt+1 to Alt+4, kept in step with the column.</summary>
public sealed class LayoutCommandTests
{
    [EditorFact]
    public async Task AltTwo_PutsRetouchOnTheLiveColumn()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Alt+2")));

        Assert.Equal(LayoutLibrary.Retouch, h.Settings.Current.ActiveLayout);
        Assert.Same(workspace.Panels.HistogramGroup, workspace.Panels.Groups.Children[0]);
        Assert.Same(workspace.Panels.LayersGroup, workspace.Panels.Groups.Children[1]);
        Assert.False(workspace.Panels.ColorGroup.IsOpen);
    }

    [EditorFact]
    public async Task AltTwo_InDevelop_KeepsTheDevelopColumn()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await using var document = new EditorDocument(new FakeDocumentSurface(), "photo.png", post: a => a());
        h.Documents.Add(document);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(workspace.Panels.DevelopGroup.Visible);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Alt+2")));

        Assert.Equal(LayoutLibrary.Retouch, h.Settings.Current.ActiveLayout);
        Assert.True(workspace.Panels.DevelopGroup.Visible);
        Assert.False(workspace.Panels.HistogramGroup.Visible);
        Assert.False(workspace.Panels.PropertiesGroup.Visible);
        Assert.False(workspace.Panels.AdjustmentsGroup.Visible);
    }

    [EditorFact]
    public async Task AltFour_FoldsTheColumnIntoIcons_AndAltOneUnfoldsIt()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Alt+4")));

        Assert.Equal(EditorScreenMode.PanelsAsIcons, workspace.ScreenMode);
        Assert.Equal(LayoutLibrary.Compact, h.Settings.Current.ActiveLayout);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Alt+1")));

        Assert.Equal(EditorScreenMode.Standard, workspace.ScreenMode);
        Assert.Equal(LayoutLibrary.Painting, h.Settings.Current.ActiveLayout);
    }

    [EditorFact]
    public async Task ApplyingALayout_IsNotWrittenBackAsAChange()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.ApplyLayout(LayoutLibrary.Retouch);

        Assert.False(h.Settings.Current.Layouts.ContainsKey(LayoutLibrary.Retouch));
    }

    [EditorFact]
    public async Task ChangingAPanel_UpdatesTheActiveLayout()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.Panels.ColorGroup.IsOpen = false;

        var painting = h.Settings.Current.Layouts[LayoutLibrary.Painting];
        Assert.True(painting.Panels.Collapsed[PanelRegionView.ColorPanelId]);
        Assert.Same(h.Settings.Current.PanelLayout, painting.Panels);
    }

    [EditorFact]
    public async Task FoldingIntoIcons_UpdatesTheActiveLayout_ButCanvasOnlyDoesNot()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.ScreenMode = EditorScreenMode.PanelsAsIcons;

        Assert.True(h.Settings.Current.Layouts[LayoutLibrary.Painting].IconStrip);

        workspace.ScreenMode = EditorScreenMode.CanvasOnly;

        Assert.True(h.Settings.Current.Layouts[LayoutLibrary.Painting].IconStrip);
    }

    [EditorFact]
    public async Task ResettingTheActiveLayout_PutsItsShippedArrangementBackOnScreen()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.ApplyLayout(LayoutLibrary.Retouch);
        workspace.Panels.ColorGroup.IsOpen = true;
        Assert.True(h.Settings.Current.Layouts.ContainsKey(LayoutLibrary.Retouch));

        workspace.ResetLayout(LayoutLibrary.Retouch);

        Assert.False(h.Settings.Current.Layouts.ContainsKey(LayoutLibrary.Retouch));
        Assert.False(workspace.Panels.ColorGroup.IsOpen);
    }

    [EditorFact]
    public async Task AnOwnLayout_IsSaved_Reapplied_AndDeletedBackToPainting()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.Panels.AdjustmentsGroup.IsOpen = false;

        workspace.SaveLayoutAs("Mine");

        Assert.Equal("Mine", h.Settings.Current.ActiveLayout);

        workspace.ApplyLayout(LayoutLibrary.Retouch);
        workspace.ApplyLayout("Mine");

        Assert.False(workspace.Panels.AdjustmentsGroup.IsOpen);
        Assert.Equal(["Mine"], workspace.Layouts.UserNames);

        workspace.DeleteLayout("Mine");

        Assert.Empty(workspace.Layouts.UserNames);
        Assert.Equal(LayoutLibrary.Painting, h.Settings.Current.ActiveLayout);
    }

    [EditorFact]
    public async Task ADraggedColumnWidth_SurvivesSwitchingAwayFromTheLayoutAndBack()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        int dragged = workspace.Panels.Pane.Extent + 60;
        workspace.Panels.Pane.Extent = dragged;

        workspace.ApplyLayout(LayoutLibrary.Retouch);
        workspace.ApplyLayout(LayoutLibrary.Painting);

        Assert.Equal(dragged, workspace.Panels.Pane.Extent);
    }

    [EditorFact]
    public async Task SavingTheLayout_StoresTheDraggedColumnWidth()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        int dragged = workspace.Panels.Pane.Extent + 60;
        workspace.Panels.Pane.Extent = dragged;

        workspace.SaveLayoutAs("Wide");

        var saved = h.Settings.Current.Layouts["Wide"].Panels.Widths[PanelRegionView.RegionId];
        Assert.Equal(dragged, saved);
    }

    [EditorFact]
    public async Task ResettingTheActiveLayout_AfterDraggingTheColumn_StillPutsTheShippedArrangementBack()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.ApplyLayout(LayoutLibrary.Retouch);
        workspace.Panels.ColorGroup.IsOpen = true;
        workspace.Panels.Pane.Extent += 60;

        workspace.ResetLayout(LayoutLibrary.Retouch);

        Assert.False(h.Settings.Current.Layouts.ContainsKey(LayoutLibrary.Retouch));
        Assert.False(workspace.Panels.ColorGroup.IsOpen);
        Assert.Equal(ShippedWidth(workspace, LayoutLibrary.Retouch), workspace.Panels.Pane.Extent);
    }

    [EditorFact]
    public async Task DeletingTheActiveOwnLayout_AfterDraggingTheColumn_PutsPaintingBackUnchanged()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.SaveLayoutAs("Mine");
        workspace.Panels.AdjustmentsGroup.IsOpen = false;
        workspace.Panels.Pane.Extent += 60;

        workspace.DeleteLayout("Mine");

        Assert.Equal(LayoutLibrary.Painting, h.Settings.Current.ActiveLayout);
        Assert.True(workspace.Panels.AdjustmentsGroup.IsOpen);
        Assert.Equal(ShippedWidth(workspace, LayoutLibrary.Painting), workspace.Panels.Pane.Extent);
    }

    private static int ShippedWidth(ImageEditorWorkspace workspace, string name) =>
        (int)
            Math.Round(
                workspace
                    .Layouts.Get(name)
                    .Panels.Widths.GetValueOrDefault(PanelRegionView.RegionId, PanelRegionView.DefaultExtentPx)
            );

    [EditorFact]
    public async Task WithNoFeatures_TheLayoutCommandsStillRun()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Alt+3")));

        Assert.Equal(LayoutLibrary.Develop, h.Settings.Current.ActiveLayout);
        Assert.False(workspace.Panels.Pane.Visible);
    }
}
