using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>The rail's foot and its Develop view, wired through a real workspace (spec §5.1).</summary>
public sealed class RailWorkspaceTests
{
    [EditorFact]
    public async Task TheRail_FollowsTheActiveDocumentIntoDevelopAndBack()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(DocumentViewMode.Develop, document.ViewMode);
        Assert.True(workspace.Rail.Slots["C"].Visible);
        Assert.True(workspace.Rail.Slots["H"].Visible);
        Assert.True(workspace.Rail.Slots["Z"].Visible);
        Assert.False(workspace.Rail.Slots["B"].Visible);
        Assert.False(workspace.Rail.Foot!.Visible);

        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(DocumentViewMode.Layers, document.ViewMode);
        Assert.True(workspace.Rail.Slots["B"].Visible);
        Assert.True(workspace.Rail.Foot.Visible);
    }

    [EditorFact]
    public async Task TheSwapButton_SwapsTheSessionsColours()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        h.Session.ToolColors.Foreground = new ColorRgba(200, 30, 40, 255);
        h.Session.ToolColors.Background = new ColorRgba(10, 120, 220, 255);

        ((Button)workspace.Rail.Tooltips["X"].Target!).Command!.Execute(null);

        Assert.Equal(new ColorRgba(10, 120, 220, 255), h.Session.ToolColors.Foreground);
        Assert.Equal(new ColorRgba(200, 30, 40, 255), h.Session.ToolColors.Background);
    }

    [EditorFact]
    public async Task AChip_OpensTheColorPanelOnItsWell()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.Panels.ColorGroup.IsOpen = false;
        workspace.Panels.Pane.IsOpen = false;
        Assert.False(workspace.Panels.Pane.IsOpen);

        ToolRailView.ClickChipForTest(workspace.Rail, EditorMetrics.IconButton - 2, EditorMetrics.IconButton - 2);

        Assert.Equal(ColorWell.Background, h.Session.ColorModel.ActiveWell);
        Assert.True(workspace.Panels.Pane.IsOpen);
        Assert.True(workspace.Panels.ColorGroup.IsOpen);
    }

    [EditorFact]
    public async Task WithoutTheColorPanel_TheChipsShowButOpenNothing()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Brush);
        var workspace = h.AddWorkspace();

        Assert.NotNull(workspace.Rail.Foot);
        ToolRailView.ClickChipForTest(workspace.Rail, EditorMetrics.IconButton - 2, EditorMetrics.IconButton - 2);

        Assert.Equal(ColorWell.Foreground, h.Session.ColorModel.ActiveWell);
    }

    [EditorFact]
    public async Task WithNoPaintingAndNoQuickMask_TheRailHasNoFoot()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);

        Assert.Null(h.AddWorkspace().Rail.Foot);
    }
}
