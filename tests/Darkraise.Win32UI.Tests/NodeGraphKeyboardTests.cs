namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphKeyboardTests
{
    public NodeGraphKeyboardTests() => ThemeManager.Initialize();

    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;
    private const int VkDelete = 0x2E;
    private const int VkEscape = 0x1B;

    private static NodeGraph TwoConnected()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 80f,
                Height = 40f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 100f,
                Width = 80f,
                Height = 40f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
            }
        );
        return graph;
    }

    [Fact]
    public void Delete_RemovesSelectedNodesAndTheirEdges()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Single(graph.Nodes);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void Delete_RemovesASelectedEdgeWithoutTouchingNodes()
    {
        var graph = TwoConnected();
        graph.SelectEdge(graph.Edges["e"]!);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void UndeletableItemsSurvive()
    {
        var graph = TwoConnected();
        graph.Nodes["a"]!.Deletable = false;
        graph.SelectAll();

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Single(graph.Nodes);
        Assert.Equal("a", graph.Nodes[0].Id);
    }

    [Fact]
    public void Deleting_CanVetoTheDeletion()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.Deleting += (_, e) => e.Cancel = true;

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Equal(2, graph.Nodes.Count);
    }

    [Fact]
    public void Deleted_ReportsWhatWasRemoved()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        GraphDeletionEventArgs? captured = null;
        graph.Deleted += (_, e) => captured = e;

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.NotNull(captured);
        Assert.Single(captured!.Nodes);
        Assert.Equal("a", captured.Nodes[0].Id);
    }

    [Fact]
    public void ArrowNudgesOneUnit()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkRight, shift: false);

        Assert.Equal(101f, graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void ShiftArrowNudgesTenUnits()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkLeft, shift: true);

        Assert.Equal(90f, graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void WithSnapping_ArrowMovesExactlyOneCellAndShiftChangesNothing()
    {
        var graph = TwoConnected();
        graph.Options.Viewport.SnapToGrid = true;
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkRight, shift: false);
        Assert.Equal(115f, graph.Nodes["a"]!.X, 3);

        graph.HandleKeyForTests(VkRight, shift: true);
        Assert.Equal(130f, graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void NudgingSkipsUndraggableNodes()
    {
        var graph = TwoConnected();
        graph.Nodes["a"]!.Draggable = false;
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkRight, shift: false);

        Assert.Equal(100f, graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void EscapeClearsTheSelection()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkEscape, shift: false);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void EscapeDuringADragCancelsItInsteadOfClearing()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 110, 110);
        graph.OnMouseMove(200, 200);

        graph.HandleKeyForTests(VkEscape, shift: false);

        Assert.Equal(100f, graph.Nodes["a"]!.X, 3);
        Assert.Single(graph.SelectedNodes);
    }

    [Fact]
    public void DeleteWithAnEmptySelectionDoesNothing()
    {
        var graph = TwoConnected();

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Edges);
    }

    [Fact]
    public void EscapeDuringAMarqueeCancelsItInsteadOfCommitting()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        var selectionBefore = graph.SelectedNodes.ToArray();

        graph.BeginMarqueeForTests(0, 0);
        graph.OnMouseMove(800, 600); // would otherwise sweep up both nodes

        graph.HandleKeyForTests(VkEscape, shift: false);

        Assert.Equal(selectionBefore, graph.SelectedNodes);

        graph.OnMouseUp(MouseButton.Left, 800, 600);

        Assert.Equal(selectionBefore, graph.SelectedNodes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACancelFromOutsideEndsAMarqueeWithoutCommitting(bool captureLost)
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        var selectionBefore = graph.SelectedNodes.ToArray();

        graph.BeginMarqueeForTests(0, 0);
        graph.OnMouseMove(800, 600);
        if (captureLost)
            graph.OnMouseCaptureLost();
        else
            graph.CancelGesture();
        graph.OnMouseUp(MouseButton.Left, 800, 600);

        Assert.Equal(selectionBefore, graph.SelectedNodes);
        Assert.False(graph.HasMouseCapture);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void DeleteDuringAConnection_CancelsTheGestureWithoutADanglingEdge()
    {
        var graph = TwoConnected();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);
        var handle = node.Handles.First(h => h.Kind == HandleKind.Source);

        // Node a's "out" handle sits at graph (180, 120).
        graph.BeginConnectionForTests(node, handle, 180, 120);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.False(graph.IsConnectingForTests);
        Assert.Single(graph.Nodes);

        // A stranded gesture would complete here and add an edge whose SourceId names the
        // deleted node.
        graph.OnMouseMove(300, 120);
        graph.OnMouseUp(MouseButton.Left, 300, 120);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void DeleteDuringADrag_RemovesNodesAndSuppressesTheDragCompletedEvent()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 110, 110);
        graph.OnMouseMove(200, 200);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Single(graph.Nodes);
        Assert.Equal("b", graph.Nodes[0].Id);

        int dragCompletedCount = 0;
        graph.NodeDragCompleted += (_, _) => dragCompletedCount++;
        graph.OnMouseUp(MouseButton.Left, 200, 200);

        Assert.Equal(0, dragCompletedCount);
    }

    /// <summary>
    /// A nudge reports through the same event a pointer drag does; an undo stack built on
    /// NodeDragCompleted would otherwise silently lose every keyboard move.
    /// </summary>
    [Fact]
    public void Nudging_RaisesNodeDragCompletedWithBeforeAndAfterPositions()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        GraphNodeDragEventArgs? seen = null;
        graph.NodeDragCompleted += (_, e) => seen = e;

        graph.HandleKeyForTests(VkRight, shift: false);

        Assert.NotNull(seen);
        Assert.Same(graph.Nodes["a"], Assert.Single(seen!.Nodes));
        Assert.Equal(100f, seen.From[0].X, 3);
        Assert.Equal(101f, seen.To[0].X, 3);
    }

    [Fact]
    public void Nudging_WithNothingDraggable_RaisesNothing()
    {
        var graph = TwoConnected();
        graph.Nodes["a"]!.Draggable = false;
        graph.SelectNode(graph.Nodes["a"]!);
        bool raised = false;
        graph.NodeDragCompleted += (_, _) => raised = true;

        graph.HandleKeyForTests(VkRight, shift: false);

        Assert.False(raised);
    }

    /// <summary>
    /// Delete cancels a marquee for the same reason it cancels a drag: the eventual release would
    /// otherwise commit a rectangle swept over nodes this call already removed.
    /// </summary>
    [Fact]
    public void DeletingMidMarquee_CancelsTheMarquee()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.BeginMarqueeForTests(600, 500);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.False(graph.IsMarqueeActiveForTests);
        Assert.Null(graph.Nodes["a"]);
    }

    /// <summary>
    /// The next mouse move recomputes from the drag baseline and visually undoes a mid-drag nudge,
    /// but NodeDragCompleted has already announced it — an undo entry for a move the graph reverses
    /// on the spot. Delete and Escape both consult the mode; the arrows did not.
    /// </summary>
    [Fact]
    public void ArrowKeysDuringADrag_AreIgnored()
    {
        var graph = TwoConnected();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);
        int completed = 0;
        graph.NodeDragCompleted += (_, _) => completed++;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 110);
        bool handled = graph.HandleKeyForTests(0x27, shift: false); // VK_RIGHT

        Assert.False(handled);
        Assert.Equal(0, completed);
    }

    /// <summary>With no gesture and an empty selection Escape means nothing here, and swallowing it
    /// would stop it reaching an ancestor that does have something to close.</summary>
    [Fact]
    public void EscapeWithNothingToCancelOrClear_IsReportedUnhandled()
    {
        var graph = TwoConnected();

        Assert.False(graph.HandleKeyForTests(0x1B, shift: false));

        graph.SelectNode(graph.Nodes["a"]!);
        Assert.True(graph.HandleKeyForTests(0x1B, shift: false));
    }

    private static GraphAnnotation AddAnnotation(NodeGraph graph)
    {
        var annotation = new GraphAnnotation
        {
            Id = "note",
            X = 10f,
            Y = 10f,
            Width = 120f,
            Height = 60f,
            Text = "note",
        };
        graph.Annotations.Add(annotation);
        return annotation;
    }

    [Fact]
    public void Deleting_SeesTheSelectedAnnotation()
    {
        var graph = TwoConnected();
        var annotation = AddAnnotation(graph);
        graph.SelectAnnotation(annotation);
        GraphDeletionEventArgs? captured = null;
        graph.Deleting += (_, e) => captured = e;

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.NotNull(captured);
        Assert.Single(captured!.Annotations);
        Assert.Equal("note", captured.Annotations[0].Id);
    }

    [Fact]
    public void Deleting_CanVetoAnAnnotationDeletion()
    {
        var graph = TwoConnected();
        var annotation = AddAnnotation(graph);
        graph.SelectAnnotation(annotation);
        graph.Deleting += (_, e) => e.Cancel = true;

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Single(graph.Annotations);
    }

    [Fact]
    public void Deleted_ReportsTheRemovedAnnotation()
    {
        var graph = TwoConnected();
        var annotation = AddAnnotation(graph);
        graph.SelectAnnotation(annotation);
        GraphDeletionEventArgs? captured = null;
        graph.Deleted += (_, e) => captured = e;

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Empty(graph.Annotations);
        Assert.NotNull(captured);
        Assert.Single(captured!.Annotations);
    }

    [Fact]
    public void Deleting_ReportsNoAnnotationsWhenNoneAreSelected()
    {
        var graph = TwoConnected();
        AddAnnotation(graph);
        graph.SelectNode(graph.Nodes["a"]!);
        GraphDeletionEventArgs? captured = null;
        graph.Deleting += (_, e) => captured = e;

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.NotNull(captured);
        Assert.Empty(captured!.Annotations);
        Assert.Single(graph.Annotations);
    }
}
