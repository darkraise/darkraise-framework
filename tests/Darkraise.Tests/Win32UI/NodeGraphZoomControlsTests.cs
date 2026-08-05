namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphZoomControlsTests
{
    public NodeGraphZoomControlsTests() => ThemeManager.Initialize();

    // Copied from NodeGraphDragTests.cs — the assertions below depend on these exact coordinates.
    private static NodeGraph TwoNodes()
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
                Y = 300f,
                Width = 80f,
                Height = 40f,
            }
        );
        return graph;
    }

    /// <summary>
    /// Locking makes the graph read-only, not inert: pan, zoom and fit-view keep working, and the
    /// per-object Draggable/Selectable flags are never written, so unlocking restores exactly what
    /// the consumer configured.
    /// </summary>
    [Fact]
    public void LockingSuppressesDragAndSelectionButNotPanOrZoom()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        graph.Interactive = false;
        var host = graph.HostFor(node)!;

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
        graph.OnMouseMove(200, 200);
        graph.OnMouseUp(MouseButton.Left, 200, 200);

        Assert.Equal(100f, node.X, 3);
        Assert.Empty(graph.SelectedNodes);
        Assert.True(node.Draggable); // flag untouched

        graph.OnMouseDown(MouseButton.Left, 400, 400);
        graph.OnMouseMove(440, 430);
        graph.OnMouseUp(MouseButton.Left, 440, 430);
        Assert.Equal(40f, graph.Viewport.X, 3); // pan still works
    }

    [Fact]
    public void UnlockingRestoresDragging()
    {
        var graph = TwoNodes();
        graph.Interactive = false;
        graph.Interactive = true;
        var node = graph.Nodes["a"]!;

        graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 10, 10);

        Assert.Equal(NodeGraph.InteractionMode.PressPending, graph.CurrentModeForTests);
    }

    /// <summary>
    /// Locking freezes the selection as it stands: it must not arm the click-to-clear behaviour
    /// that a left-press on blank canvas normally sets up, so a click while locked leaves an
    /// existing selection intact.
    /// </summary>
    [Fact]
    public void LockingDoesNotClearAnExistingSelection()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);
        graph.Interactive = false;

        graph.OnMouseDown(MouseButton.Left, 500, 500);
        graph.OnMouseUp(MouseButton.Left, 500, 500);

        Assert.Contains(node, graph.SelectedNodes);
    }
}
