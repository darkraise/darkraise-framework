# Win32UI Organic v3 Reference-Planar Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a deterministic, reference-shaped Organic layout and unified edge-routing pipeline with exact zero-overlap geometry, crossing-free planar components, bridged non-planar crossings, and mandatory `begin.svr` visual comparison.

**Architecture:** Exact geometry and relative presentation footprints form the shared foundation. Organic layout decomposes the graph into rigid reference-style bodies, preserves a planar embedding while placing the body quotient graph, packs islands onto a stable 1.25 landscape sheet, then routes every edge through one indexed geometry model and validates the final stored-coordinate result before commit.

**Tech Stack:** C# 14, .NET 10, Darkraise.Win32UI retained controls, xUnit, deterministic graph algorithms, PowerShell acceptance harnesses. No external layout or routing package.

**Spec:** `docs/superpowers/specs/2026-08-27-win32ui-organic-v3-reference-planar-design.md`

**Reference basis:** spec §17 records the verified yWorks Layout Styles demo, OrganicLayout, OrganicEdgeRouter, node-margin, and layout-stage sources. Tasks 2–11 deliberately mirror their useful separation of margins, substructures, components, ports, self-loops/parallel lanes, and post-layout routing, while adding strict deterministic validation because yFiles' organic node-edge avoidance is documented as best-effort rather than guaranteed.

## Global Constraints

- Work in the existing paired `feat/organic-v2` branches because Darkraise Modder's project references the sibling `darkraise-framework` checkout directly; preserve all user-owned untracked PNG files.
- Follow red-green-refactor for every production behavior. Run each named test before implementation and confirm the expected failure.
- Preserve `LayoutResult.Positions[id]` and script positions as the actual card/content top-left.
- Preserve RScript semantic ordering, byte-identical compilation, verify-before-commit, rollback, and one-command undo.
- Layout output must not depend on viewport size, hash order, wall-clock cutoffs, thread scheduling, previous layout, or link style.
- Planar components require zero node overlaps, footprint overlaps, edge-node intersections, collinear edge overlaps, and proper crossings.
- Non-planar components require zero node/edge overlaps and zero unmarked crossings; each proper crossing has one jump bridge.
- Shared endpoints are allowed. Shared interior edge geometry is forbidden.
- Release layout plus routing plus exact validation must be at most 150 ms on the documented 1,242-node script-shaped fixture, measured as a warmed best of three in a non-parallel test.
- `begin.svr` acceptance uses six 2400×1500 captures and mandatory owner comparison with `D:\Repositories\Personal\darkraise-modder\rscript_reference.png`.
- Framework focused tests use `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-restore -m:1 -nr:false --filter "FullyQualifiedName~<ClassName>"`.
- Build the modder with `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug -m:1 -nr:false` and run its environment-gated executable with `Start-Process -Wait -WindowStyle Hidden`.

## File and responsibility map

Framework additions under `src/Darkraise.Win32UI/`:

- `Layout/Graph/GraphGeometry.cs` — exact segment, polyline, rectangle, and intersection classification.
- `Layout/Graph/GraphSpatialIndex.cs` — deterministic uniform spatial index used by routing and validation.
- `Layout/Graph/OrganicDecomposer.cs` — Organic hints, islands, reference substructures, rigid bodies, and quotient edges.
- `Layout/Graph/PlanarEmbedding.cs` — left-right planarity test and cyclic embedding.
- `Layout/Graph/PlanarGridSeed.cs` — crossing-free deterministic point seed for embedded biconnected blocks.
- `Layout/Graph/OrganicBodyCompactor.cs` — bounded embedding-preserving body stress and clearance expansion.
- `Layout/Graph/OrganicIslandPacker.cs` — stable reference-shaped skyline/free-rectangle packing.
- `Controls/NodeGraph/GraphGeometryMetrics.cs` — whole-graph issues and metrics covering every rendered edge.
- `Controls/NodeGraph/GraphGeometryValidator.cs` — authoritative indexed validator.
- `Controls/NodeGraph/UnifiedEdgeRouter.cs` — port candidates, straight/visibility/corridor candidates, route cost, and bounded local retry.
- `Controls/NodeGraph/GraphBridge.cs` — jump-bridge model for retained non-planar crossings.

Framework modifications:

- `Layout/Graph/LayoutNode.cs`, `LayoutGraph.cs`, `GraphRect.cs` — relative clearance rectangles.
- `Layout/Graph/OrganicLayout.cs`, `OrganicLayoutOptions.cs`, `LayoutResult.cs`, `ComponentLayout.cs` — orchestration, generic hints, rigid-group output, and stable packing.
- `Controls/NodeGraph/GraphNode.cs`, `GraphEdge.cs`, `NodeGraph.CorridorRouting.cs`, `NodeGraph.EdgeRendering.cs` — relative obstacles, unified routes, bridges, invalidation, and authoritative metrics.
- `Controls/NodeGraph/EdgeRoutingMetrics.cs` — compatibility wrapper or clearly router-local naming.

Modder additions under `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\`:

- `Services/Scripts/ScriptLayoutFootprint.cs` — card size plus relative clearance conversion.
- `Services/Scripts/ScriptArrangeFinalizer.cs` — stored-coordinate rigid correction, reprojection, route build, and exact validation.
- `Services/Scripts/ScriptReferenceSimilarity.cs` — positive-scale/translation alignment and reference-composition metrics.
- `Services/Scripts/ScriptReferenceContactSheet.cs` — six-capture comparison sheet and metric captions.

Modder modifications:

- `Services/Scripts/ScriptLayoutMetrics.cs`, `ScriptLayoutGraph.cs`, `ScriptArrange.cs`, `ScriptArrangeTest.cs`.
- `Views/Studio/ScriptCardMetrics.cs`, `ScriptGraphProjection.cs`, `ScriptGraphView.cs`, `ConfigsRoom.cs`.
- `Services/Scripts/ScriptViewTest.cs`.

## Spec coverage

| Approved design requirement | Implemented and gated by |
|---|---|
| Relative content/clearance geometry and exact predicates (§4) | Tasks 1–4 |
| Deterministic islands, declarations, cascades, rings, fans, and rigid bodies (§5) | Tasks 5, 8, 9 |
| Planar embedding, crossing-free seed, maximal planar subgraph, residual edges (§6) | Tasks 6–8, 11 |
| Stable 1.25 landscape island packing independent of viewport/link style (§7) | Task 9 |
| Unified ports, Straight/Auto/Step candidates, lanes, bounded retry, bridges (§8) | Tasks 10–11 |
| Whole-graph validation over actual rendered paths (§9) | Tasks 4, 11, 12 |
| Stored-coordinate repair, semantic/undo safety, identical positions for link styles (§10) | Tasks 3, 12, 14 |
| Determinism and the warmed Release 1,242-node / 150 ms gate (§11) | Tasks 1, 5–11, 14 |
| Six `begin.svr` captures, numeric similarity proxy, contact sheet, owner visual approval (§12) | Tasks 13–14 |
| Migration without deleting old paths before equivalent gates (§15) | Task 14 |

---

### Task 1: Exact graph geometry and deterministic spatial index

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/GraphGeometry.cs`
- Create: `src/Darkraise.Win32UI/Layout/Graph/GraphSpatialIndex.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/GraphGeometryTests.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/GraphSpatialIndexTests.cs`

**Interfaces:**
- Consumes: `GraphPoint`, `GraphRect`.
- Produces: `SegmentIntersectionKind`, `GraphGeometry.SegmentIntersectsRect`, `GraphGeometry.IntersectSegments`, `GraphGeometry.PolylineIntersectsRect`, `GraphGeometry.PolylineIntersections`, and `GraphSpatialIndex<T>`.

- [ ] **Step 1: Write failing exact-geometry tests**

Add tests with these assertions:

```csharp
[Theory]
[InlineData(0, 0, 10000, 0, 100, -10, 100, 20, true)]
[InlineData(0, 0, 10000, 0, 100, 1, 100, 20, false)]
public void LongSegmentUsesExactRectangleIntersection(
    float ax, float ay, float bx, float by,
    float rx, float ry, float rw, float rh,
    bool expected)
{
    Assert.Equal(expected, GraphGeometry.SegmentIntersectsRect(
        new(ax, ay), new(bx, by), new(rx, ry, rw, rh)));
}

[Fact]
public void SegmentClassificationSeparatesSharedEndpointsCrossingsAndOverlap()
{
    Assert.Equal(SegmentIntersectionKind.SharedEndpoint,
        GraphGeometry.IntersectSegments(new(0, 0), new(10, 0), new(10, 0), new(10, 10)));
    Assert.Equal(SegmentIntersectionKind.Proper,
        GraphGeometry.IntersectSegments(new(0, 0), new(10, 10), new(0, 10), new(10, 0)));
    Assert.Equal(SegmentIntersectionKind.CollinearOverlap,
        GraphGeometry.IntersectSegments(new(0, 0), new(10, 0), new(5, 0), new(15, 0)));
}
```

- [ ] **Step 2: Run the geometry tests and verify RED**

Run the focused command with `GraphGeometryTests`.
Expected: compile failure because `GraphGeometry` and `SegmentIntersectionKind` do not exist.

- [ ] **Step 3: Implement exact predicates**

Create:

```csharp
internal enum SegmentIntersectionKind
{
    None,
    SharedEndpoint,
    Proper,
    CollinearOverlap,
}

internal static class GraphGeometry
{
    public static bool SegmentIntersectsRect(GraphPoint a, GraphPoint b, GraphRect rect);

    public static SegmentIntersectionKind IntersectSegments(
        GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d);

    public static bool PolylineIntersectsRect(
        IReadOnlyList<GraphPoint> points, GraphRect rect);

    public static IReadOnlyList<(int A, int B, SegmentIntersectionKind Kind)> PolylineIntersections(
        IReadOnlyList<GraphPoint> a, IReadOnlyList<GraphPoint> b);
}
```

Use orientation/cross-product predicates with a single documented epsilon of `1e-4f`. Implement rectangle intersection with slab clipping so long segments cannot skip small rectangles. Tangency counts as intersection for obstacle clearance; endpoint-node exemptions belong to the validator, not these predicates.

- [ ] **Step 4: Write and run failing spatial-index tests**

```csharp
[Fact]
public void QueryReturnsOnlyIntersectingCellsInStableInsertionOrder()
{
    var index = new GraphSpatialIndex<string>(32f);
    index.Add("far", new GraphRect(100, 100, 10, 10));
    index.Add("first", new GraphRect(0, 0, 20, 20));
    index.Add("second", new GraphRect(16, 0, 20, 20));
    Assert.Equal(["first", "second"], index.Query(new GraphRect(8, 0, 20, 20)));
}
```

Expected: compile failure because `GraphSpatialIndex<T>` does not exist.

- [ ] **Step 5: Implement the spatial index and verify GREEN**

Implement `Add(T, GraphRect)`, `Clear()`, and `Query(GraphRect)` using integer cell coordinates and insertion ordinals. Deduplicate candidates with an ordinal bit/set and return them in ordinal order. Run both new test classes and the existing `CorridorMapTests`.

- [ ] **Step 6: Commit**

```powershell
git add src/Darkraise.Win32UI/Layout/Graph/GraphGeometry.cs src/Darkraise.Win32UI/Layout/Graph/GraphSpatialIndex.cs tests/Darkraise.Tests/Win32UI/Layout/GraphGeometryTests.cs tests/Darkraise.Tests/Win32UI/Layout/GraphSpatialIndexTests.cs
git commit -m "feat(nodegraph): add exact indexed graph geometry"
```

### Task 2: Relative node clearance in layout and NodeGraph

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/LayoutNode.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/LayoutGraph.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/LayoutGraphTests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs`

**Interfaces:**
- Consumes: Task 1 geometry.
- Produces: `LayoutNode.Clearance`, `LayoutGraph.ClearanceOf(string)`, `GraphNode.RelativeObstacle`, and `GraphNode.ObstacleBounds`.

- [ ] **Step 1: Write failing layout-clearance tests**

```csharp
[Fact]
public void FootprintUsesClearanceRelativeToCardTopLeft()
{
    var graph = new LayoutGraph(
        [new LayoutNode("a", new(36, 36), Clearance: new GraphRect(-12, 0, 60, 55))], []);
    Assert.Equal(new GraphRect(-12, 0, 60, 55), graph.Footprint("a"));
}

[Fact]
public void AttachedClearancesUnionAtTheirStoredOffsets()
{
    var graph = new LayoutGraph([
        new LayoutNode("a", new(40, 20)),
        new LayoutNode("label", new(10, 10), "a", new(-15, 25), new(-2, -1, 14, 12)),
    ], []);
    Assert.Equal(new GraphRect(-17, 0, 57, 36), graph.Footprint("a"));
}
```

- [ ] **Step 2: Run `LayoutGraphTests` and verify RED**

Expected: compile failure because the `Clearance` constructor argument does not exist.

- [ ] **Step 3: Implement layout clearance without breaking existing call sites**

Use this compatible record shape:

```csharp
public sealed record LayoutNode(
    string Id,
    GraphSize Size,
    string? ParentId = null,
    GraphPoint Offset = default,
    GraphRect? Clearance = null)
{
    public GraphRect OwnClearance => Clearance ?? new GraphRect(0, 0, Size.Width, Size.Height);
}
```

Start `LayoutGraph.Footprint` from `OwnClearance`. Preserve attached offsets exactly.

- [ ] **Step 4: Write a failing NodeGraph obstacle test**

Create two nodes whose card boxes clear but whose `RelativeObstacle` rectangles overlap a routed link. Assert that the route searches around the expanded obstacle and invalidates when the property changes.

Expected: compile failure because `RelativeObstacle` does not exist.

- [ ] **Step 5: Implement GraphNode relative obstacles and route invalidation**

Add:

```csharp
public GraphRect? RelativeObstacle { get; set; }

internal GraphRect ObstacleBounds => RelativeObstacle is { } relative
    ? new GraphRect(X + relative.X, Y + relative.Y, relative.Width, relative.Height)
    : new GraphRect(X, Y, EffectiveWidth, EffectiveHeight);
```

Use the repository's property/invalidation pattern rather than an auto-property: a change evicts routes and invalidates the graph. Replace card-box construction in `BuildCorridorRoutes` with `ObstacleBounds`.

- [ ] **Step 6: Run focused tests and commit**

Run `LayoutGraphTests|NodeGraphCorridorRoutingTests`; expected all pass.

```powershell
git add src/Darkraise.Win32UI/Layout/Graph/LayoutNode.cs src/Darkraise.Win32UI/Layout/Graph/LayoutGraph.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs tests/Darkraise.Tests/Win32UI/Layout/LayoutGraphTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs
git commit -m "feat(nodegraph): carry relative presentation clearance"
```

### Task 3: Modder footprint origin integration

**Files:**
- Create: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptLayoutFootprint.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptLayoutMetrics.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptLayoutGraph.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Views\Studio\ScriptGraphView.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Views\Studio\ScriptGraphProjection.cs`
- Test: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptArrangeTest.cs`
- Test: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptViewTest.cs`

**Interfaces:**
- Consumes: `LayoutNode.Clearance`, `GraphNode.RelativeObstacle` from Task 2.
- Produces: `ScriptLayoutFootprint`, `ScriptLayoutMetrics.Measure`, `FootprintOf`, `SizeOf`, exact layout-node clearance, and exact rendered obstacle assignment.

- [ ] **Step 1: Add failing modder suite checks**

Add a Simple-mode object with a label wider than its 36×36 card and assert:

```csharp
var footprint = view.MetricsForTest().FootprintOf(node);
Check("simple-footprint-keeps-card-origin",
    footprint.CardWidth == 36
    && footprint.Clearance.X < 0
    && footprint.Clearance.Width > 36);
Check("projection-carries-simple-obstacle",
    view.Graph.Nodes[node.Id.ToString()]!.RelativeObstacle == footprint.Clearance);
```

Add an arrange fixture with two vertically adjacent Simple cards and assert their translated clearance rectangles do not overlap.

- [ ] **Step 2: Run `MODDER_SCRIPTARRANGETEST` and `MODDER_SCRIPTVIEWTEST` and verify RED**

Expected: build failure because `ScriptLayoutFootprint` and `FootprintOf` do not exist.

- [ ] **Step 3: Implement the footprint value and metrics contract**

```csharp
internal readonly record struct ScriptLayoutFootprint(
    int CardWidth,
    int CardHeight,
    GraphRect Clearance)
{
    public static ScriptLayoutFootprint FromMetrics(
        int cardWidth, int cardHeight,
        int footprintWidth, int footprintHeight,
        int offsetX, int offsetY) =>
        new(cardWidth, cardHeight,
            new GraphRect(-offsetX, -offsetY, footprintWidth, footprintHeight));
}
```

Replace the tuple delegate with this unambiguous contract:

```csharp
public sealed record ScriptLayoutMetrics(
    Func<ScriptObject, ScriptLayoutFootprint> Measure,
    int ColumnGap,
    int RowGap,
    ScriptCanvasScale Scale)
{
    internal ScriptLayoutFootprint FootprintOf(ScriptObject value) => Measure(value);

    internal (int Width, int Height) SizeOf(ScriptObject value)
    {
        var rect = Measure(value).Clearance;
        return ((int)MathF.Ceiling(rect.Width), (int)MathF.Ceiling(rect.Height));
    }
}
```

Update every existing `metrics.Size(object)` or cached `.Size` delegate to `metrics.SizeOf(object)` or `metrics.SizeOf`. This avoids a method/property name collision and keeps old width/height comparisons explicit.

- [ ] **Step 4: Wire layout and projection from the same footprint**

`ScriptLayoutGraph.Build` creates `LayoutNode` with actual card size and `Clearance`. `ScriptGraphProjection` assigns the same relative rectangle to `GraphNode.RelativeObstacle`. `ScriptGraphView.Metrics` must consume all four values from `ScriptCardMetrics.Footprint`; it may not discard offsets.

- [ ] **Step 5: Build, run both gated suites, and commit in the modder repo**

Expected: zero failure lines and the new checks PASS.

```powershell
git add src/DarkraiseModder/Services/Scripts/ScriptLayoutFootprint.cs src/DarkraiseModder/Services/Scripts/ScriptLayoutMetrics.cs src/DarkraiseModder/Services/Scripts/ScriptLayoutGraph.cs src/DarkraiseModder/Views/Studio/ScriptGraphView.cs src/DarkraiseModder/Views/Studio/ScriptGraphProjection.cs src/DarkraiseModder/Services/Scripts/ScriptArrangeTest.cs src/DarkraiseModder/Services/Scripts/ScriptViewTest.cs
git commit -m "fix(studio): preserve script card footprint origins"
```

### Task 4: Authoritative whole-graph geometry validation

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphGeometryMetrics.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphGeometryValidator.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/EdgeRoutingMetrics.cs`
- Create: `tests/Darkraise.Tests/Win32UI/NodeGraphGeometryValidatorTests.cs`

**Interfaces:**
- Consumes: exact geometry/index and `GraphNode.ObstacleBounds`.
- Produces: `GraphGeometryIssueKind`, `GraphGeometryIssue`, `GraphGeometryMetrics`, `NodeGraph.ValidateGeometry()`, and `NodeGraph.LastGeometryMetrics`.

- [ ] **Step 1: Write failing all-style validator tests**

Build three equal graphs using Straight, SmoothStep, and a custom straight router, with one middle obstacle. Assert every style reports one edge-node intersection. Add separate fixtures for node overlap, collinear edge overlap, proper crossing, and shared endpoint exemption.

```csharp
var metrics = graph.ValidateGeometry();
Assert.Equal(1, metrics.EdgeNodeIntersections);
Assert.Contains(metrics.Issues, i =>
    i.Kind == GraphGeometryIssueKind.EdgeNode && i.PrimaryId == "e" && i.SecondaryId == "middle");
```

- [ ] **Step 2: Run `NodeGraphGeometryValidatorTests` and verify RED**

Expected: compile failure because `ValidateGeometry` does not exist.

- [ ] **Step 3: Implement whole-graph issue and metric records**

```csharp
public enum GraphGeometryIssueKind
{
    NodeNode,
    FootprintFootprint,
    EdgeNode,
    EdgeOverlap,
    Crossing,
    UnmarkedCrossing,
}

public sealed record GraphGeometryIssue(
    GraphGeometryIssueKind Kind,
    string PrimaryId,
    string SecondaryId,
    GraphPoint At);

public sealed record GraphGeometryMetrics(
    int NodeOverlaps,
    int FootprintOverlaps,
    int EdgeNodeIntersections,
    int EdgeOverlaps,
    int Crossings,
    int UnmarkedCrossings,
    int Bridges,
    int Bends,
    float EdgeLength,
    long ElapsedMs,
    IReadOnlyList<GraphGeometryIssue> Issues);
```

- [ ] **Step 4: Implement validation over actual rendered paths**

Expose an internal `RenderedPathFor(GraphEdge)` that returns the same polyline used by painting after custom routers, waypoints, corridor routes, and bridges. Index node obstacles and route segment bounds. Exempt only each edge's own endpoint obstacles and segment pairs sharing the same endpoint. Set `LastGeometryMetrics` from `ValidateGeometry`.

Keep `EdgeRoutingMetrics` router-local and update its XML summary to say it excludes ineligible routes. No UI or capture code may call it whole-graph geometry.

- [ ] **Step 5: Run validator and existing routing/rendering tests, then commit**

Run filters `NodeGraphGeometryValidatorTests|NodeGraphCorridorRoutingTests|NodeGraphEdgeRenderingTests|CorridorRouterTests`; expected all pass.

```powershell
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphGeometryMetrics.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphGeometryValidator.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs src/Darkraise.Win32UI/Controls/NodeGraph/EdgeRoutingMetrics.cs tests/Darkraise.Tests/Win32UI/NodeGraphGeometryValidatorTests.cs
git commit -m "feat(nodegraph): validate every rendered graph edge"
```

### Task 5: Extract deterministic Organic decomposition

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicDecomposer.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/LayoutResult.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicDecomposerTests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`

**Interfaces:**
- Consumes: existing `OrganicSubstructures`, graph rank, fan hints, attachments, and order constraints.
- Produces: `OrganicLayoutHint`, `OrganicBodyKind`, `OrganicBody`, `OrganicBodyEdge`, `OrganicIsland`, `OrganicDecomposition`, `LayoutRigidGroup`, and `OrganicDecomposer.Decompose`.

- [ ] **Step 1: Write failing decomposition tests**

Use a fixture containing one cascade, one three-node ring, one full fan, one shared child, and a disconnected pair. Assert exact body membership, body kinds, quotient edges, island membership, and stable order across two calls.

```csharp
var result = OrganicDecomposer.Decompose(graph, id => hints[id]);
Assert.Equal(2, result.Islands.Count);
Assert.Contains(result.Bodies, b => b.Kind == OrganicBodyKind.Ring
    && b.NodeIndices.Select(i => graph.Nodes[i].Id).SequenceEqual(["r1", "r2", "r3"]));
Assert.Equal(result, OrganicDecomposer.Decompose(graph, id => hints[id]));
```

- [ ] **Step 2: Run `OrganicDecomposerTests` and verify RED**

Expected: compile failure because the decomposition API does not exist.

- [ ] **Step 3: Implement focused records and extraction**

```csharp
public enum OrganicLayoutHint { Auto, Cascade, Ring, FanEast, FanFull, Residual }

internal enum OrganicBodyKind { Declaration, Cascade, Ring, FanEast, FanFull, Residual, Lone }

internal sealed record OrganicBody(
    int Id,
    OrganicBodyKind Kind,
    IReadOnlyList<int> NodeIndices,
    int Rank);

internal sealed record OrganicBodyEdge(
    int Id,
    int SourceBody,
    int TargetBody,
    IReadOnlyList<int> OriginalEdges,
    bool PreferredFlow);

internal sealed record OrganicIsland(
    int Id,
    IReadOnlyList<int> Bodies,
    IReadOnlyList<int> BodyEdges,
    int Rank);

internal sealed record OrganicDecomposition(
    IReadOnlyList<OrganicBody> Bodies,
    IReadOnlyList<OrganicBodyEdge> BodyEdges,
    IReadOnlyList<OrganicIsland> Islands,
    IReadOnlyList<int> BodyOfNode);

public sealed record LayoutRigidGroup(
    int BodyId,
    int IslandId,
    IReadOnlyList<string> NodeIds);

internal static class OrganicDecomposer
{
    public static OrganicDecomposition Decompose(
        LayoutGraph graph,
        Func<string, OrganicLayoutHint> hintOf);
}
```

Move body classification and ownership logic out of `OrganicLayout.Compute` without changing positions yet. Sort every collection explicitly by graph rank then stable id. Add optional `RigidGroups` to `LayoutResult`, defaulting to an empty list so existing layouts and call sites remain source-compatible; Organic maps every body/island to one `LayoutRigidGroup`.

- [ ] **Step 4: Rewire OrganicLayout and verify no behavior drift**

Use the decomposition output in the existing placer. Run `OrganicDecomposerTests|OrganicLayoutTests|OrganicCascadeTests|OrganicSimulationTests|LayoutPropertyTests`; expected all pass without updating old expected coordinates except where the new public characterization names the extracted bodies.

- [ ] **Step 5: Commit**

```powershell
git add src/Darkraise.Win32UI/Layout/Graph/OrganicDecomposer.cs src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs src/Darkraise.Win32UI/Layout/Graph/LayoutResult.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicDecomposerTests.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs
git commit -m "refactor(layout): extract organic islands and rigid bodies"
```

### Task 6: Deterministic planarity test and cyclic embedding

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/PlanarEmbedding.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/PlanarEmbeddingTests.cs`

**Interfaces:**
- Consumes: body count and simple undirected quotient edges.
- Produces: `PlanarEdge`, `PlanarEmbeddingResult`, and `PlanarEmbedding.Compute`, including the maximal planar subgraph used by Tasks 7–11.

- [ ] **Step 1: Write failing planarity fixtures**

```csharp
[Fact]
public void TreesCyclesGridsAndK4ArePlanar()
{
    Assert.True(PlanarEmbedding.Compute(4, Edges((0,1),(1,2),(2,3))).InputIsPlanar);
    Assert.True(PlanarEmbedding.Compute(4, Edges((0,1),(1,2),(2,3),(3,0))).InputIsPlanar);
    Assert.True(PlanarEmbedding.Compute(4, Edges((0,1),(0,2),(0,3),(1,2),(1,3),(2,3))).InputIsPlanar);
}

[Theory]
[MemberData(nameof(NonPlanarGraphs))]
public void K5AndK33AreNonPlanar(int count, PlanarEdge[] edges) =>
    Assert.False(PlanarEmbedding.Compute(count, edges).InputIsPlanar);

[Fact]
public void RotationIsDeterministicAndContainsEveryIncidentEdgeOnce()
{
    var a = PlanarEmbedding.Compute(9, ThreeByThreeGrid());
    var b = PlanarEmbedding.Compute(9, ThreeByThreeGrid().Reverse().ToArray());
    Assert.Equal(a.Rotation, b.Rotation);
}
```

- [ ] **Step 2: Run `PlanarEmbeddingTests` and verify RED**

Expected: compile failure because `PlanarEmbedding` does not exist.

- [ ] **Step 3: Implement the left-right planarity test**

```csharp
internal readonly record struct PlanarEdge(
    int Id,
    int A,
    int B,
    int ReferencePriority = 2,
    int FlowRank = 0);

internal sealed record PlanarEmbeddingResult(
    bool InputIsPlanar,
    IReadOnlyDictionary<int, IReadOnlyList<int>> Rotation,
    IReadOnlyList<PlanarEdge> AcceptedEdges,
    IReadOnlyList<PlanarEdge> ResidualEdges,
    IReadOnlyDictionary<int, IReadOnlyList<int>> ParallelEdgeIds,
    IReadOnlyList<int> SelfLoopEdgeIds);

internal static class PlanarEmbedding
{
    public static PlanarEmbeddingResult Compute(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges);
}
```

Normalize each undirected edge to `(min,max,id)`, remove self-loops for topology, and collapse parallel topology into the lowest-id representative while recording all original ids in `ParallelEdgeIds`. First run deterministic DFS orientation and left-right conflict-stack testing over the complete simple graph. If it is planar, return every representative edge accepted. If it is not, insert representatives in `(ReferencePriority, FlowRank, Id)` order and retain an insertion only when the left-right test still succeeds. Return the final cyclic rotation, accepted representative edges, residual representative edges, parallel groups, and self-loop ids. Task 11 restores parallel copies as distinct lanes and self-loops as dedicated routes.

- [ ] **Step 4: Add generated planar subdivisions and verify GREEN**

Generate planar graphs by repeatedly subdividing edges and adding a vertex inside a known face connected to face vertices. Assert planar and verify every incident accepted topological edge occurs once in rotation. For K5 and K3,3, assert `ResidualEdges` is non-empty and recomputing over `AcceptedEdges` reports `InputIsPlanar=true`. Run the focused class.

- [ ] **Step 5: Commit**

```powershell
git add src/Darkraise.Win32UI/Layout/Graph/PlanarEmbedding.cs tests/Darkraise.Tests/Win32UI/Layout/PlanarEmbeddingTests.cs
git commit -m "feat(layout): compute deterministic planar embeddings"
```

### Task 7: Crossing-free planar grid seed

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/PlanarGridSeed.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/PlanarGridSeedTests.cs`

**Interfaces:**
- Consumes: accepted planar edges and cyclic rotation from Task 6, plus body ranks.
- Produces: `PlanarGridSeed.Place` returning deterministic point positions and protected face cycles.

- [ ] **Step 1: Write failing seed tests**

For a path, cycle, K4, articulation pair of cycles, and 4×4 generated planar graph, assert unique positions and zero proper crossings between non-adjacent straight edges.

```csharp
var embedding = PlanarEmbedding.Compute(4, K4Edges());
var seed = PlanarGridSeed.Place(4, K4Edges(), embedding.Rotation, [0,1,2,3]);
Assert.Empty(Crossings(seed.Positions, K4Edges()));
Assert.Equal(seed, PlanarGridSeed.Place(4, K4Edges(), embedding.Rotation, [0,1,2,3]));
```

- [ ] **Step 2: Run `PlanarGridSeedTests` and verify RED**

Expected: compile failure because `PlanarGridSeed` does not exist.

- [ ] **Step 3: Implement biconnected-block placement**

Define:

```csharp
internal sealed record PlanarSeedResult(
    IReadOnlyDictionary<int, GraphPoint> Positions,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces);

internal static PlanarGridSeed
{
    public static PlanarSeedResult Place(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation,
        IReadOnlyList<int> rank);
}
```

Pass only `PlanarEmbeddingResult.AcceptedEdges` to this task. Split articulation blocks with Tarjan DFS. Virtually augment each planar block to a triangulated embedding, compute a canonical ordering, and place vertices on an integer grid with positive face orientation. Discard virtual edges from the result. Place articulation blocks into non-overlapping deterministic wedges ordered by minimum body rank.

- [ ] **Step 4: Run seed, embedding, and exact geometry tests and commit**

Expected: all pass and no crossing helper uses approximate sampling.

```powershell
git add src/Darkraise.Win32UI/Layout/Graph/PlanarGridSeed.cs tests/Darkraise.Tests/Win32UI/Layout/PlanarGridSeedTests.cs
git commit -m "feat(layout): seed planar body graphs without crossings"
```

### Task 8: Embedding-preserving body compaction

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicBodyCompactor.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicSimulation.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicBodyCompactorTests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/OrganicSimulationTests.cs`

**Interfaces:**
- Consumes: rigid body boxes, quotient springs, planar seed, protected faces, preferred-flow edges.
- Produces: `OrganicBodyCompactor.Compact` and body positions that retain embedding and exact clearance.

- [ ] **Step 1: Write failing compactor tests**

Create rectangular bodies on a planar K4 seed. Assert linked bodies become closer, body rectangles remain separated by the configured gap, no body-edge intersection occurs, face orientation signs remain unchanged, and two calls match exactly.

```csharp
var result = OrganicBodyCompactor.Compact(input);
Assert.All(BodyPairs(result), pair => Assert.False(OverlapsWithGap(pair, 16)));
Assert.Empty(BodyEdgeHits(result));
Assert.True(FaceSignsMatch(input.Seed, result.Positions, input.ProtectedFaces));
```

- [ ] **Step 2: Run `OrganicBodyCompactorTests` and verify RED**

Expected: compile failure because `OrganicBodyCompactor` does not exist.

- [ ] **Step 3: Implement bounded deterministic compaction**

```csharp
internal sealed record OrganicBodyPlacementInput(
    IReadOnlyList<GraphRect> Bodies,
    IReadOnlyList<OrganicBodyEdge> Edges,
    IReadOnlyDictionary<int, GraphPoint> Seed,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces,
    float NodeGap,
    int Iterations);

internal static class OrganicBodyCompactor
{
    public static IReadOnlyDictionary<int, GraphPoint> Compact(
        OrganicBodyPlacementInput input);
}
```

Use springs only on quotient edges, spatial-neighbour repulsion, preferred-flow penalties, and a projected update. Reject an update that reverses any protected-face orientation or violates body/body or body/nonincident-edge clearance. Quantize each accepted position to `1/16f` graph units for deterministic floats. Iteration count is `min(160, 24 + 4 * bodyCount)`.

- [ ] **Step 4: Replace body-level force placement in OrganicLayout**

Keep `OrganicSimulation` for card-level helpers still used inside dedicated bodies. Remove body-box force behavior only after OrganicLayout consumes the planar seed and compactor. One-body islands skip both.

- [ ] **Step 5: Run focused Organic tests and commit**

Run `OrganicBodyCompactorTests|OrganicLayoutTests|OrganicSimulationTests|OrganicCascadeTests|LayoutPropertyTests`; expected all pass with updated structural assertions rather than brittle exact force coordinates.

```powershell
git add src/Darkraise.Win32UI/Layout/Graph/OrganicBodyCompactor.cs src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs src/Darkraise.Win32UI/Layout/Graph/OrganicSimulation.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicBodyCompactorTests.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicSimulationTests.cs
git commit -m "feat(layout): compact organic bodies inside planar embeddings"
```

### Task 9: Reference body placement and stable island packing

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicIslandPacker.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/ComponentLayout.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicIslandPackerTests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`

**Interfaces:**
- Consumes: decomposition and placed rigid bodies.
- Produces: `OrganicIslandPackingHint` and stable 1.25-aspect placement independent of viewport/link style. `OrganicLayoutHint` already exists from Task 5.

- [ ] **Step 1: Write failing reference-shape tests**

Add fixtures for declaration ribbon, cascade with join, state ring, world full fan with linked planet body, and seven disconnected islands. Assert:

```csharp
Assert.True(DeclarationsAreAboveAllLinkedIslands(result));
Assert.True(IsCircular(result, ringIds, coefficientOfVariation: 0.15f));
Assert.True(CascadeDepthIsMonotone(result, cascadeEdges, requiredFraction: 0.90f));
Assert.InRange(result.Metrics.Width / result.Metrics.Height, 1.1f, 1.5f);
Assert.Equal(result.Positions, layoutWithDifferentViewportAndEdgeStyle.Positions);
```

- [ ] **Step 2: Run packer/Organic tests and verify RED**

Expected: compile failure for new hint/packer APIs or failure because current aspect follows options passed from the viewport.

- [ ] **Step 3: Implement generic hints and stable packer**

```csharp
public sealed record OrganicIslandPackingHint(
    bool PreferTop = false,
    bool PreferUpperLeft = false,
    bool PreferRightOrLower = false);
```

Add `HintOf`, `PackingHintOf`, and `TargetAspect = 1.25f` to `OrganicLayoutOptions`. `OrganicIslandPacker` uses largest-first skyline/free rectangles with stable `(area desc, rank, id)` ordering, target-aspect penalty, precedence constraints, and a minimum two-component-gap whitespace reserve.

- [ ] **Step 4: Finalize dedicated-body behavior before packing**

Declarations, cascade internals, rings, and fan spokes are placed once and then rigid. Remove the post-body `PlaceSpokes`/card-level separation sequence that can deform a finalized body. Use quotient neighbours when selecting fan sector before rigidity.

- [ ] **Step 5: Keep Hierarchical/Tree compatibility**

Do not replace generic `ComponentLayout` behavior for other layouts. Route Organic through `OrganicIslandPacker`; share only component extraction and precedence helpers. Existing Hierarchical and Tree expected positions remain unchanged.

- [ ] **Step 6: Run focused layout/property tests and commit**

Run `OrganicIslandPackerTests|OrganicLayoutTests|OrganicCascadeTests|ComponentLayoutTests|LayoutPropertyTests`; expected all pass.

```powershell
git add src/Darkraise.Win32UI/Layout/Graph/OrganicIslandPacker.cs src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs src/Darkraise.Win32UI/Layout/Graph/OrganicLayoutOptions.cs src/Darkraise.Win32UI/Layout/Graph/OrganicCascade.cs src/Darkraise.Win32UI/Layout/Graph/ComponentLayout.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicIslandPackerTests.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicCascadeTests.cs tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs
git commit -m "feat(layout): pack reference-style organic islands"
```

### Task 10: Unified port and route candidates

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/UnifiedEdgeRouter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`
- Create: `tests/Darkraise.Tests/Win32UI/NodeGraphUnifiedEdgeRouterTests.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs`

**Interfaces:**
- Consumes: exact geometry/index, obstacle bounds, existing CorridorMap/CorridorRouter primitives.
- Produces: `EdgePortCandidate`, `EdgeRouteRequest`, `EdgeRoute`, `UnifiedRouteResult`, and `UnifiedEdgeRouter.Compute`.

- [ ] **Step 1: Write failing alternate-port and exact-straight tests**

Test a below-left link walled on bottom/top but clear on left/right, a 4,226-unit link crossing a 36-unit obstacle between old samples, a clear radial spoke, and a chain preferring right/left.

```csharp
var route = UnifiedEdgeRouter.Compute(input.Requests, input.Obstacles, input.Clearance).Routes.Single();
Assert.Equal((HandleSide.Left, HandleSide.Right), (route.SourceSide, route.TargetSide));
Assert.Equal(GraphEdgeRouting.SmoothStep, route.Routing);

Assert.NotEqual(GraphEdgeRouting.Straight,
    RouteLongLinkAcrossSmallObstacle().Routing);
```

- [ ] **Step 2: Run `NodeGraphUnifiedEdgeRouterTests` and verify RED**

Expected: compile failure because the unified router API does not exist.

- [ ] **Step 3: Implement candidate records and deterministic cost**

```csharp
internal readonly record struct EdgePortCandidate(
    HandleSide Source,
    HandleSide Target,
    int Preference);

internal sealed record EdgeRouteRequest(
    string EdgeId,
    string SourceNodeId,
    string TargetNodeId,
    GraphRect SourceObstacle,
    GraphRect TargetObstacle,
    GraphEdgeRouting RequestedRouting,
    IReadOnlyList<EdgePortCandidate> Ports,
    bool IsResidual,
    int SemanticPriority);

internal sealed record EdgeRoute(
    string EdgeId,
    IReadOnlyList<GraphPoint> Points,
    HandleSide SourceSide,
    HandleSide TargetSide,
    GraphEdgeRouting Routing,
    int Crossings,
    int Bends,
    float Length);

internal sealed record UnifiedRouteDiagnostics(
    int SpatialCandidates,
    int Expansions,
    int RipUps,
    long ElapsedMs);

internal sealed record UnifiedRouteResult(
    IReadOnlyList<EdgeRoute> Routes,
    string? Failure,
    UnifiedRouteDiagnostics Diagnostics);

internal static class UnifiedEdgeRouter
{
    public static UnifiedRouteResult Compute(
        IReadOnlyList<EdgeRouteRequest> requests,
        IReadOnlyList<GraphRect> obstacles,
        float clearance);
}
```

Candidate order is consumer preference, geometric direction, then side enum. For each pair, try exact straight visibility, L/Z/dogleg visibility, then the existing sparse corridor search. Compare candidates lexicographically by invalidity, disallowed crossing, edge overlap, crossing penalty, bends, length, port preference, and stable route id.

- [ ] **Step 4: Route every eligible style through the unified model**

Straight permits exact straight candidates only. Auto permits exact straight then polyline. Step starts with polyline candidates. Custom routers still expose their rendered path to validation. Replace `ScriptGraphProjection.LineIsClear` after the framework router owns the exact decision; no 32-sample loop remains.

- [ ] **Step 5: Run unified, corridor, rendering, and validator tests and commit**

```powershell
git add src/Darkraise.Win32UI/Controls/NodeGraph/UnifiedEdgeRouter.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs tests/Darkraise.Tests/Win32UI/NodeGraphUnifiedEdgeRouterTests.cs tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs
git commit -m "feat(nodegraph): unify exact port and route selection"
```

### Task 11: Parallel lanes, non-planar bridges, and bounded retry

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphBridge.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/UnifiedEdgeRouter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphGeometryValidator.cs`
- Create: `tests/Darkraise.Tests/Win32UI/NodeGraphUnifiedRoutingConflictTests.cs`

**Interfaces:**
- Consumes: unified route candidates plus accepted/residual edge ids from `PlanarEmbeddingResult`, supplied with route requests.
- Produces: distinct lanes, `GraphBridge`, marked crossing rendering, local conflict retry, and deterministic residual-edge insertion.

- [ ] **Step 1: Write failing lane and bridge tests**

Add fixtures for three parallel edges, two routes trying to share a corridor segment, planar grid routes, K3,3 residual routing, and two-run determinism.

```csharp
Assert.Equal(0, metrics.EdgeOverlaps);
Assert.Equal(0, planarMetrics.Crossings);
Assert.True(nonPlanarMetrics.Crossings > 0);
Assert.Equal(nonPlanarMetrics.Crossings, nonPlanarMetrics.Bridges);
Assert.Equal(0, nonPlanarMetrics.UnmarkedCrossings);
Assert.Equal(first.Routes, second.Routes);
Assert.Equal(first.Bridges, second.Bridges);
```

- [ ] **Step 2: Run conflict tests and verify RED**

Expected: failures for shared segments and missing bridge metadata.

- [ ] **Step 3: Implement lane reservation and jump bridges**

```csharp
public sealed record GraphBridge(
    string OverEdgeId,
    string UnderEdgeId,
    GraphPoint At,
    float Radius);
```

Extend `UnifiedRouteResult` with `IReadOnlyList<GraphBridge> Bridges`. Index accepted route segments inflated by lane spacing. Allocate `PlanarEmbeddingResult.ParallelEdgeIds` by stable edge id around the centreline and route every self-loop from `SelfLoopEdgeIds` through a dedicated side loop. A proper crossing is invalid for accepted planar edges. Residual non-planar edges may retain a crossing; choose over/under by semantic priority then stable id and create exactly one bridge.

- [ ] **Step 4: Implement bounded local rip-up**

For a failed planar route, collect accepted edges sharing conflict cells, remove at most eight lowest-priority routes, and reroute that set in deterministic priority order. Permit two local rounds. Return a structured failure after the component's one configured expansion retry; do not add another retry loop.

- [ ] **Step 5: Render and validate bridges**

Draw a bridge arc only on `OverEdgeId`; split the underlying stroke visually without changing semantic edge geometry. Validator matches each proper crossing to exactly one bridge within `1e-3f` and reports extras or missing marks as `UnmarkedCrossing` issues.

- [ ] **Step 6: Run conflict, validator, and rendering tests and commit**

```powershell
git add src/Darkraise.Win32UI/Controls/NodeGraph/GraphBridge.cs src/Darkraise.Win32UI/Controls/NodeGraph/UnifiedEdgeRouter.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs src/Darkraise.Win32UI/Controls/NodeGraph/GraphGeometryValidator.cs tests/Darkraise.Tests/Win32UI/NodeGraphUnifiedRoutingConflictTests.cs
git commit -m "feat(nodegraph): separate lanes and mark unavoidable crossings"
```

### Task 12: Stored-coordinate finalization and safe modder commit

**Files:**
- Create: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptArrangeFinalizer.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptArrange.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Views\Studio\ScriptGraphProjection.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Views\Studio\ScriptGraphView.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Views\Studio\ConfigsRoom.cs`
- Test: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptArrangeTest.cs`
- Test: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptViewTest.cs`

**Interfaces:**
- Consumes: style-independent Organic positions, body/island membership, exact whole-graph validator.
- Produces: `ScriptArrangeRigidGroup`, `ScriptGraphProjection.BuildValidationGraph`, `ScriptArrangeFinalizer.Finalize`, structured refusal, authoritative tidy/capture metrics, and unchanged document on failure.

- [ ] **Step 1: Write failing quantization and rollback checks**

Create a layout whose display-to-stored conversion collapses two ordered rows. Assert correction moves the smallest rigid body, every card in that body keeps its relative offset, final geometry remains clear, and an injected validator issue leaves source positions and undo count unchanged.

```csharp
var finalized = ScriptArrangeFinalizer.Finalize(document, plan, metrics);
Check("stored-repair-moves-a-rigid-body", RelativeOffsetsHeld(finalized, bodyIds));
Check("stored-result-has-no-geometry-issues", finalized.Geometry.Issues.Count == 0);
Check("invalid-final-geometry-does-not-edit", PositionsEqual(before, document) && !document.Commands.CanUndo);
```

- [ ] **Step 2: Run arrange/view suites and verify RED**

Expected: compile failure because `ScriptArrangeFinalizer` does not exist.

- [ ] **Step 3: Implement rigid stored-coordinate correction**

```csharp
public sealed record ScriptArrangeRigidGroup(
    int BodyId,
    int IslandId,
    IReadOnlyList<int> ObjectIds);

internal sealed record ScriptArrangeFinalResult(
    bool Applied,
    string? Refusal,
    IReadOnlyDictionary<int, (int X, int Y)> Positions,
    GraphGeometryMetrics Geometry);

internal static class ScriptArrangeFinalizer
{
    public static ScriptArrangeFinalResult Finalize(
        ScriptGraphDocument document,
        ScriptArrangeResult plan,
        ScriptLayoutMetrics metrics);
}
```

Append `IReadOnlyList<ScriptArrangeRigidGroup>? RigidGroups = null` to `ScriptArrangeResult` so existing constructors remain source-compatible. `ScriptArrange.PlanWithFramework` converts `LayoutResult.RigidGroups` from string node ids to script object ids and always supplies a non-null, rank-sorted list to the finalizer.

Add a projection helper with no view, event, settings, or source mutation side effects:

```csharp
internal static NodeGraph BuildValidationGraph(
    ScriptGraphDocument document,
    IReadOnlyDictionary<int, (int X, int Y)> storedPositions,
    ScriptLayoutMetrics metrics,
    ScriptLinkStyle linkStyle);
```

It creates an inert `NodeGraph`, calls the existing node/link projection functions, applies `storedPositions` through the supplied scale, ensures all routes, validates, and disposes the graph after use. Convert positions, identify a violated order pair, and translate the smallest containing rigid body; escalate to its island only if a body move conflicts with another footprint. Reproject with `BuildValidationGraph`, route, and validate. Return refusal with offender ids on any remaining issue.

- [ ] **Step 4: Make Organic node placement style-independent**

Stop passing `LinkStyle` into Organic placement. Pass reference hints and `TargetAspect=1.25`. Link-style changes call the unified router only. Add a suite check that Auto, Step, and Straight tidies return identical stored position dictionaries.

- [ ] **Step 5: Replace router-local summaries**

`ScriptGraphView.Arrange` and `ConfigsRoom` log `GraphGeometryMetrics` for all edges. Keep router search counts as a separately labeled diagnostic. Captures must never print `occluded=0` as a whole-graph conclusion when Straight/custom edges were excluded.

- [ ] **Step 6: Build, run all three modder suites, and commit in the modder repo**

Expected: zero failure lines; undo and byte-safety fixtures remain green.

```powershell
git add src/DarkraiseModder/Services/Scripts/ScriptArrangeFinalizer.cs src/DarkraiseModder/Services/Scripts/ScriptArrange.cs src/DarkraiseModder/Views/Studio/ScriptGraphProjection.cs src/DarkraiseModder/Views/Studio/ScriptGraphView.cs src/DarkraiseModder/Views/Studio/ConfigsRoom.cs src/DarkraiseModder/Services/Scripts/ScriptArrangeTest.cs src/DarkraiseModder/Services/Scripts/ScriptViewTest.cs
git commit -m "feat(studio): finalize tidy geometry before commit"
```

### Task 13: `begin.svr` reference similarity and contact sheet

**Files:**
- Create: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptReferenceSimilarity.cs`
- Create: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptReferenceContactSheet.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptArrangeTest.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Views\Studio\ConfigsRoom.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\App.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\scripts\run-regression.ps1`

**Interfaces:**
- Consumes: authored `begin.svr` positions, arranged positions, decomposition/component ids, six capture paths, reference PNG.
- Produces: `ScriptReferenceSimilarityMetrics`, positive scale/translation alignment, threshold result, and one contact-sheet PNG.

- [ ] **Step 1: Write failing similarity-math tests**

Use a synthetic reference transformed by translation and positive uniform scale; assert zero error. Rotate, reflect, and anisotropically scale copies; assert nonzero error. Add exact neighbour, pairwise-distance, ring, cascade, and aspect threshold fixtures.

```csharp
var exact = ScriptReferenceSimilarity.Measure(reference, ScaledAndTranslated(reference, 2, 50, -20), graph);
Assert.Equal(0, exact.NodeRms, 5);
Assert.Equal(1, exact.NeighbourPreservation, 5);
Assert.Equal(1, exact.DistanceSpearman, 5);
Assert.False(ScriptReferenceSimilarity.Measure(reference, Rotated(reference), graph).Passed);
```

- [ ] **Step 2: Run `MODDER_SCRIPTARRANGETEST` and verify RED**

Expected: build failure because `ScriptReferenceSimilarity` does not exist.

- [ ] **Step 3: Implement alignment and metrics**

```csharp
internal sealed record ScriptReferenceSimilarityMetrics(
    double ComponentCentroidRms,
    double NodeRms,
    double NeighbourPreservation,
    double DistanceSpearman,
    double RingRadialVariation,
    double CascadeMonotonicity,
    double Aspect,
    double MaximumLinkInMeanCardWidths,
    bool Passed);
```

Solve least-squares positive uniform scale plus translation over visible anchor centres. Use all anchor pairs for Spearman and stable id tie-breaks for equal distances. Apply the exact thresholds from spec §12.1.

- [ ] **Step 4: Write failing contact-sheet test**

Generate one reference image plus six small labeled captures with explicit canvas crop rectangles, build the sheet, and assert the output exists, has seven graph panels plus the metrics panel, and is exactly 4800×1800. The test deletes only its own GUID-named temp directory.

- [ ] **Step 5: Implement contact-sheet generation and capture hook**

Implement this API with `System.Drawing.Bitmap` and `System.Drawing.Graphics`, which are already available to the Windows application:

```csharp
internal sealed record ScriptReferenceCapture(
    string Caption,
    string Path,
    System.Drawing.Rectangle CanvasCrop,
    IReadOnlyDictionary<int, (int X, int Y)> StoredPositions,
    GraphGeometryMetrics Geometry);

internal static class ScriptReferenceContactSheet
{
    public static void Write(
        string referencePath,
        IReadOnlyList<ScriptReferenceCapture> captures,
        ScriptReferenceSimilarityMetrics metrics,
        string outputPath);
}
```

Open images with `Image.FromFile`, copy each into a new bitmap immediately so files are not held open, crop every modder screenshot to its recorded graph canvas, and draw the RScript reference plus six crops into a 2×4 grid of 1200×900 panels. Preserve aspect, use letterboxing, put the metrics/capture manifest in the eighth panel, save a 4800×1800 PNG, and dispose every image/graphics object with `using`.

Extend `ConfigsRoom`'s capture hook to write `<capture>.reference.json` with the mode, link style, graph-canvas pixel rectangle, arranged stored positions, and authoritative geometry metrics after fit. Use `System.Text.Json` and stable id ordering. Register `MODDER_SCRIPTREFERENCE_OUT=<directory>` in `App.cs` as a headless test gate that invokes `ScriptArrangeTest.RunReference`. Add `MODDER_SCRIPTREFERENCE_OUT`, `MODDER_SCRIPTREFERENCE_BEGIN`, and `MODDER_SCRIPTREFERENCE_PNG` to `scripts/run-regression.ps1`'s external-input list because all three paths live outside the checkout. The gate consumes the six PNG/JSON pairs, verifies identical stored positions, runs similarity measurement, and creates the sheet; it never modifies `begin.svr`.

- [ ] **Step 6: Run synthetic tests and the real `begin.svr` gate**

From the modder repository, run the existing capture executable six times, then the headless reference gate:

```powershell
$captureOut = Join-Path $env:TEMP 'darkraise-organic-v3-begin'
New-Item -ItemType Directory -Force -Path $captureOut | Out-Null
$begin = 'D:\Games Modding\SRHD\_assets\svr\begin.svr'
$reference = 'D:\Repositories\Personal\darkraise-modder\rscript_reference.png'
$exe = 'src\DarkraiseModder\bin\Debug\net10.0-windows\DarkraiseModder.exe'
foreach ($mode in 'Simple','Standard') {
    foreach ($links in 'Auto','Step','Straight') {
        $name = "$($mode.ToLowerInvariant())-$($links.ToLowerInvariant())"
        $env:MODDER_VERIFY_SCRIPTGRAPH = "file=$begin,mode=$mode,tidy=organic,density=Normal,links=$links"
        $env:MODDER_CAPTURE = Join-Path $captureOut "$name.png"
        $env:MODDER_CAPTURE_SIZE = '2400x1500'
        Start-Process -FilePath $exe -Wait -WindowStyle Hidden
    }
}
Remove-Item Env:MODDER_VERIFY_SCRIPTGRAPH, Env:MODDER_CAPTURE, Env:MODDER_CAPTURE_SIZE
$env:MODDER_SCRIPTREFERENCE_OUT = $captureOut
$env:MODDER_SCRIPTREFERENCE_BEGIN = $begin
$env:MODDER_SCRIPTREFERENCE_PNG = $reference
Start-Process -FilePath $exe -Wait -WindowStyle Hidden
Remove-Item Env:MODDER_SCRIPTREFERENCE_OUT, Env:MODDER_SCRIPTREFERENCE_BEGIN, Env:MODDER_SCRIPTREFERENCE_PNG
```

Expected:

```text
node-overlaps=0 footprint-overlaps=0 edge-node=0 edge-overlaps=0
unmarked-crossings=0 planar-crossings=0
same-positions=6/6 similarity=PASS
```

Open the generated contact sheet with `view_image`. Do not approve the visual gate on the owner's behalf; present it to the owner with the metrics.

- [ ] **Step 7: Commit in the modder repo**

```powershell
git add src/DarkraiseModder/Services/Scripts/ScriptReferenceSimilarity.cs src/DarkraiseModder/Services/Scripts/ScriptReferenceContactSheet.cs src/DarkraiseModder/Services/Scripts/ScriptArrangeTest.cs src/DarkraiseModder/Views/Studio/ConfigsRoom.cs src/DarkraiseModder/App.cs scripts/run-regression.ps1
git commit -m "test(studio): compare organic tidy with rscript reference"
```

### Task 14: Generated properties, performance, corpus, and replacement cleanup

**Files:**
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicV3PropertyTests.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicV3PerformanceTests.cs`
- Update: this plan's execution ledger with exact commands and results.

**Interfaces:**
- Consumes: all prior tasks.
- Produces: final regression, determinism, complexity, full-suite, corpus, and visual evidence.

- [ ] **Step 1: Write generated planar/non-planar property tests**

Generate seeded planar graphs by face insertion and non-planar graphs by adding K5/K3,3 subdivisions. For sizes 4, 16, 64, and 256 assert:

```csharp
Assert.Equal(0, metrics.NodeOverlaps);
Assert.Equal(0, metrics.FootprintOverlaps);
Assert.Equal(0, metrics.EdgeNodeIntersections);
Assert.Equal(0, metrics.EdgeOverlaps);
Assert.Equal(0, metrics.UnmarkedCrossings);
if (fixture.IsPlanar)
    Assert.Equal(0, metrics.Crossings);
else
    Assert.Equal(metrics.Crossings, metrics.Bridges);
Assert.Equal(first, second);
```

- [ ] **Step 2: Run property tests and verify RED if any invariant is not implemented**

Each failure must name its seed and offending ids. Task 14 is a verification task, not an open-ended production-edit allowance: if a new defect appears, stop, add a numbered red-green task to this plan naming the exact production and test files, then implement that task before resuming Task 14.

- [ ] **Step 3: Add the Release performance gate**

Build the fixture deterministically as 46 disconnected script islands of 27 anchors, totaling exactly 1,242. Within each island add one cascade spine, one 8-spoke fan, one 5-node ring, local residual links, three ordering constraints, mixed 36×36 and 140×70 cards, and relative label clearances. Give 26 islands 26 edges and 20 islands 25 edges, totaling exactly 1,176 to match `NodeGraphScaleTests`. Assert these counts before timing so the gate cannot silently shrink.

Use `[Collection("LayoutTiming")]`. Warm the entire `OrganicLayout.Compute` → `UnifiedEdgeRouter.Compute` → `GraphGeometryValidator.Validate` pipeline once, run three measured iterations, assert best total at most 150 ms, and log layout/routing/validation stage times plus spatial candidates, route expansions, rip-ups, and compactor iterations. Run exactly:

```powershell
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release --no-restore -m:1 -nr:false --filter "FullyQualifiedName~OrganicV3PerformanceTests"
```

- [ ] **Step 4: Run framework focused and full suites**

Run all Organic v3, layout property, routing, and validator classes first. Then run:

```powershell
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release --no-restore -m:1 -nr:false
```

Expected: zero failed tests. Record passed/skipped counts and duration.

- [ ] **Step 5: Build and run all modder suites**

Run `MODDER_SCRIPTARRANGETEST`, `MODDER_SCRIPTVIEWTEST`, and `MODDER_SCRIPTEDITTEST` independently with a cleared diagnostic log:

```powershell
$exe = 'src\DarkraiseModder\bin\Debug\net10.0-windows\DarkraiseModder.exe'
$log = Join-Path $env:TEMP 'darkraise-modder.log'
foreach ($gate in 'MODDER_SCRIPTARRANGETEST','MODDER_SCRIPTVIEWTEST','MODDER_SCRIPTEDITTEST') {
    Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
    Set-Item -Path "Env:$gate" -Value '1'
    Start-Process -FilePath $exe -Wait -WindowStyle Hidden
    Remove-Item -Path "Env:$gate"
    rg -n 'FAIL|threw|unhandled' $log
}
```

Expected: each `rg` returns no matching failure line; record the PASS counts because they may only rise unless a prior task explicitly retires a check.

- [ ] **Step 6: Run all corpus sweeps**

Run all modes and arrange/link styles over the measured 323-file corpus:

```powershell
$env:MODDER_SCRIPTARRANGECORPUS = 'D:\Games Modding\SRHD\All_Mods_Packs_30_11_2024;D:\Games Modding\SRHD\_assets;D:\Games Modding\SRHD\_tools\rscript\script'
$env:MODDER_SCRIPTARRANGECORPUS_DRAWN = '1'
Remove-Item Env:MODDER_SCRIPTARRANGECORPUS_STYLES -ErrorAction SilentlyContinue
Start-Process -FilePath 'src\DarkraiseModder\bin\Debug\net10.0-windows\DarkraiseModder.exe' -Wait -WindowStyle Hidden
Remove-Item Env:MODDER_SCRIPTARRANGECORPUS, Env:MODDER_SCRIPTARRANGECORPUS_DRAWN
```

Expected: `opened=323`, `mismatched=0`, `threw=0` for every mode/style summary, zero geometry issues for accepted planar components, and every non-planar crossing bridged. A new refusal must list the file and exact structured geometry issue for owner review.

- [ ] **Step 7: Run the real reference and performance gates**

Regenerate the six `begin.svr` captures and contact sheet after all corpus fixes. Re-run the Release 1,242-node performance test. Expected: all numeric gates pass and the contact sheet is ready for owner approval.

- [ ] **Step 8: Remove superseded code only after equivalent gates pass**

Delete the 32-sample `LineIsClear`, body-level force path, viewport-derived Organic aspect path, router-only whole-graph captions, and any unreachable routing helpers. Run `rg` for their names and confirm zero production references. Do not remove generic Hierarchical/Tree component packing or compatibility APIs.

- [ ] **Step 9: Run final verification and commit cleanup in each affected repo**

Framework:

```powershell
git add src tests docs/superpowers/plans/2026-08-27-win32ui-organic-v3-reference-planar.md
git commit -m "refactor(nodegraph): retire superseded organic routing paths"
```

Modder:

```powershell
git add src
git commit -m "refactor(studio): retire superseded tidy diagnostics"
```

Record both commit ids, exact test/corpus/performance results, six geometry summaries, similarity metrics, and the contact-sheet path in the execution ledger. The implementation is not visually complete until the owner explicitly approves that sheet against `rscript_reference.png`.

## Execution ledger

No implementation tasks have run. Add one dated entry per task containing RED evidence, GREEN evidence, commit id, and deviations approved by the owner. Task 13 records the generated contact sheet but leaves the visual gate open until explicit owner approval.
