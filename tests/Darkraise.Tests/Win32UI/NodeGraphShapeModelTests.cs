namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphShapeModelTests
{
    public NodeGraphShapeModelTests() => ThemeManager.Initialize();

    [Fact]
    public void StyleNotifiesOnEveryFieldChange()
    {
        var style = new GraphNodeStyle();
        int changes = 0;
        style.Changed = () => changes++;

        style.Fill = new Color(1, 2, 3);
        style.Stroke = new Color(4, 5, 6);
        style.StrokeWidth = 3f;
        style.Dash = GraphDash.Dashed;
        style.CustomDash = DashStyle.Dash(2f, 2f);
        style.CornerRadius = 8f;
        style.TextColor = new Color(7, 8, 9);
        style.FontSize = 14f;
        style.LabelPlacement = LabelPlacement.Below;

        Assert.Equal(9, changes);
    }

    [Fact]
    public void StyleDoesNotNotifyForANoOpWrite()
    {
        var style = new GraphNodeStyle { Fill = new Color(1, 2, 3) };
        int changes = 0;
        style.Changed = () => changes++;

        style.Fill = new Color(1, 2, 3);
        style.Dash = GraphDash.Solid;

        Assert.Equal(0, changes);
    }

    [Fact]
    public void ShapeDataNotifiesAndCopiesCompartments()
    {
        var data = new GraphShapeData();
        int changes = 0;
        data.Changed = () => changes++;
        var source = new List<IReadOnlyList<string>> { new[] { "+ name: string" }, new[] { "+ Save()" } };

        data.Compartments = source;
        source.Clear();

        Assert.Equal(2, data.Compartments.Count);
        Assert.Equal(1, changes);
    }

    [Theory]
    [InlineData(GraphDash.Solid, true)]
    [InlineData(GraphDash.Dashed, false)]
    [InlineData(GraphDash.Dotted, false)]
    public void ResolveMapsTheNamedDashes(GraphDash dash, bool solid)
    {
        var resolved = GraphDashStyles.Resolve(dash, null);
        Assert.Equal(solid, resolved.Equals(DashStyle.Solid));
    }

    [Fact]
    public void ResolveUsesTheCustomPatternOnlyForCustom()
    {
        var custom = DashStyle.Dash(9f, 1f);
        Assert.Equal(custom, GraphDashStyles.Resolve(GraphDash.Custom, custom));
        Assert.Equal(DashStyle.Solid, GraphDashStyles.Resolve(GraphDash.Custom, null));
        Assert.NotEqual(custom, GraphDashStyles.Resolve(GraphDash.Dashed, custom));
    }

    [Fact]
    public void TheShapeEnumCarriesAllThreeSets()
    {
        var names = Enum.GetNames<GraphShape>();
        Assert.Contains("StickyNote", names);
        Assert.Contains("UmlClass", names);
        Assert.Contains("BpmnLane", names);
        Assert.Contains("Starship", names);

        // A deliberate tripwire: every member needs a geometry in ShapeGeometryRegistry, and one
        // added without it falls back to a rectangle silently. Bump this only alongside that entry.
        Assert.Equal(33, names.Length);
    }

    [Fact]
    public void ANodeStartsWithNoShapeAndAnEmptyStyle()
    {
        var node = new GraphNode();
        Assert.Null(node.Shape);
        Assert.NotNull(node.Style);
        Assert.Null(node.ShapeData);
        Assert.Equal(EdgeAttachment.Fixed, node.EdgeAttachment);
    }

    [Fact]
    public void ShapeAndStyleChangesReachTheOwningGraph()
    {
        var graph = new NodeGraph();
        var node = new GraphNode { Id = "a" };
        graph.Nodes.Add(node);
        int before = graph.RestyleCountForTests;

        node.Shape = GraphShape.Ellipse;
        node.Style.Fill = new Color(1, 2, 3);
        node.ShapeData = new GraphShapeData();
        node.ShapeData.Stereotype = "entity";
        node.EdgeAttachment = EdgeAttachment.Perimeter;

        Assert.Equal(before + 5, graph.RestyleCountForTests);
    }

    [Fact]
    public void AShapeChangeEvictsIncidentEdgeGeometry()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 600));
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
        _ = graph.PathFor(graph.Edges["e"]!);
        int rebuilds = graph.EdgeGeometryRebuildCountForTests;

        graph.Nodes["a"]!.EdgeAttachment = EdgeAttachment.Perimeter;
        _ = graph.PathFor(graph.Edges["e"]!);

        Assert.Equal(rebuilds + 1, graph.EdgeGeometryRebuildCountForTests);
    }
}
