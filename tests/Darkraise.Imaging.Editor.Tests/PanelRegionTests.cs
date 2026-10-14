using System.Linq;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class PanelRegionTests
{
    [Fact]
    public void TheRegionDocksRightWithTwoGroups()
    {
        var region = PanelRegionView.Build();

        Assert.Equal(DockEdge.Right, region.Pane.Edge);
        Assert.Same(region.Groups, region.Pane.Content);
        Assert.NotNull(region.LayersHost);
        Assert.NotNull(region.HistoryHost);
    }

    [Fact]
    public void TheRegionMeasuresANonZeroWidth()
    {
        // v0.3 shipped a tab strip that measured zero height, so tabs never appeared
        // on screen at all while every headless test passed. A panel that measures
        // zero is the same defect. This is the headless half of that guard; an
        // on-screen GuiVerify check follows in a later task.
        //
        // The subject has to be the content, not the pane: DockPane.MeasureOverride
        // returns Math.Clamp(Extent, MinExtent, MaxExtent) without measuring its
        // content at all whenever Extent > 0, so a pane assertion stays green around
        // an accordion that measures nothing — precisely the v0.3 defect.
        var region = PanelRegionView.Build();

        // Height is the axis that carries signal. Accordion.MeasureOverride returns its child
        // layout's measured width, so the accordion claims no width of its own and takes it from
        // the host — with placeholder hosts that is legitimately 0, and will stay 0 until Tasks 4
        // and 5 put real panels inside. Its height is the sum of the pane heights, so it drops to
        // 0 the moment the groups stop being there.
        var content = region.Groups.Measure(new Size(PanelRegionView.MinExtentPx, 800));

        Assert.True(
            content.Height > 0,
            $"the panel groups measured {content.Width}x{content.Height}, "
                + "but content that measures zero never appears on screen"
        );

        var pane = region.Pane.Measure(new Size(1200, 800));

        Assert.True(
            pane.Width >= PanelRegionView.MinExtentPx,
            $"the panel region measured {pane.Width} px wide, " + $"but must be at least {PanelRegionView.MinExtentPx}"
        );
    }

    [Fact]
    public void ClosingThePaneRaisesOpenChanged()
    {
        // OpenChanged is DockPane's only public event and is what panel-visibility
        // persistence hangs off. Extent changes raise nothing at all.
        var region = PanelRegionView.Build();
        var seen = new List<bool>();
        region.Pane.OpenChanged += seen.Add;

        region.Pane.IsOpen = false;

        Assert.Equal([false], seen);
    }

    [Fact]
    public void TheRegionHasSixGroups()
    {
        var region = PanelRegionView.Build();

        Assert.Equal(6, region.Groups.Children.Count);
        Assert.NotNull(region.ColorHost);
        Assert.NotNull(region.ColorGroup);
        Assert.NotNull(region.PropertiesHost);
        Assert.NotNull(region.PropertiesGroup);
        Assert.NotNull(region.AdjustmentsHost);
        Assert.NotNull(region.AdjustmentsGroup);
        Assert.NotNull(region.DevelopHost);
        Assert.NotNull(region.DevelopGroup);
    }

    [Fact]
    public void TheColorGroupHasItsOwnPersistenceKey()
    {
        Assert.NotEqual(PanelRegionView.LayersPanelId, PanelRegionView.ColorPanelId);
        Assert.NotEqual(PanelRegionView.HistoryPanelId, PanelRegionView.ColorPanelId);
        Assert.NotEqual(PanelRegionView.RegionId, PanelRegionView.ColorPanelId);
    }

    [Fact]
    public void BuildsSixGroupsInDisplayOrder()
    {
        var region = PanelRegionView.Build();

        Assert.Equal(6, region.Groups.Children.Count);
        Assert.Same(region.DevelopGroup, region.Groups.Children[0]);
        Assert.Same(region.LayersGroup, region.Groups.Children[1]);
        Assert.Same(region.HistoryGroup, region.Groups.Children[2]);
        Assert.Same(region.ColorGroup, region.Groups.Children[3]);
        Assert.Same(region.PropertiesGroup, region.Groups.Children[4]);
        Assert.Same(region.AdjustmentsGroup, region.Groups.Children[5]);

        // Reference identity alone cannot see a reordered AddPane: the groups are READ BACK by index,
        // so swapping two AddPane calls swaps which Collapsible each property names and every Same()
        // above still holds. The titles are what the accordion actually built, so they are what pins
        // both the order on screen and each property being bound to the group it is named after.
        Assert.Equal(
            ["Develop", "Layers", "History", "Color", "Properties", "Adjustments"],
            region.Groups.Children.Cast<Collapsible>().Select(g => g.Title)
        );
    }

    /// <summary>
    /// Panel ids are persistence keys. A duplicate would make two panels share one collapsed state, so
    /// closing one would close the other on the next launch.
    /// </summary>
    [Fact]
    public void EveryPanelIdIsDistinctAndNoneIsTheRegionId()
    {
        string[] ids =
        [
            PanelRegionView.LayersPanelId,
            PanelRegionView.HistoryPanelId,
            PanelRegionView.ColorPanelId,
            PanelRegionView.PropertiesPanelId,
            PanelRegionView.AdjustmentsPanelId,
            PanelRegionView.DevelopPanelId,
        ];

        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.DoesNotContain(PanelRegionView.RegionId, ids);
    }

    /// <summary>
    /// The window opens in the Layers view, so the Develop group must not be in the column until
    /// something switches to Develop. Visible rather than IsOpen is the discriminator on purpose - see
    /// PanelLayoutController.ApplyViewMode for why.
    /// </summary>
    [Fact]
    public void TheDevelopGroupIsOffScreenUntilTheDevelopViewAsksForIt()
    {
        var region = PanelRegionView.Build();

        Assert.False(region.DevelopGroup.Visible);
        Assert.True(region.LayersGroup.Visible);
        Assert.True(region.HistoryGroup.Visible);
        Assert.True(region.ColorGroup.Visible);
    }

    [Fact]
    public void PropertiesStartsOpenAndAdjustmentsStartsClosed()
    {
        var region = PanelRegionView.Build();

        Assert.True(region.PropertiesGroup.IsOpen);
        Assert.False(region.AdjustmentsGroup.IsOpen);
    }

    [Fact]
    public void WithoutDevelop_TheRegionHoldsNoDevelopGroup()
    {
        var region = PanelRegionView.Build(EditorFeatures.All & ~EditorFeatures.Develop);

        Assert.Equal(5, region.Groups.Children.Count);
        Assert.DoesNotContain(region.Groups.Children, c => ReferenceEquals(c, region.DevelopGroup));
        Assert.Same(region.LayersGroup, region.Groups.Children[0]);
        Assert.Same(region.AdjustmentsGroup, region.Groups.Children[4]);
        Assert.False(region.DevelopGroup.Visible);
        Assert.Same(region.DevelopHost, region.DevelopGroup.Content);
    }

    [Fact]
    public void WithDevelop_TheDevelopGroupComesFirst()
    {
        var region = PanelRegionView.Build();

        Assert.Equal(6, region.Groups.Children.Count);
        Assert.Same(region.DevelopGroup, region.Groups.Children[0]);
        Assert.Same(region.LayersGroup, region.Groups.Children[1]);
    }

    [Fact]
    public void WithNoFeatures_TheColumnIsEmptyAndThePaneIsHidden()
    {
        var region = PanelRegionView.Build(EditorFeatures.None);

        Assert.Empty(region.Groups.Children);
        Assert.False(region.Pane.Visible);
        Assert.Same(region.LayersHost, region.LayersGroup.Content);
        Assert.Same(region.AdjustmentsHost, region.AdjustmentsGroup.Content);
        Assert.True(region.LayersGroup.IsOpen);
        Assert.False(region.AdjustmentsGroup.IsOpen);
    }

    [Fact]
    public void OnlyEnabledPanelsJoinTheColumn_InDisplayOrder()
    {
        var region = PanelRegionView.Build(EditorFeatures.HistoryPanel | EditorFeatures.LayersPanel);

        Assert.Equal(["Layers", "History"], region.Groups.Children.Cast<Collapsible>().Select(g => g.Title));
        Assert.Same(region.LayersGroup, region.Groups.Children[0]);
        Assert.Same(region.HistoryGroup, region.Groups.Children[1]);
        Assert.DoesNotContain(region.Groups.Children, c => ReferenceEquals(c, region.ColorGroup));
        Assert.True(region.Pane.Visible);
    }

    [Fact]
    public void WithDevelopAlone_TheColumnShowsOnlyInTheDevelopView()
    {
        var region = PanelRegionView.Build(EditorFeatures.Develop);
        var layout = new PanelLayoutController(new FakeEditorSettingsStore(), [PanelRegionView.DevelopPanelId]);

        Assert.False(region.Pane.Visible);

        layout.ApplyViewMode(region, DocumentViewMode.Develop);
        Assert.True(region.DevelopGroup.Visible);
        Assert.True(region.Pane.Visible);

        layout.ApplyViewMode(region, DocumentViewMode.Layers);
        Assert.False(region.Pane.Visible);
    }

    [Fact]
    public void InTheDevelopView_HistoryAndColorStay_AndThePaneStaysVisible()
    {
        var region = PanelRegionView.Build(EditorFeatures.HistoryPanel | EditorFeatures.ColorPanel | EditorFeatures.LayersPanel);
        var layout = new PanelLayoutController(
            new FakeEditorSettingsStore(),
            [PanelRegionView.LayersPanelId, PanelRegionView.HistoryPanelId, PanelRegionView.ColorPanelId]
        );

        layout.ApplyViewMode(region, DocumentViewMode.Develop);

        Assert.False(region.LayersGroup.Visible);
        Assert.True(region.HistoryGroup.Visible);
        Assert.True(region.ColorGroup.Visible);
        Assert.True(region.Pane.Visible);
    }
}
