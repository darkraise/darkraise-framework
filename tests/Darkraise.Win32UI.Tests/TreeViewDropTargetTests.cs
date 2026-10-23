namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Input;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
// Core has an internal COM IDropTarget for Explorer drops; the drag session's is the public one in Input.
using IDropTarget = Darkraise.Win32UI.Input.IDropTarget;

[Collection("ThemeManager")]
public class TreeViewDropTargetTests : IDisposable
{
    public TreeViewDropTargetTests() => ThemeManager.Initialize();

    // How a consumer opts a tree in: subclass it and implement IDropTarget with NodeAt and DropHighlightNode.
    private sealed class BranchTree : TreeView, IDropTarget
    {
        public List<string> Drops { get; } = [];

        public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers)
        {
            DropHighlightNode = NodeAt(position.X, position.Y);
            return DropHighlightNode is null ? DragEffects.None : DragEffects.Move;
        }

        public void OnDragLeave() => DropHighlightNode = null;

        public void OnDrop(DragData data, Point position, DragEffects effect)
        {
            Drops.Add($"{data.Payload} -> {NodeAt(position.X, position.Y)?.Text} {effect}");
            DropHighlightNode = null;
        }
    }

    // Window 800x600: a drag source at (0,0,100,100) and the tree at (200,0,200,300) with rows N0-N3 of 24, so
    // row i covers tree y [24i, 24i+24).
    private static (DragSessionTests.Scene Scene, BranchTree Tree, List<TreeNode> Nodes) Arrange()
    {
        var scene = DragSessionTests.Arrange();
        var tree = new BranchTree { NodeHeight = 24, AllowDragDrop = true };
        var nodes = new List<TreeNode>();
        for (int i = 0; i < 4; i++)
        {
            var node = new TreeNode { Text = $"N{i}" };
            nodes.Add(node);
            tree.Nodes.Add(node);
        }
        tree.RefreshNodes();
        scene.Window.Remove(scene.Target);
        scene.Window.Add(tree);
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(200, 0, 200, 300));
        return (scene, tree, nodes);
    }

    [Fact]
    public void Node_at_finds_the_row_under_a_point()
    {
        var (_, tree, nodes) = Arrange();

        Assert.Same(nodes[1], tree.NodeAt(50, 30));
        Assert.Same(nodes[3], tree.NodeAt(199, 95));
        Assert.Null(tree.NodeAt(50, 120));
        Assert.Null(tree.NodeAt(-1, 30));
        Assert.Null(tree.NodeAt(50, 300));
    }

    [Fact]
    public void Node_at_ignores_the_scrollbar_strip()
    {
        var tree = new BranchTree { NodeHeight = 24 };
        for (int i = 0; i < 20; i++)
            tree.Nodes.Add(new TreeNode { Text = $"N{i}" });
        tree.RefreshNodes();
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 300));
        tree.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, tree.Width, tree.Height));

        Assert.Equal("N1", tree.NodeAt(50, 30)?.Text);
        Assert.Null(tree.NodeAt(tree.Width - 7, 30));
    }

    [Fact]
    public void A_drag_from_outside_highlights_and_drops_on_a_node()
    {
        var (scene, tree, nodes) = Arrange();
        DragSessionTests.StartDrag(scene);

        scene.Router.HandleMouseMove(250, 37);
        var hovered = tree.DropHighlightNode;
        scene.Router.HandleMouseMove(250, 61);
        var moved = tree.DropHighlightNode;
        scene.Router.HandleMouseUp(MouseButton.Left, 250, 61);

        Assert.Same(nodes[1], hovered);
        Assert.Same(nodes[2], moved);
        Assert.Equal(new[] { "payload -> N2 Move" }, tree.Drops);
        Assert.Null(tree.DropHighlightNode);
        Assert.False(tree.IsDraggingForTest);
    }

    [Fact]
    public void Below_the_last_row_nothing_is_highlighted_or_dropped()
    {
        var (scene, tree, _) = Arrange();
        DragSessionTests.StartDrag(scene);

        scene.Router.HandleMouseMove(250, 150);
        var effect = DragSession.Current!.Effect;
        scene.Router.HandleMouseUp(MouseButton.Left, 250, 150);

        Assert.Equal(DragEffects.None, effect);
        Assert.Null(tree.DropHighlightNode);
        Assert.Empty(tree.Drops);
    }

    [Fact]
    public void The_highlight_is_painted_as_the_drop_into_cue()
    {
        var (_, tree, nodes) = Arrange();
        var plain = new RecordingDrawingContext();
        tree.OnPaintForeground(plain, new Rectangle(0, 0, tree.Width, tree.Height));
        tree.DropHighlightNode = nodes[2];
        var highlighted = new RecordingDrawingContext();

        tree.OnPaintForeground(highlighted, new Rectangle(0, 0, tree.Width, tree.Height));

        Assert.DoesNotContain(plain.Rects, rect => rect.Op == "DrawRoundedRect" && rect.Thickness == 2f);
        var cue = Assert.Single(highlighted.Rects, rect => rect.Op == "DrawRoundedRect" && rect.Thickness == 2f);
        Assert.Equal((48f, 24f, ThemeManager.Current.Primary.Base), (cue.Y, cue.H, cue.Color));
    }

    [Fact]
    public void The_trees_own_reordering_still_works()
    {
        var (scene, tree, nodes) = Arrange();
        TreeDragEventArgs? dropped = null;
        tree.NodeDropped += args => dropped = args;

        scene.Router.HandleMouseDown(MouseButton.Left, 250, 13);
        scene.Router.HandleMouseMove(250, 61);
        scene.Router.HandleMouseUp(MouseButton.Left, 250, 61);

        Assert.NotNull(dropped);
        Assert.Same(nodes[0], Assert.Single(dropped.Dragged));
        Assert.Same(nodes[2], dropped.Target);
        Assert.Null(tree.DropHighlightNode);
    }

    public void Dispose()
    {
        DragSession.Cancel();
        GC.SuppressFinalize(this);
    }
}
