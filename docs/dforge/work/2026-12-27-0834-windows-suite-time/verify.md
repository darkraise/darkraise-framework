# Verification: The Windows suite in under 30 minutes

**Plan:** docs/dforge/work/2026-12-27-0834-windows-suite-time/plan.md · **Branch:** feat/remote-windows-suite · **Head:** d492d624c · **Date:** 2026-12-27
**Took:** 2.2 hours · 3 sessions, and a fourth for phase 5 · longest for the yardstick, the old job's run of 52 minutes

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | leave both time limits as approved | Shall a core program that hangs be ended before its job is, finding F1? | `--timeout 900` for `Core tests` now; a longer job limit | no asked item; item 3 | changed: the owner said yes to 900 s on 2026-12-27, and phase 5 built it |

**Approved steps:** line 1, the push: 4 of 4 · line 2, reading the push run: free of count · line 3, the old job: once, run 52045561627 · line 4, the split suite: 2 of 3, runs 52048058676 and 52053393443 · line 5, the rest of the suite: 1 of 2, run 52055772767 · line 6, the scenes: 1 of 2, run 52055773844. For phase 5: line 7, the push of d492d624c · line 8, run 52059199524 · line 9, run 52061249509 · line 10, run 52061249742; each once, as approved

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | The run ends in under 30 minutes, each job in 25 or less, by jobs side by side that build only what they need | done and checked | three runs, 20.2, 21.2 and 19.2 minutes from the start to the last job, no job over 21.2; in the last, on the head, none over 18.9: `windows_run.py 52045561627 52059199524` → `evidence/split-run-3.txt`; the others in `evidence/split-run-1.txt` and `split-run-2.txt`. The old job alone took 52 minutes on the same day. `ci.yml` opened: five parts, and `windows (solution)` alone builds the whole solution |
| 2 | No test dropped, no trait left out, no limit raised, no floor lowered, and how that is proved | done and checked | the first split run has the same tests as the old job on the same `src`, `tests` and `samples`, none gone, new or newly skipped, and every step ran (`evidence/split-run-1.txt`); the second and the third have them too. The one limit that changed went down, `Core tests` from 3600 to 900 s, by the owner's word. `test_windows_parts` holds it all from now on: 11 tests pass, and `break_parts.py` is red for eight broken copies of `ci.yml`. The third run has two newly red tests, which is no dropped test but fails the gate below: item 5 |
| 3 | Two dispatches of one commit started together are told apart | done and checked | gates 20 and 13 started side by side; GitHub made both runs at 04:18:08Z on a1f955575, and each command ended with its own, 52055772767 and 52055773844; once more on d492d624c, made at 05:12:33Z and 05:12:33Z, runs 52061249509 and 52061249742 (`evidence/gate-rest.txt`, `evidence/gate-scenes.txt`; those of the first pair are in commit 9ceea9870); test `test_each_of_two_dispatches_started_together_waits_for_its_own_run` passes |

## Gates

| Gate | Command | Result | Time of budget |
|---|---|---|---|
| Tool tests of the changed files | `bash evidence/tool_check.sh …`, the check of the phases with `test_windows_parts`, run on the code of d492d624c before its commit | pass, known failures only: `test_captures_step_checks_the_manifest`, on this PC | 35 s for the longest module, all side by side, of 120 s |
| Scripts 2, 3 and 12 | `bash -c 'git ls-files "src/*.csproj" …'`, as the plan has it; `evidence/gate-scripts.txt` | pass | under 10 s of 10 s |
| Push run (5, 15, 16) | `tools/ci-wait.sh --event push '@{u}'`; `evidence/gate-push-2.txt` | pass (run 52058283777 on d492d62) | 8.4 min of 30 min |
| Windows suite | `python evidence/windows_run.py 52045561627 52059199524`; `evidence/split-run-3.txt`; two tests newly red, below and item 5; the third finding, the changed file of the launcher test, is the one that the Log names | fail | not timed, of 60 s |
| Rest of the suite (20) | `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`; `evidence/gate-rest.txt` | pass (run 52061249509 on d492d62) | 12.7 min of 30 min |
| Scene budgets (13) | `python tools/gates/scene_budgets.py`; `evidence/gate-scenes.txt`, all within their budgets | pass (run 52061249742 on d492d62) | 4.2 min of 12 min |
| On CI | gates 5, 15 and 16 by the push run, gate 20 by the rest of the suite, on the last pushed head | pass (run 52058283777 on d492d62) | 8.4 min of 30 min |

All four runs of phase 5 are of d492d624c, the last pushed head; what is committed after it is this report, its evidence, the plan's Log and the items. The gates 1, 4, 6 and 14 are the owner's at the landing, as the plan says.

**The two newly red tests of run 52059199524**, both in `windows (core)`, green in the yardstick, in both split runs before and in the two older runs of the old job. Phase 5 changed nothing that they reach: `src` is the same, and that job differs in the number given to `timeout` alone, which did not run out. Both were green 8 times of 8 on this PC.

- `ConnectionPoolTests.Disposal_awaits_background_closes(path: "reset then close")`: a background step did not come within the 5 s that the test gives it. Listed before this work as a test that fails under load: row 13 of `docs/dforge/registers/2026-12-08-data-bulk-concurrency.md`. In the yardstick it took 3.1 s, in the other runs 0.2.
- `WorkerProcessTests.A_process_that_does_not_answer_in_time_times_out_and_disposing_it_ends_the_process`: the process stood in the list of processes right after `Dispose` had ended it and waited for its end. The cause is not known; no earlier red run of it is known either.

The plan's rule for a newly red test, mended or red in an older run too, is met by neither, so the gate stands as failed.

## Review

**Reviewed:** d492d62 by dforge:judge-opus-xhigh, dforge:judge-opus; 7 confirmed, 0 refuted
**Confirmed and not fixed:** none above Low. F1 Medium, a core program that hangs is cut off by its job before `test.sh` can say `TIMED OUT`: gone with item 3 in d492d624c
**Not confirmed by the review:** A4, because gates 20 and 13 still ran; both have ended since, each with its own run

- F2 Medium, fixed in 0bbf41fc8: the tests' helper `dispatches()` accepted an input without `inputs[…]`, so the rewritten dispatch tests asked less than the old ones. The judge read the fix, the whole of what 0bbf41fc8 changes outside the documents: gone, and nothing asks less.
- The mends of phase 5, F1, F3, F5 and F7, were read by dforge:judge-opus before the push: each gone, nothing asks less; its two Low lines on documents are mended.
- F6, beyond the asks: `tools/ci-capture.sh:84` says "no run was dispatched" also when one may have started. Older than this work.
- Not checked by the reviewers: the dispatch call with gh 2.46 on the Linux host.

**Low; F4, F6 and F8 stay listed by the owner's word:**

- F3, fixed in d492d624c: the test that starts the children waits until each of them and what runs below it has ended, at most 30 s; `Dispose` deletes once, as before this work. The wait was seen red with a kill that spares the shells below the git. In run 52059199524 the test was green with up to 200 children, in 6.6 s
- F4 `evidence/windows_run.py:24`: `Core tests` of three jobs are read as one step that was red before, so an acceptance program that ends red with every test green would not be reported. In run 52053393443 that step was green in `windows (solution)`
- F5, fixed in d492d624c: `tool_check.sh` excuses one test; with a fault planted in the other the old script exits 0 and the new one 1
- F7, fixed in d492d624c: the guide names `test-results-data-<part>` too
- F8 `.github/workflows/ci.yml:531`: `Data runs agree` starts `python3` where D3 keeps every command; it runs on Linux now

## Not in scope, noticed

- Who held the folder of `WindowsProcessLauncherTests.A_child_started_meanwhile…` in run 52048058676 is not known. The wait covers the children of the test alone: if another program held it, the test can be red again.
- 15 tests of the Windows suite are red as before, so `ci-dispatch.sh windows=true` exits 1.
- Items 1 and 2 of `deferred.md`: `windows=true` and `macos=true` dispatches of one branch cancel each other, and the imaging branch has split the same job in another way.
- `test_ci_wait` takes 97 s as one module and 23 s with its tests side by side: `tool_check.sh` takes single test names.

## Next

1. **Recommended:** Settle item 5, the two tests that were red once — the Windows gate is failed until they are mended or accepted, and a mend needs a push · `Continue docs/dforge/work/2026-12-27-0834-windows-suite-time/plan.md: item 5, mend the two tests that were red in run 52059199524`
2. Accept the result with item 5 open and close the plan, the branch kept — the asks are done, and neither test is of this work · `Continue docs/dforge/work/2026-12-27-0834-windows-suite-time/plan.md: accepted, close it; the branch is kept`
