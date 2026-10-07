using Darkraise.Win32UI.Controls;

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
    public const int MinExtentPx = 220;

    public const int DefaultExtentPx = 280;

    /// <param name="includeDevelop">
    /// False for a session that hides Develop (spec §3.4): the Develop group is built, so the record stays
    /// whole, but never joins the column and never shows.
    /// </param>
    public static PanelRegion Build(bool includeDevelop = true)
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
        // First, so that in Develop view — where it is the only group above History and Colour — it sits
        // where Layers sits in the editor rather than under the panels it replaces. Hidden until then:
        // the Layers view is what the window opens in, and a group with no develop session behind it has
        // nothing to show.
        if (includeDevelop)
            groups.AddPane("Develop", developHost, startOpen: true);
        groups.AddPane("Layers", layersHost, startOpen: true);
        groups.AddPane("History", historyHost, startOpen: true);
        groups.AddPane("Color", colorHost, startOpen: true);
        groups.AddPane("Properties", propertiesHost, startOpen: true);
        // Adjustments starts closed: it is a launcher rather than something a person watches, and
        // five open groups in a 280 px pane would leave the Layers panel showing about two rows.
        groups.AddPane("Adjustments", adjustmentsHost, startOpen: false);

        // AddPane returns the accordion, not the Collapsible it wrapped the host in, and the Window
        // menu's per-group toggles drive those directly: with every group in one DockPane, toggling
        // a group can only mean opening and closing its Collapsible. Read back by index rather than
        // rebuilt by hand so the AddPane calls above stay the single declaration of each group.
        int first = includeDevelop ? 1 : 0;
        var developGroup = includeDevelop
            ? (Collapsible)groups.Children[0]
            : new Collapsible
            {
                HeaderSize = CollapsibleHeaderSize.Large,
                Title = "Develop",
                Content = developHost,
                IsOpen = true,
            };
        var layersGroup = (Collapsible)groups.Children[first];
        var historyGroup = (Collapsible)groups.Children[first + 1];
        var colorGroup = (Collapsible)groups.Children[first + 2];
        var propertiesGroup = (Collapsible)groups.Children[first + 3];
        var adjustmentsGroup = (Collapsible)groups.Children[first + 4];

        // StackLayout skips invisible children when it measures and arranges, so this genuinely takes
        // the group out of the column rather than leaving an empty header behind. Visible, not IsOpen:
        // collapsing would be persisted as the person's own choice by the shell's OpenChanged handler,
        // and a view mode is not a layout preference.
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

        return new PanelRegion(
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
    }
}
