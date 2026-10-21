using System.Collections.ObjectModel;

namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private readonly List<GraphNode> _selectedNodes = [];

    private readonly List<GraphEdge> _selectedEdges = [];

    // Live read-only views: the lists themselves would let a caller cast them back and change the selection behind
    // the graph's back.
    private ReadOnlyCollection<GraphNode>? _selectedNodesView;
    private ReadOnlyCollection<GraphEdge>? _selectedEdgesView;

    public IReadOnlyList<GraphNode> SelectedNodes => _selectedNodesView ??= _selectedNodes.AsReadOnly();

    public IReadOnlyList<GraphEdge> SelectedEdges => _selectedEdgesView ??= _selectedEdges.AsReadOnly();

    public event EventHandler<EventArgs>? SelectionChanged;

    /// <summary>
    /// Whether the graph actually holds this object, by the same reference-equality-by-id test the
    /// prunes use. Selecting something the graph does not hold puts an object into SelectedNodes
    /// that is painted nowhere, reachable by no ClearSelection the user can perform, and deleted by
    /// nothing — it lingers until some unrelated mutation happens to run a prune.
    /// </summary>
    private bool IsInGraph(GraphNode node) => ReferenceEquals(Nodes[node.Id], node);

    private bool IsInGraph(GraphEdge edge) => ReferenceEquals(Edges[edge.Id], edge);

    public void SelectNode(GraphNode node, bool additive = false)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!IsInGraph(node))
            return;

        if (!node.Selectable)
        {
            if (!additive)
                ClearSelection();
            return;
        }

        bool changed;
        if (additive)
        {
            changed = true;

            // Additive selection still ends the annotation's turn: the exclusivity invariant is
            // about what "the selection" means, not about how the user got there. This branch never
            // reaches DeselectAllCore, so folding it in there alone would leave a Ctrl-click with
            // both an annotation and a node selected.
            DeselectAnnotationCore();
            if (_selectedNodes.Remove(node))
                node.Selected = false;
            else
            {
                _selectedNodes.Add(node);
                node.Selected = true;
            }
        }
        else
        {
            // The annotation term is evaluated BEFORE DeselectAllCore clears it. Without it, a
            // re-select of the already-sole node would drop the annotation and report no change.
            changed =
                _selectedNodes.Count != 1
                || _selectedNodes[0] != node
                || _selectedEdges.Count > 0
                || _selectedAnnotation is not null;
            DeselectAllCore();
            _selectedNodes.Add(node);
            node.Selected = true;
        }

        if (changed)
            RaiseSelectionChanged();
    }

    public void SelectEdge(GraphEdge edge, bool additive = false)
    {
        ArgumentNullException.ThrowIfNull(edge);
        if (!IsInGraph(edge))
            return;

        bool changed;
        if (additive)
        {
            changed = true;
            DeselectAnnotationCore();
            if (_selectedEdges.Remove(edge))
                edge.Selected = false;
            else
            {
                _selectedEdges.Add(edge);
                edge.Selected = true;
            }
        }
        else
        {
            changed =
                _selectedEdges.Count != 1
                || _selectedEdges[0] != edge
                || _selectedNodes.Count > 0
                || _selectedAnnotation is not null;
            DeselectAllCore();
            _selectedEdges.Add(edge);
            edge.Selected = true;
        }

        if (changed)
            RaiseSelectionChanged();
    }

    public void ClearSelection()
    {
        if (_selectedNodes.Count == 0 && _selectedEdges.Count == 0 && _selectedAnnotation is null)
            return;

        DeselectAllCore();
        RaiseSelectionChanged();
    }

    public void SelectAll()
    {
        // Compare actual membership, not counts: GraphNode.Selectable is a plain mutable property
        // with no notification back into NodeGraph, so a node can be selected, then have Selectable
        // flipped false from outside, without ever going through PruneSelection. That leaves a
        // selection whose size can coincidentally match the new "everything selectable" count while
        // covering a completely different set of nodes — count parity alone cannot tell the two
        // apart, so membership has to be snapshotted before the rebuild and compared afterwards.
        var previousNodes = new HashSet<GraphNode>(_selectedNodes);
        var previousEdges = new HashSet<GraphEdge>(_selectedEdges);
        bool hadAnnotation = _selectedAnnotation is not null;

        DeselectAllCore();
        foreach (var node in Nodes)
            if (node.Selectable)
            {
                node.Selected = true;
                _selectedNodes.Add(node);
            }

        foreach (var edge in Edges)
        {
            edge.Selected = true;
            _selectedEdges.Add(edge);
        }

        // hadAnnotation is part of the comparison because DeselectAllCore dropped it and neither
        // membership set can see that: SelectAll on an empty graph would otherwise deselect the
        // annotation in total silence.
        bool changed = hadAnnotation || !previousNodes.SetEquals(_selectedNodes) || !previousEdges.SetEquals(_selectedEdges);
        if (changed)
            RaiseSelectionChanged();
    }

    private void DeselectAllCore()
    {
        DeselectAnnotationCore();
        foreach (var node in _selectedNodes)
            node.Selected = false;
        foreach (var edge in _selectedEdges)
            edge.Selected = false;
        _selectedNodes.Clear();
        _selectedEdges.Clear();
    }

    private int _selectionBatchDepth;

    private bool _selectionChangePending;

    /// <summary>
    /// Hold every <see cref="SelectionChanged"/> raised until the matching <see cref="EndSelectionBatch"/>,
    /// then raise at most one. Removing a node cascades through its edges, and each of those removals
    /// prunes the selection on its own — without this, deleting one node with five selected incident
    /// edges would raise the event six times and re-style every host each time. A host that selects many
    /// nodes or edges in one go wraps the calls the same way; batches nest, and every
    /// <see cref="BeginSelectionBatch"/> needs its <see cref="EndSelectionBatch"/> (use try/finally).
    /// </summary>
    public void BeginSelectionBatch() => _selectionBatchDepth++;

    /// <summary>Ends the innermost <see cref="BeginSelectionBatch"/>; the outermost one raises
    /// <see cref="SelectionChanged"/> once if the selection changed meanwhile.</summary>
    public void EndSelectionBatch()
    {
        if (_selectionBatchDepth == 0)
            return;
        if (--_selectionBatchDepth > 0 || !_selectionChangePending)
            return;

        _selectionChangePending = false;
        RaiseSelectionChanged();
    }

    private void RaiseSelectionChanged()
    {
        if (_selectionBatchDepth > 0)
        {
            _selectionChangePending = true;
            return;
        }

        SyncNodeHostStyles();
        SyncNodeToolbars();
        SyncEdgeToolbars();
        Invalidate();
        _minimap?.InvalidateSelection();
        _zoomControls?.SyncState();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncNodeHostStyles()
    {
        foreach (var host in _hosts.Values)
            host.InvalidateBoxStyleForSelection();
    }

    /// <summary>
    /// Drop anything no longer in the graph from the selection. Removal happens through several
    /// paths — direct, cascade, replace — and a stale entry would keep a detached object alive
    /// and let Delete act on something already gone.
    /// </summary>
    private void PruneSelection()
    {
        // Deletion keeps the removed object alive for a future undo stack, so it can come back
        // through Nodes.Add/Edges.Add as the SAME instance. Clearing the flag here — not just
        // dropping it from the list — is what keeps that re-added instance from painting as
        // selected when nothing has re-selected it.
        int removed = _selectedNodes.RemoveAll(n =>
        {
            if (Nodes[n.Id] is { } current && ReferenceEquals(current, n))
                return false;
            n.Selected = false;
            return true;
        });
        removed += _selectedEdges.RemoveAll(e =>
        {
            if (Edges[e.Id] is { } current && ReferenceEquals(current, e))
                return false;
            e.Selected = false;
            return true;
        });
        if (_selectedAnnotation is { } staleAnnotation && !ReferenceEquals(Annotations[staleAnnotation.Id], staleAnnotation))
        {
            staleAnnotation.Selected = false;
            _selectedAnnotation = null;
            removed++;
        }

        if (removed > 0)
            RaiseSelectionChanged();
    }

    private bool _marqueeActive;

    /// <summary>The press that will become a marquee once the pointer leaves the click tolerance.
    /// A plain click on blank canvas is not a zero-area selection; it clears (or, modified, does nothing).</summary>
    private bool _marqueePending;

    private bool _marqueeAdditive;

    private bool _marqueeToggle;

    private int _marqueeStartX;

    private int _marqueeStartY;

    private int _marqueeCurrentX;

    private int _marqueeCurrentY;

    internal bool IsMarqueeActiveForTests => _marqueeActive;

    internal (float X, float Y, float W, float H) MarqueeRectForTests => MarqueeScreenRect();

    /// <summary>
    /// Arms the gesture button the way a real press does, and skips the click tolerance so the
    /// existing seam-driven tests sweep a rectangle from the first move.
    /// </summary>
    internal void BeginMarqueeForTests(int x, int y, bool additive = false, bool toggle = false)
    {
        _gestureButton = MouseButton.Left;
        BeginMarquee(x, y, additive, toggle);
        _marqueePending = false;
        _marqueeActive = true;
    }

    private void BeginMarquee(int x, int y, bool additive, bool toggle)
    {
        _marqueeActive = false;
        _marqueePending = true;
        _marqueeAdditive = additive;
        _marqueeToggle = toggle;
        _marqueeStartX = _marqueeCurrentX = x;
        _marqueeStartY = _marqueeCurrentY = y;
        _mode = InteractionMode.Marquee;
        CaptureMouse();
        ApplyCursor(Options.Cursors.Marquee, null);
    }

    private void UpdateMarquee(int x, int y)
    {
        if (_marqueePending)
        {
            if (!ExceedsDragThreshold(x, y))
                return;
            _marqueePending = false;
            _marqueeActive = true;
        }

        _marqueeCurrentX = x;
        _marqueeCurrentY = y;
        Invalidate();
    }

    /// <summary>Abort the marquee without committing a selection — the prior selection is untouched.</summary>
    private void CancelMarquee()
    {
        _marqueeActive = false;
        _marqueePending = false;
        _mode = InteractionMode.None;
        RestoreCursor();
        ReleaseMouseCapture();
        Invalidate();
    }

    private (float X, float Y, float W, float H) MarqueeScreenRect()
    {
        float x = Math.Min(_marqueeStartX, _marqueeCurrentX);
        float y = Math.Min(_marqueeStartY, _marqueeCurrentY);
        return (x, y, Math.Abs(_marqueeCurrentX - _marqueeStartX), Math.Abs(_marqueeCurrentY - _marqueeStartY));
    }

    /// <summary>
    /// Commit the marquee. A press that never became a rectangle is a click on blank canvas: plain,
    /// it clears the selection; with Shift or Ctrl it leaves the selection alone. A real rectangle
    /// selects nodes by INTERSECTION (a node partly inside counts, matching Figma/Blender rather
    /// than xyflow's full containment); Shift adds them, Ctrl toggles each, plain replaces. Edge
    /// membership is decided once at the end: an edge is selected when both its endpoints are.
    /// </summary>
    private void CommitMarquee()
    {
        bool wasClick = _marqueePending;
        _marqueeActive = false;
        _marqueePending = false;

        if (wasClick)
        {
            if (!_marqueeAdditive && !_marqueeToggle)
                ClearSelection();
            else
                Invalidate();
            return;
        }

        var (rx, ry, rw, rh) = MarqueeScreenRect();
        var topLeft = ScreenToGraph(rx, ry);
        var bottomRight = ScreenToGraph(rx + rw, ry + rh);

        // Compare actual membership, not counts — see the same reasoning in SelectAll: a coincidental
        // count match across a full replace would otherwise mask a real change in which items ended up
        // selected.
        var previousNodes = new HashSet<GraphNode>(_selectedNodes);
        var previousEdges = new HashSet<GraphEdge>(_selectedEdges);
        bool hadAnnotation = _selectedAnnotation is not null;

        List<GraphNode> hit = [];
        foreach (var node in Nodes)
        {
            if (!node.Selectable || !node.Visible)
                continue;

            var bounds = VisualBounds(node);
            bool intersects =
                bounds.X < bottomRight.X && bounds.Right > topLeft.X && bounds.Y < bottomRight.Y && bounds.Bottom > topLeft.Y;
            if (intersects)
                hit.Add(node);
        }

        if (_marqueeAdditive || _marqueeToggle)
        {
            // Backdrop never mixes with content: any modified marquee still drops the annotation.
            // Edges are rebuilt below from the nodes that end up selected.
            DeselectAnnotationCore();
            foreach (var edge in _selectedEdges)
                edge.Selected = false;
            _selectedEdges.Clear();

            foreach (var node in hit)
            {
                if (_marqueeToggle && _selectedNodes.Remove(node))
                    node.Selected = false;
                else if (!_selectedNodes.Contains(node))
                {
                    _selectedNodes.Add(node);
                    node.Selected = true;
                }
            }
        }
        else
        {
            DeselectAllCore();
            foreach (var node in hit)
            {
                node.Selected = true;
                _selectedNodes.Add(node);
            }
        }

        foreach (var edge in Edges)
        {
            var source = Nodes[edge.SourceId];
            var target = Nodes[edge.TargetId];
            if (source is not null && target is not null && source.Selected && target.Selected)
            {
                edge.Selected = true;
                _selectedEdges.Add(edge);
            }
        }

        bool changed = hadAnnotation || !previousNodes.SetEquals(_selectedNodes) || !previousEdges.SetEquals(_selectedEdges);
        if (changed)
            RaiseSelectionChanged();
        else
            Invalidate();
    }
}
