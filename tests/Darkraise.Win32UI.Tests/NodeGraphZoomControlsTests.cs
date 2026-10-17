namespace Darkraise.Win32UI.Tests;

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
        graph.Options.Interaction.Interactive = false;
        var host = graph.HostFor(node)!;

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
        graph.OnMouseMove(200, 200);
        graph.OnMouseUp(MouseButton.Left, 200, 200);

        Assert.Equal(100f, node.X, 3);
        Assert.Empty(graph.SelectedNodes);
        Assert.True(node.Draggable); // flag untouched

        graph.OnMouseDownForTests(MouseButton.Left, 400, 400);
        graph.OnMouseMove(440, 430);
        graph.OnMouseUp(MouseButton.Left, 440, 430);
        Assert.Equal(40f, graph.Viewport.X, 3); // pan still works
    }

    [Fact]
    public void UnlockingRestoresDragging()
    {
        var graph = TwoNodes();
        graph.Options.Interaction.Interactive = false;
        graph.Options.Interaction.Interactive = true;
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
        graph.Options.Interaction.Interactive = false;

        graph.OnMouseDownForTests(MouseButton.Left, 500, 500);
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
        graph.Options.Interaction.Interactive = false;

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
        graph.Options.Interaction.Interactive = false;

        graph.HandleKeyForTests(VkRight, shift: false);

        Assert.Equal(100f, node.X, 3);
    }

    [Fact]
    public void LockedGraph_CtrlA_SelectsNothing()
    {
        var graph = TwoNodes();
        graph.Options.Interaction.Interactive = false;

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
        graph.Options.Interaction.Interactive = false;

        graph.DeleteSelection();

        Assert.Single(graph.Nodes);
        Assert.Null(graph.Nodes["a"]);
    }

    [Fact]
    public void ZoomControlsAppearBottomLeftWhenEnabled()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowZoomControls = true;
        graph.PerformLayout();

        var panel = Assert.Single(graph.Panels);
        Assert.Equal(GraphPanelPosition.BottomLeft, panel.Position);
    }

    [Fact]
    public void ZoomControlsHaveAnOpaqueBackingSoTheCanvasNeverShowsThrough()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowZoomControls = true;
        graph.PerformLayout();

        var controls = graph.ZoomControlsForTests!;
        Assert.False(controls.TidyForTests.Enabled);
        Assert.Equal(ThemeManager.Current.SurfaceOverlay, controls.CurrentBoxStyle.Background);
        Assert.Equal(255, controls.CurrentBoxStyle.Background!.Value.A);
    }

    /// <summary>
    /// Buttons are looked up by <see cref="Button.Icon"/> rather than by their position in
    /// <see cref="Panel.Children"/>: a positional index would silently keep passing if the
    /// construction order in <see cref="GraphZoomControls"/> ever changed, while an icon-keyed
    /// lookup documents which button the test means to press and breaks if that button stops
    /// existing under that icon.
    /// </summary>
    private static Button ButtonWithIcon(GraphZoomControls controls, IconKind icon) =>
        controls.ItemsForTests.OfType<Button>().Single(b => b.Icon == icon);

    private static void Click(Button button) => button.Command!.Execute(button.CommandParameter);

    private static void Click(Toggle toggle) => toggle.OnClick();

    /// <summary>
    /// The whole cluster, in order, buttons and toggles alike. Asserted as an exact sequence rather
    /// than as a handful of Contains checks: the point of the test is that nothing has been added,
    /// dropped or reordered behind the suite's back, and Contains cannot see any of those.
    /// </summary>
    [Fact]
    public void TheClusterContainsExactlyTheExpectedControls()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowZoomControls = true;
        var items = graph.ZoomControlsForTests!.ItemsForTests;

        Assert.Equal(
            [
                IconKind.Plus,
                IconKind.Minus,
                IconKind.Maximize,
                IconKind.Focus,
                IconKind.Ratio,
                IconKind.LayoutGrid,
                IconKind.Settings,
            ],
            items.OfType<Button>().Select(b => b.Icon).ToList()
        );

        // Toggles carry the state they are IN, so the lock reads LockOpen on an editable graph.
        Assert.Equal(
            [IconKind.LockOpen, IconKind.Map, IconKind.Grid3x3, IconKind.Magnet],
            items.OfType<Toggle>().Select(t => t.Icon).ToList()
        );
    }

    [Fact]
    public void ZoomInButtonStepsTheZoomLadder()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowZoomControls = true;

        Click(ButtonWithIcon(graph.ZoomControlsForTests!, IconKind.Plus));

        Assert.Equal(1.25f, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void ZoomOutButtonStepsTheZoomLadderDown()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowZoomControls = true;
        graph.SetViewport(new GraphViewport(0f, 0f, 1f));

        Click(ButtonWithIcon(graph.ZoomControlsForTests!, IconKind.Minus));

        Assert.Equal(0.75f, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void FitViewButtonFramesTheGraph()
    {
        var graph = TwoNodes();
        graph.Options.Chrome.ShowZoomControls = true;
        var awayFromFit = new GraphViewport(0f, 0f, 1f);
        graph.SetViewport(awayFromFit);

        Click(ButtonWithIcon(graph.ZoomControlsForTests!, IconKind.Maximize));

        Assert.NotEqual(awayFromFit, graph.Viewport);
    }

    [Fact]
    public void TheLockButtonTogglesInteractiveAndSwapsItsOwnIcon()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowZoomControls = true;
        var lockButton = graph.ZoomControlsForTests!.LockForTests;

        Click(lockButton);

        Assert.False(graph.Options.Interaction.Interactive);
        Assert.Equal(IconKind.Lock, lockButton.Icon);
    }

    /// <summary>The lock state can be set from code — a collaboration lock, a busy state, a timer —
    /// and the button is the only visible signal of it. Updating the icon inside the button's own
    /// click handler would leave every programmatic write showing the opposite state.</summary>
    [Fact]
    public void SettingInteractiveFromCodeSwapsTheLockIconToo()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowZoomControls = true;
        var lockButton = graph.ZoomControlsForTests!.LockForTests;

        graph.Options.Interaction.Interactive = false;

        Assert.Equal(IconKind.Lock, lockButton.Icon);

        graph.Options.Interaction.Interactive = true;

        Assert.Equal(IconKind.LockOpen, lockButton.Icon);
    }

    /// <summary>
    /// The cluster can be switched on long after the graph was locked, and the Interactive setter's
    /// own sync ran while the cluster did not exist. Both existing icon tests enable the cluster
    /// first, so neither could see the constructor's hardcoded glyph being wrong from the start.
    /// </summary>
    [Fact]
    public void ZoomControlsAddedToAnAlreadyLockedGraph_ShowTheLockedIcon()
    {
        var graph = Canvas();
        graph.Options.Interaction.Interactive = false;

        graph.Options.Chrome.ShowZoomControls = true;

        var lockButton = graph.ZoomControlsForTests!.LockForTests;
        Assert.Equal(IconKind.Lock, lockButton.Icon);
    }
}
