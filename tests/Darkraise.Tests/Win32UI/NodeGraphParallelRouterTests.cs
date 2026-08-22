namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphParallelRouterTests
{
    private static EdgeRouteContext Horizontal() =>
        new(new GraphPoint(0f, 0f), HandleSide.Right, new GraphPoint(200f, 0f), HandleSide.Left);

    /// <summary>Evaluate the single cubic a bowed path is made of, at the parameter t.</summary>
    private static GraphPoint CubicAt(EdgePath path, float t)
    {
        var start = path.Segments[0].To;
        var cubic = path.Segments[1];
        float u = 1f - t;
        float a = u * u * u,
            b = 3f * u * u * t,
            c = 3f * u * t * t,
            d = t * t * t;
        return new GraphPoint(
            a * start.X + b * cubic.Control1.X + c * cubic.Control2.X + d * cubic.To.X,
            a * start.Y + b * cubic.Control1.Y + c * cubic.Control2.Y + d * cubic.To.Y
        );
    }

    /// <summary>
    /// Zero separation is the first edge of a parallel set, and it must look exactly like an edge
    /// that was never bowed — otherwise adding a second link between two nodes would visibly move
    /// the first one.
    /// </summary>
    [Fact]
    public void ZeroSeparationReturnsTheInnerPathUnchanged()
    {
        var context = Horizontal();
        var expected = BezierEdgeRouter.Instance.Route(context);
        var actual = new ParallelEdgeRouter(BezierEdgeRouter.Instance, 0f).Route(context);

        Assert.Equal(expected.Segments.Count, actual.Segments.Count);
        for (int i = 0; i < expected.Segments.Count; i++)
            Assert.Equal(expected.Segments[i], actual.Segments[i]);
    }

    [Fact]
    public void ABowedEdgeStillStartsAndEndsAtTheHandles()
    {
        var path = new ParallelEdgeRouter(BezierEdgeRouter.Instance, 24f).Route(Horizontal());

        Assert.Equal(0f, path.Segments[0].To.X, 3);
        Assert.Equal(0f, path.Segments[0].To.Y, 3);
        Assert.Equal(200f, path.Segments[^1].To.X, 3);
        Assert.Equal(0f, path.Segments[^1].To.Y, 3);
    }

    /// <summary>
    /// The separation is a promise about the visible gap at the middle of the edge, not about the
    /// control points. Displacing both controls of a cubic by d moves its midpoint by 3/4 d, so a
    /// router that displaced the controls by the separation itself would under-separate by a
    /// quarter — enough that two links at a small separation still overlap.
    /// </summary>
    [Fact]
    public void TheMidpointIsSeparatedByExactlyTheRequestedAmount()
    {
        var path = new ParallelEdgeRouter(BezierEdgeRouter.Instance, 24f).Route(Horizontal());

        var middle = CubicAt(path, 0.5f);

        // Sign convention: the normal is (-dy, dx) / length, so for a left-to-right chord it points
        // towards +Y — down the screen. A positive separation therefore bows downwards. Nothing
        // depends on which way is "first", only that opposite signs give opposite sides, but the
        // convention is pinned here because the other tests pass under either sign.
        Assert.Equal(100f, middle.X, 3);
        Assert.Equal(24f, middle.Y, 3);
    }

    [Fact]
    public void OppositeSeparationsBowToOppositeSides()
    {
        var up = new ParallelEdgeRouter(BezierEdgeRouter.Instance, 24f).Route(Horizontal());
        var down = new ParallelEdgeRouter(BezierEdgeRouter.Instance, -24f).Route(Horizontal());

        Assert.Equal(-CubicAt(up, 0.5f).Y, CubicAt(down, 0.5f).Y, 3);
    }

    [Fact]
    public void TheLabelAnchorMovesWithTheBow()
    {
        var straight = new ParallelEdgeRouter(BezierEdgeRouter.Instance, 0f).Route(Horizontal());
        var bowed = new ParallelEdgeRouter(BezierEdgeRouter.Instance, 24f).Route(Horizontal());

        Assert.NotEqual(straight.LabelAnchor.Y, bowed.LabelAnchor.Y, 3);
    }

    /// <summary>
    /// Coincident endpoints give no chord to take a perpendicular from. The inner router has
    /// already produced whatever it does for that case, and dividing by a zero length would put
    /// NaN into the path — which paints nothing and hit-tests as a miss, with no error anywhere.
    /// </summary>
    [Fact]
    public void CoincidentEndpointsFallBackToTheInnerPath()
    {
        var context = new EdgeRouteContext(new GraphPoint(10f, 10f), HandleSide.Right, new GraphPoint(10f, 10f), HandleSide.Left);

        var path = new ParallelEdgeRouter(BezierEdgeRouter.Instance, 24f).Route(context);

        foreach (var segment in path.Segments)
        {
            Assert.False(float.IsNaN(segment.To.X));
            Assert.False(float.IsNaN(segment.To.Y));
        }
    }
}

[Collection("ThemeManager")]
public class NodeGraphParallelRouterIntegrationTests
{
    public NodeGraphParallelRouterIntegrationTests() => Darkraise.Win32UI.Theming.ThemeManager.Initialize();

    [Fact]
    public void AnEdgeAssignedTheRouterIsRoutedByIt()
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
                Width = 80f,
                Height = 40f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Width = 80f,
                Height = 40f,
            }
        );
        var straight = new GraphEdge
        {
            Id = "e1",
            SourceId = "a",
            TargetId = "b",
        };
        var bowed = new GraphEdge
        {
            Id = "e2",
            SourceId = "a",
            TargetId = "b",
            CustomRouter = new ParallelEdgeRouter(BezierEdgeRouter.Instance, 30f),
        };
        graph.Edges.Add(straight);
        graph.Edges.Add(bowed);

        var straightPoints = graph.PolylineFor(straight);
        var bowedPoints = graph.PolylineFor(bowed);

        Assert.NotEqual(straightPoints[straightPoints.Count / 2].Y, bowedPoints[bowedPoints.Count / 2].Y, 3);
    }
}
