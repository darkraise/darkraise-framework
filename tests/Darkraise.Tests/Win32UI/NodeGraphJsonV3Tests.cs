namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphJsonV3Tests
{
    public NodeGraphJsonV3Tests() => ThemeManager.Initialize();

    private const string VersionTwoDocument = """
        {"version":2,"viewport":{"x":0,"y":0,"zoom":1},
         "nodes":[{"id":"a","type":"default","x":0,"y":0,"width":100,"height":50,"handles":[]},
                  {"id":"b","type":"default","x":200,"y":0,"width":100,"height":50,"parentId":"a","handles":[]}],
         "edges":[{"id":"e","source":"a","target":"b","routing":"Bezier","markerStart":"None","markerEnd":"Arrow","strokeWidth":2}],
         "annotations":[]}
        """;

    private const string VersionOneDocument = """
        {"version":1,"nodes":[{"id":"a","type":"default","x":0,"y":0}],"edges":[]}
        """;

    [Fact]
    public void WritesVersionThree()
    {
        var graph = new NodeGraph();
        Assert.Contains("\"version\":3", graph.ToJson());
    }

    [Theory]
    [InlineData(VersionOneDocument, 1)]
    [InlineData(VersionTwoDocument, 2)]
    public void OlderDocumentsStillLoad(string json, int nodes)
    {
        var graph = new NodeGraph();
        graph.LoadJson(json);
        Assert.Equal(nodes, graph.Nodes.Count);
        Assert.Null(graph.Nodes["a"]!.Shape);
        Assert.Equal(EdgeAttachment.Fixed, graph.Nodes["a"]!.EdgeAttachment);
    }

    [Fact]
    public void ShapeStyleAndDataRoundTrip()
    {
        var graph = new NodeGraph();
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.UmlClass,
            EdgeAttachment = EdgeAttachment.Perimeter,
            Width = 160f,
            Height = 120f,
        };
        node.Style.Fill = new Color(10, 20, 30);
        node.Style.Dash = GraphDash.Custom;
        node.Style.CustomDash = DashStyle.Dash(5f, 2f, 1f);
        node.Style.LabelPlacement = LabelPlacement.Below;
        node.Style.FontSize = 13f;
        node.ShapeData = new GraphShapeData
        {
            Compartments = new[] { new[] { "+ id" }, new[] { "+ Save()" } },
            Stereotype = "entity",
            EventIcon = BpmnEventIcon.Timer,
            TaskMarker = BpmnTaskMarker.User,
        };
        graph.Nodes.Add(node);

        var loaded = new NodeGraph();
        loaded.LoadJson(graph.ToJson());
        var back = loaded.Nodes["s"]!;

        Assert.Equal(GraphShape.UmlClass, back.Shape);
        Assert.Equal(EdgeAttachment.Perimeter, back.EdgeAttachment);
        Assert.Equal(new Color(10, 20, 30), back.Style.Fill);
        Assert.Equal(GraphDash.Custom, back.Style.Dash);
        Assert.Equal(DashStyle.Dash(5f, 2f, 1f), back.Style.CustomDash);
        Assert.Equal(LabelPlacement.Below, back.Style.LabelPlacement);
        Assert.Equal(13f, back.Style.FontSize);
        Assert.Equal(2, back.ShapeData!.Compartments.Count);
        Assert.Equal("+ Save()", back.ShapeData.Compartments[1][0]);
        Assert.Equal("entity", back.ShapeData.Stereotype);
        Assert.Equal(BpmnEventIcon.Timer, back.ShapeData.EventIcon);
        Assert.Equal(BpmnTaskMarker.User, back.ShapeData.TaskMarker);
    }

    [Fact]
    public void EdgeDashCornerRadiusAndWaypointsRoundTrip()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });
        graph.Nodes.Add(new GraphNode { Id = "b" });
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            Dash = GraphDash.Dotted,
            CornerRadius = 12f,
            Routing = GraphEdgeRouting.SmoothStep,
        };
        graph.Edges.Add(edge);
        edge.Waypoints.Add(new GraphPoint(50f, 60f));
        edge.Waypoints.Add(new GraphPoint(70f, 80f));

        var loaded = new NodeGraph();
        loaded.LoadJson(graph.ToJson());
        var back = loaded.Edges["e"]!;

        Assert.Equal(GraphDash.Dotted, back.Dash);
        Assert.Equal(12f, back.CornerRadius);
        Assert.Equal([new GraphPoint(50f, 60f), new GraphPoint(70f, 80f)], back.Waypoints.ToArray());
    }

    [Fact]
    public void AnUnstyledNodeWritesNoStyleKeys()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });
        string json = graph.ToJson();
        Assert.DoesNotContain("\"style\"", json);
        Assert.DoesNotContain("\"shape\"", json);
        Assert.DoesNotContain("\"waypoints\"", json);
    }
}
