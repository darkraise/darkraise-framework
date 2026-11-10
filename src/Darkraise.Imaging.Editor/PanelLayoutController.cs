using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Persists the right stack's collapse state, widths and group order (FR-UI-08). Widths are doubles
/// while DockPane.Extent is an int (Controls/DockPane.cs:133); the conversion happens at that seam, and
/// because DockPane raises no extent-changed event — OpenChanged (:227) is its only public event — the
/// shell samples Extent at defined moments (resize-grip release, pane teardown, shutdown) rather than
/// subscribing to something that does not exist.
/// </summary>
public sealed class PanelLayoutController
{
    private readonly IEditorSettingsStore _settings;
    private readonly ImmutableArray<string> _defaultOrder;

    /// <summary>The view mode <see cref="ApplyViewMode"/> was last given, which <see cref="Arrange"/> applies again.</summary>
    private DocumentViewMode _mode = DocumentViewMode.Layers;

    public PanelLayoutController(IEditorSettingsStore settings, ImmutableArray<string> defaultOrder)
    {
        _settings = settings;
        _defaultOrder = defaultOrder;
        Order = Resolve(settings.Current.PanelLayout.Order);
    }

    /// <summary>
    /// Saved order, filtered to panels that still ship, with missing panels that lead the default order prepended and
    /// other missing panels appended.
    /// </summary>
    public ImmutableArray<string> Order { get; private set; }

    public bool IsCollapsed(string panelId) => _settings.Current.PanelLayout.Collapsed.GetValueOrDefault(panelId, false);

    public double WidthOrDefault(string panelId, double fallback) =>
        _settings.Current.PanelLayout.Widths.GetValueOrDefault(panelId, fallback);

    /// <summary>Absence from <see cref="PanelLayoutSettings.Visible"/> means visible, so a panel added since the file was written shows.</summary>
    public bool IsVisible(string panelId) => _settings.Current.PanelLayout.Visible.GetValueOrDefault(panelId, true);

    public void SetActiveTab(string groupId, string tabId) =>
        Mutate(layout => layout with { ActiveTabs = layout.ActiveTabs.SetItem(groupId, tabId) });

    /// <summary>
    /// Puts the saved arrangement on <paramref name="region"/> (FR-UI-08, spec §5.3): the group order, each group's
    /// collapse state, the shared group's tab, and each panel's visibility under the view last applied. The saved
    /// order is read again, so an arrangement written since construction — a saved layout being applied — takes
    /// effect.
    /// </summary>
    public void Arrange(PanelRegion region)
    {
        ArgumentNullException.ThrowIfNull(region);
        Order = Resolve(_settings.Current.PanelLayout.Order);

        var ordered = new List<Collapsible>();
        foreach (var id in Order)
            if (GroupFor(region, id) is { } group && ReferenceEquals(group.Parent, region.Groups) && !ordered.Contains(group))
                ordered.Add(group);
        // Detach, never Remove: Remove disposes the subtree, and each group comes straight back.
        if (!region.Groups.Children.OfType<Collapsible>().Where(ordered.Contains).SequenceEqual(ordered))
        {
            foreach (var group in ordered)
                region.Groups.Detach(group);
            foreach (var group in ordered)
                region.Groups.Add(group);
        }

        foreach (var id in Order)
        {
            // The pair's collapse state is the Layers id's (spec §5.3); History's own key is History's alone.
            if (id == PanelRegionView.HistoryPanelId && region.LayersTabs is not null)
                continue;
            if (GroupFor(region, id) is { } group)
                group.IsOpen = !IsCollapsed(id);
        }

        if (region.LayersTabs is { } tabs)
        {
            string? saved = _settings.Current.PanelLayout.ActiveTabs.GetValueOrDefault(PanelRegionView.LayersPanelId);
            tabs.Select(saved is not null && tabs.Tabs.Any(t => t.Id == saved) ? saved : tabs.Tabs[0].Id);
        }

        ApplyViewMode(region, _mode);
    }

    public void SetCollapsed(string panelId, bool collapsed) =>
        Mutate(layout => layout with { Collapsed = layout.Collapsed.SetItem(panelId, collapsed) });

    public void SetWidth(string panelId, double width) =>
        Mutate(layout => layout with { Widths = layout.Widths.SetItem(panelId, width) });

    public void SetOrder(IEnumerable<string> order)
    {
        Order = Resolve([.. order]);
        Mutate(layout => layout with { Order = Order });
    }

    /// <summary>
    /// Points the region's groups at a view mode (spec §4.3) and at the saved visibility (spec §5.3). In Develop the
    /// Develop group appears and Layers, Properties and Adjustments go off screen; History and Colour stay, because
    /// develop commits are ordinary history entries and the eyedropper still reads colours off the canvas. In Layers
    /// it is the other way round. A panel saved invisible stays off screen in either.
    ///
    /// <para>With Layers and History sharing one group, the group shows both tabs when both may show and the one
    /// that may, alone and without tabs, otherwise — so in Develop it stays in the column for History.</para>
    ///
    /// <para><b>Why <see cref="Control.Visible"/> and not <c>IsOpen</c>.</b> Both take a group out of the
    /// column — <c>StackLayout</c> skips invisible children when it measures and arranges — but only one
    /// of them is reversible. A group's <c>IsOpen</c> is the person's own collapse state and the shell
    /// persists every change of it, so hiding by collapsing would write "the user closed Properties" into
    /// settings.json, and leaving Develop could then only restore a guess. Leaving <c>IsOpen</c> untouched
    /// is what makes "give back whatever was open" exact: a group collapsed before Develop is still
    /// collapsed after it, and one left open is still open.</para>
    ///
    /// <para>The Develop group's own <c>IsOpen</c> IS read from the saved layout, because that one is a
    /// preference like every other panel's.</para>
    /// </summary>
    public void ApplyViewMode(PanelRegion region, DocumentViewMode mode)
    {
        ArgumentNullException.ThrowIfNull(region);
        _mode = mode;
        bool develop = mode == DocumentViewMode.Develop;
        if (develop)
            region.DevelopGroup.IsOpen = !IsCollapsed(PanelRegionView.DevelopPanelId);
        region.DevelopGroup.Visible = develop && IsVisible(PanelRegionView.DevelopPanelId);
        // The Develop panel carries its own histogram (spec §6.5); the column's would show the same picture twice.
        region.HistogramGroup.Visible = !develop && IsVisible(PanelRegionView.HistogramPanelId);
        region.SlicesGroup.Visible = !develop && IsVisible(PanelRegionView.SlicesPanelId);

        bool layersShown = !develop && IsVisible(PanelRegionView.LayersPanelId);
        bool historyShown = IsVisible(PanelRegionView.HistoryPanelId);
        if (region.LayersTabs is { } tabs)
        {
            tabs.Restrict(
                layersShown && historyShown ? null
                : historyShown ? PanelRegionView.HistoryPanelId
                : PanelRegionView.LayersPanelId
            );
            region.LayersGroup.Visible = layersShown || historyShown;
        }
        else
        {
            region.LayersGroup.Visible = layersShown;
            region.HistoryGroup.Visible = historyShown;
        }

        region.ColorGroup.Visible = IsVisible(PanelRegionView.ColorPanelId);
        region.PropertiesGroup.Visible = !develop && IsVisible(PanelRegionView.PropertiesPanelId);
        region.AdjustmentsGroup.Visible = !develop && IsVisible(PanelRegionView.AdjustmentsPanelId);
        PanelRegionView.UpdatePaneVisibility(region);
    }

    /// <summary>The group a panel id lives in: with the pair shared, History's is the Layers group.</summary>
    private static Collapsible? GroupFor(PanelRegion region, string panelId) =>
        panelId switch
        {
            PanelRegionView.HistogramPanelId => region.HistogramGroup,
            PanelRegionView.DevelopPanelId => region.DevelopGroup,
            PanelRegionView.SlicesPanelId => region.SlicesGroup,
            PanelRegionView.LayersPanelId => region.LayersGroup,
            PanelRegionView.HistoryPanelId => region.LayersTabs is null ? region.HistoryGroup : region.LayersGroup,
            PanelRegionView.ColorPanelId => region.ColorGroup,
            PanelRegionView.PropertiesPanelId => region.PropertiesGroup,
            PanelRegionView.AdjustmentsPanelId => region.AdjustmentsGroup,
            _ => null,
        };

    private void Mutate(Func<PanelLayoutSettings, PanelLayoutSettings> change) =>
        // `with` preserves SchemaVersion and every unrelated section (DarkfotoSettings).
        _settings.Update(settings => settings with { PanelLayout = change(settings.PanelLayout) });

    /// <summary>
    /// The saved order made whole. A panel that no longer ships is dropped. A missing panel that leads the default order
    /// (it comes before the first id the saved order holds) goes at the head, so a panel shipped to lead the column, as
    /// the Histogram was (spec §6.2), leads an order saved before it existed; any other missing panel is appended.
    /// </summary>
    private ImmutableArray<string> Resolve(ImmutableArray<string> saved)
    {
        var kept = new List<string>(_defaultOrder.Length);
        foreach (var id in saved)
            if (_defaultOrder.Contains(id) && !kept.Contains(id))
                kept.Add(id); // a panel that no longer ships must not resurrect

        var builder = ImmutableArray.CreateBuilder<string>(_defaultOrder.Length);
        for (int lead = 0; kept.Count > 0 && lead < _defaultOrder.Length && !kept.Contains(_defaultOrder[lead]); lead++)
            builder.Add(_defaultOrder[lead]); // a panel shipped to lead the column must not land at its foot
        builder.AddRange(kept);
        foreach (var id in _defaultOrder)
            if (!builder.Contains(id))
                builder.Add(id); // a panel added since the file was written must not vanish
        return builder.ToImmutable();
    }
}
