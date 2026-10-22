# Win32UI Organic v3 Physical-First Placement Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace quotient-first multi-body Organic placement with a deterministic physical-first pipeline that keeps the selected physical planar backbone immutable, produces compact exact-valid layouts, gives Auto/Step/Straight one shared position map, and compares `begin.svr` in the same projected coordinate space as the RScript reference.

**Architecture:** The body quotient remains the decomposition and articulation model, while physical nodes and stable physical edge identities become the embedding truth. A focused physical-backbone component selects the accepted/residual partition, a seed builder fits fixed or embedding-derived body templates to the physical grid seed, and a cluster-aware coarse-to-fine compactor moves rigid bodies or closed blocks under one exact geometry/rotation/face/precedence oracle. Routing and reference projection are separate follow-on tasks over the shared position map.

**Tech Stack:** C# 14, .NET 10, Darkraise.Win32UI retained controls, xUnit, deterministic planar graph algorithms, indexed exact geometry, PowerShell capture harnesses. No external layout or routing package.

**Spec:** `docs/superpowers/specs/2026-08-28-win32ui-organic-v3-physical-first-placement-design.md`, amending `docs/superpowers/specs/2026-08-27-win32ui-organic-v3-reference-planar-design.md`

## Global Constraints

- Work in the existing paired `feat/organic-v2` branches because Darkraise Modder references the sibling framework checkout directly.
- Preserve the three known framework line-ending-only worktree statuses and every Modder untracked PNG. Never clean, rewrite, or stage them accidentally.
- Use RED/GREEN/refactor for every production change. Record the failing focused command and failure reason before editing production.
- `begin.svr` and `rscript_reference.png` are immutable evidence. Recheck their SHA-256 hashes before and after real captures.
- Never add graph-, body-, node-, mode-, link-style-, or `begin.svr`-specific branches.
- The accepted/residual physical edge partition is immutable after physical-backbone classification. A later geometric failure refuses with stable offenders; it never silently demotes an accepted edge.
- Layout positions are independent of Auto/Step/Straight. Straight remains direct-only.
- Exact predicates are authoritative for node-node, footprint-footprint, edge-node, collinear edge overlap, proper crossing, cyclic rotation, protected-face orientation, semantic precedence, and template invariants.
- Planar physical backbones have zero proper crossings and collinear overlaps. Residual crossings are allowed only when every exact contact is bridged.
- Preserve declarations, recognized rings, full/east fans, cascades, parallel-edge lanes, self-loops, stored semantic order, byte-identical compilation, rollback, and one-command undo.
- Determinism must survive reversed node/edge/body enumeration and may not depend on viewport, hash enumeration, wall clock, thread scheduling, previous positions, or link style.
- Release layout plus routing plus exact validation remains at most 150 ms on the documented 1,242-node fixture, warmed best of three in a non-parallel test.
- Use the existing focused framework command shape: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-restore -m:1 -nr:false --filter "FullyQualifiedName~<ClassName>"`.
- Build Modder with `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug -m:1 -nr:false` and launch environment-gated executable runs with hidden `Start-Process -Wait`.
- Every implementation task ends with a dedicated implementation subagent, then a spec-compliance reviewer, then a code-quality reviewer. Fix findings through the same RED/GREEN boundary before committing.

## File and responsibility map

Framework additions:

- `src/Darkraise.Win32UI/Layout/Graph/OrganicPhysicalEmbedding.cs` — stable physical edge classification, immutable accepted/residual identities, cyclic rotation, protected faces, and physical point seed.
- `src/Darkraise.Win32UI/Layout/Graph/OrganicPlacementException.cs` — shared structured stage/offender refusal contract for backbone, seed, compaction, stored correction, routing, and rendered validation.
- `src/Darkraise.Win32UI/Layout/Graph/OrganicBodyTemplate.cs` — fixed-reference versus embedding-derived body-template contracts and explicit allowed orientations.
- `src/Darkraise.Win32UI/Layout/Graph/PhysicalEmbeddingSeedBuilder.cs` — fit templates to the accepted physical seed and produce one exact-valid clustered seed or a structured refusal.
- `src/Darkraise.Win32UI/Layout/Graph/OrganicClusterCompactor.cs` — indexed exact oracle plus deterministic coarse-to-fine rigid body/block moves.
- Corresponding focused tests under `tests/Darkraise.Tests/Win32UI/Layout/`.

Framework modifications:

- `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs` — select the physical-first path for multi-body islands, publish immutable metadata, and replace independent stored-Y correction with exact closed-block correction.
- `src/Darkraise.Win32UI/Layout/Graph/OrganicDecomposer.cs` — emit template policy/membership data without freezing flexible world coordinates.
- `src/Darkraise.Win32UI/Layout/Graph/OrganicBodyCompactor.cs` — retain only the tested legacy/single-body compatibility surface; remove multi-body global-doubling ownership after integration.
- `src/Darkraise.Win32UI/Controls/NodeGraph/UnifiedEdgeRouter.cs`, `NodeGraph.CorridorRouting.cs`, and `NodeGraph.EdgeRendering.cs` — Step candidate validation and omitted-route refusal.

Modder modifications:

- `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptReferenceSimilarity.cs` — compare authored and arranged geometry after the same explicit display/reference projection.
- `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptArrangeTest.cs` — common-coordinate similarity assertions and real six-way gate.
- `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptReferenceContactSheet.cs` — projected metric captions only; capture pixels remain unchanged.

## Spec coverage

| Approved amendment requirement | Implemented and gated by |
|---|---|
| Immutable accepted physical backbone, rotations, protected faces (§5) | Tasks 1, 4 |
| Fixed and embedding-derived body templates (§4) | Task 2 |
| Physical seed/template fitting with structured refusal (§6, §11) | Task 2 |
| Exact coarse-to-fine cluster compaction (§7) | Task 3 |
| Physical-first Organic integration and closed-block order correction (§3, §8) | Task 4 |
| Step unified candidates, strict Straight, omitted-route refusal (§8) | Task 5 |
| Stable ordering and indexed performance (§9) | Tasks 1–5, 8 |
| Shared projected reference space (§10) | Task 6 |
| Six real captures, contact sheet, immutable evidence, owner comparison (§12) | Task 7 |
| Full regression, performance, corpus, semantic, undo, and release gates | Task 8 |

---

### Task 1: Immutable physical backbone and deterministic physical point seed

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicPhysicalEmbedding.cs`
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicPlacementException.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicPhysicalEmbeddingTests.cs`
- Modify only if a reusable primitive is missing: `src/Darkraise.Win32UI/Layout/Graph/PlanarEmbedding.cs`
- Modify only if a reusable primitive is missing: `src/Darkraise.Win32UI/Layout/Graph/PlanarGridSeed.cs`

**Contract:**

```csharp
internal enum OrganicPlacementStage
{
    PhysicalBackbone,
    PhysicalSeed,
    ClusteredCompaction,
    StoredBlockCorrection,
    UnifiedRouting,
    RenderedValidation,
}

internal sealed class OrganicPlacementException : InvalidOperationException
{
    internal OrganicPlacementException(
        OrganicPlacementStage stage,
        IEnumerable<string>? bodyIds,
        IEnumerable<string>? nodeIds,
        IEnumerable<string>? edgeIds,
        string message) : base(message)
    {
        Stage = stage;
        BodyIds = (bodyIds ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        NodeIds = (nodeIds ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        EdgeIds = (edgeIds ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    internal OrganicPlacementStage Stage { get; }
    internal IReadOnlyList<string> BodyIds { get; }
    internal IReadOnlyList<string> NodeIds { get; }
    internal IReadOnlyList<string> EdgeIds { get; }
}

internal sealed record OrganicPhysicalEmbeddingCounters(
    int PlanarityCalls,
    long PlanarityVertexInputs,
    long PlanarityEdgeInputs,
    int SeedVertices,
    int SeedEdges);

internal sealed record OrganicRejectedEdgeCertificate(
    int EdgeId,
    int AcceptedPrefixCount);

internal sealed record OrganicPhysicalEmbeddingResult(
    IReadOnlyList<PlanarEdge> AcceptedEdges,
    IReadOnlyList<PlanarEdge> ResidualEdges,
    IReadOnlyDictionary<int, IReadOnlyList<int>> Rotation,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces,
    IReadOnlyDictionary<int, GraphPoint> SeedPositions,
    IReadOnlyDictionary<int, int> BodyOfNode,
    IReadOnlyList<int> InternalAcceptedEdgeIds,
    IReadOnlyList<int> InternalResidualEdgeIds,
    IReadOnlyDictionary<int, IReadOnlyList<int>> ParallelEdgeIds,
    IReadOnlyList<int> SelfLoopEdgeIds,
    OrganicPhysicalEmbeddingCounters Counters,
    IReadOnlyList<OrganicRejectedEdgeCertificate> RejectionCertificates);

internal static class OrganicPhysicalEmbedding
{
    internal static OrganicPhysicalEmbeddingResult Build(
        int nodeCount,
        IReadOnlyList<PlanarEdge> physicalEdges,
        IReadOnlyList<int> stableNodeRank,
        IReadOnlyDictionary<int, int> bodyOfNode);
}
```

- [ ] **Step 1: Write RED tests for immutable physical identities**

Add a 10-node, 19-edge K3,6-derived fixture using edge IDs `0..18`. Assert:

```csharp
var bodyOfNode = Enumerable.Range(0, 10).ToDictionary(node => node, node => node);
var result = OrganicPhysicalEmbedding.Build(10, edges, rank, bodyOfNode);

Assert.Equal(15, result.AcceptedEdges.Count);
Assert.Equal(4, result.ResidualEdges.Count);
Assert.Equal(edges.Select(edge => edge.Id).Order(),
    result.AcceptedEdges.Concat(result.ResidualEdges).Select(edge => edge.Id).Order());
Assert.Empty(result.AcceptedEdges.Select(edge => edge.Id)
    .Intersect(result.ResidualEdges.Select(edge => edge.Id)));
Assert.Equal(result.AcceptedEdges.Select(edge => edge.Id).Order(),
    result.AcceptedEdges.Select(edge => edge.Id));
Assert.All(result.AcceptedEdges, edge =>
    Assert.Contains(edge.Id, result.Rotation[edge.A].Concat(result.Rotation[edge.B])));
Assert.NotEmpty(result.ProtectedFaces);
```

Construct a reversed node/edge enumeration with the same stable IDs and rank; assert accepted IDs, residual IDs, rotation cycles after canonical rotation, protected faces after canonical rotation, and positions are identical.

In the same RED batch, add parallel/self-loop preservation, generated triangulated/series-parallel graphs, deterministic non-planar families, exact prefix-replay certificates, and deterministic operation-counter assertions. For every accepted non-loop edge, assert its ID occurs exactly once in both endpoint rotations. For each rejection certificate, replay `AcceptedEdges.Take(AcceptedPrefixCount) + rejected edge` through the exact planarity oracle and assert non-planar; because non-planarity is monotone under edge addition, also assert final accepted set plus the rejected edge is non-planar.

- [ ] **Step 2: Run `OrganicPhysicalEmbeddingTests` and verify RED**

Expected: compile failure because `OrganicPhysicalEmbedding` and its result do not exist.

- [ ] **Step 3: Implement exact stable-prefix classification and seed publication**

Normalize incoming simple representatives and order decisions by `(ReferencePriority, FlowRank, Id, min(A,B), max(A,B))`. Reuse the existing exact `PlanarEmbedding.Compute` stable-prefix batch oracle: the planar fast path performs one whole-input test; the non-planar path tests each accepted prefix plus the next candidate and performs one final accepted-set embedding for publication. Do not claim transactional or linear work. It must reproduce the fixture's 15/4 partition and emit an inclusion-maximal accepted set in stable decision order. For every rejected edge publish `AcceptedPrefixCount`, a compact exact replay certificate over the shared accepted-ID array; do not materialize a copied prefix or claim a minimal Kuratowski witness. Canonicalize every cyclic rotation at its smallest edge ID without reversing it, then call `PlanarGridSeed.Place` over accepted physical edges. Copy all collections into arrays/read-only dictionaries before returning.

Reject non-finite or missing seed positions and rotation entries with `OrganicPlacementException(PhysicalBackbone, ...)`. Numeric layout IDs are converted with invariant culture; NodeGraph tasks pass their native string IDs. Never catch geometric failure to move an accepted edge into `ResidualEdges`.

- [ ] **Step 4: Confirm metadata, generated, and honest-work tests are GREEN**

Confirm that parallel/self-loop metadata survives classification and is excluded from the simple planar embedding exactly as current contracts require. Confirm deterministic triangulated and series-parallel graphs have proper-crossing-free accepted point seeds.

Count exact planarity calls and the total vertex/edge input volume passed to those calls, plus seed vertex/edge inputs. On deterministic planar and non-planar families, assert counters equal the replayed call/input totals and are identical under reversed enumeration. Record the honest bound `Θ(Σ(V + Aᵢ))`, conservatively `O(E(V + E))`; do not assert linear doubling. Assert each rejected edge has a stable prefix certificate and adding any one rejected simple edge back to the accepted set fails the exact planar embedding check. Project performance remains gated by Task 8's warmed end-to-end 150 ms test.

- [ ] **Step 5: Run focused tests GREEN, then the existing embedding/seed suites**

Run `OrganicPhysicalEmbeddingTests`, `PlanarEmbeddingTests`, and `PlanarGridSeedTests` independently.

- [ ] **Step 6: Commit Task 1**

Commit message: `feat(win32ui): seed organic placement from physical backbone`

---

### Task 2: Body templates and clustered physical seed fitting

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicBodyTemplate.cs`
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicBodyTemplateFactory.cs`
- Create: `src/Darkraise.Win32UI/Layout/Graph/PhysicalEmbeddingSeedBuilder.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicBodyTemplateTests.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/PhysicalEmbeddingSeedBuilderTests.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicDecomposer.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`

**Contracts:**

```csharp
internal enum OrganicBodyTemplatePolicy
{
    FixedReference,
    EmbeddingDerived,
}

internal readonly record struct OrganicTemplateOrientation(int QuarterTurns, bool Reflected);

internal enum OrganicTemplateSide
{
    Any,
    Top,
    Right,
    Bottom,
    Left,
}

internal sealed record OrganicIncidentPreference(
    int EdgeId,
    int MemberNode,
    IReadOnlyList<OrganicTemplateSide> PreferredSides);

internal sealed record OrganicBodyTemplate(
    int BodyId,
    OrganicBodyKind Kind,
    OrganicBodyTemplatePolicy Policy,
    IReadOnlyList<int> NodeIndices,
    IReadOnlyDictionary<int, GraphPoint> LocalPositions,
    IReadOnlyList<OrganicTemplateOrientation> AllowedOrientations,
    IReadOnlyList<OrganicIncidentPreference> IncidentPreferences,
    IReadOnlyList<int> InternalAcceptedEdgeIds,
    IReadOnlyList<int> InternalResidualEdgeIds,
    IReadOnlyList<OrganicPhysicalPrecedence> InternalPrecedence);

internal static class OrganicBodyTemplateFactory
{
    internal static IReadOnlyList<OrganicBodyTemplate> Build(
        LayoutGraph graph,
        OrganicDecomposition decomposition,
        IReadOnlyDictionary<int, GraphPoint> dedicatedLocalPositions,
        OrganicPhysicalEmbeddingResult embedding);
}

internal readonly record struct OrganicPhysicalPrecedence(int BeforeNode, int AfterNode);

internal sealed record PhysicalEmbeddingSeedInput(
    IReadOnlyList<GraphRect> NodeContent,
    IReadOnlyList<GraphRect> NodeClearance,
    IReadOnlyList<OrganicBodyTemplate> Bodies,
    OrganicPhysicalEmbeddingResult Embedding,
    IReadOnlyList<OrganicPhysicalPrecedence> Precedence,
    float NodeGap);

internal sealed record PhysicalEmbeddingSeedResult(
    IReadOnlyDictionary<int, GraphPoint> NodePositions,
    IReadOnlyDictionary<int, GraphPoint> BodyTranslations,
    IReadOnlyList<OrganicBodyTemplate> FrozenBodies,
    OrganicPhysicalEmbeddingResult Embedding,
    PhysicalEmbeddingSeedCounters Counters);

internal sealed record PhysicalEmbeddingSeedCounters(
    int EventConstraints,
    int RegularizedContacts,
    int ScaleProbes,
    int MaximumScaleExponent);

```

- [ ] **Step 1: Write RED tests for template classification**

Assert real recognized rings, `FanFull`, and cascades emit `FixedReference` with the member-relative coordinates produced by their actual recognizer/dedicated layout path, exactly `[new OrganicTemplateOrientation(0, false)]` unless the recognizer already supplies another permitted orientation, and stable incident member/side preferences for every physical external edge. Assert the production east-fan hint emits its intentional cascade body and byte-identical cascade locals; declaration ribbons remain island-packer structure and are not falsely presented as decomposer bodies. Keep `Declaration` and `FanEast` as explicit factory compatibility-policy cases only. Assert `OrderedShared`, residual shared multi-member bodies, and `Lone` use embedding-derived or trivial policies without implicit reflection/reorder.

```csharp
Assert.Equal(OrganicBodyTemplatePolicy.FixedReference, ring.Policy);
Assert.Equal(beforeRing, ring.LocalPositions);
Assert.Equal([new OrganicTemplateOrientation(0, false)], ring.AllowedOrientations);
Assert.Equal(externalEdgeIds, ring.IncidentPreferences.Select(preference => preference.EdgeId));
Assert.Equal(OrganicBodyTemplatePolicy.EmbeddingDerived, shared.Policy);
```

- [ ] **Step 2: Run template tests and verify RED**

Expected: compile failure because the template types and decomposer projection do not exist.

- [ ] **Step 3: Implement template emission without changing current layout output**

Move body-local shape ownership behind `OrganicBodyTemplateFactory`. `OrganicDecomposer` continues to own body kind/membership only. In `OrganicLayout`, after the existing cascade/ring/fan code has populated its `relative` local map, convert that map to `IReadOnlyDictionary<int, GraphPoint>` and call the factory. Fixed-reference bodies copy the corresponding existing relative coordinates after subtracting the body's minimum/anchor origin; embedding-derived bodies publish empty provisional local coordinates for the seed builder to derive. The multi-body path receives templates and does not publish fixed world coordinates yet. Validate `QuarterTurns` in `0..3`; reject `Reflected=true` unless the body recognizer explicitly includes it. Derive incident member/side preferences from stable physical edge IDs, body membership, and the existing dedicated body's local boundary.

- [ ] **Step 4: Write the minimized Standard fixture RED**

Build the documented 10-node, 19-edge, seven-constraint fixture. Use Task 1's physical embedding and assert the seed builder:

- preserves exactly 15 accepted and 4 residual IDs;
- keeps all six target members in one body;
- preserves repository member order `(Y, X, numeric ID)`;
- preserves cyclic physical incidence and protected-face signs;
- separates every clearance rectangle;
- clears every accepted and residual direct segment from every foreign clearance rectangle.

Also test a fixed real ring, full fan, and cascade adjacent to external incidences; member-relative deltas must remain byte-for-byte equal to the actual dedicated-layout result. Verify east-fan-to-cascade behavior separately and retain declaration/east-fan factory compatibility coverage without claiming nonexistent recognizer output. Add reversal plus invariant fixed-template contact, incompatible fixed incident cone, precedence tie/incompatible direction, finite-scale exhaustion, and impossible-template refusal cases here before production implementation; require stable certified-family reasons/offenders and no partial result. Pin the generic certified-family witness: starting from the Task 1 seed, moving embedding-derived member `6` by `(-5/16,-4/16)` is exact-valid with all 19 direct segments clear, unchanged 15/4 identities, preserved rotations/seven face signs, and strict member Y order; the implementation need not return that exact coordinate but must return an objective-no-worse certified result.

- [ ] **Step 5: Run seed-builder tests and verify RED**

Expected: compile failure because `PhysicalEmbeddingSeedBuilder` does not exist.

- [ ] **Step 6: Implement deterministic template fitting**

For each body ordered by stable body ID:

1. collect fixed-reference members in their recognizer/template order; collect embedding-derived members once in immutable Task 1 seed `(Y, X, numeric ID)` order and preserve that order through fitting, strict consecutive-order invariants, and freezing;
2. for fixed templates, enumerate only the exact Cartesian product of `AllowedOrientations`, align each template centroid to the member seed centroid, and order search stably by per-body squared seed error then orientation-list index; this is search order, not a primary final score. Retain an immutable lexicographic orientation-choice vector for final deterministic ties and never encode the product in a fixed-width mixed-radix ordinal;
3. create movable units: one anchor translation per fixed body, and one anchor plus per-member local units for embedding-derived bodies;
4. choose stable rational direction vectors through finite exact line-avoidance so no relevant contact determinant is identically zero; fixed members share their body's direction and retain byte-identical local deltas;
5. form the dyadic one-parameter family and use exact rational/Sturm tests to find the first reciprocal power `2^-e` whose closed interval `(0, 2^-e]` is root-free for accepted-edge nondegeneracy, every accepted edge/foreign accepted vertex determinant, incident-ray pairs, protected faces, active precedence boundaries, and incident-cone boundaries. Probe that certified value and smaller reciprocal powers; later algebraic event cells and arbitrary dyadic numerators are outside this certified family;
6. certify fixed incident rays have strict local clearance cones and that limiting rotation, protected-face, and precedence signs match the requested embedding;
7. if positive-area rectangles still contact, probe cluster-aware power-of-two scales through the finite binary32 exponent domain, scaling body anchors and embedding-derived locals but never fixed-template local deltas;
8. rank every distinct exact-valid candidate by `(bounding area, total physical edge length, perturbation magnitude, orientation-choice vector, stable parameter/scale index)` and return the lexicographic minimum with physical rotation, faces, precedence, content/clearance separation, and every accepted/residual direct edge clear. Early exit is permitted only for a bit-identical candidate map, entry into the proven `t = 0` rounding cell, proven future non-finite scaling, or a rigorous objective lower bound. Cyclic rotation uses an exact half-plane/cross-product ray comparator over exact binary32 differences; `Atan2` is forbidden in both production and the independent test oracle.

Every parameter and scale probe must use a deterministic overflow-safe spatial broad phase for node pairs, physical-segment/foreign-node candidates, and accepted-segment pairs, then authoritative exact predicates over sorted/deduplicated candidate IDs. First compute translated rectangle endpoints with repository binary32 `GraphRect` operations and reject a candidate if any endpoint is non-finite; lift those finite endpoint floats to exact dyadics, then grow endpoints exactly and use conservatively outward-rounded doubles only for the broad phase. Float width-plus-growth, `NaN` comparisons, and unrepresentable exact-real rectangle translations are forbidden. Expose orientation-combination, event/contact, indexed-candidate, exact-probe, scale, and maximum-exponent counters. The honest seed-fitting bound is `O(P * (C + Q))`, where `P` is the explicit orientation-choice product and `Q` is output-sensitive indexed probe work; current production recognizers have `P = 1`. Return `OrganicPlacementException(PhysicalSeed, ...)` with sorted stable offenders and an explicit certified-family reason for invariant fixed-template contact, incompatible incident cone/precedence direction, or exhausted binary32 scale. Track the actual failed certificate and its actual attempted-candidate offenders; constraint presence alone is not evidence of failure. This is refusal outside the certified family, not a claim that no arbitrary joint realization exists. The input embedding object is returned unchanged by identity.

- [ ] **Step 7: Confirm reversal and refusal tests are GREEN**

Re-run the Step 4 reversal/refusal fixtures. Assert identical node positions, body translations, frozen local positions, accepted/residual IDs, counters, certified-family reasons, and exception offender ordering. Confirm every impossible case returns no partial result.

- [ ] **Step 8: Run focused and decomposer regressions GREEN**

Run `OrganicBodyTemplateTests`, `PhysicalEmbeddingSeedBuilderTests`, `OrganicDecomposerTests`, and `OrganicLayoutTests`.

- [ ] **Step 9: Commit Task 2**

Commit message: `feat(win32ui): fit organic body templates to physical seed`

---

### Task 3: Exact cluster-aware coarse-to-fine compaction

**Files:**
- Create: `src/Darkraise.Win32UI/Layout/Graph/OrganicClusterCompactor.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicClusterCompactorTests.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicBodyCompactor.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicBodyCompactorTests.cs`

**Contracts:**

```csharp
internal sealed record OrganicClusterPlacementInput(
    IReadOnlyList<GraphRect> NodeContent,
    IReadOnlyList<GraphRect> NodeClearance,
    IReadOnlyDictionary<int, int> BodyOfNode,
    IReadOnlyDictionary<int, GraphPoint> SeedPositions,
    IReadOnlyList<PlanarEdge> AcceptedEdges,
    IReadOnlyList<PlanarEdge> ResidualEdges,
    IReadOnlyDictionary<int, IReadOnlyList<int>> Rotation,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces,
    IReadOnlyList<OrganicPhysicalPrecedence> Precedence,
    IReadOnlyList<IReadOnlyList<int>> ClosedBodyBlocks,
    float NodeGap);

internal sealed record OrganicClusterCompactionCounters(
    int Scales,
    int CandidateMoves,
    int ExactProbes,
    int SpatialCandidates);

internal sealed record OrganicClusterValidationDiagnostics(
    bool IsValid,
    string Failure,
    IReadOnlyList<(int LeftNode, int RightNode)> ContentNodePairs,
    IReadOnlyList<(int LeftNode, int RightNode)> FootprintPairs,
    IReadOnlyList<(int EdgeId, int NodeId)> EdgeNodePairs,
    IReadOnlyList<(int LeftEdge, int RightEdge)> EdgePairs);

internal sealed record OrganicClusterPlacementResult(
    IReadOnlyDictionary<int, GraphPoint> NodePositions,
    OrganicClusterCompactionCounters Counters);

internal static class OrganicClusterCompactor
{
    internal static OrganicClusterPlacementResult Compact(OrganicClusterPlacementInput input);
    internal static OrganicClusterValidationDiagnostics Validate(
        OrganicClusterPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions);
}
```

- [ ] **Step 1: Preserve and run the near-collinear RED**

Port the already-proven generic fixture to `OrganicClusterCompactorTests`. Validate its separately constructed compact witness first, then assert:

```csharp
Assert.True(OrganicClusterCompactor.Validate(input, compactWitness).IsValid);

var actual = OrganicClusterCompactor.Compact(input);

Assert.True(OrganicClusterCompactor.Validate(input, actual.NodePositions).IsValid);
Assert.True(BoundingArea(actual.NodePositions, input.NodeClearance)
    <= BoundingArea(compactWitness, input.NodeClearance));
Assert.True(TotalLength(actual.NodePositions, input.AcceptedEdges)
    <= TotalLength(compactWitness, input.AcceptedEdges));
```

Confirm the current quotient compactor behavior would fail the witness bound because it retains global `2^11`-style dilation.

- [ ] **Step 2: Add direct-clearance, precedence, and invariant REDs**

Create fixtures in which compacting one body would otherwise:

- place an accepted edge through a foreign node;
- place a residual direct segment through a foreign node;
- invert a semantic precedence tie;
- reverse a cyclic rotation or protected face;
- split a fixed template or a precedence/articulation-closed block.

Assert all are rejected and the final result remains exact-valid.

Add reversed input enumeration and deterministic 256/512/1,024-node clustered fixtures now. Assert bit-identical positions/counters, bounded binary32 scales, and indexed spatial-candidate/exact-probe growth. These cases must be RED before the implementation in Steps 4–5.

- [ ] **Step 3: Run `OrganicClusterCompactorTests` and verify RED**

Expected: compile failure because the cluster compactor does not exist.

- [ ] **Step 4: Implement the exact validation oracle first**

Build deterministic content-node, clearance-footprint, and accepted-edge spatial indexes. `Validate` must separately report exact content node-node, clearance footprint-footprint, edge-node for accepted and residual direct segments, accepted edge-edge, rotation, face, precedence, and body-rigidity issues. Shared endpoints are allowed; nonincident boundary contact is not. Sort every offender tuple before returning diagnostics. Invalid input/result states throw `OrganicPlacementException(ClusteredCompaction, ...)` with sorted offenders.

- [ ] **Step 5: Implement deterministic coarse-to-fine moves**

Start only from a valid clustered seed. Derive the first positive power-of-two step no smaller than `max(occupied extent, 1/16)` when representable; if occupied extent exceeds the largest finite power-of-two, clamp the first step to `2^127`. Use `1/16` as the exact layout quantum even when all configured gaps and extents are zero. Halve for at most the fixed binary32 exponent/significand-domain bound and stop after testing the `1/16` scale; never derive termination from a positive user gap. Before the first scale, union overlapping supplied closed blocks transitively into disjoint rigid components. At each scale:

- enumerate the disjoint components by stable minimum body ID;
- materialize exactly four proposal descriptors per component against the scale-start snapshot for translations `(-step,0)`, `(0,-step)`, `(step,0)`, `(0,step)`;
- sort that frozen proposal list once by `(bounding area, accepted length, total physical length, component minimum body ID, direction index)`;
- walk it once without requeue/global rescan, allow at most one accepted move per component, and regenerate/revalidate each proposal against the current positions before acceptance;
- update the affected spatial-index entries;
- reject candidates failing the exact oracle;
- reject a move if either bounding area or accepted-edge length increases, so both witness-authority metrics are monotone;
- accept only a strict improvement in area or accepted length, using total length and stable IDs only as ties.

Do not cap travel by `iterations * 8`. Do not globally scale all seed coordinates. Use `MathF.ScaleB` or exact powers of two and reject non-finite candidates locally without aborting other directions. Validate accepted-edge nondegeneracy and the complete moved-node/boundary-edge relation. Use canonical stable-ID objective reductions and invariant traversal. Mutable spatial-index batches validate all unique/existing IDs before any mutation and commit transactionally. Validate only spatially affected objects for each candidate, then run one full oracle on the accepted scale result; counted work per scale must be `O((V + E) log V + K)` for reported spatial candidates, not a full-graph validation per move. Invalid input/result states retain typed exact offender bodies/nodes/edges rather than falling back to the whole graph.

- [ ] **Step 6: Confirm determinism and complexity tests are GREEN**

Re-run the Step 2 reversed and 256/512/1,024-node fixtures; assert bit-identical positions/counters, scales within the binary32-domain constant, and spatial candidates/exact probes within the protected indexed ratio. Do not assert wall-clock in Debug.

- [ ] **Step 7: Run cluster, legacy compactor, property, and performance suites GREEN**

Run `OrganicClusterCompactorTests`, `OrganicBodyCompactorTests`, `LayoutPropertyTests`, and the existing Organic protected performance filter. Retain the old compactor only for paths still proven to call it; remove dead global-doubling code after Task 4 integration, not before.

- [ ] **Step 8: Commit Task 3**

Commit message: `feat(win32ui): compact clustered physical organic geometry`

---

### Task 4: Integrate physical-first placement and exact closed-block correction

**Files:**
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicLayout.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicDecomposer.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/OrganicBodyCompactor.cs`
- Modify: `src/Darkraise.Win32UI/Layout/Graph/LayoutResult.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/OrganicLayoutTests.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/Layout/LayoutPropertyTests.cs`
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicPhysicalPlacementIntegrationTests.cs`

- [ ] **Step 1: Write the 10-node Standard integration RED**

Run the fixture through public `OrganicLayout.Compute`. Assert application succeeds, every order constraint holds, all six `OrderedShared` members retain one rigid group, `EdgeRouting` contains exactly 15 accepted and 4 residual physical edges with the expected cyclic indices, and the exact physical validator reports zero node/footprint/edge-node/accepted-edge conflicts. Add an internal `OrganicDiagnostics` assertion for protected faces and compaction counters rather than widening the public positional `LayoutResult` constructor.

- [ ] **Step 2: Write style-independent direct-clearance REDs**

Use a generic multi-body graph containing an accepted edge and a residual edge whose direct segments would hit foreign footprints under quotient-first placement. Assert Organic returns one position dictionary where both direct segments clear all foreign footprints. Repeat with reversed enumeration and assert identical positions/metadata.

- [ ] **Step 3: Run integration tests and verify RED**

Expected: current layout either refuses with `rotation at body`, silently demotes accepted geometry, or returns an invalid direct segment.

- [ ] **Step 4: Replace the multi-body quotient geometry path**

In the multi-body island loop inside `OrganicLayout.ComputeCore`:

1. keep quotient decomposition and articulation/block discovery;
2. build stable physical `PlanarEdge` identities from original graph edges and semantic priority;
3. call `OrganicPhysicalEmbedding.Build`;
4. emit/fill body templates and call `PhysicalEmbeddingSeedBuilder`;
5. derive precedence/articulation-closed blocks;
6. call `OrganicClusterCompactor.Compact`;
7. freeze local body coordinates and translations;
8. publish the same accepted/residual IDs, rotations, faces, rigid groups, and counters.

Delete the multi-body call to `OrganicBodyCompactor.PrepareValidSeed`. Single-body and no-edge early exits remain. Do not alter island packing in this task.

- [ ] **Step 5: Remove silent accepted-edge demotion**

Add an internal `OrganicPlacementDiagnostics` property to `LayoutResult` containing protected faces, immutable physical edge IDs, physical-classifier counters and rejection certificates, and compaction counters, plus an internal structured refusal property. Catch `OrganicPlacementException` in `OrganicLayout.Compute`, return empty positions through `LayoutResult.Refused(error.Message)`, and attach its stage/offenders without changing the public positional constructor. Replace `KeepAcceptedGeometryCompatible` with a final assertion/refusal that checks the immutable physical backbone. On failure, throw `OrganicPlacementException(ClusteredCompaction, ...)`. No branch may append an accepted ID to residual metadata.

- [ ] **Step 6: Replace independent stored-Y repair with closed-block candidates**

Map each `LayoutOrderConstraint` to node indices and the smallest embedding/precedence-closed body block containing both affected dependencies. Generate rigid block translations, validate them with the same physical oracle, and publish only a fully exact-valid candidate. If no candidate exists, throw `OrganicPlacementException(StoredBlockCorrection, ...)`; never mutate one member coordinate independently.

- [ ] **Step 7: Add local-shape and metadata regressions**

Assert ring, fan, cascade, declaration, parallel, self-loop, single-body, and disconnected-island fixtures retain their established local deltas and metadata. Assert no old quotient compactor call is reachable for multi-body islands.

Add generated non-planar physical graphs. For every result assert zero content/footprint/edge-node/edge-overlap conflicts, zero crossings between accepted edges, and every proper crossing involving residual geometry has a stable residual identity for later one-to-one bridge marking.

- [ ] **Step 8: Run framework regression gates GREEN**

Run `OrganicPhysicalPlacementIntegrationTests`, `OrganicLayoutTests`, `OrganicDecomposerTests`, `OrganicBodyCompactorTests`, `LayoutPropertyTests`, `NodeGraphGeometryValidatorTests`, and a full Debug framework test pass.

- [ ] **Step 9: Run a guarded real `begin.svr` planning checkpoint**

Before execution, hash immutable inputs. Run the existing non-capture Simple and Standard environment gates. Require both plans to apply, require stored positions to be identical across link styles, require 236/236 routes when using Auto, and require zero node/footprint/edge-node/edge-overlap conflicts. Record dominant-island occupied area and exact placement counters as diagnostics only; do not add real-graph constants to tests.

- [ ] **Step 10: Commit Task 4**

Commit message: `feat(win32ui): integrate physical-first organic placement`

---

### Task 5: Route Step through unified validation and forbid unsafe omitted fallbacks

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/UnifiedEdgeRouter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.CorridorRouting.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/EdgeRoutingMetrics.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphGeometryMetrics.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphGeometryValidator.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphUnifiedEdgeRouterTests.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphCorridorRoutingTests.cs`
- Modify: `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeRenderingTests.cs`

- [ ] **Step 1: Write the one-port Step RED from `l91` as generic geometry**

Create source/target Bottom→Top ports and one foreign obstacle positioned so raw SmoothStep crosses it while a corridor candidate exists. Assert the selected Step polyline clears the obstacle and is present in unified routing metadata.

- [ ] **Step 2: Write strict Straight and omitted-route REDs**

Create the generic `l113` geometry: a foreign obstacle lies directly between Right→Left endpoints. Assert Straight produces a structured omission/refusal and never a bend. Render a unified-owned edge whose route is omitted; assert rendering does not call the legacy raw style path and the geometry gate reports `GraphGeometryIssueKind.RouteOmitted` with the stable edge ID. Add generated non-planar routed fixtures asserting zero node/footprint/edge-node/edge-overlap conflicts, zero accepted-edge crossings, and exactly one bridge for every retained proper crossing involving residual geometry. Add `GraphGeometryMetrics.OmittedRoutes` as an init-only property so the existing public positional constructor remains source-compatible; update `EdgeRoutingMetrics` documentation so `Occluded` no longer promises authored fallback.

- [ ] **Step 3: Run router/render tests and verify RED**

Expected: one-port Step accepts the unsafe raw candidate, and omitted unified routes fall through to legacy rendering.

- [ ] **Step 4: Unify Step candidate validation**

Treat raw SmoothStep as one ordered candidate, then send it through the same endpoint, visibility, corridor, edge-node, edge-overlap, and cost checks as other candidates. If invalid, evaluate deterministic corridor candidates. Preserve port order and parallel-lane identity.

- [ ] **Step 5: Make unified-route ownership explicit**

When a routing snapshot exists for an edge set, rendering uses only a present unified route. An omitted route remains absent and throws or records `OrganicPlacementException(UnifiedRouting, ...)` with stable edge/node offenders; it cannot invoke raw Auto/Step/Straight fallback. Rendered exact failure uses `OrganicPlacementException(RenderedValidation, ...)`. When no unified snapshot owns the edge, legacy behavior remains for compatibility.

- [ ] **Step 6: Run routing and whole-graph suites GREEN**

Run `NodeGraphUnifiedEdgeRouterTests`, `NodeGraphCorridorRoutingTests`, `NodeGraphEdgeRenderingTests`, `NodeGraphGeometryValidatorTests`, and `NodeGraphShapeGeometryTests` GREEN.

- [ ] **Step 7: Commit Task 5**

Commit message: `fix(win32ui): validate step routes through unified pipeline`

---

### Task 6: Compare similarity in one projected reference coordinate space

**Files:**
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptReferenceSimilarity.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptReferenceContactSheet.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Services\Scripts\ScriptArrangeTest.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\Views\Studio\ConfigsRoom.cs`
- Modify: `D:\Repositories\Personal\darkraise-modder\src\DarkraiseModder\App.cs`

**Contract:**

```csharp
internal readonly record struct ScriptReferenceProjection(double ScaleX, double ScaleY)
{
    internal (double X, double Y) Project((double X, double Y) stored) =>
        new(stored.X * ScaleX, stored.Y * ScaleY);
}

internal static ScriptReferenceSimilarityMetrics Measure(
    IReadOnlyDictionary<int, (double X, double Y)> authored,
    IReadOnlyDictionary<int, (double X, double Y)> arranged,
    ScriptReferenceGraph graph,
    ScriptReferenceProjection authoredProjection,
    ScriptReferenceProjection arrangedProjection);
```

- [ ] **Step 1: Write the anisotropic-storage RED**

Create two geometrically identical fixtures where one stores X with a factor of four. Provide projections that map both to the same display coordinates. Assert positive finite alignment, identical aspect, zero normalized RMS, and identical ring/cascade/link-length metrics. Assert measuring raw stored bounds would have produced the known false aspect difference.

Retain explicit regressions showing that, after projection, a true rotation, reflection, or anisotropic geometric distortion still fails because alignment removes only translation and one positive uniform scale.

- [ ] **Step 2: Run the focused similarity test and verify RED**

Expected: current code computes aspect and alignment directly from stored positions and fails or returns the all-failed sentinel.

- [ ] **Step 3: Project once at the measurement boundary**

Retain the current three-argument `Measure` as an identity-projection compatibility overload. Resolve `ScaleX/ScaleY` from the same `ScriptLayoutMetrics`/`ScriptCanvasScale` contract used to display each real fixture. Project authored and arranged node centers and link endpoints into explicit reference coordinates before centroid, least-squares scale, RMS, distance, aspect, ring, cascade, and link-length calculations. Keep thresholds unchanged.

- [ ] **Step 4: Make manifest diagnostics auditable**

First add failing `ScriptArrangeTest` checks that serialize and reload a synthetic capture manifest and require: session ID, immutable input SHA-256, mode, link style, PNG width/height, canvas crop, finalizer accepted/refusal, eligible/routed/omitted counts, accepted/residual crossing counts, geometry metrics, projection factors, projected bounds/aspect, and stable stored positions. Then extend the existing `ConfigsRoom` capture hook and `ScriptReferenceContactSheet` manifest schema to record those fields after fit/finalization. `App`'s headless reference gate must reject missing/mismatched fields before similarity or sheet generation. Do not mutate stored positions or capture pixels. Reject non-positive/non-finite projection factors with a stable measurement-stage error rather than the generic sentinel.

- [ ] **Step 5: Run Modder similarity, arrange, view, and build gates GREEN**

Run the focused similarity test, the existing Arrange/View/Edit environment gates against copied fixtures, and the Debug Modder build.

- [ ] **Step 6: Commit Task 6 in Modder**

Commit message: `fix(modder): measure script similarity in projected coordinates`

---

### Task 7: Regenerate and compare the real six-way `begin.svr` evidence

**Files:**
- No production files unless a gate exposes a generic RED owned by Tasks 1–6.
- Create fresh evidence only under a new unique temporary directory.
- Update: `.superpowers/sdd/2026-08-27-win32ui-organic-v3-reference-planar/progress.md`

- [ ] **Step 1: Verify immutable inputs and clean execution state**

Verify the recorded SHA-256 values:

```text
begin.svr              98957C393604A859E8BB07B7B8F7BE365415FD772B58F264D434FD3E9598B01A
rscript_reference.png  015D17DE31F3B0E750A244A36C44E7DA5E664423DB617E5904722B315E5D58BA
```

Confirm framework status contains only the three content-identical line-ending effects and Modder status contains only the immutable untracked PNGs. Use a fresh unique session/evidence directory; never reuse the retained failed six-way artifact.

- [ ] **Step 2: Run six 2400×1500 captures**

Capture Simple/Standard × Auto/Step/Straight from one fresh session. Require every child process to exit 0 and every manifest to share the session ID, input hash, dimensions, and expected mode/style identity. Run from the Modder repository with an already verified Debug build:

```powershell
$session = [Guid]::NewGuid().ToString('N')
$evidence = Join-Path $env:TEMP "darkraise-physical-first-$session"
$begin = 'D:\Games Modding\SRHD\_assets\svr\begin.svr'
$reference = 'D:\Repositories\Personal\darkraise-modder\rscript_reference.png'
$exe = 'src\DarkraiseModder\bin\Debug\net10.0-windows\DarkraiseModder.exe'
New-Item -ItemType Directory -Path $evidence | Out-Null
try {
    $env:MODDER_SCRIPTREFERENCE_SESSION = $session
    $env:MODDER_CAPTURE_SIZE = '2400x1500'
    foreach ($mode in 'Simple','Standard') {
        foreach ($links in 'Auto','Step','Straight') {
            $name = "$($mode.ToLowerInvariant())-$($links.ToLowerInvariant())"
            $env:MODDER_VERIFY_SCRIPTGRAPH = "file=$begin,mode=$mode,tidy=organic,density=Normal,links=$links"
            $env:MODDER_CAPTURE = Join-Path $evidence "$name.png"
            $process = Start-Process -FilePath $exe -Wait -PassThru -WindowStyle Hidden
            if ($process.ExitCode -ne 0) { throw "capture $name exited $($process.ExitCode)" }
        }
    }
} finally {
    Remove-Item Env:MODDER_VERIFY_SCRIPTGRAPH,Env:MODDER_CAPTURE,Env:MODDER_CAPTURE_SIZE -ErrorAction SilentlyContinue
}
```

Do not delete `$evidence` on failure; it is diagnostic evidence. Do not reuse it for a retry.

- [ ] **Step 3: Run the headless exact gate before image synthesis**

For all six manifests require:

- plan applied and finalizer accepted;
- identical stored positions across link styles for each mode;
- all expected routes present;
- zero node, footprint, edge-node, and edge-overlap issues;
- zero proper crossings between accepted/planar edges;
- zero unmarked crossings, with one bridge per retained exact residual crossing;
- positive finite projected similarity and every unchanged threshold passing.

If any assertion fails, stop evidence generation. Add a generic failing fixture in the owning task, fix through RED/GREEN/review, then restart Task 7 with a new directory.

Invoke the headless gate with the same session and inspect its process exit code:

```powershell
try {
    $env:MODDER_SCRIPTREFERENCE_OUT = $evidence
    $env:MODDER_SCRIPTREFERENCE_BEGIN = $begin
    $env:MODDER_SCRIPTREFERENCE_PNG = $reference
    $env:MODDER_SCRIPTREFERENCE_SESSION = $session
    $process = Start-Process -FilePath $exe -Wait -PassThru -WindowStyle Hidden
    if ($process.ExitCode -ne 0) { throw "reference gate exited $($process.ExitCode)" }
} finally {
    Remove-Item Env:MODDER_SCRIPTREFERENCE_OUT,Env:MODDER_SCRIPTREFERENCE_BEGIN,Env:MODDER_SCRIPTREFERENCE_PNG,Env:MODDER_SCRIPTREFERENCE_SESSION -ErrorAction SilentlyContinue
}
```

- [ ] **Step 4: Generate and inspect the 4800×1800 contact sheet**

Generate the six-capture contact sheet with the immutable RScript reference and projected metric captions. Assert every capture panel and the reference panel use the same normalized content extent, padding, and viewport rectangle before image composition. Open both the sheet and `D:\Repositories\Personal\darkraise-modder\rscript_reference.png` for direct visual inspection.

The owner comparison must explicitly assess: compact island scale, landscape composition, visible card density at fit, recognizable rings/cascades/fans, separated islands, short readable links, and absence of clipping/overlap. Numeric passing is necessary but not sufficient.

- [ ] **Step 5: Rehash inputs and record exact evidence paths**

Recheck both immutable hashes, record all twelve capture/manifest paths plus contact-sheet path, session ID, framework/Modder heads, metric summary, and the honest visual comparison in the SDD ledger.

- [ ] **Step 6: Commit only ledger changes**

Commit message: `docs: record physical-first begin script evidence`

---

### Task 8: Full Task 14 verification, review, and branch handoff

**Files:**
- Create: `tests/Darkraise.Tests/Win32UI/Layout/OrganicV3PerformanceTests.cs`
- Create or update: `tests/Darkraise.Tests/Win32UI/Layout/OrganicV3PropertyTests.cs`
- Modify only verification docs/ledger when no new generic RED is required.

- [ ] **Step 1: Add the missing full-pipeline Release gate before final verification**

Build exactly 1,242 anchors in 46 deterministic script-shaped islands, using the original Task 14 fixture contract: cascade spine, eight-spoke fan, five-node ring, residual links, three order constraints, mixed card sizes, and relative clearances; assert 1,176 total edges so the fixture cannot silently shrink. Mark the class `[Collection("LayoutTiming")]`. Warm once, measure three complete `OrganicLayout.Compute → UnifiedEdgeRouter.Compute → GraphGeometryValidator.Validate` iterations, and assert the best total is at most 150 ms. Log layout/routing/validation times plus physical-classifier, cluster-compactor, route-expansion, exact-probe, and spatial-candidate counters.

Run exactly:

```powershell
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release --no-restore -m:1 -nr:false --filter "FullyQualifiedName~OrganicV3PerformanceTests"
```

If the new gate is RED, stop verification and return to the owning numbered component with a generic performance RED; do not weaken the fixture or threshold.

- [ ] **Step 2: Run framework verification from current HEAD**

Run focused physical embedding/template/seed/cluster/integration/router/validator suites, all property tests, then the full Debug suite. Run the documented Release 1,242-node warmed best-of-three test non-parallel and require total layout+routing+validation at most 150 ms.

- [ ] **Step 3: Run Modder verification from current HEAD**

Run the Debug build, focused projected-similarity tests, Arrange/View/Edit environment gates, corpus checks, byte-identity compilation, rollback, undo, and deterministic repeat runs. Use copied fixtures for every potentially writable test.

- [ ] **Step 4: Re-run or validate the fresh six-way evidence**

Require the same head hashes as the verified binaries. If code changed after Task 7, discard that evidence as stale and regenerate all six captures and the contact sheet in a new directory.

- [ ] **Step 5: Request independent final reviews**

Run one spec-compliance review against both Organic v3 specs and this plan, then one code-quality/performance review over the full framework and Modder diff. Resolve every blocker/high finding through a generic RED and rerun affected verification.

- [ ] **Step 6: Confirm worktree preservation**

Verify the three framework line-ending-only files remain content-identical to HEAD unless intentionally changed by a committed task. Verify all Modder untracked PNGs remain byte-identical. Confirm no capture process, hidden Modder process, or temporary lock remains.

- [ ] **Step 7: Record final heads and checkpoint**

Update the SDD ledger with commands, exit codes, performance numbers, evidence path, visual result, review verdicts, immutable hashes, and exact framework/Modder heads. Do not claim visual approval unless the owner has actually approved the shown contact sheet.

- [ ] **Step 8: Use the branch-finishing workflow**

Invoke `superpowers:finishing-a-development-branch`, present the verified integration options, and leave branch integration to the owner's explicit choice.
