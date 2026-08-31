namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;

public partial class NodeGraph
{
    /// <summary>This node's box: its own answer when it has one, otherwise the graph's.</summary>
    internal NodeChrome ResolvedChrome(GraphNode node) => node.Chrome ?? Options.Nodes.Chrome;

    /// <summary>
    /// The inset between this node's box and its content, in graph units. Zero for a node with no
    /// chrome, since there is no box to be inside of. On a template the graph did not register
    /// itself, a graph-wide default and a per-node write are held to different rules — see
    /// <see cref="GraphNodeOptions.Padding"/> and <see cref="GraphNode.Padding"/> for why.
    /// <para/>
    /// Falls back to the <c>"default"</c> registration for a <see cref="GraphNode.Type"/> nobody
    /// registered, matching <see cref="MaterialiseContent"/>: the padding answer has to follow the
    /// template that is actually built for the node, not the type string that failed to resolve.
    /// </summary>
    internal float ResolvedPadding(GraphNode node)
    {
        if (ResolvedChrome(node) == NodeChrome.None)
            return 0f;

        bool appliesPadding =
            (_nodeTypes.TryGet(node.Type, out var registration) || _nodeTypes.TryGet("default", out registration))
            && registration.AppliesPadding;

        // The graph default and the per-node value are held to different rules on a template the
        // framework did not build. A default reaching every node would squeeze content that is laid
        // out to fill the box it was given, and a consumer would see its cards change the moment
        // some unrelated option was set. A value written on ONE node is that consumer saying so
        // about its own content, which is a request rather than an accident.
        return appliesPadding ? node.Padding ?? Options.Nodes.Padding ?? Tokens.ContainerPadding : node.Padding ?? 0f;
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
    /// The vertical space a node sets aside inside its own footprint for a caption drawn outside its
    /// content. Zero unless the caption is both outside and opted in: reserving space for something
    /// paint already places beyond the box would leave a gap nothing draws in.
    /// </summary>
    internal float ReservedCaptionBand(GraphNode node) =>
        ResolvedLabelInFootprint(node) && HasOutsideLabel(node) ? ShapeMath.LabelStripHeight + ShapeMath.LabelStripGap : 0f;

    /// <summary>
    /// A metric that decides how big the node is, rather than only how it looks. Re-derives the
    /// footprint before restyling: the host's box style is computed from a size the measurement has
    /// to have settled first.
    /// </summary>
    internal void OnNodeMetricsChanged(GraphNode node)
    {
        RemeasureContent(node);
        RelayoutContent(node);
        OnNodeRestyled(node);
    }

    /// <summary>
    /// Where a node's content sits inside its own box, in graph units relative to the node's
    /// top-left. The single source of truth for the inset: the host arranges its children here and
    /// the caption is positioned against the same rectangle, so the two cannot drift apart.
    /// </summary>
    internal GraphBounds ContentRect(GraphNode node)
    {
        float pad = ResolvedPadding(node);
        float band = ReservedCaptionBand(node);
        float top = pad + (ResolvedLabelPlacement(node) == LabelPlacement.Above ? band : 0f);

        return new GraphBounds(
            pad,
            top,
            MathF.Max(0f, node.EffectiveWidth - pad * 2f),
            MathF.Max(0f, node.EffectiveHeight - pad * 2f - band)
        );
    }

    /// <summary>
    /// Turn a content measurement into the node's footprint. The padding the host insets by has to
    /// come back out here, or the box would be exactly the size of its content and the inset would
    /// clip it — which is what the built-in card did while its padding lived on the label, where
    /// nothing measured it.
    /// </summary>
    private void ApplyMeasuredSize(GraphNode node, Size content)
    {
        float pad = ResolvedPadding(node);
        var min = ResolvedMinSize(node);
        node.MeasuredWidth = MathF.Max(content.Width + pad * 2f, min.Width);
        node.MeasuredHeight = MathF.Max(content.Height + pad * 2f + ReservedCaptionBand(node), min.Height);
    }

    /// <summary>
    /// Re-derive every node's footprint. A graph-wide metric change moves the arithmetic behind all
    /// of them at once, and a repaint alone would leave each drawn at a size nothing measures any
    /// more.
    /// </summary>
    private void RemeasureAllContent()
    {
        foreach (var node in Nodes)
        {
            RemeasureContent(node);
            RelayoutContent(node);

            // The host caches its box style, and chrome decides what that style paints as well as
            // how much room it reserves, so a size pass alone would leave the card the graph no
            // longer wants on screen.
            HostFor(node)?.InvalidateBoxStyleForSelection();
        }

        Invalidate();
    }

    /// <summary>
    /// Re-arrange a node's content after a metric change. Distinct from a remeasure: the host only
    /// re-lays-out when its logical size moved, and an explicitly sized node's never does — so a
    /// padding or chrome change would otherwise leave its content pinned at the old inset. Reserved
    /// for the metric-change paths: a node move runs through <see cref="RemeasureContent"/> and
    /// <c>SyncBounds</c> on every drag frame, and forcing a layout pass there too would tax every
    /// mouse move on a large graph.
    /// </summary>
    private void RelayoutContent(GraphNode node) => HostFor(node)?.PerformLayout();

    /// <summary>
    /// The rectangle the USER sees: the footprint, plus an outside caption the footprint deliberately
    /// ignores. Its consumers are exactly view fitting, the minimap, marquee selection, hover and
    /// context hit-testing, press selection, label editing, toolbar anchoring and viewport culling —
    /// everywhere the difference is visible or grabbable. Layout, routing, collision, edge anchoring, alignment guides, z-order,
    /// annotations and serialisation all keep using the footprint. Adding a consumer to this list is
    /// a design change, not a judgement call: the two-rectangle model was rejected for layout and is
    /// reintroduced only where leaving it out is something the user would notice.
    /// </summary>
    internal GraphBounds VisualBounds(GraphNode node)
    {
        var footprint = new GraphBounds(node.X, node.Y, node.EffectiveWidth, node.EffectiveHeight);

        // A reserved caption is already inside the footprint, so the union would be the footprint.
        // With nothing to caption, there is nothing for the strip's own floor (see LabelStrip's
        // MinLabelStripWidth) to claim beyond the content it was never given.
        if (!HasOutsideLabel(node) || ResolvedLabelInFootprint(node) || CaptionText(node) is not { Length: > 0 })
            return footprint;

        var caption = CaptionRect(node);
        float left = MathF.Min(footprint.X, node.X + caption.X);
        float top = MathF.Min(footprint.Y, node.Y + caption.Y);
        float right = MathF.Max(footprint.Right, node.X + caption.X + caption.Width);
        float bottom = MathF.Max(footprint.Bottom, node.Y + caption.Y + caption.Height);
        return new GraphBounds(left, top, right - left, bottom - top);
    }
}
