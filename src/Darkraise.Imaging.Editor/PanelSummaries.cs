using System.Collections.Immutable;
using System.Globalization;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// What a collapsed panel group's header says (spec §5.3): enough to know what is inside without opening it. Pure,
/// so the workspace only decides when to ask.
/// </summary>
public static class PanelSummaries
{
    public const string Adjustments = "Adds a layer";

    /// <summary>"N layers · active name", or the count alone when no row is active.</summary>
    public static string Layers(ImmutableArray<LayerRowInfo> rows, LayerId? active)
    {
        if (rows.IsDefaultOrEmpty)
            return "No layers";
        string count = rows.Length.ToString(CultureInfo.InvariantCulture) + (rows.Length == 1 ? " layer" : " layers");
        return Find(rows, active) is { } row ? count + " · " + row.Name : count;
    }

    /// <summary>The current step's name; the base row's name before any step; empty with no document.</summary>
    public static string History(HistorySnapshot? snapshot) =>
        snapshot is null ? ""
        : snapshot.CurrentIndex >= 0 && snapshot.CurrentIndex < snapshot.Entries.Length
            ? snapshot.Entries[snapshot.CurrentIndex].DisplayName
        : HistoryPanelViewModel.BaseRowName;

    /// <summary>Lowercase #rrggbb, the form the Color panel's hex field shows.</summary>
    public static string Color(ColorRgba foreground) =>
        string.Create(CultureInfo.InvariantCulture, $"#{foreground.R:x2}{foreground.G:x2}{foreground.B:x2}");

    /// <summary>"active name · kind", or empty when no row is active.</summary>
    public static string Properties(ImmutableArray<LayerRowInfo> rows, LayerId? active) =>
        Find(rows, active) is { } row ? row.Name + " · " + KindOf(row) : "";

    /// <summary>
    /// An adjustment's own name for the nine the panel offers (<see cref="AdjustmentDefaults.NameFor"/> refuses the
    /// rest), else what kind of layer the row is.
    /// </summary>
    public static string KindOf(LayerRowInfo row) =>
        row.Adjustment is { } kind
            ? (AdjustmentDefaults.Tier1.Contains(kind) ? AdjustmentDefaults.NameFor(kind) : kind.ToString())
        : row.IsGroup ? "group"
        : row.IsRaster ? "pixel layer"
        : "layer";

    private static LayerRowInfo? Find(ImmutableArray<LayerRowInfo> rows, LayerId? active)
    {
        if (active is not { } id || rows.IsDefaultOrEmpty)
            return null;
        foreach (var row in rows)
            if (row.Id == id)
                return row;
        return null;
    }
}
