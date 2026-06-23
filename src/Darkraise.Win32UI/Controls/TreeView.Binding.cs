namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;

public partial class TreeView
{
    // The active lazy binding's NodeExpanding handler (so ClearBinding can detach it).
    private Action<TreeNode>? _lazyMaterializer;

    // Lazy nodes whose children have already been built (materialize once).
    private readonly HashSet<TreeNode> _materialized = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Build the tree from domain objects. Each node's <see cref="TreeNode.Tag"/> is the source item;
    /// <paramref name="configure"/> sets its display (Text, Icon, decorations, …). With
    /// <paramref name="lazy"/>, only the roots are built and a node's children materialize on first
    /// expand (its expander shows when <paramref name="children"/> returns anything). Clears any
    /// existing nodes/binding first — <see cref="Bind"/> and direct <see cref="Nodes"/> use are exclusive.
    /// </summary>
    public void Bind<T>(IEnumerable<T> roots, Func<T, IEnumerable<T>?> children, Action<TreeNode, T> configure, bool lazy = false)
        where T : class
    {
        ClearBinding();

        if (lazy)
        {
            _lazyMaterializer = node =>
            {
                if (node.Children.Count > 0 || !_materialized.Add(node))
                    return;
                if (node.Tag is not T item)
                    return;
                var kids = children(item);
                if (kids is null)
                    return;
                foreach (var child in kids)
                    node.Children.Add(BuildBoundNode(child, children, configure, lazy: true));
            };
            NodeExpanding += _lazyMaterializer;
        }

        foreach (var item in roots)
            Nodes.Add(BuildBoundNode(item, children, configure, lazy));

        RefreshNodes();
    }

    private static TreeNode BuildBoundNode<T>(T item, Func<T, IEnumerable<T>?> children, Action<TreeNode, T> configure, bool lazy)
        where T : class
    {
        var node = new TreeNode { Tag = item };
        configure(node, item);

        var kids = children(item);
        if (lazy)
        {
            if (kids is not null && HasAny(kids))
                node.HasExpander = true;
        }
        else if (kids is not null)
        {
            foreach (var child in kids)
                node.Children.Add(BuildBoundNode(child, children, configure, lazy: false));
        }
        return node;
    }

    private static bool HasAny<T>(IEnumerable<T> sequence)
    {
        foreach (var _ in sequence)
            return true;
        return false;
    }

    /// <summary>Detach the current binding and clear all nodes.</summary>
    public void ClearBinding()
    {
        if (_lazyMaterializer is not null)
        {
            NodeExpanding -= _lazyMaterializer;
            _lazyMaterializer = null;
        }
        _materialized.Clear();
        Nodes.Clear();
        SelectOnly(null);
        RefreshNodes();
    }
}
