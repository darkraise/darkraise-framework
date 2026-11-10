using System.Collections.Immutable;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

/// <summary>One icon of the strip: the panel it opens, the group holding that panel, its glyph and its name.</summary>
public sealed record PanelIconEntry(string PanelId, Collapsible Group, IconKind Icon, string Title);

/// <summary>
/// The panel column folded into a strip of square panel icons (spec §5.3). A click opens that panel as a flyout beside
/// the strip; Escape, a click outside or the icon again closes it. The flyout borrows the panel's content from its
/// group and gives it back on close, so a panel's subtree is never in two places and never disposed.
///
/// <para>While a panel is borrowed it sits under the popover's <see cref="Popover.Content"/>, which the popover
/// refreshes itself on a theme change; once returned it is back in the main tree, which the window refreshes.</para>
/// </summary>
public sealed class PanelIconStrip : IDisposable
{
    private readonly PanelRegion _region;
    private Action<Popover, bool> _setOpen;
    private readonly Panel _flyoutBody;
    private readonly Label _flyoutTitle;
    private readonly Dictionary<string, Button> _buttons = [];
    private ImmutableArray<PanelIconEntry> _entries = [];
    private PanelIconEntry? _open;
    private Control? _borrowed;
    private bool _disposed;

    /// <param name="region">The column the strip stands for.</param>
    /// <param name="setOpen">
    /// Opens and closes the flyout. Null sets <see cref="Popover.IsOpen"/>; a test passes a recorder, since a real
    /// popover is a top-level window.
    /// </param>
    public PanelIconStrip(PanelRegion region, Action<Popover, bool>? setOpen = null)
    {
        ArgumentNullException.ThrowIfNull(region);
        _region = region;
        _setOpen = setOpen ?? ((popover, open) => popover.IsOpen = open);
        var tokens = ThemeManager.Current;
        Root = new Panel
        {
            Name = "panel-icon-strip",
            Width = EditorMetrics.IconStripWidth,
            Surface = SurfaceLevel.Sidebar,
            Padding = new Padding(tokens.SpacingXs),
            Layout = new StackLayout(Orientation.Vertical, tokens.SpacingXs) { Align = StackAlign.Center },
            Visible = false,
        };
        _flyoutTitle = new Label { FontSizeKind = FontSize.Sm, TextColor = ThemeColor.Muted };
        _flyoutBody = new Panel
        {
            Width = EditorMetrics.FlyoutWidth,
            Layout = new StackLayout(Orientation.Vertical, tokens.SpacingSm),
        };
        _flyoutBody.Add(_flyoutTitle);
        Flyout = new Popover
        {
            Placement = PopoverPlacement.LeftStart,
            AttachTriggerEvents = false,
            Content = _flyoutBody,
        };
        Flyout.Closed += OnFlyoutClosed;
        region.ColumnChanged += Refresh;
        Refresh();
    }

    /// <summary>The strip a host docks beside the column. Hidden until a screen mode shows it.</summary>
    public Panel Root { get; }

    public Popover Flyout { get; }

    public ImmutableArray<PanelIconEntry> Entries => _entries;

    /// <summary>The panel shown in the flyout, or null when it is closed.</summary>
    public string? OpenPanelId => _open?.PanelId;

    /// <summary>The group whose panel the flyout shows, or null when it is closed.</summary>
    internal Collapsible? OpenGroup => _open?.Group;

    /// <summary>Raised after the flyout opens on a panel or closes.</summary>
    internal event Action? OpenPanelChanged;

    /// <summary>Opens <paramref name="panelId"/>'s flyout, or closes it when it is the one open.</summary>
    public void Toggle(string panelId)
    {
        if (_open?.PanelId == panelId)
        {
            Close();
            return;
        }
        Close();
        if (_disposed || _entries.FirstOrDefault(e => e.PanelId == panelId) is not { } entry)
            return;
        if (_region.LayersTabs is { } tabs && ReferenceEquals(entry.Group, tabs.Group))
            tabs.Select(panelId);
        if (entry.Group.Content is not { } content)
            return;

        entry.Group.Detach(content);
        content.Visible = true;
        _flyoutTitle.Text = entry.Title.ToUpperInvariant();
        _flyoutBody.Add(content);
        _borrowed = content;
        _open = entry;
        if (_buttons.TryGetValue(panelId, out var button))
        {
            button.Variant = ButtonVariant.Secondary;
            Flyout.Target = button;
        }
        _setOpen(Flyout, true);
        OpenPanelChanged?.Invoke();
    }

    /// <summary>Closes the flyout and gives the borrowed panel back to its group. Does nothing when closed.</summary>
    public void Close()
    {
        if (_open is not { } entry || _borrowed is not { } content)
            return;
        // Cleared first: closing the popover raises Closed, which lands back here.
        _open = null;
        _borrowed = null;
        if (_buttons.TryGetValue(entry.PanelId, out var button))
            button.Variant = ButtonVariant.Ghost;
        _setOpen(Flyout, false);
        _flyoutBody.Detach(content);
        entry.Group.Add(content);
        content.Visible = entry.Group.IsOpen;
        OpenPanelChanged?.Invoke();
    }

    /// <summary>
    /// Rebuilds the icons from the column: one per group on screen, in column order, and one per tab of the shared
    /// group (only the shown one while it is restricted). A flyout whose panel left the column is closed.
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
            return;
        var entries = ImmutableArray.CreateBuilder<PanelIconEntry>();
        foreach (var group in _region.Groups.Children.OfType<Collapsible>())
        {
            if (!group.Visible)
                continue;
            if (_region.LayersTabs is { } tabs && ReferenceEquals(group, tabs.Group))
            {
                foreach (var tab in tabs.Tabs)
                    if (!tabs.IsRestricted || tab.Id == tabs.ShownTab)
                        entries.Add(new PanelIconEntry(tab.Id, group, IconFor(tab.Id), tab.Title));
                continue;
            }
            if (PanelIdOf(group) is { } id)
                entries.Add(new PanelIconEntry(id, group, IconFor(id), group.Title));
        }

        var next = entries.ToImmutable();
        if (_open is { } open && !next.Any(e => e.PanelId == open.PanelId))
            Close();
        // Every pane or group toggle lands here, mostly with the icons already on show.
        if (next.SequenceEqual(_entries))
            return;
        _entries = next;
        RebuildButtons();
    }

    /// <summary>The glyph for a panel id; a panel this table does not know gets a generic panel glyph.</summary>
    public static IconKind IconFor(string panelId) =>
        panelId switch
        {
            PanelRegionView.DevelopPanelId => IconKind.Aperture,
            PanelRegionView.LayersPanelId => IconKind.Layers,
            PanelRegionView.HistoryPanelId => IconKind.History,
            PanelRegionView.ColorPanelId => IconKind.Palette,
            PanelRegionView.PropertiesPanelId => IconKind.SlidersHorizontal,
            PanelRegionView.AdjustmentsPanelId => IconKind.Contrast,
            PanelRegionView.HistogramPanelId => IconKind.ChartColumn,
            PanelRegionView.SlicesPanelId => IconKind.LayoutGrid,
            _ => IconKind.PanelRight,
        };

    public void Dispose()
    {
        if (_disposed)
            return;
        Close();
        _disposed = true;
        _region.ColumnChanged -= Refresh;
        Flyout.Closed -= OnFlyoutClosed;
        Flyout.Dispose();
    }

    internal void FlyoutClosedForTest() => OnFlyoutClosed();

    /// <summary>
    /// Replaces the opener the strip was built with. A workspace builds its strip itself with the real opener, which
    /// would create a top-level popup window under test.
    /// </summary>
    internal void UseFlyoutOpenerForTest(Action<Popover, bool> setOpen) => _setOpen = setOpen;

    private void OnFlyoutClosed() => Close();

    private string? PanelIdOf(Collapsible group) =>
        ReferenceEquals(group, _region.HistogramGroup) ? PanelRegionView.HistogramPanelId
        : ReferenceEquals(group, _region.DevelopGroup) ? PanelRegionView.DevelopPanelId
        : ReferenceEquals(group, _region.SlicesGroup) ? PanelRegionView.SlicesPanelId
        : ReferenceEquals(group, _region.LayersGroup) ? PanelRegionView.LayersPanelId
        : ReferenceEquals(group, _region.HistoryGroup) ? PanelRegionView.HistoryPanelId
        : ReferenceEquals(group, _region.ColorGroup) ? PanelRegionView.ColorPanelId
        : ReferenceEquals(group, _region.PropertiesGroup) ? PanelRegionView.PropertiesPanelId
        : ReferenceEquals(group, _region.AdjustmentsGroup) ? PanelRegionView.AdjustmentsPanelId
        : null;

    private void RebuildButtons()
    {
        foreach (var child in Root.Children.ToArray())
            Root.Remove(child);
        _buttons.Clear();
        foreach (var entry in _entries)
        {
            string id = entry.PanelId;
            var button = new Button
            {
                Name = "panel-icon-" + id,
                Icon = entry.Icon,
                IconSize = EditorMetrics.Glyph,
                Width = EditorMetrics.IconButton,
                Height = EditorMetrics.IconButton,
                Variant = id == _open?.PanelId ? ButtonVariant.Secondary : ButtonVariant.Ghost,
            };
            _ = new Tooltip { Target = button, Text = entry.Title };
            button.Click += () => Toggle(id);
            _buttons[id] = button;
            Root.Add(button);
        }
        if (_open is { } open && _buttons.TryGetValue(open.PanelId, out var target))
            Flyout.Target = target;
    }
}
