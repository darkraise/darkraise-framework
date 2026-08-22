namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphAnnotationTests
{
    public NodeGraphAnnotationTests() => ThemeManager.Initialize();

    internal static NodeGraph EmptyGraph()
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

    internal static GraphAnnotation Annotation(string id, float x = 0f, float y = 0f, float w = 300f, float h = 200f) =>
        new()
        {
            Id = id,
            X = x,
            Y = y,
            Width = w,
            Height = h,
            Text = id,
        };

    [Fact]
    public void AnAnnotationCarriesItsRectangleAndText()
    {
        var annotation = Annotation("group", 10f, 20f, 300f, 200f);

        Assert.Equal(10f, annotation.X, 3);
        Assert.Equal(20f, annotation.Y, 3);
        Assert.Equal(300f, annotation.Width, 3);
        Assert.Equal(200f, annotation.Height, 3);
        Assert.Equal("group", annotation.Text);
        Assert.True(annotation.Visible);
        Assert.True(annotation.Selectable);
        Assert.True(annotation.Deletable);
        Assert.False(annotation.Selected);
    }

    /// <summary>
    /// A zero or negative size paints nothing and hit-tests as a miss, so it would read as "the
    /// annotation vanished" with no error anywhere. GraphEdge.StrokeWidth is guarded for the same
    /// reason.
    /// </summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(-5f)]
    public void ANonPositiveSizeIsRefused(float value)
    {
        var annotation = Annotation("group");

        Assert.Throws<ArgumentOutOfRangeException>(() => annotation.Width = value);
        Assert.Throws<ArgumentOutOfRangeException>(() => annotation.Height = value);
    }

    [Fact]
    public void AnnotationColoursAreNullUntilOverridden()
    {
        var annotation = Annotation("group");

        Assert.Null(annotation.Fill);
        Assert.Null(annotation.Stroke);

        annotation.Fill = new Color(0x20, 0x30, 0x40);

        Assert.NotNull(annotation.Fill);
    }

    [Fact]
    public void ADetachedAnnotationAcceptsWritesWithoutAnOwner()
    {
        var annotation = Annotation("group");

        annotation.X = 5f;
        annotation.Text = "renamed";

        Assert.Equal(5f, annotation.X, 3);
        Assert.Equal("renamed", annotation.Text);
    }

    [Fact]
    public void AddingAnAnnotationMakesItReachableById()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group");

        graph.Annotations.Add(annotation);

        Assert.Same(annotation, graph.Annotations["group"]);
        Assert.Single(graph.Annotations);
    }

    [Fact]
    public void DuplicateAnnotationIdsAreRefused()
    {
        var graph = EmptyGraph();
        graph.Annotations.Add(Annotation("group"));

        Assert.Throws<ArgumentException>(() => graph.Annotations.Add(Annotation("group")));
    }

    [Fact]
    public void AddingAndRemovingAnAnnotationAnnouncesIt()
    {
        var graph = EmptyGraph();
        List<string> added = [];
        List<string> removed = [];
        graph.AnnotationAdded += (_, e) => added.Add(e.Annotation.Id);
        graph.AnnotationRemoved += (_, e) => removed.Add(e.Annotation.Id);

        graph.Annotations.Add(Annotation("group"));
        graph.Annotations.Remove(graph.Annotations["group"]!);

        Assert.Equal(["group"], added);
        Assert.Equal(["group"], removed);
    }

    [Fact]
    public void ClearingAnnouncesEveryAnnotation()
    {
        var graph = EmptyGraph();
        graph.Annotations.Add(Annotation("a"));
        graph.Annotations.Add(Annotation("b", 400f));
        List<string> removed = [];
        graph.AnnotationRemoved += (_, e) => removed.Add(e.Annotation.Id);

        graph.Annotations.Clear();

        Assert.Equal(2, removed.Count);
        Assert.Empty(graph.Annotations);
    }

    /// <summary>
    /// A removed annotation must stop reaching the graph it was taken out of, or a later property
    /// write would repaint a canvas that no longer shows it.
    /// </summary>
    [Fact]
    public void ARemovedAnnotationIsDetachedFromTheGraph()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group");
        graph.Annotations.Add(annotation);

        graph.Annotations.Remove(annotation);
        annotation.X = 999f;

        Assert.Null(graph.Annotations["group"]);
        Assert.Equal(999f, annotation.X, 3);
    }
}
