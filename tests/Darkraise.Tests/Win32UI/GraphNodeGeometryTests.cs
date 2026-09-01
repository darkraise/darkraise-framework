namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Xunit;

public class GraphNodeGeometryTests
{
    /// <summary>Answers the left edge whatever it is asked, so a test can tell it apart from every
    /// registry geometry without depending on their maths.</summary>
    private sealed class LeftEdgeGeometry : IShapeGeometry
    {
        public void Outline(IPathBuilder path, float w, float h, float cornerRadius) { }

        public GraphPoint PerimeterToward(float w, float h, GraphPoint target) => new(0f, h / 2f);

        public ShapeRect LabelRect(float w, float h, LabelPlacement placement) => new(0f, 0f, w, h);

        public ShapeRect DefaultSize => new(0f, 0f, 40f, 40f);
    }

    [Fact]
    public void ResolvedGeometry_falls_back_to_the_shape_when_no_geometry_is_set()
    {
        var node = new GraphNode
        {
            Shape = GraphShape.Ellipse,
            Width = 100,
            Height = 100,
        };

        Assert.Same(ShapeGeometryRegistry.For(GraphShape.Ellipse), node.ResolvedGeometry);
    }

    [Fact]
    public void ResolvedGeometry_falls_back_to_the_rectangle_when_neither_is_set()
    {
        var node = new GraphNode { Width = 100, Height = 100 };

        Assert.Same(ShapeGeometryRegistry.For(GraphShape.Rectangle), node.ResolvedGeometry);
    }

    [Fact]
    public void ResolvedGeometry_prefers_custom_geometry_over_the_shape()
    {
        var custom = new LeftEdgeGeometry();
        var node = new GraphNode
        {
            Shape = GraphShape.Ellipse,
            Geometry = custom,
            Width = 100,
            Height = 100,
        };

        Assert.Same(custom, node.ResolvedGeometry);

        var point = node.ResolvedGeometry.PerimeterToward(100f, 100f, new GraphPoint(200f, 50f));
        Assert.Equal(0f, point.X);
        Assert.Equal(50f, point.Y);
    }

    [Fact]
    public void Clearing_the_geometry_returns_the_node_to_its_shape()
    {
        var node = new GraphNode
        {
            Shape = GraphShape.Diamond,
            Geometry = new LeftEdgeGeometry(),
            Width = 100,
            Height = 100,
        };

        node.Geometry = null;

        Assert.Same(ShapeGeometryRegistry.For(GraphShape.Diamond), node.ResolvedGeometry);
    }
}
