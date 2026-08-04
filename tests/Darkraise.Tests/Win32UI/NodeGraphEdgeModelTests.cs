namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphEdgeModelTests
{
    [Fact]
    public void Edge_GetsAUniqueIdAndBezierRoutingByDefault()
    {
        var edge = new GraphEdge { SourceId = "a", TargetId = "b" };

        Assert.False(string.IsNullOrWhiteSpace(edge.Id));
        Assert.Equal(GraphEdgeRouting.Bezier, edge.Routing);
        Assert.Equal(2f, edge.StrokeWidth, 4);
        Assert.True(edge.Deletable);
        Assert.False(edge.Selected);
        Assert.False(edge.Animated);
        Assert.Null(edge.Stroke);
        Assert.Null(edge.SourceHandleId);
        Assert.Null(edge.TargetHandleId);
    }

    [Fact]
    public void Edge_CarriesExplicitEndpointsAndHandles()
    {
        var edge = new GraphEdge
        {
            Id = "e1",
            SourceId = "a",
            SourceHandleId = "out",
            TargetId = "b",
            TargetHandleId = "in",
            Routing = GraphEdgeRouting.SmoothStep,
        };

        Assert.Equal("e1", edge.Id);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("out", edge.SourceHandleId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("in", edge.TargetHandleId);
        Assert.Equal(GraphEdgeRouting.SmoothStep, edge.Routing);
    }

    [Fact]
    public void Connection_IsAValueTypeWithStructuralEquality()
    {
        var one = new GraphConnection("a", "out", "b", "in");
        var two = new GraphConnection("a", "out", "b", "in");

        Assert.Equal(one, two);
        Assert.NotEqual(one, new GraphConnection("a", "out", "c", "in"));
    }
}
