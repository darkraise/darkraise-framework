namespace Darkraise.Tests.Win32UI;

using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphHoverTests
{
    public NodeGraphHoverTests() => ThemeManager.Initialize();

    private static NodeGraph OneNode()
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
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    private static NodeGraph TwoConnectedNodes()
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
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 200f,
                Width = 100f,
                Height = 50f,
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

    /// <summary>
    /// The host's box style is opaque and rounded, so <c>VisualTreeRenderer.PaintBoxChrome</c> renders
    /// the border via its concentric-fill trick (outer <c>FillRoundedRect</c> in the border colour,
    /// inner one in the background) rather than <c>FillRoundedRectWithBorder</c> — so the border colour
    /// lands in a plain fill's <c>Color</c> field, not in any recorded rect's <c>BorderColor</c> field.
    /// </summary>
    [Fact]
    public void AHoveredNodeUsesTheHoverBorder()
    {
        var graph = OneNode();
        graph.UpdateHover(150, 125); // inside node "a", not on a handle

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.BorderHover);
    }

    [Fact]
    public void AHoveredHandleUsesThePrimaryFill()
    {
        var graph = OneNode();
        graph.UpdateHover(200, 125); // the right handle

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse" && r.Color == ThemeManager.Current.Primary.Base);
    }

    /// <summary>
    /// Moving the pointer from a node's body onto that SAME node's handle changes
    /// <see cref="NodeGraph.HoveredHandle"/> while <see cref="NodeGraph.HoveredNode"/> stays the same
    /// node — so <c>RestyleHoverHosts</c> short-circuits on its own reference-equality check and never
    /// touches the host's box style again. An intermediate render is required to actually exercise that:
    /// without it, the box style invalidated by the body hover would still be pending and get lazily
    /// recomputed against whatever is current by the time the test finally renders — which would hide a
    /// bug where the handle fill was (wrongly) driven off the box style instead of being read fresh in
    /// <see cref="GraphNodeHost.OnPaintForeground"/> on every repaint. Calling <c>UpdateHover</c> for the
    /// body first (unlike <see cref="AHoveredHandleUsesThePrimaryFill"/>, which jumps straight to the
    /// handle from no hover at all) is what actually sets up the short-circuit.
    /// </summary>
    [Fact]
    public void MovingFromBodyToOwnHandleStillPaintsTheHandleFill()
    {
        var graph = OneNode();
        graph.UpdateHover(150, 125); // node "a"'s body — establishes HoveredNode
        Assert.Same(graph.Nodes["a"], graph.HoveredNode);
        Assert.Null(graph.HoveredHandle);

        // Consume the box style invalidated by the body hover before the handle-only move, so that
        // move's short-circuited restyle is the only thing left standing between this render and the
        // fill it must show.
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        graph.UpdateHover(200, 125); // same node's right handle — HoveredNode is unchanged
        Assert.Same(graph.Nodes["a"], graph.HoveredNode);
        Assert.NotNull(graph.HoveredHandle);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse" && r.Color == ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void MovingOverAHandleSetsTheHoveredHandle()
    {
        var graph = OneNode(); // node "a" at (100,100) 100x50
        graph.UpdateHover(200, 125); // right handle centre

        Assert.NotNull(graph.HoveredHandle);
        Assert.Equal("out", graph.HoveredHandle!.Value.Handle.Id);
    }

    [Fact]
    public void MovingOverAnEdgeSetsTheHoveredEdge()
    {
        var graph = TwoConnectedNodes();
        var mid = graph.PathFor(graph.Edges["e"]!)!.LabelAnchor;
        var screen = graph.GraphToScreen(mid.X, mid.Y);

        graph.UpdateHover((int)screen.X, (int)screen.Y);

        Assert.Same(graph.Edges["e"], graph.HoveredEdge);
    }

    [Fact]
    public void MovingToBlankCanvasClearsHoverAndRaisesOnce()
    {
        var graph = OneNode();
        graph.UpdateHover(200, 125);
        int raised = 0;
        graph.HoverChanged += (_, _) => raised++;

        graph.UpdateHover(700, 500);
        graph.UpdateHover(710, 510); // still blank - must not raise again

        Assert.Null(graph.HoveredHandle);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void MouseLeaveClearsHoverAndRaisesOnce()
    {
        var graph = OneNode();
        graph.UpdateHover(200, 125);
        int raised = 0;
        graph.HoverChanged += (_, _) => raised++;

        graph.OnMouseLeave();

        Assert.Null(graph.HoveredNode);
        Assert.Null(graph.HoveredEdge);
        Assert.Null(graph.HoveredHandle);
        Assert.Equal(1, raised);
    }

    /// <summary>
    /// Deleting the hovered node (e.g. via <c>Delete</c> with no mouse movement since) must not
    /// leave <see cref="NodeGraph.HoveredNode"/> pointing at a detached object until the next real
    /// mouse move happens to recompute it — a later task hangs toolbar lifetime off hover, so a
    /// stale reference here is a real dangling-reference bug, not just cosmetics.
    /// </summary>
    [Fact]
    public void RemovingTheHoveredNodeClearsHoverAndRaisesOnce()
    {
        var graph = OneNode();
        graph.UpdateHover(150, 125); // over node "a"'s body, away from its handles
        Assert.NotNull(graph.HoveredNode);
        int raised = 0;
        graph.HoverChanged += (_, _) => raised++;

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Null(graph.HoveredNode);
        Assert.Null(graph.HoveredHandle);
        Assert.Equal(1, raised);
    }

    private static readonly FieldInfo CurrentBoxStyleField = typeof(Control).GetField(
        "_currentBoxStyle",
        BindingFlags.NonPublic | BindingFlags.Instance
    )!;

    private static readonly FieldInfo BoxStyleInitializedField = typeof(Control).GetField(
        "_boxStyleInitialized",
        BindingFlags.NonPublic | BindingFlags.Instance
    )!;

    /// <summary>Force a control's cached box style to a value <see cref="GraphNodeHost.ComputeBoxStyle"/>
    /// could never produce, and mark it initialized so the next read does not lazily recompute it.</summary>
    private static void PoisonBoxStyle(Control control)
    {
        CurrentBoxStyleField.SetValue(control, default(BoxStyle));
        BoxStyleInitializedField.SetValue(control, true);
    }

    /// <summary>
    /// Moving the hovered node from one to another must restyle only the previous and the new
    /// host, not sweep every host in the graph the way the selection path's <c>SyncNodeHostStyles</c>
    /// does — with ~200 nodes that sweep is wasted work on a hover-frequency event.
    ///
    /// <see cref="GraphNodeHost.ComputeBoxStyle"/> reads only <c>Node.Selected</c> today (no hover
    /// dependency yet), and <c>Control.InvalidateBoxStyle</c> short-circuits via structural
    /// <c>BoxStyle</c> equality when the recomputed style matches the cached one — so restyling
    /// zero, one, or every host is currently 100% behaviourally identical from any public API: no
    /// style value, event, or paint ever differs. That is precisely the "zero visual payoff" the
    /// review called out, and it means a normal assertion on visible state cannot discriminate
    /// "targeted" from "every host" restyling. Rather than add a call-counting seam to production
    /// code, this test poisons each host's private cached style to a value real computation could
    /// never produce, then checks which hosts' caches got overwritten by the real value: a
    /// restyled host flips back to the real value, an untouched one keeps the poison forever.
    /// </summary>
    [Fact]
    public void HoveringAnotherNodeRestylesOnlyThePreviousAndNewHosts()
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
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "c",
                X = 600f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        var hostA = graph.HostFor(graph.Nodes["a"]!)!;
        var hostB = graph.HostFor(graph.Nodes["b"]!)!;
        var hostC = graph.HostFor(graph.Nodes["c"]!)!;

        graph.UpdateHover(50, 25); // node "a" body centre — establishes the "previous" hover
        PoisonBoxStyle(hostA);
        PoisonBoxStyle(hostB);
        PoisonBoxStyle(hostC);

        graph.UpdateHover(350, 25); // node "b" body centre — the "previous vs new" transition under test

        Assert.NotEqual(default(BoxStyle), (BoxStyle)CurrentBoxStyleField.GetValue(hostA)!); // restyled: was previous
        Assert.NotEqual(default(BoxStyle), (BoxStyle)CurrentBoxStyleField.GetValue(hostB)!); // restyled: is new
        Assert.Equal(default(BoxStyle), (BoxStyle)CurrentBoxStyleField.GetValue(hostC)!); // untouched: never involved
    }
}
