# Remote part 1: land the finished foundation

**Asked:** 1. The module's architecture, shared contracts and guard rules, as built, on today's `master` 2. The SSH test servers in CI, the shape of the behaviour suite and the Remote gates, as built, on today's `master`
**Design:** docs/dforge/work/2026-12-22-0433-remote-module/design.md · part 1 of 12
**Panel:** -
**Approved:** -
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
  gone. Its last green run used 882 of `aot-framework`'s 900 seconds.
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
  theirs, and `Paths` naming the two Remote folders. The Remote clauses of gates 2, 4, 5, 7 and 8 go into `master`'s wording. No gate is renumbered.
- D5: The Remote steps get one job, `remote`, on `ubuntu-24.04`, bounded at 15 minutes, with
  `if: ${{ inputs.remote && inputs.only == '' }}`. It builds and publishes `darkraise-core-tests` itself, before the
  servers start, as the data jobs do. `aot-framework` has no room, and artifacts between jobs would add a second way to
  fail. The step names, ids, artifact names and suites of the old plan's contract C6 stay.
- D6: The other programmes' framework steps change in three ways only: `--not-trait Category=RemoteServer`, the raised
  floor, and the `platform:` line the test servers spec asks for (§3.8).
- D7: Floors: `--minimum-expected-checks` 182 becomes 184 (two `Remote` checks). `--minimum-expected-tests` 5821 becomes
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
   between keeping the branch and merging it into `feat/remote`.
2. Push `feat/remote-rm0` for CI during Verify, with one push per correction? — recommended: yes; it is the standing
   exception for `feat/**`, and the servers can only run there.
3. Delete the old-history branches once this has landed (`auto/remote-test-servers`, `feat/remote` and `origin/feat/remote`)?
   — recommended: yes, and keep `feat/remote-spike` until part 2 has read its code.

## Phases

### Phase 1: Replay onto the new history
Delivers: asked 1, 2 · Changes: branch `feat/remote-rm0`, no file · about 1 KB to read
- Take the new head from `git replay --ref-action=print --onto 38788a539 5e166392d..auto/remote-test-servers` (third
  word of its line) and `git switch -c feat/remote-rm0 <new head>`. The two uncommitted entries (`.superpowers/` and one
  deleted fuzz seed that `master` no longer has) are the owner's and come along.
- Write this plan's `**Branch:**` line and, in the Log, the commit the branch was made from.
- Check: `git diff --stat auto/remote-test-servers feat/remote-rm0` is empty before the plan is edited;
  `git merge-base --is-ancestor 5e166392d HEAD` exits 1; `git rev-list --count 38788a539..HEAD` equals
  `git rev-list --count 5e166392d..auto/remote-test-servers`.

### Phase 2: Merge today's master
Delivers: asked 1, 2 · Changes: the merge, `CheckRegistry.cs`, `tests/Darkraise.AotTests/README.md`, `CLAUDE.md`, the acceptance file's folder · about 40 KB to read
- `git fetch`, then merge `origin/master`. The seven files of D3 take its side whole. Keep both sides in
  `CheckRegistry.cs` and in `CLAUDE.md` (`master`'s text, plus the Remote commands, the module, the test entries, the
  worktree rule and the server tests gotcha); the README says 184; the testing-framework register row takes `master`'s.
- Move `tests/Darkraise.Tests/Remote/remote-module.acceptance.cs` to `tests/Darkraise.Acceptance.Tests/Remote/`. Its
  `Tests` assembly becomes the one of `RemoteGuardRules`, where the fixtures stay; its path to itself and the folder it
  scans for the README sample follow; the project silences `DRREMOTE001`; `a9_…` goes (D8).
- Build `Darkraise.Acceptance.Tests` and `Darkraise.Core.Tests` in the background with a time limit: the first build
  after the merge is a full one.
- Check: `tools/test.sh --project core --no-build --timeout 300 'Darkraise.Tests.Remote'` passes with only the server
  rows skipped, and
  `git diff --diff-filter=A --name-only 5e166392d auto/remote-test-servers | while read -r f; do [ -e "$f" ] || echo "$f"; done`
  names the moved acceptance file alone.

### Phase 3: The gates
Delivers: asked 2 · Changes: `docs/dforge/gates.md`, `test_gates_manifest.py`, `test_data_gates_acceptance.py`, `test_remote_gates_acceptance.py` · about 60 KB to read
- Put back the Remote preamble line and clauses, and gate 19 (D4), from
  `git diff 5e166392d auto/remote-test-servers -- docs/dforge/gates.md`. Gate 5's clause names the `remote` job.
- The manifest tests expect 19 gates, "Remote review" last, and leave the `remote ` prefix out as they do `data ` and
  `framework `.
- Say gate 19 where the text says gate 11: `src/Darkraise/Remote/README.md`, and in the two Remote specs a dated note.
- Check: `python -m unittest discover -s tools/tests -p "test_*gates*.py"` shows no failure that the same command does
  not show at `origin/master`.

### Phase 4: The remote job
Delivers: asked 2 · Changes: `portable-tests.yml`, `ci.yml`, `test_workflows.py`, `test_testing_framework_acceptance.py`, the testing-framework register's row 5 · about 70 KB to read
- Tests first: rewrite the Remote tests of `test_workflows.py` for the `remote` job and see them fail.
- Write the job (D5): host steps as `webview` has them; build; publish; tools with their cache; servers with theirs;
  offers; client audit; both artifacts; the JIT run and the NativeAOT run, each with a minimum of 4 and the three
  servers required; `Remote runs agree`; reports rebuilt from journals; stop; summary.
- `ci.yml` passes `remote: ${{ startsWith(github.ref_name, 'feat/remote') }}`. Add the input, the trait and the floors
  (D6, D7) in both workflows and in the tests that pin them.
- Check: `python -m unittest discover -s tools/tests -p "test_workflows.py"` and the same with
  `test_testing_framework_acceptance.py` and `test_remote_client_swap.py` show no failure beyond the POSIX-only ones
  they show at `origin/master`.

### Phase 5: The acceptance tests and the documents
Delivers: asked 2 · Changes: `test_remote_test_servers_qa_acceptance.py`, `CLAUDE.md`, the test servers spec and note · about 55 KB to read
- Point A16, A17's workflow checks and A22 at the `remote` job (D9). Tests that read a recorded run keep the old job's
  name, since that is what ran.
- `CLAUDE.md`'s CI section describes the job; the sizes and floors are the counted ones. A dated note in the test
  servers spec's §3.7 says that the steps moved to a job of their own.
- Check: `python -m unittest discover -s tools/tests -p "test_remote_*.py"` passes.

## Sessions

Session 1: phases 1-3 · Session 2: phases 4-5 · Session 3: Verify

## Acceptance

- A1 (asked 1): the contracts, guards and README sample pass on the merged tree — push-run jobs `test (1/4)` to
  `(4/4)`, `aot-framework` (JIT and NativeAOT, `Framework runs agree`) and `aot-app` with 184 checks.
- A2 (asked 2): the three servers start in CI, are proved by key and by password, offer what
  `tools/remote/offers.json` records, and the client audit is clean — `remote` job, steps `Start remote servers`,
  `Remote offers`, `Remote client audit`.
- A3 (asked 2): the behaviour suite runs against all three on both hosts with equal counts of 4 or more and none
  skipped — `Remote tests (JIT)`, `Remote tests (linux-x64)`, `Remote runs agree`.
- A4 (asked 2): `gates.md` holds 19 gates, "Remote review" as 19 and the Remote clauses in 2, 4, 5, 7 and 8 — tests
  `test_gates_manifest`, `test_remote_gates_acceptance`.
- A5 (asked 1, 2): nothing was lost and nothing old came back — phase 1's `--is-ancestor` check and phase 2's file
  check, run again at the head.
- A6 (asked 2): other branches do not pay for it — `test_remote_runs_only_on_remote_refs`, and `publish.yml` passes no
  `remote`.

## Gates

- 1 Branch contains master: `git merge-base --is-ancestor origin/master HEAD` — budget 5 s (local `master` is behind it)
- 2 No new project: gate 2's command with `diff --strip-trailing-cr`, since this checkout has CRLF files — budget 5 s
- 3 Conformance pending: `python tools/gates/conformance_pending.py` — budget 30 s
- 12 Ratchet held: `python tools/gates/ratchet_held.py` — budget 5 s
- 14 Last sweep green: `python tools/gates/sweep_green.py` — budget 10 s
- 13 Scene budgets: `python tools/gates/scene_budgets.py`, after the push — budget 720 s
- 8 Documentation and 19 Remote review: judged by the reviewer
- On CI: gates 5, 15 and 16, by the push run of `feat/remote-rm0` (`tools/ci-wait.sh --event push`, in the background
  with a limit of 45 minutes)
- Not called for: 4, 6 and 10 (nightly), 7 (no parser), 9, 11, 17, 18
- Known: none on CI, the push run of `8cee944fa` and the nightly of `db408f9eb` are green. On this host the tool tests
  have POSIX-only failures, and the full core suite is not a local gate.

## Log

- 2026-12-22, planning: the replay and the merge were rehearsed with `git replay --ref-action=print` and
  `git merge-tree`; no branch moved.
