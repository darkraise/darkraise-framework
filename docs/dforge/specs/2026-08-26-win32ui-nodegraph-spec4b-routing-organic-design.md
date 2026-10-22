# Win32UI NodeGraph Spec 4b — Edge Routing, Bundling, Organic Layout

**Date:** 2026-08-26
**Status:** Approved 2026-08-26; corrections from the framework plan folded in the same day
**Scope:** A live obstacle-avoiding orthogonal edge router in `NodeGraph` with opt-in fan-in bundling; `OrganicLayout` in `Darkraise.Win32UI.Layout.Graph` with substructure detection, moved from the modder's `ScriptForceArrange`; per-edge-style tuning of every layout; the demo page and the modder as consumer. Builds on Spec 4a (Graph Layout). Closes the 4a/4b decomposition "A" agreed on 2026-08-25.

## 1. Purpose

Spec 4a placed cards. The picture still has three weaknesses the placement alone cannot fix:

- **Edges under cards.** `SpreadStepEdges` gives each edge into a column its own channel in the gap before the target, but nothing checks what else sits in that gap or along the horizontal runs; a hand-moved card, a Tree or Organic result, or any long edge outside Hierarchical's dummy-node reservation draws through a card. The corpus counts 379 such occlusions for Tree and 121 for Organic.
- **Fan-in noise.** A hub with thirty incoming links draws thirty parallel lines and thirty arrowheads, and the gap before it widens to hold them.
- **Organic is stranded.** It is the only style still in the modder (1,061 + 459 lines), reports no width, height, edge length or time, and carries script knowledge (`FansEast`) the framework could take as an option.

This spec adds the router and bundling as render-time features of the control, moves Organic into the framework with its substructure rules, and tells every layout which edge style it is placing for.

## 2. Locked decisions

Settled with the owner on 2026-08-26.

1. **Routes live at render time only.** The router computes from live node rectangles and caches per edge; nothing is stored. `GraphEdge.Waypoints` remains a user-edit feature; an edge with waypoints or a `CustomRouter` bypasses the router. Spec 4a §4's forward reference ("`LayoutResult` gains `EdgeRoutes`; `ApplyLayout` writes them to `Waypoints`") is withdrawn.
2. **Global router, rebuilt whole on drop.** During a node drag the moved node's edges take the cheap smooth-step path; the router rebuilds on the first paint after the drop and is cached until the next geometry change. Budget: 100 ms in Debug for 1,250 nodes / 1,200 edges, including geometry rebuild.
3. **Contract.** Hard: no routed path passes through a node rectangle it does not connect (with a margin); an edge with no route falls back to the plain path and is counted. Hard: two edges never share a run in the same corridor; lanes compress to the margin when the corridor is narrow. Best effort: fewer crossings, fewer bends. The router reports `EdgeRoutingMetrics`.
4. **Bundling is merged trunks in the last corridor**, opt-in per graph. No buses across the drawing, no curved bundling.
5. **Organic moves whole**: spokes and rings, the cascade with condensed loops, the force simulation for deep cores, and the tightening pass. Script knowledge becomes an option (`FanOf`). `ScriptForceArrange` and `ScriptArrangeTighten` are deleted once the corpus criterion in §8 holds.
6. **One shared `LayoutEdgeStyle` option** on every layout: `Orthogonal` (channel-aware gaps everywhere), `Straight` (occlusion-aware placement), `Curved` (straight with a wider tolerance). The modder maps Auto and Step to `Orthogonal`, Straight to `Straight`.
7. **Router architecture: best-of-3**, corridor decomposition (B) vs detour repair (C) vs sparse visibility graph (A); ring pass B 2, C 1, A 0. B won because lanes assigned inside free-space cells cannot enter a rectangle, whereas A and C re-space after routing without obstacle awareness and can undo the first guarantee; A additionally routed through the waypoint path, which appends its own final run before the target. Grafts adopted: from C, the fast path (today's polyline first, search only on a hit), one shared lane-spacing helper, per-cell crossing counts, rebuild triggers on keyboard nudge and resize; from A, an occupancy penalty in the search cost, ordinal edge order with a deterministic heap tie-break, timing on a grid and on a jittered layout.

## 3. Findings that shape the design

Read out of the code on 2026-08-26.

- `PathFor` (`NodeGraph.EdgeRendering.cs`) caches one `EdgePath` and one flattened polyline per edge; `_edgeStrokePaths` retains Direct2D geometry per edge. `InvalidateEdgeGeometry()` drops all three and the step channels; `InvalidateEdgeGeometryFor(node)` evicts only the node's incident edges and their channel groups. A router rebuild changes lanes of edges that did not move, so drop must use the full invalidation.
- `BuildStepChannels` groups eligible edges by `(axis, direction, target coordinate)`, spaces members evenly across the gap from the nearest source to the target in `(source across, target across, id)` order, and gives up when the gap is under `2 × ChannelMargin`. The lane pass below generalises exactly this from "the gap before the target" to "any corridor".
- `SmoothStepEdgeRouter.Polyline` with waypoints appends `(tOff.X, previous.Y) → tOff → t`, so a route fed through `EdgeRouteContext.Waypoints` is rewritten in the target gap. The router hands its polyline to `Emit` directly.
- `_draggingNodes` (`NodeGraph.NodeDrag.cs`) is non-empty exactly while a drag is live; `EndNodeDrag` is the drop. Keyboard nudges (`NodeGraph.Keyboard.cs`) and resizes (`NodeGraph.Resize.cs`) change rectangles without a drag.
- `GraphNode.Visible == false` edges are not painted; such nodes must not be obstacles.
- `IndexEdgeEndpoints` handles self-loops; `ParallelEdgeRouter` handles several edges between one pair of handles; synthetic perimeter handles resolve to the node centre.
- `ScriptForceArrange` is deterministic and already structured as substructure detection → core placement → spokes → tighten → nudge; `FansEast` is a type list; `Cascade` takes a `pinned` set from the compiler constraints; declarations are split off before placement in both planners.
- `LayoutMetricsCounter` measures the step path; its straight-segment count exists as `StraightCrossings`.

## 4. The router — `NodeGraph.CorridorRouting.cs`, `CorridorMap.cs`

### 4.1 Public surface

```csharp
public partial class NodeGraph
{
    public bool RouteAroundObstacles { get; set; }      // default false
    public bool BundleFanIn { get; set; }               // default false; only meaningful with the router on
    public float CorridorMargin { get; set; }           // default 6; a dense canvas sets it from its own gaps
    public EdgeRoutingMetrics? LastRoutingMetrics { get; }  // null until the first build
    public void EnsureEdgesRouted();                    // synchronous build so metrics can be read after a layout
}

public sealed record EdgeRoutingMetrics(int Routed, int Searched, int Occluded, int Crossings, int Bends, long ElapsedMs);
```

`Routed` counts eligible edges, `Searched` those the fast path did not settle, `Occluded` those that fell back. With `RouteAroundObstacles` off, `EnsureEdgesRouted()` is a no-op and `LastRoutingMetrics` stays null.

Eligibility: `Routing is Step or SmoothStep`, `CustomRouter is null`, `Waypoints.Count == 0`, both endpoints resolved and visible, not a self-loop. When `SpreadStepEdges` and `RouteAroundObstacles` are both on, the router wins for eligible edges; ineligible edges route as today, with `SpreadStepEdges` channels if enabled.

### 4.2 Build

`CorridorMap` is a pure, internal, testable class built from a list of obstacle rectangles; `NodeGraph` supplies the rectangles and consumes the lanes. Everything is in graph space, once per invalidation:

1. **Obstacles.** Every visible node's rectangle, grown by `CorridorMargin` on each side — a property, 6 graph units by default, that a consumer whose cards sit closer than twice that sets from its own gaps (the modder: a quarter of the smaller density gap, capped at 6), since a corridor narrower than two margins holds no lane and every port would be walled in. `ChannelMargin` at 1 unit stays the step channels' minimum. Attached nodes are obstacles in their own right. For an edge, its own source and target rectangles are not obstacles.
2. **Corridors.** Two overlapping decompositions of the free space, one per axis. The sorted distinct X boundaries of the obstacles cut the plane into strips; an X-sweep with an active set of obstacles sorted by Y emits, per strip, the free Y-intervals as **vertical cells** (a vertical run lives in one of these). The Y-sweep does the same for **horizontal cells**. Consecutive cells along a sweep whose cross-extents agree within `ChannelMargin` merge into one wider cell that takes the *intersection* of their extents — so a merged cell never enters an obstacle, and a hand-placed, slightly jittered row does not produce one sliver per card. A cell records its rectangle and axis. Adjacency is between a vertical and a horizontal cell only, where their rectangles overlap by at least `2 × CorridorMargin` on both axes; a route turns inside that overlap rectangle. A port's first run lies in the cell of its axis just outside the node's grown boundary, and it may turn into any adjacent cell whose run extent contains the port's coordinate — the grown obstacles already carry the margin; a synthetic perimeter handle attaches on the side its other endpoint lies toward; a port with no touching cell (the node sits inside or against another) is walled in. O(n log n) for the sweeps and the merge; the cell count is O(n).
3. **Fast path.** Each eligible edge is first given the plain polyline (`SmoothStepEdgeRouter.Polyline` without a channel). If no segment enters a foreign obstacle, the polyline stands and each run is mapped to the one cell of its axis that contains it (a free segment lies in exactly one exact cell; after the merge it is snapped into the merged cell's interior) for lane assignment. In a laid-out graph most edges stop here.
4. **Search.** The rest run A* over the cell adjacency graph from the source port's cells to the target port's. Cost = path length + `BendPenalty` per axis change + `OccupancyPenalty × uses(cell)` where `uses` counts earlier edges through the cell, which spreads traffic and is the crossing reducer. Edges are processed in ordinal id order; the open set breaks ties on (cost, cell index) so the result does not depend on hash order. No path → the plain polyline, `Occluded++`.
5. **Lanes.** Per cell, the runs through it are ordered by the existing rule — source across-coordinate, then target across-coordinate, then edge id — and spaced evenly across the cell's width, compressing to `CorridorMargin` apart (halving, then a last resort of a hundredth of a unit) when the cell cannot hold them; a lane never leaves the cell, so it never enters a rectangle. A run alone in its cell keeps the plain polyline's coordinate. The spacing formula lives in one internal helper (`LaneSpacing`) that `BuildStepChannels` also calls. Parallel edges between one pair of handles get distinct interior lanes by this rule; their port runs coincide at the shared port, as today.
6. **Bundling** (`BundleFanIn`). Per `(target node, target side, last cell)` group — edges whose final run before the port lies in the same cell — with two or more members, that lane collapses to one trunk coordinate (the group's median lane); the run from the trunk into the port stays per edge, so arrowheads land together and the lines diverge only where their sources differ. Each edge keeps its own `EdgePath`; "shared" is geometric coincidence, and hit-testing and selection stay per edge.
7. **Emit.** The polyline goes to `SmoothStepEdgeRouter.Emit` (made `internal static`) with the edge's corner radius; Step edges use radius 0. Cached in `_edgePaths` / `_edgePolylines` as today. Crossings are counted between consecutive cells as pairs of edges whose lane order inverts, bends per polyline.

### 4.3 Invalidation

- A `SetPosition` while `_draggingNodes` is non-empty evicts only the moved node's incident edges (as today); those edges route through the plain path — bypassing the corridor map — until the drag ends.
- With the router on, any `SetPosition` outside a drag (a keyboard nudge, `ApplyLayout`, a programmatic move), `EndNodeDrag` when something moved, the resize end, `Nodes`/`Edges` add, remove and replace, a `Visible` change, and setting either new property call the full `InvalidateEdgeGeometry()`, which now also drops the corridor map, the lanes and `LastRoutingMetrics`. `GraphNode.Visible` must notify the owner for this; the plan verifies whether it does today.
- The next `PathFor` for an eligible edge rebuilds everything; `EnsureEdgesRouted()` does it eagerly.

### 4.4 Budget

100 ms in Debug for 1,250 nodes / 1,200 edges including `Flatten` and stroke-geometry rebuild, measured on a grid layout and on the same layout with ±3 px jitter, soft gate logged, asserted at 3× as a gross-regression tripwire — the 4a pattern.

## 5. `OrganicLayout` — `Layout.Graph`

```csharp
public sealed class OrganicLayout : IGraphLayout { public OrganicLayoutOptions Options { get; init; } = new(); }

public enum FanSpan { Full, East }

public sealed record OrganicLayoutOptions
{
    public float LayerSpacing { get; init; } = 40f;
    public float NodeSpacing { get; init; } = 16f;
    public float EdgeSpacing { get; init; } = 8f;
    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;
    public int FoldColumns { get; init; } = 8;
    public int FoldDepth { get; init; } = 16;
    public int TightenRounds { get; init; } = 6;
    public Func<string, FanSpan>? FanOf { get; init; }   // null: every hub fans all round
}
```

Runs on one link-connected component; `ComponentLayout { Inner = new OrganicLayout() }` packs bands as for the other styles. Files: `OrganicLayout.cs`, `OrganicLayoutOptions.cs`, `OrganicSubstructures.cs` (spokes, rings, condensation, Tarjan), `OrganicCascade.cs`, `OrganicSimulation.cs`, `OrganicTighten.cs`.

The *spring length* used below is the mean anchor footprint width plus `LayerSpacing`.

**Substructures.** A *spoke* is a node with exactly one neighbour whose neighbour has more than one; its *hub* is that neighbour. A hub's `FanOf(id)` says whether its spokes fan all round or only east (a flow hub, the way a cascade reads). A *ring* is a strongly connected component of size > 1 (Tarjan in list order). Every hub's fan is sized first (`FanRadius`: the least radius that fits the spokes along the arc they may use — a quarter for order-constrained spokes, a half for an east fan, the whole circle otherwise, with a sector per non-spoke neighbour, never less than the spring length or the hub's half-size plus a spoke) so the core reserves the fan as the hub's footprint.

**Core.** Rings are condensed to one node each; the condensed core is acyclic. If its longest-path depth is ≤ `FoldDepth` it is drawn as the **cascade**: columns by depth, every node's children stacked immediately to its right in list order with subtree heights summed, a parent centred on its children, a join hanging off its deepest last-ranked parent for stacking then centred on its parents' rows; siblings the constraints do not pin are reordered toward the mean row of what they link to outside their branch. Deeper cores go through the **force simulation** (springs at the spring length, repulsion derived from the spring with a local cutoff, a flow bias that folds a chain every `FoldColumns` cards, gravity; 200 iterations; seeds on a diagonal in list order — no randomness, and a deliberate change from the modder's seeding on the current positions, which the model does not carry; the corpus criterion in §8 measures the effect), then overlap separation in list order and the shrink-wrap compaction. A ring opens as a circle in its condensed slot, members in link order; spokes go on their hub's ring in the arcs its other neighbours leave free, order-constrained spokes on the east-to-south quarter in list order so their (Y, X) order is the list order.

**Tighten.** `OrganicTighten` ports `ScriptArrangeTighten`'s node pass (the band-level `Gather` is not ported: `ComponentLayout`'s shelf packing is where bands meet): `TightenRounds` rounds move each node toward its links through free space, scored overlap ≫ occlusion ≫ crossing ≫ length ≫ gravity, never trying a candidate that inverts an order constraint the node belongs to; incremental scoring so a candidate costs O(links + cards).

**Repair.** The internal float `LayoutOrderRepair` runs last; `Metrics.Repaired` reports how much it moved. Attached nodes are never placed; footprints include them.

## 6. Edge-style tuning

```csharp
public enum LayoutEdgeStyle { Orthogonal, Straight, Curved }
```

`EdgeStyle` (default `Orthogonal`) on `HierarchicalLayoutOptions`, `TreeLayoutOptions`, `OrganicLayoutOptions`; `EdgeSpacing` joins Tree and Organic's options.

- **Orthogonal.** The gap before a column — or before a child stack in the cascade — is `max(LayerSpacing, (arriving + 1) × EdgeSpacing)`, in every style. Metrics on the step path, as today.
- **Straight.** After placement, the **occlusion pass**: for each straight centre-to-centre segment that passes through a footprint that is not an endpoint, the occluding node moves along its column's free axis (Y in left-to-right) within its slack — the space to its neighbours less `NodeSpacing`, and never past an order-constrained neighbour — to the nearest position that clears the line; up to `OcclusionPasses` (4) rounds over all edges in list order; what remains is reported. `LayoutMetricsCounter` counts straight segments for `Crossings` and `Occlusions` in this mode (`StraightCrossings` keeps its meaning).
- **Curved.** The straight pass with the clearance widened by `NodeSpacing`, since a bezier bulges past the chord; the counter treats it as Straight.

`ApplyLayout` is unchanged: its `SetPosition` calls fall under §4.3's out-of-drag rule.

## 7. Demo

The "Graph layout" page gains **Organic** in the style chooser; an **edge-style chooser** (Orthogonal / Straight / Curved) that sets both the layout option and the canvas's edge routing (SmoothStep / Straight / Bezier); two toggles, **Route around obstacles** and **Bundle fan-in**; and `LastRoutingMetrics` appended to the status line after `EnsureEdgesRouted()`. The existing samples (flow with long edges, tree, cycles and fans, many components, attachments) cover what Organic and the router need.

## 8. Modder as consumer

- `ScriptArrange.Plan(document, metrics, style)`: Organic becomes `PlanWithFramework(new OrganicLayout { Options = new() { LayerSpacing = ColumnGap, NodeSpacing = RowGap, EdgeSpacing = ChannelSpacing, EdgeStyle = …, FanOf = id => FansEast(type) ? East : Full } })`; every style gets `EdgeStyle` from `ScriptCanvasPrefs.LinkStyle` (Auto, Step → Orthogonal; Straight → Straight). `FansEast`, `IsCode` and the declaration split stay in the adapter.
- `ScriptGraphView`: `RouteAroundObstacles = true`; `BundleFanIn` from a new persisted `ScriptCanvasPrefs.BundleLinks` (a toggle in the palette footer beside the link-style chooser); after a tidy the summary line appends the drawn numbers — `… · drawn: 9 crossings · 0 occluded` — read through `EnsureEdgesRouted()`; the same goes to `Diag.Log`.
- **Deletion criterion**: on the corpus, framework Organic ≤ current `ScriptForceArrange` on summed crossings and summed occlusions (the shared counters, Standard mode; today 0 / 121), no file refused that the current one accepts, every file byte-identical. Then `ScriptForceArrange.cs`, `ScriptArrangeTighten.cs` and the organic helpers left in `ScriptArrangeGraph` are deleted.
- Gates: `MODDER_SCRIPTARRANGETEST` runs Organic through the same order, tie, determinism and refusal-parity checks as the other styles; `MODDER_SCRIPTVIEWTEST` covers the bundle toggle and the extended summary line; `MODDER_SCRIPTARRANGECORPUS` prints the Organic comparison and stays `mismatched=0` for every style and mode.

## 9. File layout

Framework: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs`, `CorridorMap.cs`, `EdgeRoutingMetrics.cs`; edits to `NodeGraph.EdgeRendering.cs` (eligibility branch in `PathFor`, shared lane helper, invalidation), `NodeGraph.Viewport.cs` (properties), `NodeGraph.NodeDrag.cs`, `NodeGraph.Keyboard.cs`, `NodeGraph.Resize.cs` (full invalidation at commit), `SmoothStepEdgeRouter.cs` (`Emit` and `Polyline` internal). `src/Darkraise.Win32UI/Layout/Graph/`: `LayoutEdgeStyle.cs`, `FanSpan.cs`, `OrganicLayout.cs`, `OrganicLayoutOptions.cs`, `OrganicSubstructures.cs`, `OrganicCascade.cs`, `OrganicSimulation.cs`, `OrganicTighten.cs`, `StraightOcclusionPass.cs`; edits to the three option records, `TreeLayout.cs`, `HierarchicalCoordinates.cs` (gap rule shared), `LayoutMetricsCounter.cs`. Demo: `LayoutDemo.cs`. Tests: `tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs`, `CorridorMapTests.cs`, `Layout/OrganicLayoutTests.cs`, `Layout/EdgeStyleTests.cs`, additions to `LayoutPropertyTests.cs` and `NodeGraphPerformanceTests.cs`.

Modder: `ScriptArrange.cs`, `ScriptArrangeStyle.cs` (unchanged names), `ScriptLayoutGraph.cs` (`FanOf`), `ScriptCanvasPrefs.cs`, `Views/Studio/ScriptGraphView.cs`, `ScriptArrangeTest.cs`; deletions of `ScriptForceArrange.cs`, `ScriptArrangeTighten.cs`.

## 10. Milestones and plans

- **M1** — `CorridorMap` (obstacles, sweeps, merge, adjacency, ports) with unit tests; lane helper shared with `BuildStepChannels`.
- **M2** — router in `NodeGraph`: fast path, search, lanes, bundling, emit, invalidation, metrics, timing test.
- **M3** — `LayoutEdgeStyle`, channel gaps in Tree, the straight occlusion pass, counter modes.
- **M4** — `OrganicLayout`: substructures, cascade, simulation, tighten, repair; golden and property tests; timing.
- **M5** — demo page additions.
- **M6** — modder: Organic through the framework, edge-style mapping, bundle pref, summary line, corpus criterion, deletion.

Two plans: 4b-framework (M1–M5) in this repo; 4b-modder (M6) in the modder repo once the framework builds.

## 11. Testing

Framework:

- `CorridorMap`: a grid of rectangles yields the expected cell count and symmetric adjacency; a ±3 px jittered grid yields the same count within 10 %; no cell overlaps an obstacle; every port attaches to at least one cell unless walled in.
- Router guarantees, on a never-shown `NodeGraph`: an edge whose plain path crosses a third node routes with no segment inside any foreign grown rectangle; a fan through one corridor yields pairwise distinct lane coordinates; a walled-in target yields the plain path and `Occluded == 1`; an unobstructed edge alone in its cells has the same polyline with the router on and off (fast path); two unobstructed edges sharing a cell get distinct lanes; parallel edges between one handle pair get distinct lanes; a hidden node is not an obstacle; a self-loop is untouched.
- Determinism: two builds of the same geometry give identical polylines; reversing `Edges` insertion order does not change them.
- Invalidation: mid-drag the moved node's edges have plain paths and the corridor map survives; after `EndNodeDrag` exactly one rebuild, and an unmoved edge's lane may change; keyboard nudge and resize end each trigger one rebuild.
- Bundling: members of a fan-in group share the last-cell coordinate and keep distinct port runs; a group of one is unchanged.
- Organic: rings come out as circles in link order; spokes sit on their hub's arc, constrained spokes in the east-to-south quarter in list order; `FanOf` East keeps spokes right of the hub; a shallow core cascades, a deep one folds every `FoldColumns`; property tests across seeds (constraints hold, no ties, attached nodes absent, identical across runs, footprints do not overlap); golden output on a fixed small graph.
- Edge style: with `Straight`, no straight segment crosses a foreign footprint on the fixtures where slack exists, and the pass never inverts a constraint; `Curved` keeps the wider clearance; `Orthogonal` in Tree widens a gap with `(arriving + 1) × EdgeSpacing`.
- Timing: router per §4.4; Organic under 300 ms Debug on the 4a timing generator, asserted at 3×.

Modder: §8's gates; the view test drives the bundle toggle and reads the extended summary line.

## 12. Risks

1. **Corridor count on irregular layouts** — the merge tolerance bounds it and cells narrower than `2 × CorridorMargin` are dropped at build (they can hold no lane); the jittered timing test is the gate.
2. **Fast path and lanes disagree** — a plain polyline mapped to cells may run along a cell edge; runs are snapped to the cell interior before lane assignment, and the guarantee test covers a plain path that grazes a rectangle.
3. **Organic worse than the modder's** on some corpus files — the criterion gates deletion; the modder keeps its planner until it holds.
4. **Straight occlusion pass has no slack** in a dense column — reported, not forced; priority 1 of the quality ranking is served by the router for orthogonal edges and only best-effort for straight ones, which the owner accepted in decision 6.
5. **Two repos move together** — as in 4a, the framework side first, the modder plan once it builds.

## 13. Out of scope

Buses and curved bundling; orthogonal, circular and radial layout styles; partial, incremental and from-sketch layout; animated transitions; label placement; routing for Straight and Bezier edges; live routing during a drag.
