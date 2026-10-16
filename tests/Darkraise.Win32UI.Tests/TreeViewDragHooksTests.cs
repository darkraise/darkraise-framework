namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewDragHooksTests
{
    public TreeViewDragHooksTests() => ThemeManager.Initialize();

    private sealed class HookTree : TreeView
    {
        public int IndicatorPaints { get; private set; }

        public bool Dragging => IsDraggingNodes;

        public IReadOnlyList<TreeNode> Dragged => DraggedNodes;

        public (TreeNode Target, TreeDropPosition Position)? Drop => PendingDrop;

        public (int X, int Y) Pointer => PointerPosition;

        public Rectangle? Row(TreeNode node, Rectangle contentArea) => RowBounds(node, contentArea);

        public Rectangle? ContentRow(TreeNode node, Rectangle contentArea) => RowContentBounds(node, contentArea);

        protected override void PaintDropIndicator(IDrawingContext ctx, Rectangle contentArea) => IndicatorPaints++;
    }

    // Row geometry, as TreeViewDragDropTests: border 1 + i * 24, centres 13, 37, 61, 85; x = 50 avoids the arrow.
    private static T Tree<T>(out List<TreeNode> nodes)
        where T : TreeView, new()
    {
        var tree = new T
        {
            Width = 200,
            Height = 300,
            NodeHeight = 24,
            AllowDragDrop = true,
        };
        nodes = [];
        for (int i = 0; i < 4; i++)
        {
            var node = new TreeNode { Text = $"N{i}" };
            nodes.Add(node);
            tree.Nodes.Add(node);
        }
        tree.RefreshNodes();
        tree.IsVisualNode = true;
        tree.ArrangeOverride(new Rectangle(0, 0, 200, 300));
        return tree;
    }

    [Fact]
    public void BeforeADrag_TheHooksReportNone()
    {
        var tree = Tree<HookTree>(out _);

        Assert.False(tree.Dragging);
        Assert.Empty(tree.Dragged);
        Assert.Null(tree.Drop);
    }

    [Fact]
    public void DuringADrag_TheHooksReportTheDraggedNodesTheDropAndThePointer()
    {
        var tree = Tree<HookTree>(out var nodes);

        tree.OnMouseDown(MouseButton.Left, 50, 12);
        tree.OnMouseMove(50, 61);

        Assert.True(tree.Dragging);
        Assert.Equal([nodes[0]], tree.Dragged);
        Assert.Equal((nodes[2], TreeDropPosition.Into), tree.Drop);
        Assert.Equal((50, 61), tree.Pointer);
    }

    [Fact]
    public void AfterTheDrop_TheHooksReportNoneAgain()
    {
        var tree = Tree<HookTree>(out _);
        tree.OnMouseDown(MouseButton.Left, 50, 12);
        tree.OnMouseMove(50, 61);

        tree.OnMouseUp(MouseButton.Left, 50, 61);

        Assert.False(tree.Dragging);
        Assert.Null(tree.Drop);
    }

    [Fact]
    public void RowBounds_IsWhereTheRowIsPainted()
    {
        var tree = Tree<HookTree>(out var nodes);
        var content = new Rectangle(1, 1, 198, 298);

        Assert.Equal(new Rectangle(1, 49, 198, 24), tree.Row(nodes[2], content));
        Assert.Null(tree.Row(new TreeNode { Text = "elsewhere" }, content));
    }

    [Fact]
    public void RowContentBounds_IsWhatTheItemTemplateIsHanded()
    {
        var tree = Tree<HookTree>(out var nodes);
        var child = new TreeNode { Text = "child" };
        nodes[1].Children.Add(child);
        nodes[1].IsExpanded = true;
        tree.RefreshNodes();
        var seen = new Dictionary<TreeNode, Rectangle>();
        tree.ItemTemplate = (_, c) => seen[c.Node] = c.Bounds;
        var content = new Rectangle(1, 1, 198, 298);

        tree.OnPaintContent(new RecordingDrawingContext(), content);

        Assert.Equal(seen[nodes[0]], tree.ContentRow(nodes[0], content));
        Assert.Equal(seen[child], tree.ContentRow(child, content));
        Assert.True(seen[child].X > seen[nodes[0]].X);
    }

    [Fact]
    public void RowContentBounds_NeverGoesNegativeOnANarrowRow()
    {
        var tree = Tree<HookTree>(out var nodes);

        var bounds = tree.ContentRow(nodes[0], new Rectangle(1, 1, 10, 298));

        Assert.Equal(0, Assert.NotNull(bounds).Width);
    }

    [Fact]
    public void TheForegroundPass_PaintsTheIndicatorThroughTheHook_OnlyWhileThereIsADrop()
    {
        var tree = Tree<HookTree>(out _);
        var area = new Rectangle(0, 0, 200, 300);

        tree.OnPaintForeground(new RecordingDrawingContext(), area);
        Assert.Equal(0, tree.IndicatorPaints);

        tree.OnMouseDown(MouseButton.Left, 50, 12);
        tree.OnMouseMove(50, 61);
        tree.OnPaintForeground(new RecordingDrawingContext(), area);
        Assert.Equal(1, tree.IndicatorPaints);
    }

    [Fact]
    public void ThePlainTree_StillDrawsItsLineBetweenRows()
    {
        var tree = Tree<TreeView>(out _);
        tree.OnMouseDown(MouseButton.Left, 50, 12);
        tree.OnMouseMove(50, 51); // the top third of row 2: Before
        var ctx = new RecordingDrawingContext();

        tree.OnPaintForeground(ctx, new Rectangle(0, 0, 200, 300));

        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Y == 48 && r.Thickness == 2f);
    }
}
