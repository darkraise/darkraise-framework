namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("connect-affordance geometry, not themed chrome — the share of a node's short axis a centre disc may claim")]
    private const float CenterGripExtentFraction = 0.35f;

    [ThemeExempt("connect-affordance geometry, not themed chrome — the smallest affordance worth offering, in graph units")]
    private const float MinConnectAffordance = 6f;

    [ThemeExempt("connect-affordance geometry, not themed chrome — the same floor projected to screen pixels")]
    private const float MinConnectAffordanceScreen = 4f;

    [ThemeExempt(
        "connect-affordance geometry, not themed chrome — how far inside the outline the connect band reaches, in graph units"
    )]
    internal const float PerimeterHoverBand = 8f;

    internal GraphConnectMode EffectiveConnectModeForTests(GraphNode node) => EffectiveConnectMode(node);

    internal float CenterGripRadiusForTests(GraphNode node) => CenterGripRadiusFor(node);

    /// <summary>
    /// The mode this node can actually carry. A node whose affordance would be too small to see or
    /// to aim at falls back to <see cref="GraphConnectMode.Ports"/> — without that, it could be
    /// dropped on but never connected from, and the exact centre pixel would still be a trap.
    /// </summary>
    internal GraphConnectMode EffectiveConnectMode(GraphNode node)
    {
        var mode = Options.Interaction.ConnectMode;
        if (mode == GraphConnectMode.Ports)
            return GraphConnectMode.Ports;

        float affordance = ConnectAffordanceExtent(node, mode);

        // The graph-unit floor is about the node, the screen floor about the camera: a node big
        // enough on paper is still unhittable at a hundredth of its size.
        if (affordance < MinConnectAffordance || affordance * _viewport.Zoom < MinConnectAffordanceScreen)
            return GraphConnectMode.Ports;

        return mode;
    }

    /// <summary>
    /// Two different quantities, because the affordances shrink from opposite directions: the disc
    /// is what the user aims at, while for the band it is the interior left over that has to stay
    /// big enough — a band on a tiny node is most of the node.
    /// </summary>
    private float ConnectAffordanceExtent(GraphNode node, GraphConnectMode mode) =>
        mode == GraphConnectMode.Center
            ? CenterGripRadiusFor(node)
            : (MathF.Min(node.EffectiveWidth, node.EffectiveHeight) / 2f) - PerimeterHoverBand;

    /// <summary>
    /// Whether this node's configured affordance is big enough on the node but too small on SCREEN
    /// at the current zoom.
    /// <para/>
    /// <see cref="EffectiveConnectMode"/> falls back to ports for both floors, because a press has
    /// to resolve to something either way. Painting is the one caller that must tell them apart. A
    /// node too small in graph units keeps its ports and they are worth drawing — the node is small,
    /// the camera is not. A node the CAMERA has shrunk past aiming has ports exactly as unhittable
    /// as the ring it gave up, so drawing them adds four dots per node to a view whose cards are
    /// already down to their outline.
    /// </summary>
    internal bool ConnectAffordanceLostToZoom(GraphNode node)
    {
        var mode = Options.Interaction.ConnectMode;
        if (mode == GraphConnectMode.Ports)
            return false;

        float affordance = ConnectAffordanceExtent(node, mode);
        return affordance >= MinConnectAffordance && affordance * _viewport.Zoom < MinConnectAffordanceScreen;
    }

    /// <summary>
    /// The centre disc's radius on this node: the configured value, capped against the node's short
    /// axis so the body always keeps a margin to drag by.
    /// </summary>
    internal float CenterGripRadiusFor(GraphNode node) =>
        MathF.Min(
            Options.Interaction.CenterGripRadius,
            CenterGripExtentFraction * MathF.Min(node.EffectiveWidth, node.EffectiveHeight)
        );

    /// <summary>
    /// The connect affordance under a point on one node, whichever mode that node effectively
    /// carries. One entry point so the press path, the hover path and the painter cannot drift on
    /// which affordance is live where.
    /// </summary>
    internal GraphHandle? ConnectAffordanceAt(GraphNode node, float screenX, float screenY) =>
        EffectiveConnectMode(node) switch
        {
            GraphConnectMode.Center => CenterGripAt(node, screenX, screenY),
            GraphConnectMode.PerimeterHover => PerimeterBandGripAt(node, screenX, screenY),
            _ => null,
        };
}
