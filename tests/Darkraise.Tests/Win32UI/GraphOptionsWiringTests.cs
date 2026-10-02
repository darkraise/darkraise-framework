namespace Darkraise.Tests.Win32UI;

using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphOptionsWiringTests
{
    public GraphOptionsWiringTests() => ThemeManager.Initialize();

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

    [Fact]
    public void OptionsIsNeverNull()
    {
        Assert.NotNull(Canvas().Options);
    }

    [Fact]
    public void AssigningOptionsRebindsNotifications()
    {
        var graph = Canvas();
        var replacement = new GraphOptions();

        graph.Options = replacement;
        replacement.Nodes.HandleVisibility = GraphHandleVisibility.Always;

        Assert.Same(replacement, graph.Options);
        Assert.Equal(GraphHandleVisibility.Always, graph.Options.Nodes.HandleVisibility);

        // Storage alone would pass the assertions above even with the subscription dropped, so
        // prove the rebind through a side effect only the control can perform: locking disarms
        // a pending draw.
        graph.BeginDrawAnnotation();
        Assert.True(graph.IsDrawAnnotationArmed);

        replacement.Interaction.Interactive = false;

        Assert.False(graph.IsDrawAnnotationArmed);
    }

    [Fact]
    public void AssigningNullOptionsThrows()
    {
        Assert.Throws<ArgumentNullException>(() => Canvas().Options = null!);
    }

    [Fact]
    public void AssigningOptionsWithTheMinimapOnBuildsThePanel()
    {
        var graph = Canvas();

        graph.Options = new GraphOptions { Chrome = { ShowMinimap = true } };

        Assert.NotNull(graph.MinimapForTests);
    }

    [Fact]
    public void AssigningOptionsWithTheMinimapOffTearsThePanelDown()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowMinimap = true;
        Assert.NotNull(graph.MinimapForTests);

        graph.Options = new GraphOptions();

        Assert.Null(graph.MinimapForTests);
    }

    [Fact]
    public void AZoomBoundWrittenThroughTheGroupReClampsTheViewport()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(0f, 0f, 3f));

        graph.Options.Viewport.MaxZoom = 1.5f;

        Assert.Equal(1.5f, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void AssigningOptionsWithNarrowerZoomBoundsReClampsTheViewport()
    {
        var graph = Canvas();
        graph.SetZoomRange(0.25f, 8f);
        graph.SetViewport(new GraphViewport(0f, 0f, 8f));

        graph.Options = new GraphOptions();

        Assert.Equal(4f, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void AssigningOneOptionsInstanceToASecondGraphThrows()
    {
        var preset = GraphOptions.DrawIo();
        var first = Canvas();
        var second = Canvas();
        first.Options = preset;

        // Sharing would move the groups' single subscription to the second graph, silently leaving
        // the first unbound.
        Assert.Throws<InvalidOperationException>(() => second.Options = preset);

        Assert.Same(preset, first.Options);
        first.Options.Chrome.ShowMinimap = true;
        Assert.NotNull(first.MinimapForTests);
    }

    [Fact]
    public void AReleasedOptionsInstanceCanBeAssignedElsewhere()
    {
        var preset = GraphOptions.DrawIo();
        var first = Canvas();
        var second = Canvas();
        first.Options = preset;

        first.Options = new GraphOptions();
        second.Options = preset;

        Assert.Same(preset, second.Options);
        preset.Chrome.ShowMinimap = true;
        Assert.NotNull(second.MinimapForTests);
        Assert.Null(first.MinimapForTests);
    }

    [Fact]
    public void ReassigningTheSameInstanceToItsOwnGraphIsAllowed()
    {
        var graph = Canvas();
        var preset = GraphOptions.N8n();

        graph.Options = preset;
        graph.Options = preset;

        Assert.Same(preset, graph.Options);
    }

    [Fact]
    public void AssigningOptionsMovesALivePanelToItsNewCorner()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowMinimap = true;
        graph.Options.Chrome.MinimapPosition = GraphPanelPosition.TopLeft;

        // The position the instance carries has to win over the one the graph is already using;
        // the replay's ordering guard is asserted separately, structurally.
        graph.Options = new GraphOptions { Chrome = { ShowMinimap = true, MinimapPosition = GraphPanelPosition.TopRight } };

        var panel = graph.Panels.Single(p => ReferenceEquals(p.Content, graph.MinimapForTests));
        Assert.Equal(GraphPanelPosition.TopRight, panel.Position);
    }

    /// <summary>
    /// The reconcile replay visits panel visibility before panel position, because
    /// RepositionPanelHosting returns silently on a panel that does not exist yet. Today the build
    /// path reads the position itself, so a reorder is not observable through behaviour — which is
    /// exactly why the order needs asserting structurally: nothing else would catch it, and the
    /// moment a panel is built from anything but the live position the replay would break in
    /// silence.
    /// </summary>
    [Fact]
    public void TheReconcileReplaysPanelVisibilityBeforePanelPosition()
    {
        var replay = (string[])
            typeof(NodeGraph).GetField("ReconciledOptions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        Assert.True(
            Array.IndexOf(replay, nameof(GraphChromeOptions.ShowMinimap))
                < Array.IndexOf(replay, nameof(GraphChromeOptions.MinimapPosition)),
            "ShowMinimap must be replayed before MinimapPosition."
        );
        Assert.True(
            Array.IndexOf(replay, nameof(GraphChromeOptions.ShowZoomControls))
                < Array.IndexOf(replay, nameof(GraphChromeOptions.ZoomControlsPosition)),
            "ShowZoomControls must be replayed before ZoomControlsPosition."
        );
    }

    [Fact]
    public void AssigningLockedOptionsCancelsAnActiveGesture()
    {
        var graph = Canvas();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        var node = graph.Nodes["a"]!;
        var handle = node.Handles.First(h => h.Kind == HandleKind.Source);

        graph.BeginConnectionForTests(node, handle, 200, 125);
        Assert.True(graph.IsConnectingForTests);

        graph.Options = new GraphOptions { Interaction = { Interactive = false } };

        Assert.False(graph.IsConnectingForTests);
    }

    /// <summary>A host showing lock state cannot see the option group's own notification, which is
    /// internal to the control — and a read-only graph refusing to unlock is a change the host has
    /// to hear too, because its own write was the one that got refused.</summary>
    [Fact]
    public void InteractivityChanged_ReportsEveryFlip()
    {
        var graph = Canvas();
        int flips = 0;
        graph.InteractivityChanged += () => flips++;

        graph.Options.Interaction.Interactive = false;
        Assert.Equal(1, flips);

        graph.Options.Interaction.Interactive = false;
        Assert.Equal(1, flips); // an unchanged write announces nothing

        graph.Options.Interaction.Interactive = true;
        Assert.Equal(2, flips);

        // Turning ReadOnly on locks a graph that was editable — one flip.
        graph.Options.Toolbar.ReadOnly = true;
        Assert.False(graph.Options.Interaction.Interactive);
        Assert.Equal(3, flips);

        // The refused unlock is the fourth and last: the value goes true and is forced back, so the
        // host hears that its own write did not stand. An exact count, because ">= 3" would pass
        // just as well on a graph that announced the refusal twice or not at all.
        graph.Options.Interaction.Interactive = true;
        Assert.False(graph.Options.Interaction.Interactive);
        Assert.Equal(4, flips);
    }

    /// <summary>
    /// A lock imposed by <c>ReadOnly</c> lifts with it. Clearing the flag used to leave the graph
    /// locked, so a host that made a document writable again got a canvas nothing could be dragged
    /// on, with a lock button saying so and no way to explain it.
    /// </summary>
    [Fact]
    public void ClearingReadOnlyRestoresTheInteractivityTheHostAskedFor()
    {
        var graph = Canvas();

        graph.Options.Toolbar.ReadOnly = true;
        Assert.False(graph.Options.Interaction.Interactive);

        graph.Options.Toolbar.ReadOnly = false;
        Assert.True(graph.Options.Interaction.Interactive);
    }

    /// <summary>
    /// The restore is to what the HOST last wanted, not unconditionally to editable: a canvas locked
    /// for a reason of its own — a load still filling, a busy state — must stay locked when an
    /// unrelated read-only flag clears.
    /// </summary>
    [Fact]
    public void ClearingReadOnlyDoesNotUnlockAGraphTheHostLockedItself()
    {
        var graph = Canvas();

        graph.Options.Interaction.Interactive = false;
        graph.Options.Toolbar.ReadOnly = true;
        graph.Options.Toolbar.ReadOnly = false;

        Assert.False(graph.Options.Interaction.Interactive);
    }

    /// <summary>An unlock refused while read-only is still a request, and it is granted the moment
    /// the flag clears — otherwise the refusal is silently forgotten.</summary>
    [Fact]
    public void AnUnlockRefusedWhileReadOnlyIsHonouredWhenTheFlagClears()
    {
        var graph = Canvas();

        graph.Options.Interaction.Interactive = false;
        graph.Options.Toolbar.ReadOnly = true;
        graph.Options.Interaction.Interactive = true;
        Assert.False(graph.Options.Interaction.Interactive);

        graph.Options.Toolbar.ReadOnly = false;
        Assert.True(graph.Options.Interaction.Interactive);
    }

    [Fact]
    public void AssigningTwiceDoesNotBuildADuplicatePanel()
    {
        var graph = Canvas();

        graph.Options = new GraphOptions { Chrome = { ShowMinimap = true, ShowZoomControls = true } };
        var minimap = graph.MinimapForTests;
        var zoom = graph.ZoomControlsForTests;

        graph.Options = new GraphOptions { Chrome = { ShowMinimap = true, ShowZoomControls = true } };

        Assert.Same(minimap, graph.MinimapForTests);
        Assert.Same(zoom, graph.ZoomControlsForTests);
    }
}
