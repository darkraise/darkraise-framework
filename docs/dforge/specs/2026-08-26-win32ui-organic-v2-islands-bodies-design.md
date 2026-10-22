# Win32UI Organic v2 — Islands, Bodies, Springs

**Date:** 2026-08-26
**Status:** SUPERSEDED. Historical record; do not read as current behaviour.

What survived: the island rule of §4 (bands merge only on constraint pairs crossing components) - but
Organic no longer runs inside `ComponentLayout`, so it now benefits Hierarchical and Tree only; the §6
cascade, minus its "a column is as wide as its widest card" rule, which commit `6ceac4d5` reversed to
ragged columns without recording it anywhere; the §7.2 gather refusal; and the §8 side ports.

What is gone: the whole of §7 body placement. `OrganicSimulation.SimulateBodies`, the gather between
bodies, `OrganicTighten` and the downward repair loop were replaced by planar embedding, grid seeding
and exact compaction, and were deleted on 2026-08-28. None of the §9 acceptance criteria was ever met;
the corpus drawn-occlusion bound was last measured at 49 against a gate of 16, before this work, and
never again. §3.5's measured id-versus-authored tie-break was never run.
**Scope:** `ComponentLayout` and `OrganicLayout` in `Darkraise.Win32UI.Layout.Graph`, `OrganicSimulation` (rigid bodies), `OrganicCascade` (back to columns, with joins), `OrganicGather` (one new refusal); the modder's `ScriptGraphProjection` (side ports for every link style, straight ring and fan links) and its arrange checks. Supersedes the cascade fold of `2026-08-26-win32ui-organic-cascade-fold-design.md`.

## 1. Purpose

The Organic tidy should draw what the original RScript editor draws for `MS_Begin` (`D:\Games Modding\SRHD\_assets\svr\begin.svr`, 241 objects, 236 links; `rscript_reference.png` in the modder repo): separate islands packed across a wide sheet — one per dialog tree, one world island, the state loop as a ring, stray if/op fans on their own — every link short, nothing crossing the sheet. Today the tidy draws one 180-card column with world hubs far from their groups, long links across the drawing, and 49 links over cards on the corpus against a gate of 16.

## 2. Findings that shape the design

Verified on `begin.svr` on 2026-08-26 with a throwaway harness that runs the framework's layouts and router on one island (scratchpad, not committed).

1. **The islands already exist; the band merge glued them.** `begin.svr` has 30 link-connected components: the world island (55 cards), seven dialog trees (59, 26, 18, 18, 10, 10, 7), five stray if/op fans (10, 4, 3, 2, 2) and 15 lone declarations. No link joins a dialog to the world. `ComponentLayout.MergeBands` merges consecutive bands whose *constrained-node rank ranges* overlap; every fan's children are constrained and the authored positions interleave, so the merge gave bands `[3, 180, 10, 2, 2, 10, 18]`. Only 5 of the 59 constraint pairs cross a component — the code-root chain; counting those alone gives `[3, 1, 4, 10, 2, 2]` with the world island and all seven dialogs as free, unordered islands. The same rule is why small bands sit under the big one.
2. **The reference is the author's own placement.** The stored `PosX/PosY` of `begin.svr` scaled by ~0.7 land every card where `rscript_reference.png` draws it. Inside a dialog island the author drew a layered picture — every message at one x, every answer at the next — with each chain on its own row and every join on the row between its two parents.
3. **The tree placer beats the layered placer on a dialog island.** The real dPlanetPlayer island (59 cards, 61 links, 3 joins) through the framework's placers, links routed by the real router with side ports, two-gap spacing: Tree (layered placer, parent leading) 2,912 × 1,464, 0 line crossings, 1 link over a card (a join's second link); Hierarchical 2,904 × 1,242, 70 crossings, 0 over; a staircase mock 1,990 × 2,796, 33 crossings; the fold cascade 2,424 × 1,068, 23 crossings. Subtree contiguity is what gives zero crossings: a chain owns its rows.
4. **The attachment point, not the placement, put links over cards.** With `EdgeAttachment.Perimeter` (the modder's Auto and Straight) a link steeper than the card's aspect leaves through the card's bottom edge into a row gap the router cannot use (2 × `CorridorMargin` plus a lane exceed 16 px), so the router draws the plain path through the cards below. A six-card toy — two columns, a link dropping six rows — is occluded with perimeter attachment and routes cleanly with a fixed right → left port. A one-gap column spacing (16 px) walls the router in; two gaps (32 px) route. On the tree island, side ports take Step from 3 crossings / 3 over cards to 1 / 1, Auto from 15 / 2 to 0 / 1, Straight from 0 / 10 to 1 / 1.
5. **The state ring cannot be a smaller circle.** The loop is 16 cards (eight states, the eight conditions between them), every card 232 wide in Standard mode; today's radius is 672 and the tightest circle on which they clear each other by a gap is 690. An ellipse at the canvas aspect saves 8–25 % of the area; a two-row racetrack a factor of five. The owner keeps the circle.
6. **The tie-break barely matters inside an island.** Every island through the tree placer with the unconstrained cards ranked by id, authored position, degree, or subtree weight: the dialog islands differ by at most two crossings and the joins' over-card links (which the join rule addresses); the world island differs a lot under a tree placer (48 / 19 / 39 / 49 crossings) — and the design does not send it through one. The corpus's "roughly doubled crossings" under id rank was measured with the fold cascade laying merged bands.

## 3. Decisions

1. Force placement acts **inside a component, between rigid bodies**; islands have no links between them, so they are packed, not simulated.
2. A dialog island (any single-source sub-DAG) is placed by the **tree placer**: columns by depth, subtrees contiguous, parent leading, a join on the row between its parents. The layered placer (70 crossings) and the staircase (2.3× taller, cannot place joins) were rejected on the numbers in §2.3.
3. **Every link style attaches at fixed side ports**; the outline attachment goes.
4. The **ring stays a circle** at today's `RingRadius`; fan and ring algorithms do not change.
5. **Tie-break by id** inside an island; affinity comes from the placer's rules; islands pack **largest-first**; the corpus is measured both ways once, with a named fallback (§9).
6. Approach 1 of three: islands → bodies → springs. Approach 2 (everything through the cascade, no force step) was rejected because a four-parent join sits at the mean row of parents spread across the island and the stars end up at the far right; approach 3 (force for every card) because the compiled order would rest on the repair pass.
7. Verification order: the owner's eye on `begin.svr` first; the full suites and the corpus after the picture passes.

## 4. Islands — `ComponentLayout`

- **A band is a link component.** `MergeBands` merges two components only when a constraint pair has one end in each; the merge range is computed over those *cross-component constrained* cards only. Components with no cross-component constraint are free bands.
- **The cross-band root rule uses the same cards.** `Band.Roots` holds only the band's cross-component-constrained cards. A band with none is placed wherever the packer puts it; a band with some is dropped no higher than the previous constrained band's lowest such card, as today.
- **Packing order.** Free bands first, largest footprint area first; then the constrained bands in the order of their lowest cross-component-constrained rank (today's order). Shelves at the canvas aspect as today. On `begin.svr` the code-root bands are all small and land together on the last shelf in compiled order.
- Declarations flow above in class rows; the run-of-singletons row; `IsolatedNodes`; unchanged.
- The Hierarchical and Tree tidies run inside the same packer and inherit the island fix; their inner placers do not change.

## 5. Bodies — `OrganicLayout`

Before anything is placed, one island is partitioned into **rigid bodies**:

1. **Fans** — a hub with its spokes (`OrganicSubstructures.Spokes`, `Fans`, `PlaceSpokes`, `FanOf`), unchanged.
2. **Rings** — strongly connected components of two or more, opened with `LayRing` at `RingRadius`, unchanged.
3. **Tree bodies** — for every *source* of the core (a card no other card in the island links into, spokes and ring members aside), the cards reachable only from that source form its private sub-DAG, laid by the tree placer (§6) as one body. A card reachable from two or more sources belongs to no tree body. A fan or a ring reachable only from one source is a leaf block inside that source's tree body (its box, as today); one reachable from several sources is a body of its own.
4. **Lone cards** — every remaining card (shared cards, a source with nothing private).

Links inside a body are placed by the body's rule and never move again. Links between bodies are the springs of §7. On `begin.svr` a dialog island is one tree body (with its fans as leaf blocks); the world island becomes about eleven bodies — two star fans, grDron's chain with the ring as its leaf block, grPartner's chain, four lone groups, two planets, stNone — with springs on the group → planet and group → state links.

## 6. The tree placer — `OrganicCascade`

Lays one tree body. The pre-fold shape with two rules restored; the fold is removed.

- **Columns by depth.** Every card sits in the column of its longest-path depth from the body's source; a column is as wide as its widest card; the gap before a column that *n* links enter is `max(LayerSpacing, (n + 1) × EdgeSpacing)` for orthogonal edges, `LayerSpacing` otherwise, and never less than `2 × CorridorMargin + LaneSpacing` (one router corridor) — the layout exposes that floor as `OrganicLayoutOptions.MinimumGap` (default 32) so the router's constants are not imported.
- **Subtrees contiguous, parent leading.** A parent's children stack downward in list order; each child's subtree occupies its rows before the next child begins, subtree heights summed (no contour tucking — every card of a later sibling's subtree is below or right of every card of the earlier one's, which the modder's `cascade-branches-do-not-interleave` check relies on); the parent is level with its first child. A chain runs right along one row.
- **A long chain wraps.** A run of single children longer than `FoldColumns` cards (default 8) continues on a new row under the run's first card, running right again, so a 40-card chain is eight columns wide instead of forty; the wrapped link is a mirrored flow link, which the gather and the tighten already keep.
- **Joins between their parents.** A card with several parents inside the body hangs off its deepest, last-ranked parent for its column and stacking; after the stacking it moves, with its subtree, to the mean row of its parents' rows, or to the nearest free row toward the deepest parent if that row is taken by a card of the same column. A join is in a later column than all its parents, so the move cannot put it above an earlier-ranked sibling of any set it belongs to.
- **Free siblings sort toward their outside links.** Siblings the constraints do not pin are ordered by the mean row of what their branch links to outside the branch, then rank; the placer runs once, reorders, runs again (the existing two-pass rule). Where a join's parents are free siblings this makes them adjacent, so the join lands between them.
- **Order by construction.** Constrained siblings keep list order stacked downward, so (Y, then X) holds. The float repair still runs at the end as a safety net.
- Removed: blocks, rows wrapping at `sqrt(area × AspectRatio)`, the four-item floor, the wrapped-row channel. `OrganicLayoutOptions.AspectRatio` remains only as the value the modder passes on to the packer; the cascade does not read it.

## 7. Placing the bodies — `OrganicSimulation`, gather, tighten, repair

An island with one body skips the simulation: it is placed by §6 alone and is fully deterministic.

Otherwise `Simulate` runs over bodies: a body is a box whose centre is the particle; a spring per link between two bodies, at the spring length plus half of each box's extent along the spring, so boxes rest a gap apart; repulsion between centres with today's local cutoff; gravity to the centroid; today's flow bias (source left of target); seeded on the diagonal in rank order; 200 iterations; deterministic. Then:

1. `Separate` over bodies, rigid.
2. `OrganicGather` with bodies as its units, plus one new refusal: a vertical move that would put a flow link's ends on one row with the downstream card left of the upstream one is rejected (the 42 backward same-row links of the corpus).
3. `OrganicTighten` with bodies as clusters, its flow-link rule as today.
4. The downward repair loop as today.

`FoldDepth` loses its role (the simulation no longer takes a core deeper than a threshold; it takes bodies) and is removed from `OrganicLayoutOptions`; `FoldColumns` stays as the chain-wrap width of §6; `TightenRounds` stays.

## 8. Modder

- **Side ports for every link style.** `ScriptGraphProjection.RouteEdges` attaches every link at fixed handles: a target whose card starts right of the source card's right edge is `out-right → in-left` whatever its row; otherwise `out-bottom → in-top` when the target is below, `out-right → in-left` for a back-link. `EdgeAttachment.Fixed` on every node for every style; a straight line runs port to port.
- **Ring and fan links are straight.** The projection detects rings (a strongly connected set of two or more over the document's links) and fans (a hub's degree-one neighbours) and draws their links straight whatever the chain rule says.
- Auto's reach rule stays. `ScriptArrange` keeps passing `metrics.AspectRatio` to the packer and `FanOf` to the layout; the verify-before-commit, the stored-unit repair, the refusals, the capture hook and `MODDER_CAPTURE_DUMP` stay.
- `ScriptArrangeTest`'s cascade checks are re-read against §6: children a column right of their parent, siblings stacked in rank order, a join on its parents' mean row, free siblings sort toward their links; `ordered-answers-fan-right-or-below` goes back to stacking.

## 9. Verification order and success criteria

**Order.** Each task is built with its own tests (TDD, as always). When the framework and modder work is in, capture `begin.svr` through the hook (`MODDER_VERIFY_SCRIPTGRAPH="file=…\begin.svr,tidy=organic,mode=Standard,density=Normal"`, `MODDER_CAPTURE`, `MODDER_CAPTURE_SIZE=2400x1500`; Simple and Standard; Auto, Step and Straight) and put the pictures in front of the owner. Only after the owner's yes: the full framework suite, `MODDER_SCRIPTARRANGETEST`, `MODDER_SCRIPTVIEWTEST`, `MODDER_SCRIPTEDITTEST`, the six corpus sweeps with `MODDER_SCRIPTARRANGECORPUS_DRAWN=1`, and the rank measurement below.

**Criteria** on `begin.svr` (Simple and Standard, Normal density, every link style) and the corpus:

- Links drawn over a card: 0 on `begin.svr`; corpus Organic drawn-occluded ≤ 16.
- Line crossings on `begin.svr`: ≤ 2 per dialog island; the world island reported, judged by eye.
- Inter-body link length on the world island: mean and max reported; max ≤ 4 card widths.
- Area: `begin.svr` within a factor of two of the canvas aspect in both modes; fit zoom reported against today's 0.25 (Simple) and 0.18 (Standard).
- Overlaps 0; every order pair holds; byte gate `mismatched = 0` on all six sweeps.
- Rank: the Organic corpus sweep once with the id tie-break and once with authored position; if id is worse on drawn crossings by more than 10 %, the fallback — authored position on a file's first tidy, id afterwards — is adopted and recorded in the plan ledger.
- The owner's eye on the rendered app is the final gate.

## 10. Testing

Framework — `ComponentLayoutTests`: two components merge only on a crossing pair; a free band is never dropped under a constrained one; largest-first order; the code-root row holds without repair. `OrganicCascadeTests` rewritten to §6: columns by depth, contiguity and contour, leading parent, a chain on one row, a join on its parents' mean row, free siblings toward their links, the gap floor, order by construction, no overlap. `OrganicSimulationTests`: a body keeps its interior; two linked bodies rest a gap apart; a body linked to two others lands between them; a one-body island is untouched. `OrganicGatherTests`: the backward same-row refusal. `NodeGraphCorridorRoutingTests`: a link one column over and six rows down routes with side ports (the toy that failed). The property tests (constraints hold, no overlap, attached nodes absent, determinism) at the new defaults. Modder: the three suites and the six sweeps, after the visual gate.

## 11. What happens to `feat/organic-gather`

Kept: `OrganicGather`, the repair loop with downward separation, `EdgeRoutingMetrics.OccludedEdges/WalledIn`, the `PortCell` router fix, the sibling reorder keyed (row, column), the modder's id rank, the Auto reach rule, the capture hook and dump, the corpus switches. Superseded: the fold (`7ec350c9`, `8cb0f9ab`, `9ed922c8`, `dd61f8ad`, `12bbeb41`). The new work goes on a new branch from `feat/organic-gather` in each repo; whether the old branch merges first is the owner's call.

## 12. Out of scope

A new ring shape; a 2-D bin packer beyond shelves; a user-facing preference for any of this; the Hierarchical and Tree tidies' inner placers; per-edge attachment in the framework (the modder sets fixed attachment on every node).
