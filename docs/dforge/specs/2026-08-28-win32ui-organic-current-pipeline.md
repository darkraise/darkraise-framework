# Win32UI Organic — the pipeline as it ships

**Date:** 2026-08-28
**Status:** Current state, written from the code after the physical-first retirement. Not a design;
the designs are listed at the end and several of them no longer describe this.
**Scope:** `OrganicLayout` and its collaborators in `Darkraise.Win32UI.Layout.Graph`.

Until now no document described the pipeline that actually runs. Six designs accumulated over four
days, each superseding parts of the last, and the closest thing to an accurate account was the
`OrganicLayout` class summary. This file is that account.

## 1. The stages

All line references are `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs` unless stated.

1. **Canonicalize** (`:829`). Nodes, edges and constraints are re-sorted into a semantic order — BFS
   depth, then ordinal id, with an explicit `PlacementRank` overriding — so a consumer's insertion
   history never reaches the geometry.
2. **Decompose** (`:58` → `OrganicDecomposer.Decompose`). Produces bodies, the quotient edges between
   them, and islands, which are the link-connected components of the quotient. A body is one of
   `Declaration`, `Cascade`, `Ring`, `FanEast`, `FanFull`, `OrderedShared`, `Residual` or `Lone`.
   `OrderedShared` exists because a card reachable from two or more sources belongs to no tree body,
   and leaving such cards as separate singletons tore apart order-connected groups.
3. **Internal geometry, per flow group** (`:200`–`:250`). Longest-path depths, then
   `OrganicCascade.Place` for the tree columns, `OrganicSimulation.LayRing` for condensed rings,
   `PlaceSpokes` for hub fans, `Separate` for overlap, and `OrganicGather.Run` to close slack. Gather
   runs *inside* a body only — never between bodies.
4. **Straight-edge occlusion** (`:285`), for straight and curved styles only, per body, before any
   rigid rectangle is measured.
5. **Pre-repair of incompatible card constraints** (`:314` onward), while card geometry is still
   mutable, so the resulting offsets become part of the frozen body.
6. **Freeze the bodies.** Each body becomes a rectangle centred on its bounds with per-card relative
   offsets. From here a body can only translate.
7. **Embed, seed, compact — per multi-body island** (`:529`–`:549`). `PlanarEmbedding.Compute` takes a
   maximal planar prefix and marks the rest residual; `PlanarGridSeed.Place` produces an integer grid
   drawing; `OrganicBodyCompactor.Compact` pulls the bodies together, accepting a proposal only when
   the exact validator passes.
8. **Pack the islands** (`:636`, `OrganicIslandPacker.Pack`) at a fixed `TargetAspect` of 1.25. The
   viewport does not enter this: it affects fit zoom only.
9. **Order constraints as rigid translations**, then a final validation loop that doubles all body
   positions and retries. If it never validates, the layout **refuses** — there is no fallback.
10. **Normalize, measure, publish** (`:799`–`:804`): metrics, `RigidGroups`, and `EdgeRouting` from
    `CreateEdgeRoutingMetadata`.

Hierarchical, Tree and `ComponentLayout` are a separate and much simpler family, and they are the only
users of `LayoutOrderRepair`. Organic refuses instead of repairing. Organic also does **not** run inside
`ComponentLayout`: the modder passes `wrapComponents: false` for it, and Organic packs its own islands.

## 2. What is known to be wrong or unfinished

- **The 150 ms Release budget has never been enforced.** It is specified in five documents and no test
  measures it. There is no performance baseline for this subsystem.
- **The six-way `begin.svr` gate has never passed.** The only variant that routed cleanly failed the
  visual check at 0.05 fit zoom, with cards as near-invisible dots.
- **Three expansion amplifiers with nothing pulling back.** The final validation loop doubles body
  positions up to 2^24, and `OrganicBodyCompactor.PrepareValidSeed` doubles the seed the same way. A
  single failure late in either loop leaves the drawing far sparser than it needs to be. This is the
  likeliest mechanism behind the sparse drawings and the 0.05 fit zoom.
- **Step edges take a raw single-candidate branch, which is not a defect** (re-examined 2026-10-17).
  The branch adds its plain polyline unchecked, but `PackPolylineRoutes` then replaces every
  non-straight route with a visibility-checked corridor route or refuses the edge, so no unvalidated
  route is published; `NodeGraphUnifiedEdgeRouterTests` pins both outcomes. By owner ruling there is
  no `RouteOmitted` refusal: a refused edge renders its plain authored-style path, is counted in
  `EdgeRoutingMetrics.Occluded` and is reported by `ValidateGeometry` as an `EdgeNode` issue.
- **`ScriptReferenceSimilarity` measures in a coordinate space** that the physical-first amendment
  proved wrong for aspect. The fix was specified and never implemented.

## 3. The document set

- `2026-08-25-...-spec4a-layout-design.md` — still true for Hierarchical, Tree, `ComponentLayout` and
  order repair. Its `LayoutResult` shape and its Tree "Compact" description have drifted.
- `2026-08-26-...-spec4b-routing-organic-design.md` — still true for the corridor router. Its §5 on
  Organic is dead, and its decision that routes are never stored was later reversed.
- `2026-08-26-...-organic-cascade-fold-design.md` — superseded, nothing remains.
- `2026-08-26-...-organic-v2-islands-bodies-design.md` — superseded; see its header for what survived.
- `2026-08-27-...-organic-v3-reference-planar-design.md` — the authority for the geometry that ships.
- `2026-08-28-...-organic-v3-physical-first-placement-design.md` — retired the day it was finished.

The consequential outcomes of the last two efforts live in git-ignored ledgers under `.superpowers/sdd/`.
Their terminal facts are summarised in the two v3 headers so they survive outside those files.
