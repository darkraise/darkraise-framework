namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphZoomControlsTests
{
    public NodeGraphZoomControlsTests() => ThemeManager.Initialize();

    // Copied from NodeGraphOverlayTests.cs.
    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph
        {
            Width = w,
            Height = h,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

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

    private const int VkDelete = 0x2E;
    private const int VkRight = 0x27;
    private const int VkA = 0x41;

    /// <summary>
    /// A locked graph must not swallow Delete: it reports the key unhandled so it bubbles to an
    /// ancestor, and it must not touch the selection or the model while doing so.
    /// </summary>
    [Fact]
    public void LockedGraph_LeavesDeleteUnhandledAndDoesNotDelete()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);
        graph.Interactive = false;

        bool handled = graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.False(handled);
        Assert.Contains(node, graph.SelectedNodes);
        Assert.Equal(2, graph.Nodes.Count);
    }

    [Fact]
    public void LockedGraph_ArrowKeyDoesNotMoveTheSelectedNode()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);
        graph.Interactive = false;

        graph.HandleKeyForTests(VkRight, shift: false);

        Assert.Equal(100f, node.X, 3);
    }

    [Fact]
    public void LockedGraph_CtrlA_SelectsNothing()
    {
        var graph = TwoNodes();
        graph.Interactive = false;

        graph.HandleKeyForTests(VkA, shift: false, control: true);

        Assert.Empty(graph.SelectedNodes);
    }

    /// <summary>
    /// Locking gates user interaction, not the API surface — a consumer calling DeleteSelection
    /// directly from code must still see it take effect while the graph is locked.
    /// </summary>
    [Fact]
    public void LockedGraph_ProgrammaticDeleteSelectionStillWorks()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);
        graph.Interactive = false;

        graph.DeleteSelection();

        Assert.Single(graph.Nodes);
        Assert.Null(graph.Nodes["a"]);
    }

    [Fact]
    public void ZoomControlsAppearBottomLeftWhenEnabled()
    {
        var graph = Canvas();
        graph.ShowZoomControls = true;
        graph.PerformLayout();

        var panel = Assert.Single(graph.Panels);
        Assert.Equal(GraphPanelPosition.BottomLeft, panel.Position);
    }

    [Fact]
    public void ZoomInButtonStepsTheZoomLadder()
    {
        var graph = Canvas();
        graph.ShowZoomControls = true;

        graph.ZoomControlsForTests!.ZoomInForTests();

        Assert.Equal(1.25f, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void TheLockButtonTogglesInteractive()
    {
        var graph = Canvas();
        graph.ShowZoomControls = true;

        graph.ZoomControlsForTests!.ToggleLockForTests();

        Assert.False(graph.Interactive);
    }
}
