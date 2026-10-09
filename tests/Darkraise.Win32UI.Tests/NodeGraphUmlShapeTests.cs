namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphUmlShapeTests
{
    public NodeGraphUmlShapeTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphNode Node) Node(GraphShape shape)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var node = new GraphNode
        {
            Id = "u",
            Type = "shape",
            Shape = shape,
            Label = "Order",
            X = 50f,
            Y = 50f,
            Width = 160f,
            Height = 120f,
        };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    private static RecordingDrawingContext Paint(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    [Fact]
    public void AClassPaintsItsCompartmentLinesAndText()
    {
        var (graph, node) = Node(GraphShape.UmlClass);
        node.ShapeData = new GraphShapeData
        {
            Compartments = new[] { new[] { "+ id: int", "+ total: decimal" }, new[] { "+ Submit()" } },
        };

        var ctx = Paint(graph);

        Assert.Contains(ctx.Texts, t => t.Text == "+ id: int");
        Assert.Contains(ctx.Texts, t => t.Text == "+ Submit()");
        // Two divider lines: below the name, and between the compartments.
        Assert.True(ctx.Rects.Count(r => r.Op == "DrawLine" && MathF.Abs(r.W - 160f) < 1f) >= 2);
    }

    [Fact]
    public void AnInterfacePaintsItsStereotypeAboveTheName()
    {
        var (graph, _) = Node(GraphShape.UmlInterface);
        var ctx = Paint(graph);

        var stereotype = Assert.Single(ctx.Texts, t => t.Text == "«interface»");
        var name = Assert.Single(ctx.Texts, t => t.Text == "Order");
        Assert.True(stereotype.Y < name.Y);
    }

    [Fact]
    public void AnActorLabelsBelowByDefault()
    {
        var (graph, _) = Node(GraphShape.UmlActor);
        var ctx = Paint(graph);

        var name = Assert.Single(ctx.Texts, t => t.Text == "Order");
        Assert.True(name.Y >= 170f);
    }

    [Theory]
    [InlineData(GraphShape.UmlClass)]
    [InlineData(GraphShape.UmlInterface)]
    [InlineData(GraphShape.UmlPackage)]
    [InlineData(GraphShape.UmlComponent)]
    [InlineData(GraphShape.UmlActor)]
    [InlineData(GraphShape.UmlUseCase)]
    [InlineData(GraphShape.UmlNote)]
    public void EveryUmlShapeHasAPerimeterInsideItsBox(GraphShape shape)
    {
        var g = ShapeGeometryRegistry.For(shape);
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.PI / 4f;
            var p = g.PerimeterToward(160f, 120f, new GraphPoint(80f + MathF.Cos(a) * 1000f, 60f + MathF.Sin(a) * 1000f));
            Assert.InRange(p.X, -0.5f, 160.5f);
            Assert.InRange(p.Y, -0.5f, 120.5f);
        }
    }
}
