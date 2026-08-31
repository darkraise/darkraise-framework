namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>
    /// Set once any node has ever carried a non-zero ZIndex. Together with <see cref="_hasAttachments"/>
    /// it gates the re-sort on add: a graph that uses neither keeps today's append-order hosts and pays
    /// nothing, which matters on a 1,000-node load where a sort per add would be quadratic.
    /// </summary>
    private bool _hasZOrder;

    internal int ResortCountForTests { get; private set; }

    internal IReadOnlyList<GraphNode> PaintOrderForTests => Children.OfType<GraphNodeHost>().Select(host => host.Node).ToArray();

    internal IReadOnlyList<GraphNode> TopmostFirstForTests() => TopmostFirst().ToArray();

    /// <summary>
    /// Nodes topmost-first, which is the order a hit-test has to walk to agree with what the user
    /// sees. Hosts are already physically reordered by (ZIndex, depth, model order), so walking the
    /// children backwards is the whole answer — reading the model list instead would ignore stacking
    /// entirely, which is invisible while only handles are targets and obvious once whole bodies are.
    /// </summary>
    internal IEnumerable<GraphNode> TopmostFirst()
    {
        for (int i = Children.Count - 1; i >= 0; i--)
            if (Children[i] is GraphNodeHost host)
                yield return host.Node;
    }

    internal void OnNodeZIndexChanged(GraphNode node)
    {
        if (node.ZIndex != 0)
            _hasZOrder = true;
        ResortHosts();
    }

    /// <summary>Whether a newly hosted node can land out of order if simply appended.</summary>
    private bool NeedsSortOnAdd => _hasZOrder || _hasAttachments;

    /// <summary>Number of resolvable ancestors. Cycle-safe like <see cref="HasAncestorIn"/>.</summary>
    private int DepthOf(GraphNode node)
    {
        int depth = 0;
        HashSet<string> visited = [];
        for (var current = ParentOf(node); current is not null && visited.Add(current.Id); current = ParentOf(current))
            depth++;
        return depth;
    }

    /// <summary>
    /// Effective order: ZIndex, then parent before child (depth), then model list order. Hosts are
    /// physically reordered because both the renderer and the hit-test read <see cref="ContainerControl.Children"/>;
    /// the overlay and any other non-host child keep their place after every host.
    /// </summary>
    private void ResortHosts()
    {
        if (_hosts.Count == 0)
            return;

        ResortCountForTests++;
        var ordered = new List<GraphNodeHost>(_hosts.Count);
        foreach (var node in Nodes)
            if (_hosts.TryGetValue(node.Id, out var host))
                ordered.Add(host);

        // OrderBy is stable, so model order survives as the third key for (ZIndex, depth) ties.
        var children = ordered.OrderBy(h => h.Node.ZIndex).ThenBy(h => DepthOf(h.Node)).Cast<Control>().ToList();
        foreach (var child in Children)
            if (child is not GraphNodeHost)
                children.Add(child);

        ReorderChildren(children);
        Invalidate();
    }

    /// <summary>Raised once by each z-order command that changed something. Property writes do not raise it.</summary>
    public event EventHandler<GraphZOrderEventArgs>? ZOrderChanged;

    /// <summary>Selected nodes in their current effective (paint) order.</summary>
    private GraphNode[] SelectionInPaintOrder() =>
        Children.OfType<GraphNodeHost>().Select(h => h.Node).Where(n => n.Selected).ToArray();

    private void ApplyZIndices(GraphNode[] nodes, int[] to)
    {
        var from = nodes.Select(n => n.ZIndex).ToArray();
        if (from.AsSpan().SequenceEqual(to))
            return;

        for (int i = 0; i < nodes.Length; i++)
            nodes[i].ZIndex = to[i];
        ZOrderChanged?.Invoke(this, new GraphZOrderEventArgs(nodes, from, to));
    }

    /// <summary>Move the selection above every other node, keeping its own relative order.</summary>
    public void BringToFront()
    {
        var nodes = SelectionInPaintOrder();
        if (nodes.Length == 0)
            return;
        int top = Nodes.Where(n => !n.Selected).Select(n => n.ZIndex).DefaultIfEmpty(0).Max();
        ApplyZIndices(nodes, nodes.Select((_, i) => top + 1 + i).ToArray());
    }

    /// <summary>Move the selection below every other node, keeping its own relative order.</summary>
    public void SendToBack()
    {
        var nodes = SelectionInPaintOrder();
        if (nodes.Length == 0)
            return;
        int bottom = Nodes.Where(n => !n.Selected).Select(n => n.ZIndex).DefaultIfEmpty(0).Min();
        ApplyZIndices(nodes, nodes.Select((_, i) => bottom - nodes.Length + i).ToArray());
    }

    /// <summary>Raise every selected node's ZIndex by one.</summary>
    public void BringForward()
    {
        var nodes = SelectionInPaintOrder();
        if (nodes.Length > 0)
            ApplyZIndices(nodes, nodes.Select(n => n.ZIndex + 1).ToArray());
    }

    /// <summary>Lower every selected node's ZIndex by one.</summary>
    public void SendBackward()
    {
        var nodes = SelectionInPaintOrder();
        if (nodes.Length > 0)
            ApplyZIndices(nodes, nodes.Select(n => n.ZIndex - 1).ToArray());
    }

    private IReadOnlyList<MenuItem>? _zOrderItems;

    /// <summary>
    /// Ready-made items for the four commands, in the order front, forward, backward, back. Usable as
    /// a node's <see cref="GraphNode.Toolbar"/> or inside a <see cref="ContextMenu"/>; the commands act
    /// on the selection, so the parameter the toolbar supplies is ignored.
    /// </summary>
    public IReadOnlyList<MenuItem> ZOrderItems =>
        _zOrderItems ??= [
            new MenuItem
            {
                Text = "Bring to front",
                Icon = IconKind.ChevronsUp,
                Command = new Darkraise.Mvvm.RelayCommand(BringToFront),
            },
            new MenuItem
            {
                Text = "Bring forward",
                Icon = IconKind.ChevronUp,
                Command = new Darkraise.Mvvm.RelayCommand(BringForward),
            },
            new MenuItem
            {
                Text = "Send backward",
                Icon = IconKind.ChevronDown,
                Command = new Darkraise.Mvvm.RelayCommand(SendBackward),
            },
            new MenuItem
            {
                Text = "Send to back",
                Icon = IconKind.ChevronsDown,
                Command = new Darkraise.Mvvm.RelayCommand(SendToBack),
            },
        ];
}
