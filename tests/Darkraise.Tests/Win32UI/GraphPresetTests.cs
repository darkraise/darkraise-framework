namespace Darkraise.Tests.Win32UI;

using System.Linq;
using System.Reflection;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphPresetTests
{
    public GraphPresetTests() => ThemeManager.Initialize();

    [Fact]
    public void N8nIsFixedPortsBezierLinksAndANameBeneathTheBox()
    {
        var options = GraphOptions.N8n();

        Assert.Equal(GraphConnectMode.Ports, options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Bezier, options.Edges.Routing);
        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Below, options.Nodes.LabelPlacement);
        Assert.False(options.Nodes.LabelInFootprint);
        Assert.Equal(GraphHandleVisibility.Always, options.Nodes.HandleVisibility);
        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(16, 16), options.Viewport.SnapGrid);
    }

    [Fact]
    public void DrawIoConnectsFromTheOutlineAndRoutesWithRightAngles()
    {
        var options = GraphOptions.DrawIo();

        Assert.Equal(GraphConnectMode.PerimeterHover, options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Step, options.Edges.Routing);
        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
        Assert.False(options.Nodes.LabelInFootprint);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(10, 10), options.Viewport.SnapGrid);
        Assert.True(options.Interaction.AlignmentGuides);
    }

    [Fact]
    public void UmlMatchesDrawIoOnACoarserGridWithoutItsAlignmentGuides()
    {
        var options = GraphOptions.Uml();
        var untouched = new GraphOptions();

        Assert.Equal(GraphConnectMode.PerimeterHover, options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Step, options.Edges.Routing);
        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(15, 15), options.Viewport.SnapGrid);
        Assert.Equal(untouched.Interaction.AlignmentGuides, options.Interaction.AlignmentGuides);
    }

    [Fact]
    public void RScriptConnectsFromTheCentreAndLeavesTheGridOff()
    {
        var options = GraphOptions.RScript();

        Assert.Equal(GraphConnectMode.Center, options.Interaction.ConnectMode);
        Assert.True(options.Nodes.LabelInFootprint);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.False(options.Viewport.SnapToGrid);
    }

    /// <summary>
    /// The script canvas paints its own cards, its own labels and its own link style, so a preset
    /// that wrote them would override the app rather than configure it. Compared against a fresh
    /// instance rather than a hardcoded value: what matters is that the preset does not touch these,
    /// not what the framework's own default happens to be.
    /// </summary>
    [Fact]
    public void RScriptLeavesWhatTheAppOwnsAlone()
    {
        var options = GraphOptions.RScript();
        var untouched = new GraphOptions();

        Assert.Equal(untouched.Edges.Routing, options.Edges.Routing);
        Assert.Equal(untouched.Nodes.Chrome, options.Nodes.Chrome);
        Assert.Equal(untouched.Nodes.LabelPlacement, options.Nodes.LabelPlacement);
        Assert.Equal(untouched.Chrome.Background, options.Chrome.Background);
    }

    [Fact]
    public void RScriptSizesItsCentreDiscForASmallSquareCard()
    {
        Assert.Equal(8f, GraphOptions.RScript().Interaction.CenterGripRadius, 3);
    }

    /// <summary>
    /// A script card is 36 units square. The disc has to be small enough that the body around it is
    /// still a target — dragging a card is how a script's objects are positioned, and position is
    /// compiled semantics on that canvas.
    /// </summary>
    [Fact]
    public void TheRScriptDiscArmsAConnectionFromASquareCardsCentre()
    {
        var graph = SquareCardCanvas();
        var node = graph.Nodes["s"]!;

        // The centre of a 36-unit card at (100, 100).
        graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 18, 18);

        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void TheRScriptDiscStillLeavesASquareCardAMarginToDragBy()
    {
        var graph = SquareCardCanvas();
        var node = graph.Nodes["s"]!;

        // Eleven units in from the top-left corner along the diagonal is 9.90 units from the
        // centre — 1.90 above the eight-unit disc and 2.10 below the framework's twelve-unit
        // default, nearly centred in the band that actually discriminates the preset's radius
        // rather than merely landing in the much larger margin the corner itself provides. Still
        // 13.04 units from the six-unit hit circles of the left and top ports, and 15.56 units
        // from the corner resize grip (which in any case only exists on a selected node, and this
        // one is not).
        graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 11, 11);

        Assert.Equal(NodeGraph.InteractionMode.PressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void EachCallReturnsAnIndependentInstance()
    {
        var first = GraphOptions.N8n();
        var second = GraphOptions.N8n();

        first.Viewport.SnapToGrid = false;

        Assert.True(second.Viewport.SnapToGrid);
    }

    /// <summary>
    /// Not a test of the builder — <c>.Perimeter()</c> writing <see cref="EdgeAttachment.Perimeter"/>
    /// is proven the line before this reads it back. What this guards is a preset: none of them may
    /// introduce a graph-wide attachment default, because that would run after node construction and
    /// silently overwrite what the node itself asked for. If a future preset adds one, this is where
    /// it shows up.
    /// </summary>
    [Fact]
    public void NoPresetOverwritesANodesOwnPerimeterAttachmentWithAGraphDefault()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        graph.Options = GraphOptions.DrawIo();
        var node = new GraphNode
        {
            Id = "d",
            Type = "shape",
            X = 40f,
            Y = 40f,
            Width = 100f,
            Height = 60f,
        }
            .Shape(GraphShape.Diamond)
            .Perimeter();
        graph.Nodes.Add(node);

        Assert.Equal(EdgeAttachment.Perimeter, node.EdgeAttachment);
    }

    /// <summary>
    /// Every documented factory still exists, still runs to completion without throwing, and the
    /// instance it returns is the exact one a live graph stores when assigned to <c>Options</c> —
    /// not a defensive copy or a coerced replacement. It does not re-prove the group invariants
    /// themselves: those are already enforced by property-setter guards
    /// (<c>ThrowIfNotDrawable</c>, <c>ValidateZoomRange</c>) that run inside the factory before the
    /// value ever reaches a graph, and no preset writes these fields anyway.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryPreset))]
    public void EveryPresetProducesAnInstanceALiveGraphAccepts(string name)
    {
        var factory = typeof(GraphOptions).GetMethod(name, BindingFlags.Public | BindingFlags.Static)!;
        var options = (GraphOptions)factory.Invoke(null, null)!;
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));

        graph.Options = options;

        Assert.Same(options, graph.Options);
        Assert.True(graph.Options.Viewport.MinZoom > 0f);
        Assert.True(graph.Options.Viewport.MaxZoom >= graph.Options.Viewport.MinZoom);
        Assert.True(graph.Options.Interaction.CenterGripRadius > 0f);
        Assert.True(graph.Options.Interaction.PerimeterHoverBand > 0f);
    }

    public static TheoryData<string> EveryPreset() => new() { "N8n", "DrawIo", "Uml", "RScript" };

    /// <summary>
    /// The four factories the spec ships, by name. A fifth appearing without a documented row — or
    /// one of these quietly disappearing — is a spec change, and this is where it shows up.
    /// </summary>
    [Fact]
    public void TheShippedPresetsAreExactlyTheFourTheSpecNames()
    {
        var factories = typeof(GraphOptions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.ReturnType == typeof(GraphOptions) && m.GetParameters().Length == 0)
            .Select(m => m.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(new[] { "DrawIo", "N8n", "RScript", "Uml" }, factories);
    }

    /// <summary>A 36-unit square card under the RScript preset, at graph (100, 100), zoom 1.</summary>
    private static NodeGraph SquareCardCanvas()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        graph.SetDragThresholdForTests(2, 2);
        graph.Options = GraphOptions.RScript();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "s",
                X = 100f,
                Y = 100f,
                Width = 36f,
                Height = 36f,
            }
        );
        return graph;
    }
}
