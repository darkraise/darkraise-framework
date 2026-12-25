# Remote: a push run far below 30 minutes, and a local check below one

**Panel:** requirements, design, feasibility, verification by judge-fable; judge judge-opus; 13 confirmed and fixed, 0 refuted; its second look: 4 more fixed; the owner's additions: 4 more fixed
**Approved:** 2026-12-25, by the owner, with both steps under Approvals and the answers under "Decisions for the owner"; the pushes of this branch came with it (Approvals 3)
**Branch:** feat/remote-ci-time
**From:** feat/remote-forwarding at aba2910e4
**Closed:** -
**Lands by:** keep

## Asked

1. A full push run of a `feat/remote*` branch ends within 30 minutes, measured from the push to the last job, also when a runner is slow. (Added: 15 is
   the aim, 30 the hard limit.)
2. Nothing that a run proves today is lost: what moves to the nightly run or runs only when its files change is named with its reason.
3. The checks a build phase runs on this PC take a minute at most and the module's own suite as little as possible, with the times before and after.
4. Standing rule: nobody waits more than 30 minutes for CI. A run that takes longer is cancelled and what makes it slow is fixed first; development never
   stands still for CI or for a long shell command.
5. The first phase saves the most minutes. Part 6 was not pushed: the first fast run proves it too.
6. (With the approval) Low 9 of part 6: the steps of `framework-aot` may take 17 minutes and the job 15, so a hang after a slow build loses the journal. Mended by shorter
   steps, not by a longer job.

## What reading the code found

- **`Nightly` is the main cause.** One takes about 62 runner hours (one 61-minute campaign per fuzz target, `max-parallel: 20`), which is every runner of the
  account for hours. It held 76 %, 70 % and 73 % of the runner time in this repository during the three runs of 142 to 214 minutes. Of 36 push runs since
  2026-12-20, 11 would have missed 30 minutes even with 6 jobs of 12 minutes; `Nightly` held runners in 10 of those (`evidence/before-ci.txt`).
- The second cause is `darkpanel`'s workflow `Harness`: 91 % of the runners while run 51454996746 waited. Six jobs of 12 minutes would have ended after 23.
- Run 51454996746: 25 jobs, 11,959 s, 49 minutes. The 11 `data-*` jobs took 5,114 s, `serving-memory` 1,285 s (up to 2,051 s in other runs).
- Outside its folders nothing in `src` uses the Remote module, and it uses only `Darkraise.Logging`. So a change to it cannot change data, imaging or web tests.
- `portable-tests.yml` has an input `only` (`corpus`, `aot`) that picks jobs. Two more values do what is needed here.
- `publish.yml` runs every portable job on each push to `master`, `serving-memory` and the data tests too. Gate 13 dispatches its own scenes run.
- The tool tests: 34 of 109 files are about other areas and read no workflow; they hold 1,159 of 1,966 test seconds (`evidence/tool-tests-split.md`).
- On this PC the build is the wait, 244 s in the median. One small project with the module and its tests built in 31 s; its tests take 14 s
  (`evidence/before-local.md`).
- Left from before: `data-selection`, `tools` and `framework-aot` ran close to their limits (reports of parts 2 to 4 and 7). The SFTP part split the framework
  job, part 6 splits its native half.
- Not tried: how long the two native halves and `test-remote` take on a runner; phase 2's push tries it. Which of the tool tests run on Windows; phase 2 tries it.

## Design decisions

- D1: `Nightly` runs 8 campaigns at a time, and one `Nightly` at a time; others wait (`queue: max`, so none cancels another). The same campaigns run, over about 10
  hours, not 4 to 7. It is a commit of its own, because GitHub takes the schedule from `master`.
- D2: A push to `feat/remote*` runs `only: remote`, 8 jobs: `tools` (75 files), `test-remote`, `framework-jit`, `framework-aot` twice, `framework-agree`, `aot-app`
  and `remote`. Limits: `remote` 20 minutes as today, `framework-agree` 5, the others 15.
- D3: `test-remote` is a new job: the xUnit namespaces `Remote`, `Aot`, `Portability`, `Benchmarks`, `Imaging.Tests.Fuzzing` and `Imaging.Tests.Architecture`, and the guards
  in the root. A tool test fails when an xUnit file that names `Darkraise.Remote` is outside it.
- D4: Everything else is `only: rest`, by a dispatch `rest=true`. New gate 20, "Rest of the suite", asks for it: command `tools/ci-dispatch.sh --expect-step "Data runs
  agree" --expect-step "Webview tests (JIT)" rest=true`, green on exit 0, budget 1800 s, for a branch named `feat/remote*`, on the head that lands. Gates 15 and 16 say
  which part the push run holds and that gate 20 holds the rest.
- D5: Other branches keep today's push run. A job that chooses by changed files was refused: it needs a runner first, so every run would queue twice.
- D6: `tools/ci-wait.sh --event push` cancels the run of a `feat/remote*` branch 30 minutes after the push and prints each job's wait and run time. `CLAUDE.md` gets the
  rule: push, go on working, wait only in the background. Dispatches that are long by nature (fuzz, corpus) are started and read later.
- D7: `tests/Darkraise.Remote.Dev` compiles the module, its test support and its tests into one program named `darkraise-core-tests`, against a built `Darkraise.dll`.
  `tools/remote-check.sh` builds and runs it. When that DLL is missing or older than a source outside the module, it builds it first and says that this run is a long one.
- D8: `dq`, `gate.ps1` and `job.cs` move from a temp folder into `tools/dq/`. Still one build at a time on the whole PC, with the lock beside the slots of `~/bin/dotnet`, on
  eight processors below normal priority. Two looks one second apart replace the fixed 12 s. On Linux the memory cap stands in for it.
- The guards need the big build, so they run in the push run (`test-remote`), not in a phase's check.
- Out of scope: changes in `darkpanel`; two campaigns on one runner, and leaving out targets whose code has not changed (`deferred.md`).
- The pushes: the owner's word of 2026-12-25 for this plan is "you may push that branch yourself with `ALLOW_PUSH=1 git push`, so they are no stops. This is my word for this branch
  alone; `master`, tags and every other branch stay closed." For this one branch it stands above dforge's rule that an auto run never pushes.
- D9: `framework-aot`: the publish step may take 8 minutes (today 11) and the test step 4 (today 6), which leaves 3 of the job's 15 for the setup and the upload of the journal.
  A tool test holds that sum. The whole suite took 417 s and 102 s in one job, so the tests fit; a half of the
  publish compiles the shared code too, so phase 5 reads that step by itself: 1.6 times its time must stay under 8 minutes, or the build is made faster or split again.
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`. Part 6 is committed, with its report.

**What leaves the push run of a `feat/remote*` branch, and why nothing is lost** (`master`: `publish.yml` runs every portable job at each push there; so nothing has to move to the nightly run)

| Today's job | Runs from now on | Reason |
|---|---|---|
| 11 `data-*` jobs | gate 20, `master` | the data module does not use Remote |
| `test (1/4)` to `(4/4)` | the Remote part in `test-remote` at every push; whole in gate 20 and on `master` | the others test imaging, data and games |
| `webview` | gate 20, `master` | the web renderer does not use Remote |
| `framework-coverage` | gate 20, `master` | it proves that the coverage tool works; the same tests run in `framework-jit` |
| 34 tool test files | gate 20, `master` | they test the tools of other areas |
| `serving-memory` | `master` | it measures the memory of image serving; alone it takes up to 34 minutes |
| `scenes` | gate 13's own dispatch before landing | it measures Win32UI frames |

## Decisions for the owner

1. How does the branch land after the report? — answered: `keep`.
2. May D1's commit go to `master` before the rest? — answered: not yet. `master` is the owner's to push, and they will be asked about it apart. The exact cherry-pick command
   goes into the report as open for the owner. Until then a `Nightly` may still take all 20 runners, and phase 5 reckons with it.
3. `serving-memory` only on `master`, after a Remote branch lands? — answered: yes.
4. What if the queue alone passes 10 minutes? — answered: change nothing in `darkpanel`. Measure how much of each run was queue and how much was work; the figures and a
   recommendation go into the report.
5. The 30-minute cancel for `feat/remote*` only? — answered: yes.

## Approvals

1. `gh workflow run ci.yml --ref feat/remote-ci-time -f rest=true`, twice: starts the rest of the suite on this branch; free, about 8,500 s of runner time each — approved
2. `tools/ci-wait.sh --event push '@{u}'`, as often as needed: at 30 minutes it cancels this branch's own push run, nothing else — approved
3. `ALLOW_PUSH=1 git push -u origin feat/remote-ci-time`, after phase 2, in phase 5 and after a repair in Verify, as often as needed: publishes this branch and starts its push run; never with force — approved

## Phases

### Phase 1: Free the runners (done)
Delivers: asked 1, 5 · Needs: none · Changes: `.github/workflows/nightly.yml`, `tools/tests/test_nightly_sweep.py` · about 10 KB to read
- Commit this folder as it was approved, with `git add -f`
- D1 with its test, as one commit
- Check: `timeout 60 python tools/tool-tests.py test_nightly_sweep.py test_sweep_green.py`
- No stop: write `git -C D:/Repositories/Personal/darkraise-framework cherry-pick <the commit's sha>` into the Log as `Open for the owner`, and go on. Verify puts it into the report

### Phase 2: The short push run (done)
Delivers: asked 1, 2, 5, 6 · Needs: none · Changes: `portable-tests.yml` with its header, `ci.yml` (`only`, the input `rest`, its concurrency group), `tools/tool-tests.py`, a new
`test_remote_ci_scope.py`, the tests that pin these lines · about 70 KB to read, in parts
- D2, D3, D9 and the jobs of D4
- Check: the tool tests that read `portable-tests.yml`, `ci.yml` or `nightly.yml` (found with `grep -l`, 20 or so), side by side in 60 s;
  `test_ci_scenes_ratchet_acceptance.py` (78 s) runs in the background, and `FrameworkTestsStepsTests` only on CI, because it starts `dotnet` past the queue
- Push (Approvals 3), write the run's link into the Log and go on with phases 3 and 4. Nobody waits for this run

### Phase 3: The 30-minute rule and the gates (done)
Delivers: asked 2, 4 · Needs: phase 2 · Changes: `tools/ci-wait.sh`, `test_ci_wait.py`, `docs/dforge/gates.md` (5, 15, 16, 20), `CLAUDE.md` (its CI part),
`test_data_gates_acceptance.py` (it counts 19 gates) and what else pins the gates · about 50 KB to read
- D6, tested with a stand-in for `gh`: a run in time, one whose queue is too long, one whose job is too long; the gates of D4
- Check: `timeout 60 python tools/tool-tests.py $(cd tools/tests && grep -lE "gates\.md|ci-wait" test_*.py | grep -v test_data_gates)`; `test_data_gates_acceptance.py` (65 s) runs in the
  background

### Phase 4: The local check (done)
Delivers: asked 3 · Needs: none · Changes: `tests/Darkraise.Remote.Dev`, `tools/remote-check.sh`, `tools/dq/`, `CLAUDE.md` · about 25 KB to read
- D7 and D8; then the slowest tests of the module from its journal: shorten waits that prove nothing, drop no test
- Write `evidence/after-local.md`: five runs, beside the times before
- Check: `tools/remote-check.sh`

### Phase 5: Read the first run, push the last (done)
Delivers: asked 1, 2, 5 · Needs: phases 2, 3, 4 · Changes: what the runs show to be slow or red · about 20 KB to read
- Read the push run with `tools/ci-wait.sh --event push '@{u}'`, which cancels it when it is over 30 minutes old, then start the rest (Approvals 1) and read it while other work goes on
- `evidence/job_times.py`, which holds the limits of D2, multiplies each measured time by 1.6, because the worst runner so far took 1.54 times the median. It fails when a job then passes its limit or the longest chain
  passes 25 minutes. What fails is made faster here
- A `Nightly` may still hold all 20 runners. `job_times.py` says how much of a run was queue and how much was work. A run that was late by its queue alone is not repaired:
  its figures, and whether a `Nightly` or `darkpanel` held the runners, are written down, and the last push below is its second try
- Write `evidence/after-ci.md`: wait and run time per job, queue and work per run, beside the times before, with a recommendation for the queue
- Check: `python docs/dforge/work/2026-12-25-2243-remote-ci-time/evidence/job_times.py <the push run>`; when "the run took more than 30 minutes" is its only problem, the queue made it late: that counts as
  passed here and goes into the report as the gap of A1
- Push the last head (Approvals 3) and go on. After it only this folder's files are committed; a repair in Verify is pushed again. Verify starts the rest a second time only once that push run is green. Should a later repair
  need a third start, its command goes into the report as open for the owner, because Approvals 1 says twice

## Sessions

Session 1: phase 1 · Session 2: phase 2 · Session 3: phases 3-5 · Session 4: Verify — each ends with a handoff note

## Acceptance

- A1 (asked 1, 5): the push runs, part 6 in them, are green and end within 30 minutes of the push, without their queue within 15 — `tools/ci-wait.sh --event push '@{u}'`. One that is late by its queue alone is a gap in the
  report, with its figures and the recommendation (question 4)
- A2 (asked 1): on a runner 1.6 times as slow no job passes its limit and the longest chain stays under 25 minutes — `job_times.py <the last push run>`
- A3 (asked 2): every job and tool test file of today is in `remote` or `rest`, or is `serving-memory` or `scenes`, and the files of `rest` are those of
  `evidence/tool-tests-split.md` — test `test_remote_ci_scope.py`
- A4 (asked 2): the dispatch `rest=true` on the last pushed head is green, no job over 15 minutes — `job_times.py <that run> --measured`
- A5 (asked 3): after a change to one file of the module, each of five runs of `tools/remote-check.sh` takes 60 s at most and their median 45 s at most (today 58 s with the wait),
  and it lists as many module tests as the whole host — `evidence/after-local.md`
- A6 (asked 4): a run that is too old is cancelled and its slow part named — test `test_ci_wait.py`
- A7 (asked 6): in `framework-aot` the limits of the steps and 3 minutes for the rest fit into the job's 15 — test `test_remote_ci_scope.py`

## Gates

- Scripts 1, 2, 3 and 12: `bash -c 'git merge-base --is-ancestor master HEAD && git ls-files "src/*.csproj" | LC_ALL=C sort | diff - tools/gates/src-projects.txt && python tools/gates/conformance_pending.py && python tools/gates/ratchet_held.py'` — budget 10 s
- Local check: `tools/remote-check.sh` — budget 60 s
- Push run: `tools/ci-wait.sh --event push '@{u}'` — budget 1800 s
- On CI: gates 5, 15 and 16 by that run, gate 20 by the dispatch of Approvals 1, both on the last pushed head
- Known: gate 14 is red from `master`'s own nightly (`fuzz (av1-frame)` failed on 2026-12-25); gates 4, 6, 10 and 13 belong to the landing of the Remote parts

## Log

- 2026-12-25 · Built from aba2910e4
- Owner's files: .superpowers/run/core-native.journal
- 2026-12-25 · phase 1 · Open for the owner: `git -C D:/Repositories/Personal/darkraise-framework cherry-pick abadea6cdef7da388951ab2ec1c17c9e5e14affc`
- 2026-12-25 · phase 1 · `queue: max` is in GitHub's reference (up to 100 waiting runs, not together with `cancel-in-progress: true`), so the group `nightly` uses it
- 2026-12-25 · phase 1 · `test_nightly_sweep.py` green here; `test_sweep_green.py` cannot start on Windows (it runs `python3` and a `gh` stub with a shebang) and was so before; the push run holds it
- 2026-12-25 · phase 2 · Built in 750ee455a: `only: remote` (8 jobs) and `only: rest`, `test-remote`, `tool-tests.py --part`, the limits of D9; `test_remote_ci_scope.py` was seen red first
- 2026-12-25 · phase 2 · Pins changed because the plan changes what they pin: the job conditions and limits, the concurrency group, the scenes condition, the Tool tests command. Four tests that evaluate conditions learned `startsWith(github.ref_name, …)`. The limits that went down are D9's, those of `aot-app` and `framework-jit` went from 12 to 15 by D2
- 2026-12-25 · phase 2 · `test-remote` selects 37,071 and 467 tests here; its floors are 33,000 and 400. By the times of run 51454996746 it needs about 11 minutes, at 1.6 more than its 15: phase 5 looks at it first
- 2026-12-25 · phase 2 · Check: 785 tests of 35 files, no failure that `evidence/tool-tests-windows-baseline.txt` lacks (this PC has no bash for a test's subprocess), run with `evidence/local_tool_tests.py`. It takes 91 s, not the plan's 60, in the background; the push run holds what is red here
- 2026-12-25 · phase 2 · `FrameworkTestsStepsTests` ran here whole before its rebuild tests were left out by name; they failed at the missing bash, so no `dotnet` started
- 2026-12-25 · phase 2 · Noticed: a `rest=true` dispatch beside `bench`, `fuzz`, `scenes`, `references`, `captures` or `webview` runs no rest and is not refused, as `webview` is not beside `bench`; the `--expect-step` of gate 20 catches it
- 2026-12-25 · phase 2 · Push run of b6680250d: https://github.com/darkraise/darkraise-framework/actions/runs/51814140947, made 16:24:45Z; its seven first jobs had runners within a minute, `framework-agree` follows them
- Owner's files: .superpowers/run/core-native.journal
- 2026-12-25 · phase 3 · Built: the limit in `tools/ci-wait.sh`, gate 20, the rule in `CLAUDE.md`. The limit needs `--event push` and a push run whose branch starts with `feat/remote`; a run that ended after more than 30 minutes unwatched is red too, so the verdict does not depend on who watched. Each of three breakages of the script turned its tests red; run 51454996746 read with it: 49.5 minutes, slow part the queue
- 2026-12-25 · phase 3 · Pins changed because D4 adds gate 20: the lists and counts of gates in four files, and the two tests that add up the budgets of the branch gates (at most 1,800 s). Gate 20 runs on `feat/remote*` alone, so those two hold it to 1,800 s by itself and the sum of all other gates to 1,800 s as before
- 2026-12-25 · phase 3 · Check: `test_ci_wait.py` 17 tests green here with Git's bash in place of WSL's; the 13 files that read the gates or the scripts have no new failure but what this PC cannot run (`test_start_gate_acceptance` needs `SIGKILL`; it was not in the baseline). The push run holds them
- 2026-12-25 · phase 5, read ahead · Push run 51814140947 of b6680250d: 10.7 minutes, no queue, 7 of 8 jobs green. `tools` is red by one cause: `test_a8_test_workflows_asserts_both_workflows` copies only `tools` and `.github`, and `test_workflows.py` now also reads `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` (`test_start_gate_acceptance` a16 fails through it). `test-remote` ran 10.7 minutes, 17.1 at 1.6 times, over its 15: it has to get faster
- Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 4 · Built: `tests/Darkraise.Remote.Dev`, `tools/remote-check.sh` with `tools/tests/test_remote_check.py`, `tools/dq/`. It compiles twice side by side, once for the program and once for the analyzers, because one build with both took 53 s. Five runs: 37 to 39 s (`evidence/after-local.md`)
- 2026-12-26 · phase 4 · D7 and D8 as planned but for this: the program takes the test framework as built DLLs too, not only `Darkraise.dll`; the compiled `job.cs`, the lock and the log of `dq` lie in `~/bin/.dotnet-queue`; the project is not in the solution, because it needs a built DLL first
- 2026-12-26 · phase 4 · What the local check does not see and the push run does: the architecture guards, the native build, what trimming says about the generated test registry, CA1822 in the tests' helpers. Planted faults showed the rest
- 2026-12-26 · phase 4 · `SftpServerProcessTests` is two classes now, so that its two tests, the longest of the module, run side by side; neither changed. The second test's id has a new class name
- Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 5 · `tools` red: `test_a8_test_workflows_asserts_both_workflows` copied two folders and `test_workflows.py` reads one file outside them; the test copies that file too now. It asks for no less: the copy gives the same results as the repository
- 2026-12-26 · phase 5 · `test-remote` was slow by one class: xUnit runs a class on one core, and `FuzzReplayTests` replays 34,776 inputs. It is four classes now, with a guard that every committed input is in one of them, and the two test programs run side by side. On four processors here 353 s became 192 s, with the same 37,071 tests and the guard. Three quarters of the replay ids have a new class name
- 2026-12-26 · phase 5 · The LFS step of `tools`, `test-remote` and `aot-app` took 56 to 108 s for 5,913 objects of 130 MB, so the requests were the wait: `lfs.concurrenttransfers` is 32 there, not git-lfs's 8
- 2026-12-26 · phase 5 · Push run of 93ab49f9c: https://github.com/darkraise/darkraise-framework/actions/runs/51821351703. The owner, during the run: do not wait for it, it stands in GitHub's queue behind other work of theirs, and this checkout is needed for another plan meanwhile. The watcher here was stopped and the run left alone; go on once it has finished
- 2026-12-26 · phase 5 · Left of phase 5: read run 51821351703 with `evidence/job_times.py` and make faster or mend what it shows; then start `rest=true` (Approvals 1, not used yet) and read it; write `evidence/after-ci.md`; push again only if something changed; mark the phase
- 2026-12-26 · phase 5 · Left of Verify: all of it, on the last pushed head: the review, the gates, A1 to A7, and the `rest=true` run of that head (a second start only if the head has changed since the first)
- 2026-12-26 · phase 5 · `tools/ci-wait.sh --event push` cancels a run that is unfinished 30 minutes after its push. So it is not started on 51821351703 before that run has finished; one that is late by its queue alone is the gap of A1, as the plan says
- Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · phase 5 · Taken up after a session that ended early: e3ad7d54d holds only its Log lines, the tree was clean. The owner started `rest=true` run 51825184464 on 93ab49f9c: one of the two uses of Approvals 1
- 2026-12-26 · phase 5 · Push run 51821351703: green, 30.9 minutes, 10.8 of them work and 20.2 queue. `rest=true` run 51825184464: green, 18 jobs, the longest 11.7 minutes, `job_times.py --measured` ok. But at 1.6 times the push run fails its check: `framework-aot (others)` 16.7 of 15 with its publish 12.2 of 8, `framework-aot (remote)` publish 8.5 of 8, `aot-app` 15.1 and `test-remote` 15.2 of 15. That is work, not queue, so it is repaired
- 2026-12-26 · phase 5 · The repair, timed on four processors here: `Darkraise.dll` compiles in 140 s as before, 94 s with `DOTNET_TieredPGO=0`, 55 s without analyzers, 47 s with both (one run each). The three native publishes take both, the builds of `test-remote`, `framework-jit` and `remote` the first alone. No check is lost: `framework-jit` and the job that builds the xUnit suites analyze the same sources in the same run, and a test holds that; ILC's own trim and AOT warnings still fail the publish. Only a dispatch with `aot=true` alone runs no analyzer now
- 2026-12-26 · phase 5 · The askpass helper's publish passed `PublishAot` to `Darkraise`, which compiled whole a second time (32 and 50 s on the runners): 36 s became 9 s here. The image's .NET is moved, not deleted (8 to 46 s). Tried and dropped: a native build without debug symbols saves nothing (290 s against 277 s)
- 2026-12-26 · phase 5 · Pin changed: `test_a10_the_default_publish_and_test_steps_are_unchanged` accepts exactly these two settings in the default AOT publish; they change how long it takes, not what it builds. Checked: the ten tool test files that read these jobs have no failure that the Windows baseline lacks
- 2026-12-26 · phase 5 · Push run 51832989613 of 3d658a7f8: https://github.com/darkraise/darkraise-framework/actions/runs/51832989613, green after 19.3 minutes, 7.0 work and 12.4 queue; `ci-wait.sh` exit 0, `job_times.py` ok (`evidence/after-ci.md`). The queue of 51821351703 was six imaging runs that held 17 to 19 of 20 runners; no `Nightly`, no `darkpanel`
- 2026-12-26 · phase 5 · Left of Verify: all of it. `rest=true` was green on 93ab49f9c, not on 3d658a7f8, so A4 needs the second and last use of Approvals 1, once no more repairs are expected
- Owner's files: .superpowers/run/core-native.journal
- 2026-12-26 · Verify · Review: four findings, all confirmed, F1 to F3 Medium and mended, F4 Low and listed in the report
- 2026-12-26 · Verify · F1: the local check compiled against a `Darkraise.dll` that held an old copy of the module, so a use of a type that is gone still compiled. It builds a library without the module now (`WithoutRemote`, folders of its own), and CS0436 is an error there. A class renamed with its uses left: five errors, exit 1; before, such a use bound to the old copy. After a changed file 39 s
- 2026-12-26 · Verify · F2: `test-remote` also runs the namespaces `Darkraise.Tests.Testing` and `Darkraise.Acceptance.Tests` (14 tests, 4 s), whose guards read every test file; a tool test holds it for what reads `tests/Darkraise.Core.Tests`. The pin on the step's namespaces changed because the step asks for more
- 2026-12-26 · Verify · F3: `job_times.py` is red when a job is not green or did not end; tried on run 51814140947 (exit 1), 51825184464 and 51832989613 (exit 0)
- 2026-12-26 · Verify · Script gate: gate 1 is red, `master` is 77 commits ahead since 2026-12-25 21:50 and was not in the base either; gates 2, 3 and 12 pass. No merge in a run: item 3 of `deferred.md`, as the part before did
- 2026-12-26 · Verify · The judge on the fixes: F1 to F3 gone, nothing new. Push run 51836581828 of 27169def4: https://github.com/darkraise/darkraise-framework/actions/runs/51836581828, green after 7.9 minutes, `ci-wait.sh` exit 0, `job_times.py` ok
- 2026-12-26 · Verify · `rest=true` run 51837600074 of 27169def4, the second and last use of Approvals 1: https://github.com/darkraise/darkraise-framework/actions/runs/51837600074, green, 18 jobs, the longest 10.9 minutes, `job_times.py --measured` ok
- 2026-12-26 · Verify · The publish of `framework-aot (others)` took 300 s, at 1.6 times exactly its 8 minutes: it passes with nothing to spare, item 5
