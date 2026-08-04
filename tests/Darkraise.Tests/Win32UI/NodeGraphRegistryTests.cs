namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphRegistryTests
{
    public NodeGraphRegistryTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    [Fact]
    public void BuiltInTypes_AreRegisteredOutOfTheBox()
    {
        var graph = Canvas();

        graph.Nodes.Add(new GraphNode { Id = "a", Type = "default" });
        graph.Nodes.Add(new GraphNode { Id = "b", Type = "input" });
        graph.Nodes.Add(new GraphNode { Id = "c", Type = "output" });

        Assert.NotEmpty(graph.HostFor(graph.Nodes["a"]!)!.Children);
        Assert.NotEmpty(graph.HostFor(graph.Nodes["b"]!)!.Children);
        Assert.NotEmpty(graph.HostFor(graph.Nodes["c"]!)!.Children);
    }

    [Fact]
    public void DefaultType_GetsATargetLeftAndASourceRightHandle()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a" };

        graph.Nodes.Add(node);

        Assert.Equal(2, node.Handles.Count);
        Assert.Contains(node.Handles, h => h.Kind == HandleKind.Target && h.Side == HandleSide.Left);
        Assert.Contains(node.Handles, h => h.Kind == HandleKind.Source && h.Side == HandleSide.Right);
    }

    [Fact]
    public void InputType_GetsOnlyASourceHandle()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", Type = "input" };

        graph.Nodes.Add(node);

        Assert.Single(node.Handles);
        Assert.Equal(HandleKind.Source, node.Handles[0].Kind);
    }

    [Fact]
    public void OutputType_GetsOnlyATargetHandle()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", Type = "output" };

        graph.Nodes.Add(node);

        Assert.Single(node.Handles);
        Assert.Equal(HandleKind.Target, node.Handles[0].Kind);
    }

    [Fact]
    public void ExplicitHandles_SuppressTheRegistrationDefaults()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a" };
        node.Handles.Add(
            new GraphHandle
            {
                Id = "only",
                Kind = HandleKind.Source,
                Side = HandleSide.Bottom,
            }
        );

        graph.Nodes.Add(node);

        Assert.Single(node.Handles);
        Assert.Equal("only", node.Handles[0].Id);
    }

    [Fact]
    public void CustomType_BuildsItsContentThroughTheRegisteredFactory()
    {
        var graph = Canvas();
        int built = 0;
        graph.RegisterNodeType(
            "decision",
            node =>
            {
                built++;
                return View.Label(node.Label ?? "?").Build();
            }
        );

        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Type = "decision",
                Label = "Approve?",
            }
        );

        Assert.Equal(1, built);
        Assert.Single(graph.HostFor(graph.Nodes["a"]!)!.Children);
    }

    [Fact]
    public void CustomType_AppliesItsDefaultHandles()
    {
        var graph = Canvas();
        graph.RegisterNodeType(
            "decision",
            _ => View.Label("x").Build(),
            [new GraphHandle { Kind = HandleKind.Target, Side = HandleSide.Top }]
        );
        var node = new GraphNode { Id = "a", Type = "decision" };

        graph.Nodes.Add(node);

        Assert.Single(node.Handles);
        Assert.Equal(HandleSide.Top, node.Handles[0].Side);
    }

    [Fact]
    public void UnknownType_FallsBackToTheDefaultTemplate()
    {
        var graph = Canvas();

        graph.Nodes.Add(new GraphNode { Id = "a", Type = "nope" });

        Assert.NotEmpty(graph.HostFor(graph.Nodes["a"]!)!.Children);
    }

    [Fact]
    public void ContentIsBuiltOnceAndSurvivesAViewportChange()
    {
        var graph = Canvas();
        int built = 0;
        graph.RegisterNodeType(
            "counted",
            _ =>
            {
                built++;
                return View.Label("x").Build();
            }
        );
        graph.Nodes.Add(new GraphNode { Id = "a", Type = "counted" });

        graph.SetViewport(new GraphViewport(10f, 10f, 2f));
        graph.SetViewport(new GraphViewport(20f, 20f, 3f));

        Assert.Equal(1, built);
    }

    [Fact]
    public void AutoSizedNode_TakesItsMeasuredContentSize()
    {
        var graph = Canvas();
        graph.RegisterNodeType(
            "sized",
            _ => new Panel
            {
                Width = 140,
                Height = 70,
                IsVisualNode = true,
            }
        );

        var node = new GraphNode { Id = "a", Type = "sized" };
        graph.Nodes.Add(node);

        Assert.True(node.MeasuredWidth > 0f);
        Assert.True(node.MeasuredHeight > 0f);
        Assert.Equal(node.MeasuredWidth, node.EffectiveWidthForTests, 3);
    }

    /// <summary>
    /// Discriminates the <c>SyncBounds</c> guard in <c>GraphNodeHost</c> that re-arranges children
    /// when the logical size changes. <c>host.Add(content)</c> lays the content out at the host's
    /// 0x0 pre-materialisation size; only the guard's own <c>PerformLayout()</c> call, triggered by
    /// <c>SyncBounds</c> observing the size grow from 0 to the measured size, corrects it. Without
    /// that guard the content would stay pinned at 0x0 forever, and every other test in this file
    /// still passes because none of them inspect the content control's own arranged bounds.
    /// </summary>
    [Fact]
    public void AutoSizedNode_ArrangesContentAtMeasuredSizeWithoutManualLayout()
    {
        var graph = Canvas();
        graph.RegisterNodeType(
            "sized",
            _ => new Panel
            {
                Width = 140,
                Height = 70,
                IsVisualNode = true,
            }
        );

        var node = new GraphNode { Id = "a", Type = "sized" };
        graph.Nodes.Add(node);

        var content = graph.HostFor(node)!.Children[0];

        Assert.Equal(140, content.Width);
        Assert.Equal(70, content.Height);
    }
}
