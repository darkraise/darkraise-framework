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

    public PanelLayoutController(IEditorSettingsStore settings, ImmutableArray<string> defaultOrder)
    {
        _settings = settings;
        _defaultOrder = defaultOrder;
        Order = Resolve(settings.Current.PanelLayout.Order);
    }

    /// <summary>Saved order, filtered to panels that still ship, with newly added panels appended.</summary>
    public ImmutableArray<string> Order { get; private set; }

    public bool IsCollapsed(string panelId) => _settings.Current.PanelLayout.Collapsed.GetValueOrDefault(panelId, false);

    public double WidthOrDefault(string panelId, double fallback) =>
        _settings.Current.PanelLayout.Widths.GetValueOrDefault(panelId, fallback);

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
    /// Points the region's groups at a view mode (spec §4.3). In Develop the Develop group appears and
    /// Layers, Properties and Adjustments go off screen; History and Colour stay, because develop commits
    /// are ordinary history entries and the eyedropper still reads colours off the canvas. In Layers it
    /// is the other way round.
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
        bool develop = mode == DocumentViewMode.Develop;
        if (develop)
            region.DevelopGroup.IsOpen = !IsCollapsed(PanelRegionView.DevelopPanelId);
        region.DevelopGroup.Visible = develop;
        region.LayersGroup.Visible = !develop;
        region.PropertiesGroup.Visible = !develop;
        region.AdjustmentsGroup.Visible = !develop;
        PanelRegionView.UpdatePaneVisibility(region);
    }

    private void Mutate(Func<PanelLayoutSettings, PanelLayoutSettings> change) =>
        // `with` preserves SchemaVersion and every unrelated section (DarkfotoSettings).
        _settings.Update(settings => settings with { PanelLayout = change(settings.PanelLayout) });

    private ImmutableArray<string> Resolve(ImmutableArray<string> saved)
    {
        var builder = ImmutableArray.CreateBuilder<string>(_defaultOrder.Length);
        foreach (var id in saved)
            if (_defaultOrder.Contains(id) && !builder.Contains(id))
                builder.Add(id); // a panel that no longer ships must not resurrect
        foreach (var id in _defaultOrder)
            if (!builder.Contains(id))
                builder.Add(id); // a panel added since the file was written must not vanish
        return builder.ToImmutable();
    }
}
