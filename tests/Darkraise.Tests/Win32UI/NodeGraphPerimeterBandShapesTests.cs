namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="NodeGraph.InPerimeterBand"/> is a radial test built on <c>IShapeGeometry.PerimeterToward</c>:
/// exact for star-convex shapes, and an accepted approximation on genuinely concave ones such as
/// <see cref="GraphShape.Cloud"/>. <see cref="GraphShape.UmlActor"/> paints a concave stick figure,
/// but <c>UmlActorGeometry</c> overrides only <c>Outline()</c> — its <c>Vertices()</c> and
/// <c>PerimeterToward</c> are inherited from the polygon base and answer from the node's plain
/// bounding box, the same four corners a <c>Rectangle</c> node uses. So the band test on an actor
/// is exact too; the concavity is only in what is painted, never in what the ray test walks.
/// <see cref="NodeGraphPerimeterHoverTests"/> already covers the band on a plain rectangle; this
/// file exercises the actual shape geometries and the actual declared sizes that
/// <c>DiagramDemos.Flowchart()</c> and <c>DiagramDemos.UmlClasses()</c> ship on the
/// <c>DrawIo()</c>/<c>Uml()</c> presets, since those two diagrams are what first puts the
/// approximation in front of a real user on real concave geometry.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphPerimeterBandShapesTests
{
    public NodeGraphPerimeterBandShapesTests() => ThemeManager.Initialize();

    /// <summary>
    /// Shape and size pairs copied verbatim from <c>DiagramDemos.cs</c>: Ellipse from "start",
    /// Diamond from "check", Parallelogram from "input", Document from "backorder" and Cylinder
    /// from "db" in <c>Flowchart()</c>; UmlClass from "order" and UmlActor from "customer" in
    /// <c>UmlClasses()</c>.
    /// </summary>
    public static IEnumerable<object[]> ShapesFromTheDemos()
    {
        yield return new object[] { GraphShape.Ellipse, 120f, 56f };
        yield return new object[] { GraphShape.Diamond, 150f, 90f };
        yield return new object[] { GraphShape.Parallelogram, 150f, 60f };
        yield return new object[] { GraphShape.Document, 150f, 80f };
        yield return new object[] { GraphShape.Cylinder, 100f, 90f };
        yield return new object[] { GraphShape.UmlClass, 180f, 130f };
        yield return new object[] { GraphShape.UmlActor, 40f, 70f };
    }

    /// <summary>
    /// One node of the given shape and size, on <see cref="GraphConnectMode.PerimeterHover"/> at
    /// the framework's default <c>PerimeterHoverBand</c> (8 graph units) — neither demo overrides
    /// it, so this is what a user of either preset actually gets.
    /// </summary>
    private static (NodeGraph Graph, GraphNode Node) OneNode(GraphShape shape, float w, float h)
    {
        var graph = new NodeGraph
        {
            Width = 400,
            Height = 400,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 400));
        graph.Options.Interaction.ConnectMode = GraphConnectMode.PerimeterHover;

        var node = new GraphNode
        {
            Id = "n",
            Shape = shape,
            X = 100f,
            Y = 100f,
            Width = w,
            Height = h,
        };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    /// <summary>
    /// Every shape in <see cref="ShapesFromTheDemos"/> happens to have its topmost boundary point
    /// directly above the node's centre: a flat top edge's midpoint (Document, Parallelogram,
    /// UmlClass, and the UmlActor's bounding box — see <see cref="TheActorsBandIsReachableFromEveryBoundingBoxSideNotJustTheTop"/>
    /// for why its box, not its stick figure, is what this test measures), a single top vertex on
    /// that same vertical line (Diamond), or the tangent point of the major axis (Ellipse, and
    /// Cylinder's sampled cap). So <c>PerimeterToward</c>'s answer straight up from centre sits at
    /// exactly <c>h/2</c> for all seven, regardless of which geometry answered it, and 4 graph units
    /// below that point — the midpoint of the default 8-unit band — has 4 units of clearance from
    /// both edges of the band.
    /// </summary>
    [Theory]
    [MemberData(nameof(ShapesFromTheDemos))]
    public void TheBandIsReachableJustInsideTheTopEdge(GraphShape shape, float w, float h)
    {
        var (graph, node) = OneNode(shape, w, h);

        var affordance = graph.ConnectAffordanceAt(node, node.X + w / 2f, node.Y + 4f);

        Assert.NotNull(affordance);
    }

    [Theory]
    [MemberData(nameof(ShapesFromTheDemos))]
    public void TheCentreStillDragsRatherThanConnecting(GraphShape shape, float w, float h)
    {
        var (graph, node) = OneNode(shape, w, h);

        var affordance = graph.ConnectAffordanceAt(node, node.X + w / 2f, node.Y + h / 2f);

        Assert.Null(affordance);
    }

    /// <summary>
    /// <see cref="GraphShape.UmlActor"/> paints a stick figure, but its geometry's own doc comment
    /// says <c>PerimeterToward</c> answers from the node's plain bounding box — "the perimeter is
    /// its bounding box so edges attach around the figure" — the same vertices a <c>Rectangle</c>
    /// node would use. So the design note calling the actor a concave shape describes the figure as
    /// painted, not the geometry <see cref="NodeGraph.InPerimeterBand"/> actually walks: on this
    /// shape the radial band is exact, not approximated, because the geometry behind it was never
    /// concave to begin with. This pins that finding by checking all four bounding-box sides,
    /// including the narrower left/right pair — at 40 wide the actor's horizontal core
    /// (<c>w/2 − band</c> = 12) is the tightest of any node in either demo, so if the approximation
    /// broke down anywhere on this shape, a press 4 units in from the left or right edge is where
    /// it would show up first. Each side failing on its own (rather than all four together) would
    /// mean the bounding-box story is wrong for that direction specifically.
    /// </summary>
    [Fact]
    public void TheActorsBandIsReachableFromEveryBoundingBoxSideNotJustTheTop()
    {
        const float W = 40f;
        const float H = 70f;
        var (graph, node) = OneNode(GraphShape.UmlActor, W, H);

        Assert.NotNull(graph.ConnectAffordanceAt(node, node.X + W / 2f, node.Y + 4f)); // top
        Assert.NotNull(graph.ConnectAffordanceAt(node, node.X + W / 2f, node.Y + H - 4f)); // bottom
        Assert.NotNull(graph.ConnectAffordanceAt(node, node.X + 4f, node.Y + H / 2f)); // left
        Assert.NotNull(graph.ConnectAffordanceAt(node, node.X + W - 4f, node.Y + H / 2f)); // right
    }

    /// <summary>
    /// The starship is the one shape here whose outline is genuinely non-convex — swept fins and a
    /// notched tail — so it is worth pinning that the registry resolves it and that its outline
    /// stays inside its own box on every compass direction. A vertex escaping the box would paint
    /// over neighbouring nodes.
    /// </summary>
    [Fact]
    public void TheStarshipOutlineStaysInsideItsBox()
    {
        var geometry = ShapeGeometryRegistry.For(GraphShape.Starship);
        Assert.IsType<StarshipGeometry>(geometry);

        const float W = 150f;
        const float H = 70f;
        foreach (
            var toward in new[]
            {
                new GraphPoint(W * 2f, H / 2f),
                new GraphPoint(-W, H / 2f),
                new GraphPoint(W / 2f, -H),
                new GraphPoint(W / 2f, H * 2f),
            }
        )
        {
            var point = geometry.PerimeterToward(W, H, toward);
            Assert.InRange(point.X, 0f, W);
            Assert.InRange(point.Y, 0f, H);
        }
    }

    /// <summary>Its label sits in the hull; the fins and the tapered nose have no room for text.</summary>
    [Fact]
    public void TheStarshipLabelSitsInsideItsHull()
    {
        var label = ShapeGeometryRegistry.For(GraphShape.Starship).LabelRect(150f, 70f, LabelPlacement.Inside);

        Assert.True(label.X > 0f && label.Y > 0f, "the label must be inset from the bounding box");
        Assert.True(label.X + label.Width < 150f, "the label must not reach the nose");
    }
}
