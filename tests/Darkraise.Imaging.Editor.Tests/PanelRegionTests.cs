using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class PanelRegionTests
{
    [EditorFact]
    public void TheRegionDocksRightWithTwoGroups()
    {
        var region = PanelRegionView.Build();

        Assert.Equal(DockEdge.Right, region.Pane.Edge);
        Assert.Same(region.Groups, region.Pane.Content);
        Assert.NotNull(region.LayersHost);
        Assert.NotNull(region.HistoryHost);
    }

    [EditorFact]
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

    [EditorFact]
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

    [EditorFact]
    public void TheRegionHasSevenGroups_HistorySharingTheLayersGroup()
    {
        var region = PanelRegionView.Build();

        Assert.Equal(7, region.Groups.Children.Count);
        Assert.NotNull(region.HistogramHost);
        Assert.NotNull(region.ColorHost);
        Assert.NotNull(region.ColorGroup);
        Assert.NotNull(region.PropertiesHost);
        Assert.NotNull(region.PropertiesGroup);
        Assert.NotNull(region.AdjustmentsHost);
        Assert.NotNull(region.AdjustmentsGroup);
        Assert.NotNull(region.DevelopHost);
        Assert.NotNull(region.DevelopGroup);
    }

    [EditorFact]
    public void WithItsTabsShowing_TheLayersGroupDrawsOneHeading()
    {
        var region = PanelRegionView.Build();
        var tabs = region.LayersTabs!;

        Assert.True(tabs.ShowsTabs);
        Assert.False(region.LayersGroup.TitleVisible);

        region.LayersGroup.IsOpen = false;

        Assert.False(tabs.ShowsTabs);
        Assert.True(region.LayersGroup.TitleVisible);
    }

    [EditorFact]
    public void TheColorGroupHasItsOwnPersistenceKey()
    {
        Assert.NotEqual(PanelRegionView.LayersPanelId, PanelRegionView.ColorPanelId);
        Assert.NotEqual(PanelRegionView.HistoryPanelId, PanelRegionView.ColorPanelId);
        Assert.NotEqual(PanelRegionView.RegionId, PanelRegionView.ColorPanelId);
    }

    [EditorFact]
    public void BuildsSevenGroupsInDisplayOrder()
    {
        var region = PanelRegionView.Build();

        Assert.Equal(7, region.Groups.Children.Count);
        Assert.Same(region.HistogramGroup, region.Groups.Children[0]);
        Assert.Same(region.DevelopGroup, region.Groups.Children[1]);
        Assert.Same(region.SlicesGroup, region.Groups.Children[2]);
        Assert.Same(region.LayersGroup, region.Groups.Children[3]);
        Assert.Same(region.ColorGroup, region.Groups.Children[4]);
        Assert.Same(region.PropertiesGroup, region.Groups.Children[5]);
        Assert.Same(region.AdjustmentsGroup, region.Groups.Children[6]);

        // Reference identity alone cannot see a reordered AddPane: the groups are READ BACK by index,
        // so swapping two AddPane calls swaps which Collapsible each property names and every Same()
        // above still holds. The titles are what the accordion actually built, so they are what pins
        // both the order on screen and each property being bound to the group it is named after.
        Assert.Equal(
            ["Histogram", "Develop", "Slices", "Layers", "Color", "Properties", "Adjustments"],
            region.Groups.Children.Cast<Collapsible>().Select(g => g.Title)
        );
    }

    /// <summary>
    /// Panel ids are persistence keys. A duplicate would make two panels share one collapsed state, so
    /// closing one would close the other on the next launch.
    /// </summary>
    [EditorFact]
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
            PanelRegionView.HistogramPanelId,
        ];

        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.DoesNotContain(PanelRegionView.RegionId, ids);
    }

    /// <summary>
    /// The window opens in the Layers view, so the Develop group must not be in the column until
    /// something switches to Develop. Visible rather than IsOpen is the discriminator on purpose - see
    /// PanelLayoutController.ApplyViewMode for why.
    /// </summary>
    [EditorFact]
    public void TheDevelopGroupIsOffScreenUntilTheDevelopViewAsksForIt()
    {
        var region = PanelRegionView.Build();

        Assert.False(region.DevelopGroup.Visible);
        Assert.True(region.LayersGroup.Visible);
        Assert.True(region.HistoryGroup.Visible);
        Assert.True(region.ColorGroup.Visible);
    }

    [EditorFact]
    public void PropertiesStartsOpenAndAdjustmentsStartsClosed()
    {
        var region = PanelRegionView.Build();

        Assert.True(region.PropertiesGroup.IsOpen);
        Assert.False(region.AdjustmentsGroup.IsOpen);
    }

    [EditorFact]
    public void WithoutDevelop_TheRegionHoldsNoDevelopGroup()
    {
        var region = PanelRegionView.Build(EditorFeatures.All & ~EditorFeatures.Develop);

        Assert.Equal(6, region.Groups.Children.Count);
        Assert.DoesNotContain(region.Groups.Children, c => ReferenceEquals(c, region.DevelopGroup));
        Assert.Same(region.HistogramGroup, region.Groups.Children[0]);
        Assert.Same(region.SlicesGroup, region.Groups.Children[1]);
        Assert.Same(region.LayersGroup, region.Groups.Children[2]);
        Assert.Same(region.AdjustmentsGroup, region.Groups.Children[5]);
        Assert.False(region.DevelopGroup.Visible);
        Assert.Same(region.DevelopHost, region.DevelopGroup.Content);
    }

    [EditorFact]
    public void WithDevelop_TheDevelopGroupFollowsTheHistogram()
    {
        var region = PanelRegionView.Build();

        Assert.Equal(7, region.Groups.Children.Count);
        Assert.Same(region.DevelopGroup, region.Groups.Children[1]);
        Assert.Same(region.SlicesGroup, region.Groups.Children[2]);
        Assert.Same(region.LayersGroup, region.Groups.Children[3]);
    }

    [EditorFact]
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

    [EditorFact]
    public void OnlyEnabledPanelsJoinTheColumn_InDisplayOrder()
    {
        var region = PanelRegionView.Build(EditorFeatures.HistoryPanel | EditorFeatures.LayersPanel);

        Assert.Equal(["Histogram", "Layers"], region.Groups.Children.Cast<Collapsible>().Select(g => g.Title));
        Assert.Same(region.LayersGroup, region.Groups.Children[1]);
        Assert.NotNull(region.LayersTabs);
        Assert.DoesNotContain(region.Groups.Children, c => ReferenceEquals(c, region.HistoryGroup));
        Assert.DoesNotContain(region.Groups.Children, c => ReferenceEquals(c, region.ColorGroup));
        Assert.True(region.Pane.Visible);
    }

    [EditorFact]
    public void WithDevelopAlone_TheColumnShowsOnlyInTheDevelopView()
    {
        var region = PanelRegionView.Build(EditorFeatures.Develop);
        var layout = new PanelLayoutController(new InMemoryEditorSettingsStore(), [PanelRegionView.DevelopPanelId]);

        Assert.False(region.Pane.Visible);

        layout.ApplyViewMode(region, DocumentViewMode.Develop);
        Assert.True(region.DevelopGroup.Visible);
        Assert.True(region.Pane.Visible);

        layout.ApplyViewMode(region, DocumentViewMode.Layers);
        Assert.False(region.Pane.Visible);
    }

    [EditorFact]
    public void InTheDevelopView_HistoryAndColorStay_AndThePaneStaysVisible()
    {
        var region = PanelRegionView.Build(EditorFeatures.HistoryPanel | EditorFeatures.ColorPanel | EditorFeatures.LayersPanel);
        var layout = new PanelLayoutController(
            new InMemoryEditorSettingsStore(),
            [PanelRegionView.LayersPanelId, PanelRegionView.HistoryPanelId, PanelRegionView.ColorPanelId]
        );

        layout.ApplyViewMode(region, DocumentViewMode.Develop);

        // The shared group stays for its History tab, shown alone and without tabs; Layers leaves the column.
        Assert.True(region.LayersGroup.Visible);
        Assert.Equal(PanelRegionView.HistoryPanelId, region.LayersTabs!.ShownTab);
        Assert.False(region.LayersTabs.ShowsTabs);
        Assert.True(region.ColorGroup.Visible);
        Assert.True(region.Pane.Visible);

        layout.ApplyViewMode(region, DocumentViewMode.Layers);

        Assert.Equal(PanelRegionView.LayersPanelId, region.LayersTabs.ShownTab);
        Assert.True(region.LayersTabs.ShowsTabs);
    }

    [EditorFact]
    public void InTheDevelopView_LayersWithoutHistoryLeavesTheColumn()
    {
        var region = PanelRegionView.Build(EditorFeatures.LayersPanel | EditorFeatures.ColorPanel);
        var layout = new PanelLayoutController(
            new InMemoryEditorSettingsStore(),
            [PanelRegionView.LayersPanelId, PanelRegionView.ColorPanelId]
        );

        layout.ApplyViewMode(region, DocumentViewMode.Develop);

        Assert.False(region.LayersGroup.Visible);
        Assert.True(region.ColorGroup.Visible);
    }

    private static readonly ImmutableArray<string> EveryPanel =
    [
        PanelRegionView.HistogramPanelId,
        PanelRegionView.DevelopPanelId,
        PanelRegionView.SlicesPanelId,
        PanelRegionView.LayersPanelId,
        PanelRegionView.HistoryPanelId,
        PanelRegionView.ColorPanelId,
        PanelRegionView.PropertiesPanelId,
        PanelRegionView.AdjustmentsPanelId,
    ];

    private static InMemoryEditorSettingsStore StoreWith(Func<PanelLayoutSettings, PanelLayoutSettings> change)
    {
        var store = new InMemoryEditorSettingsStore();
        store.Update(s => s with { PanelLayout = change(s.PanelLayout) });
        return store;
    }

    [EditorFact]
    public void Arrange_PutsTheGroupsInTheSavedOrder_LeadingPanelsFirst_OthersAfter()
    {
        var region = PanelRegionView.Build();
        var store = StoreWith(l =>
            l with
            {
                Order = [PanelRegionView.ColorPanelId, PanelRegionView.AdjustmentsPanelId, PanelRegionView.LayersPanelId],
            }
        );

        new PanelLayoutController(store, EveryPanel).Arrange(region);

        // Histogram, Develop and Slices lead the default order ahead of Layers, the first id the saved order holds, so
        // they are prepended; Properties is not, so it is appended.
        Assert.Equal(
            ["Histogram", "Develop", "Slices", "Color", "Adjustments", "Layers", "Properties"],
            region.Groups.Children.Cast<Collapsible>().Select(g => g.Title)
        );
    }

    [EditorFact]
    public void Arrange_RestoresCollapsedGroups_AndTheSavedTab()
    {
        var region = PanelRegionView.Build();
        var store = StoreWith(l =>
            l with
            {
                Collapsed = l.Collapsed.SetItem(PanelRegionView.ColorPanelId, true),
                ActiveTabs = l.ActiveTabs.SetItem(PanelRegionView.LayersPanelId, PanelRegionView.HistoryPanelId),
            }
        );

        new PanelLayoutController(store, EveryPanel).Arrange(region);

        Assert.False(region.ColorGroup.IsOpen);
        Assert.True(region.LayersGroup.IsOpen);
        Assert.Equal(PanelRegionView.HistoryPanelId, region.LayersTabs!.ShownTab);
    }

    [EditorFact]
    public void Arrange_FallsBackToTheFirstTab_ForASavedTabThatNoLongerExists()
    {
        var region = PanelRegionView.Build();
        var store = StoreWith(l => l with { ActiveTabs = l.ActiveTabs.SetItem(PanelRegionView.LayersPanelId, "gone") });

        new PanelLayoutController(store, EveryPanel).Arrange(region);

        Assert.Equal(PanelRegionView.LayersPanelId, region.LayersTabs!.ShownTab);
    }

    [EditorFact]
    public void Arrange_HidesAPanelSavedInvisible_AndTheSharedGroupKeepsTheOtherTab()
    {
        var region = PanelRegionView.Build();
        var store = StoreWith(l =>
            l with
            {
                Visible = l.Visible.SetItem(PanelRegionView.ColorPanelId, false).SetItem(PanelRegionView.HistoryPanelId, false),
            }
        );

        new PanelLayoutController(store, EveryPanel).Arrange(region);

        Assert.False(region.ColorGroup.Visible);
        Assert.True(region.LayersGroup.Visible);
        Assert.Equal(PanelRegionView.LayersPanelId, region.LayersTabs!.ShownTab);
        Assert.False(region.LayersTabs.ShowsTabs);
        Assert.True(region.Pane.Visible);
    }

    [EditorFact]
    public void Arrange_ReadsTheSavedOrderAgain_SoALaterWriteTakesEffect()
    {
        var region = PanelRegionView.Build();
        var store = new InMemoryEditorSettingsStore();
        var layout = new PanelLayoutController(store, EveryPanel);
        layout.Arrange(region);

        store.Update(s =>
            s with
            {
                PanelLayout = s.PanelLayout with
                {
                    Order = [PanelRegionView.HistogramPanelId, PanelRegionView.PropertiesPanelId],
                },
            }
        );
        layout.Arrange(region);

        Assert.Equal(PanelRegionView.PropertiesPanelId, layout.Order[1]);
        Assert.Same(region.PropertiesGroup, region.Groups.Children[1]);
    }

    [EditorFact]
    public void TheHistogramGroupLeadsTheColumn_AroundItsHost()
    {
        var region = PanelRegionView.Build();

        Assert.Same(region.HistogramGroup, region.Groups.Children[0]);
        Assert.Same(region.HistogramHost, region.HistogramGroup.Content);
        Assert.Equal("Histogram", region.HistogramGroup.Title);
        Assert.Equal(CollapsibleHeaderStyle.Caps, region.HistogramGroup.HeaderStyle);
        Assert.True(region.HistogramGroup.IsOpen);
    }

    [EditorFact]
    public void WithoutTheLayersPanelFeature_TheHistogramGroupStaysOutOfTheColumn()
    {
        var region = PanelRegionView.Build(EditorFeatures.All & ~EditorFeatures.LayersPanel);

        Assert.DoesNotContain(region.HistogramGroup, region.Groups.Children);
    }

    [EditorFact]
    public void TheHistogramPanelFollowsTheLayersPanelFeature()
    {
        Assert.True(EditorFeatureMap.IsPanelEnabled(PanelRegionView.HistogramPanelId, EditorFeatures.LayersPanel));
        Assert.False(
            EditorFeatureMap.IsPanelEnabled(PanelRegionView.HistogramPanelId, EditorFeatures.All & ~EditorFeatures.LayersPanel)
        );
    }

    [EditorFact]
    public void InTheDevelopView_TheHistogramGroupStepsAside_AndComesBack()
    {
        var region = PanelRegionView.Build();
        var layout = new PanelLayoutController(
            new InMemoryEditorSettingsStore(),
            [PanelRegionView.HistogramPanelId, PanelRegionView.LayersPanelId]
        );

        layout.ApplyViewMode(region, DocumentViewMode.Develop);
        Assert.False(region.HistogramGroup.Visible);

        layout.ApplyViewMode(region, DocumentViewMode.Layers);
        Assert.True(region.HistogramGroup.Visible);
    }

    [EditorFact]
    public void InTheDevelopView_TheSlicesGroupStepsAside_AndComesBack()
    {
        var region = PanelRegionView.Build();
        var layout = new PanelLayoutController(
            new InMemoryEditorSettingsStore(),
            [PanelRegionView.SlicesPanelId, PanelRegionView.LayersPanelId]
        );

        layout.ApplyViewMode(region, DocumentViewMode.Develop);
        Assert.False(region.SlicesGroup.Visible);

        layout.ApplyViewMode(region, DocumentViewMode.Layers);
        Assert.True(region.SlicesGroup.Visible);
        Assert.Same(region.SlicesHost, region.SlicesGroup.Content);
        Assert.Equal("Slices", region.SlicesGroup.Title);
    }

    [EditorFact]
    public void ACollapsedHistogramIsRestored_AndHidingItIsHonoured()
    {
        var settings = new InMemoryEditorSettingsStore();
        settings.Update(s =>
            s with
            {
                PanelLayout = s.PanelLayout with
                {
                    Collapsed = s.PanelLayout.Collapsed.SetItem(PanelRegionView.HistogramPanelId, true),
                },
            }
        );
        var region = PanelRegionView.Build();
        var layout = new PanelLayoutController(settings, [PanelRegionView.HistogramPanelId, PanelRegionView.LayersPanelId]);

        layout.Arrange(region);
        Assert.False(region.HistogramGroup.IsOpen);

        settings.Update(s =>
            s with
            {
                PanelLayout = s.PanelLayout with
                {
                    Visible = s.PanelLayout.Visible.SetItem(PanelRegionView.HistogramPanelId, false),
                },
            }
        );
        layout.Arrange(region);
        Assert.False(region.HistogramGroup.Visible);
    }

    [EditorFact]
    public void ASavedOrderWithoutTheLeadingPanel_GainsItAtTheHead_AndOtherMissingPanelsAppend()
    {
        // Saved before the Histogram shipped: Adjustments is missing too, but it does not lead the default order.
        var store = StoreWith(l =>
            l with
            {
                Order =
                [
                    PanelRegionView.DevelopPanelId,
                    PanelRegionView.ColorPanelId,
                    PanelRegionView.LayersPanelId,
                    PanelRegionView.HistoryPanelId,
                    PanelRegionView.PropertiesPanelId,
                ],
            }
        );

        var layout = new PanelLayoutController(store, EveryPanel);

        Assert.Equal<string>(
            [
                PanelRegionView.HistogramPanelId,
                PanelRegionView.DevelopPanelId,
                PanelRegionView.ColorPanelId,
                PanelRegionView.LayersPanelId,
                PanelRegionView.HistoryPanelId,
                PanelRegionView.PropertiesPanelId,
                PanelRegionView.SlicesPanelId,
                PanelRegionView.AdjustmentsPanelId,
            ],
            layout.Order
        );
    }

    [EditorFact]
    public void ALeadingPanelTheSavedOrderHolds_StaysWhereThePersonPutIt()
    {
        var store = StoreWith(l =>
            l with
            {
                Order = [PanelRegionView.LayersPanelId, PanelRegionView.HistogramPanelId, PanelRegionView.DevelopPanelId],
            }
        );

        var layout = new PanelLayoutController(store, EveryPanel);

        Assert.Equal<string>(
            [PanelRegionView.LayersPanelId, PanelRegionView.HistogramPanelId, PanelRegionView.DevelopPanelId],
            layout.Order.Take(3)
        );
    }

    [EditorFact]
    public void AnEmptySavedOrder_IsTheDefaultOrder()
    {
        var layout = new PanelLayoutController(new InMemoryEditorSettingsStore(), EveryPanel);

        Assert.Equal<string>(EveryPanel, layout.Order);
    }

    [EditorFact]
    public void Arrange_OnAColumnWithoutLayers_OrdersItsGroups_AndCollapsesHistoryByItsOwnKey()
    {
        var features = EditorFeatures.All & ~EditorFeatures.LayersPanel;
        var region = PanelRegionView.Build(features);
        var store = StoreWith(l =>
            l with
            {
                Order = [PanelRegionView.ColorPanelId, PanelRegionView.HistoryPanelId],
                Collapsed = l.Collapsed.SetItem(PanelRegionView.HistoryPanelId, true),
            }
        );

        new PanelLayoutController(store, [.. EveryPanel.Where(id => EditorFeatureMap.IsPanelEnabled(id, features))]).Arrange(
            region
        );

        Assert.Null(region.LayersTabs);
        Assert.Equal(["Develop", "Slices", "Color", "History"], region.Groups.Children.Cast<Collapsible>().Select(g => g.Title));
        Assert.False(region.HistoryGroup.IsOpen);
        Assert.True(region.ColorGroup.IsOpen);
    }

    [EditorFact]
    public void Arrange_KeepsOutTheGroupsAFeatureLeftOutOfTheColumn_EvenUnderTheFullOrder()
    {
        var region = PanelRegionView.Build(EditorFeatures.All & ~EditorFeatures.LayersPanel);

        new PanelLayoutController(new InMemoryEditorSettingsStore(), EveryPanel).Arrange(region);

        Assert.DoesNotContain(region.HistogramGroup, region.Groups.Children);
        Assert.DoesNotContain(region.LayersGroup, region.Groups.Children);
        Assert.Equal(["Develop", "Slices", "History", "Color"], region.Groups.Children.Cast<Collapsible>().Select(g => g.Title));
    }

    [EditorFact]
    public void AFeatureFilteredDefaultOrder_DropsSavedPanelsItLacks_AndLeadsWithItsOwnFirstPanel()
    {
        var features = EditorFeatures.All & ~EditorFeatures.LayersPanel;
        // Saved while the Layers feature was on, so it names Layers and the Histogram.
        var store = StoreWith(l =>
            l with
            {
                Order =
                [
                    PanelRegionView.ColorPanelId,
                    PanelRegionView.LayersPanelId,
                    PanelRegionView.HistoryPanelId,
                    PanelRegionView.HistogramPanelId,
                ],
            }
        );

        var layout = new PanelLayoutController(store, [.. EveryPanel.Where(id => EditorFeatureMap.IsPanelEnabled(id, features))]);

        Assert.Equal<string>(
            [
                PanelRegionView.DevelopPanelId,
                PanelRegionView.SlicesPanelId,
                PanelRegionView.ColorPanelId,
                PanelRegionView.HistoryPanelId,
            ],
            layout.Order
        );
    }

    [EditorFact]
    public async Task ChoosingATab_IsRemembered()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.Panels.LayersTabs!.Select(PanelRegionView.HistoryPanelId);

        Assert.Equal(PanelRegionView.HistoryPanelId, h.Settings.Current.PanelLayout.ActiveTabs[PanelRegionView.LayersPanelId]);
    }

    [EditorFact]
    public async Task AWorkspaceOpensOnTheSavedTab()
    {
        await using var h = new EditorTestHost(store =>
            store.Update(s =>
                s with
                {
                    PanelLayout = s.PanelLayout with
                    {
                        ActiveTabs = s.PanelLayout.ActiveTabs.SetItem(
                            PanelRegionView.LayersPanelId,
                            PanelRegionView.HistoryPanelId
                        ),
                    },
                }
            )
        );

        var workspace = h.AddWorkspace();

        Assert.Equal(PanelRegionView.HistoryPanelId, workspace.Panels.LayersTabs!.ShownTab);
    }

    [EditorFact]
    public async Task TheHistoryRow_ShowsTheHistoryTab_AndTheLayersRowStopsBeingChecked()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        Assert.True(workspace.IsChecked(CommandId.TogglePanelLayers));
        Assert.False(workspace.IsChecked(CommandId.TogglePanelHistory));

        await workspace.Commands.InvokeAsync(CommandId.TogglePanelHistory);

        Assert.Equal(PanelRegionView.HistoryPanelId, workspace.Panels.LayersTabs!.ShownTab);
        Assert.True(workspace.IsChecked(CommandId.TogglePanelHistory));
        Assert.False(workspace.IsChecked(CommandId.TogglePanelLayers));

        await workspace.Commands.InvokeAsync(CommandId.TogglePanelHistory);

        Assert.False(workspace.Panels.LayersGroup.IsOpen);
        Assert.False(workspace.IsChecked(CommandId.TogglePanelHistory));
    }

    [EditorFact]
    public async Task InDevelop_TheLayersRowIsRefused_AndTheChosenTabIsKept()
    {
        await using var h = new EditorTestHost();
        var registry = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(registry);
        await h.OpenAsync(MinimalHostTests.Fixture(), registry);
        var tabs = workspace.Panels.LayersTabs!;
        tabs.Select(PanelRegionView.HistoryPanelId);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(tabs.IsRestricted);

        Assert.False(workspace.Commands.CanExecute(CommandId.TogglePanelLayers));
        await workspace.Commands.InvokeAsync(CommandId.TogglePanelLayers);

        Assert.Equal(PanelRegionView.HistoryPanelId, tabs.ActiveTab);
        Assert.Equal(PanelRegionView.HistoryPanelId, h.Settings.Current.PanelLayout.ActiveTabs[PanelRegionView.LayersPanelId]);
        Assert.True(workspace.Commands.CanExecute(CommandId.TogglePanelHistory));
    }

    [EditorFact]
    public async Task WithHistorySavedHidden_TheHistoryRowIsRefused()
    {
        await using var h = new EditorTestHost(store =>
            store.Update(s =>
                s with
                {
                    PanelLayout = s.PanelLayout with
                    {
                        Visible = s.PanelLayout.Visible.SetItem(PanelRegionView.HistoryPanelId, false),
                    },
                }
            )
        );
        var workspace = h.AddWorkspace();
        var tabs = workspace.Panels.LayersTabs!;
        Assert.True(tabs.IsRestricted);
        Assert.Equal(PanelRegionView.LayersPanelId, tabs.ShownTab);

        Assert.False(workspace.Commands.CanExecute(CommandId.TogglePanelHistory));
        await workspace.Commands.InvokeAsync(CommandId.TogglePanelHistory);

        Assert.Equal(PanelRegionView.LayersPanelId, tabs.ActiveTab);
        Assert.True(workspace.Commands.CanExecute(CommandId.TogglePanelLayers));
    }

    [EditorFact]
    public void LayersAndHistory_ShareOneGroupKeyedByLayers_WithTwoTabs()
    {
        var region = PanelRegionView.Build();

        var tabs = Assert.IsType<PanelTabGroup>(region.LayersTabs);
        Assert.Same(region.LayersGroup, tabs.Group);
        Assert.Equal(new[] { PanelRegionView.LayersPanelId, PanelRegionView.HistoryPanelId }, tabs.Tabs.Select(t => t.Id));
        var body = Assert.IsAssignableFrom<ContainerControl>(region.LayersGroup.Content);
        Assert.Equal(new Control[] { region.LayersHost, region.HistoryHost }, body.Children);
        Assert.DoesNotContain(region.Groups.Children, c => ReferenceEquals(c, region.HistoryGroup));
        Assert.Null(region.HistoryGroup.Content);
        Assert.Equal(PanelRegionView.LayersPanelId, tabs.ShownTab);
        Assert.True(region.LayersHost.Visible);
        Assert.False(region.HistoryHost.Visible);
        Assert.True(tabs.ShowsTabs);
        Assert.Same(tabs.StripForTest, region.LayersGroup.HeaderActions);
    }

    [EditorFact]
    public void SelectingTheHistoryTab_ShowsHistory_AndSaysSo()
    {
        var region = PanelRegionView.Build();
        var tabs = region.LayersTabs!;
        var seen = new List<string>();
        tabs.ActiveTabChanged += seen.Add;

        tabs.Select(PanelRegionView.HistoryPanelId);

        Assert.Equal([PanelRegionView.HistoryPanelId], seen);
        Assert.False(region.LayersHost.Visible);
        Assert.True(region.HistoryHost.Visible);
        Assert.Equal("History", region.LayersGroup.Title);
        Assert.Equal(1, tabs.StripForTest.ActiveIndex);
    }

    [EditorFact]
    public void PressingTheOtherTab_SelectsIt_AndPressingTheActiveOneChangesNothing()
    {
        var region = PanelRegionView.Build();
        var tabs = region.LayersTabs!;
        var seen = new List<string>();
        tabs.ActiveTabChanged += seen.Add;

        tabs.StripForTest.Press(0);
        tabs.StripForTest.Press(1);

        Assert.Equal([PanelRegionView.HistoryPanelId], seen);
        Assert.Equal(PanelRegionView.HistoryPanelId, tabs.ActiveTab);
    }

    [EditorFact]
    public void EachTab_OwnsItsCaptionAndTheGapAfterIt()
    {
        var strip = PanelRegionView.Build().LayersTabs!.StripForTest;
        var (layers, history) = PaintedCaptions(strip);
        float gap = history.X - (layers.X + layers.W);

        Assert.Equal(-1, strip.TabAt(-1f));
        Assert.Equal(0, strip.TabAt(0f));
        Assert.Equal(0, strip.TabAt(layers.W + gap / 2));
        Assert.Equal(1, strip.TabAt(history.X));
        Assert.Equal(1, strip.TabAt(history.X + history.W + gap / 2));
        Assert.Equal(-1, strip.TabAt(history.X + history.W + gap));
    }

    [EditorFact]
    public void ALeftPressOnACaption_SelectsItsTab_AndARightPressDoesNot()
    {
        var tabs = PanelRegionView.Build().LayersTabs!;
        var (_, history) = PaintedCaptions(tabs.StripForTest);
        int onHistory = (int)history.X + 1;

        PressStrip(tabs.StripForTest, MouseButton.Right, onHistory);
        Assert.Equal(PanelRegionView.LayersPanelId, tabs.ActiveTab);

        PressStrip(tabs.StripForTest, MouseButton.Left, onHistory);
        Assert.Equal(PanelRegionView.HistoryPanelId, tabs.ActiveTab);

        PressStrip(tabs.StripForTest, MouseButton.Left, -5);
        Assert.Equal(PanelRegionView.HistoryPanelId, tabs.ActiveTab);
    }

    // The strip's paint and press handlers are protected; where it paints its captions is where they are.
    private static (RecordingDrawingContext.Text Layers, RecordingDrawingContext.Text History) PaintedCaptions(
        PanelTabStrip strip
    )
    {
        var ctx = new RecordingDrawingContext();
        typeof(PanelTabStrip)
            .GetMethod(
                "OnPaintContent",
                BindingFlags.Instance | BindingFlags.NonPublic,
                [typeof(Darkraise.Win32UI.Graphics.IDrawingContext), typeof(Rectangle)]
            )!
            .Invoke(strip, [ctx, new Rectangle(0, 0, 400, 24)]);
        Assert.Equal(["LAYERS", "HISTORY"], ctx.Texts.Select(t => t.Value));
        return (ctx.Texts[0], ctx.Texts[1]);
    }

    private static void PressStrip(PanelTabStrip strip, MouseButton button, int x) =>
        typeof(PanelTabStrip)
            .GetMethod(
                "OnMouseDown",
                BindingFlags.Instance | BindingFlags.NonPublic,
                [typeof(MouseButton), typeof(int), typeof(int)]
            )!
            .Invoke(strip, [button, x, 12]);

    [EditorFact]
    public void TheTabStrip_MeasuresToItsTabs_LeavingTheRestOfTheHeaderToTheHeader()
    {
        var strip = PanelRegionView.Build().LayersTabs!.StripForTest;

        var size = strip.Measure(new Size(1000, 32));

        Assert.InRange(size.Width, 1, 999);
        Assert.Equal(1, strip.TabAt(size.Width - 1));
        Assert.Equal(0, strip.TabAt(0));
    }

    [EditorFact]
    public void ACollapsedGroup_HidesItsTabs_AndKeepsTheShownTabsTitle()
    {
        var region = PanelRegionView.Build();
        var tabs = region.LayersTabs!;
        tabs.Select(PanelRegionView.HistoryPanelId);

        region.LayersGroup.IsOpen = false;

        Assert.False(tabs.ShowsTabs);
        Assert.Equal("History", region.LayersGroup.Title);

        region.LayersGroup.IsOpen = true;

        Assert.True(tabs.ShowsTabs);
    }

    [EditorFact]
    public void Restricting_ShowsOnlyThatTabWithoutTabs_AndLiftingItRestoresTheChoice()
    {
        var region = PanelRegionView.Build();
        var tabs = region.LayersTabs!;

        tabs.Restrict(PanelRegionView.HistoryPanelId);

        Assert.Equal(PanelRegionView.HistoryPanelId, tabs.ShownTab);
        Assert.Equal(PanelRegionView.LayersPanelId, tabs.ActiveTab);
        Assert.False(tabs.ShowsTabs);
        Assert.True(region.HistoryHost.Visible);
        Assert.False(region.LayersHost.Visible);

        tabs.Restrict(null);

        Assert.Equal(PanelRegionView.LayersPanelId, tabs.ShownTab);
        Assert.True(tabs.ShowsTabs);
        Assert.True(region.LayersHost.Visible);
    }

    [EditorFact]
    public void AnUnknownTabIsRefused()
    {
        var tabs = PanelRegionView.Build().LayersTabs!;

        Assert.Throws<ArgumentOutOfRangeException>(() => tabs.Select("nope"));
        Assert.Throws<ArgumentOutOfRangeException>(() => tabs.Restrict("nope"));
    }

    [EditorFact]
    public void WithoutHistory_LayersStandsAlone_WithNoTabs()
    {
        var region = PanelRegionView.Build(EditorFeatures.All & ~EditorFeatures.HistoryPanel);

        Assert.Null(region.LayersTabs);
        Assert.Same(region.LayersHost, region.LayersGroup.Content);
        Assert.Null(region.LayersGroup.HeaderActions);
        Assert.Contains(region.Groups.Children, c => ReferenceEquals(c, region.LayersGroup));
    }

    [EditorFact]
    public void WithoutLayers_HistoryIsItsOwnGroup()
    {
        var region = PanelRegionView.Build(EditorFeatures.All & ~EditorFeatures.LayersPanel);

        Assert.Null(region.LayersTabs);
        Assert.Same(region.HistoryHost, region.HistoryGroup.Content);
        Assert.Contains(region.Groups.Children, c => ReferenceEquals(c, region.HistoryGroup));
        Assert.DoesNotContain(region.Groups.Children, c => ReferenceEquals(c, region.LayersGroup));
    }

    [EditorFact]
    public void EveryGroupWearsTheSmallCapitalsHeader()
    {
        var region = PanelRegionView.Build();
        Collapsible[] all =
        [
            region.DevelopGroup,
            region.LayersGroup,
            region.HistoryGroup,
            region.ColorGroup,
            region.PropertiesGroup,
            region.AdjustmentsGroup,
        ];

        Assert.All(all, g => Assert.Equal(CollapsibleHeaderStyle.Caps, g.HeaderStyle));
        Assert.All(all, g => Assert.Equal(CollapsibleHeaderSize.Default, g.HeaderSize));
    }

    [EditorFact]
    public void ActiveTabs_StartsEmpty_AndANullFromAFileIsEmpty()
    {
        Assert.Empty(new PanelLayoutSettings().ActiveTabs);
        Assert.Empty(new PanelLayoutSettings { ActiveTabs = null! }.ActiveTabs);
    }
}
