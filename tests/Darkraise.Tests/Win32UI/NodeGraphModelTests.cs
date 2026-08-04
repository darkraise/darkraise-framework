namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphModelTests
{
    [Fact]
    public void Node_GetsAUniqueIdWhenNoneSupplied()
    {
        var a = new GraphNode();
        var b = new GraphNode();

        Assert.False(string.IsNullOrWhiteSpace(a.Id));
        Assert.NotEqual(a.Id, b.Id);
    }

    [Fact]
    public void Node_HonoursAnExplicitId()
    {
        Assert.Equal("start", new GraphNode { Id = "start" }.Id);
    }

    [Fact]
    public void Node_DefaultsToTheDefaultTypeAndPermissiveFlags()
    {
        var node = new GraphNode();

        Assert.Equal("default", node.Type);
        Assert.True(node.Draggable);
        Assert.True(node.Selectable);
        Assert.True(node.Connectable);
        Assert.True(node.Deletable);
        Assert.True(node.Visible);
        Assert.False(node.Selected);
        Assert.Null(node.Width);
        Assert.Null(node.Height);
    }

    [Fact]
    public void SetPosition_MovesBothAxesAtOnce()
    {
        var node = new GraphNode();

        node.SetPosition(12.5f, -3.25f);

        Assert.Equal(12.5f, node.X, 4);
        Assert.Equal(-3.25f, node.Y, 4);
    }

    [Fact]
    public void Node_StartsWithNoHandles()
    {
        Assert.Empty(new GraphNode().Handles);
    }

    [Fact]
    public void Handle_DefaultsToACentredConnectableRightSource()
    {
        var handle = new GraphHandle();

        Assert.Equal(HandleKind.Source, handle.Kind);
        Assert.Equal(HandleSide.Right, handle.Side);
        Assert.Equal(0.5f, handle.Alignment, 4);
        Assert.True(handle.Connectable);
        Assert.False(string.IsNullOrWhiteSpace(handle.Id));
    }

    [Fact]
    public void Handle_HonoursExplicitPlacement()
    {
        var handle = new GraphHandle
        {
            Id = "in",
            Kind = HandleKind.Target,
            Side = HandleSide.Left,
            Alignment = 0.25f,
            Offset = new GraphPoint(2f, -1f),
        };

        Assert.Equal("in", handle.Id);
        Assert.Equal(HandleKind.Target, handle.Kind);
        Assert.Equal(HandleSide.Left, handle.Side);
        Assert.Equal(0.25f, handle.Alignment, 4);
        Assert.Equal(new GraphPoint(2f, -1f), handle.Offset);
    }
}
