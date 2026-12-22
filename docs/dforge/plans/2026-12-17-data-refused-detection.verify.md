# Verification: An edit taken back after a refused detection

**Plan:** `docs/dforge/plans/2026-12-17-data-refused-detection.md` · **Branch:** `feat/data-refused-detection`, pushed · **Head:** `fcf58644b` · **Date:** 2026-12-18

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | After a save refused part way, an edit the application takes back must not be saved | done and checked | A1: `FixupTests.RefusedDetection.cs` and `DiscardTests`, 2a to 4b as the plan's column "Fixed" says, each refused-first variant and guard included; 20 rows failed before D1 to D4. A2: each note and D3 and D4 broken once, the named test failing (plan Log). A3: corrected saves, the duplicate in one collection, the failed walk; a severing whose setter refuses is refused again when retried and saved as one `UPDATE` with a null key once the cause is gone (`A_box_whose_setter_refused_its_removal_*`), and a move the setter refused and the application took back writes the old key (`A_box_moved_back_after_its_setter_refused_the_move_keeps_its_crate`); each failed first. A4: `Save_graph_Fixup` on every provider, failing on `postgres-18` without the fix. A5: `A_detection_that_succeeds_records_nothing_more`, and no existing data test changed. The cases under the plan's "What stays open" stay as the owner decided (decision 2) and are in the README |

## CI

- **Push run 50275499621 at `fcf58644b`: red, every data job green.** `data-jit` and `data-aot` pass on PostgreSQL, MySQL, SQL Server 2022 and 2025; `data-sample`, `data-selection`, `aot-app`, `test (2/4)`, `test (3/4)` and `scenes` pass.
  - Every failure but one is in `master`'s run 50065195328 by the same name: the tool tests `A20FuzzLedger` (png-decode), `a17` namespace guard and `test_scenes_reach_no_excluded_namespace`; `EncoderTableTests` (png, png-interlaced, ico, cur); fuzz harness `a4`, `ModuleGuardTests`, A28, A26, `GltfConformanceTests` (`SimpleMorph/glTF-Embedded`) and the native-reference baseline.
  - `aot-framework`: `GraphBlockTests.A_linear_history_retains_at_most_96_bytes_per_row` failed once under the JIT (a Git memory measure; the findings sweep saw its sibling fail once), then the job reached its 12-minute bound during the NativeAOT publish and was cancelled. Its rerun (job 155119917625): `Framework tests (JIT)` passes, 6,660, none failed; `Framework tests (linux-x64)` fails on 29: the 28 Audio, Assets and Models tests of the native host known on `master` and the Git test `a37`, which failed once in the findings sweep too; `Framework outcomes agree by test ID` fails on those differences, and `Framework coverage` reached the job's bound and was cancelled. None is a data test.
- **Windows dispatch 50275541487:** `Data test app (no server)`, `Data tests` (979), `Data tests (NativeAOT)`, `Data runs agree` and `Data sample (win-x64)` pass. `Core tests` and `Win32UI tests` are red with the same 16 failures as the findings sweep's dispatch 50104239862, none a data test; two of that run's failures (`a25`, `TimeoutTests.A_body_that_will_not_stop_ends_the_run`) are gone.

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| Data tests, four servers, Release | `Darkraise.Tests.dll`, `Darkraise.Tests.Data` without Timing | pass at `fcf58644b`, 4,850, 12 skipped | 319 s |
| Data acceptance tests | `Darkraise.Acceptance.Tests.dll`, `Darkraise.Tests.Data` | pass at `fcf58644b`, 947, 3 skipped | 112 s |
| Server-less data tests, Debug | `--filter 'FullyQualifiedName~Darkraise.Tests.Data&Category!=Timing'` | pass at `fcf58644b`, 3,544, 18 skipped | 28 s |
| 1, 2, 3, 12 | `docs/dforge/gates.md` | pass | under 10 s |
| 4 Fuzz floor | `fuzz_floor.py` | pass at `fcf58644b`, 46 targets | about 3 min |
| 5, 15, 16 | push run 50275499621 | pass, known failures only, except `GraphBlockTests.A_linear_history_retains_at_most_96_bytes_per_row`, not on the list, which failed once and passed on the rerun; `Framework coverage` did not finish within the job's bound (see CI) | - |
| 6, 10, 13 | - | not applicable: no corpus path, no milestone close, the change is under `src/Darkraise/Data/` | - |
| 7, 8, 9 | by review | pass | - |
| 11 | `start_gate.py` | not applicable: no framework-improvement roadmap, register or spec change | - |
| 14 | `sweep_green.py` | pass through `master`'s nightly 50011098053 | - |

## Review

judge-fable reviewed the phase and judge-opus judged it: five findings confirmed, none refuted. F1 (High) was fixed in `374744db3`: a severing that throws dropped the notes it had taken. The judge then confirmed a High and a Medium in that fix: dropping the notes of a move that throws hid the removal from the old principal, because a detection keeps the key the move copied, so a move taken back saved the new key; and a severing that throws after the dependent let go dropped notes of what stayed applied. `fcf58644b` keeps the move's notes and drops a severing's only for a throw before the dependent's reference is cleared; the judge confirmed both closed and F1 still closed, reproducing the first.

**Low, listed and not fixed:**

- F2: `FixupTests.RefusedDetection.cs:515`, A3's corrected-save test, never saves or reads a statement.
- F3: 4b (`FixupTests.RefusedDetection.cs:493`) retried unchanged deletes the join rows while the inverse collection still holds the album.
- F4: `src/Darkraise/Data/README.md:692` says a refused detection throws `InvalidOperationException`; a setter's own exception leaves as itself.
- F5: `src/Darkraise/Data/README.md:945` says a required relationship deletes the orphan of an edit taken back; that holds under `Cascade` and `ClientCascade` only, and the others fail the save.
- No test pins that a severing keeps its notes when a step after the dependent let go throws: the catch moved back around the whole of `Sever` passes every test.

## Not in scope, noticed

- Before this work (judge, traced): a required `Cascade` dependent removed from its collection whose severing of an optional grandchild fails stays Deleted and is not severed again on a retry, so the save sends its `DELETE` and the server's foreign key refuses it. No row is written wrong.
- Before this work (judge, inference, not run): a dependent-side move (`p2.Customer = a`) whose principal's setter refuses keeps the copied key and its note, so a retried save returns without the refusal and writes the new key.
