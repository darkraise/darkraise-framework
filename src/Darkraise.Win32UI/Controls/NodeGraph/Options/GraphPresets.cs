namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Starting points, not modes. Each returns a fresh, fully mutable <see cref="GraphOptions"/> —
/// assign one and then override whatever you like.
/// <para/>
/// A factory writes every value its documented configuration names, including one that happens to
/// equal today's default. A preset is meant to read as a description of a tool, and a value left
/// unwritten is one a later change to the defaults moves underneath it. The exception is
/// <see cref="RScript"/>, which deliberately leaves several groups alone; see its own remarks.
/// <para/>
/// None of them sets edge attachment. That is a per-node property the app varies at runtime, and the
/// shape builders these presets' diagrams are made of already set it where it belongs.
/// </summary>
public sealed partial class GraphOptions
{
    [ThemeExempt("connect-affordance geometry in graph units - the disc a 36-unit script card can carry and still be draggable")]
    private const float ScriptCardGripRadius = 8f;

    /// <summary>
    /// n8n: fixed ports with the handles always showing, bezier links on a snapped grid, and the
    /// node's name beneath its box rather than inside it — which is what makes an icon-sized node
    /// read as a step in a workflow rather than as a card.
    /// </summary>
    public static GraphOptions N8n()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.Ports;
        options.Edges.Routing = GraphEdgeRouting.Bezier;
        options.Nodes.Chrome = NodeChrome.Box;
        options.Nodes.LabelPlacement = LabelPlacement.Below;
        options.Nodes.LabelInFootprint = false;
        options.Nodes.HandleVisibility = GraphHandleVisibility.Always;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(16, 16);
        return options;
    }

    /// <summary>
    /// draw.io: the body always moves the shape, and a connection starts from a band along the
    /// outline instead — a centre disc swallowing a third of a shape would feel wrong to anyone who
    /// uses the real tool. Right-angle links, a snapped grid and alignment guides.
    /// </summary>
    public static GraphOptions DrawIo()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.PerimeterHover;
        options.Interaction.AlignmentGuides = true;
        options.Edges.Routing = GraphEdgeRouting.Step;
        options.Nodes.Chrome = NodeChrome.Box;
        options.Nodes.LabelPlacement = LabelPlacement.Inside;
        options.Nodes.LabelInFootprint = false;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(10, 10);
        return options;
    }

    /// <summary>
    /// As draw.io, on the coarser grid a class diagram is usually drawn to. It says nothing about
    /// alignment guides — the one draw.io line it does not repeat — so the framework default applies.
    /// </summary>
    public static GraphOptions Uml()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.PerimeterHover;
        options.Edges.Routing = GraphEdgeRouting.Step;
        options.Nodes.Chrome = NodeChrome.Box;
        options.Nodes.LabelPlacement = LabelPlacement.Inside;
        options.Nodes.LabelInFootprint = false;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(15, 15);
        return options;
    }

    /// <summary>
    /// The script canvas: connections start from a card's centre, because a 36-unit square offers
    /// nowhere to aim a port press. Deliberately conservative in what it does NOT set — routing,
    /// chrome, label placement and the backdrop belong to the app, which paints its own cards and
    /// maps them to live user preferences, and a preset writing them would override the user rather
    /// than configure the graph. Edge attachment is left alone for the same reason: the canvas
    /// switches it per node at runtime, and forcing it graph-wide would change anchoring, routing
    /// and the layout baselines that depend on them.
    /// <para/>
    /// The disc is smaller than the framework default because the cards are small: at the default
    /// radius it would claim two thirds of a square card's width and leave a margin too thin to
    /// grab, and dragging a card is how a script's objects are positioned. Below roughly half zoom
    /// the disc suppresses itself and the canvas falls back to its ports, which is where a tidied
    /// script sits at fit-to-view anyway.
    /// <para/>
    /// <c>LabelInFootprint</c> records what the canvas already does by hand — its own metrics reserve
    /// the caption band inside the card's footprint — and has no effect while the cards carry
    /// explicit sizes.
    /// </summary>
    public static GraphOptions RScript()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.Center;
        options.Interaction.CenterGripRadius = ScriptCardGripRadius;
        options.Nodes.LabelInFootprint = true;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = false;
        return options;
    }
}
