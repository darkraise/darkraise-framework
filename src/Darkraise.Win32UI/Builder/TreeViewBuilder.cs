namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>Fluent builder for <see cref="TreeView"/>.</summary>
public class TreeViewBuilder : ViewBuilder<TreeView, TreeViewBuilder>
{
    public TreeViewBuilder()
        : base(new TreeView()) { }

    /// <summary>Adds the given root nodes.</summary>
    public TreeViewBuilder Nodes(params TreeNode[] nodes)
    {
        Control.Nodes.AddRange(nodes);
        return this;
    }

    /// <summary>Sets the indentation per depth level in pixels.</summary>
    public TreeViewBuilder IndentSize(int size)
    {
        Control.IndentSize = size;
        return this;
    }

    /// <summary>Sets the node row height in pixels.</summary>
    public TreeViewBuilder NodeHeight(int h)
    {
        Control.NodeHeight = h;
        return this;
    }

    /// <summary>Sets a custom paint callback for each node row.</summary>
    public TreeViewBuilder ItemTemplate(Action<IDrawingContext, TreeViewItemContext> template)
    {
        Control.ItemTemplate = template;
        return this;
    }

    /// <summary>Sets the selection mode (single or multiple).</summary>
    public TreeViewBuilder SelectionMode(TreeSelectionMode mode)
    {
        Control.SelectionMode = mode;
        return this;
    }

    /// <summary>Toggles the vertical indent guide lines.</summary>
    public TreeViewBuilder ShowIndentGuides(bool show = true)
    {
        Control.ShowIndentGuides = show;
        return this;
    }

    /// <summary>Toggles the border around the tree.</summary>
    public TreeViewBuilder ShowBorder(bool show = true)
    {
        Control.ShowBorder = show;
        return this;
    }

    /// <summary>Shows a tri-state checkbox on each node.</summary>
    public TreeViewBuilder ShowCheckBoxes(bool show = true)
    {
        Control.ShowCheckBoxes = show;
        return this;
    }

    /// <summary>Invokes the handler when a node's check state changes.</summary>
    public TreeViewBuilder OnNodeChecked(Action<TreeNode> handler)
    {
        Control.NodeCheckStateChanged += handler;
        return this;
    }

    /// <summary>Allows moving nodes by dragging.</summary>
    public TreeViewBuilder AllowDragDrop(bool allow = true)
    {
        Control.AllowDragDrop = allow;
        return this;
    }

    /// <summary>Build the tree from domain objects (see <see cref="TreeView.Bind"/>).</summary>
    public TreeViewBuilder Bind<T>(
        IEnumerable<T> roots,
        Func<T, IEnumerable<T>?> children,
        Action<TreeNode, T> configure,
        bool lazy = false
    )
        where T : class
    {
        Control.Bind(roots, children, configure, lazy);
        return this;
    }

    /// <summary>Invokes the handler with the newly selected node.</summary>
    public TreeViewBuilder OnSelectionChanged(Action<TreeNode> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }

    /// <summary>Invokes the handler with all selected nodes when a multi-selection changes.</summary>
    public TreeViewBuilder OnSelectionChangedMulti(Action<IReadOnlyList<TreeNode>> handler)
    {
        Control.SelectionChangedMulti += handler;
        return this;
    }

    /// <summary>Invokes the handler when a leaf node is activated (double-click or Enter).</summary>
    public TreeViewBuilder OnNodeActivated(Action<TreeNode> handler)
    {
        Control.NodeActivated += handler;
        return this;
    }

    /// <summary>Invokes the handler on right-click (null when clicking empty space).</summary>
    public TreeViewBuilder OnNodeRightClicked(Action<TreeNode?> handler)
    {
        Control.NodeRightClicked += handler;
        return this;
    }

    /// <summary>Invokes the handler before a node expands (hook for lazy child loading).</summary>
    public TreeViewBuilder OnNodeExpanding(Action<TreeNode> handler)
    {
        Control.NodeExpanding += handler;
        return this;
    }

    /// <summary>Invokes the handler after a node has expanded.</summary>
    public TreeViewBuilder OnNodeExpanded(Action<TreeNode> handler)
    {
        Control.NodeExpanded += handler;
        return this;
    }

    /// <summary>Invokes the handler after a node has collapsed.</summary>
    public TreeViewBuilder OnNodeCollapsed(Action<TreeNode> handler)
    {
        Control.NodeCollapsed += handler;
        return this;
    }

    /// <summary>Invokes the handler with (node, new text) after an F2 inline rename.</summary>
    public TreeViewBuilder OnNodeRenamed(Action<TreeNode, string> handler)
    {
        Control.NodeRenamed += handler;
        return this;
    }

    /// <summary>Invokes the handler when a dragged node is dropped.</summary>
    public TreeViewBuilder OnNodeDropped(Action<TreeDragEventArgs> handler)
    {
        Control.NodeDropped += handler;
        return this;
    }
}
