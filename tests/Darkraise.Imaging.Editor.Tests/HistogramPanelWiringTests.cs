using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class HistogramPanelWiringTests
{
    [EditorFact]
    public async Task TheToggleIsRegistered_AndShowsAndHidesTheGroup()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var group = workspace.Panels.HistogramGroup;
        Assert.True(workspace.Commands.IsRegistered(CommandId.TogglePanelHistogram));
        Assert.True(group.IsOpen);
        Assert.True(workspace.IsChecked(CommandId.TogglePanelHistogram));

        await workspace.Commands.InvokeAsync(CommandId.TogglePanelHistogram);
        Assert.False(group.IsOpen);
        Assert.False(workspace.IsChecked(CommandId.TogglePanelHistogram));

        await workspace.Commands.InvokeAsync(CommandId.TogglePanelHistogram);
        Assert.True(group.IsOpen);
    }

    [EditorFact]
    public async Task WhileThePanelShows_TheCanvasMeasuresHistograms()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        workspace.Panels.HistogramGroup.IsOpen = false;
        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        workspace.Panels.HistogramGroup.IsOpen = true;
        workspace.Panels.Pane.IsOpen = false;
        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        workspace.Panels.Pane.IsOpen = true;
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));
    }

    [EditorFact]
    public async Task WhileTheChromeHidesThePanel_NothingIsMeasured()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        workspace.ScreenMode = EditorScreenMode.CanvasOnly;
        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        workspace.ScreenMode = EditorScreenMode.Standard;
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        workspace.PanelsHidden = true;
        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        workspace.PanelsHidden = false;
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));
    }

    [EditorFact]
    public async Task InIconMode_TheHistogramIsMeasuredOnlyWhileItsFlyoutShows()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.IconStrip.UseFlyoutOpenerForTest((_, _) => { });

        workspace.ScreenMode = EditorScreenMode.PanelsAsIcons;
        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));

        workspace.IconStrip.Toggle(PanelRegionView.HistogramPanelId);
        Assert.True(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));
        Assert.True(workspace.IsChecked(CommandId.TogglePanelHistogram));

        workspace.IconStrip.Toggle(PanelRegionView.HistogramPanelId);
        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));
    }

    [EditorFact]
    public async Task CollapsingTheGroupIsRemembered()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.Panels.HistogramGroup.IsOpen = false;

        Assert.True(h.Settings.Current.PanelLayout.Collapsed[PanelRegionView.HistogramPanelId]);
    }

    [EditorFact]
    public async Task ASavedCollapse_IsRestored_AndNothingIsMeasured()
    {
        await using var h = new EditorTestHost(settings =>
            settings.Update(s =>
                s with
                {
                    PanelLayout = s.PanelLayout with
                    {
                        Collapsed = s.PanelLayout.Collapsed.SetItem(PanelRegionView.HistogramPanelId, true),
                    },
                }
            )
        );
        var workspace = h.AddWorkspace();

        Assert.False(workspace.Panels.HistogramGroup.IsOpen);
        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));
    }

    [EditorFact]
    public async Task TheCollapsedHeaderSummarisesTheOpenDocument()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.Matches(@"^\d+ × \d+$", workspace.Panels.HistogramGroup.HeaderSummary);
    }

    [EditorFact]
    public async Task WithoutTheLayersPanelFeature_ThereIsNoHistogramPanel()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.All & ~EditorFeatures.LayersPanel);
        var workspace = h.AddWorkspace();

        Assert.DoesNotContain(workspace.Panels.HistogramGroup, workspace.Panels.Groups.Children);
        Assert.False(workspace.Commands.IsRegistered(CommandId.TogglePanelHistogram));
        Assert.Equal(FrameAnalysisRequest.None, workspace.Canvas.Analysis);
        Assert.Empty(workspace.Panels.HistogramHost.Children);
    }

    [EditorFact]
    public async Task DisposingTheWorkspace_WithdrawsTheRequest()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.Dispose();

        Assert.False(workspace.Canvas.Analysis.HasFlag(FrameAnalysisRequest.Histogram));
        Assert.Empty(workspace.Panels.HistogramHost.Children);
    }

    [EditorFact]
    public async Task DisposingTheWorkspace_DetachesTheGroupHandler()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var group = workspace.Panels.HistogramGroup;
        Assert.False(h.Settings.Current.PanelLayout.Collapsed.ContainsKey(PanelRegionView.HistogramPanelId));

        workspace.Dispose();
        group.IsOpen = false;

        Assert.False(h.Settings.Current.PanelLayout.Collapsed.ContainsKey(PanelRegionView.HistogramPanelId));
    }
}
