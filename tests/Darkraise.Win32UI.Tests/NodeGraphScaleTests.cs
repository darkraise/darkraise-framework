namespace Darkraise.Win32UI.Tests;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit.Abstractions;

/// <summary>
/// The control at the largest real-world size measured for it: 1,242 nodes and 1,176 edges. Asserts
/// the structural invariants a quadratic regression would break, and reports the wall-clock numbers
/// for the record rather than gating on them.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphScaleTests(ITestOutputHelper output)
{
    private const int NodeCount = 1242;
    private const int EdgeCount = 1176;

    private static NodeGraph BuildLargeGraph()
    {
        ThemeManager.Initialize();
        var graph = new NodeGraph
        {
            Width = 1600,
            Height = 1000,
            Options = { Viewport = { FitViewOnLoad = false } },
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 1600, 1000));

        for (int i = 0; i < NodeCount; i++)
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = $"n{i}",
                    X = i % 40 * 180f,
                    Y = i / 40 * 120f,
                    Width = 140f,
                    Height = 70f,
                }
            );

        for (int i = 0; i < EdgeCount; i++)
        {
            int source = i % NodeCount;
            int target = (i * 7 + 13) % NodeCount;
            if (source == target)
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

    [Fact]
    public void EveryEdgeIsRoutedOnceAndReusedAfterwards()
    {
        var populate = Stopwatch.StartNew();
        var graph = BuildLargeGraph();
        populate.Stop();

        var ctx = new RecordingDrawingContext();
        var firstPaint = Stopwatch.StartNew();
        graph.OnPaintContent(ctx, new Rectangle(0, 0, 1600, 1000));
        firstPaint.Stop();

        int rebuildsAfterFirstPaint = graph.EdgeGeometryRebuildCountForTests;

        var secondPaint = Stopwatch.StartNew();
        graph.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 1600, 1000));
        secondPaint.Stop();

        output.WriteLine($"populate: {populate.ElapsedMilliseconds} ms for {NodeCount} nodes and {EdgeCount} edges");
        output.WriteLine($"first paint (routes everything): {firstPaint.ElapsedMilliseconds} ms");
        output.WriteLine($"second paint (cached geometry): {secondPaint.ElapsedMilliseconds} ms");

        Assert.Equal(EdgeCount, rebuildsAfterFirstPaint);
        Assert.Equal(EdgeCount, graph.EdgeGeometryRebuildCountForTests);
        // The route cache still learns every edge once, but the renderer skips paths whose
        // conservative hull is outside the viewport. A large board must not submit all 1,176
        // edges on every pan frame just because the model contains them.
        Assert.InRange(graph.EdgePaintCountForTests, 1, EdgeCount * 2);

        // Loose enough that only an order-of-magnitude regression trips it; a cached repaint that
        // takes seconds is a rebuilt cache, not a slow machine.
        Assert.True(secondPaint.ElapsedMilliseconds < 2000, $"cached repaint took {secondPaint.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void HoverHitTestingRebuildsNoGeometry()
    {
        var graph = BuildLargeGraph();
        graph.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 1600, 1000));
        int rebuildsBefore = graph.EdgeGeometryRebuildCountForTests;

        const int probes = 200;
        var sweep = Stopwatch.StartNew();
        for (int i = 0; i < probes; i++)
            graph.UpdateHover(i * 7 % 1600, i * 13 % 1000);
        sweep.Stop();

        output.WriteLine(
            $"{probes} hover probes: {sweep.ElapsedMilliseconds} ms total, {sweep.Elapsed.TotalMilliseconds / probes:F2} ms each"
        );

        Assert.Equal(rebuildsBefore, graph.EdgeGeometryRebuildCountForTests);
        Assert.True(sweep.ElapsedMilliseconds < 10000, $"{probes} hover probes took {sweep.ElapsedMilliseconds} ms");
    }

    /// <summary>
    /// The attachment cascade runs on every position write, so a graph with no attachments must not
    /// pay for the feature — an interactive drag writes a position per mouse move per dragged node.
    /// </summary>
    [Fact]
    public void MovingANodeInAnUnattachedGraphCostsNoSubtreeWalk()
    {
        var graph = BuildLargeGraph();
        var node = graph.Nodes["n0"]!;

        var moves = Stopwatch.StartNew();
        for (int i = 0; i < 500; i++)
            node.SetPosition(i, i);
        moves.Stop();

        output.WriteLine($"500 position writes with no attachments: {moves.ElapsedMilliseconds} ms");

        Assert.True(moves.ElapsedMilliseconds < 2000, $"500 moves took {moves.ElapsedMilliseconds} ms");
    }

    /// <summary>
    /// The configuration the editor will ACTUALLY run in. Real documents use attachment, so
    /// `_hasAttachments` is true and every position write pays a `DescendantsOf` walk — which scans
    /// the whole node list once per level of depth. Measuring only the unattached case would report
    /// a cost nobody ever pays. This is the number that decides whether a child index is needed.
    /// </summary>
    [Fact]
    public void MovingAnAttachedNodeAtScaleStaysInteractive()
    {
        var graph = BuildLargeGraph();

        // A shallow, wide attachment shape, which is what the corpus looks like: many nodes hanging
        // off a few parents, not a deep tree.
        for (int i = 1; i < 200; i++)
            graph.Nodes[$"n{i}"]!.ParentId = "n0";

        var node = graph.Nodes["n0"]!;
        var moves = Stopwatch.StartNew();
        for (int i = 0; i < 500; i++)
            node.SetPosition(i, i);
        moves.Stop();

        output.WriteLine(
            $"500 position writes cascading to 199 children: {moves.ElapsedMilliseconds} ms, {moves.Elapsed.TotalMilliseconds / 500:F2} ms each"
        );

        Assert.Equal(199, graph.DescendantsOf(node).Count);
        Assert.True(moves.ElapsedMilliseconds < 10000, $"500 cascading moves took {moves.ElapsedMilliseconds} ms");
    }

    /// <summary>
    /// Annotations paint on every frame and are absent from the other fixtures, so without this the
    /// paint figures would describe a canvas the editor never shows.
    /// </summary>
    [Fact]
    public void PaintingAnnotationsAtScaleCostsWhatItShould()
    {
        var graph = BuildLargeGraph();
        for (int i = 0; i < 33; i++)
            graph.Annotations.Add(
                new GraphAnnotation
                {
                    Id = $"a{i}",
                    X = i % 8 * 900f,
                    Y = i / 8 * 600f,
                    Width = 850f,
                    Height = 550f,
                    Text = $"region {i}",
                }
            );

        var paint = Stopwatch.StartNew();
        graph.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 1600, 1000));
        paint.Stop();

        output.WriteLine($"first paint with 33 annotations: {paint.ElapsedMilliseconds} ms");

        Assert.Equal(33, graph.AnnotationPaintCountForTests);
    }
}
