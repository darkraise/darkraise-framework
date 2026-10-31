using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §5.3: the panel column folded into icons, each opening its panel as a flyout.</summary>
public sealed class PanelIconStripTests
{
    private static (PanelIconStrip Strip, List<bool> Opens) NewStrip(PanelRegion region)
    {
        var opens = new List<bool>();
        return (new PanelIconStrip(region, (_, open) => opens.Add(open)), opens);
    }

    private static ContainerControl FlyoutBody(PanelIconStrip strip) =>
        Assert.IsAssignableFrom<ContainerControl>(strip.Flyout.Content);

    [Fact]
    public void TheStripHasOneSquareIconPerPanelOnScreen_AndOnePerTab()
    {
        var region = PanelRegionView.Build();
        var (strip, _) = NewStrip(region);
        using var owned = strip;

        // The Develop group is off screen outside Develop, so it has no icon.
        Assert.Equal(
            new[]
            {
                PanelRegionView.HistogramPanelId,
                PanelRegionView.SlicesPanelId,
                PanelRegionView.LayersPanelId,
                PanelRegionView.HistoryPanelId,
                PanelRegionView.ColorPanelId,
                PanelRegionView.PropertiesPanelId,
                PanelRegionView.AdjustmentsPanelId,
            },
            strip.Entries.Select(e => e.PanelId)
        );
        var buttons = strip.Root.Children.Cast<Button>().ToList();
        Assert.Equal(7, buttons.Count);
        Assert.All(
            buttons,
            b =>
            {
                Assert.Equal(EditorMetrics.IconButton, b.Width);
                Assert.Equal(EditorMetrics.IconButton, b.Height);
            }
        );
        Assert.Equal(IconKind.Palette, buttons[4].Icon);
        Assert.Equal(IconKind.ChartColumn, buttons[0].Icon);
        Assert.Equal(IconKind.LayoutGrid, buttons[1].Icon);
        Assert.Equal(EditorMetrics.IconStripWidth, strip.Root.Width);
    }

    [Fact]
    public void OpeningAPanel_BorrowsItsContentIntoTheFlyout_AndOpeningItAgainGivesItBack()
    {
        var region = PanelRegionView.Build();
        var (strip, opens) = NewStrip(region);
        using var owned = strip;
        region.ColorGroup.IsOpen = false;

        strip.Toggle(PanelRegionView.ColorPanelId);

        Assert.Equal(PanelRegionView.ColorPanelId, strip.OpenPanelId);
        Assert.Equal([true], opens);
        Assert.Same(FlyoutBody(strip), region.ColorHost.Parent);
        Assert.DoesNotContain(region.ColorGroup.Children, c => ReferenceEquals(c, region.ColorHost));
        Assert.True(region.ColorHost.Visible);

        strip.Toggle(PanelRegionView.ColorPanelId);

        Assert.Null(strip.OpenPanelId);
        Assert.Equal([true, false], opens);
        Assert.Same(region.ColorGroup, region.ColorHost.Parent);
        Assert.Same(region.ColorHost, region.ColorGroup.Content);
        Assert.False(region.ColorHost.Visible);
    }

    [Fact]
    public void OpeningAnotherPanel_GivesTheFirstOneBack()
    {
        var region = PanelRegionView.Build();
        var (strip, opens) = NewStrip(region);
        using var owned = strip;

        strip.Toggle(PanelRegionView.ColorPanelId);
        strip.Toggle(PanelRegionView.PropertiesPanelId);

        Assert.Equal(PanelRegionView.PropertiesPanelId, strip.OpenPanelId);
        Assert.Equal([true, false, true], opens);
        Assert.Same(region.ColorGroup, region.ColorHost.Parent);
        Assert.Same(FlyoutBody(strip), region.PropertiesHost.Parent);
    }

    [Fact]
    public void TheFlyoutClosingOnItsOwn_GivesThePanelBack()
    {
        var region = PanelRegionView.Build();
        var (strip, _) = NewStrip(region);
        using var owned = strip;
        strip.Toggle(PanelRegionView.LayersPanelId);
        var body = region.LayersGroup.Content!;
        Assert.Same(FlyoutBody(strip), body.Parent);

        // Escape and a click outside both close the popover, which raises Closed.
        strip.FlyoutClosedForTest();

        Assert.Null(strip.OpenPanelId);
        Assert.Same(region.LayersGroup, body.Parent);
    }

    [Fact]
    public void TheHistoryIcon_OpensTheSharedGroupOnItsHistoryTab()
    {
        var region = PanelRegionView.Build();
        var (strip, _) = NewStrip(region);
        using var owned = strip;

        strip.Toggle(PanelRegionView.HistoryPanelId);

        Assert.Equal(PanelRegionView.HistoryPanelId, region.LayersTabs!.ShownTab);
        Assert.Same(FlyoutBody(strip), region.LayersGroup.Content!.Parent);
        Assert.True(region.HistoryHost.Visible);
        Assert.False(region.LayersHost.Visible);
    }

    [Fact]
    public void AColumnChange_RebuildsTheIcons_AndClosesAFlyoutWhosePanelLeft()
    {
        var region = PanelRegionView.Build();
        var (strip, _) = NewStrip(region);
        using var owned = strip;
        strip.Toggle(PanelRegionView.ColorPanelId);

        region.ColorGroup.Visible = false;
        PanelRegionView.UpdatePaneVisibility(region);

        Assert.DoesNotContain(strip.Entries, e => e.PanelId == PanelRegionView.ColorPanelId);
        Assert.Equal(6, strip.Root.Children.Count);
        Assert.Null(strip.OpenPanelId);
        Assert.Same(region.ColorGroup, region.ColorHost.Parent);
    }

    [Fact]
    public void AColumnChangeThatLeavesTheIcons_KeepsTheButtonsItHas()
    {
        var region = PanelRegionView.Build();
        var (strip, _) = NewStrip(region);
        using var owned = strip;
        var before = strip.Root.Children.ToList();

        PanelRegionView.UpdatePaneVisibility(region);

        Assert.Equal(before.Count, strip.Root.Children.Count);
        Assert.All(before.Zip(strip.Root.Children), pair => Assert.Same(pair.First, pair.Second));
    }

    [Fact]
    public void InTheDevelopView_TheSharedGroupOffersHistoryAlone()
    {
        var region = PanelRegionView.Build();
        var (strip, _) = NewStrip(region);
        using var owned = strip;
        var layout = new PanelLayoutController(
            new InMemoryEditorSettingsStore(),
            [
                PanelRegionView.DevelopPanelId,
                PanelRegionView.LayersPanelId,
                PanelRegionView.HistoryPanelId,
                PanelRegionView.ColorPanelId,
                PanelRegionView.PropertiesPanelId,
                PanelRegionView.AdjustmentsPanelId,
            ]
        );

        layout.ApplyViewMode(region, DocumentViewMode.Develop);

        Assert.Equal(
            new[] { PanelRegionView.DevelopPanelId, PanelRegionView.HistoryPanelId, PanelRegionView.ColorPanelId },
            strip.Entries.Select(e => e.PanelId)
        );
    }

    [Fact]
    public void RestrictingTheSharedGroupDirectly_RebuildsTheIcons()
    {
        var region = PanelRegionView.Build();
        var (strip, _) = NewStrip(region);
        using var owned = strip;
        var tabs = region.LayersTabs!;
        int changes = 0;
        region.ColumnChanged += () => changes++;

        tabs.Restrict(PanelRegionView.HistoryPanelId);

        Assert.Equal(1, changes);
        Assert.DoesNotContain(strip.Entries, e => e.PanelId == PanelRegionView.LayersPanelId);
        Assert.Contains(strip.Entries, e => e.PanelId == PanelRegionView.HistoryPanelId);

        tabs.Restrict(PanelRegionView.HistoryPanelId);
        Assert.Equal(1, changes);

        tabs.Restrict(null);
        Assert.Equal(2, changes);
        Assert.Contains(strip.Entries, e => e.PanelId == PanelRegionView.LayersPanelId);
    }

    [Fact]
    public void ASuppressedPane_StaysHiddenWhateverItsGroupsSay()
    {
        var region = PanelRegionView.Build();

        region.PaneSuppressed = true;
        PanelRegionView.UpdatePaneVisibility(region);

        Assert.False(region.Pane.Visible);

        region.PaneSuppressed = false;
        PanelRegionView.UpdatePaneVisibility(region);

        Assert.True(region.Pane.Visible);
    }

    [Fact]
    public void DisposingTheStrip_GivesAnOpenPanelBack_AndStopsFollowingTheColumn()
    {
        var region = PanelRegionView.Build();
        var (strip, _) = NewStrip(region);
        strip.Toggle(PanelRegionView.ColorPanelId);

        strip.Dispose();
        region.ColorGroup.Visible = false;
        PanelRegionView.UpdatePaneVisibility(region);

        Assert.Same(region.ColorGroup, region.ColorHost.Parent);
        Assert.Contains(strip.Entries, e => e.PanelId == PanelRegionView.ColorPanelId);
    }
}
