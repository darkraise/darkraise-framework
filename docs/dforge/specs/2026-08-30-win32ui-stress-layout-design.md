# Win32UI Stress layout — points first, boxes last

**Date:** 2026-08-30
**Status:** Implemented and merged to master through plan `2026-08-30-win32ui-stress-layout.md` (`StressLayout` in
`Darkraise.Win32UI.Layout.Graph`; status line corrected 2026-10-13, it previously read "Nothing implemented").
**Scope:** A new `IGraphLayout` in `Darkraise.Win32UI.Layout.Graph`, offered by the modder as a
fifth tidy style. It does not modify Organic, Hierarchical, Tree or Force.

## 1. Why

The three reviews of 2026-08-30 and the screenshots that prompted them agree on the picture's
faults: hubs are individually fine but the whole is sparse and tall, edges run long and straight
across bodies, and every style reaches its geometry by *placing then repairing* — separation
passes, occlusion passes, compaction, expansion loops, order repair — each of which can undo what
the last one won. The current-pipeline note lists three expansion amplifiers with nothing pulling
back; that is the mechanism behind the 0.05 fit zoom.

This design inverts the order of work. Nodes are **points** while the shape is decided; sizes come
back exactly once, at the end, as a uniform scale. A uniform scale preserves every crossing and
every angular relation, so whatever crossing count the point stage achieves is the count the
drawing ships with. The order constraints are satisfied **inside** the optimisation, not repaired
after it, so there is nothing left to repair.

## 2. Goals and non-goals

Goals, in priority order:

1. Uniform density: adjacent cards sit at a consistent distance; no empty seas between hubs.
2. Compact shape at a chosen aspect; the reference tool's picture is the model — cascades read
   east from their hub, world objects fan all round.
3. Few crossings and no edge through a card, achieved by construction where the graph is tree-like
   and by local optimisation where it is not.
4. The compiler's (Y, then X) order holds for every constrained pair at every iteration.
5. Near-linear cost per iteration; the corpus maximum (1,242 objects, 1,176 links) in well under
   the 150 ms Release budget the Organic documents promised and never measured.
6. Deterministic: the same graph and options give the same result in every process.

Non-goals: rigid bodies and route classification (`RigidGroups`, `EdgeRouting` stay empty — the
corridor router draws the links); Organic's island packing (the generic `ComponentLayout` packs);
any change to Organic, Force, Hierarchical or Tree.

## 3. Approaches considered

**A. Keep refining Organic.** Add spatial indexes, cap the expansion loops, tune the packer. Rejected:
every fix would be another pass in a pipeline whose faults come from having passes. The picture
would stay a product of repairs.

**B. The existing Force layout plus constraints.** `ForceDirectedLayout` already relaxes under the
order constraints (commit 90c62364). Rejected as the vehicle: spring–repulsion equilibria give
uneven density (crowded hubs, stretched bridges), the all-pairs repulsion is quadratic with a
60-pass floor, and boxes are separated afterwards by a pass that the reviews showed can stack.

**C. Constrained stress majorisation on points, with a structural seed** — recommended. Stress
places points so that screen distance approximates graph distance, which is exactly "uniform
density and compact shape" stated as an objective; a structural seed (tidy tree with angular
wedges, regular polygons for rings) gives near-planar starts on tree-like graphs; constraint
projection keeps order at every step; sizes enter once at the end.

## 4. Model

- **Points.** One point per anchor (a node with no `ParentId`), at the centre of its footprint
  (`LayoutGraph.Footprint`, which unions attached children). Attached nodes never appear; they ride
  with their anchor exactly as today.
- **Edges** collapse onto anchors through `LayoutGraph.AnchorOf`; self-edges and duplicates are
  dropped for the point stage (the router still draws them).
- **Ideal length** `L` = mean footprint diagonal over the component + `NodeSpacing`. Every
  distance target is a multiple of `L`.
- **Order constraints** are the graph's `LayoutOrderConstraint`s, unchanged.
- **Hints.** The modder already classifies types (`FansEast`, `HintOf`, `PackingHintOf`). The
  layout takes one optional function, `WedgeOf(id) → Wedge.East | Wedge.Full | Wedge.Auto`, and
  nothing else from the consumer.

## 5. Pipeline

Everything below runs per link-connected component; `ComponentLayout` packs the components as it
does for Hierarchical and Tree (it now preserves metadata, so nothing is lost by wrapping).

### 5.1 Structure

A BFS forest from the component's roots in rank order (`PlacementRank`, then list order). Each
node gets a depth, a parent in the forest, and a subtree leaf count. Non-forest edges are
classified as back edges (to an ancestor — a loop) or cross edges. Simple cycles closed by a single
back edge whose length is at least three become **rings**.

### 5.2 Seed

Deterministic, no randomness anywhere:

- **Trees.** A tidy-tree seed: `x = depth × L` and `y` from a DFS pre-order in which each subtree
  occupies a contiguous band of height `leaves × L`. Children are visited in **rank order**, and
  roots in rank order too: the order constraints are chains over siblings and over code roots, so
  a rank-ordered seed satisfies most of them before the first projection and the projection
  starts from a shape rather than tearing one. A subtree owns an angular wedge — for
  `Wedge.East` the band is vertical and the cascade reads east; for `Wedge.Full` children are
  spread on a circle of radius `L × max(1, leaves / 4)` around the hub, each subtree owning a
  sector proportional to its leaf count. Disjoint bands and disjoint sectors give a tree **zero
  crossings by construction**.
- **Rings.** Members placed on a regular polygon in cycle order; the rest of the ring's subtree
  hangs outward from its member.
- **Cross edges** get no special seed; the stress stage pulls their ends together.

### 5.3 Stress relaxation

Sparse stress majorisation:

- Targets: for every pair within `Hops` (default 3) in the BFS metric, target distance
  `d_ij × L`, weight `1 / d_ij²`; plus every point to each of `Pivots` (default 32, chosen by
  farthest-first traversal) at its BFS distance, weight `1 / d²` scaled by `1 / Pivots` so global
  shape is held without dominating local structure.
- One majorisation step moves each point to the weighted mean of its targets' implied positions.
  Gauss–Seidel order is the BFS order, so the result is independent of thread or hash order.
- A short-range repulsion between non-neighbour points closer than `L` (spatial hash grid, cell
  `L`) prevents collapse; a point–edge term pushes a point off any non-incident edge segment
  nearer than `L / 2` (same grid, segments inserted by the cells they cross), which is the
  point-model form of occlusion and replaces the quartic `StraightOcclusionPass`.
- **Constraint projection after every step** (§5.4).
- Stop when the largest move in a step is under `L / 100`, or at `MaxIterations` (default 300).
  Small graphs converge in a handful of steps; there is no mandatory pass count.
- **Determinism.** Points are always visited in index order and the grid is only ever *queried*
  from that loop, never enumerated: enumerating a hash grid would tie the drawing to hash and
  insertion order. Pivots come from farthest-first traversal seeded at the lowest-ranked anchor,
  ties broken by index.

### 5.4 Constraint projection

For a constrained pair (before `u`, after `v`), the compiler reads `u` first when
`y_u < y_v`, or `y_u = y_v` and `x_u < x_v`. In the point model the pair is **satisfied** when
either `y_v − y_u ≥ δ`, or `y_v = y_u` **exactly** and `x_v − x_u ≥ δ`, with `δ = max(L / 4, 1)`.
The same-row case demands exact equality, not nearness: a pair that is merely close in Y can
round to different rows in the wrong order, and equal floats round to equal integers.

After each majorisation step the pairs are visited in rank order (a topological order of the
constraint DAG — a cyclic set is refused by `LayoutGraph` at construction). A violated pair is
fixed by the **cheaper** of two moves, measured as displacement: push `v` down to `y_u + δ`, or
snap `v` onto `u`'s row (`y_v := y_u`) and push it right to `x_u + δ`. A pushed node carries the
members of its forest subtree that **take part in no constraint**; a constrained member stays and
is fixed by its own pair. Carrying constrained nodes is what would make the sweep unsound — a
carried node can be the *before* of a pair already visited, and if it were an ancestor of `v` in
the constraint DAG the two would chase each other without bound.

Sweeps repeat until one finds nothing to fix. Every fix increases `y_v` or `x_v` against a node
earlier in the DAG and never moves a constrained node otherwise, so on an acyclic constraint set
the sequence of fixes is finite; a guard of `constraints + anchors` sweeps turns a violation of
that argument into a refusal rather than a hang, mirroring `LayoutOrderRepair`.

This is what makes the statement rows of the reference picture possible: a chain of statements
can sit on one row reading east, which strict "Y increases" rules would forbid.

### 5.5 Shape

Before sizes return, the component is scaled anisotropically so its point bounding box has the
`TargetAspect` (default 1.25, the value Organic used). Scaling by axis preserves the order of Y
values and of X values, and so every constraint, and preserves crossings; it can shrink the
margin `δ` below one unit, which §5.7 restores. It is the only place aspect is decided.

### 5.6 Inflate — sizes return

For every pair of points within `2 × maxDiagonal` (grid query), compute the uniform scale
`s_ij` at which their footprints would clear each other by `NodeSpacing`: with half-extents
`h` and centre distances `Δx`, `Δy`, `s_ij = min` over the axes with a non-zero `Δ` of
`(h_i + h_j + NodeSpacing) / |Δ|` — the cheaper axis is the one that clears first. A pair with
`Δx = Δy = 0` cannot occur after §5.3's repulsion and §5.4's `δ`; `s = max(1, max s_ij)`. Scale every point about the component centre by `s`. Crossings
and order are unchanged by construction. Then run `LayoutOrderRepair.SeparateAcross` once with
`NodeSpacing` as the gap: after inflation it finds nothing in the common case and is the
order-safe backstop for two very unequal cards.

### 5.7 Finish

Convert centres to anchor top-left and round to whole units. Rounding and the axis scale of
§5.5 can both take a margin under one unit, so the projection of §5.4 runs once more on the
integer positions with `δ = 1` — the same rule, the same carry, and exact row equality survives
rounding because equal floats round alike. Then `LayoutOrderRepair.Apply` runs as the safety net
every other style runs and is **expected to report zero**; a non-zero count is a test failure
(§8). `LayoutMetrics` come from the existing counter, which is why `EdgeStyle` is an option at
all: the layout itself does not read it.

## 6. Complexity

Per iteration: O(n × k) for the hop targets (k = neighbours within `Hops`, bounded by degree³),
O(n × Pivots) for the pivots, O(n) expected for the grid terms, O(constraints) for projection.
BFS from the pivots is O(Pivots × (n + m)) once. For the corpus maximum with `Hops = 3`,
`Pivots = 32`, this is a few hundred thousand operations per iteration; 100 iterations sit
comfortably inside the 150 ms budget. A timing test gates the corpus-sized case in Debug at
1,000 ms, the way `HierarchicalLayout` is gated today.

## 7. Public surface

```csharp
public sealed record StressLayoutOptions
{
    public float NodeSpacing { get; init; } = 16f;      // gap between footprints after inflation
    public float TargetAspect { get; init; } = 1.25f;   // width over height, per component
    public int Hops { get; init; } = 3;
    public int Pivots { get; init; } = 32;
    public int MaxIterations { get; init; } = 300;
    public LayoutEdgeStyle EdgeStyle { get; init; } = LayoutEdgeStyle.Orthogonal;
    public Func<string, Wedge>? WedgeOf { get; init; }  // East, Full, Auto (Auto = East for a
                                                        // hub with a forest parent, Full for a root)
}

public sealed class StressLayout : IGraphLayout
{
    public StressLayoutOptions Options { get; init; } = new();
    public LayoutResult Compute(LayoutGraph graph);
}
```

`LayoutResult.RigidGroups` and `EdgeRouting` are empty. The modder adds `ScriptArrangeStyle.Stress`,
the pref value `"Stress"`, and routes it through `PlanWithFramework` with `wrapComponents: true`
and `WedgeOf` derived from the existing `FansEast` table (`Full` for `TStar`, `TPlanet`, `TGroup`,
`TStarShip`; `East` otherwise). Nothing else in the modder changes: the stored-order finalizer,
the geometry gate and the in-place apply all consume a `LayoutResult` as they do today.

## 8. Failure and refusal

The layout never refuses on geometry. Order is maintained by projection, so the only refusal is the
one `LayoutGraph` already raises for a cyclic constraint set. If `LayoutOrderRepair.Apply` in §5.7
ever reports a repair, that is a bug in §5.4 and a test failure, not a runtime path.

## 9. Testing

- Property tests on `LayoutTestGraphs.Random` and `Clustered` (the same fixtures the other styles
  use): every constraint holds; no two anchors tie; no two footprints overlap after inflation;
  identical output on repeated runs and across processes; `Repaired == 0`.
- A tree fixture (the `Wedge.East` case) has zero crossings by the straight-line counter; a ring
  fixture is a convex polygon in cycle order.
- Density: on the `Clustered` seeds that Organic applies (its own table lists which), the ratio of
  the longest to the median edge length is no greater than `OrganicLayout`'s on the same graph;
  logged for every seed, asserted only where Organic applied.
- Timing gate as in §6.
- Modder: the arrange suite gains the Stress style in its per-style checks; the drawn corpus is
  run by the owner after the `begin.svr` visual check, per the standing rule.

## 10. Assumptions to confirm

1. **Statement chains may read east on one row** (§5.4 allows a same-row order). If you want every
   ordered pair strictly below its predecessor, `δ` applies to Y only and §5.4 loses its second case.
2. **A fifth style, not a replacement.** Force and Organic stay selectable until the drawn corpus
   says which to retire.
3. **Aspect 1.25 per component**, as Organic used; the viewport still does not enter the layout.
4. **Hints are limited to the wedge.** Organic's `PackingHintOf` (declarations on top, world objects
   upper-left) is deliberately not carried over; `ComponentLayout`'s packing order decides.
5. **A wide `East` hub becomes a tall column** (a dialog with thirty answers is thirty rows). The
   reference tool fans such hubs; if the drawn corpus shows this hurting, a hub past a threshold
   can take `Wedge.Full` automatically. Not designed in until seen.
