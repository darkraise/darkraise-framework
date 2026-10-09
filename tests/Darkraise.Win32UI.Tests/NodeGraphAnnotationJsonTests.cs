namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphAnnotationJsonTests
{
    public NodeGraphAnnotationJsonTests() => ThemeManager.Initialize();

    private static NodeGraph Graph()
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

    private static GraphNode Node(string id, float x = 0f) =>
        new()
        {
            Id = id,
            X = x,
            Width = 80f,
            Height = 40f,
        };

    [Fact]
    public void AttachmentSurvivesARoundTrip()
    {
        var source = Graph();
        source.Nodes.Add(Node("root"));
        source.Nodes.Add(Node("child", 200f));
        source.Nodes["child"]!.ParentId = "root";

        var target = Graph();
        target.LoadJson(source.ToJson());

        Assert.Equal("root", target.Nodes["child"]!.ParentId);
        Assert.Same(target.Nodes["root"], target.ParentOf(target.Nodes["child"]!));
    }

    /// <summary>
    /// Document order is not attachment order: a parent may well be written after its child. Setting
    /// the parent id on the detached node, before it joins the graph, is what makes that irrelevant.
    /// </summary>
    [Fact]
    public void AChildWrittenBeforeItsParentStillResolves()
    {
        const string json = """
            {
              "version": 2,
              "nodes": [
                { "id": "child", "type": "default", "x": 200, "y": 0, "parentId": "root" },
                { "id": "root", "type": "default", "x": 0, "y": 0 }
              ],
              "edges": []
            }
            """;

        var graph = Graph();
        graph.LoadJson(json);

        Assert.Same(graph.Nodes["root"], graph.ParentOf(graph.Nodes["child"]!));
    }

    /// <summary>
    /// LoadJson is all-or-nothing. A cycle discovered after the nodes were added would leave the
    /// canvas half-replaced, so it has to be caught on the detached list.
    /// </summary>
    [Fact]
    public void ACyclicDocumentIsRejectedWithoutTouchingTheGraph()
    {
        const string json = """
            {
              "version": 2,
              "nodes": [
                { "id": "a", "type": "default", "x": 0, "y": 0, "parentId": "b" },
                { "id": "b", "type": "default", "x": 100, "y": 0, "parentId": "a" }
              ],
              "edges": []
            }
            """;

        var graph = Graph();
        graph.Nodes.Add(Node("existing"));

        Assert.Throws<ArgumentException>(() => graph.LoadJson(json));
        Assert.Single(graph.Nodes);
        Assert.NotNull(graph.Nodes["existing"]);
    }

    [Fact]
    public void AnnotationsSurviveARoundTrip()
    {
        var source = Graph();
        source.Annotations.Add(
            new GraphAnnotation
            {
                Id = "group",
                X = 10f,
                Y = 20f,
                Width = 300f,
                Height = 200f,
                Text = "phase one",
                Fill = new Color(0x20, 0x30, 0x40),
                Selectable = false,
            }
        );

        var target = Graph();
        target.LoadJson(source.ToJson());

        var restored = target.Annotations["group"];
        Assert.NotNull(restored);
        Assert.Equal(10f, restored!.X, 3);
        Assert.Equal(20f, restored.Y, 3);
        Assert.Equal(300f, restored.Width, 3);
        Assert.Equal(200f, restored.Height, 3);
        Assert.Equal("phase one", restored.Text);
        Assert.NotNull(restored.Fill);
        Assert.False(restored.Selectable);
    }

    [Fact]
    public void LoadingReplacesTheExistingAnnotations()
    {
        var graph = Graph();
        graph.Annotations.Add(
            new GraphAnnotation
            {
                Id = "old",
                Width = 100f,
                Height = 100f,
            }
        );

        graph.LoadJson("""{ "version": 2, "nodes": [], "edges": [], "annotations": [] }""");

        Assert.Empty(graph.Annotations);
    }

    /// <summary>
    /// Both new keys are optional, so a document written before they existed still loads. The
    /// version gate only rejects documents NEWER than this build understands.
    /// </summary>
    [Fact]
    public void AVersionOneDocumentStillLoads()
    {
        const string json = """
            {
              "version": 1,
              "nodes": [ { "id": "a", "type": "default", "x": 0, "y": 0 } ],
              "edges": []
            }
            """;

        var graph = Graph();
        graph.LoadJson(json);

        Assert.NotNull(graph.Nodes["a"]);
        Assert.Null(graph.Nodes["a"]!.ParentId);
        Assert.Empty(graph.Annotations);
    }

    [Fact]
    public void ADocumentFromTheFutureIsStillRejected()
    {
        var graph = Graph();

        Assert.Throws<ArgumentException>(() => graph.LoadJson("""{ "version": 99, "nodes": [], "edges": [] }"""));
    }

    /// <summary>
    /// Annotations are added LAST, after the nodes are already in. A duplicate id there would throw
    /// from the collection with the canvas half-replaced — the same all-or-nothing breach the cycle
    /// check exists to prevent, arriving through a different door.
    /// </summary>
    [Fact]
    public void ADocumentWithDuplicateAnnotationIdsIsRejectedWithoutTouchingTheGraph()
    {
        const string json = """
            {
              "version": 2,
              "nodes": [],
              "edges": [],
              "annotations": [
                { "id": "group", "x": 0, "y": 0, "width": 100, "height": 100 },
                { "id": "group", "x": 200, "y": 0, "width": 100, "height": 100 }
              ]
            }
            """;

        var graph = Graph();
        graph.Nodes.Add(Node("existing"));

        Assert.Throws<ArgumentException>(() => graph.LoadJson(json));
        Assert.Single(graph.Nodes);
        Assert.NotNull(graph.Nodes["existing"]);
    }

    [Fact]
    public void ADocumentWithDuplicateNodeIdsIsRejectedWithoutTouchingTheGraph()
    {
        const string json = """
            {
              "version": 2,
              "nodes": [
                { "id": "a", "type": "default", "x": 0, "y": 0 },
                { "id": "a", "type": "default", "x": 100, "y": 0 }
              ],
              "edges": []
            }
            """;

        var graph = Graph();
        graph.Nodes.Add(Node("existing"));

        Assert.Throws<ArgumentException>(() => graph.LoadJson(json));
        Assert.Single(graph.Nodes);
        Assert.NotNull(graph.Nodes["existing"]);
    }
}
