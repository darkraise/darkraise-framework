namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphLabelEditTests
{
    public NodeGraphLabelEditTests() => ThemeManager.Initialize();

    [Fact]
    public void LabelsAreNotEditableByDefault()
    {
        Assert.False(new GraphNode().LabelEditable);
        Assert.False(new GraphEdge { SourceId = "a", TargetId = "b" }.LabelEditable);
    }

    [Fact]
    public void LabelEditedArgsCarryTheTargetAndBothStrings()
    {
        var node = new GraphNode { Id = "n" };
        var args = new GraphLabelEditedEventArgs(node, null, "old", "new");
        Assert.Same(node, args.Node);
        Assert.Null(args.Edge);
        Assert.Equal("old", args.Previous);
        Assert.Equal("new", args.Current);
    }

    private static (NodeGraph Graph, GraphNode Node) EditableNode()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        var node = graph.Nodes["a"]!;
        node.Label = "Alpha";
        node.LabelEditable = true;
        return (graph, node);
    }

    [Fact]
    public void DoubleClickingAnEditableNodeOpensTheEditorOverTheNode()
    {
        var (graph, node) = EditableNode();
        var host = graph.HostFor(node)!;
        int activated = 0;
        graph.NodeActivated += (_, _) => activated++;

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10); // Win32 sends the press first
        graph.OnHostDoubleClickedForTests(host, MouseButton.Left, 10, 10);

        Assert.True(graph.IsEditingLabel);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(0, activated);
        var editor = graph.LabelEditorForTests!;
        Assert.Equal("Alpha", editor.Text);
        Assert.Equal(100, editor.X);
        Assert.Equal(100, editor.Y);
        Assert.Equal(80, editor.Width);
        Assert.Equal(40, editor.Height);
        Assert.Contains(editor, graph.OverlayForTests.Children);
    }

    [Fact]
    public void EnterCommitsAndRaisesLabelEdited()
    {
        var (graph, node) = EditableNode();
        GraphLabelEditedEventArgs? raised = null;
        graph.LabelEdited += (_, e) => raised = e;
        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;

        editor.Text = "Beta";
        editor.RaiseSubmittedForTest();

        Assert.Equal("Beta", node.Label);
        Assert.False(graph.IsEditingLabel);
        Assert.DoesNotContain(editor, graph.OverlayForTests.Children);
        Assert.NotNull(raised);
        Assert.Same(node, raised.Node);
        Assert.Equal("Alpha", raised.Previous);
        Assert.Equal("Beta", raised.Current);
    }

    [Fact]
    public void EscapeCancelsWithoutTouchingTheLabel()
    {
        var (graph, node) = EditableNode();
        int raised = 0;
        graph.LabelEdited += (_, _) => raised++;
        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        editor.Text = "Beta";

        editor.HandleEscapeKey();

        Assert.Equal("Alpha", node.Label);
        Assert.False(graph.IsEditingLabel);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void FocusLossCommits()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        editor.Text = "Gamma";
        editor.RaiseFocusLostForTest();
        Assert.Equal("Gamma", node.Label);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void AnUnchangedCommitRaisesNothing()
    {
        var (graph, node) = EditableNode();
        int raised = 0;
        graph.LabelEdited += (_, _) => raised++;
        graph.BeginLabelEdit(node);
        graph.LabelEditorForTests!.RaiseSubmittedForTest();
        Assert.Equal(0, raised);
        Assert.Equal("Alpha", node.Label);
    }

    [Fact]
    public void ANonEditableNodeStillActivatesOnDoubleClick()
    {
        var (graph, node) = EditableNode();
        node.LabelEditable = false;
        int activated = 0;
        graph.NodeActivated += (_, _) => activated++;
        graph.OnHostDoubleClickedForTests(graph.HostFor(node)!, MouseButton.Left, 10, 10);
        Assert.Equal(1, activated);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void ALockedGraphNeverEdits()
    {
        var (graph, node) = EditableNode();
        graph.Options.Interaction.Interactive = false;
        graph.BeginLabelEdit(node);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void LockingMidEditCancels()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        graph.LabelEditorForTests!.Text = "Beta";
        graph.Options.Interaction.Interactive = false;
        Assert.False(graph.IsEditingLabel);
        Assert.Equal("Alpha", node.Label);
    }

    [Fact]
    public void AShapeNodeEditsInsideItsLabelRect()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.Ellipse,
            Label = "Round",
            LabelEditable = true,
            X = 300f,
            Y = 300f,
            Width = 120f,
            Height = 60f,
        };
        node.Style.LabelPlacement = LabelPlacement.Below;
        graph.Nodes.Add(node);

        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        var expected = graph.LabelRectFor(node);
        Assert.True(expected.Y >= 360f); // below the shape
        Assert.Equal((int)MathF.Round(expected.Y), editor.Y);
    }

    [Fact]
    public void TheEditorFollowsThePan()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        graph.SetViewport(new GraphViewport(50f, 20f, 1f));
        Assert.Equal(150, graph.LabelEditorForTests!.X);
        Assert.Equal(120, graph.LabelEditorForTests!.Y);
    }

    [Fact]
    public void RemovingTheNodeMidEditCancels()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        graph.Nodes.Remove(node);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void DoubleClickingAnEditableEdgeOpensTheEditorAtTheLabelAnchor()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        var edge = graph.Edges["e"]!;
        edge.Label = "flow";
        edge.LabelEditable = true;
        var anchor = graph.GraphToScreen(graph.PathFor(edge)!.LabelAnchor.X, graph.PathFor(edge)!.LabelAnchor.Y);

        graph.OnMouseDownForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);
        graph.OnMouseDoubleClickForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);

        Assert.True(graph.IsEditingLabel);
        var editor = graph.LabelEditorForTests!;
        Assert.Equal("flow", editor.Text);
        Assert.Equal((int)MathF.Round(anchor.X - NodeGraph.EdgeLabelEditorWidth / 2f), editor.X);

        editor.Text = "yes";
        editor.RaiseSubmittedForTest();
        Assert.Equal("yes", edge.Label);
    }

    [Fact]
    public void StartingASecondEditCommitsTheFirst()
    {
        var (graph, node) = EditableNode();
        var other = new GraphNode { Id = "b", Label = "B", LabelEditable = true, X = 300f, Y = 300f, Width = 80f, Height = 40f };
        graph.Nodes.Add(other);
        graph.BeginLabelEdit(node);
        graph.LabelEditorForTests!.Text = "Changed";
        graph.BeginLabelEdit(other);
        Assert.Equal("Changed", node.Label);
        Assert.Equal("B", graph.LabelEditorForTests!.Text);
    }

    [Fact]
    public void OpeningArrangesTheEditorAndQueuesSelectAll()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        // ArrangeOverride is what creates the native EDIT; Select() queues until it exists.
        Assert.Equal(new Rectangle(100, 100, 80, 40), new Rectangle(editor.X, editor.Y, editor.Width, editor.Height));
        Assert.Equal((0, 5), editor.PendingSelectionForTest);
    }

    [Fact]
    public void ATinyNodeStillGetsAUsableField()
    {
        var (graph, node) = EditableNode();
        graph.SetViewport(new GraphViewport(0f, 0f, 0.25f));
        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        Assert.Equal(60, editor.Width);
        Assert.Equal(24, editor.Height);
    }

    [Fact]
    public void ReplacingTheNodeByIdMidEditCancels()
    {
        var (graph, node) = EditableNode();
        graph.BeginLabelEdit(node);
        graph.Nodes[0] = new GraphNode { Id = "a", Label = "Alpha", LabelEditable = true, X = 100f, Y = 100f, Width = 80f, Height = 40f };
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void RemovingTheEdgeMidEditCancels()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        edge.LabelEditable = true;
        graph.BeginLabelEdit(edge);
        Assert.True(graph.IsEditingLabel);
        graph.Edges.Remove(edge);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void LoadingADocumentMidEditCancels()
    {
        var (graph, node) = EditableNode();
        string json = graph.ToJson();
        graph.BeginLabelEdit(node);
        graph.LoadJson(json);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void AnEdgeWithoutARouteRefusesToEdit()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        edge.LabelEditable = true;
        graph.Nodes["b"]!.Visible = false;
        graph.BeginLabelEdit(edge);
        Assert.False(graph.IsEditingLabel);
    }

    [Fact]
    public void ANullLabelCommittedEmptyRaisesNothing()
    {
        var (graph, node) = EditableNode();
        node.Label = null;
        int raised = 0;
        graph.LabelEdited += (_, _) => raised++;
        graph.BeginLabelEdit(node);
        graph.LabelEditorForTests!.RaiseSubmittedForTest();
        Assert.Equal(0, raised);
        Assert.Null(node.Label);
    }

    [Fact]
    public void ADoubleClickOnAResizeGripDoesNotRename()
    {
        var (graph, node) = EditableNode();
        node.Resizable = true;
        graph.SelectNode(node);
        var host = graph.HostFor(node)!;
        var grip = NodeGraph.ResizeHandlePosition(node, GraphResizeHandle.BottomRight);
        var s = graph.GraphToScreen(grip.X, grip.Y);
        int hostX = (int)MathF.Round(s.X) - host.X - 1;
        int hostY = (int)MathF.Round(s.Y) - host.Y - 1;

        graph.OnHostPressedForTests(host, MouseButton.Left, hostX, hostY);
        Assert.Equal(NodeGraph.InteractionMode.Resizing, graph.CurrentModeForTests);
        graph.OnHostDoubleClickedForTests(host, MouseButton.Left, hostX, hostY);

        Assert.False(graph.IsEditingLabel);
        graph.OnMouseUpForTests(MouseButton.Left, (int)s.X, (int)s.Y);
    }
}
