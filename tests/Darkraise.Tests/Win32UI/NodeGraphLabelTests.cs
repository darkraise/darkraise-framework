namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphLabelTests
{
    public NodeGraphLabelTests() => ThemeManager.Initialize();

    private static NodeGraph TwoConnectedNodes()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 200f,
                Width = 100f,
                Height = 50f,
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
        return graph;
    }

    [Fact]
    public void ALabelPaintsCentredOnTheRouterLabelAnchor()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Straight;
        edge.Label = "on success";
        var anchor = graph.PathFor(edge)!.LabelAnchor;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var text = Assert.Single(ctx.Texts, t => t.Text == "on success");
        Assert.Equal(anchor.X, text.X + text.W / 2f, 0);
        Assert.Equal(anchor.Y, text.Y + text.H / 2f, 0);
    }

    /// <summary>
    /// Tightened from the brief's literal assertion (`Assert.Contains(ctx.Rects, r => r.Op ==
    /// "FillRoundedRect" || r.Op == "FillRectangle")`), which does not discriminate: the node card
    /// hosts already paint their own rounded-rect background, so the assertion passes even with the
    /// chip fill deleted entirely — verified by perturbation (see task report). Requiring the rect to
    /// fully enclose the label's own text bounds, and be no more than a few padding-widths larger,
    /// pins it to the chip specifically rather than any rectangle anywhere in the render.
    /// </summary>
    [Fact]
    public void ALabelWithABackgroundPaintsAChipBehindIt()
    {
        var graph = TwoConnectedNodes();
        graph.Edges["e"]!.Label = "x";
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var text = Assert.Single(ctx.Texts, t => t.Text == "x");
        Assert.Contains(
            ctx.Rects,
            r =>
                (r.Op == "FillRoundedRect" || r.Op == "FillRectangle")
                && r.X <= text.X
                && r.Y <= text.Y
                && r.X + r.W >= text.X + text.W
                && r.Y + r.H >= text.Y + text.H
                && r.W <= text.W + 20f
                && r.H <= text.H + 20f
        );
    }

    /// <summary>
    /// Replaces the brief's original assertion, which pinned the absence of label text against the
    /// literal node ids "a"/"b" happening to be what the content cards render as their own text — an
    /// incidental detail of the node fixture, not of label painting, that would break the moment a
    /// fixture changes. Instead this renders the SAME graph twice, once with no label and once after
    /// assigning one, and asserts the only difference between the two recorded text sets is exactly
    /// the assigned label string. That still discriminates: an implementation that paints nothing
    /// for a null label passes only because the "before" and "after minus label" sets truly match;
    /// one that paints unconditionally (ignoring the null/empty guard) either throws over the null
    /// label text or leaves a spurious entry in the "before" set, failing the equality assertion
    /// either way.
    /// </summary>
    [Fact]
    public void AssigningALabel_AddsExactlyItsTextAndNothingElse()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;

        var withoutLabel = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, withoutLabel, 800, 600);
        var baselineTexts = withoutLabel.Texts.Select(t => t.Text).OrderBy(t => t, StringComparer.Ordinal).ToList();

        edge.Label = "on success";
        var withLabel = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, withLabel, 800, 600);
        var afterTexts = withLabel.Texts.Select(t => t.Text).OrderBy(t => t, StringComparer.Ordinal).ToList();

        var expected = baselineTexts.Append("on success").OrderBy(t => t, StringComparer.Ordinal).ToList();
        Assert.Equal(expected, afterTexts);
    }
}
