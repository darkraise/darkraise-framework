namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphMinimapTests
{
    public GraphMinimapTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 0,
                Y = 0,
                Width = 100,
                Height = 60,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300,
                Y = 100,
                Width = 100,
                Height = 60,
            }
        );
        graph.Options.Chrome.ShowMinimap = true;
        graph.PerformLayout();
        return graph;
    }

    [Theory]
    [InlineData(140, 94)]
    [InlineData(180, 120)]
    [InlineData(260, 174)]
    public void PresetsAndCorners_PreserveLogicalDimensions(int width, int height)
    {
        using var graph = Canvas();
        graph.Options.Chrome.MinimapWidth = width;
        graph.Options.Chrome.MinimapHeight = height;
        foreach (var corner in new[] { GraphPanelPosition.BottomLeft, GraphPanelPosition.BottomRight })
        {
            graph.Options.Chrome.MinimapPosition = corner;
            graph.PerformLayout();
            var map = graph.MinimapForTests!;
            var panel = (GraphPanel)map.Parent!;
            Assert.Equal(width, map.Width);
            Assert.Equal(height, map.Height);
            Assert.True(
                panel.X >= 0 && panel.Y >= 0 && panel.X + panel.Width <= graph.Width && panel.Y + panel.Height <= graph.Height
            );
        }
    }

    [Fact]
    public void PanAndSelection_ReuseProjection_NodeChangesRebuild()
    {
        using var graph = Canvas();
        var map = graph.MinimapForTests!;
        Paint(map);
        int builds = map.GeometryBuildCountForTests;
        graph.SetViewport(new GraphViewport(60, 40, 1.2f));
        Paint(map);
        Assert.Equal(builds, map.GeometryBuildCountForTests);
        graph.SelectNode(graph.Nodes["a"]!);
        var selected = Paint(map);
        Assert.Equal(builds, map.GeometryBuildCountForTests);
        Assert.Contains(selected.Rects, rect => rect.Color == ThemeManager.Current.Primary.Base);
        graph.Nodes["a"]!.X += 200;
        Paint(map);
        Assert.True(map.GeometryBuildCountForTests > builds);
        builds = map.GeometryBuildCountForTests;
        graph.Nodes["a"]!.Visible = false;
        Paint(map);
        Assert.True(map.GeometryBuildCountForTests > builds);
        Assert.Single(map.MarkersForTests);
    }

    [Fact]
    public void InsetPreservesCenters_AndCollisionsCarryAnExactCount()
    {
        using var graph = Canvas();
        var map = graph.MinimapForTests!;
        graph.Options.Chrome.MinimapMarkerInset = 0;
        Paint(map);
        var before = map.MarkersForTests[0].Bounds;
        graph.Options.Chrome.MinimapMarkerInset = 2;
        Paint(map);
        var after = map.MarkersForTests[0].Bounds;
        Assert.Equal(before.Width - 4, after.Width, 0.001f);
        Assert.Equal(before.X + before.Width / 2, after.X + after.Width / 2, 0.001f);
        graph.Nodes["b"]!.X = graph.Nodes["a"]!.X;
        graph.Nodes["b"]!.Y = graph.Nodes["a"]!.Y;
        var context = Paint(map);
        Assert.Equal(2, Assert.Single(map.MarkersForTests).Count);
        Assert.Contains(context.Texts, text => text.Text == "2");
    }

    [Fact]
    public void HiddenMinimap_HasNoHitTargetOrGeometryWork()
    {
        using var graph = Canvas();
        var map = graph.MinimapForTests!;
        Paint(map);
        int builds = map.GeometryBuildCountForTests;
        graph.Options.Chrome.ShowMinimap = false;
        graph.SetViewport(new GraphViewport(40, 80, 1));
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), graph.Width, graph.Height);
        Assert.Null(graph.MinimapForTests);
        Assert.Equal(builds, map.GeometryBuildCountForTests);
        Assert.DoesNotContain(graph.Panels, panel => ReferenceEquals(panel.Content, map));
    }

    [Fact]
    public void DenseCluster_PreservesEveryMember_AndRebuildsAfterReplacement()
    {
        using var graph = Canvas();
        for (int i = 0; i < 2000; i++)
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = "dense" + i,
                    X = 0,
                    Y = 0,
                    Width = 100,
                    Height = 60,
                }
            );
        var map = graph.MinimapForTests!;
        Paint(map);
        Assert.Equal(2002, map.MarkersForTests.Sum(marker => marker.Count));
        Assert.Contains(map.MarkersForTests, marker => marker.Count == 2001);
        int builds = map.GeometryBuildCountForTests;
        graph.Nodes[0] = new GraphNode
        {
            Id = "a",
            X = 10000,
            Y = 0,
            Width = 100,
            Height = 60,
        };
        Paint(map);
        Assert.True(map.GeometryBuildCountForTests > builds);
        graph.Nodes.RemoveAt(0);
        Paint(map);
        Assert.Equal(2001, map.MarkersForTests.Sum(marker => marker.Count));
    }

    [Fact]
    public void ResizeGrip_ClampsAndCompletesOnce()
    {
        using var graph = Canvas();
        var grip = graph.MinimapForTests!.ResizeGripForTests;
        var sizes = new List<(int Width, int Height)>();
        graph.MinimapResizeCompleted += (w, h) => sizes.Add((w, h));
        grip.OnMouseDown(MouseButton.Left, 5, 5);
        grip.OnMouseMove(-1000, -1000);
        grip.OnMouseUp(MouseButton.Left, 0, 0);
        Assert.Equal((360, 240), Assert.Single(sizes));
        grip.OnMouseDown(MouseButton.Left, 5, 5);
        grip.OnMouseMove(1000, 1000);
        grip.OnMouseCaptureLost();
        Assert.Equal((120, 80), sizes[1]);
        Assert.Equal(2, sizes.Count);
    }

    [Fact]
    public void NarrowHost_PreservesZoomControlHitArea()
    {
        using var graph = Canvas();
        graph.Options.Chrome.ShowZoomControls = true;
        graph.Options.Chrome.MinimapWidth = 360;
        graph.ArrangeOverride(new Rectangle(0, 0, 210, 140));
        var mini = (GraphPanel)graph.MinimapForTests!.Parent!;
        var zoom = (GraphPanel)graph.ZoomControlsForTests!.Parent!;
        // Asserted separately, and without an "or it is hidden" escape: written as one disjunction
        // the whole test passed for free the moment the minimap stopped being shown, which is the
        // regression it is here to catch rather than an acceptable outcome.
        Assert.True(mini.Visible, "a narrow host must still show the minimap, not drop it");
        Assert.True(
            mini.X >= zoom.X + zoom.Width,
            $"minimap at x={mini.X} overlaps the zoom cluster ending at x={zoom.X + zoom.Width}"
        );
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void DpiTransform_ScalesMarkersOnce_WithoutChangingLogicalSize(float scale)
    {
        using var graph = Canvas();
        var map = graph.MinimapForTests!;
        var logical = new RecordingDrawingContext();
        map.OnPaintContent(logical, new Rectangle(0, 0, map.Width, map.Height));
        var scaled = new RecordingDrawingContext();
        scaled.Scale(scale, scale);
        map.OnPaintContent(scaled, new Rectangle(0, 0, map.Width, map.Height));
        Assert.Equal(logical.Rects.Count, scaled.Rects.Count);
        for (int i = 0; i < logical.Rects.Count; i++)
        {
            Assert.Equal(logical.Rects[i].X * scale, scaled.Rects[i].X, 0.001f);
            Assert.Equal(logical.Rects[i].W * scale, scaled.Rects[i].W, 0.001f);
        }
        Assert.Equal(180, map.Width);
        Assert.Equal(120, map.Height);
    }

    [Fact]
    public void ViewportContainingTheGraphStillHasAVisibleOutline()
    {
        using var graph = Canvas();
        graph.SetViewport(new GraphViewport(200, 200, 0.25f));
        var map = graph.MinimapForTests!;
        var context = Paint(map);
        var outline = Assert.Single(
            context.Rects,
            rect => rect.Op == "DrawRectangle" && rect.Color == ThemeManager.Current.Primary.Base
        );
        Assert.InRange(outline.X, 1f, map.Width - 1f);
        Assert.InRange(outline.Y, 1f, map.Height - 1f);
        Assert.True(outline.X + outline.W <= map.Width - 1f && outline.Y + outline.H <= map.Height - 1f);
    }

    private static RecordingDrawingContext Paint(GraphMinimap map)
    {
        var context = new RecordingDrawingContext();
        VisualTreeRenderer.Render(map, context, map.Width, map.Height);
        return context;
    }
}
