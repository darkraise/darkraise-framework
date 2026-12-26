# Verification: Orphans deleted at the save

**Plan:** `docs/dforge/work/2026-12-19-0011-data-orphans-at-save/plan.md` · **Branch:** `feat/data-orphans-at-save`, pushed at `864e01180` · **Head:** `e5d441a33` · **Date:** 2026-12-19

## Choices made for the owner

None: the plan's Log has no `Owner choice` line.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | A dependent severed from a required relationship and put back by the application keeps its row: orphans deleted only at the save, as EF Core's `DeleteOrphansTiming = OnSaveChanges` | done and checked | A1-A5: `DeleteBehaviorTests.OrphanTiming.cs` and `FixupTests.RefusedDetection.cs`, each seen to fail on the base code or under the single mutation the plan's Log names (phase 1 Log line); the two A5 tests the review found never severing their dependent (F1, F2) were fixed in `e5d441a33` and now fail without D2's per-relationship check and without D4. A6: `Save_graph_Fixup` (`OrphansDeletedAtTheSaveAsync`) passes on `postgres-14`, `postgres-18`, `mysql-8.4` and `sqlserver-2022`, and failed on both PostgreSQL servers with D1 undone. A7: the data suites pass on four servers with only the changed expectations the Log names. A8: README §States, §A failed save, §Cancellation, §Delete behaviours, §After a refused detection, `PORTING.md` and the spec read against D1-D5 and decisions 2 and 3 in this Verify; `Darkraise.Tests.Data.Porting` 38 passed. Three README sentences are inaccurate (F8-F10, Low, below) |

## CI

Pushed at `864e01180` on the owner's word after the first report.

- **Push run 50448574495: red, every data job green.** `data-jit` and `data-aot` pass on PostgreSQL, MySQL, SQL Server 2022 and 2025; `data-agree`, `data-sample`, `data-selection`, `aot-app`, `test (2/4)`, `test (3/4)` and `scenes` pass. Every failure is a known one:
  - `master`'s, by name, as in the refused-detection report: the tool tests `A20FuzzLedger` (png-decode), `a17` namespace guard and `test_scenes_reach_no_excluded_namespace`; `EncoderTableTests` (png, png-interlaced, ico, cur); fuzz harness `a4`, `ModuleGuardTests` and its acceptance copy A12 (both `Models/Editing: no check covers this folder`), A28, A26, `GltfConformanceTests` (`SimpleMorph/glTF-Embedded`) and the native-reference baseline.
  - `aot-framework`: `GraphBlockTests.A_linear_history_retains_at_most_96_bytes_per_row` under the JIT (the plan's Known list), and the native host's 28 Audio, Assets and Models failures known on `master`; `Framework outcomes agree by test ID` fails on those differences.
- **Windows dispatch 50448583829:** `Data test app (no server)`, `Data tests`, `Data tests (NativeAOT)`, `Data runs agree`, `Data sample (win-x64)` and `Installed server unchanged` pass. `Core tests` (4, 5 acceptance, 1 framework) and `Win32UI tests` (12) are red with the failures of the refused-detection dispatch 50275541487 plus two outside this change: A38 of `JobsReliabilityAcceptanceTests` (a Jobs file-store renewal warning) and `PngApngQaAcceptanceTests.a20` (a 2 s wall-clock limit, 2.8 s on the runner). The branch changes nothing under Jobs, Imaging or their tests, and both passed locally at `864e01180` in Release (`tools/test.sh --project core -c Release "FullyQualifiedName~JobsReliabilityAcceptanceTests|FullyQualifiedName~PngApngQaAcceptanceTests"`). The dispatch's portable `aot-framework` and `data-selection` were cancelled; both ran in the push run.

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| Data tests, four servers, Release | `Darkraise.Tests.dll --filter 'FullyQualifiedName~Darkraise.Tests.Data&Category!=Timing'` | pass at `b357d1cd1`: 4,909 passed, 12 skipped, 0 failed | 372 s |
| Data acceptance tests, four servers | `Darkraise.Acceptance.Tests.dll`, namespace `Darkraise.Tests.Data` without Timing | pass at `b357d1cd1`: 944 passed, 3 skipped | 131 s |
| A6 row per server | `--filter 'DisplayName~Save_graph_Fixup'` | pass on all four servers | 2 s |
| Saving tests after the fix | `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Saving"` | pass at `e5d441a33`: 752 | about 60 s |
| 1, 2, 3, 12 | `docs/dforge/gates.md` | pass | under 10 s |
| 4 Fuzz floor | `fuzz_floor.py` | pass, 46 targets | about 3 min |
| 11 Start gate | `start_gate.py` | not applicable: the only spec changed is named in the data registers, not in a framework-improvement register; its `owned:` lines are this programme's own folders | - |
| 14 Last sweep | `sweep_green.py` | fail, also at base: `master`'s nightly 50256509510 of 2026-12-18 failed in `aot (linux-arm64)`, `aot (win-x64)` and `corpus`; none is this branch's | 1 s |
| 5, 15, 16 | push run 50448574495 | pass, known failures only (see CI); every data job green | about 35 min |
| Windows dispatch's data steps | `ci.yml` `windows=true`, run 50448583829 | pass; the job's core and Win32UI suites red with known failures and two outside the change, both passing locally (see CI) | about 45 min |
| 6, 10, 13 | - | not applicable: no corpus path, no milestone close, the change is under `src/Darkraise/Data/` | - |
| 7, 8 | by review | not applicable: no parser changed, no public type added | - |
| 9 Data review | by review | pass: the source change adds no TLS setting, log call, exception message, `ToString`, path to SQL text or adapted file | - |

## UI

No acceptance line is marked `UI`.

## Review

judge-fable reviewed the whole diff (`evidence/verify.diff`), and judge-opus ruled all ten findings confirmed, with probes in a scratch worktree; none was refuted, and the probes found no wrong behaviour in the code.

- F1 (Medium): `A_part_severed_from_its_job_goes_with_its_removed_kit` read only the part's own state, which does not see a change to the job's collection, so the part was never severed and the test passed without D2's per-relationship check.
- F2 (Medium): `A_pet_without_a_reference_given_to_another_owner_then_updated_saves_under_it` never listed the pet for the same reason, so D4's path never ran.
- Both fixed in `e5d441a33`: a full detection lists the dependent and the test asserts it before the step under test; the judge confirmed both closed, each test failing under its mutation alone (`evidence/verify-fix.diff`).

**Low, listed and not fixed:**

- F3: `src/Darkraise/Data/ChangeTracking/NavigationFixer.cs:322`: `Restate`'s comment promises that a navigation that refuses the change takes every change back, but `FollowKey`'s `Rejoined` records no undo and the state has already changed, so after an `Attach`, `Update` or `State =` that throws from a setter the entry is unlisted and disconnected, its row kept.
- F4: `DeleteBehaviorTests.OrphanTiming.cs:663`: the A4 theory skips the cascade assertion for the setter failure, with no reason logged; the judge's probe saw the step Deleted there.
- F5: S8, S12 and S16 (`DeleteBehaviorTests.OrphanTiming.cs:217, 308, 416`) run under `Cascade` only, where A1 asks for `ClientCascade` too; the code treats the two alike.
- F6: no test moves a navigation-severed orphan to another customer by its foreign key (`order.CustomerId = 2`), which A1 asks for where the sequence allows.
- F7: 2c' and 3b (`FixupTests.RefusedDetection.cs:82, 434`) end without a save, so "kept" is not shown.
- F8: `src/Darkraise/Data/README.md:941` says an orphan taken back by "its old foreign key" keeps its row; that holds only when the key was set to null first (S6). An orphan severed through a navigation keeps its key, so assigning the same value changes nothing and the save deletes the row (judge's probe: three `DELETE`s).
- F9: `src/Darkraise/Data/README.md:668` says running a failed save again deletes the orphans; after the setter failure it lists, the optional dependent keeps its key and the rerun sends the principal's `DELETE` against a row that still references it. The behaviour predates this branch; the sentence is new.
- F10: `src/Darkraise/Data/README.md:668`, `PORTING.md` and the spec amendment say a failed save leaves the orphans `Deleted`; an `Added` orphan is detached instead (D3 step 5).

## Not in scope, noticed

- Before this work (phase 1 Log): detaching or removing an `Added` entity in a cycle of required `Cascade` foreign keys recurses until the stack overflows and kills the process; by reading, the reviewer says the new save-time deletion reaches the same path.

## Next

1. **Recommended:** Merge `feat/data-orphans-at-save` into `master` in the primary checkout — every data gate passed on four servers and on CI; the open items are your word on the eight Lows and on gate 14, which is red on `master`'s own nightly · `git -C ../darkraise-framework merge --no-ff feat/data-orphans-at-save`
2. Correct README sentences F8, F9 and F10 first — F8 tells a reader that assigning the old foreign key keeps an orphan, which loses the row · `Continue docs/dforge/work/2026-12-19-0011-data-orphans-at-save/plan.md`
3. Plan phase 4 of the data programme, the SQLite storage engine — the programme Log puts it after this plan · `Continue docs/dforge/plans/2026-12-17-data-programme.md`
