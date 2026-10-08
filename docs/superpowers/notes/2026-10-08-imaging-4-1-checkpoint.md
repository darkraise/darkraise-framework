# Imaging step 4-1 checkpoint

Step 4-1 moved darkfoto's `DocumentRegistry` and `DocumentAdoptionGuard` into `Darkraise.Imaging.Editor`, and its
`CrashDump` into core `Darkraise` as `Darkraise.Diagnostics.CrashDump`. darkfoto consumes all three. Register rows 1
and 4 are discharged.

## Branches

| Repository | Branch | Head | Commits |
|---|---|---|---|
| darkraise-framework | `feat/imaging-4-1-moves` (from `master` 3ce84f5b) | `9337be79` | 7c4255d6 registry, 3a4080b3 guard, b457d1c9 crash dump, dc0607ae docs, f3cdce7d this note, 9337be79 comment fixes from the final review |
| darkfoto | `feat/imaging-4-1-moves` (from `main` 0a982e4f) | `16ec69ef` | 264f65f6 registry and guard, 36db9181 crash dump, 16ec69ef moved dump facts |
| darkraise-modder | `docs/imaging-4-1-registry` (from `master`) | `3c321ec1` | the spec's one sentence |

Nothing is pushed or merged.

## Baseline against now

| Check | Baseline | Now | Expected change |
|---|---|---|---|
| `Darkraise.Tests` | 13456 total, 13455 passed, 1 skipped, 0 failed | 13470 total, 13469 passed, 1 skipped, 0 failed | +14, held |
| Editor suite | 1956 in 11 shards, 0 failed | 1975 in 11 shards, 0 failed | +19, held |
| Imaging suite | 2807 in 27 shards, 0 failed | 2807 in 27 shards, 0 failed | none, held |
| darkfoto build with the warning filter | no output | no output | none |
| App suite, `Shell` | 717 | 701 | −16, held |
| App suite, `Diagnostics` | 32 | 19 | −13, held |
| App suite, other namespaces | unchanged totals, 0 failed | unchanged totals, 0 failed | none |
| Verification suite | 52, 0 failed | 52, 0 failed | none |
| GuiVerify | 57/57 | 57/57 | none |
| Six darkfoto gates | all exit 0 | all exit 0 | none |
| Modder build | 0 errors, 0 warnings | 0 errors, 0 warnings | none |

## Fact accounting

Baseline: 16 registry facts, 4 retry facts, 18 diagnostics facts and 1 theory (3 rows).

- Editor: `DocumentRegistryTests` 16 (moved), `DocumentAdoptionGuardTests` 3 (new).
- Core: `CrashDumpRetryTests` 4 (moved), `CrashDumpTests` 7 facts plus the theory's 3 rows (4 dump facts, 2 helper facts as `TryRunHelper_*` and the theory moved; `TryRunHelper_IgnoresAnyOtherArguments` is new).
- darkfoto: `DiagnosticsTests` 12 facts remain, no theory.

Diagnostics namespace in the App suite: 32 − 4 retry − 4 dump − 2 helper − 3 theory rows = 19.

## Findings

- The final whole-branch review (one Claude seat) found no Critical or Important issue and three Minor comment and
  documentation points, all fixed in 9337be79 and confirmed by a scoped re-review. One deferred minor: `TryWriteSelf`
  has `<param>` tags but no `<summary>`.
- None against the plan. `CrashDump.LastHelperDiagnostic` changed from an internal field to a public read-only
  property; nothing in darkfoto assigned it, so the build confirmed no caller broke.
- Core's build raised no CA1416 for `CrashDump` on the `net10.0` target, so no `SupportedOSPlatform` attribute was added.
- The `CS0619` `Assert.Throws` errors seen in Task 2 before the registry existed were fallout from the unresolved
  type; they vanished once `DocumentRegistry` compiled.
- darkfoto's `DiagnosticsBootstrap.cs` had no `using` lines, so its `using Darkraise.Diagnostics;` was added by hand.
- The modder's `master` is one commit ahead of `origin/master` from before this work; it is not part of this plan.

Merge order on the owner's 'merge it': framework first, then darkfoto; the modder docs branch independently.
