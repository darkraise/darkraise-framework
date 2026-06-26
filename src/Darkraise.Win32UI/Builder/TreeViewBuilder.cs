namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

public class TreeViewBuilder : ViewBuilder<TreeView, TreeViewBuilder>
{
    public TreeViewBuilder()
        : base(new TreeView()) { }

    public TreeViewBuilder Nodes(params TreeNode[] nodes)
    {
        Control.Nodes.AddRange(nodes);
        return this;
    }

    public TreeViewBuilder IndentSize(int size)
    {
        Control.IndentSize = size;
        return this;
    }

    public TreeViewBuilder NodeHeight(int h)
    {
        Control.NodeHeight = h;
        return this;
    }

    public TreeViewBuilder ItemTemplate(Action<IDrawingContext, TreeViewItemContext> template)
    {
        Control.ItemTemplate = template;
        return this;
    }

    public TreeViewBuilder SelectionMode(TreeSelectionMode mode)
    {
        Control.SelectionMode = mode;
        return this;
    }

    public TreeViewBuilder ShowIndentGuides(bool show = true)
    {
        Control.ShowIndentGuides = show;
        return this;
    }

    public TreeViewBuilder ShowBorder(bool show = true)
    {
        Control.ShowBorder = show;
        return this;
    }

    public TreeViewBuilder ShowCheckBoxes(bool show = true)
    {
        Control.ShowCheckBoxes = show;
        return this;
    }

    public TreeViewBuilder OnNodeChecked(Action<TreeNode> handler)
    {
        Control.NodeCheckStateChanged += handler;
        return this;
    }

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

    public TreeViewBuilder OnSelectionChanged(Action<TreeNode> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }

    public TreeViewBuilder OnSelectionChangedMulti(Action<IReadOnlyList<TreeNode>> handler)
    {
        Control.SelectionChangedMulti += handler;
        return this;
    }

    public TreeViewBuilder OnNodeActivated(Action<TreeNode> handler)
    {
        Control.NodeActivated += handler;
        return this;
    }

    public TreeViewBuilder OnNodeRightClicked(Action<TreeNode?> handler)
    {
        Control.NodeRightClicked += handler;
        return this;
    }

    public TreeViewBuilder OnNodeExpanding(Action<TreeNode> handler)
    {
        Control.NodeExpanding += handler;
        return this;
    }

    public TreeViewBuilder OnNodeExpanded(Action<TreeNode> handler)
    {
        Control.NodeExpanded += handler;
        return this;
    }

    public TreeViewBuilder OnNodeCollapsed(Action<TreeNode> handler)
    {
        Control.NodeCollapsed += handler;
        return this;
    }

    public TreeViewBuilder OnNodeRenamed(Action<TreeNode, string> handler)
    {
        Control.NodeRenamed += handler;
        return this;
    }

    public TreeViewBuilder OnNodeDropped(Action<TreeDragEventArgs> handler)
    {
        Control.NodeDropped += handler;
        return this;
    }
}
