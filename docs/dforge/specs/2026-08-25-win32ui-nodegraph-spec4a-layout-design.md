# Win32UI NodeGraph Spec 4a — Graph Layout

**Date:** 2026-08-25
**Status:** Awaiting owner review
**Scope:** A graph-layout library in `Darkraise.Win32UI` (`Layout.Graph`): an abstract layout model with first-class order constraints, a Sugiyama-style `HierarchicalLayout`, a `TreeLayout`, a `ComponentLayout` packer, an integer `LayoutOrderRepair`, `NodeGraph.ApplyLayout`, a demo page, and the darkraise-modder script canvas as first consumer (style chooser, metrics line, corpus gates). Builds on Specs 1–3 of the NodeGraph. Spec 4b (edge routing, bundling, Organic with substructures) follows.

## 1. Purpose

The modder's tidy command lays a script out with a bespoke layered planner (`ScriptArrange`) and a force-directed one (`ScriptForceArrange`). Both live in the modder, both re-implement graph analysis the framework could own, and the layered one is a simplified Sugiyama: depth columns, a single longest-path row pass in compiler-rank order, and a barycentre sweep that gives up on any column where a constraint would be touched. Long edges reserve nothing in the columns they cross, so cards land on them.

This spec moves layout into the framework as a library any `NodeGraph` consumer can call, implements the hierarchical algorithm properly (dummy nodes, constraint-aware crossing minimisation, block compaction), adds a tree style for comparison, and wires the modder to it so a user can switch style, tidy, look, undo. The research behind it is yFiles' *Layout Styles* demo (`yWorks/yfiles-for-html-demos`, `demos/showcase/layoutstyles`): hierarchical, tree, organic, orthogonal, circular, radial, edge routers, component packing. Hierarchical, tree and component packing are in scope here; the rest is 4b or later.

## 2. Locked decisions

Settled with the owner on 2026-08-25.

1. **Decomposition A.** 4a: layout core + order constraints + Hierarchical + Tree + component packing, modder wired as first consumer. 4b: obstacle-avoiding router + bundling in `NodeGraph`, Organic moved to the framework with substructure detection, per-edge-style tuning.
2. **Quality ranking**, used whenever two goals conflict: (1) few crossings and no edges under cards, (2) compact drawing, (3) straight short chains, (4) visible structure.
3. **Comparison in the modder is switch-and-undo**: one style chooser, one Tidy button, a metrics line after each tidy, undo between tries. No preview gallery.
4. **The framework `HierarchicalLayout` replaces the modder's layered planner.** The legacy planner stays only until the corpus summary shows Hierarchical is at least as good (§8), then it is deleted. `ScriptForceArrange` stays in the modder until 4b.
5. **Approach:** best-of-3 — abstract layout model (A) vs algorithms on `NodeGraph` directly (B) vs generic accessor interfaces (C); winner A, ranking A, C, B. Grafts adopted from the losers: a public, integer, consumer-space `LayoutOrderRepair` with rank and a failure outcome (C); validation at model construction (C); snapshot to flat arrays inside each algorithm (C); `Crossings`/`Occlusions` on the result (B); list-order determinism discipline and golden tests (B); `Options { get; init; } = new()` on each style (B). Dropped from A: `Fixed` flag and seed positions. B lost on facts: a bare `NodeGraph` is not inert — `Nodes.Add` builds a host, a label and a DirectWrite measurement, and an unregistered node type measures the default card, not the consumer's.

## 3. Findings that shape the design

Read out of the code on 2026-08-25.

- **Position is program order in the script format.** The compiler sorts four position-sensitive sets by `(PosY, PosX, #)`; the modder expresses that as "u before v" pairs (`ScriptArrangeGraph.Constraints`) and verifies every plan with `ScriptOrderSnapshot` before committing (`ScriptGraphView.Arrange`). Any layout style must either satisfy those pairs by construction or be repaired afterwards, and must never place two nodes on one point (a tie falls through to the `#` rule the reference compiler lacks).
- **The modder plans in display units and divides to stored units** (`ScriptLayoutMetrics.ToStored`, `ScriptCanvasScale`). In Simple mode the scale is below 1 and division expands; in Extended mode it shrinks, so two rows distinct in display space can round together in stored space. Uniqueness must therefore be re-established in the consumer's integers after conversion — a float-space guarantee is necessary, not sufficient.
- **`ScriptForceArrange.Nudge` (`:1019-1060`) is the existing repair**: pairs in rank order, violated `After` moved to `Before`'s row one unit right, ties broken by one unit of X on the later-ranked node, loop with a guard, `false` when it does not settle. It needs a total order (rank) and can fail; the framework API must carry both.
- **Attachment.** `GraphNode.LocalX/LocalY` and `NodeGraph.ParentOf` already model a node riding on a parent; `SetPosition` shifts descendants. The modder places anchors only and refuses when an ordered node is attached (`OrderedAttachment`).
- **`SpreadStepEdges`** gives every step edge into a node side its own channel across the gap before the target (`NodeGraph.EdgeRendering.cs`); the modder widens a column gap to `(arriving + 1) × ChannelSpacing` so those channels fit (`ScriptArrange.Resolve`). That rule belongs in the layout options.
- **`GraphEdge.Waypoints` exists** and every router consumes `EdgeRouteContext.Waypoints`. 4b's routing output has a home; 4a must not paint itself into a corner.
- **`Darkraise.Win32UI.Layout` already exists** and holds the box-model layout managers; its `Size` is integer. The graph layout goes in a sibling namespace.
- **Internals are visible to `Darkraise.Tests` only.** Everything the modder calls must be public.

## 4. The layout model — `Darkraise.Win32UI.Layout.Graph`

Pure data in, pure data out. Nothing in this namespace references a control.

```csharp
public readonly record struct GraphSize(float Width, float Height);                 // DRUI020 pragma, like EdgeRouteContext
public readonly record struct GraphRect(float X, float Y, float Width, float Height); // neither exists today; only GraphPoint does

public sealed record LayoutNode(string Id, GraphSize Size, string? ParentId = null, GraphPoint Offset = default);
public sealed record LayoutEdge(string SourceId, string TargetId, HandleSide? SourceSide = null, HandleSide? TargetSide = null);
public readonly record struct LayoutOrderConstraint(string BeforeId, string AfterId);

public sealed class LayoutGraph
{
    public LayoutGraph(IReadOnlyList<LayoutNode> nodes, IReadOnlyList<LayoutEdge> edges,
                       IReadOnlyList<LayoutOrderConstraint>? orderConstraints = null);
    public IReadOnlyList<LayoutNode> Nodes { get; }
    public IReadOnlyList<LayoutEdge> Edges { get; }
    public IReadOnlyList<LayoutOrderConstraint> OrderConstraints { get; }
    public IReadOnlyList<LayoutNode> Anchors { get; }
    public GraphRect Footprint(string id);
}

public sealed record LayoutMetrics(int Crossings, int StraightCrossings, int Occlusions, float Width, float Height, float EdgeLength, int Repaired);

public sealed record LayoutResult(IReadOnlyDictionary<string, GraphPoint> Positions, LayoutMetrics Metrics, string? Refusal = null);

public interface IGraphLayout { LayoutResult Compute(LayoutGraph graph); }

public sealed class HierarchicalLayout : IGraphLayout { public HierarchicalLayoutOptions Options { get; init; } = new(); }
public sealed class TreeLayout         : IGraphLayout { public TreeLayoutOptions Options { get; init; } = new(); }
public sealed class ComponentLayout    : IGraphLayout { public required IGraphLayout Inner { get; init; } public ComponentLayoutOptions Options { get; init; } = new(); }

public static class LayoutOrderRepair
{
    public static bool Apply<TKey>(IDictionary<TKey, (int X, int Y)> positions,
                                   IReadOnlyList<(TKey Before, TKey After)> constraints,
                                   IReadOnlyList<TKey> rank) where TKey : notnull;
}
```

Rules:

- **List order is rank.** `Nodes` order is the tiebreak and the processing order everywhere; algorithms iterate lists, never dictionaries. A consumer that needs a specific tiebreak (the modder: compiler rank) builds the list in that order.
- **Validation at construction.** `LayoutGraph` throws `ArgumentException` naming the offender for: a duplicate id, an edge endpoint or `ParentId` that does not resolve, an attachment cycle, an order pair naming a non-anchor, order pairs that form a cycle. Algorithms never throw on a valid graph.
- **Attachment.** Only anchors are placed; `Positions` contains anchors only, as top-left corners. `Footprint(id)` is the anchor's box unioned with every attached descendant at its `Offset`, and is what all spacing math uses. Attached nodes ride along on the consumer side.
- **Order constraints** are satisfied in the result's own float space by every style: Hierarchical by construction (§5), Tree and Component by the internal float repair (§6). No two anchors share `(Y, X)` in the result.
- **`Refusal`** is the only failure channel: non-null means the constraints could not be satisfied and `Positions` is empty.
- **`LayoutOrderRepair.Apply`** is `ScriptForceArrange.Nudge` moved here, generic over the key: violated `(Before, After)` puts `After` at `(Before.X + 1, Before.Y)`; then every exact tie is broken by `+1` X on the later-ranked key; loop until a pass changes nothing; guard of `constraints.Count + positions.Count` passes; `false` when it does not settle. An internal float variant with a `MinimumSeparation` unit shares the implementation. Consumers that convert units call the public one after converting.
- **Waypoints** are not in this spec. `LayoutResult` is a record; 4b adds `EdgeRoutes` as a new member. `NodeGraph.ApplyLayout` will write them to `GraphEdge.Waypoints`.
- **Metrics.** `Crossings` counts crossings of the step-shaped path (right-mid → channel before the target column → left-mid); `StraightCrossings` counts centre-to-centre segment crossings; `Occlusions` counts step paths that pass through a card that is not an endpoint; `Width`/`Height` are the drawing's extent; `EdgeLength` is the sum of step-path lengths; `Repaired` is how many anchors the repair moved. The counters are ported from `ScriptArrangeGraph` so the modder's corpus numbers stay comparable.

## 5. `HierarchicalLayout`

Orientation left-to-right by default: layers are columns, edges leave Right and enter Left. Top-to-bottom is the same code with axes swapped. `HierarchicalLayoutOptions`: `Orientation` (LeftToRight | TopToBottom), `LayerSpacing` (gap between columns), `NodeSpacing` (gap within a column), `EdgeSpacing` (channel width; 0 disables channel-aware gaps), `Compact` (default true; false skips the balance pass and keeps pure stacking).

**Phase 1 — cycle removal.** DFS in rank order; back edges are reversed for layering only. Order constraints are acyclic by validation and are never reversed.

**Phase 2 — layering.** Longest path from sources, then the successor-pull compaction (`ScriptArrangeGraph.Compact`, moved here): a node with only forward links moves to one column left of its nearest successor so a source is not parked at the far left. Every edge spanning more than one column gets a **dummy node in each column it crosses**: zero width, edge-thickness tall, a slot in that column's ordering and compaction. That is what keeps cards off a long edge's horizontal run.

**Phase 3 — ordering (crossing minimisation).** Layer-by-layer sweeps down then up, barycentre then median, a transpose pass of adjacent swaps that reduce crossings, best of the sweeps kept by exact crossing count, all in rank-stable order so the result is deterministic. Constraint-aware: a same-column constrained pair is a precedence, and each column is sorted by a stable topological sort keyed by barycentre, so a constrained pair is never inverted while free nodes still move. The all-or-nothing fallback of the legacy `Uncross` is gone.

**Phase 4 — coordinates (block compaction, Brandes–Köpf style).** No global grid rows. Each dummy chain is a rigid block aligned with its source, so a long edge's inner run is one straight line at the source's Y. Real nodes stack per column with `NodeSpacing` between footprints. Every order constraint becomes a block-graph edge: `Before` in a column left of `After` needs `Y(Before) ≤ Y(After)`; any other arrangement needs `Y(Before) < Y(After)`. A longest-path pass over the block graph yields the most compact stacking satisfying every inequality. If an alignment closes a cycle with a constraint, that alignment is dropped and the pass repeats; pure stacking with no alignment is always feasible, so the loop terminates with a valid result. With `Compact` on, a balance pass then moves blocks *down* within their slack toward the median Y of their neighbours — straight chains where they cost no height, honouring priority 2 before 3.

**Order-safe and tie-free by construction.** Within a column Y strictly increases; across columns X differs; every constraint was an inequality the compaction honoured. Two anchors never share `(Y, X)`, and every pair sorts correctly in the result's coordinates.

**Columns and gaps.** A column is as wide as its widest footprint. The gap before column `c` is `max(LayerSpacing, (arriving(c) + 1) × EdgeSpacing)` where `arriving(c)` counts edges entering column `c` from the left — the modder's channel rule, available to every consumer with `SpreadStepEdges` on.

**Port sides.** `LayoutEdge` sides are recorded and used by the metrics; placement assumes the orientation's exit and entry sides. Consumers that choose ports by geometry (the modder's "Auto" link style) do so after layout, as today.

**Budget.** Sweeps are O(E log E) per pass; dummies are O(edges × span), with the reserved span capped at 12 columns if the corpus timing shows it matters. Target: under 150 ms for the 1,242-node corpus file, measured in the plan.

## 6. `TreeLayout`, `ComponentLayout`, repair

**`TreeLayout`.** Tree reduction: roots are nodes with no incoming edge in rank order (a cycle-only component takes its lowest-ranked member); a BFS spanning tree in rank order; non-tree edges are ignored for placement and still drawn by the consumer. `TreeLayoutOptions`: `Orientation`, `Placer` (Layered | Compact), `ParentAlignment` (Centre | Leading), `LayerSpacing`, `NodeSpacing`. *Layered*: every depth is a column, a parent vertically centred (or leading-aligned) on its children, Reingold–Tilford/Walker contours so sibling subtrees pack tightly. *Compact*: a node's children stack in one column beside it with their own subtrees hanging off — the shape RScript draws dialogs in. Order constraints are not structural here; the float repair runs before return and `Metrics.Repaired` says how much it moved.

**`ComponentLayout`.** Wraps `Inner`. Splits the graph into link-connected components (direction ignored; attached nodes travel with their anchor). Then:

1. Isolated, unconstrained nodes flow in rows at the top in list order, wrapped at the shelf width.
2. Components are ordered by lowest-ranked member; consecutive components whose constrained-node rank ranges overlap are merged into one band and laid out together by `Inner` (the generic `ScriptArrangeGraph.Bands`). A run of single-node constrained components lands on one shelf row.
3. Shelf packing: bands left to right up to `ShelfWidth` (0 = derived from total area and `AspectRatio`, as `PackShelves` does today); each band is dropped just far enough that its constrained nodes sit strictly below the previous band's; a new shelf starts below everything above. Cross-band constraints hold without repair.
4. A final float repair over the whole result as a safety net; fixture tests assert it moves nothing for Hierarchical inside ComponentLayout.

`ComponentLayoutOptions`: `ShelfWidth`, `AspectRatio` (default 1.6), `BandGapX`, `BandGapY`, `IsolatedNodes` (FlowFirst | Separate). Metrics aggregate across bands; `Width`/`Height` are the whole drawing.

## 7. `NodeGraph.ApplyLayout` and the demo

`NodeGraph.ApplyLayout(IGraphLayout layout) → LayoutResult` (`NodeGraph.Layout.cs`). Builds a `LayoutGraph` from the control: nodes in `Nodes` order with size `Width ?? MeasuredWidth` (the internal `EffectiveWidth`/`EffectiveHeight`), `ParentId` from `ParentOf`, `Offset` from `LocalX/LocalY`, edges with the sides of their resolved handles, no order constraints. Runs `Compute`; on a `Refusal` returns it and leaves the graph untouched; otherwise `SetPosition` on every anchor, descendants shifting as they do for a drag. No animation.

**Demo page** "Graph layout" under the Graph category. One canvas with `SpreadStepEdges` on and smooth-step edges; a sample chooser (directed flow with long edges, tree, cycles and fans, many small components, script-like with attachments and order constraints); a style chooser (Hierarchical LR / TB, Tree layered / compact, ComponentLayout on / off); a status label with the metrics. Samples are built in code and deterministic.

## 8. Modder as first consumer

**Adapter — `ScriptLayoutGraph.Build(document, metrics)`** (`Services/Scripts`). Refusals stay in `ScriptArrangeGraph.Refuse` and `OrderedAttachment`. Node list order: declarations (unlinked, non-code, non-root) first in RScript's class order then rank, everything else in compiler rank. Attached objects go in with `ParentId` and `Offset = (PosX, PosY)`; edges are `LinkAdjacency` collapsed onto anchors; constraints are `Constraints`' consecutive pairs. Sizes from `metrics.Size` in display units; `LayerSpacing = ColumnGap`, `NodeSpacing = RowGap`, `EdgeSpacing = ChannelSpacing`.

**Plan.** `ScriptArrange.Plan(document, metrics, style)`: build → `new ComponentLayout { Inner = Hierarchical | Tree }.Compute` → `metrics.ToStored` per anchor → `LayoutOrderRepair.Apply` on the stored integers with the same pairs and compiler rank → `false` is the refusal "the layout could not be made order-safe" → `ScriptArrangeResult`, which gains `Width`, `Height`, `EdgeLength`, `Repaired`, `Elapsed`. Organic stays `ScriptForceArrange.Plan` behind the same switch. `ScriptArrangeStyle` becomes `Hierarchical | Tree | Organic`; `Layered` remains until the removal criterion below holds, then it and `LayoutBand`, `Uncross`, `Resolve`, and the moved helpers in `ScriptArrangeGraph` (`Depths`, `Compact`, `Components`, `Bands`, `PackShelves`, `FlowDeclarations`, `DeclarationFlowWidth`, `Crossings`, `SegmentCrossings`, `Occlusions`) are deleted. `ScriptArrangeTighten` stays with organic.

**View.** `ScriptCanvasPrefs.ArrangeStyle` persisted like `LinkStyle`. The palette footer's two Tidy buttons become one `SegmentedControl` (Hierarchical | Tree | Organic) and one **Tidy** button; the undo entry is "Tidy (hierarchical)" and so on. Under the button a muted one-line label shows the last tidy's numbers — `Hierarchical · 12 crossings · 0 under cards · 4,200 × 1,800 · 3 repaired · 84 ms` — and the same line goes to `Diag.Log`. Verify-before-commit with `ScriptOrderSnapshot` is untouched; stranded annotations are reported as today.

**Gates.** `MODDER_SCRIPTARRANGETEST` runs every style on the fixtures: orderings preserved, no ties, deterministic across two runs, each style refuses what the others refuse. `MODDER_SCRIPTARRANGECORPUS` plans every style per file, requires 0 byte mismatches for each, and prints a per-style summary (files, refused, crossings, occlusions, area, total ms). **Legacy removal criterion:** the summary shows Hierarchical ≤ legacy on summed crossings and on summed occlusions, with no file refused that legacy accepted.

## 9. File layout

Framework, `src/Darkraise.Win32UI/Layout/Graph/`: `GraphSize.cs`, `GraphRect.cs`, `LayoutNode.cs`, `LayoutEdge.cs`, `LayoutOrderConstraint.cs`, `LayoutGraph.cs`, `LayoutMetrics.cs`, `LayoutResult.cs`, `IGraphLayout.cs`, `LayoutOrderRepair.cs`, `LayoutMetricsCounter.cs`, `HierarchicalLayoutOptions.cs`, `HierarchicalLayout.cs`, `HierarchicalLayout.Layering.cs`, `HierarchicalLayout.Ordering.cs`, `HierarchicalLayout.Coordinates.cs`, `TreeLayoutOptions.cs`, `TreeLayout.cs`, `ComponentLayoutOptions.cs`, `ComponentLayout.cs`. `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Layout.cs`. `samples/Darkraise.Win32UIDemo/Demos/LayoutDemo.cs` plus one entry in `NodeGraphDemos.Entries`. Tests in `tests/Darkraise.Tests/Win32UI/Layout/`.

Modder: new `Services/Scripts/ScriptLayoutGraph.cs`; edited `ScriptArrange.cs`, `ScriptArrangeGraph.cs`, `ScriptArrangeStyle.cs`, `ScriptArrangeTest.cs`, `ScriptCanvasPrefs.cs`, `Views/Studio/ScriptGraphView.cs`.

## 10. Milestones and plans

- **M1** — model, validation, `LayoutOrderRepair`, metrics counter, tests.
- **M2** — `HierarchicalLayout` phases 1–4, `ComponentLayout`, property and golden tests, timing test.
- **M3** — `TreeLayout`, demo page, `ApplyLayout`.
- **M4** — modder adapter, plan, chooser and metrics line, gates, legacy removal once §8's criterion holds.

Two plans: 4a-framework (M1–M3) in this repo; 4a-modder (M4) in the modder repo, started once the framework builds.

## 11. Testing

Framework (`Darkraise.Tests/Win32UI/Layout/`):

- Model: each validation refusal; `Footprint` with nested attachment; `Anchors` order equals list order.
- Repair: the `Nudge` cases from `ScriptArrangeTest` re-hosted on integer keys; the guard returns `false` on an unsatisfiable input.
- Hierarchical phases: layering places a dummy in every crossed column; ordering never inverts a constrained pair and reduces crossings on a known fan; compaction satisfies every inequality and drops an alignment on a constructed cycle; balance never increases height.
- Properties on seeded random graphs, every style, with and without `ComponentLayout`: all constraints hold, no two anchors share `(Y, X)`, attached nodes absent from `Positions`, identical output across two runs, footprints do not overlap within a column.
- Golden outputs per style on fixed small graphs.
- Timing: 1,250 nodes / 1,500 edges under the §5 budget (soft gate: logged, asserted at 3× budget).
- `ApplyLayout` on a never-shown `NodeGraph`: anchors move, children keep their offsets, `Refusal` leaves positions unchanged.

Modder: `MODDER_SCRIPTARRANGETEST` and `MODDER_SCRIPTARRANGECORPUS` as in §8; the view test for the chooser (`ArrangeForTest(style)`) and the metrics label.

## 12. Risks

1. **Compaction cycles** between alignment and constraints — bounded retry that drops alignments; pure stacking is always feasible.
2. **Dummy count** on very long edges — cap the reserved span at 12 columns if the timing test shows it matters.
3. **Extended-mode rounding** creating stored-space ties — the integer repair covers it; `Repaired` makes it visible.
4. **Hierarchical worse than legacy** on some corpus files — the per-style summary is the gate; legacy is not deleted before §8's criterion holds.
5. **Two repos move together** — the framework side is local and unpushed as usual; M4 waits for the framework build.

## 13. Out of scope

Obstacle-avoiding routing and waypoints; edge bundling and buses; Organic in the framework with substructure detection (cycles as rings, stars radial); orthogonal, circular, radial styles; partial / incremental / from-sketch layout; animated transitions; label placement; a preview gallery in the modder.
