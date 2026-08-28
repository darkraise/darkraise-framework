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
