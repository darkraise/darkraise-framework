# NodeGraph Canvas Trim Seams Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Land the three framework seams the modder's "Script canvas trim" spec depends on: a device-pixel floor for edge strokes, a custom icon slot on `Button` and `MenuItem`, and edge strokes trimmed back under their marker heads.

**Architecture:** `NodeGraph.PaintEdge` gains a paint-time floor (`GraphEdgeOptions.MinStrokeDevicePixels / Viewport.Zoom`) applied to the line stroke only; the retained stroke geometry (`StrokeGeometryFor`) is built from a trimmed copy of the rendered segments so `RenderedEdgePath` — shared by hit-testing, marker placement, bridges and the validator — never changes. Because the trim depends on the painted graph-unit width, `StrokeWidth` and `Selected` writes evict the per-edge stroke geometry. `Button` and `MenuItem` get a `CustomIconPainter` delegate that takes the Lucide icon's slot in both paint and measure.

**Tech Stack:** .NET 10 (`net10.0-windows`), C# with nullable and file-scoped namespaces, Darkraise.Win32UI (Direct2D-backed `IDrawingContext`), xUnit 2.9 tests with the `RecordingDrawingContext` fake, csharpier 1.2.6 (global tool).

**Spec:** `D:\Repositories\Personal\darkraise-modder\docs\superpowers\specs\2026-09-02-script-canvas-trim-design.md` — items 4, 5 and 8 (framework halves only). Everything else in that spec is modder work and is out of scope here.

## Global Constraints

- Branch: `feat/nodegraph-canvas-trim-seams` off `master` in `D:\Repositories\Personal\darkraise-framework` (spec "Order of work" step 1).
- `GraphEdgeOptions.MinStrokeDevicePixels`: `float`, default `1f`, `0` disables; applied in `PaintEdge` after the selected multiplier as `MathF.Max(width, MinStrokeDevicePixels / Viewport.Zoom)`; line stroke only — markers and the trim keep the graph-unit width.
- Marker extent (graph units, `strokeWidth` = edge `StrokeWidth`, ×1.25 when `Selected`, never the floored width): head length = `MarkerLength * strokeWidth / MarkerReferenceWidth` = `5 * strokeWidth`. `Arrow`, `ArrowClosed`, `TriangleHollow` → head length; `ArrowOpen` → 1.4 × head length (the painter's `Back(length * 1.4f)`); `DiamondFilled`/`DiamondHollow` → 2 × head length; `Circle`/`CircleHollow` → diameter = `2 * MarkerHalfWidth * strokeWidth / MarkerReferenceWidth` = `5 * strokeWidth`; `Square` → side = same `5 * strokeWidth`; `Bar`, `CrowsFoot`, `None` → 0.
- Short-path rule: a rendered path whose total length is under `startTrim + endTrim + 1` graph unit is stroked untrimmed.
- `RenderedEdgePath` / `RenderedPathFor` are not modified; only the retained stroke geometry is trimmed.
- The custom icon delegate is `public delegate void CustomIconPainter(IDrawingContext ctx, float x, float y, float size, Color foreground)` in namespace `Darkraise.Win32UI.Controls` (the spec's name `IconPainter` is taken by the existing `internal static class IconPainter`; the spec's name describes the concept, not the identifier). `Button.CustomIcon` and `MenuItem.CustomIcon` are `CustomIconPainter?`; when set they win over `Icon` in paint and measure.
- Analyzer DRUI020 (hardcoded theme literal) is an **error** in `Controls/**` and `Builder/**`: numeric literals passed to parameters named like radius/padding/gap/spacing/weight/fontsize/duration, bare literals in switch arms or arrow bodies of dimension-named members, and literals in `Color`/`Padding`/`Margin`/`CornerRadius` constructors all fail the build. Geometry constants in the NodeGraph folder carry `[ThemeExempt("...")]`; follow that.
- Repo rules: file-scoped namespaces, nullable enabled, XML doc comments only where the WHY is non-obvious, English only, commit subjects `<type>(<scope>): <subject>` ≤ 50 chars imperative with no trailer lines, format with the global `csharpier format .` (never `dotnet csharpier`), and run `dotnet build-server shutdown` after every build or test invocation so no compiler servers linger.

---

## Test harness

Run from `D:\Repositories\Personal\darkraise-framework`. The test project builds `Darkraise.Win32UI` itself, so a separate solution build is not needed per task; run the solution build once at the end of the plan.

```powershell
# One test class (fast, ~1-2 min including the incremental build). Always follow with the shutdown.
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMarkerTests"; dotnet build-server shutdown

# Several classes at once
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMarkerTests|FullyQualifiedName~NodeGraphEdgeStyleTests"; dotnet build-server shutdown

# Full solution build + full suite (end of plan)
dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown

# Format before every commit
csharpier format .
```

Give each `dotnet test` invocation a 10-minute timeout in the tool call. The `ThemeManager` xUnit collection serializes the Win32UI tests; new test classes must carry `[Collection("ThemeManager")]` and call `ThemeManager.Initialize()` in their constructor, as every neighbouring class does.

Conventions the tests rely on (all verified 2026-09-02):

- `RecordingDrawingContext` (`tests/Darkraise.Tests/Win32UI/RecordingDrawingContext.cs`) records every path op into `Rects` with `Op` = `"StrokePath"` / `"FillPath"`, the `Thickness` as passed (untransformed), and the untransformed vertices of each path op — in call order, `StrokePath` and `FillPath` only — into `PathPoints`. `DrawLine` records `Op == "DrawLine"` with its thickness.
- A default two-node graph paints exactly one `StrokePath` (the edge); `NodeGraphEdgeRenderingTests.Rendering_StrokesEachEdgeAsASingleGeometry` pins that with `Assert.Single`.
- Counters on `NodeGraph`: `EdgeStrokeGeometryBuildCountForTests` (incremented in `StrokeGeometryFor` on a cache miss), `EdgeGeometryRebuildCountForTests` (route rebuilds), `RestyleCountForTests` (incremented by `OnEdgeRestyled`), `EdgePaintCountForTests`.
- `graph.SetViewport(new GraphViewport(x, y, zoom))` is public; zoom is clamped to `[0.25, 4]` by default.
- `graph.MarkerPlacementForTests(edge, atEnd)` returns the marker tip and angle; `graph.RenderedPathFor(edge)` is internal and visible to the test assembly (`InternalsVisibleTo("Darkraise.Tests")`).

---

### Task 1: Device-pixel stroke floor (spec item 4)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphEdgeOptions.cs` (add a field after `_corridorMargin` at line 11 and a property after `ShowBridges`, ~line 70)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs:103-108` (new `case` arm in `OnOptionChanged`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs:804-839` (`PaintEdge`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeStyleTests.cs`

**Interfaces:**
- Consumes: `GraphOptionsGroup.Set<T>(ref T field, T value)`; `NodeGraph.Viewport.Zoom`; `RecordingDrawingContext.Rects[i].Thickness`.
- Produces: `public float GraphEdgeOptions.MinStrokeDevicePixels { get; set; }` (default `1f`, rejects negative or non-finite). `PaintEdge` strokes the line at `lineWidth = floor > 0 ? MathF.Max(width, floor / Viewport.Zoom) : width` and passes the unfloored `width` to `PaintMarker`. Task 2 keeps that split.

- [ ] **Step 1: Write the failing tests**

Append inside the `NodeGraphEdgeStyleTests` class (before its closing brace) in `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeStyleTests.cs`:

```csharp
    private static RecordingDrawingContext Paint(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    private static float EdgeStrokeThickness(NodeGraph graph) => Assert.Single(Paint(graph).Rects, r => r.Op == "StrokePath").Thickness;

    /// <summary>
    /// Zoomed out, a one-unit line falls below a device pixel and drops out of the raster; the
    /// floor keeps it at one pixel (four graph units at a quarter zoom) and stops mattering once
    /// the zoom carries the unit width past a pixel on its own.
    /// </summary>
    [Theory]
    [InlineData(0.25f, 4f)]
    [InlineData(1f, 1f)]
    [InlineData(2f, 1f)]
    public void AOneUnitStrokeNeverPaintsThinnerThanADevicePixel(float zoom, float expectedGraphUnits)
    {
        var graph = TwoNodes();
        graph.Edges["e"]!.StrokeWidth = 1f;
        graph.SetViewport(new GraphViewport(0f, 0f, zoom));

        Assert.Equal(expectedGraphUnits, EdgeStrokeThickness(graph), 3);
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(2f)]
    public void AZeroFloorPaintsTheGraphUnitWidthAtEveryZoom(float zoom)
    {
        var graph = TwoNodes();
        graph.Options.Edges.MinStrokeDevicePixels = 0f;
        graph.Edges["e"]!.StrokeWidth = 1f;
        graph.SetViewport(new GraphViewport(0f, 0f, zoom));

        Assert.Equal(1f, EdgeStrokeThickness(graph), 3);
    }

    [Fact]
    public void TheFloorLeavesTheMarkerAtTheGraphUnitWidth()
    {
        var graph = TwoNodes();
        var edge = graph.Edges["e"]!;
        edge.StrokeWidth = 1f;
        edge.MarkerEnd = GraphMarker.Arrow;
        graph.SetViewport(new GraphViewport(0f, 0f, 0.25f));

        var ctx = Paint(graph);

        Assert.Equal(4f, Assert.Single(ctx.Rects, r => r.Op == "StrokePath").Thickness, 3);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color == ThemeManager.Current.Border && r.Thickness == 1f);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.Thickness == 4f);
    }

    [Fact]
    public void MinStrokeDevicePixelsDefaultsToOneAndRejectsANegativeValue()
    {
        var options = new GraphEdgeOptions();

        Assert.Equal(1f, options.MinStrokeDevicePixels);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MinStrokeDevicePixels = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MinStrokeDevicePixels = float.NaN);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeStyleTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS1061: 'GraphEdgeOptions' does not contain a definition for 'MinStrokeDevicePixels'`.

- [ ] **Step 3: Add the option**

In `src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphEdgeOptions.cs`, after the `_corridorMargin` field:

```csharp
    private float _minStrokeDevicePixels = 1f; // the thinnest an edge line is painted, in device pixels
```

After the `ShowBridges` property (before `CorridorMargin`):

```csharp
    /// <summary>
    /// The thinnest an edge line is painted, in device pixels (1 by default). A one-unit stroke
    /// zoomed out to a quarter would cover a quarter of a pixel and drop out of the raster; with
    /// the floor it stays a pixel wide until zooming in thickens it past that. Paint-time only:
    /// markers, hit-testing and the retained stroke geometry keep the edge's graph-unit width.
    /// 0 turns the floor off.
    /// </summary>
    public float MinStrokeDevicePixels
    {
        get => _minStrokeDevicePixels;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(nameof(value), $"MinStrokeDevicePixels must be zero or positive, not {value}.");
            Set(ref _minStrokeDevicePixels, value);
        }
    }
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs`, inside `OnOptionChanged`, directly after the `case nameof(GraphEdgeOptions.CorridorMargin): ... break;` arm:

```csharp
            case nameof(GraphEdgeOptions.MinStrokeDevicePixels):
                // A paint-time floor: the routes and the retained stroke geometry stand. Left out of
                // ReconciledOptions like ConnectMode — the Options setter already invalidates once.
                Invalidate();
                break;
```

- [ ] **Step 4: Apply the floor in PaintEdge**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`, replace the body of `PaintEdge` from `float width = ...` through the two `ctx.StrokePath` calls with:

```csharp
        float width = edge.Selected ? edge.StrokeWidth * 1.25f : edge.StrokeWidth;

        // The context already carries the viewport transform here, so the retained path is built
        // in graph space. Panning/zooming therefore only changes the transform; it does not create
        // and replay a fresh Direct2D geometry per edge per frame.
        var geometry = StrokeGeometryFor(ctx, edge, RenderedPathFor(edge));
        var dash = GraphDashStyles.Resolve(edge.Dash, edge.CustomDash);

        // The floor is a device measure applied to the line alone: the markers below and the
        // retained geometry keep graph units, so neither depends on the zoom.
        float floor = Options.Edges.MinStrokeDevicePixels;
        float lineWidth = floor > 0f ? MathF.Max(width, floor / Viewport.Zoom) : width;
        if (dash.Equals(DashStyle.Solid))
            ctx.StrokePath(geometry, color, lineWidth);
        else
            ctx.StrokePath(geometry, color, lineWidth, dash);
```

Leave the two `PaintMarker(ctx, edge, ..., color, width)` calls, `PaintEdgeLabel`, and `EdgePaintCountForTests++` exactly as they are — they must keep receiving `width`, not `lineWidth`.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeStyleTests|FullyQualifiedName~NodeGraphEdgeRenderingTests|FullyQualifiedName~NodeGraphEdgeModelTests"; dotnet build-server shutdown`
Expected: PASS. `Rendering_StrokesEachEdgeAsASingleGeometry` still sees thickness `2f` at zoom 1 because the default width already exceeds one device pixel.

- [ ] **Step 6: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/Options/GraphEdgeOptions.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Options.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs tests/Darkraise.Tests/Win32UI/NodeGraphEdgeStyleTests.cs
git commit -m "feat(nodegraph): add a device-pixel stroke floor"
```

---

### Task 2: Trim the retained stroke under marker heads (spec item 8, geometry)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeDecoration.cs:41-48` (`MarkerReferenceWidth` region: add `OpenArrowDepth` and `MarkerExtent`; use `OpenArrowDepth` in the `ArrowOpen` arm at line 76)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs:490-519` (`Replay(RenderedEdgePath, ...)` becomes segment-based; `StrokeGeometryFor` trims; new `TrimForMarkers`, `SegmentLength`, `PointToward`, `ResolvedStrokeWidth`) and `:804-839` (`PaintEdge` uses `ResolvedStrokeWidth`) and `:769` (`PaintBridgeOverlays` uses `ResolvedStrokeWidth`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphMarkerTests.cs`

**Interfaces:**
- Consumes: `RenderedEdgePath.Segments` (`IReadOnlyList<RenderedEdgeSegment>`), `RenderedEdgeSegment(GraphPoint Start, GraphPoint End, bool StartsSubpath)` (a `readonly record struct`), `MarkerLength = 10f`, `MarkerHalfWidth = 5f`, `MarkerReferenceWidth = 2f`, Task 1's `PaintEdge` shape (line width floored, marker width not).
- Produces: `internal static float NodeGraph.MarkerExtent(GraphMarker marker, float strokeWidth)`; `internal static IReadOnlyList<RenderedEdgeSegment> NodeGraph.TrimForMarkers(IReadOnlyList<RenderedEdgeSegment> segments, float startTrim, float endTrim)`; `private static float NodeGraph.ResolvedStrokeWidth(GraphEdge edge)` (= `StrokeWidth * 1.25f` when selected). Task 3 relies on `StrokeGeometryFor` reading `ResolvedStrokeWidth(edge)` at build time.

The trim uses the edge's **graph-unit** width — `edge.StrokeWidth`, ×1.25 when `edge.Selected` — and never Task 1's floored `lineWidth`. That is what keeps the cached geometry zoom-independent: the floor lives in `PaintEdge` only, the trim lives in `StrokeGeometryFor`, and the two never see each other's number.

- [ ] **Step 1: Write the failing tests**

Add these members inside the `NodeGraphMarkerTests` class in `tests/Darkraise.Tests/Win32UI/NodeGraphMarkerTests.cs` (after `DuplicatedFinalPolylinePointDoesNotZeroTheAngle`):

```csharp
    // ── Stroke trimmed under the marker head (spec item 8) ──

    /// <summary>
    /// The edge stroke is the first StrokePath op in a two-node render (nodes paint no paths). The
    /// fake's PathPoints run parallel to its path ops, so walk the ops counting only path ops.
    /// </summary>
    private static IReadOnlyList<(float X, float Y)> EdgeStrokePoints(RecordingDrawingContext ctx)
    {
        int pathIndex = 0;
        foreach (var rect in ctx.Rects)
        {
            if (rect.Op is not ("StrokePath" or "FillPath"))
                continue;
            if (rect.Op == "StrokePath")
                return ctx.PathPoints[pathIndex];
            pathIndex++;
        }

        throw new Xunit.Sdk.XunitException("No edge stroke was recorded.");
    }

    private static GraphPoint PointBackFromEnd(RenderedEdgePath path, float distance)
    {
        for (int i = path.Segments.Count - 1; i >= 0; i--)
        {
            var segment = path.Segments[i];
            float dx = segment.End.X - segment.Start.X;
            float dy = segment.End.Y - segment.Start.Y;
            float length = MathF.Sqrt(dx * dx + dy * dy);
            if (length > distance)
            {
                float t = distance / length;
                return new GraphPoint(segment.End.X - dx * t, segment.End.Y - dy * t);
            }

            distance -= length;
        }

        throw new Xunit.Sdk.XunitException("The rendered path is shorter than the trim.");
    }

    private static GraphPoint PointForwardFromStart(RenderedEdgePath path, float distance)
    {
        foreach (var segment in path.Segments)
        {
            float dx = segment.End.X - segment.Start.X;
            float dy = segment.End.Y - segment.Start.Y;
            float length = MathF.Sqrt(dx * dx + dy * dy);
            if (length > distance)
            {
                float t = distance / length;
                return new GraphPoint(segment.Start.X + dx * t, segment.Start.Y + dy * t);
            }

            distance -= length;
        }

        throw new Xunit.Sdk.XunitException("The rendered path is shorter than the trim.");
    }

    /// <summary>
    /// Default width 2 gives a 10-unit head; the open arrow's arms start 1.4 heads back, so the
    /// line stops there rather than showing between them. The route is untouched: the tip still
    /// sits on the rendered endpoint.
    /// </summary>
    [Theory]
    [InlineData(GraphEdgeRouting.Straight, GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphEdgeRouting.Bezier, GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphEdgeRouting.Step, GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphEdgeRouting.SmoothStep, GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphEdgeRouting.Straight, GraphMarker.ArrowOpen, 14f)]
    [InlineData(GraphEdgeRouting.Bezier, GraphMarker.ArrowOpen, 14f)]
    [InlineData(GraphEdgeRouting.Step, GraphMarker.ArrowOpen, 14f)]
    [InlineData(GraphEdgeRouting.SmoothStep, GraphMarker.ArrowOpen, 14f)]
    public void TheStrokeStopsShortOfTheEndMarker(GraphEdgeRouting routing, GraphMarker marker, float extent)
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = routing;
        edge.MarkerEnd = marker;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var rendered = graph.RenderedPathFor(edge);
        var expected = PointBackFromEnd(rendered, extent);
        var last = EdgeStrokePoints(ctx)[^1];
        Assert.Equal(expected.X, last.X, 2);
        Assert.Equal(expected.Y, last.Y, 2);
        Assert.Equal(rendered.Segments[^1].End, graph.MarkerPlacementForTests(edge, atEnd: true)!.Value.Tip);
    }

    [Fact]
    public void TheStrokeStartsPastTheStartMarker()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Straight;
        edge.MarkerStart = GraphMarker.ArrowClosed;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var rendered = graph.RenderedPathFor(edge);
        var expected = PointForwardFromStart(rendered, 10f);
        var first = EdgeStrokePoints(ctx)[0];
        Assert.Equal(expected.X, first.X, 2);
        Assert.Equal(expected.Y, first.Y, 2);
        Assert.Equal(rendered.Segments[0].Start, graph.MarkerPlacementForTests(edge, atEnd: false)!.Value.Tip);
    }

    [Theory]
    [InlineData(GraphEdgeRouting.Straight)]
    [InlineData(GraphEdgeRouting.Bezier)]
    [InlineData(GraphEdgeRouting.Step)]
    [InlineData(GraphEdgeRouting.SmoothStep)]
    public void ABarMarkerLeavesTheStrokeAtTheEndpoint(GraphEdgeRouting routing)
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = routing;
        edge.MarkerEnd = GraphMarker.Bar;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var end = graph.RenderedPathFor(edge).Segments[^1].End;
        var last = EdgeStrokePoints(ctx)[^1];
        Assert.Equal(end.X, last.X, 3);
        Assert.Equal(end.Y, last.Y, 3);
    }

    /// <summary>A two-unit route: shorter than two heads plus the one-unit guard, so it is stroked whole.</summary>
    private sealed class TwoUnitRouter : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(150f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(152f, 100f)));
            return path;
        }
    }

    [Fact]
    public void APathShorterThanBothHeadsIsStrokedUntrimmed()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.CustomRouter = new TwoUnitRouter();
        edge.MarkerStart = GraphMarker.ArrowClosed;
        edge.MarkerEnd = GraphMarker.ArrowClosed;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var points = EdgeStrokePoints(ctx);
        Assert.Equal(2, points.Count);
        Assert.Equal((150f, 100f), points[0]);
        Assert.Equal((152f, 100f), points[1]);
    }

    /// <summary>The cut walks whole segments off the end before shortening the one it lands in.</summary>
    [Fact]
    public void TrimForMarkersWalksAcrossShortTrailingSegments()
    {
        RenderedEdgeSegment[] segments =
        [
            new(new GraphPoint(0f, 0f), new GraphPoint(10f, 0f), StartsSubpath: true),
            new(new GraphPoint(10f, 0f), new GraphPoint(14f, 0f), StartsSubpath: false),
            new(new GraphPoint(14f, 0f), new GraphPoint(16f, 0f), StartsSubpath: false),
        ];

        var trimmed = NodeGraph.TrimForMarkers(segments, startTrim: 0f, endTrim: 5f);

        Assert.Equal(2, trimmed.Count);
        Assert.Equal(new GraphPoint(10f, 0f), trimmed[1].Start);
        Assert.Equal(11f, trimmed[1].End.X, 3);
        Assert.Equal(0f, trimmed[1].End.Y, 3);
    }

    [Theory]
    [InlineData(GraphMarker.None, 0f)]
    [InlineData(GraphMarker.Arrow, 10f)]
    [InlineData(GraphMarker.ArrowOpen, 14f)]
    [InlineData(GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphMarker.TriangleHollow, 10f)]
    [InlineData(GraphMarker.DiamondFilled, 20f)]
    [InlineData(GraphMarker.DiamondHollow, 20f)]
    [InlineData(GraphMarker.Circle, 10f)]
    [InlineData(GraphMarker.CircleHollow, 10f)]
    [InlineData(GraphMarker.Square, 10f)]
    [InlineData(GraphMarker.Bar, 0f)]
    [InlineData(GraphMarker.CrowsFoot, 0f)]
    public void MarkerExtentMatchesThePainterAtTheReferenceWidth(GraphMarker marker, float expected)
    {
        Assert.Equal(expected, NodeGraph.MarkerExtent(marker, 2f), 3);
        Assert.Equal(expected * 2f, NodeGraph.MarkerExtent(marker, 4f), 3);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMarkerTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS0117: 'NodeGraph' does not contain a definition for 'TrimForMarkers'` (and `MarkerExtent`).

- [ ] **Step 3: Add MarkerExtent and the open-arrow depth constant**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeDecoration.cs`, directly after the `MarkerReferenceWidth` constant:

```csharp
    [ThemeExempt("how far back the open arrow's arms start, in head lengths - edge geometry, not themed chrome")]
    private const float OpenArrowDepth = 1.4f;

    /// <summary>
    /// How far back from the tip a marker reaches along the line, in graph units — the distance the
    /// stroke stops short so it cannot show through an open head or poke out beside a tapered one.
    /// Mirrors the <c>Back(...)</c> distances <see cref="PaintMarker"/> draws with; <see cref="GraphMarker.Bar"/>
    /// and <see cref="GraphMarker.CrowsFoot"/> sit across the line and want it to reach the end.
    /// </summary>
    [ThemeExempt("marker proportions relative to the base arrowhead - edge geometry, not themed chrome")]
    internal static float MarkerExtent(GraphMarker marker, float strokeWidth)
    {
        float scale = strokeWidth / MarkerReferenceWidth;
        float length = MarkerLength * scale;
        float half = MarkerHalfWidth * scale;
        return marker switch
        {
            GraphMarker.Arrow or GraphMarker.ArrowClosed or GraphMarker.TriangleHollow => length,
            GraphMarker.ArrowOpen => length * OpenArrowDepth,
            GraphMarker.DiamondFilled or GraphMarker.DiamondHollow => length * 2f,
            GraphMarker.Circle or GraphMarker.CircleHollow or GraphMarker.Square => half * 2f,
            _ => 0f,
        };
    }
```

In the same file, in `PaintMarker`'s `case GraphMarker.ArrowOpen:` block, replace `var farBase = Back(length * 1.4f);` with:

```csharp
                var farBase = Back(length * OpenArrowDepth);
```

- [ ] **Step 4: Trim the retained geometry**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`, replace the `Replay(RenderedEdgePath path, ...)` overload (lines 490-502) and `StrokeGeometryFor` (504-519) with:

```csharp
    private static void Replay(
        IReadOnlyList<RenderedEdgeSegment> segments,
        IPathBuilder builder,
        float scale,
        float offsetX,
        float offsetY
    )
    {
        bool positioned = false;
        foreach (var segment in segments)
        {
            if (!positioned || segment.StartsSubpath)
            {
                builder.MoveTo((segment.Start.X * scale) + offsetX, (segment.Start.Y * scale) + offsetY);
                positioned = true;
            }

            builder.LineTo((segment.End.X * scale) + offsetX, (segment.End.Y * scale) + offsetY);
        }
    }

    private static float ResolvedStrokeWidth(GraphEdge edge) => edge.Selected ? edge.StrokeWidth * 1.25f : edge.StrokeWidth;

    /// <summary>
    /// Returns a retained stroke geometry for a routed edge. The geometry remains in graph space,
    /// so the existing viewport transform continues to move and scale it without a rebuild.
    /// <para/>
    /// It is cut back under each marker head by the graph-unit width the head is drawn for — never
    /// the device-pixel floor <see cref="PaintEdge"/> applies to the line — so the cache stays
    /// zoom-independent. The rendered path itself is untouched: hit-testing, marker placement,
    /// bridges and the validator keep the full route.
    /// </summary>
    private IPathBuilder StrokeGeometryFor(IDrawingContext ctx, GraphEdge edge, RenderedEdgePath path)
    {
        if (_edgeStrokePaths.TryGetValue(edge.Id, out var cached))
            return cached;

        float width = ResolvedStrokeWidth(edge);
        var segments = TrimForMarkers(path.Segments, MarkerExtent(edge.MarkerStart, width), MarkerExtent(edge.MarkerEnd, width));
        var geometry = ctx.CreatePath();
        Replay(segments, geometry, 1f, 0f, 0f);
        _edgeStrokePaths.Add(edge.Id, geometry);
        EdgeStrokeGeometryBuildCountForTests++;
        return geometry;
    }

    [ThemeExempt("trim guard in graph units: a path this much longer than both trims keeps some line between the heads")]
    private const float MinTrimmedStrokeLength = 1f;

    /// <summary>
    /// The painted segments with <paramref name="startTrim"/> and <paramref name="endTrim"/> graph
    /// units removed from the two ends, walking whole segments off before shortening the one the
    /// cut lands in. A path too short to keep any line between the heads comes back untrimmed
    /// rather than reduced to a dot or turned inside out.
    /// </summary>
    internal static IReadOnlyList<RenderedEdgeSegment> TrimForMarkers(
        IReadOnlyList<RenderedEdgeSegment> segments,
        float startTrim,
        float endTrim
    )
    {
        if (segments.Count == 0 || (startTrim <= 0f && endTrim <= 0f))
            return segments;

        float total = 0f;
        foreach (var segment in segments)
            total += SegmentLength(segment);
        if (total < startTrim + endTrim + MinTrimmedStrokeLength)
            return segments;

        var trimmed = new List<RenderedEdgeSegment>(segments);

        float remaining = endTrim;
        while (remaining > 0f && trimmed.Count > 0)
        {
            var last = trimmed[^1];
            float length = SegmentLength(last);
            if (length > remaining)
            {
                trimmed[^1] = last with { End = PointToward(last.End, last.Start, remaining / length) };
                break;
            }

            remaining -= length;
            trimmed.RemoveAt(trimmed.Count - 1);
        }

        remaining = startTrim;
        while (remaining > 0f && trimmed.Count > 0)
        {
            var first = trimmed[0];
            float length = SegmentLength(first);
            if (length > remaining)
            {
                trimmed[0] = first with { Start = PointToward(first.Start, first.End, remaining / length) };
                break;
            }

            remaining -= length;
            trimmed.RemoveAt(0);
        }

        return trimmed;
    }

    private static float SegmentLength(RenderedEdgeSegment segment)
    {
        float dx = segment.End.X - segment.Start.X;
        float dy = segment.End.Y - segment.Start.Y;
        return MathF.Sqrt((dx * dx) + (dy * dy));
    }

    private static GraphPoint PointToward(GraphPoint from, GraphPoint to, float t) =>
        new(from.X + ((to.X - from.X) * t), from.Y + ((to.Y - from.Y) * t));
```

`Replay` always issues a `MoveTo` before the first segment (`!positioned`), so dropping a leading segment needs no `StartsSubpath` fix-up.

Then in `PaintEdge`, replace `float width = edge.Selected ? edge.StrokeWidth * 1.25f : edge.StrokeWidth;` with:

```csharp
        float width = ResolvedStrokeWidth(edge);
```

and in `PaintBridgeOverlays`, replace `float width = edge.Selected ? edge.StrokeWidth * 1.25f : edge.StrokeWidth;` (the line before `ctx.StrokePath(arc, color, width);`) with:

```csharp
            float width = ResolvedStrokeWidth(edge);
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMarkerTests|FullyQualifiedName~NodeGraphMarkerSetTests|FullyQualifiedName~NodeGraphEdgeRenderingTests|FullyQualifiedName~NodeGraphEdgeStyleTests|FullyQualifiedName~NodeGraphEdgeHitTestTests|FullyQualifiedName~NodeGraphGeometry"; dotnet build-server shutdown`
Expected: PASS. Hit-test and geometry-validator classes still pass because `RenderedPathFor` is unchanged. If an existing rendering test pins the stroke's bounding box on a marked edge, it now sees the trimmed box — read the failing assertion and update its expected extent by the head length rather than loosening the trim.

- [ ] **Step 6: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeDecoration.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs tests/Darkraise.Tests/Win32UI/NodeGraphMarkerTests.cs
git commit -m "feat(nodegraph): trim edge strokes under markers"
```

---

### Task 3: Evict the trimmed stroke on width and selection changes (spec item 8, eviction)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs:381-394` (new hook next to `OnEdgeRestyled`)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs:135` (`Selected`) and `:170-186` (`StrokeWidth` setter)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphMarkerTests.cs`

**Interfaces:**
- Consumes: Task 2's `StrokeGeometryFor` (reads `ResolvedStrokeWidth(edge)` on a cache miss), `NodeGraph.RemoveStrokeGeometry(string edgeId)` (private, `NodeGraph.EdgeRendering.cs:567`), `OnEdgeRestyled()` (increments `RestyleCountForTests` and invalidates), the Task 2 test helpers `EdgeStrokePoints` and `PointBackFromEnd`.
- Produces: `internal void NodeGraph.OnEdgeStrokeWidthChanged(GraphEdge edge)` — evicts only that edge's retained stroke geometry. `GraphEdge.StrokeWidth` calls it and then `OnEdgeRestyled()` (so `RestyleCountForTests` still rises by exactly one, which `NodeGraphEdgeModelTests.ChangingAPaintOnlyEdgeProperty_NotifiesTheGraph` pins); `GraphEdge.Selected` becomes a guarded property that calls it alone (selection code already repaints).

- [ ] **Step 1: Write the failing tests**

Append inside the `NodeGraphMarkerTests` class after `MarkerExtentMatchesThePainterAtTheReferenceWidth`:

```csharp
    // ── Eviction: the trim depends on the painted width, so width and selection rebuild it ──

    private static void RenderOnce(NodeGraph graph) => VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

    private static void AssertLastStrokePointIs(NodeGraph graph, GraphEdge edge, RecordingDrawingContext ctx, float extent)
    {
        var expected = PointBackFromEnd(graph.RenderedPathFor(edge), extent);
        var last = EdgeStrokePoints(ctx)[^1];
        Assert.Equal(expected.X, last.X, 2);
        Assert.Equal(expected.Y, last.Y, 2);
    }

    [Fact]
    public void ChangingTheStrokeWidthRebuildsTheTrimmedStroke()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Straight;
        edge.MarkerEnd = GraphMarker.ArrowClosed;
        RenderOnce(graph);
        int builds = graph.EdgeStrokeGeometryBuildCountForTests;
        RenderOnce(graph);
        Assert.Equal(builds, graph.EdgeStrokeGeometryBuildCountForTests);

        edge.StrokeWidth = 4f;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(builds + 1, graph.EdgeStrokeGeometryBuildCountForTests);
        AssertLastStrokePointIs(graph, edge, ctx, 20f);
    }

    [Fact]
    public void SelectingAndDeselectingTheEdgeRebuildsTheTrimmedStroke()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Straight;
        edge.MarkerEnd = GraphMarker.ArrowClosed;
        RenderOnce(graph);
        int builds = graph.EdgeStrokeGeometryBuildCountForTests;

        graph.SelectEdge(edge);
        var selected = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, selected, 800, 600);

        Assert.Equal(builds + 1, graph.EdgeStrokeGeometryBuildCountForTests);
        AssertLastStrokePointIs(graph, edge, selected, 12.5f);

        graph.ClearSelection();
        var cleared = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, cleared, 800, 600);

        Assert.Equal(builds + 2, graph.EdgeStrokeGeometryBuildCountForTests);
        AssertLastStrokePointIs(graph, edge, cleared, 10f);
    }

    [Fact]
    public void AWidthChangeIsStillARestyleNotAReroute()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        _ = graph.PathFor(edge);
        int reroutes = graph.EdgeGeometryRebuildCountForTests;
        int restyles = graph.RestyleCountForTests;

        edge.StrokeWidth = 3f;
        _ = graph.PathFor(edge);

        Assert.Equal(reroutes, graph.EdgeGeometryRebuildCountForTests);
        Assert.Equal(restyles + 1, graph.RestyleCountForTests);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMarkerTests"; dotnet build-server shutdown`
Expected: `ChangingTheStrokeWidthRebuildsTheTrimmedStroke` and `SelectingAndDeselectingTheEdgeRebuildsTheTrimmedStroke` FAIL on `Assert.Equal(builds + 1, ...)` — actual equals `builds` because the cached geometry survives. `AWidthChangeIsStillARestyleNotAReroute` passes already (it guards the next step).

- [ ] **Step 3: Add the hook and route both setters through it**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs`, directly before `internal void OnEdgeRestyled()`:

```csharp
    /// <summary>
    /// The retained stroke geometry is cut back under the marker heads by the width the line is
    /// painted at, so a change to that width — the authored one, or the selection multiplier —
    /// has to rebuild it. The route itself stands; this is narrower than <see cref="OnEdgeDecorated"/>.
    /// </summary>
    internal void OnEdgeStrokeWidthChanged(GraphEdge edge) => RemoveStrokeGeometry(edge.Id);
```

In `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`, replace

```csharp
    public bool Selected { get; internal set; }
```

with

```csharp
    private bool _selected;

    /// <summary>
    /// Whether this edge is in <see cref="NodeGraph.SelectedEdges"/>. Set only through
    /// <see cref="NodeGraph.SelectEdge"/> and its siblings — see <see cref="GraphNode.Selected"/>
    /// for why an externally set flag would strand itself. A selected edge paints 1.25x wider, and
    /// the stroke geometry is trimmed for that width, so the flip evicts it.
    /// </summary>
    public bool Selected
    {
        get => _selected;
        internal set
        {
            if (_selected == value)
                return;
            _selected = value;
            Owner?.OnEdgeStrokeWidthChanged(this);
        }
    }
```

The block above replaces both the old `<summary>` comment and the auto-property (its first two sentences are the old comment, kept verbatim). Then in the `StrokeWidth` setter replace `Owner?.OnEdgeRestyled();` with:

```csharp
            Owner?.OnEdgeStrokeWidthChanged(this);
            Owner?.OnEdgeRestyled();
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMarkerTests|FullyQualifiedName~NodeGraphEdgeModelTests|FullyQualifiedName~NodeGraphEdgeStyleTests|FullyQualifiedName~NodeGraphSelection|FullyQualifiedName~NodeGraphHandleTests"; dotnet build-server shutdown`
Expected: PASS, including `NodeGraphEdgeModelTests.ChangingAPaintOnlyEdgeProperty_NotifiesTheGraph("width")` (exactly one restyle) and `RestylingAnEdgeKeepsItsCachedGeometry`.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs tests/Darkraise.Tests/Win32UI/NodeGraphMarkerTests.cs
git commit -m "fix(nodegraph): rebuild trimmed strokes on width"
```

---

### Task 4: `Button.CustomIcon` (spec item 5, button half)

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/CustomIconPainter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Button.cs:108-153` (fields, new property, `IsIconOnly`), `:303-345` (paint), `:557-559` (measure)
- Test: `tests/Darkraise.Tests/Win32UI/ButtonCustomIconTests.cs`

**Interfaces:**
- Consumes: `IconPainter.Stroke(IDrawingContext, IconKind, float x, float y, float size, Color color, ...)` (internal static), `Button.IconSize` (default `16f`), `Tokens.SpacingSm`.
- Produces: `public delegate void CustomIconPainter(IDrawingContext ctx, float x, float y, float size, Color foreground);` (namespace `Darkraise.Win32UI.Controls`); `public CustomIconPainter? Button.CustomIcon { get; set; }`; `private bool Button.HasIcon` (= `CustomIcon is not null || Icon.HasValue`). Task 5 reuses the delegate type.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Win32UI/ButtonCustomIconTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ButtonCustomIconTests
{
    public ButtonCustomIconTests() => ThemeManager.Initialize();

    private static void Arrange(Button button)
    {
        button.IsVisualNode = true;
        var size = button.Measure(new Size(2000, 2000));
        button.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
    }

    private static RecordingDrawingContext Render(Button button)
    {
        Arrange(button);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(button, ctx, button.Width, button.Height);
        return ctx;
    }

    private static void FillSlot(IDrawingContext ctx, float x, float y, float size, Color foreground) =>
        ctx.FillRectangle(x, y, size, size, foreground);

    [Fact]
    public void CustomIcon_PaintsThroughTheDelegate_NotTheLucideStroke()
    {
        var button = new Button { Text = "Add", CustomIcon = FillSlot };

        var ctx = Render(button);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == button.IconSize && r.H == button.IconSize);
    }

    [Fact]
    public void CustomIcon_ReceivesTheIconSlotAndForeground()
    {
        float seenSize = 0f;
        Color seen = default;
        var button = new Button
        {
            Text = "Add",
            CustomIcon = (ctx, x, y, size, foreground) =>
            {
                seenSize = size;
                seen = foreground;
            },
        };

        Render(button);

        Assert.Equal(button.IconSize, seenSize);
        Assert.NotEqual(default(Color), seen);
    }

    [Fact]
    public void CustomIcon_WinsOverIcon()
    {
        var button = new Button
        {
            Text = "Add",
            Icon = IconKind.Plus,
            CustomIcon = FillSlot,
        };

        var ctx = Render(button);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == button.IconSize && r.H == button.IconSize);
    }

    [Fact]
    public void CustomIcon_ReservesTheSameWidthAsALucideIcon()
    {
        var textOnly = new Button { Text = "Continue" }.MeasureOverride(new Size(400, 400)).Width;
        var lucide = new Button { Text = "Continue", Icon = IconKind.Plus }.MeasureOverride(new Size(400, 400)).Width;
        var custom = new Button { Text = "Continue", CustomIcon = FillSlot }.MeasureOverride(new Size(400, 400)).Width;

        Assert.Equal(lucide, custom);
        Assert.True(custom > textOnly, $"{custom} !> {textOnly}");
    }

    [Fact]
    public void CustomIcon_Alone_MeasuresSquareLikeAnIconOnlyButton()
    {
        var measured = new Button { CustomIcon = FillSlot }.MeasureOverride(new Size(400, 400));

        Assert.Equal(ThemeManager.Current.Cell, measured.Height);
        Assert.Equal(measured.Height, measured.Width);
    }

    [Fact]
    public void CustomIcon_ChangesTheMeasuredWidthBothWays()
    {
        var button = new Button { Text = "Add" };
        var before = button.MeasureOverride(new Size(400, 400)).Width;

        button.CustomIcon = FillSlot;
        var after = button.MeasureOverride(new Size(400, 400)).Width;

        Assert.True(after > before, $"{after} !> {before}");
        button.CustomIcon = null;
        Assert.Equal(before, button.MeasureOverride(new Size(400, 400)).Width);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ButtonCustomIconTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS0117: 'Button' does not contain a definition for 'CustomIcon'`.

- [ ] **Step 3: Add the delegate and the property**

Create `src/Darkraise.Win32UI/Controls/CustomIconPainter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Paints a control's icon slot with something other than a Lucide <see cref="IconKind"/> — a
/// bitmap atlas cell, a consumer's own glyph set. The control passes the slot it would have
/// stroked the Lucide icon into and the foreground it would have used, so the two kinds of icon
/// are interchangeable in layout and colour.
/// </summary>
public delegate void CustomIconPainter(IDrawingContext ctx, float x, float y, float size, Color foreground);
```

In `src/Darkraise.Win32UI/Controls/Button.cs`, after the `_iconSize` field add:

```csharp
    private CustomIconPainter? _customIcon;
```

After the `IconSize` property (before `private bool IsIconOnly`), add the property and replace `IsIconOnly`:

```csharp
    /// <summary>Paints the icon slot in place of <see cref="Icon"/>; wins over it when both are set.</summary>
    public CustomIconPainter? CustomIcon
    {
        get => _customIcon;
        set
        {
            if (ReferenceEquals(_customIcon, value))
                return;
            _customIcon = value;
            Invalidate();
            RequestHostLayout(); // takes the icon's place in the measured width (and icon-only squares)
        }
    }

    private bool HasIcon => _customIcon is not null || Icon.HasValue;

    private bool IsIconOnly => HasIcon && string.IsNullOrEmpty(Text);
```

- [ ] **Step 4: Honour it in paint and measure**

In `OnPaintContent`, replace `bool hasIcon = Icon.HasValue;` with:

```csharp
        bool hasIcon = HasIcon;
```

and replace the `if (Icon is { } icon) { ... }` block with:

```csharp
        if (hasIcon)
        {
            float iconY = contentArea.Y + (contentArea.Height - IconSize) / 2f;
            if (_customIcon is { } custom)
                custom(ctx, iconX, iconY, IconSize, fg);
            else
                IconPainter.Stroke(ctx, Icon.Value, iconX, iconY, IconSize, fg);
        }
```

In `MeasureOverride`, replace the two `Icon.HasValue` reads:

```csharp
        int iconW = HasIcon ? (int)MathF.Ceiling(IconSize) : 0;
        int gap = HasIcon && !string.IsNullOrEmpty(Text) ? Tokens.SpacingSm : 0;
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ButtonCustomIconTests|FullyQualifiedName~ButtonSizeRampTests|FullyQualifiedName~BasicControlsTests"; dotnet build-server shutdown`
Expected: PASS. If `CustomIcon_PaintsThroughTheDelegate_NotTheLucideStroke` fails on `DoesNotContain StrokePath`, the button's own chrome is stroking a path in this variant — narrow the assertion to `r.Op == "StrokePath" && r.Thickness == 2f` (the Lucide stroke width) and note it in the commit body.

- [ ] **Step 6: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/CustomIconPainter.cs src/Darkraise.Win32UI/Controls/Button.cs tests/Darkraise.Tests/Win32UI/ButtonCustomIconTests.cs
git commit -m "feat(win32ui): add Button.CustomIcon painter slot"
```

---

### Task 5: `MenuItem.CustomIcon` painted by the shared menu renderer (spec item 5, menu half)

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/MenuItem.cs:8` (new property after `Icon`)
- Modify: `src/Darkraise.Win32UI/Controls/MenuRendering.cs:173-178` (paint branch) and `:231-246` (`DrawIcon` shares the slot maths)
- Test: `tests/Darkraise.Tests/Win32UI/MenuItemCustomIconTests.cs`

**Interfaces:**
- Consumes: Task 4's `CustomIconPainter`; `MenuRendering.Paint(IDrawingContext, IReadOnlyList<MenuItem>, int width, int startY, int highlightedIndex, SurfaceLevel host, ...)` — the one paint path used by `MenuPopup.OnPaintContent` (`MenuPopup.cs:606`, which `ContextMenu` and `Menu` drive) and `MenuItemsView.OnPaintContent` (`MenuItemsView.cs:88`, which `DropdownMenu` drives), so painting it here covers every menu; `MenuRendering.IconAreaWidth = 28` (the icon column is always reserved by `ContentWidth`, so measure needs no change).
- Produces: `public CustomIconPainter? MenuItem.CustomIcon { get; set; }`; `private const float MenuRendering.ItemIconSize = 16f`; `private static (float X, float Y) MenuRendering.IconSlot(int x, int y, int itemHeight)`.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Win32UI/MenuItemCustomIconTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MenuItemCustomIconTests
{
    public MenuItemCustomIconTests() => ThemeManager.Initialize();

    private static MenuItemsView View(params MenuItem[] items)
    {
        var v = new MenuItemsView(items) { IsVisualNode = true };
        new Popover().Add(v);
        var size = v.MeasureOverride(new Size(400, 600));
        v.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        return v;
    }

    private static RecordingDrawingContext Render(MenuItemsView v)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(v, ctx, v.Width, v.Height);
        return ctx;
    }

    private static void FillSlot(IDrawingContext ctx, float x, float y, float size, Color foreground) =>
        ctx.FillRectangle(x, y, size, size, foreground);

    [Fact]
    public void CustomIcon_PaintsThroughTheDelegate_NotTheLucideStroke()
    {
        var ctx = Render(View(new MenuItem { Text = "Open", CustomIcon = FillSlot }));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 16f && r.H == 16f);
    }

    [Fact]
    public void CustomIcon_ReceivesTheIconColumnSlotAndRowForeground()
    {
        float seenX = -1f,
            seenSize = 0f;
        Color seen = default;
        var item = new MenuItem
        {
            Text = "Open",
            CustomIcon = (ctx, x, y, size, foreground) =>
            {
                seenX = x;
                seenSize = size;
                seen = foreground;
            },
        };

        Render(View(item));

        // The Lucide icon is centred in the 28px icon column that starts 4px in: 4 + (28 - 16) / 2.
        Assert.Equal(10f, seenX);
        Assert.Equal(16f, seenSize);
        Assert.Equal(MenuRendering.ResolveForeground(item, ThemeManager.Current), seen);
    }

    [Fact]
    public void CustomIcon_WinsOverIcon()
    {
        var ctx = Render(
            View(
                new MenuItem
                {
                    Text = "Open",
                    Icon = IconKind.Plus,
                    CustomIcon = FillSlot,
                }
            )
        );

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 16f && r.H == 16f);
    }

    [Fact]
    public void ALucideIcon_StillStrokesWhenNoCustomIconIsSet()
    {
        var ctx = Render(View(new MenuItem { Text = "Open", Icon = IconKind.Plus }));

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }

    [Fact]
    public void ContentWidth_IsTheSameWithEitherKindOfIcon()
    {
        var lucide = MenuRendering.ContentWidth([new MenuItem { Text = "Open", Icon = IconKind.Plus }], null);
        var custom = MenuRendering.ContentWidth([new MenuItem { Text = "Open", CustomIcon = FillSlot }], null);

        Assert.Equal(lucide, custom);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~MenuItemCustomIconTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS0117: 'MenuItem' does not contain a definition for 'CustomIcon'`.

- [ ] **Step 3: Add the property and paint it**

In `src/Darkraise.Win32UI/Controls/MenuItem.cs`, after `public IconKind? Icon { get; set; }`:

```csharp
    /// <summary>Paints the icon column in place of <see cref="Icon"/>; wins over it when both are set.</summary>
    public CustomIconPainter? CustomIcon { get; set; }
```

In `src/Darkraise.Win32UI/Controls/MenuRendering.cs`, replace the `if (item.Icon.HasValue) { ... }` block inside `Paint` with:

```csharp
            if (item.CustomIcon is { } custom)
            {
                var (ix, iy) = IconSlot(4, y, itemHeight);
                custom(ctx, ix, iy, ItemIconSize, fgColor);
            }
            else if (item.Icon.HasValue)
            {
                var pathData = IconData.GetPathData(item.Icon.Value);
                if (pathData is not null)
                    DrawIcon(ctx, pathData, 4, y, itemHeight, fgColor);
            }
```

Replace the `DrawIcon` method with:

```csharp
    private const float ItemIconSize = 16f; // the Lucide glyph's edge inside the 28px icon column

    private static (float X, float Y) IconSlot(int x, int y, int itemHeight) =>
        (x + (IconAreaWidth - ItemIconSize) / 2f, y + (itemHeight - ItemIconSize) / 2f);

    private static void DrawIcon(IDrawingContext ctx, string pathData, int x, int y, int itemHeight, Color color)
    {
        var (ix, iy) = IconSlot(x, y, itemHeight);
        float scale = ItemIconSize / 24f;

        var state = ctx.SaveState();
        ctx.Translate(ix, iy);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(path, color, 2f, lineCap: NativeConstants.LineCapRound, lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }
```

(`24f` and `2f` are the same literals the method carries today — the Lucide grid and stroke width — and DRUI020 does not classify `scale`/`thickness` parameters; leave them as they are.)

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~MenuItemCustomIconTests|FullyQualifiedName~DropdownMenuTests|FullyQualifiedName~MenuTests|FullyQualifiedName~MenuRenderingEllipsisTests|FullyQualifiedName~MenuItemColorTests|FullyQualifiedName~ContextMenu"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/MenuItem.cs src/Darkraise.Win32UI/Controls/MenuRendering.cs tests/Darkraise.Tests/Win32UI/MenuItemCustomIconTests.cs
git commit -m "feat(win32ui): paint MenuItem.CustomIcon in menus"
```

---

### Task 6: Whole-solution build and full suite

**Files:**
- No source changes expected. Test: the whole `tests/Darkraise.Tests` project.

**Interfaces:**
- Consumes: Tasks 1-5.
- Produces: a green framework suite on `feat/nodegraph-canvas-trim-seams`, the gate the modder branch `feat/script-canvas-trim` builds on (spec "Order of work" step 1).

- [ ] **Step 1: Build the whole solution**

Run: `dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown`
Expected: `0 Error(s)`. A DRUI020 error here means a new numeric literal landed in a flagged position — move it to a `[ThemeExempt]` constant in the NodeGraph folder (or a `const` in `MenuRendering`) rather than suppressing the rule.

- [ ] **Step 2: Run the full test suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown`
Expected: every test passes. If a test outside the classes named above fails, it is pinning stroke geometry of a marked edge, a `Selected`-driven `RestyleCountForTests`, or a `Button`/`MenuItem` measurement; read the assertion, decide whether it pinned the defect this plan fixes, and update the expectation in the same commit as the reason.

- [ ] **Step 3: Confirm nothing is left running and report**

Run: `Get-Process -Name dotnet,VBCSCompiler,MSBuild -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,StartTime`
Expected: no processes started by this session remain (the shutdown calls above end the compiler servers; kill by PID only what you started). Then report the branch name and the five commits; do not merge or push.

---

## Self-review

**Spec coverage.** Item 4 framework: option + default `1f` + `0` disables + `PaintEdge` floor after the selected multiplier + line-only + tests at zoom 0.25 / 2 / option 0 → Task 1. Item 5 framework: delegate, `Button.CustomIcon` in paint and measure (`IsIconOnly`, `iconW`, gap) → Task 4; `MenuItem.CustomIcon` painted by the shared renderer used by `MenuPopup` (`ContextMenu`/`Menu`) and `MenuItemsView` (`DropdownMenu`) → Task 5; framework test "a CustomIcon button paints no IconPainter stroke and reserves icon width" → Task 4 steps 1. Item 8 framework: trimmed copy in `StrokeGeometryFor`, `RenderedEdgePath` untouched, `MarkerExtent` per marker, graph-unit width ×1.25 when selected, short-path rule, tests per router with `ArrowClosed`/`ArrowOpen`, `Bar` at the end, two-unit edge untrimmed → Task 2; `StrokeWidth` and `Selected` evict and the `EdgeStrokeGeometryBuildCountForTests` tests → Task 3. Order of work step 1 (branch, suite green) → Global Constraints + Task 6.

**Placeholder scan.** No "TBD", "similar to", or "add handling" steps; every code step carries the code.

**Type consistency.** `CustomIconPainter` (Task 4) is the type `MenuItem.CustomIcon` uses (Task 5). `ResolvedStrokeWidth`, `TrimForMarkers`, `MarkerExtent`, `SegmentLength`, `PointToward` are defined in Task 2 and referenced only there and in Task 3's description. `OnEdgeStrokeWidthChanged` is defined and consumed in Task 3. Test helpers `EdgeStrokePoints`, `PointBackFromEnd`, `PointForwardFromStart` are defined in Task 2 and reused by Task 3 in the same class; `Paint`/`EdgeStrokeThickness` live in `NodeGraphEdgeStyleTests` (Task 1) only.
