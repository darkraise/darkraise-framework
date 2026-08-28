# Organic v3 Physical-First Placement Design Amendment

**Status:** RETIRED 2026-08-28. Implemented as Tasks 1-3 and part of Task 4, then removed in full.

Its own execution ledger (`.superpowers/sdd/2026-08-28-win32ui-organic-v3-physical-first-placement/progress.md`,
final entry) ruled the architecture a dead end: "separately solving exact physical geometry and then
semantic order is architecturally incompatible for `begin.svr`". The last real measurement, checkpoint 3,
finished stored-order correction and still refused at node pair 117/118 with 21 node overlaps, 33
edge-node intersections and 322 unmarked crossings.

Two further facts settled it. The path never ran on the graph it was built for: the gate required every
body to be `Lone` or `Residual`, which no cascade, ring or fan satisfies, so `begin.svr` always took the
quotient path. And the singleton fallback it added published drawings that violated the order
constraints it was given - `LayoutPropertyTests` was already catching that as "applied seed 10 broke a
constraint".

The subsystem was deleted (about 7,300 lines including tests). A rigid-order refusal now refuses.
Tasks 5-8 were never started. This document is kept as the record of the attempt, not as a live design.
**Amends:** `2026-08-27-win32ui-organic-v3-reference-planar-design.md`
**Scope:** Organic multi-body island embedding, compaction, and reference-coordinate measurement

## 1. Reason for the amendment

The original design places rigid body interiors, embeds the contracted body quotient, and only later expands and validates physical edges. The real `begin.svr` gate exposed two consequences:

- a point-planar quotient seed required `2^11` global dilation to clear body rectangles, while the bounded local compactor could recover only about 1,152 relative units from a 40,960-unit separation;
- an `OrderedShared` K3,6-derived island had a valid 15-edge physical planar backbone, yet precedence repair and heuristic member profiles could preserve the quotient rotation only by demoting seven physical accepted edges.

The accepted physical graph and rigid-body geometry were being solved in the wrong order. Further internal-profile heuristics are rejected.

## 2. Goals and non-goals

### Goals

- Seed geometry from the expanded accepted physical graph before final rigid-body bounds are frozen.
- Preserve the selected physical accepted/residual partition, physical cyclic rotations, protected faces, semantic order, and dedicated RScript structures.
- Produce compact rectangle-aware placement without global power-of-two whitespace surviving into the result.
- Reserve direct edge-node clearance for every physical edge so Auto, Step, and strict Straight can share one position map.
- Retain deterministic, output-sensitive performance suitable for the 1,242-node gate.

### Non-goals

- No `begin.svr`, body-number, stable-ID, mode, or link-style special cases.
- No relaxation of exact geometry, bridge, semantic-order, or similarity thresholds.
- No bent fallback for Straight and no unsafe rendered fallback for an omitted unified route.
- No general-purpose nonlinear, SAT, or mixed-integer solver.
- No attempt to compute the mathematical minimum area or crossing number.

## 3. Revised pipeline

For every multi-body Organic island, steps 3–5 of the original pipeline are replaced by:

1. Recognize rigid bodies and emit **body templates**, not final world coordinates.
2. Classify the expanded physical graph into accepted and residual edges in deterministic semantic order.
3. Compute a combinatorial embedding and grid seed for the accepted **physical** graph.
4. Fit body templates to that seed and derive flexible body interiors from their physical member vertices.
5. Compact the resulting clustered physical placement with exact geometry, rotation, face, precedence, and direct edge-node constraints active together.
6. Freeze derived local body coordinates when the exact-valid physical seed is accepted; freeze final world body translations only after clustered compaction is accepted.
7. Pack islands, convert to stored coordinates, route all styles, and run the existing final semantic and geometry gates.

The quotient graph remains useful for decomposition, articulation grouping, island relationships, and candidate block moves. It is no longer the sole source of geometric embedding truth.

## 4. Body templates

Each rigid body declares one of two internal-placement policies.

### 4.1 Fixed-reference templates

Recognized rings, full fans, and cascades retain their dedicated body-local algorithms. In the current production decomposition, an east-fan hint deliberately emits a cascade body, while declaration ribbons are island-packer structure rather than `OrganicBody` instances. `Declaration` and `FanEast` remain accepted factory compatibility kinds for explicitly constructed inputs, but tests may not invent local coordinates and label them recognizer output. Production body templates expose:

- immutable member-relative rectangles;
- an explicit ordered list of allowed orientations; when the existing body contract supplies none, the only allowed orientation is its existing orientation;
- physical incident member and side preferences;
- internal accepted edges and semantic-order constraints.

The physical seed positions the template as a cluster. A deterministic finite orientation choice may be used only when the original body contract permits it. No reflection or member reorder is inferred implicitly.

### 4.2 Embedding-derived templates

`OrderedShared` and residual shared bodies with multiple external incidences derive member-relative coordinates from their accepted physical seed:

- member order is the repository `(Y, X, numeric ID)` order;
- the physical cyclic incidence around every member is retained;
- clearance rectangles are separated by configured gaps;
- internal edges remain represented and exactly validated;
- the derived local coordinates become rigid only after all island constraints pass.

This replaces parabola, ring, moment-curve, or other guessed profiles. The graph embedding determines the profile.

## 5. Accepted physical backbone

The maximum-planar-subgraph policy runs over stable physical edge identities before geometric placement. It produces one immutable candidate containing:

- accepted and residual physical edge IDs;
- cyclic incidence at every physical node;
- protected physical face orientations;
- body membership and internal edges;
- deterministic semantic priority and tie-break data.

Placement may not silently demote an accepted edge. A candidate that cannot be realized with exact body geometry is refused with stage and offender details. A later implementation may add bounded deterministic backbone exchanges only through a separately specified and tested extension; this amendment does not authorize heuristic demotion.

Parallel edges and self-loops retain their existing lane/loop metadata contracts. Residual edges may cross edges and receive bridges, but all physical edges—accepted or residual—must clear nonincident card footprints in the shared position map.

## 6. Physical seed and cluster fitting

`PhysicalEmbeddingSeedBuilder` is an internal focused component. Its logical inputs are:

- physical nodes, content and clearance rectangles;
- accepted physical edges and their combinatorial embedding;
- residual physical edges for direct edge-node clearance only;
- body templates and membership;
- semantic precedence constraints;
- configured gaps and stable ranks/IDs.

Its result contains physical member coordinates, derived body-local coordinates, body world translations, and the unchanged accepted/residual and rotation metadata.

The seed builder:

1. obtains the deterministic planar grid seed for accepted physical vertices;
2. groups seed vertices by body;
3. fits fixed templates using their finite allowed choices;
4. derives flexible template coordinates from the seed while preserving member order and incidence;
5. regularizes flexible members and body anchors through a certified deterministic dyadic family restricted to the positive limiting sign cell adjacent to `t = 0`; exact rational/Sturm predicates select the largest reciprocal power `2^-e` for which the closed interval `(0, 2^-e]` contains no relevant event root, then probe that value and smaller reciprocal powers. Relevant events include accepted-edge nondegeneracy, every accepted edge against every foreign accepted vertex, incident-ray pairs, protected faces, active precedence boundaries, and incident-cone boundaries. This preserves accepted topology, protected faces, and precedence while removing direct edge-node degeneracies;
6. applies cluster-aware power-of-two dilation only when positive-area clearance requires it, scaling body anchors and flexible locals but never fixed-template local deltas;
7. requires an exact admissibility certificate for fixed incident clearance cones and limiting rotation/face/precedence signs, validates every distinct finite probe subject only to the plan's proved pruning rules, and selects the lexicographic minimum exact-clear candidate;
8. hands the clustered seed to exact compaction.

The certified family is intentionally narrower than arbitrary joint semialgebraic feasibility. It does not enumerate later algebraic event cells or every dyadic rational: reciprocal powers are complete only for the certified positive limiting cell adjacent to `t = 0`. Rectangle placement first follows repository binary32 `GraphRect` semantics: translated left/top/right/bottom endpoints must all be finite binary32 values. Those finite endpoints are then lifted to exact dyadics for growth and narrow predicates; exact-real translations outside the representable `GraphRect` domain are not candidates. Rectangle-clearance contacts are handled by indexed exact final validation and cluster scaling rather than by shrinking the limiting topology cell. A candidate with invariant fixed-template contact, incompatible incident cones or precedence directions, or exhausted finite binary32 scale returns a structured physical-seed refusal stating that it is outside the certified admissible family. The implementation must retain the actual failed-certificate provenance from attempted candidates rather than infer a reason merely from the presence of a constraint. It does not claim mathematical infeasibility, alter that body's semantic template, or publish partial metadata. A general complete nonlinear solver remains a non-goal.

## 7. Exact coarse-to-fine compaction

`OrganicBodyCompactor` becomes cluster-aware. Candidate moves are rigid translations of one body or deterministic articulation/precedence-closed body blocks. Flexible interiors are already frozen when this phase begins.

The accepted state must simultaneously satisfy:

- node and footprint separation;
- accepted physical edge versus nonincident node clearance;
- residual direct segment versus nonincident node clearance;
- no accepted physical proper crossing or collinear overlap;
- physical cyclic rotation and protected-face orientation;
- semantic precedence with exact `(Y, X, numeric ID)` ties;
- body-template invariants.

Compaction starts from a valid clustered seed and uses deterministic coarse-to-fine steps. Overlapping supplied closed blocks are unioned transitively into disjoint rigid components. Step magnitudes descend through at most the number of binary32 exponent/significand scales needed by the finite input domain; when occupied extent exceeds the largest finite power-of-two step, the first step clamps to `2^127`. At each scale, exactly four proposals per component are scored against the scale-start snapshot and ordered once by:

1. lower bounding area;
2. shorter total accepted physical edge length;
3. shorter total physical edge length;
4. stable body/block ID and direction.

The frozen proposal order is walked once. Each component can be accepted at most once at that scale; its proposal is regenerated and its affected objective/oracle checks are rerun against the current state, but proposals are never requeued or globally rescanned. Only exact-valid, lexicographically improving candidates are accepted, then one full oracle validates the accepted scale result. The prior fixed `iterations × 8` travel ceiling is removed; the number of scales and candidates per body/block remains fixed and graph-derived.

Spatial indexes supply possible body, node-edge, and accepted edge-edge conflicts. Mutable index updates are transactional, and candidate overflow is a local rejection. Exact predicates remain authoritative, including accepted-edge nondegeneracy. Objective reductions and affected invariant iteration use canonical stable identities so input enumeration cannot alter positions or counters. Invalid states retain typed, exact offender certificates.

## 8. Stored order and routing integration

Organic still returns one style-independent position dictionary.

Stored-coordinate correction may translate only a complete rigid body or an embedding/precedence-closed block, and every candidate translation must pass the same physical geometry, rotation, and face oracle before publication. The correction may not independently mutate Y and validate rotation afterward.

After placement:

- Auto and Step use the unified visibility/corridor candidate pipeline;
- Straight uses only the exact direct candidate;
- an omitted unified route remains omitted and causes structured final refusal when required—it is never rendered through the legacy raw style fallback;
- retained residual crossings use one bridge per exact contact as already specified.

The Step candidate and omitted-fallback changes are a subsequent implementation task. They do not belong inside physical placement.

## 9. Determinism and performance

All physical nodes, edges, bodies, template choices, block moves, spatial candidates, and objective ties use explicit stable ordering. Hash enumeration, viewport size, wall-clock limits, and previous positions are forbidden inputs.

Expected bounds per island are:

- the planar whole-input fast path remains one `O(V + E)` left-right test;
- a non-planar island preserves the required stable semantic-priority greedy partition by exact batch replay over each candidate prefix, taking `Θ(Σ(V + Aᵢ))`, conservatively `O(E(V + E))` and `O(EV)` for simple planar accepted prefixes;
- the existing deterministic physical grid seed retains its current polynomial bound and must report its actual input/work counters; replacing it with a genuinely linear seed is a separate architecture task, not an accounting shortcut;
- body-template derivation plus seed regularization: `O(P * (C + Q))`, where `P` is the exact Cartesian product of explicitly allowed orientation choices and `Q` is the output-sensitive indexed work across limiting-cell parameter/scale probes; production recognizers currently emit one orientation per body (`P = 1`). Every probe uses a deterministic overflow-safe spatial index before authoritative exact predicates. Counters expose orientation combinations, `C`, regularized contacts, indexed candidates, exact probes, scale probes, and maximum exponent rather than claiming a linear bound. An immutable lexicographic orientation-choice vector is the stable identity; a fixed-width mixed-radix ordinal is forbidden;
- each exact compaction scale: `O((V + E) log V)` indexed work;
- coordinate scales: a fixed binary32-domain bound, independent of coordinate magnitude at runtime;
- island packing: unchanged `O(C log C)` with existing fixed candidate constants.

No-residual, single-body, and already-valid compact paths retain early exits. Performance counters must expose planarity calls and total vertex/edge input volume, seed input/work, scales, candidate moves, exact probes, and spatial candidates without changing decisions. The warmed 1,242-node end-to-end 150 ms gate is authoritative for project performance. If exact stable-prefix classification misses that gate, a separately designed incremental-planarity subsystem is required; counters or semantics may not be weakened.

## 10. Reference measurement coordinate space

Reference similarity compares geometry, not storage anisotropy. Authored and arranged coordinates must be projected into the same explicit display/reference coordinate space before centroid, RMS, distance, aspect, ring, cascade, and link-length measurements.

In particular, aspect may not be computed directly from anisotropic stored coordinates. The six capture manifests still require identical stored positions where the existing contract requires them; measurement projects those positions through the selected reference metrics before comparison.

## 11. Failure behavior

New structured refusal stages distinguish:

- physical backbone classification;
- physical seed/template fitting;
- clustered exact compaction;
- stored block correction;
- unified routing and rendered validation.

Each refusal includes stable body/node/edge offenders when available. No failure publishes positions, routing metadata, or an undo entry. Authored files and evidence inputs remain read-only.

## 12. Test and acceptance additions

All production behavior is test-first.

### Framework RED/GREEN gates

- The minimized 10-node Standard OrderedShared fixture applies with every constraint, the six-target rigid body intact, exactly 15 accepted and 4 residual physical edges, valid rotations/faces, and zero physical edge-node contacts.
- A near-collinear heterogeneous rectangle fixture returns an exact-valid result with area and accepted-edge length no worse than its separately validated compact witness.
- A generic accepted/residual direct-segment fixture relocates clustered bodies so every physical direct segment clears foreign footprints.
- Fixed ring, fan, cascade, declaration, parallel-edge, and self-loop fixtures retain their local shape and metadata.
- Reversing physical node/edge/body enumeration produces identical positions, partitions, rotations, and diagnostics.
- Generated planar physical graphs remain crossing- and overlap-free; generated non-planar graphs have only marked residual crossings.
- Protected large-graph tests enforce the bounds in §9.

### Modder and real gates

- Simple and Standard Organic planning both apply and remain link-style independent.
- Auto, Step, and Straight share stored positions and have zero node, footprint, edge-node, and edge-overlap conflicts; retained crossings are fully bridged.
- The dominant real island no longer inherits the quotient seed's `2^11` whitespace. Final similarity, not a `begin.svr`-specific extent constant, is the visual compactness authority.
- Similarity metrics use the common projected coordinate space from §10.
- The six exact 2400×1500 captures and 4800×1800 contact sheet are regenerated from a fresh session. Owner visual approval remains mandatory.
- Existing framework, Modder, corpus, byte-identity, undo, deterministic, and Release performance gates remain binding.

## 13. Superseded original statements

The following original-design statements are replaced for multi-body islands:

- “Place each recognized body” before planarity becomes “emit a body template; freeze it only after physical seed fitting.”
- “Contract bodies into a quotient graph and compute planarity” becomes “use the quotient for decomposition, but classify and seed the expanded accepted physical graph.”
- “Compaction iterates only over the quotient graph” becomes “cluster-aware compaction moves bodies/blocks while indexed exact validation covers physical nodes and edges.”
- Post-layout rigid Y correction becomes exact-valid embedding/precedence-closed block correction.

All other original Organic v3 requirements remain in force.
