using Darkraise.Win32UI.Controls;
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
);

public static class PanelRegionView
{
    /// <summary>Panel ids, used as the keys panel-layout persistence stores under.</summary>
    public const string DevelopPanelId = "develop";
    public const string LayersPanelId = "layers";
    public const string HistoryPanelId = "history";
    public const string ColorPanelId = "color";
    public const string PropertiesPanelId = "properties";
    public const string AdjustmentsPanelId = "adjustments";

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
        var developHost = new Panel();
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

        // AddPane returns the accordion, not the Collapsible it wrapped the host in, and the Window
        // menu's per-group toggles drive those directly, so an enabled group is read back as the child
        // AddPane just appended.
        Collapsible Group(string panelId, string title, Panel host, bool startOpen)
        {
            if (!EditorFeatureMap.IsPanelEnabled(panelId, features))
                return new Collapsible
                {
                    HeaderSize = CollapsibleHeaderSize.Large,
                    Title = title,
                    Content = host,
                    IsOpen = startOpen,
                };
            groups.AddPane(title, host, startOpen: startOpen);
            return (Collapsible)groups.Children[groups.Children.Count - 1];
        }

        // Develop first, so that in Develop view — where it is the only group above History and Colour — it sits
        // where Layers sits in the editor rather than under the panels it replaces.
        var developGroup = Group(DevelopPanelId, "Develop", developHost, startOpen: true);
        var layersGroup = Group(LayersPanelId, "Layers", layersHost, startOpen: true);
        var historyGroup = Group(HistoryPanelId, "History", historyHost, startOpen: true);
        var colorGroup = Group(ColorPanelId, "Color", colorHost, startOpen: true);
        var propertiesGroup = Group(PropertiesPanelId, "Properties", propertiesHost, startOpen: true);
        // Adjustments starts closed: it is a launcher rather than something a person watches, and
        // five open groups in a 280 px pane would leave the Layers panel showing about two rows.
        var adjustmentsGroup = Group(AdjustmentsPanelId, "Adjustments", adjustmentsHost, startOpen: false);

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
        );
        UpdatePaneVisibility(region);
        return region;
    }

    /// <summary>
    /// Shows the pane only while a group in its column is visible, so a column with nothing to show takes no
    /// layout space. Called after anything changes a group's visibility.
    /// </summary>
    public static void UpdatePaneVisibility(PanelRegion region)
    {
        ArgumentNullException.ThrowIfNull(region);
        region.Pane.Visible = region.Groups.Children.Any(c => c.Visible);
    }
}
