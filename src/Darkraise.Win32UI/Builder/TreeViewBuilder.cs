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

    public TreeViewBuilder OnSelectionChanged(Action<TreeNode> handler)
    {
        Control.SelectionChanged += handler;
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
}
