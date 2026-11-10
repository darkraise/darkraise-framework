using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The right-hand stack of panel groups, per FR-UI-08. The pane takes layout space rather than
/// overlaying, so the canvas narrows when it opens — which is why the canvas refits from its own
/// arrange rather than from an event here. <see cref="DockPane"/> raises nothing when its extent
/// changes; <see cref="DockPane.OpenChanged"/> is its only event.
/// </summary>
public sealed record PanelRegion(
    DockPane Pane,
    Accordion Groups,
    Panel DevelopHost,
    Panel LayersHost,
    Panel HistoryHost,
    Panel ColorHost,
    Panel PropertiesHost,
    Panel AdjustmentsHost,
    Collapsible DevelopGroup,
    Collapsible LayersGroup,
    Collapsible HistoryGroup,
    Collapsible ColorGroup,
    Collapsible PropertiesGroup,
    Collapsible AdjustmentsGroup
)
{
    private readonly PanelTabGroup? _layersTabs;

    /// <summary>
    /// The Layers and History tabs sharing <see cref="LayersGroup"/> (spec §5.3), or null when the two are not both
    /// in the column — then each panel is its own group, as before.
    /// </summary>
    public PanelTabGroup? LayersTabs
    {
        get => _layersTabs;
        init
        {
            _layersTabs = value;
            // Restricting the shared group changes which tabs the column offers, whoever restricts it.
            if (value is not null)
                value.RestrictionChanged += NotifyColumnChanged;
        }
    }

    /// <summary>The Histogram, Navigator and Info panel's host (spec §6.2).</summary>
    public Panel HistogramHost { get; init; } = new();

    /// <summary>The Histogram panel's group, first in the column; out of the column without the LayersPanel feature.</summary>
    public Collapsible HistogramGroup { get; init; } = new();

    /// <summary>The Slices panel's host.</summary>
    public Panel SlicesHost { get; init; } = new();

    /// <summary>The Slices panel's group, above Layers; out of the column without the Slices feature.</summary>
    public Collapsible SlicesGroup { get; init; } = new();

    /// <summary>
    /// True while the column is folded away — into the icon strip, or hidden with the other chrome (spec §5.3). The
    /// pane then stays hidden whatever its groups say, so a view switch cannot bring it back.
    /// </summary>
    public bool PaneSuppressed { get; set; }

    /// <summary>Raised after anything may have changed which groups the column shows.</summary>
    public event Action? ColumnChanged;

    internal void NotifyColumnChanged() => ColumnChanged?.Invoke();
}

public static class PanelRegionView
{
    /// <summary>Panel ids, used as the keys panel-layout persistence stores under.</summary>
    public const string DevelopPanelId = "develop";
    public const string LayersPanelId = "layers";
    public const string HistoryPanelId = "history";
    public const string ColorPanelId = "color";
    public const string PropertiesPanelId = "properties";
    public const string AdjustmentsPanelId = "adjustments";

    /// <summary>Reserved for the Histogram, Navigator and Info panel (spec §6.2), which joins the column later.</summary>
    public const string HistogramPanelId = "histogram";

    public const string SlicesPanelId = "slices";

    /// <summary>
    /// The key the <see cref="DockPane"/>'s own width and open state persist under. Deliberately not one
    /// of the panel ids: the groups share ONE pane, so the pane's state is the region's rather than
    /// any single panel's. Keying it under <see cref="LayersPanelId"/> — the obvious shortcut, since there is
    /// only one width to store — would make collapsing the Layers group close the whole right-hand region
    /// on the next launch.
    /// </summary>
    public const string RegionId = "region";

    /// <summary>
    /// Narrow enough to leave the canvas usable on a small window, wide enough for a layer row's
    /// thumbnail, name and eye without the name clipping at the default density.
    /// </summary>
    public const int MinExtentPx = EditorMetrics.PanelMinWidth; // metrics-exempt: public alias of EditorMetrics.PanelMinWidth

    public const int DefaultExtentPx = EditorMetrics.PanelWidth; // metrics-exempt: public alias of EditorMetrics.PanelWidth

    /// <param name="features">
    /// Which panels join the column (spec §5.2). A disabled panel's group and host are built too, so the record
    /// stays whole, but the group never joins the column and never shows.
    /// </param>
    public static PanelRegion Build(EditorFeatures features = EditorFeatures.All)
    {
        var histogramHost = new Panel();
        var slicesHost = new Panel();
        var developHost = new StackPanel { Gap = StackGap.Md };
        var layersHost = new Panel();
        var historyHost = new Panel();
        var colorHost = new Panel();
        var propertiesHost = new Panel();
        var adjustmentsHost = new Panel();

        // Doc 12's layout shows Layers and History open at once; single expansion would collapse
        // one whenever the other opened.
        var groups = new Accordion { SingleExpansion = false };
        // Accordion zeroes its padding in its constructor, so the inset is set after it. It keeps every
        // panel's first pixel off the column's resize grip, which is docked flush against the content.
        groups.Padding = new Padding(ThemeManager.Current.SpacingSm, 0, 0, 0);

        // AddPane returns the accordion, not the Collapsible it wrapped the content in, and the Window menu's
        // per-group toggles drive those directly, so an enabled group is read back as the child AddPane just
        // appended. A group that does not join the column — a disabled panel's, or History's while it is a tab —
        // is built anyway so the record stays whole. Every group wears the small-capitals header (spec §5.3);
        // Default rather than Large because Collapsible has no free height and Cell is the step nearest the
        // editor's 30 px panel header.
        Collapsible Group(string panelId, string title, Control? content, bool startOpen)
        {
            Collapsible group;
            if (content is not null && EditorFeatureMap.IsPanelEnabled(panelId, features))
            {
                groups.AddPane(title, content, startOpen: startOpen);
                group = (Collapsible)groups.Children[groups.Children.Count - 1];
            }
            else
            {
                group = new Collapsible
                {
                    Title = title,
                    Content = content,
                    IsOpen = startOpen,
                };
            }
            group.HeaderSize = CollapsibleHeaderSize.Default;
            group.HeaderStyle = CollapsibleHeaderStyle.Caps;
            return group;
        }

        // Spec §5.3: with both panels on, History is a tab beside Layers in ONE group keyed by LayersPanelId. The
        // hosts stay the hosts the workspace attaches the panels to; only their parent changes.
        bool shareLayersGroup =
            EditorFeatureMap.IsPanelEnabled(LayersPanelId, features) && EditorFeatureMap.IsPanelEnabled(HistoryPanelId, features);
        Control layersContent = layersHost;
        if (shareLayersGroup)
        {
            var tabBody = new Panel { Layout = new StackLayout(Orientation.Vertical) };
            tabBody.Add(layersHost);
            tabBody.Add(historyHost);
            layersContent = tabBody;
        }

        // First in the column (spec §6.2): it reads the whole view, so it sits above every panel it describes.
        var histogramGroup = Group(HistogramPanelId, "Histogram", histogramHost, startOpen: true);
        // Develop next, under the Histogram: in Develop view, where those two are the only groups above History and
        // Colour, it sits where Layers sits in the editor rather than under the panels it replaces.
        var developGroup = Group(DevelopPanelId, "Develop", developHost, startOpen: true);
        var slicesGroup = Group(SlicesPanelId, "Slices", slicesHost, startOpen: true);
        var layersGroup = Group(LayersPanelId, "Layers", layersContent, startOpen: true);
        var historyGroup = Group(HistoryPanelId, "History", shareLayersGroup ? null : historyHost, startOpen: true);
        var colorGroup = Group(ColorPanelId, "Color", colorHost, startOpen: true);
        var propertiesGroup = Group(PropertiesPanelId, "Properties", propertiesHost, startOpen: true);
        // Adjustments starts closed: it is a launcher rather than something a person watches, and every other group
        // already starts open, so one more in a 280 px pane would squeeze the Layers panel to a row or two.
        var adjustmentsGroup = Group(AdjustmentsPanelId, "Adjustments", adjustmentsHost, startOpen: false);
        var layersTabs = shareLayersGroup
            ? new PanelTabGroup(
                layersGroup,
                [new PanelTab(LayersPanelId, "Layers", layersHost), new PanelTab(HistoryPanelId, "History", historyHost)]
            )
            : null;

        // Hidden until a Develop view shows it. StackLayout skips invisible children when it measures and
        // arranges, so this genuinely takes the group out of the column rather than leaving an empty header
        // behind. Visible, not IsOpen: collapsing would be persisted as the person's own choice by the
        // shell's OpenChanged handler, and a view mode is not a layout preference.
        developGroup.Visible = false;

        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Content = groups,
            Extent = DefaultExtentPx,
            MinExtent = MinExtentPx,
            ShowResizeGrip = true,
            ContentOverflow = ScrollOverflow.Vertical,
        };

        var region = new PanelRegion(
            pane,
            groups,
            developHost,
            layersHost,
            historyHost,
            colorHost,
            propertiesHost,
            adjustmentsHost,
            developGroup,
            layersGroup,
            historyGroup,
            colorGroup,
            propertiesGroup,
            adjustmentsGroup
        )
        {
            LayersTabs = layersTabs,
            HistogramHost = histogramHost,
            HistogramGroup = histogramGroup,
            SlicesHost = slicesHost,
            SlicesGroup = slicesGroup,
        };
        UpdatePaneVisibility(region);
        return region;
    }

    /// <summary>
    /// Shows the pane only while a group in its column is visible, so a column with nothing to show takes no
    /// layout space. Called after anything changes a group's visibility. It is also the moment the column's set of
    /// shown groups may have changed, so it raises <see cref="PanelRegion.ColumnChanged"/>.
    /// </summary>
    public static void UpdatePaneVisibility(PanelRegion region)
    {
        ArgumentNullException.ThrowIfNull(region);
        region.Pane.Visible = !region.PaneSuppressed && region.Groups.Children.Any(c => c.Visible);
        region.NotifyColumnChanged();
    }
}

/// <summary>One tab of a <see cref="PanelTabGroup"/>: the panel id it stands for, its caption and the host it shows.</summary>
public sealed record PanelTab(string Id, string Title, Panel Host);

/// <summary>
/// Panels that share one accordion group behind tabs in its header (spec §5.3). The tabs are seated in the
/// header's actions slot and show only while the group is open; a collapsed group shows the shown tab's title
/// instead, which leaves the header room for its summary.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The strip is a child of the group's header, which disposes it with the group's control tree."
)]
public sealed class PanelTabGroup
{
    private readonly ImmutableArray<PanelTab> _tabs;
    private readonly PanelTabStrip _strip;
    private string _active;
    private string? _restrictedTo;

    public PanelTabGroup(Collapsible group, ImmutableArray<PanelTab> tabs)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (tabs.IsDefaultOrEmpty)
            throw new ArgumentException("A tab group needs at least one tab.", nameof(tabs));
        Group = group;
        _tabs = tabs;
        _active = tabs[0].Id;
        _strip = new PanelTabStrip([.. tabs.Select(t => t.Title)]);
        _strip.TabPressed += index => Select(_tabs[index].Id);
        group.HeaderActions = _strip;
        group.OpenChanged += _ => Refresh();
        Refresh();
    }

    public Collapsible Group { get; }

    public ImmutableArray<PanelTab> Tabs => _tabs;

    /// <summary>The tab the person chose, which is what persists.</summary>
    public string ActiveTab => _active;

    /// <summary>The tab on screen: the restricted one while <see cref="Restrict"/> holds, else <see cref="ActiveTab"/>.</summary>
    public string ShownTab => _restrictedTo ?? _active;

    /// <summary>Whether <see cref="Restrict"/> is holding the group to one tab.</summary>
    public bool IsRestricted => _restrictedTo is not null;

    public bool ShowsTabs => _strip.Visible;

    /// <summary>Raised with the new tab id when <see cref="ActiveTab"/> changes.</summary>
    public event Action<string>? ActiveTabChanged;

    /// <summary>Raised after <see cref="Restrict"/> changes which tab the group is held to, once it shows it.</summary>
    public event Action? RestrictionChanged;

    public void Select(string tabId)
    {
        RequireTab(tabId);
        if (_active == tabId)
            return;
        _active = tabId;
        Refresh();
        ActiveTabChanged?.Invoke(tabId);
    }

    /// <summary>
    /// Shows <paramref name="tabId"/> alone, with no tabs, without changing <see cref="ActiveTab"/>; null lifts
    /// it. For a view that keeps only one of the panels, such as Develop keeping History.
    /// </summary>
    public void Restrict(string? tabId)
    {
        if (tabId is not null)
            RequireTab(tabId);
        if (_restrictedTo == tabId)
            return;
        _restrictedTo = tabId;
        Refresh();
        RestrictionChanged?.Invoke();
    }

    internal PanelTabStrip StripForTest => _strip;

    private void RequireTab(string tabId)
    {
        if (!_tabs.Any(t => t.Id == tabId))
            throw new ArgumentOutOfRangeException(nameof(tabId), tabId, "This group has no such tab.");
    }

    private void Refresh()
    {
        string shown = ShownTab;
        foreach (var tab in _tabs)
            tab.Host.Visible = tab.Id == shown;
        Group.Title = _tabs.First(t => t.Id == shown).Title;
        _strip.ActiveIndex = _tabs.IndexOf(_tabs.First(t => t.Id == _active));
        _strip.Visible = _restrictedTo is null && Group.IsOpen;
        Group.TitleVisible = !_strip.Visible;
        // Title is a plain property on Collapsible, so the header is repainted here.
        Group.Invalidate();
    }
}

/// <summary>
/// The tab captions of a <see cref="PanelTabGroup"/>, painted in small capitals with the active one underlined in
/// the accent. It measures to its captions only, so the header keeps the rest of its row: a press there collapses
/// the group, as anywhere else on a header (containers.md: the whole row is the toggle).
/// </summary>
internal sealed class PanelTabStrip : Control
{
    private const float UnderlineThickness = 2f;
    private const int CaptionWeight = 600;

    private readonly ImmutableArray<string> _titles;
    private int _activeIndex;
    private int _hoveredIndex = -1;

    public PanelTabStrip(ImmutableArray<string> titles)
    {
        _titles = titles;
        Cursor = CursorType.Hand;
    }

    public event Action<int>? TabPressed;

    public int ActiveIndex
    {
        get => _activeIndex;
        set
        {
            if (_activeIndex == value)
                return;
            _activeIndex = value;
            Invalidate();
        }
    }

    public override Size MeasureOverride(Size available) =>
        new(
            available.Width == int.MaxValue ? TabsWidth : Math.Min(TabsWidth, Math.Max(0, available.Width)),
            available.Height == int.MaxValue ? Tokens.Cell : Math.Max(0, available.Height)
        );

    /// <summary>The captions and the gaps between them, without the gap <see cref="TabAt"/> gives the last tab.</summary>
    internal int TabsWidth
    {
        get
        {
            float width = 0f;
            for (int i = 0; i < _titles.Length; i++)
                width += CaptionWidth(i) + (i > 0 ? Tokens.SpacingMd : 0f);
            return (int)MathF.Ceiling(width);
        }
    }

    /// <summary>Selects the tab at <paramref name="index"/> as a click on it would; out of range does nothing.</summary>
    internal void Press(int index)
    {
        if (index >= 0 && index < _titles.Length)
            TabPressed?.Invoke(index);
    }

    /// <summary>The tab under a strip-local x, or -1. Each tab owns its caption and the gap after it.</summary>
    internal int TabAt(float x)
    {
        // From the strip's left edge, where the paint starts at contentArea.X: the two agree only while the strip has
        // no border or Padding, which it has neither of.
        float left = 0f;
        for (int i = 0; i < _titles.Length; i++)
        {
            float width = CaptionWidth(i) + Tokens.SpacingMd;
            if (x >= left && x < left + width)
                return i;
            left += width;
        }
        return -1;
    }

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float x = contentArea.X;
        for (int i = 0; i < _titles.Length; i++)
        {
            float width = CaptionWidth(i);
            bool active = i == _activeIndex;
            var ink = active || i == _hoveredIndex ? Tokens.Foreground : Tokens.ForegroundMuted;
            ctx.DrawText(
                Caption(i),
                Tokens.FontFamily,
                Tokens.FontSizeSm,
                1,
                ink,
                x,
                contentArea.Y,
                width,
                contentArea.Height,
                hAlign: 0,
                vAlign: 1
            );
            if (active)
                ctx.FillRectangle(
                    x,
                    contentArea.Y + contentArea.Height - UnderlineThickness,
                    width,
                    UnderlineThickness,
                    Tokens.Primary.Base
                );
            x += width + Tokens.SpacingMd;
        }
    }

    protected override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int hovered = TabAt(x);
        if (hovered == _hoveredIndex)
            return;
        _hoveredIndex = hovered;
        Invalidate();
    }

    protected override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_hoveredIndex < 0)
            return;
        _hoveredIndex = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left)
            Press(TabAt(x));
    }

    private string Caption(int index) => _titles[index].ToUpperInvariant();

    private float CaptionWidth(int index) =>
        MathF.Ceiling(ThemeRenderer.MeasureText(Caption(index), Tokens.FontSizeSm, CaptionWeight).Width);
}
