namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A node that brings its own <see cref="GraphNode.Geometry"/> paints its own outline, so the host
/// must not draw a card behind it. Geometry is the outline everywhere else — painting, edge
/// attachment, hover, routing — and the host used to test <see cref="GraphNode.Shape"/> alone, which
/// framed every custom-geometry node in a rounded rectangle and clipped whatever it hung outside its
/// box.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphGeometryChromeTests
{
    public NodeGraphGeometryChromeTests() => ThemeManager.Initialize();

    /// <summary>A triangle, so the outline is unmistakably not the node's box.</summary>
    private sealed class Wedge : IShapeGeometry
    {
        public void Outline(IPathBuilder path, float w, float h, float cornerRadius)
        {
            path.MoveTo(w / 2f, 0f);
            path.LineTo(w, h);
            path.LineTo(0f, h);
            path.CloseFigure();
        }

        public GraphPoint PerimeterToward(float w, float h, GraphPoint target) => new(w / 2f, h / 2f);

        public ShapeRect LabelRect(float w, float h, LabelPlacement placement) => new(0f, h / 2f, w, h / 2f);

        public ShapeRect DefaultSize => new(0f, 0f, 80f, 60f);
    }

    private static NodeGraph Graph(GraphShape? shape, IShapeGeometry? geometry)
    {
        var graph = new NodeGraph { Width = 400, Height = 300 };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "n",
                Label = "node",
                X = 20f,
                Y = 20f,
                Width = 80f,
                Height = 60f,
                Shape = shape,
                Geometry = geometry,
            }
        );
        return graph;
    }

    private static BoxStyle StyleOf(NodeGraph graph) => graph.HostFor(graph.Nodes["n"]!)!.CurrentBoxStyle;

    [Fact]
    public void ANodeWithItsOwnGeometryGetsNoCardBackground()
    {
        Assert.Null(StyleOf(Graph(null, new Wedge())).Background);
    }

    [Fact]
    public void ANodeWithItsOwnGeometryGetsNoCardBorder()
    {
        Assert.Null(StyleOf(Graph(null, new Wedge())).BorderColor);
    }

    /// <summary>The badge a shaped card paints above its top edge, and the ports it overhangs the
    /// sides with, are outside the host's box — clipping them is the same defect wearing a hat.</summary>
    [Fact]
    public void ANodeWithItsOwnGeometryKeepsWhatItPaintsOutsideItsBox()
    {
        Assert.False(StyleOf(Graph(null, new Wedge())).ClipChildren);
    }

    [Fact]
    public void ARegistryShapeIsTreatedTheSameWayItAlwaysWas()
    {
        var style = StyleOf(Graph(GraphShape.Ellipse, null));

        Assert.Null(style.Background);
        Assert.False(style.ClipChildren);
    }

    /// <summary>The plain node still gets its card: this narrows what counts as shaped, it does not
    /// take the box away from everything.</summary>
    [Fact]
    public void APlainNodeStillGetsItsCard()
    {
        var style = StyleOf(Graph(null, null));

        Assert.NotNull(style.Background);
        Assert.True(style.ClipChildren);
    }
}
