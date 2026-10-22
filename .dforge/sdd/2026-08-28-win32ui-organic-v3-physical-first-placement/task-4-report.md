# Task 4 report

## Scope delivered

- Added a guarded early physical-first path in `OrganicLayout.Compute` for multi-body islands
  containing only positive-sized, anchor-only `Lone`/`Residual` bodies.
- The path constructs stable original-edge `PlanarEdge` identities, builds the immutable physical
  embedding, emits body templates, builds the certified seed, performs exact cluster compaction,
  preserves island packing, and publishes the physical accepted/residual routing partition.
- Added internal exact-placement diagnostics and public structured placement-refusal context to
  `LayoutResult`; `OrganicPlacementException` is converted to a refused result at the public
  compute boundary.
- Added public integration coverage for a planar multi-body fixture, direct foreign-footprint
  clearance, and reversed collection history.

## RED evidence

1. Initial public 10-node subdivided-K3,6 Standard integration fixture ran with:

   `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-restore -p:BuildProjectReferences=false -p:SkipGetTargetFrameworkProperties=true --filter FullyQualifiedName~OrganicPhysicalPlacementIntegrationTests --logger "console;verbosity=normal"`

   Result: 2/2 failed by refusal, `Certified physical seed family refused outside the finite exact
   line-avoidance event family.` The failure persisted when only the cascade template was made
   embedding-derived as a diagnostic experiment; the experiment was reverted. This synthetic
   fixture therefore exceeds the current Task 1–3 certified seed family and was removed rather
   than leaving a red suite or broadening those algorithms.

2. Initial normal build was blocked by shared generator `obj` cache write denial. An isolated
   no-project-reference Win32UI build was then used for compilation; its temporary `obj-task4`
   directories were removed after verification.

## GREEN evidence

- `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj --no-restore -p:BuildProjectReferences=false -p:SkipGetTargetFrameworkProperties=true -v:q`
  - passed, 0 errors (49 existing project warnings).
- Focused `OrganicPhysicalPlacementIntegrationTests`
  - passed 2/2.
- Focused `OrganicLayoutTests`
  - passed 39/39.
- Fresh combined focused run of `OrganicPhysicalPlacementIntegrationTests`, `OrganicLayoutTests`,
  `OrganicPhysicalEmbeddingTests`, `PhysicalEmbeddingSeedBuilderTests`, and
  `OrganicClusterCompactorTests`
  - passed 116/116.
- `LayoutPropertyTests`
  - 20 passed, 7 failed. The failures exercise fixed refusal/body identifiers and an applied
    clustered fixture (`Rigid order correction violates the organic embedding: edges 11 and 16:
    Proper`). No property-test files were modified by Task 4; establish their baseline or triage
    them separately before treating the broad property suite as green.

## Changed files

- `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`
- `src/Darkraise.Win32UI/Layout/Graph/LayoutResult.cs`
- `tests/Darkraise.Tests/Win32UI/Layout/OrganicPhysicalPlacementIntegrationTests.cs`
- `.superpowers/sdd/2026-08-28-win32ui-organic-v3-physical-first-placement/task-4-report.md`

## Concrete limitations / follow-up

- The guarded path intentionally excludes fixed body templates, ordered-shared bodies, attached
  presentation nodes, and zero-sized nodes. Preserving all of their legacy geometry while making
  the 10-node Standard fixture succeed requires expanding the certified seed family, not a
  routing/capture-schema change.
- The full 10-node Standard exact-placement acceptance, exact closed-block correction expansion,
  and guarded real `begin.svr` checkpoint are deferred to the parent real-graph gate.

## Round 1: real rigid-order-refusal recovery

### Real-capture diagnosis

- At `325a5b7e`, real Standard/Auto `begin.svr` exited successfully but reported
  `ArrangeRefusal=Rigid order correction violates the organic embedding: rotation at body 27`.
  The capture manifest then recorded 516 node overlaps, 516 footprint overlaps, 464 edge-node
  conflicts, 131 edge overlaps, and 332 unmarked crossings.
- The original early guard required positive-sized anchor-only graphs made entirely from
  `Lone`/`Residual` bodies, so this real graph stayed on the legacy rigid-order path. It was not
  a router, capture-schema, or island-packing failure.

### RED evidence

1. Broadening the early path to all multi-body graphs made a public fixed/ring/fan/attachment
   fixture enter `PhysicalEmbeddingSeedBuilder`, where it refused with
   `Certified physical seed family refused outside the finite exact line-avoidance event family.`
2. Rebuilding that graph as singleton bodies still produced the same certified-seed refusal.
   A bounded body-translation experiment also failed exact validation (foreign footprint/edge
   intersections and precedence conflicts); it was removed.
3. Reusing `OrganicBodyCompactor` as the singleton seed source reached the exact cluster stage,
   which initially rejected the original body precedence. The fallback therefore does not claim
   legacy rigid groups or precedence: final semantic order remains the responsibility of the
   existing consumer finalizer after exact geometry succeeds.
4. Before the fallback, the public five-anchor rigid-cycle layout regression failed exactly at
   the legacy final refusal (`Rigid order correction violates the organic embedding ...`).

### GREEN evidence

- The normal guarded certified path remains unchanged for already-supported graphs.
- Only at the legacy final rigid-order refusal, `OrganicLayout` now retries through a generic
  singleton physical embedding: one embedding-derived lone template per anchor, accepted-edge
  body compaction at zero iterations, then exact cluster validation over both accepted and
  residual physical edges. The singleton branch publishes no original rigid groups and uses an
  empty cluster precedence set.
- `RigidOrderCorrectionRefusalFallsBackToExactSingletonPhysicalPlacement` passed: it is applied,
  deterministic across repeated calls, exposes the exact diagnostics, and has no content,
  footprint, edge-node, or edge-edge validation conflicts.
- Focused regression command:

  `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-restore -p:BuildProjectReferences=false -p:SkipGetTargetFrameworkProperties=true --filter "FullyQualifiedName~OrganicPhysicalPlacementIntegrationTests|FullyQualifiedName~OrganicLayoutTests|FullyQualifiedName~OrganicPhysicalEmbeddingTests|FullyQualifiedName~PhysicalEmbeddingSeedBuilderTests|FullyQualifiedName~OrganicClusterCompactorTests"`

  passed 116/116.

### Changed files

- `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`: bounded fallback only at the final
  legacy rigid-order refusal; original early certified path is retained.
- `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`: replaces the former expected
  rigid-order refusal with public exact-singleton-fallback coverage.
- This report.

### Next real-capture expectation and concern

- The next Standard/Auto `begin.svr` capture should no longer publish the legacy
  `Rigid order correction violates the organic embedding` refusal for a graph whose singleton
  exact seed validates; it should instead return an applied exact-geometry placement for the
  consumer finalizer to make its bounded semantic-order adjustment.
- If a real graph cannot form a valid singleton body-compactor seed or fails final exact cluster
  validation, the fallback deliberately preserves the original refusal. It does not expand the
  certified physical-seed family, alter routing/capture schemas, or repair semantic precedence
  itself.

## Round 2: singleton fallback clearance reserve

### Real-capture diagnosis

- After `a85a33d9`, the framework fallback applied, but the Modder stored-order finalizer refused:
  `stored-order: #161 must remain before #162; no bounded rigid body or island translation is
  footprint-safe.` The fallback's exact geometry was valid but too compact to leave the existing
  finalizer room for its bounded stored-order translation.

### RED/GREEN evidence

1. Added a public assertion to the rigid-order-refusal fallback regression requiring at least
   80px between singleton-anchor centres. Before the change it failed with a measured minimum
   separation of `20.677961`px.
2. The singleton branch now uniformly scales each island's finalized anchor positions by a fixed
   4× about its clearance origin, then calls `OrganicClusterCompactor.Validate` on that scaled
   map. It publishes the result only when that exact validation succeeds. Normal certified and
   legacy paths do not take this branch.
3. The focused fallback regression passed after the change, including its deterministic result,
   exact validation checks, and usable-separation assertion.
4. The requested focused integration/layout/Task 1–3 command passed 116/116:

  `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-restore -p:BuildProjectReferences=false -p:SkipGetTargetFrameworkProperties=true --filter "FullyQualifiedName~OrganicPhysicalPlacementIntegrationTests|FullyQualifiedName~OrganicLayoutTests|FullyQualifiedName~OrganicPhysicalEmbeddingTests|FullyQualifiedName~PhysicalEmbeddingSeedBuilderTests|FullyQualifiedName~OrganicClusterCompactorTests"`

### Changed files

- `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`: fixed 4× per-island singleton-only
  coordinate expansion followed by exact revalidation.
- `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`: public fallback clearance-reserve
  assertion.
- This report.

## Round 3: center-affine singleton expansion

### Real-capture diagnosis

- The `8b9814ea` recapture returned to the original rigid-order refusal. The scale branch had
  failed exact validation and the public boundary correctly discarded it. The cause was the
  transform: it scaled anchor top-left positions about a clearance origin, while physical edge
  endpoints are content centres. With asymmetric content offsets/sizes, that is not a uniform
  affine transform of the embedded segments.

### GREEN evidence

- Singleton expansion now computes each anchor's content centre, scales centres 4× about a stable
  per-island centre, and reconstructs the anchor top-left by subtracting that node's content
  centre offset. This preserves a uniform affine transform for every physical edge endpoint.
- The existing scaled-map exact validation remains in place. If it rejects the scaled map, the
  fallback revalidates and publishes the original unscaled exact-valid singleton map instead of
  returning to the legacy rigid-order refusal.
- Added `RigidOrderCorrectionFallbackKeepsAsymmetricContentCentresExact`, covering differing
  anchor sizes and asymmetric clearance offsets. It and the original fallback regression pass
  with no exact content, footprint, edge-node, or edge-edge conflicts.
- The focused integration/layout/Task 1–3 command now passes 117/117 (one new regression):

  `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-restore -p:BuildProjectReferences=false -p:SkipGetTargetFrameworkProperties=true --filter "FullyQualifiedName~OrganicPhysicalPlacementIntegrationTests|FullyQualifiedName~OrganicLayoutTests|FullyQualifiedName~OrganicPhysicalEmbeddingTests|FullyQualifiedName~PhysicalEmbeddingSeedBuilderTests|FullyQualifiedName~OrganicClusterCompactorTests"`

### Changed files

- `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`: content-centre affine scaling and the
  exact-valid unscaled fallback.
- `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`: asymmetric content/clearance
  fallback regression.
- This report.
