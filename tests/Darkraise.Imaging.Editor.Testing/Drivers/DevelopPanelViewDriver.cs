using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The Develop panel's internal control lookups (D-ED9).</summary>
public static class DevelopPanelViewDriver
{
    public static IEnumerable<Slider> SlidersForTest(Panel host) => DevelopPanelView.SlidersForTest(host);

    public static Slider SliderForTest(Panel host, string label) => DevelopPanelView.SliderForTest(host, label);

    /// <summary>
    /// The Presets group as the list it was before spec 6.5 made it a grid, kept for consumers that raise
    /// the list's events by reflection. The list is detached and never painted: its rows are the preset
    /// names in the grid's order, a row on <see cref="ListBox.HoveredIndexChanged"/> enters that tile,
    /// <c>-1</c> leaves, and <see cref="ListBox.ItemActivated"/> clicks that tile, each through the tile's
    /// own path. Real pointer input cannot reach it.
    /// </summary>
    public static ListBox PresetListForTest(Panel host)
    {
        var tiles = DevelopPanelView.PresetTilesForTest(host);
        var list = new ListBox { ActivateOnClick = true };
        list.Items.AddRange(tiles.Select(t => t.Caption));
        list.HoveredIndexChanged += index =>
        {
            if (index >= 0)
                tiles[index].EnterForTest();
            // Every tile's leave reaches the same HoverLeave, which is a no-op unless a preview stands.
            else if (tiles.Count > 0)
                tiles[0].LeaveForTest();
        };
        list.ItemActivated += index => tiles[index].ClickForTest();
        return list;
    }

    /// <summary>The presets on screen, in the grid's order.</summary>
    public static IReadOnlyList<string> PresetNamesForTest(Panel host) =>
        [.. DevelopPanelView.PresetTilesForTest(host).Select(t => t.Caption)];

    /// <summary>The pointer arriving on a preset's tile: what previews it.</summary>
    public static void HoverPresetForTest(Panel host, string name) => Tile(host, name).EnterForTest();

    /// <summary>The pointer leaving a preset's tile: what puts the session's own picture back.</summary>
    public static void LeavePresetForTest(Panel host, string name) => Tile(host, name).LeaveForTest();

    /// <summary>A click on a preset's tile: what applies it.</summary>
    public static void ApplyPresetForTest(Panel host, string name) => Tile(host, name).ClickForTest();

    private static PresetThumbnailTile Tile(Panel host, string name) =>
        DevelopPanelView.PresetTilesForTest(host).Single(t => t.Caption == name);
}
