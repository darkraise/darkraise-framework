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

    [Fact]
    public void AnAnnotationPaintsBeforeTheEdges()
    {
        var graph = EmptyGraph();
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
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
            }
        );
        graph.Annotations.Add(Annotation("group", 0f, 0f, 400f, 300f));

        var ctx = new RecordingDrawingContext();
        graph.OnPaintContent(ctx, new Rectangle(0, 0, 800, 600));

        Assert.Equal(1, graph.AnnotationPaintCountForTests);

        // The count alone would pass just as happily with the annotation painted AFTER the edges,
        // which is the one thing this test exists to rule out. RecordingDrawingContext stamps every
        // op with a sequence number precisely so ordering can be asserted, so assert it. Both the
        // annotation rectangle and the routed edges land in Rects — a stroked path is recorded there
        // as its bounding box under the op name "StrokePath" — so filter by op, not by shape.
        var annotationRect = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        var edgeStrokes = ctx.Rects.Where(r => r.Op == "StrokePath").ToArray();
        Assert.NotEmpty(edgeStrokes);
        Assert.All(edgeStrokes, stroke => Assert.True(annotationRect.Sequence < stroke.Sequence));
    }

    [Fact]
    public void AHiddenAnnotationPaintsNothing()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group");
        annotation.Visible = false;
        graph.Annotations.Add(annotation);

        var ctx = new RecordingDrawingContext();
        graph.OnPaintContent(ctx, new Rectangle(0, 0, 800, 600));

        Assert.Equal(0, graph.AnnotationPaintCountForTests);
    }

    [Fact]
    public void AnAnnotationWithTextDrawsIt()
    {
        var graph = EmptyGraph();
        graph.Annotations.Add(Annotation("group", 10f, 20f));

        var ctx = new RecordingDrawingContext();
        graph.OnPaintContent(ctx, new Rectangle(0, 0, 800, 600));

        Assert.Contains(ctx.Texts, t => t.Text == "group");
    }

    [Fact]
    public void AnAnnotationWithoutTextDrawsNoText()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group");
        annotation.Text = null;
        graph.Annotations.Add(annotation);

        var ctx = new RecordingDrawingContext();
        graph.OnPaintContent(ctx, new Rectangle(0, 0, 800, 600));

        Assert.DoesNotContain(ctx.Texts, t => t.Text == "group");
    }

    /// <summary>
    /// The interior deliberately does not hit. A large annotation would otherwise swallow the pan
    /// and marquee gestures that start on blank canvas — which, once a script is annotated, is most
    /// of the canvas.
    /// </summary>
    [Fact]
    public void TheInteriorOfAnAnnotationIsNotAHit()
    {
        var graph = EmptyGraph();
        graph.Annotations.Add(Annotation("group", 0f, 0f, 400f, 300f));

        Assert.Null(graph.AnnotationAt(200f, 200f));
    }

    [Fact]
    public void TheBorderBandOfAnAnnotationIsAHit()
    {
        var graph = EmptyGraph();
        graph.Annotations.Add(Annotation("group", 0f, 0f, 400f, 300f));

        Assert.NotNull(graph.AnnotationAt(2f, 150f));
        Assert.NotNull(graph.AnnotationAt(398f, 150f));
        Assert.NotNull(graph.AnnotationAt(200f, 298f));
    }

    [Fact]
    public void TheCaptionBandOfAnAnnotationIsAHit()
    {
        var graph = EmptyGraph();
        graph.Annotations.Add(Annotation("group", 0f, 0f, 400f, 300f));

        Assert.NotNull(graph.AnnotationAt(200f, 10f));
    }

    [Fact]
    public void APointOutsideAnAnnotationIsNotAHit()
    {
        var graph = EmptyGraph();
        graph.Annotations.Add(Annotation("group", 0f, 0f, 400f, 300f));

        Assert.Null(graph.AnnotationAt(600f, 400f));
    }

    [Fact]
    public void AHiddenAnnotationIsNotAHit()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        annotation.Visible = false;
        graph.Annotations.Add(annotation);

        Assert.Null(graph.AnnotationAt(2f, 150f));
    }

    /// <summary>
    /// The band is a promise about SCREEN distance, exactly as EdgeAt's tolerance is. Zoomed out to
    /// the scale a large graph is actually viewed at, a band fixed in graph units collapses to a
    /// pixel or two and the annotation stops being grabbable — the failure this test exists to catch,
    /// and one that every zoom-1 test above is blind to.
    /// </summary>
    [Fact]
    public void TheGrabBandStaysConstantOnScreenWhenZoomedOut()
    {
        var graph = EmptyGraph();
        graph.Annotations.Add(Annotation("group", 0f, 0f, 400f, 300f));
        graph.SetViewport(new GraphViewport(0f, 0f, 0.2f));

        // Six screen pixels outside the left border: inside the band at any zoom if the band is
        // compensated, far outside it in graph units if it is not.
        Assert.NotNull(graph.AnnotationAt(-6f, 30f));
    }

    private const int VkDelete = 0x2E;
    private const int VkEscape = 0x1B;

    [Fact]
    public void PressingAnAnnotationBorderSelectsIt()
    {
        var graph = EmptyGraph();
        graph.Annotations.Add(Annotation("group", 0f, 0f, 400f, 300f));
        int changes = 0;
        graph.SelectionChanged += (_, _) => changes++;

        graph.OnMouseDownForTests(MouseButton.Left, 2, 150);

        Assert.Same(graph.Annotations["group"], graph.SelectedAnnotation);
        Assert.True(graph.Annotations["group"]!.Selected);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void SelectingANodeDropsTheAnnotationSelection()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Width = 80f,
                Height = 40f,
            }
        );
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);

        graph.SelectNode(graph.Nodes["a"]!);

        Assert.Null(graph.SelectedAnnotation);
        Assert.False(annotation.Selected);
    }

    /// <summary>
    /// The additive paths never reach DeselectAllCore, so folding the annotation in there alone
    /// leaves Ctrl-click with both an annotation and a node selected — the state that makes "delete
    /// the selection" ambiguous, which is the whole reason the invariant exists.
    /// </summary>
    [Fact]
    public void AdditivelySelectingANodeAlsoDropsTheAnnotation()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Width = 80f,
                Height = 40f,
            }
        );
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);

        graph.SelectNode(graph.Nodes["a"]!, additive: true);

        Assert.Null(graph.SelectedAnnotation);
        Assert.Single(graph.SelectedNodes);
    }

    [Fact]
    public void SelectingAnAnnotationDropsTheNodeSelection()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Width = 80f,
                Height = 40f,
            }
        );
        graph.SelectNode(graph.Nodes["a"]!);
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        graph.Annotations.Add(annotation);

        graph.SelectAnnotation(annotation);

        Assert.Empty(graph.SelectedNodes);
        Assert.Same(annotation, graph.SelectedAnnotation);
    }

    /// <summary>
    /// SelectAll drops the annotation through DeselectAllCore but computes `changed` from node and
    /// edge membership only. On an empty graph that membership does not change, so without the
    /// annotation in the calculation the drop happens silently and a properties panel keeps showing
    /// a deselected object.
    /// </summary>
    [Fact]
    public void SelectAllOnAnEmptyGraphStillAnnouncesDroppingTheAnnotation()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);
        int changes = 0;
        graph.SelectionChanged += (_, _) => changes++;

        graph.SelectAll();

        Assert.Null(graph.SelectedAnnotation);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void AnUnselectableAnnotationIsNeverSelected()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        annotation.Selectable = false;
        graph.Annotations.Add(annotation);

        graph.OnMouseDownForTests(MouseButton.Left, 2, 150);

        Assert.Null(graph.SelectedAnnotation);
    }

    [Fact]
    public void RemovingTheSelectedAnnotationDropsTheSelection()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);

        graph.Annotations.Remove(annotation);

        Assert.Null(graph.SelectedAnnotation);
        Assert.False(annotation.Selected);
    }

    [Fact]
    public void ClearSelectionAlsoClearsTheAnnotation()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);

        graph.ClearSelection();

        Assert.Null(graph.SelectedAnnotation);
    }

    /// <summary>
    /// Escape's fallback returns unhandled when the node and edge lists are both empty, so without
    /// the annotation in that guard there is no keyboard route to clearing it at all.
    /// </summary>
    [Fact]
    public void EscapeClearsAnAnnotationOnlySelection()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);

        bool handled = graph.HandleKeyForTests(VkEscape, shift: false);

        Assert.True(handled);
        Assert.Null(graph.SelectedAnnotation);
    }

    /// <summary>
    /// Without this, Delete on a selected annotation does nothing while the user watches a selected
    /// object refuse to go — and GraphAnnotation.Deletable, added with the model and serialized with
    /// the document, is read by no code path in the framework at all.
    /// </summary>
    [Fact]
    public void DeleteRemovesTheSelectedAnnotation()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Empty(graph.Annotations);
        Assert.Null(graph.SelectedAnnotation);
    }

    [Fact]
    public void DeleteLeavesAnUndeletableAnnotationAlone()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        annotation.Deletable = false;
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Single(graph.Annotations);
    }

    /// <summary>
    /// The painter places the caption by <c>TextVAlign</c>, so a grab band pinned to the top edge
    /// would stop covering the text the moment a note centres it, and the click would fall through
    /// to the canvas and start a marquee over the annotation the user aimed at.
    /// </summary>
    [Fact]
    public void ACentredCaptionIsGrabbableWhereItIsDrawn()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        annotation.TextVAlign = 1;
        graph.Annotations.Add(annotation);

        Assert.Same(annotation, graph.AnnotationAt(200f, 150f));
    }

    [Fact]
    public void ABottomCaptionIsGrabbableWhereItIsDrawn()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        annotation.TextVAlign = 2;
        var tokens = ThemeManager.Current;
        // Half a caption above the far edge of the inset text rect: inside the drawn text, and
        // clear of the border band that already grabs the bottom edge itself.
        float y = 300f - GraphAnnotationPainter.TextInset - tokens.FontSizeCaption / 2f;
        graph.Annotations.Add(annotation);

        Assert.Same(annotation, graph.AnnotationAt(200f, y));
    }

    /// <summary>
    /// An empty note draws no caption, so nothing sits mid-body to be grabbed. Centred, the band
    /// would otherwise land clear of the border band and swallow a marquee started over what looks
    /// like blank backdrop.
    /// </summary>
    [Fact]
    public void AnEmptyCentredCaptionIsNotGrabbableMidBody()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        annotation.TextVAlign = 1;
        annotation.Text = string.Empty;
        graph.Annotations.Add(annotation);

        Assert.Null(graph.AnnotationAt(200f, 150f));

        annotation.Text = "group";
        Assert.Same(annotation, graph.AnnotationAt(200f, 150f));
    }

    /// <summary>
    /// The paired negative: a top-aligned caption must leave the middle of the body ungrabbed, or
    /// the tests above would pass against a hit test that simply returns every annotation the point
    /// lands inside.
    /// </summary>
    [Fact]
    public void ATopCaptionDoesNotGrabTheBodyBelowIt()
    {
        var graph = EmptyGraph();
        var annotation = Annotation("group", 0f, 0f, 400f, 300f);
        graph.Annotations.Add(annotation);

        Assert.Null(graph.AnnotationAt(200f, 150f));
    }
}
