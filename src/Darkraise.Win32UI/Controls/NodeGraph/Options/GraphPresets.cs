namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Starting points, not modes. Each returns a fresh, fully mutable <see cref="GraphOptions"/> —
/// assign one and then override whatever you like. Phases 2-4 of spec 5 extend these factories as
/// the connect-mode and node-sizing options land; today they set only what exists.
/// </summary>
public sealed partial class GraphOptions
{
    /// <summary>Fixed ports, bezier links, snapped grid, handles always visible.</summary>
    public static GraphOptions N8n()
    {
        var options = new GraphOptions();
        options.Edges.Routing = GraphEdgeRouting.Bezier;
        options.Nodes.HandleVisibility = GraphHandleVisibility.Always;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(16, 16);
        return options;
    }

    /// <summary>Right-angle links on a snapped grid, connect affordances on hover.</summary>
    public static GraphOptions DrawIo()
    {
        var options = new GraphOptions();
        options.Edges.Routing = GraphEdgeRouting.Step;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(10, 10);
        options.Interaction.AlignmentGuides = true;
        return options;
    }

    /// <summary>As draw.io, on a coarser grid; the diagram kinds differ more in later phases.</summary>
    public static GraphOptions Uml()
    {
        var options = new GraphOptions();
        options.Edges.Routing = GraphEdgeRouting.Step;
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = true;
        options.Viewport.SnapGrid = new Size(15, 15);
        return options;
    }

    /// <summary>
    /// The script canvas. Deliberately conservative: the grid stays off, and edge attachment is
    /// left to the app's own per-node logic, because forcing it graph-wide would change anchoring,
    /// routing, and the corpus baselines that must not move.
    /// </summary>
    public static GraphOptions RScript()
    {
        var options = new GraphOptions();
        options.Nodes.HandleVisibility = GraphHandleVisibility.OnHover;
        options.Viewport.SnapToGrid = false;
        return options;
    }
}
