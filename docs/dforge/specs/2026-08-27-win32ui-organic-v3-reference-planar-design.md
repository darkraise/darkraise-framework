# Win32UI Organic v3 — Reference-Planar Layout and Unified Routing

**Date:** 2026-08-27
**Status:** Partly shipped, and the authority for the geometry that ships. Tasks 1-13A were implemented;
Task 14 never ran, so the 150 ms Release budget in §11 has never been enforced and no post-v3 corpus
sweep was recorded. The §14 acceptance was never reached: the one six-way `begin.svr` run had every
Standard variant refuse, and the only clean capture failed the visual check at 0.05 fit zoom.

The physical-first amendment that followed this document was retired on 2026-08-28 - see
`2026-08-28-win32ui-organic-v3-physical-first-placement-design.md`. The quotient path described here is
what ships.
**Scope:** `Darkraise.Win32UI.Layout.Graph`, `NodeGraph` routing and geometry metrics, and Darkraise Modder's script layout adapter, capture harness, and acceptance suites. This design supersedes the geometry, routing, validation, packing-aspect, and acceptance portions of `2026-08-26-win32ui-organic-v2-islands-bodies-design.md`; its script semantic-order and reference-substructure decisions remain in force unless replaced explicitly below.

## 1. Purpose

Auto-arranging `begin.svr` must produce the same visual language as the original RScript editor reference in `D:\Repositories\Personal\darkraise-modder\rscript_reference.png`: a stable landscape sheet, declarations across the top, a recognizable world system and state ring, separated dialog cascades and small condition fans, short local links, and balanced whitespace.

Correctness is geometry-wide, not router-local:

- node rectangles and visible presentation footprints never overlap;
- edges never intersect a non-endpoint node footprint;
- distinct edges never share a collinear segment;
- planar components contain no proper edge crossings;
- non-planar components contain only explicitly marked jump-bridge crossings;
- semantic ordering, deterministic output, undo, and byte-identical compilation remain mandatory;
- Release layout, routing, and final validation stay within 150 ms on the documented 1,242-node script-shaped performance fixture.

The goal is not pixel reproduction. The modder uses different cards, labels, colors, and icons. The required likeness is the reference's graph composition, recognizable substructures, relative landmark placement, link locality, and whitespace.

## 2. Findings and constraints

The implementation review and live 2400×1500 captures established these root causes and gates:

1. `ScriptCardMetrics.Footprint` computes the card's offset inside its presentation footprint, but `ScriptGraphView.Metrics` discards that offset. Simple-mode labels are therefore laid out from the wrong origin. The live Simple/Auto fixture reported a footprint overlap between planets 1 and 111.
2. `NodeGraph.LastRoutingMetrics` covers only Step and SmoothStep edges, while the modder presents it as whole-graph drawn geometry. Straight captures reported zero drawn occlusions even when the planner reported 17 Simple and 14 Standard links under cards.
3. Auto clearance uses 33 samples. A long link can pass through a card between samples and be classified as Straight, bypassing obstacle routing.
4. The live `begin.svr` gate still has routed occlusions: one in Simple/Auto, one in Simple/Step, one in Standard/Auto, and two in Standard/Step.
5. Packing follows the current viewport aspect. The same script can change from a landscape composition to a tall stack when the editor is narrow, although the reference composition is stable.
6. The graph may be non-planar. Absolute zero crossings is therefore required only for planar components. Non-planar crossing-number optimization is NP-hard and cannot be solved optimally under the time budget; the implementation uses deterministic bounded minimization and marks every retained crossing.
7. Position is program order in RScript. Order constraints and the final `ScriptOrderSnapshot` check remain hard correctness constraints.

The framework is generic. It must not contain RScript class names. The modder supplies classification hints and presentation geometry through public layout inputs.

## 3. Chosen architecture

The chosen approach is a structure-aware, planar-first layout followed by unified global routing and exact final validation.

Rejected alternatives:

- A global force/stress layout preserves an organic look but cannot guarantee crossing-free planar output or a bounded high-percentile runtime.
- A purely hierarchical or orthogonal layout provides predictable clearance but loses the original editor's rings, radial systems, local fans, and island composition.

The pipeline is deterministic:

1. Build exact node content and presentation-footprint geometry.
2. Split link-connected islands and recognize declarations, cascades, rings, fans, and residual bodies.
3. Place each recognized body with its dedicated reference-style algorithm.
4. Contract bodies into a quotient graph and compute planarity plus a cyclic embedding.
5. Place and compact the quotient graph without changing a planar embedding.
6. Pack islands onto a stable reference-shaped landscape sheet.
7. Convert to stored coordinates with rigid-cluster order correction.
8. Route every visible edge through one routing model.
9. Validate all final node and edge geometry.
10. Commit one undoable edit only if semantic and geometry validation both pass.

## 4. Geometry model

### 4.1 Content and clearance rectangles

`LayoutNode.Size` remains the actual content/card size and `LayoutResult.Positions[id]` remains that card's top-left. `LayoutNode` gains a `Clearance` rectangle relative to the card top-left. Its default is `(0, 0, Size.Width, Size.Height)`.

An outside label whose footprint is `Width × Height` and whose card begins at `(OffsetX, OffsetY)` is represented as:

```text
Clearance = (-OffsetX, -OffsetY, Width, Height)
```

`LayoutGraph.Footprint` starts with the node's clearance rectangle and unions attached descendants recursively. It may extend left or above the card origin. Existing consumers that do not set clearance retain current behavior.

`GraphNode` gains the same relative obstacle rectangle. The modder projection assigns it from `ScriptCardMetrics.Footprint`. NodeGraph routing and final validation use the visible obstacle rectangle, not merely `GraphNode.Width/Height`.

### 4.2 Exact predicates and spatial index

One framework geometry module owns:

- segment/rectangle intersection, with endpoint-node exemptions only;
- proper segment crossing;
- collinear overlap;
- polyline/rectangle and polyline/polyline intersection;
- shared endpoint classification;
- route length and bend count.

No sampling is permitted for correctness decisions.

A deterministic uniform spatial hash indexes obstacle rectangles and accepted route segments. Cell size derives from median visible card width plus clearance and is clamped to avoid pathological tiny or huge cells. Exact predicates decide the result after the index produces candidates. Crossing and collision validation must not scan all node-edge or edge-edge pairs.

## 5. Organic decomposition and dedicated bodies

`OrganicLayout` becomes an orchestrator over focused internal components.

### 5.1 `OrganicDecomposer`

The decomposer returns link-connected islands, isolated declaration runs, recognized substructures, residual nodes, rigid bodies, and the body quotient graph. Recognition order is deterministic:

1. attachment families;
2. strongly connected rings;
3. full or east-facing fans supplied by consumer hints;
4. single-source cascade bodies;
5. residual shared or world bodies;
6. lone cards.

Each card belongs to exactly one rigid body. Links internal to a body never change its internal geometry after body placement.

### 5.2 `OrganicBodyPlacer`

- **Declarations:** compact class/rank ribbons across the top.
- **Cascades:** longest-path depth columns, contiguous sibling subtrees, leading parents, horizontal chains, bounded wrapping, and joins between parent rows. Constraint order is by construction.
- **Rings:** circular placement with radius large enough for the exact clearance rectangles plus configured gaps.
- **Full fans:** radial sectors around world hubs. Neighbouring linked bodies influence the chosen free sector before the fan is finalized; spokes are not moved after the body becomes rigid.
- **East fans:** flow leaves stack or fan to the right without interleaving sibling subtrees.
- **Residual bodies:** compact local placement seeded by authored rank and adjacency.

Consumer hints are generic values such as `Auto`, `Cascade`, `FanEast`, `FanFull`, and preferred flow direction. Darkraise Modder maps RScript types to those hints.

## 6. Planarity, embedding, and body placement

The quotient graph removes self-loops for embedding and treats parallel links as one topological edge with multiple later routing lanes.

### 6.1 Planar quotient graphs

A deterministic left-right planarity test returns a combinatorial embedding. Articulation points split the graph into biconnected blocks. Each block is augmented virtually and receives a crossing-free grid seed; articulation blocks occupy disjoint wedges around their shared body.

The seed is only topology. `OrganicBodyCompactor` then shortens springs and distributes whitespace while preserving:

- the cyclic edge order around every body;
- the orientation of the embedding's protected faces;
- minimum body-body separation;
- minimum body-edge separation;
- preferred left-to-right flow constraints.

It runs a graph-size-bounded number of deterministic iterations over the quotient graph, never over all original cards. Exact validation follows compaction. If clearance fails, the component scales by deterministic factors and retries routing; it does not randomize or change embedding.

### 6.2 Non-planar quotient graphs

A deterministic maximum-planar-subgraph heuristic inserts topological edges in priority order: body-internal/reference-defining edges first, then semantic flow rank, then stable edge id. Edges whose insertion destroys planarity become residual edges.

The planar subgraph uses the planar pipeline. Residual edges route after all planar lanes. Candidate cost strongly penalizes crossings, then bends and length. The search is bounded by graph-size-derived candidate and expansion counts. Retained proper crossings receive jump-bridge metadata; no unmarked crossing is valid.

The implementation promises the lowest-cost result found within the deterministic bound, not the mathematical crossing number.

## 7. Stable island packing

`ComponentPacker` replaces viewport-shaped shelf behavior for Organic layout.

- The target drawing aspect is 1.25 by default for the modder, with an accepted final range of 1.1–1.5.
- The viewport affects fit zoom only.
- The largest world/reference island is placed first toward the upper-left below declarations.
- Other islands use deterministic skyline/free-rectangle packing by area, rank, and component id.
- Dialog cascades prefer the right and lower regions; small condition fans fill compatible free regions.
- Packing preserves generous component gaps rather than filling every hole.
- Cross-component semantic constraints become packing precedence constraints. They do not merge unrelated link components into one body or band.

The generic framework keeps configurable target aspect and placement hints; the modder supplies the reference-oriented defaults.

## 8. Unified routing

Every visible edge participates in a single route geometry and final metric model, including Straight, Auto, Step, custom, self-loop, and parallel edges.

### 8.1 Port candidates

The consumer may supply preferred sides, but the router evaluates compatible source/target pairs:

- ring and full-fan spokes prefer clear perimeter-to-perimeter straight segments;
- cascades prefer right-to-left flow;
- downward and backward links consider side and vertical alternatives according to corridor feasibility;
- self-loops reserve an exterior loop lane;
- parallel links receive distinct endpoint offsets and lanes.

### 8.2 Route candidates

Routing order is planar embedding edges, reference-defining ring/fan edges, semantic-flow edges, then residual non-planar edges. For each edge:

1. exact clear straight segment when the selected style permits it;
2. short L, Z, or dogleg visibility candidates;
3. sparse corridor-graph A* over obstacle-side channels;
4. a distinct parallel lane beside a compatible accepted run;
5. non-planar crossing route with jump bridges, only for residual edges.

The cost order is invalid geometry, unpermitted crossing, collinear overlap, crossing penalty, bend penalty, length, then stable candidate id.

Obstacle rectangles are inflated by routing clearance. Accepted edge lanes are also indexed obstacles for collinear-overlap prevention. Shared endpoints are exempt; shared interior geometry is not.

### 8.3 Retry and refusal

A bounded local rip-up pass may reroute only edges in the conflicting spatial cells. A planar component may then expand once and reroute from its preserved embedding. If exact validation still finds a crossing, edge-node intersection, or edge overlap, layout refuses. It never returns a knowingly invalid planar result.

Straight style does not silently bend. Placement may expand to make a straight route possible; otherwise a planar Straight layout refuses. Auto and Step may use their permitted polyline candidates. All three styles use identical node positions for a successful arrange.

## 9. Exact validation and metrics

`GraphGeometryValidator` examines final rendered geometry after stored-coordinate conversion and routing. It returns structured diagnostics and these whole-graph metrics:

- node-node content overlaps;
- presentation-footprint overlaps;
- edge-node intersections;
- collinear edge overlaps;
- proper crossings;
- unmarked crossings;
- bridges;
- route length;
- bends;
- route searches and local retries;
- layout, routing, and validation elapsed time.

Metrics include every visible edge. `LastRoutingMetrics` either becomes whole-graph geometry metrics or is clearly separated from the authoritative validator result; it may not be presented as complete while excluding Straight/custom edges.

A planar component is valid only with zero overlaps and zero crossings. A non-planar component is valid only with zero node/edge overlaps, zero unmarked crossings, and one bridge record per retained proper crossing.

## 10. Modder integration and semantic safety

`ScriptLayoutGraph.Build` supplies:

- actual card size;
- the relative presentation-clearance rectangle;
- attachment relationships;
- semantic order constraints and rank;
- generic Organic placement hints;
- stable component/reference hints for `begin.svr`-style packing.

Organic placement is independent of `LinkStyle`. Changing Auto, Step, or Straight reroutes the same node positions.
The placement pass reserves the strict union of their needs: unobstructed embedding tubes for Straight and sufficient
corridor clearance for Auto/Step. A file may therefore use one position map for all three styles without computing a
more compact but style-specific arrangement.

After layout positions are converted to stored units, order correction translates the smallest rigid body or complete island that can restore the constraint. It never nudges one card into geometry already validated for another body. The stored positions are projected back into display space, all routes are built, and exact geometry validation runs before `ScriptOrderSnapshot` and the undoable edit commit.

Any failure returns structured stage and offender details to the existing refusal channel. The source document remains unchanged. Successful arrange remains one undo entry.

## 11. Determinism and performance

Output must not depend on hash iteration order, wall-clock cutoffs, thread scheduling, previous layout, or viewport size. All queues, candidate lists, embeddings, retries, and spatial-index results have explicit rank/id tie-breaks.

Work bounds derive from graph size. A dense graph degrades to additional marked bridges or a deterministic refusal, never unbounded search.

Expected complexity:

- decomposition and planarity: `O(V + E)` on original and quotient graphs;
- recognized body placement: `O(V + E)`;
- quotient compaction: bounded `O(B²)` only while body count `B` is below a fixed small threshold, spatial-neighbour iteration above it;
- packing: `O(C log C)` for `C` islands;
- routing: sparse channel searches with spatially local collision checks;
- validation: spatially indexed candidate pairs, not global `O(E² + VE)` scans.

The performance gate is a warmed, non-parallel Release run, best of three measured executions on the documented 1,242-node script-shaped fixture:

```text
layout + routing + exact validation <= 150 ms
```

Stage times and size-derived work counters are logged so a wall-time regression can be attributed. Runtime decisions never use elapsed time.

## 12. `begin.svr` reference comparison

The six mandatory captures are Simple and Standard modes crossed with Auto, Step, and Straight, Normal density, at 2400×1500. The whole graph must be fitted without UI cropping. All six must use identical node positions.

Each capture is placed beside `rscript_reference.png` at the same normalized content extent in a generated contact sheet. The contact sheet includes geometry metrics and similarity scores.

### 12.1 Machine-readable reference proxy

The unmodified authored positions in `begin.svr` are the machine-readable proxy for the original RScript composition.
Node ids map the authored and arranged drawings. The comparison fits the positive uniform scale and translation that
minimize squared node-centre displacement. Rotation, reflection, and anisotropic scaling are forbidden. Metrics use
visible anchor nodes; attached presentation objects follow their anchor and do not receive independent samples.

The automated gate measures:

- normalized RMS displacement of the centroids of link-connected components with at least two anchors, plus the
  declaration ribbon treated as one group, at most `0.12` of the reference drawing diagonal;
- normalized RMS node displacement, at most `0.22` of the reference drawing diagonal;
- four-nearest-neighbour preservation, at least `75%`;
- Spearman correlation of all pairwise visible-anchor distances, at least `0.70`;
- ring radial coefficient of variation, at most `0.15`;
- dialog-cascade depth monotonicity, at least `90%` of structural forward links;
- drawing aspect in `[1.1, 1.5]` around the reference's `1.242`;
- maximum ordinary inter-body link length, at most four mean card widths.

Thresholds are regression tripwires, not a substitute for seeing the image.

### 12.2 Mandatory visual comparison

The owner compares the contact sheet for these landmarks:

- declaration ribbons across the top;
- world system in the upper-left;
- stars, planets, and groups in similar relative sectors;
- the state loop adjacent to the world system and visibly circular;
- dialog and quest cascades separated toward the right and lower regions;
- small `if/op` fans occupying isolated whitespace;
- comparable island sizes, spacing, landscape balance, and link locality.

Automated acceptance cannot approve the final look. Explicit owner confirmation that the six captured modder graphs have the same overall composition and feel as `rscript_reference.png` is the final visual gate.

## 13. Testing strategy

Every behavior is implemented test-first with a witnessed failing test.

### 13.1 Framework unit tests

- Exact geometry: long-segment rectangle hits, tangent policy, collinear overlap, shared endpoints, polylines, and inflated obstacles.
- Clearance origins: rectangles extending left, right, above, and below card content, including attachments.
- Planarity: trees, cycles, grids, articulation blocks, parallel edges, self-loops, `K5`, and `K3,3`.
- Body placement: declaration ribbons, cascade contiguity and joins, circular rings, east/full fans, and rigid interiors.
- Packing: stable aspect, largest-first placement, whitespace, precedence without component merge, and viewport independence.
- Routing: alternate ports, Straight exact visibility, Step/Auto candidates, parallel lanes, self-loops, local rip-up, planar zero crossing, and non-planar bridges.
- Validator: every metric covers Straight, Step, Auto, custom, parallel, and bridged routes.

### 13.2 Generated properties

- Generated planar graphs have zero node, footprint, edge-node, edge-overlap, and crossing counts.
- Generated non-planar graphs have zero node/edge overlaps and zero unmarked crossings.
- Constraints hold before and after configured coordinate quantization.
- Two runs return identical positions, routes, ports, lanes, bridges, diagnostics, and metrics.
- Attached nodes remain absent from anchor positions and ride with their anchor.

### 13.3 Modder gates

- The existing `MODDER_SCRIPTARRANGETEST`, `MODDER_SCRIPTVIEWTEST`, and `MODDER_SCRIPTEDITTEST` suites remain green.
- Corpus sweeps for all modes and styles require byte-identical output and no new refusal for a previously accepted file unless the previous result was geometrically invalid and is listed for owner review.
- Whole-graph metrics replace router-only capture conclusions.
- `begin.svr` runs the six geometry gates, reference-similarity measurements, and contact-sheet visual gate from §12.
- The 1,242-node Release performance fixture satisfies §11.

## 14. Acceptance criteria

Implementation is complete only when all of these hold:

1. No production behavior was added without a test that failed first for the expected reason.
2. All focused and full framework tests pass.
3. All three modder suites pass.
4. Corpus compilation remains byte-identical.
5. `begin.svr` in all six variants has:
   - node-node overlaps `0`;
   - footprint overlaps `0`;
   - edge-node intersections `0`;
   - collinear edge overlaps `0`;
   - unmarked crossings `0`;
   - planar-component crossings `0`;
   - identical node positions across link styles;
   - all §12.1 similarity thresholds satisfied.
6. The Release performance gate is at most 150 ms.
7. The generated contact sheet is explicitly approved by the owner against `rscript_reference.png`.

## 15. Migration and compatibility

New geometry properties default to current content-box behavior. Existing Hierarchical and Tree layout results remain source-compatible and do not adopt reference-specific packing unless configured. Existing edge-style APIs remain accepted while their routes enter the unified validator.

Implementation proceeds in independently gated slices: exact geometry and footprints; authoritative metrics; decomposition boundaries; planarity; reference body placement; stable packing; unified routing; stored-coordinate finalization; similarity tooling; performance and corpus gates. No slice deletes the previous path until its replacement passes equivalent focused tests.

## 16. Out of scope

- Exact minimum crossing-number computation for non-planar graphs.
- Pixel-level similarity between the differently themed RScript and modder renderers.
- Changing RScript compilation order or file semantics.
- Interactive continuous force simulation.
- Automatic layout after every manual drag; this design governs explicit auto arrange and rerouting of its result.
- A general-purpose external graph-layout dependency or yFiles runtime integration.

## 17. yFiles reference influences

The architecture was checked against the official yWorks material requested for this review:

- [Layout Styles demo source](https://github.com/yWorks/yfiles-for-html-demos/tree/master/demos/showcase/layoutstyles/) and its [Organic configuration](https://github.com/yWorks/yfiles-for-html-demos/blob/master/demos/showcase/layoutstyles/OrganicLayoutConfig.ts): separate component arrangement, deterministic mode, minimum node distance, compactness, node/edge-overlap avoidance, and dedicated cycle/chain/star/parallel/tree substructure controls are independent concerns. This supports the decomposer → rigid body placer → component packer split rather than one monolithic force pass.
- [OrganicLayout API](https://docs.yworks.com/yfiles-html/api/OrganicLayout/): organic layout aims for compact local adjacency and symmetry, supplies special handling for substructures, components, labels, self-loops, and parallel edges, and exposes quality/runtime controls. It also states that its node-edge avoidance option is not an absolute guarantee. This design therefore adopts the useful staged structure but adds an authoritative exact validator and refusal contract.
- [Organic edge routing guide](https://docs.yworks.com/yfiles-html/dguide/organic_routing/): obstacle-free routing needs sufficient space between nodes and is normally applied after node placement. That directly informs the strict-union placement clearance, the post-placement unified router, and the deterministic expansion retry.
- [Node margins guide](https://docs.yworks.com/yfiles-html/dguide/layout-features/layout-node_halos.html): asymmetric margins reserve presentation space around nodes. `LayoutNode.Clearance` and `GraphNode.RelativeObstacle` are the local equivalent, including labels that extend left or above the card origin.
- [Layout stages guide](https://docs.yworks.com/yfiles-html/dguide/layout-features/layout-layout_stages.html): routing is commonly a postprocessor after the main layout. The chosen pipeline follows that separation while validating the final stored-coordinate projection rather than trusting placement metrics alone.

These are behavioral references, not copied implementations. Darkraise remains dependency-free and uses deterministic graph-size bounds instead of wall-clock stopping because identical output and the 150 ms acceptance gate are part of its contract.
