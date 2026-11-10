using Darkraise.Imaging.Editor.Panels;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The rule behind FR-UI-06's headline: exactly one selected row whose <see
/// cref="Ports.LayerRowInfo.IsAdjustment"/> is true opens that layer in the Properties panel; zero rows,
/// several rows, or a non-adjustment row clears it. A free function rather than a subscriber of its own —
/// <c>ShellWindowBuilder</c>'s <c>OnLayerSelectionChanged</c> is the one place
/// <see cref="LayersPanelViewModel.SelectedIds"/> is already watched (a second subscription would
/// double-handle the same change and could race the Layer menu's own refresh), so this is called FROM
/// that handler rather than listening independently.
/// </summary>
public static class AdjustmentSelectionBinder
{
    /// <summary>
    /// Releases any live scrub before reading the new selection (design spec §4): a scrub holds the
    /// document's one interactive slot, pinned to the layer it began on, and a commit made after the
    /// selection has already moved on would land in that OLD layer's history under the guise of whatever
    /// the person just clicked. <see cref="PropertiesPanelViewModel.ReleaseAsync"/> is a no-op when
    /// nothing is open, so this runs unconditionally rather than only when a scrub is known to be live.
    ///
    /// <para>A release fault is swallowed here rather than surfaced anywhere: it was not raised by an
    /// edit the person is mid-gesture on — <c>PropertiesPanelView</c>'s own Fire() already reports those
    /// faults to its status line — so there is no gesture in progress for a message to explain, and
    /// letting it propagate would crash the shell on the very click that moved the selection. "A scrub
    /// must never crash the shell" applies to every path a scrub can end on, not only the interactive
    /// ones.</para>
    /// </summary>
    public static async Task SyncAsync(
        LayersPanelViewModel layers,
        PropertiesPanelViewModel properties,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(properties);

        try
        {
            await properties.ReleaseAsync(ct).ConfigureAwait(true);
        }
        catch
        {
            // See the remarks above: intentionally unreported.
        }

        var selected = layers.SelectedIds;
        var row = selected.Count == 1 ? layers.Rows.FirstOrDefault(r => r.Id == selected[0]) : null;

        if (row is { Info.IsAdjustment: true })
            properties.Select(row.Info.Id, row.Info.Adjustment!.Value, row.Info.Parameters!);
        else
            properties.Clear();
    }

    /// <summary>
    /// Re-reads the open adjustment's values from the layer rows, without releasing a scrub: run after every refresh
    /// of the rows, which is how an undo or a redo reaches the panel.
    /// </summary>
    public static void ResyncValues(LayersPanelViewModel layers, PropertiesPanelViewModel properties)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(properties);
        if (properties.Layer is not { } id)
            return;
        if (
            layers.Rows.FirstOrDefault(r => r.Id == id) is
            { Info: { IsAdjustment: true, Adjustment: { } kind, Parameters: { } parameters } }
        )
            properties.Resync(id, kind, parameters);
    }
}
