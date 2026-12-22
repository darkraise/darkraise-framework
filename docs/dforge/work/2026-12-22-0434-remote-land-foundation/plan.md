# Remote part 1: land the finished foundation

**Asked:** 1. The module's architecture, shared contracts and guard rules, as built, on today's `master` 2. The SSH test servers in CI, the shape of the behaviour suite and the Remote gates, as built, on today's `master`
**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 1 of 12
**Panel:** requirements, design, feasibility, verification, risk (dforge:judge-fable); judge dforge:judge-opus; 12 confirmed and fixed, 0 refuted
**Approved:** 2026-12-22
**Branch:** feat/remote-rm0
**Closed:** -

## What reading the code found

- Both asks are built and reviewed on `auto/remote-test-servers` (`babac2599`): 52 commits on `5e166392d`, no merge
  among them, 151 files added and some twenty changed. Their old plans are `docs/dforge/plans/2026-12-07-remote-module.md` and
  `docs/dforge/plans/2026-12-09-remote-test-servers.md`; no `src` project is added.
- `master`'s history was rewritten (commit messages only). `5e166392d` has the twin `38788a539` with the same tree. A
  rehearsal of `git replay` onto it gave the same 52 commits with an identical final tree, in under a second, and the
  old base was no longer reachable.
- Merging `origin/master` (`db408f9eb`) into the replayed commits conflicts in 11 files: `ci.yml`, `portable-tests.yml`,
  `CLAUDE.md`, `gates.md`, one register row, `CheckRegistry.cs`, the AOT README and four Python tests. The four data
  guard files the branch edits did not change on `master`.
- `master` split the one Linux job into some twenty. The Remote steps sat between `Build` and `Test` of a job that is
  gone. `aot-framework` took 678 to 882 of its 900 seconds in six green push runs.
- Gates 11 to 18 are taken on `master`, and every gate there now carries `Tier`, `Budget` and often `Paths` and `CI`.
- Acceptance files left `tests/Darkraise.Tests` for `tests/Darkraise.Acceptance.Tests`, which sees the first one's
  internals.
- Epic 1's acceptance test `a9_only_the_four_scanner_files_of_the_data_guards_changed_on_this_branch` compares
  `Data/Guards` with the merge base of `master`. Once on `master` it would fail every data branch that adds a guard
  test.

## Design decisions

- D1: Replay with `git replay --onto 38788a539`, then one merge of `origin/master`. A merge from the old base would
  bring some 5,700 old commits back; a squash would lose 52 reviewed commits.
- D2: The branch is `feat/remote-rm0`, a new name, so no force push touches `origin/feat/remote`. The old branches stay
  untouched until the part has landed.
- D3: In the merge commit, seven files take `master`'s side whole: the two workflows, `gates.md`, `test_workflows.py`,
  `test_gates_manifest.py`, `test_data_gates_acceptance.py` and `test_testing_framework_acceptance.py`. Phases 3 and 4
  put the Remote parts back as commits of their own, so each can be read. Until then some Remote tool tests are red.
- D4: "Remote review" becomes gate 19, with `Evidence: review`, `Tier: branch` and `Budget: 1s` as gates 7 to 9 have
  theirs, and `Paths` naming the two Remote folders. The Remote clauses of gates 2, 4, 5, 7 and 8 go into `master`'s wording, and the preamble's "gates (7, 8 and 9)" gains 19. No gate is renumbered.
- D5: The Remote steps get one job, `remote`, on `ubuntu-24.04`, bounded at 15 minutes, with
  `if: ${{ inputs.remote && inputs.only == '' }}`. It builds and publishes `darkraise-core-tests` itself, before the
  servers start, as the data jobs do. `aot-framework` has no room, and artifacts between jobs would add a second way to
  fail. The step names, ids, artifact names and suites of the old plan's contract C6 stay.
- D6: The other programmes' framework steps change in three ways only: `--not-trait Category=RemoteServer`, the raised
  floor, and the `platform:` line the test servers spec asks for (§3.8). The server-less Remote tests stay in them, so
  that a change on any branch that breaks them shows there; A6 limits what they cost. The new job's own steps are called
  `Build the Remote tests`, `Publish the Remote tests` and `Rebuild the Remote reports from their journals`, because
  `test_push_run_split.py` allows one job for each of `aot-framework`'s names.
- D7: Floors: `--minimum-expected-checks` 226 becomes 228 (two `Remote` checks; `AotWorkflowTests` holds it to the
  registry's count). `--minimum-expected-tests` 5821 becomes
  5821 plus the Remote tests without a server, 94 when last counted; phase 4 counts them again from `--list-tests json`.
  `test_a20_the_minimum_is_the_recorded_slice_count` reads the number from row 5 of
  `docs/dforge/registers/2026-11-30-testing-framework.md` ("framework-host minimum is …"), so the row changes with it.
- D8: `a9_…` is deleted, not repaired: it held for its own branch and passed there. The data guards' own tests hold
  what matters from now on.
- D9: A22's skip in `test_remote_test_servers_qa_acceptance.py` keys on a client command that starts with `ssh `, not on
  its exact options (a Minor of the last review, in lines phase 5 edits anyway).
- Out of scope: any type or behaviour under `src/Darkraise/Remote`; running the servers in `publish.yml`, on Windows or
  on macOS (part 3); the last review's other two Minors: the probe goes in part 3, and the partial image archive case
  needs a file the runner cannot delete.
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`. No container, Docker or WSL on this host. `python`, not `python3`, here.
  `docs/dforge` needs `git add -f`. `master` and tags are never pushed.

## Decisions for the owner

1. Land this foundation on `master` before part 2 starts? — recommended: yes, once its report is clean, because your rule
   is to merge finished work before a new branch, and the gap to `master` grows daily. It replaces the open 5.x choice
   between keeping the branch and merging it into `feat/remote`. **Owner, 2026-12-22: yes, once its report is clean.**
2. Push `feat/remote-rm0` for CI during Verify, with one push per correction, and dispatch the Windows, arm64 and macOS
   legs once on it? — recommended: yes; pushing is the standing exception for `feat/**`, the servers can only run there,
   and the dispatch keeps an untried step from first running on `master`. **Owner, 2026-12-22: yes.**
3. Delete the old-history branches once this has landed (`auto/remote-test-servers`, `feat/remote` and `origin/feat/remote`)?
   — recommended: yes, and keep `feat/remote-spike` until part 2 has read its code. **Owner, 2026-12-22: yes, as
   recommended.** Five of the spike's commits (`1ebf71ea6..527fd7471`) are on this machine only.

## Phases

### Phase 1: Replay onto the new history (done)
Delivers: asked 1, 2 · Changes: branch `feat/remote-rm0`, no file · about 1 KB to read
- Take the new head from `git replay --ref-action=print --onto 38788a539 5e166392d..auto/remote-test-servers` (third
  word of its line) and `git switch -c feat/remote-rm0 <new head>`. The two uncommitted entries (`.superpowers/` and one
  deleted fuzz seed that `master` no longer has) are the owner's and come along.
- Write this plan's `**Branch:**` line and, in the Log, the commit the branch was made from.
- Check: `git diff --stat auto/remote-test-servers feat/remote-rm0` is empty before the plan is edited;
  `git merge-base --is-ancestor 5e166392d HEAD` exits 1; `git rev-list --count 38788a539..HEAD` equals
  `git rev-list --count 5e166392d..auto/remote-test-servers`.

### Phase 2: Merge today's master (done)
Delivers: asked 1, 2 · Changes: the merge, `CheckRegistry.cs`, `tests/Darkraise.AotTests/README.md`, `CLAUDE.md`, the acceptance file's folder · about 70 KB to read
- `git fetch`, then merge `origin/master`. The seven files of D3 take its side whole. Keep both sides in
  `CheckRegistry.cs` and in `CLAUDE.md` (`master`'s text, plus the Remote commands, the module, the test entries, the
  worktree rule and the server tests gotcha); the AOT README's example says 228 (its 182 is
  stale); the testing-framework register row takes `master`'s.
- Move `tests/Darkraise.Tests/Remote/remote-module.acceptance.cs` to `tests/Darkraise.Acceptance.Tests/Remote/`. Its
  `Tests` assembly becomes the one of `RemoteGuardRules`, where the fixtures stay. Its path to itself follows the move;
  the folder it scans for the README sample does not, since `TerminalChannelSample.cs` stays. The project silences
  `DRREMOTE001`; `a9_…` goes (D8).
- Build `Darkraise.Acceptance.Tests` and `Darkraise.Core.Tests` in the background with a time limit: the first build
  after the merge is a full one.
- Check: `tools/test.sh --project core --no-build --timeout 300 'Darkraise.Tests.Remote|RemoteModuleAcceptanceTests'`
  passes with only the server rows skipped, and runs the moved file's tests: without the second name the script
  leaves the acceptance host out and says so. And
  `git diff --diff-filter=A --name-only 5e166392d auto/remote-test-servers | while read -r f; do [ -e "$f" ] || echo "$f"; done`
  names the moved acceptance file alone.

### Phase 3: The gates (done)
Delivers: asked 2 · Changes: `docs/dforge/gates.md`, `test_gates_manifest.py`, `test_data_gates_acceptance.py`, `test_remote_gates_acceptance.py` · about 60 KB to read
- First run this phase's check and phase 4's at the merge commit, where the files they read are `master`'s, and write
  the failures in the Log: that is the host's baseline for both.
- Put back the Remote preamble line and clauses, and gate 19 (D4), from
  `git diff 5e166392d auto/remote-test-servers -- docs/dforge/gates.md`. Gate 5's clause names the `remote` job.
- The manifest tests expect 19 gates, "Remote review" last, and leave the `remote ` prefix out as they do `data ` and
  `framework `.
- Say gate 19 where the text says gate 11: `src/Darkraise/Remote/README.md`, and in the two Remote specs a dated note.
- Check: `python -m unittest discover -s tools/tests -p "test_*gates*.py"` shows no failure outside the baseline.

### Phase 4: The remote job (done)
Delivers: asked 2 · Changes: `portable-tests.yml`, `ci.yml`, `test_workflows.py`, `test_testing_framework_acceptance.py`, `test_nightly_sweep.py`, `test_verification_speed_qa_acceptance.py`, the testing-framework register's row 5 · about 75 KB to read
- Tests first: rewrite the Remote tests of `test_workflows.py` for the `remote` job and see them fail.
- Write the job (D5): host steps as `webview` has them; build; publish; tools with their cache; servers with theirs;
  offers; client audit; both artifacts; the JIT run and the NativeAOT run, each with a minimum of 4 and the three
  servers required; `Remote runs agree`; reports rebuilt from journals; stop; summary.
- `test_nightly_sweep.py` gets `remote` in its `DEFAULTS`, false; the evaluator of
  `test_verification_speed_qa_acceptance.py` learns `startsWith(github.ref_name, …)` with a ref that is not a Remote one.
- `ci.yml` passes `remote: ${{ startsWith(github.ref_name, 'feat/remote') }}`. Add the input, the trait and the floors
  (D6, D7) in both workflows and in the tests that pin them.
- Check: `python -m unittest discover -s tools/tests -p "test_workflows.py"` and the same with
  `test_testing_framework_acceptance.py`, `test_nightly_sweep.py`, `test_push_run_split.py` and
  `test_remote_client_swap.py`, side by side, show no failure outside the baseline.
  `test_verification_speed_qa_acceptance.py` needs `yaml`, which this host lacks: the `tools` job proves it.

### Phase 5: The acceptance tests and the documents (done)
Delivers: asked 2 · Changes: `test_remote_test_servers_qa_acceptance.py`, `CLAUDE.md`, the test servers spec and note · about 55 KB to read
- Point A16, A17's workflow checks and A22 at the `remote` job (D9), and A18 at the manifest as it is now: 19 gates,
  "Remote review" as 19, `Evidence: review` and its `Tier`. Tests that read a recorded run keep the old job's
  name, since that is what ran.
- `CLAUDE.md`'s CI section describes the job; the sizes and floors are the counted ones. A dated note in the test
  servers spec's §3.7 says that the steps moved to a job of their own.
- Check: `python -m unittest discover -s tools/tests -p "test_remote_*.py"` passes but for
  `test_a1_up_exits_2_before_building_or_starting_when_a_rule_is_broken`, which fails on this CRLF checkout before the
  work too.

## Sessions

Session 1: phases 1-3 · Session 2: phases 4-5 · Session 3: Verify

## Acceptance

- A1 (asked 1): the contracts, guards and README sample pass on the merged tree — push-run jobs `test (1/4)` to
  `(4/4)`, `aot-framework` (JIT and NativeAOT, `Framework runs agree`) and `aot-app` with 228 checks — and the same tests on Windows, arm64 and
  macOS — gate 10's dispatch.
- A2 (asked 2): the three servers start in CI, are proved by key and by password, offer what
  `tools/remote/offers.json` records, and the client audit is clean — `remote` job, steps `Start remote servers`,
  `Remote offers`, `Remote client audit`.
- A3 (asked 2): the behaviour suite runs against all three on both hosts with equal counts of 4 or more and none
  skipped — `Remote tests (JIT)`, `Remote tests (linux-x64)`, `Remote runs agree`.
- A4 (asked 2): `gates.md` holds 19 gates, "Remote review" as 19 and the Remote clauses in 2, 4, 5, 7 and 8 — tests
  `test_gates_manifest`, `test_remote_gates_acceptance`.
- A5 (asked 1, 2): nothing was lost and nothing old came back — phase 1's `--is-ancestor` check and phase 2's file
  check, run again at the head.
- A6 (asked 1, 2): other branches do not pay for it — `test_remote_runs_only_on_remote_refs`, `publish.yml` passes no
  `remote`, and the server-less `Darkraise.Tests.Remote` tests take at most 10 s of summed test time in each of
  `core-tests.trx` and `core-tests-aot.trx` with `aot-framework` green; the report gives both times. Over the limit, the
  5 s wait of `remote-test-servers.acceptance.cs` is shortened, never tagged `Category=Timing`.

## Gates

- 1 Branch contains master: `git merge-base --is-ancestor origin/master HEAD` — budget 5 s (local `master` is behind it)
- 2 No new project: gate 2's command with `diff --strip-trailing-cr`, since this checkout has CRLF files — budget 5 s
- 3 Conformance pending: `GATES_BASE=origin/master python tools/gates/conformance_pending.py` — budget 30 s
- 12 Ratchet held: `GATES_BASE=origin/master python tools/gates/ratchet_held.py` — budget 5 s
- 14 Last sweep green: `python tools/gates/sweep_green.py` — budget 10 s
- 13 Scene budgets: `python tools/gates/scene_budgets.py`, after the push — budget 720 s
- 10 The legs a push does not run, once, after the push run is green and in the background: `tools/ci-dispatch.sh
  --expect-step "Framework tests (win-x64)" --expect-step "Framework tests (linux-arm64)" --expect-step "Framework tests
  (osx-arm64)" aot=true macos=true` — budget 2700 s; the job `portable / macos` must be `success` by its name too
- 8 Documentation and 19 Remote review: judged by the reviewer
- On CI: gates 5, 15 and 16, by the push run of `feat/remote-rm0` (`tools/ci-wait.sh --event push`, in the background
  with a limit of 45 minutes)
- Not called for: 4 and 6 (nightly), 7 (no parser), 9, 11, 17, 18
- Known: none on CI, the push run of `8cee944fa` and the nightly of `db408f9eb` are green. On this host: the baseline
  phase 3 writes in the Log, and the CRLF failure phase 5 names. The full core suite is not a local gate.

## Log

- 2026-12-22, planning: the replay and the merge were rehearsed with `git replay --ref-action=print` and
  `git merge-tree`; no branch moved.
- 2026-12-22, panel: findings in `evidence/panel-findings.md`; all twelve confirmed (F2 and F4 lowered to Medium), each
  fixed as the judge worded it; it asked for no further round.
- 2026-12-22, approval: the owner approved the plan and took the recommended answer to all three decisions.
  `origin/master` was still `db408f9eb`, and the replay, rehearsed again with the document commits, kept an identical
  tree.
- 2026-12-22, phase 1: `feat/remote-rm0` was made from `5ee7531d4`, the replay of `auto/remote-test-servers`
  (`4a257f368`) onto `38788a539`: 55 commits on each side, no difference between the two trees, the old base not
  reachable. The old branches were not touched.
- 2026-12-22 · Owner's files: `tests/assets/verification/fuzz/jpeg-decode/corpus/b6d2554ba060a9beebac12e585b1e5b3666879b4`,
  `.superpowers/run/core-native.journal`
- 2026-12-22, phase 2: merged `origin/master` at `db408f9eb`; the conflicts were the 11 files the plan names. The
  acceptance file's `a9_…` went with its `Git` helper, which nothing else used; its namespace stays, as the data files'
  did when they moved. `master` also lacks the deleted fuzz seed of the Owner's files line, so the merge records that
  deletion and the entry is no longer uncommitted; the run changed neither file.
- 2026-12-22, phase 2: `tools/test.sh` deletes and rewrites `.superpowers/run/core-native.journal`, which is the owner's
  here, and its folder cannot be set. So this run starts the three test executables itself, with the filters the script
  builds and the journal elsewhere. The check: `Darkraise.Tests` 53, `Darkraise.Acceptance.Tests` 35 and
  `darkraise-core-tests` 94 passed, none failed, the two server rows skipped.
- 2026-12-22, phase 3: the host's baseline for phases 3 and 4, taken at the merge commit `13ae56d14`, is
  `evidence/tool-test-baseline.txt`, one line per failure. Its causes are the host's: Python finds WSL's `bash`, there
  is no `yaml` module and no `SIGKILL`, a Linux binary does not start, and git refuses the folder's owner under the
  tests' clean environment. Only `test_remote_gates_acceptance.py` and `test_remote_client_swap.py` were red by D3.
- 2026-12-22, phase 3: the check shows no failure outside the baseline, and the Remote gates tests pass. A test was
  added that the preamble's list of review gates equals the gates with `Evidence: review`.
- 2026-12-22, phase 4: the floors, counted. `--list-tests json` of the merged tree's Debug host lists 7,906 tests: 96 under
  `Darkraise.Tests.Remote`, 94 of them without a server, none of them Timing or Webview; so 5821 becomes 5915. Without
  Timing, Webview and RemoteServer the host lists 6,850.
- 2026-12-22, phase 4: `CheckRegistryTests.The_module_checks_exist` pinned the registry at 226 and was red since the merge;
  it says 228 now, though the phase's list of files does not name it, because D7 raises that count.
- 2026-12-22, phase 4: the job's conditions name `steps.core-tests` (its own build) where the old steps named
  `steps.build`, and the stop step runs under `always()` alone, since `inputs.remote` is the job's own condition. The job
  fetches no LFS object, as `webview` does not. The old test that the core suite's Test step runs after a red Remote step
  went: the suite is in other jobs. The sweep test also holds that a sweep on a Remote ref runs its own leg alone.
- 2026-12-22, phase 4: the check shows no failure outside the baseline. With PyYAML in a temporary folder the tests that
  need it ran here too, before and after the change: no new failure in any test file that reads the workflows, and
  `test_verification_speed_qa_acceptance.py` reads the new `startsWith` expression. The new scripts were run under
  `bash -e` with a stub: a red test run keeps its exit code, and a journal without the `platform:` line fails the step.
- 2026-12-22, phase 4: A6 is close on this host. The 94 server-less tests sum to 9.8 s in Debug on a quiet machine, 5.0 s
  of it the one wait A6 names; Verify reads both times from CI.
- 2026-12-22, phase 5: this session's prompt names the same two Owner's files; the journal is unchanged (SHA-256
  `04d13961…`), and the fuzz seed still shows no change, as the merge records its deletion.
- 2026-12-22, phase 5: A16's "the Test step runs after a red Remote step" became "no job of `portable-tests.yml` needs the
  `remote` job", and its order after `Framework runs agree` became "after the servers' start", since both old subjects
  are in other jobs. The five framework steps are found over every job of both workflows, by job and name; a step that
  selects one category has a floor of its own and is left out. Five broken copies of the workflows were each caught.
- 2026-12-22, phase 5: the check, run with `tools/tool-tests.py`: the seven Remote files pass, A1 to A15 included, but for
  the CRLF failure the phase names. `test_gates_manifest.py` passes, and `test_workflows.py` fails where the baseline does.
- 2026-12-22, phase 5: `CLAUDE.md`'s suite size counts `darkraise-core-tests` as the old 6,660 did, without Timing, Webview
  and RemoteServer (6,850); the project's entry gives all 7,906.
- 2026-12-22, Verify: this session's prompt names the same two Owner's files; the journal is unchanged (SHA-256
  `04d13961…`) and the fuzz seed shows no change. A fetch found `origin/master` still at `db408f9eb`, which the head
  contains, so nothing was merged. The prompt forbids a push in the run: what needs one is an `on CI` row of the report.
- 2026-12-22, Verify: six reviewers (dforge:judge-fable) and one judge (dforge:judge-opus) read the diff. Of 24 findings
  the judge confirmed one as Medium, the design's sentence on the spike's verdicts, which said that Ed25519's emitted code
  had been read; it is corrected. The other 23 are Low, listed in `verify.md` and left. All are in
  `evidence/review-findings.md`.
- 2026-12-22, Verify: the report is `verify.md`. Every gate that runs here passes; gates 5, 10, 13, 15 and 16 and the CI half
  of A1 to A3 and A6 wait for the first push of `feat/remote-rm0`, so the plan stays open.
- 2026-12-22, Verify: the owner had the branch pushed (`60828a24f`). The push run 50968870593 is green in every job: A1's Linux
  half, A2 and A3 hold, and gates 5, 15 and 16. Gate 10's dispatch 50972132903 and gate 13's 50972137312 were started in the
  same moment, so both scripts refused to choose a run; each run was then followed by its number. Gate 13 is within its
  budgets. Gate 10 is red: its three native legs pass, but `portable / macos` failed in one WebP test over its 2 s wall clock
  (2,212 ms), in code this branch does not change. The dispatch was not repeated, because decision 2 allows one.
- 2026-12-22, Verify: A6's two times cannot be read from CI, which uploads neither report; measured here in Release under the
  JIT they are 8.8 to 9.0 s.
