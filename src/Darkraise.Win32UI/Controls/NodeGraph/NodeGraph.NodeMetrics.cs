namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;

public partial class NodeGraph
{
    /// <summary>This node's box: its own answer when it has one, otherwise the graph's.</summary>
    internal NodeChrome ResolvedChrome(GraphNode node) => node.Chrome ?? Options.Nodes.Chrome;

    /// <summary>
    /// The inset between this node's box and its content, in graph units. Zero for every template
    /// the graph did not register itself: a consumer's content is laid out to fill the box it is
    /// given, so insetting it would squeeze content that was never written to be squeezed — and it
    /// would do so the moment a graph-wide default changed, which is not a change any consumer asked
    /// for. Zero for a node with no chrome as well, since there is no box to be inside of.
    /// <para/>
    /// Falls back to the <c>"default"</c> registration for a <see cref="GraphNode.Type"/> nobody
    /// registered, matching <see cref="MaterialiseContent"/>: the padding answer has to follow the
    /// template that is actually built for the node, not the type string that failed to resolve.
    /// </summary>
    internal float ResolvedPadding(GraphNode node)
    {
        if (
            (!_nodeTypes.TryGet(node.Type, out var registration) && !_nodeTypes.TryGet("default", out registration))
            || !registration.AppliesPadding
        )
            return 0f;

        if (ResolvedChrome(node) == NodeChrome.None)
            return 0f;

        return node.Padding ?? Options.Nodes.Padding ?? Tokens.ContainerPadding;
    }

    /// <summary>
    /// The floor on this node's measured footprint. A node with no chrome has none whatever the graph
    /// says: the whole point of dropping the box is that the content alone decides the size.
    /// </summary>
    internal GraphSize ResolvedMinSize(GraphNode node) =>
        ResolvedChrome(node) == NodeChrome.None ? default : node.MinSize ?? Options.Nodes.MinSize;

    /// <summary>Where this node's name is drawn.</summary>
    internal LabelPlacement ResolvedLabelPlacement(GraphNode node) => node.Style.LabelPlacement ?? Options.Nodes.LabelPlacement;

    /// <summary>Whether an outside caption is part of what layout and routing see.</summary>
    internal bool ResolvedLabelInFootprint(GraphNode node) => node.LabelInFootprint ?? Options.Nodes.LabelInFootprint;

    /// <summary>
    /// A metric that decides how big the node is, rather than only how it looks. Re-derives the
    /// footprint before restyling: the host's box style is computed from a size the measurement has
    /// to have settled first.
    /// </summary>
    internal void OnNodeMetricsChanged(GraphNode node)
    {
        RemeasureContent(node);
        OnNodeRestyled(node);
    }
}
