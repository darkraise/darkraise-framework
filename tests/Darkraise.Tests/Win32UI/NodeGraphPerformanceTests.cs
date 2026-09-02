namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Spec 2 §13 risk 5: Spec 1 committed to a 200-node/300-edge 60fps budget, and this spec adds a
/// background pattern and a minimap that both repaint on every pan frame. This pins the one-frame
/// draw-call cost of that combination so a future change cannot silently blow the budget.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphPerformanceTests
{
    public NodeGraphPerformanceTests() => ThemeManager.Initialize();

    private const int NodeCount = 200;
    private const int EdgeCount = 300;

    /// <summary>
    /// A 200-node/300-edge scene with the two features risk 5 calls out: a Dots backdrop (default
    /// gap, i.e. the SnapGrid) and the minimap, both of which paint fresh every frame regardless of
    /// what changed. Nodes sit on a grid; edges fan out with a stride so no two are parallel repeats
    /// of the same source/target pair, which would understate real router variety.
    /// </summary>
    private static NodeGraph BuildScaleGraph()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
            Options = { Chrome = { Background = GraphBackground.Dots, ShowMinimap = true } },
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        for (int i = 0; i < NodeCount; i++)
        {
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = $"n{i}",
                    X = (i % 20) * 150f,
                    Y = (i / 20) * 120f,
                    Width = 100f,
                    Height = 50f,
                }
            );
        }

        for (int i = 0; i < EdgeCount; i++)
        {
            int source = i % NodeCount;
            int target = (i * 3 + 17) % NodeCount;
            if (target == source)
                target = (target + 1) % NodeCount;

            graph.Edges.Add(
                new GraphEdge
                {
                    Id = $"e{i}",
                    SourceId = $"n{source}",
                    TargetId = $"n{target}",
                }
            );
        }

        return graph;
    }

    /// <summary>
    /// Measured on this exact scene (800x600, zoom 1, default 15-unit Dots gap): 4,118 recorded draw
    /// calls (Rects + Texts + Images + Shadows over 200 node hosts, 300 Bezier edges, the Dots
    /// backdrop, and the minimap panel). The ceiling below sits at roughly 1.3x that measurement —
    /// about 1,300 calls of headroom: tight enough to catch a real regression (e.g. an accidental
    /// per-edge label or an un-bounded background loop, which historically inflated counts by
    /// 10x-plus, see NodeGraphBackgroundTests.PaintingTerminatesAtAnExtremePan), loose enough that
    /// per-run float/theme jitter in exact router point counts cannot flake it.
    /// </summary>
    [Fact]
    public void FullSceneStaysUnderTheDrawCallCeiling()
    {
        const int ceiling = 5400;

        var graph = BuildScaleGraph();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        int totalDrawCalls = ctx.Rects.Count + ctx.Texts.Count + ctx.Images.Count + ctx.Shadows.Count;

        Assert.InRange(totalDrawCalls, 1, ceiling);
    }

    [Fact]
    public void RepaintReusesTheVisibleEdgesRetainedStrokeGeometry()
    {
        var graph = BuildScaleGraph();

        graph.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 800, 600));
        int firstBuilds = graph.EdgeStrokeGeometryBuildCountForTests;

        // Small pan stays within the same conservative culling band, so every visible edge should
        // reuse the retained geometry built for the first frame.
        graph.SetViewport(new GraphViewport(-1f, 0f, 1f));
        graph.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 800, 600));

        Assert.InRange(firstBuilds, 1, EdgeCount);
        Assert.Equal(firstBuilds, graph.EdgeStrokeGeometryBuildCountForTests);
    }
}
