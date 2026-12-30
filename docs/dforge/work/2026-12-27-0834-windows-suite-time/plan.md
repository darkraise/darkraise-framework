# The Windows suite in under 30 minutes

**Panel:** requirements, design, feasibility, verification by judge-fable; judge judge-opus; 10 confirmed and fixed, 0 refuted; its second look: 3 more fixed
**Approved:** 2026-12-27, as recommended
**Branch:** feat/remote-windows-suite
**From:** feat/remote-net at 0ddf9ebc9
**Closed:** 2026-12-27 — accepted with item 5 open; the branch is kept
**Lands by:** keep

## Asked

1. "That run ends in under 30 minutes from its start to its last job, with room to spare: aim at 25 or less for each job, by jobs side by side, as portable-tests.yml splits its test shards, and by building only what a job needs."
2. "No test is dropped, no trait newly left out, no time limit raised, no floor of a test count lowered: the plan says how it is proved that the split runs exactly the tests that the one job ran."
3. "Two dispatches of one commit started together, such as rest=true and scenes=true, are told apart by tools/ci-dispatch.sh instead of both being given up."

## What reading the code found

- Run 52000457812, job `windows`, 62.4 minutes: checkout with all LFS 2.5, restore 1.1, build of the solution 5.9, core tests 28.4, Win32UI 2.4, editor 0.8, two publishes 2.8, three servers 2.9, data tests 6.9 under the JIT and 6.5 native, the servers' end 1.6. Six earlier runs: `evidence/step-times.txt`.
- The core tests are three whole programs, one after another: `Darkraise.Tests` 10.3, `Darkraise.Acceptance.Tests` 8.0, `darkraise-core-tests` 10.0. So jobs can take a program each, and no filter is needed that could lose a test.
- The run also has 30 jobs of the portable suite, 27 on Linux and three on Windows, for `windows=true` runs that suite beside the Windows job. The longest, `serving-memory`, took 19 to 35 minutes in seven runs that ended it; in this one it waited 7.5 minutes for a runner and ended at minute 28.1. With 35 jobs on 20 runners, no split of the Windows job alone keeps the run under 30.
- The data tests run one at a time in one class. The JIT and the native run are compared by count in the step `Data runs agree`; `portable-tests.yml` does that in a job of its own, `data-agree`.
- `origin/feat/imaging-wave-c` (43db34242, not on `master`) has split this job in two, `core` 39 minutes and `rest` 33, by `matrix.part`, and takes the Linux suite out of a `windows=true` dispatch. This plan uses the same shape, so the two merge by hand in one place (`deferred.md` 2).
- GitHub's dispatch call answers with the new run's id when asked by `return_run_details` (its published API description, version 2022-11-28). `ci-dispatch.sh` compares two lists of runs instead, and gives up when it finds two new ones.
- The names of the tests are stable: runs 51992173615 and 52000457812, two commits apart, differ by the 17 tests that were added between them and by nothing else (`evidence/windows_run.py`).
- Left from before: 15 tests are red in this suite (part 10's `deferred.md` 5 and 6), and one time limit is tight (part 9's `deferred.md` 9): not ours. Two dispatches started together were given up twice (reports of parts 9 and 12): ask 3.
- Not tried: the dispatch call itself, and whether the id it gives can be read at once, which phase 1 tries with the dispatch it needs anyway; how long a build of one test project takes on the runner, which phase 3's dispatch shows.
- Taken out or replaced: the portable suite in a `windows=true` dispatch, question 2. The refusal "ambiguous dispatch runs" goes, because no two runs are mixed up any more.

## Design decisions

- D1: Two jobs in place of `windows`, five parts side by side, `fail-fast: false`. The minutes are sums of the slowest measured steps; the builds of one project are estimates.
  - `windows (core)`: `Darkraise.Tests`, built alone; about 20
  - `windows (framework)`: `darkraise-core-tests`, built alone; about 18
  - `windows (solution)`: the whole solution, so that everything is still compiled on Windows, then the acceptance, Win32UI and editor tests; about 23
  - `windows-data (jit)`: `Darkraise.Tests`, the servers, the data tests; about 19, without LFS
  - `windows-data (aot)`: the data test app and the sample, published; the app without a server, the servers, the native data tests, the sample; about 18, without LFS
- D2: A job `windows-agree` on Linux, under a minute, runs `Data runs agree` on the results of the two data parts. It has `needs: windows-data`, no `if`, and downloads that may not fail, so a missing result is red. It does not wait for `windows`, two parts of which are always red by the known tests. The run is five Windows jobs and one small one, in place of 31. The data steps in one job were refused: 26 minutes.
- D3: Each program runs whole and with today's arguments. `tools/test.sh` gets `--program tests|acceptance|framework`, for `--project core` with `--no-build` alone, which starts that one of the three and does not look for the others. Every other step keeps its name, its command, its limit and its floor (13, 979, 979).
- D4: Each part gets `timeout-minutes: 30`, where today the job has none. No other limit changes.
- D5: Each part always uploads its results, as `test-results-<part>` and `test-results-data-<part>`, for seven days as today: `windows-agree` and the proof read them.
- D6: `windows=true` alone no longer starts the portable suite (question 2). With `rest`, `corpus`, `macos` or `aot` beside it, its jobs run as today. Only the condition of the job `portable` changes, and phase 1 changes it, before the yardstick is taken: the old Windows job stays as it is, and its run is one job, not 31.
- D7, the proof of ask 2, in two halves. **Once:** phase 1 runs the old job on this branch before anything of it is changed. `evidence/windows_run.py OLD NEW` compares that run with the split one: test by test over all programs, step by step, and that both are of the same `src`, `tests` and `samples`. It is red for a test that is gone, new, or newly skipped or red, for a program that ran twice, for a step that ran in the old job and runs or passes in none now, for one of the six jobs that did not run, and for the times of ask 1. `evidence/try_shape.py` shows it red for six broken splits, a skipped `windows-agree` among them. **For good:** a new tool test, `tools/tests/test_windows_parts.py`, reads `ci.yml` and `test.sh`: each program and each test step is in exactly one part, its command, traits, floors and limits are the ones of today, each part builds what it runs, and `windows (solution)` builds `Darkraise Framework.slnx`, which the step names alone cannot show.
- D8: The first dispatch also sets `bench_rows=baseline`, which does nothing without `bench` but gives it a concurrency group of its own. Without that, the next `windows=true` dispatch would cancel it.
- D9: `ci-dispatch.sh` posts to `actions/workflows/ci.yml/dispatches` through `gh api` (`-f inputs[name]=value`, which gh 2.46 of the Linux host documents too) with `return_run_details=true`, and waits for the id it gets back. No answer with an id: exit 2, saying that a run may have started. No second way is kept beside it.
- D10: The build uses few runners too: a push at the end of phases 1, 3 and 4 alone, the fourth in reserve for Verify, and no dispatch of the Windows suite before the push run of the same commit has ended. Nothing is committed between a push and its dispatch, because `ci-dispatch.sh` refuses a commit that is not pushed; the next phase may be built meanwhile.
- D11: If `solution` takes over 23 minutes in its first run, the acceptance tests get a sixth part, built alone, and a line in `windows_run.py`; if another part does, phase 4 says what makes it slow before it changes anything.
- Out of scope: the 15 red tests; `serving-memory`'s own length; `publish.yml`; the concurrency group (`deferred.md` 1).
- Rules: `CLAUDE.md`, `docs/guides/ci.md`, `docs/guides/commands.md`, `tests/CLAUDE.md`. No comment in a workflow names this plan.

## Decisions for the owner

Both are answered as recommended: 1 `keep`, 2 no.

1. How does the branch land after the report? — recommended: `keep`, because it stands on `feat/remote-net`, which is open, and you land the branches of this programme.
   - `keep`: nothing is merged; the branch stays pushed for CI
   - `pull request`: it would carry part 12's commits along
2. Does a `windows=true` dispatch still run the portable suite beside the Windows jobs? — recommended: no. Those 30 jobs run in the push run and in gate 20 (`rest=true`) of the same commit, they fill the account's 20 runners, and `serving-memory` alone can take 35 minutes. What it costs: on a `feat/remote*` branch `serving-memory` then runs on `master` alone, unless a `macos`, `aot` or `corpus` dispatch brings it. `windows=true rest=true` gives the others in one run. If yes: phase 1 leaves the condition alone, approvals 3 and 4 start those 30 jobs each time, the Windows jobs still take 25 minutes or less, but the run as a whole is under 30 only when `serving-memory` is quick and gets a runner at once.

## Approvals

1. `ALLOW_PUSH=1 git push -u origin feat/remote-windows-suite`, 4 times: publishes this branch and starts its push run of 14 jobs; never with force — approved
2. `tools/ci-wait.sh --event push '@{u}'`, as often as needed: reads this branch's own push run, and cancels it when it is over 30 minutes old — approved
3. `CI_DISPATCH_RUN_FILE=.superpowers/run/windows-run.txt tools/ci-dispatch.sh windows=true bench_rows=baseline`: the old job once more, one Windows runner for about 62 minutes, free; read later, never waited for — approved
4. `CI_DISPATCH_RUN_FILE=.superpowers/run/windows-run.txt tools/ci-dispatch.sh windows=true`, 3 times: the split suite, five Windows runners for up to 25 minutes each, free — approved
5. `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`, twice: the rest of the suite on this branch (gate 20), free — approved
6. `python tools/gates/scene_budgets.py`, twice: the fixed scenes (gate 13), one Windows runner for about 12 minutes, free; it dispatches once more by itself when a budget was passed — approved

Given by the owner on 2026-12-27, after the report, for phase 5:

7. `ALLOW_PUSH=1 git push origin feat/remote-windows-suite`, once; its push run is read with `tools/ci-wait.sh` — approved
8. `CI_DISPATCH_RUN_FILE=.superpowers/run/windows-run.txt tools/ci-dispatch.sh windows=true`, once — approved
9. `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`, once — approved
10. `python tools/gates/scene_budgets.py`, one run — approved

## Phases

`W/` is this folder. **The check of every phase:** `bash W/evidence/tool_check.sh test_ci_wait test_ci_capture.CiCaptureTests.test_dispatch_inputs test_gates_declared_acceptance.CiScriptsAcceptance test_windows_captures_ci_acceptance.DispatchRunFileTests test_windows_captures_ci_acceptance.WorkflowShapeTests test_testing_framework_qa_acceptance test_acceptance_assembly test_workflows test_data_base_exit test_data_aot_test_app_acceptance test_webview_ci test_nightly_sweep test_remote_ci_scope test_fuzz_harness_acceptance.FuzzWorkflowAcceptance test_guides test_gates_manifest`, from phase 3 on with `test_windows_parts`. It takes 40 to 60 s and exits 0 today; it knows the two tests that cannot run on this PC. `exit 124` of a file means that the PC was busy: run that file again. The push run holds the others.

### Phase 1: A dispatch that knows its run, and the yardstick (done)
Delivers: asked 2, 3 · Needs: none · Changes: `tools/ci-dispatch.sh`, the fake `gh`, the dispatch tests of `test_ci_wait.py`, `test_ci_capture.py`, `test_gates_declared_acceptance.py` and `test_windows_captures_ci_acceptance.py`; the condition of `portable` in `ci.yml` and its pins in `test_workflows.py`, `test_fuzz_harness_acceptance.py`, `test_webview_ci.py`, `test_nightly_sweep.py` and `WorkflowShapeTests`; a line of `docs/guides/commands.md` · about 60 KB to read, of the test files the named classes alone
- Make `feat/remote-windows-suite` from `feat/remote-net`; commit this folder as it was approved, with `git add -f`
- The fake `gh` answers the dispatch call with a run's id, also while a foreign run of the same commit appears. The two tests that expect "ambiguous" become: each of two dispatches started together waits for its own run. See them red first. Then D9, the script's header and the guide's line
- D6, when question 2 is answered so
- Check: as above. Commit, push (approval 1), and when the push run has ended approval 3 in the background. `W/evidence/baseline.txt` gets the id, and whether `gh run view <id>` answered at once; if GitHub gave no id, D9 is mended before phase 2

### Phase 2: One program of the core suite alone (done)
Delivers: asked 1 · Needs: none · Changes: `tools/test.sh`, `test_acceptance_assembly.py` · about 30 KB to read
- D3's `--program`, with tests first: each value starts its program alone and asks for no other, without the option all three run as today, and a wrong use exits 2. The new tests run on this PC too, where the fake programs of today's lack the ending `.exe`
- Check: as above

### Phase 3: Five parts side by side (done)
Delivers: asked 1, 2 · Needs: phases 1, 2 · Changes: the jobs `windows`, `windows-data` and `windows-agree` in `ci.yml`, the new `tools/tests/test_windows_parts.py`, the tests that pin the old shape in `test_workflows.py`, `test_data_base_exit.py` and `test_data_aot_test_app_acceptance.py` · about 73 KB to read
- `test_windows_parts.py` first, red against the one job. Then D1 to D5. Break the result six ways, a step in no part, one in two, a trait added, a floor lowered, a part that builds too little, a `windows-agree` that waits for `windows`, and see the test red each time
- A pinned test changes where the shape changed, and asks no less than before
- Check: as above. Commit, push, and when the push run has ended approval 4 in the background

### Phase 4: What the runner says (done)
Delivers: asked 1, 2 · Needs: phases 1, 3 · Changes: `docs/guides/ci.md`, the line on `test.sh` in `docs/guides/commands.md`, and what the run shows to be wrong · about 30 KB to read
- The paragraph on the Windows dispatch in `docs/guides/ci.md`: the parts, what each builds, `windows-agree`, D6
- When both runs have ended: `python W/evidence/windows_run.py <baseline> <split>`. What is gone, newly skipped or in no job is always mended. A newly red test is mended too, or stands in the Log with its cause and the run of the old job in which the same test was red already; one of these is known, `a20_the_worst_case_seed_…` in run 51992173615. D11 where it applies. Commit and push once, with the guides; when `ci.yml` or `test.sh` changed, approval 4 follows once more
- Check: as above, and `windows_run.py` without a finding that the Log does not name

### Phase 5: What the report left open (done)
Delivers: asked 1, 2 · Needs: phases 3, 4 · Changes: the step `Core tests` in `ci.yml` and its pin in `test_windows_parts.py`; `WindowsProcessLauncherTests.cs`; `evidence/tool_check.sh`; the line on the results in `docs/guides/ci.md`
- Item 3 of `deferred.md`: `--timeout 900` for `Core tests` in all three parts. Findings F3, F5 and F7 of the report. F4, F6 and F8 stay listed
- Check: as above. Commit, push (approval 7), then approvals 8 to 10 on that commit, and the comparison with the yardstick once more

## Sessions

Session 1: phases 1-2 · Session 2: phases 3-4 · Session 3: Verify · Session 4: phase 5 — each ends with a handoff note

## Acceptance

- A1 (asked 1): in the split run every job named `windows*` took 25 minutes or less, and the last job of the run ended under 30 minutes after the start, with no other run of this branch beside it — `python W/evidence/windows_run.py <baseline> <split>`
- A2 (asked 2): the split run has the tests of the old layout on the same code, none gone, new, newly skipped or newly red but as phase 4 allows, and every step of the old job ran — the same command, `Data runs agree` in it
- A3 (asked 2): from now on a step in no part or in two, a trait, a floor or a limit that changed turns a test red — test `test_windows_parts.py`
- A4 (asked 3): gates 20 and 13 are started in the same second on one commit, and each command ends with the result of its own run — the two outputs name two runs, `rest=true` with its two steps found and `scenes=true` within its budgets
- A5 (asked 3): two dispatches started together each wait for their own run; a dispatch without an id in its answer exits 2 — test `test_ci_wait.py`

## Gates

- Tool tests of the changed files: the check of the phases, with `test_windows_parts` — budget 120 s
- Scripts 2, 3 and 12: `bash -c 'git ls-files "src/*.csproj" | LC_ALL=C sort | diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` — budget 10 s
- Push run (5, 15, 16): `tools/ci-wait.sh --event push '@{u}'` — budget 1800 s
- Windows suite: `python docs/dforge/work/2026-12-27-0834-windows-suite-time/evidence/windows_run.py <baseline> <split>` — budget 60 s
  the split run is that of the last commit that changes more than documents; green also with a finding that the Log names by phase 4's rule
- Rest of the suite (20): `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true` — budget 1800 s
- Scene budgets (13): `python tools/gates/scene_budgets.py` — budget 720 s
  both are started in the same second (A4), after the Windows suite has ended, so that they take no runner from it
- On CI: gates 5, 15 and 16 by the push run, gate 20 by the rest of the suite, on the last pushed head
- Known: 15 red tests in `windows (core)` and `windows (solution)`, so `ci-dispatch.sh windows=true` exits 1; the one test that `tool_check.sh` names, on this PC; gate 1 while `master` is ahead; gates 4, 6 and 14, which need a nightly of the branch, are the owner's at the landing, as for part 12. When other projects hold the account's 20 runners, a run waits in GitHub's queue, and its end says nothing about the split: `windows_run.py` prints each job's start

## Log

- 2026-12-27 · Built from 0ddf9ebc9. The branch has the name the plan and its approvals give it, not `dforge/<piece>`; it carries the commits of part 12, whose plan is open on `feat/remote-net`.
- 2026-12-27 · Owner's files: everything untracked under `.superpowers/run/` when the run began: the `ci-capture-20261227-*` folders, `core-native.journal`, `plan-before.md`, `tc.txt`, `tool-check/*.txt`, `try-shape.txt`, `windows-run/51992173615` and `windows-run/52000457812`, `wr.txt`. They are never committed. `tool_check.sh` writes its outputs into `tool-check/` by the plan's own command.
- 2026-12-27 · phase 1 · The inputs' condition of `portable`: a `captures` dispatch with `windows` no longer brings the portable suite either; `windows` with `rest` or `corpus`, and `macos` or `aot` with anything, bring it as before. The input's description says so.
- 2026-12-27 · phase 1 · A refused dispatch exits 2 now, not 1, because a refusal is a dispatch without an id in its answer; `scene_budgets.py` and `ci-capture.sh` treat both alike.
- 2026-12-27 · phase 1 · Seen on this PC alone and red on 0ddf9ebc9 with the same causes: 6 tests of `test_ci_capture.py` and 3 of `CiCaptureDispatchTests`, which compare Windows paths with those of Git Bash. The push run holds them.
- 2026-12-27 · phase 1 · The mark is set before the push run and the yardstick's dispatch, because nothing is committed between a push and its dispatch (D10); `baseline.txt` comes with phase 2's commit.
- 2026-12-27 · phase 1 · Push 1 of 4 went out with the plan's commit d7dbb6c26 alone: the phase's commit had failed and the push was started beside it. Its run proves nothing and is cancelled by the next push. So phases 1, 3 and 4 take the three that are left, and Verify has none in reserve (D10).
- 2026-12-27 · phase 1 · Push 2 of 4 was 6137e5081. Its push run 52044478681 took 9 minutes and was red in `tools` alone, by one test, `test_a11_every_value_the_validation_accepts_reaches_the_dispatch`, which still read the old call; mended in the commit after it, for push 3 to prove. On this PC one of its 18 cases stays red, as on 0ddf9ebc9: Windows changes the quotes of that argument.
- 2026-12-27 · phase 1 · Approval 3 is used: run 52045561627 on 6137e5081, the job `windows` alone. The red test above touches nothing that it runs. GitHub gave the id, and it could be read at once, so D9 stands as it is.
- 2026-12-27 · phase 2 · `--program` refuses a filter text too: with one, the acceptance program may be left out, and no part needs it. The stub programs end in `.exe` on Windows now, so `test_core_runs_both_assemblies` passes on this PC as well.
- 2026-12-27 · session 2 · The start prompt names the same files under `.superpowers/run/` as the owner's as the line above; `git status` shows nothing else uncommitted.
- 2026-12-27 · phase 3 · The native data part has no step `Restore` or `Build`: it builds only what it publishes. So its servers start on `matrix.part == 'aot'` where the other part asks for a green build; with both publishes red they would start for nothing, as they did in the one job.
- 2026-12-27 · phase 3 · `Data runs agree` starts `python3`, not `python`: it runs on Linux now. Its arguments are the old ones.
- 2026-12-27 · phase 3 · Pins that changed with the shape: the data steps are looked for in `windows-data`; "after the three suites" became "beside them, under the same condition"; `Data runs agree` left the order of the data steps for `windows-agree`; the conditions of the two publishes and of the servers' start are the new ones. Whole commands, floors, traits and limits are held by `test_windows_parts.py`, which asks more than the old pins did.
- 2026-12-27 · phase 3 · Three test helpers that work out which jobs run did not know `needs`, so they had `windows-agree` run in a push: those of `test_nightly_sweep.py`, `test_remote_ci_scope.py` (it uses the first one now) and `test_verification_speed_qa_acceptance.py`. They skip a job whose needed job is skipped, as GitHub does. No expected value changed but the job list of `windows=true`.
- 2026-12-27 · phase 3 · `evidence/break_parts.py` breaks copies of `ci.yml` in the six ways and in two more, a program in two parts and a limit raised: red each time, green for the whole.
- 2026-12-27 · phase 3 · Every tool test that reads `ci.yml` or `test.sh` ran on this PC, beyond the check. What stays red there is of this PC, where a nested test run starts WSL's bash, or timed out (`CiCaptureRefusalTests`, `RatchetHeldAcceptance`); no message names a Windows job. The push run holds them.
- 2026-12-27 · phase 3 · Push 3 of 4 was 0006bbc14. One push is left, phase 4's.
- 2026-12-27 · phase 4 · The push run 52047099350 on 0006bbc14 is green, the mend of cd4061f49 with it. First use of approval 4: run 52048058676 on the same commit.
- 2026-12-27 · phase 4 · The split run 52048058676 against the yardstick 52045561627, both on the same `src`, `tests` and `samples`: 20.2 minutes from its start to its last job, where the yardstick's one job took over an hour; the longest part is `windows (solution)`, 20.1. Every program has the same tests as before, none gone, new or skipped, every step ran, `Data runs agree` in it. D11 does not apply: `solution` is under 23 minutes. The one finding is the next line.
- 2026-12-27 · phase 4 · Newly red: `WindowsProcessLauncherTests.A_child_started_meanwhile_does_not_hold_a_launched_processs_output_open`, green in the yardstick and in two older runs. What it asserts had passed; deleting its temporary folder in `Dispose`, right after it killed up to 200 children that run there, failed with a sharing violation. Who held the folder is not known: 119 rounds of the same start and kill on this PC, with 4 to 10 children, never failed once. It is the test's own cleanup, which the split does not touch. Mended there: the delete is tried again for at most 10 s, and a folder that stays held is red as before. No assertion and no limit of the test changed. On this PC the test cannot run under `tools/dq/dq`, whose cap of 64 processes it passes; the next split run holds it.
- 2026-12-27 · phase 4 · The comparison is kept in `evidence/split-run-1.txt`. The mended test changes a file of `tests`, so the next split run is compared with the yardstick by one finding more, "the runs are of different code: tests/Darkraise.Win32UI.Tests/Git/WindowsProcessLauncherTests.cs": expected, and named here. The first split run proves ask 2 on the very same code.
- 2026-12-27 · phase 4 · The mark is set before push 4 of 4 and the second use of approval 4, because nothing is committed between them (D10). No push is left after it.
- 2026-12-27 · phase 4 · Push 4 of 4 was a1f955575; its push run is green. Second use of approval 4: run 52053393443 on the same commit, 21.2 minutes from its start to its last job, no job over 21.2. Against the yardstick it has the one finding that the line above names, the mended test's file; that test is green in it. Kept in `evidence/split-run-2.txt`.
- 2026-12-27 · phase 4 · This line, the one above and `evidence/split-run-2.txt` are not committed: no push is left, and `ci-dispatch.sh` refuses a head that is not pushed, so gates 20 and 13 have to be dispatched on a1f955575 before anything is committed.
- 2026-12-27 · Verify · The start prompt names the same files under `.superpowers/run/` as the owner's as the second line of this Log; nothing else was uncommitted but what the two lines above say.
- 2026-12-27 · Verify · First use of approvals 5 and 6, started side by side: GitHub made both runs at 04:18:08Z on a1f955575, 52055772767 (`rest=true`) and 52055773844 (`scenes=true`). Each command ended with its own run, both green: A4.
- 2026-12-27 · Verify · The Windows suite's gate exits 1 by the one finding that phase 4 names, the mended test's file, and by nothing else.
- 2026-12-27 · Verify · Finding F2, confirmed Medium and mended: the tests' helper `dispatches()` took an input without `inputs[…]` for a right one, so they asked less than the old ones. It marks such a field now; seen on a copy of `ci-dispatch.sh` that leaves the brackets out. No expected value changed.
- 2026-12-27 · Verify · Owner choice 1 (leave both time limits as approved): shall a core program that hangs be ended before its job is, finding F1? — because each mend changes D3 or D4, a shorter limit could turn a slow run red, and no push is left to prove it; not `--timeout 900` for `Core tests` now, nor a longer job limit; affects no asked item, `deferred.md` 3
- 2026-12-27 · phase 5 · The owner, on the report: "Yes to item 3: `--timeout 900` for the step `Core tests` in all three parts, with its pin", "Fix F3 (wait for the killed children in the one test that starts them, not after every test of the class; the comment claims no cause that nobody found), F5 and F7 too", "Leave F4, F6 and F8 listed", "The branch is kept: merge nothing". This changes D3 for that one limit, which goes down; no limit goes up. The report and the items are brought up to date after the runs, with no further push.
- 2026-12-27 · phase 5 · Item 3: the pin was red first, "900" against the 3600 of `ci.yml`, then green; `break_parts.py` as before. Git Bash's `timeout` ends a Windows program with 124 on this PC, which is what `test.sh` answers with `TIMED OUT after`.
- 2026-12-27 · phase 5 · F3: after the kill the test reads each child's output to its end, which comes only when the last process that writes to it has ended, the shell and the sleep below the git too; at most 30 s, then it is red. `Dispose` is the one of before a1f955575. The race of run 52048058676 cannot be brought about, so the wait was seen red instead: with a kill that ends the git alone, the test was red after 30 s in that read. Green 15 times of 15, and the class with it. Both on this PC with at most 8 children, a change that was not kept, because `tools/dq/dq` allows 64 processes; the Windows run holds it with 200.
- 2026-12-27 · phase 5 · F5: with a fault planted in `test_core_runs_both_assemblies` the old `tool_check.sh` exits 0 and the new one 1. From here on it names one test, and the Gates say so. F7 is a line of a guide, with no test.
- 2026-12-27 · phase 5 · dforge:judge-opus read the diff before the push: every mend is sound, two Low lines of documents, one mended here and one that comes with the report. The mark is set before the push, because nothing is committed between it and the dispatches (D10).
- 2026-12-27 · phase 5 · The push of d492d624c: push run 52058283777 green in 8.4 minutes. Approval 8: run 52059199524, 19.2 minutes, no job over 18.9, the same tests as the yardstick; kept in `evidence/split-run-3.txt`. The launcher test is green in it with up to 200 children. After it approvals 9 and 10 side by side: runs 52061249509 and 52061249742.
- 2026-12-27 · phase 5 · Two tests are newly red in run 52059199524, `ConnectionPoolTests.Disposal_awaits_background_closes(path: "reset then close")` and `WorkerProcessTests.A_process_that_does_not_answer_in_time_…`. Neither is mended, for no push is left and the owner asked for no such mend, and neither was red in an old run, so by phase 4's rule the gate is failed: `deferred.md` 5, with what is known of each.
