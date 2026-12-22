# Review record: 2026-12-13-verification-speed

Plan: docs/dforge/plans/2026-12-13-verification-speed.md
Retained: 2026-12-14

Review depth: full (task-risk:5)
Acceptance QA: complete — 11 pass, 0 fail, 0 flaky, 0 cannot-test, 2 demo
final review lens security — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0
final review lens silent-failures — 0 Critical, 2 Important, 0 Minor; fixed 2, rejected 0
final review lens test-quality — 0 Critical, 5 Important, 0 Minor; fixed 3, rejected 2
final review lens code-quality — 0 Critical, 5 Important, 0 Minor; fixed 5, rejected 0; parts lang-bash=2,lang-csharp=0,lang-python=0,type-design=0,docs-comments=3
Test ratio: 4198 test / 1261 code lines (7a2d9af..6273c12)
Final review: clean (commits 7a2d9af..6273c12)

## Amendments

## A1 — Task 11
Reason: a whole-second Budget cannot be at most twice a sub-second measurement (gates 1 and 2).
Cost if wrong: a sub-second gate's budget is up to 1 s above twice its measurement.
### Old
````text
1. `gates.md`: per spec §4, each gate gets `Tier` and `Budget` (script gates at most twice the measurement; 5 `900s`; 13 `720s`; 14 per Task 10; 15 and 16 `900s`), `Paths` mirroring each `Applies:` path list (shell patterns, `*` crossing `/`, e.g. `src/Darkraise/*`), `CI: ci.yml` on 5, `CI: nightly.yml` on 4, 6, 10, `Evidence: review` on 7, 8, 9; add gates 14 (`python3 tools/gates/sweep_green.py`, Green `sweep: green`), 15 and 16 (Contracts commands, Green exit 0, `Evidence: exit`, Why naming the push run). Drop "and re-fuzz any target whose source paths changed" from the header; gate 4's Why says the nightly runs the campaigns and the push run keeps the replay rows. Gate 14's Why says it is deleted once the dforge verification-timing release checks sweep gates itself.
````
### New
````text
1. `gates.md`: per spec §4, each gate gets `Tier` and `Budget` (each gate with a `gate <n>: <seconds>s` line in the Task 1 record — 1, 2, 3, 11, 12 and 14 — gets `min(<spec value>, max(1, ceil(2 × <seconds>)))` whole seconds, the spec values being 1 `10s`, 2 `10s`, 3 `60s`, 11 `30s`, 12 `30s`, 14 `30s`; 5 `900s`; 13 `720s`; 15 and 16 `900s`), `Paths` mirroring each `Applies:` path list (shell patterns, `*` crossing `/`, e.g. `src/Darkraise/*`), `CI: ci.yml` on 5, `CI: nightly.yml` on 4, 6, 10, `Evidence: review` on 7, 8, 9; add gates 14 (`python3 tools/gates/sweep_green.py`, Green `sweep: green`), 15 and 16 (Contracts commands, Green exit 0, `Evidence: exit`, Why naming the push run). Drop "and re-fuzz any target whose source paths changed" from the header; gate 4's Why says the nightly runs the campaigns and the push run keeps the replay rows. Gate 14's Why says it is deleted once the dforge verification-timing release checks sweep gates itself.
````

## A2 — Header
Reason: the focused-build timing runs outside `tools/test.sh` and the Global Constraints require `-m:2` there.
Cost if wrong: focused-build seconds read slightly higher than a real `tools/test.sh` run, for both the before and the after number.
### Old
````text
- **Focused build timing:** a round's build seconds are `/usr/bin/time -f %e` around `timeout 900 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -v q -nologo <the BUILD_FLAGS tools/test.sh passes in that checkout>` followed by the same for `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` (the two builds a focused `tools/test.sh --project core` run makes), summed, under the memory cap; Task 1 and Task 12 both time this way.
````
### New
````text
- **Focused build timing:** a round's build seconds are `/usr/bin/time -f %e` around `timeout 900 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -m:2 -v q -nologo <the BUILD_FLAGS tools/test.sh passes in that checkout>` followed by the same for `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` (the two builds a focused `tools/test.sh --project core` run makes), summed, under the memory cap (`-m:2` per the Global Constraints, though `tools/test.sh` passes none); Task 1 and Task 12 both time this way.
````

## A3 — Header
Reason: Task 7's `--no-build` full-run test depends on an exception only Task 4's step states.
Cost if wrong: none; the exception is already in Task 4 Step 3.
### Old
````text
- **LFS check of a full core run:** `tools/test.sh` with core selected and no filter text runs `git lfs pull --include "<globs>"` (bounded by `timeout 600`), where `<globs>` is `python3 tools/lfs-include.py --gate commit`, then `python3 tools/lfs-pointers.py --gate commit`; on pointers it prints `core: LFS assets not fetched: <n> pointer files (first: <path>) — run git lfs pull --include "<globs>"` and exits 1 before any build.
````
### New
````text
- **LFS check of a full core run:** `tools/test.sh` with core selected, no filter text and no `--no-build` runs `git lfs pull --include "<globs>"` (bounded by `timeout 600`), where `<globs>` is `python3 tools/lfs-include.py --gate commit`, then `python3 tools/lfs-pointers.py --gate commit`; on pointers it prints `core: LFS assets not fetched: <n> pointer files (first: <path>) — run git lfs pull --include "<globs>"` and exits 1 before any build. A focused run (filter text) and a `--no-build` run skip the check.
````

## A4 — Task 10
Reason: before the merge the gate takes its bootstrap path and calls no `gh`, so a plain run does not time the real path.
Cost if wrong: gate 14's budget is a few seconds looser than a post-merge measurement would give.
### Old
````text
`tools/gates/sweep_green.py` per Contracts, with `gh run list --workflow nightly.yml --branch <b> [--event workflow_dispatch] --limit 20 --json databaseId,status,conclusion,createdAt,headSha,url`, each call bounded by `timeout=60`. Time it once against the real repository and append `gate 14: <seconds>s` to the Task 1 record (Task 11's budget).
````
### New
````text
`tools/gates/sweep_green.py` per Contracts, with `gh run list --workflow nightly.yml --branch <b> [--event workflow_dispatch] --limit 20 --json databaseId,status,conclusion,createdAt,headSha,url`, each call bounded by `timeout=60`. Time it against the real repository as the sum of `/usr/bin/time -f %e python3 tools/gates/sweep_green.py` (the bootstrap path, since `nightly.yml` is not on `master` yet) and twice the seconds of one `/usr/bin/time -f %e timeout 60 gh run list --workflow ci.yml --branch master --limit 20 --json databaseId,status,conclusion,createdAt,headSha,url` (the two queries the non-bootstrap path makes; `ci.yml` stands in because `nightly.yml` is not on the default branch), rounded up to a tenth of a second, and append it as `gate 14: <seconds>s` to the Task 1 record (Task 11's budget).
````

## A5 — Task 1
Reason: "end the lane" is ambiguous, cold first builds skew mode A, and a build-server shutdown ends servers other sessions share.
Cost if wrong: one extra untimed build per lane.
### Old
````text
In two scratch linked worktrees of this branch's `HEAD` (create with `git worktree add --detach` under `/var/tmp`, remove them at the end after `git status --short --ignored` shows nothing to keep), for each mode run both lanes at once, each lane `timeout 900 systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -m:2 -v q -nologo <flags>` after a reference-assembly edit (Contracts) in each lane, three rounds each:
- mode A: `--disable-build-servers` (today);
- mode B: `-nodeReuse:false` only.

Record per round: each lane's wall seconds, exit code, error lines, and in mode B the PID of `VBCSCompiler` (`pgrep -a -f VBCSCompiler` listing only PIDs started after the round began) with its cgroup (`cat /proc/<pid>/cgroup`): name the scope that holds it. Then in mode B, end the lane whose scope holds the server while the other lane builds, and record whether that build fails or falls back. Kill every compiler server this step started by PID, and `dotnet build-server shutdown` in each scratch worktree.
````
### New
````text
In two scratch linked worktrees of this branch's `HEAD` (create with `git worktree add --detach` under `/var/tmp`, remove them at the end after `git status --short --ignored` shows nothing to keep), first build once in each lane, untimed, with `--disable-build-servers`, so every timed round is incremental; then for each mode run both lanes at once, each lane `timeout 900 systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -m:2 -v q -nologo <flags>` after a reference-assembly edit (Contracts) in each lane, three rounds each:
- mode A: `--disable-build-servers` (today);
- mode B: `-nodeReuse:false` only.

Record per round: each lane's wall seconds, exit code, error lines, and in mode B the PID of `VBCSCompiler` (`pgrep -a -f VBCSCompiler` listing only PIDs started after the round began, ignoring the `pgrep` call's own shell) with its cgroup (`cat /proc/<pid>/cgroup`): name the scope that holds it. Then in mode B, start a build in the other lane and, while it builds, stop the scope that holds the server with `systemctl stop <unit>` (the `.scope` unit named in the server's cgroup line; `systemctl --user` when not root), which kills the server; record whether that build fails, retries or falls back to an in-process compile. Kill every compiler server this step started by PID and confirm each is gone; run no `dotnet build-server shutdown`, which would also end compiler servers other sessions on the host share.
````

## A6 — Task 5
Reason: spec item 7 puts the one build-server shutdown at the session's end; mid-task it ends servers other sessions share.
Cost if wrong: a compiler server this step started outlives the step until the session-end shutdown.
### Old
````text
Run: `python3 -m unittest discover -s tools/tests -p test_build_reuse.py -v`, then `tools/test.sh --project core VerificationAssetsPointer` in this worktree and `pgrep -a -f VBCSCompiler` (note the server PID, then `dotnet build-server shutdown`)
````
### New
````text
Run: `python3 -m unittest discover -s tools/tests -p test_build_reuse.py -v`, then `tools/test.sh --project core VerificationAssetsPointer` in this worktree and `pgrep -a -f VBCSCompiler` (note the server PID and its start time, ignoring the `pgrep` call's own shell; kill it by PID only when it started after this step began, since an older server belongs to another session; run no `dotnet build-server shutdown` here: the session runs it once when it ends)
````

## A7 — Task 6
Reason: eight more projects grant internals to `Darkraise.Tests`, and assembly-scanning guards would silently stop covering the moved tests.
Cost if wrong: one small guard class and up to eight one-line `.csproj` edits.
### Old
````text
4. Verify the reference does not leak tests: the listing (`--list-tests`) of the new executable holds only tests from moved files, and `Darkraise.Tests`' listing drops by the same count. If the reference makes either assembly discover the other's tests or fails to build, move the shared helpers into a class library `tests/Darkraise.Tests.Shared` referenced by both instead, and record that in the ledger.
````
### New
````text
4. Verify the reference does not leak tests: the listing (`--list-tests`) of the new executable holds only tests from moved files, and `Darkraise.Tests`' listing drops by the same count. If the reference makes either assembly discover the other's tests or fails to build, move the shared helpers into a class library `tests/Darkraise.Tests.Shared` referenced by both instead, and record that in the ledger.
5. Internals: every project that grants `InternalsVisibleTo` to `Darkraise.Tests` (`rg -l 'InternalsVisibleTo.*"Darkraise\.Tests"' --glob '*.csproj'`: besides `src/Darkraise`, `src/Darkraise.Testing`, `src/Darkraise.Testing.Platform`, `src/Darkraise.Testing.Generators`, `tests/Darkraise.Imaging.Testing`, `tests/Darkraise.Data.Testing`, `tests/Darkraise.Data.AotTests`, `tests/Darkraise.AotTests`, `tests/Darkraise.Benchmarks`) grants it to `Darkraise.Acceptance.Tests` too when a moved file uses its internals; add every changed `.csproj` to the Step 5 commit.
6. Assembly scans: list the tests that enumerate an assembly's types before the move (`rg -l '\.Assembly\.GetTypes\(\)' tests/Darkraise.Tests`; at least `DatabaseTraitGuardTests`, `ManualClockGuardTests`, `MigrationBaselineTests`). Each keeps covering every test it covered before: a guard that stays in `Darkraise.Tests` has its check factored into an internal method taking an `Assembly`, and one class `MovedTestsGuardAcceptanceTests` (file `MovedTestsGuardAcceptanceTests.cs`) in the new project calls each with `typeof(MovedTestsGuardAcceptanceTests).Assembly`; `MigrationBaselineTests`' one-host check, which needs both assemblies' xUnit names at once, moves into that class and takes the union of its own assembly's names and `Darkraise.Tests`' (reached through `typeof(<a type that stays>).Assembly`). A moved file that scanned `typeof(X).Assembly` for `Darkraise.Tests`' types scans both assemblies the same way. Step 4 also runs these guards in both executables.
````

## A8 — Task 7
Reason: the Database trait lives only in `Darkraise.Tests` (exit 8 on an empty run), `--no-build` makes the build assertion vacuous, and the leftover-process kill misses the new executable.
Cost if wrong: if the CI summary needed data TRX sums, the plan's `--same-counts` check would be lost; it is not needed, because the data suites do not change.
### Old
````text
- `tools/tests/test_acceptance_assembly.py::test_core_runs_both_assemblies` (integration): given a temp repository with copies of `tools/test.sh` and `tools/lib.sh`, PATH stub `dotnet` logging its arguments, and stub executables for `Darkraise.Tests`, `Darkraise.Acceptance.Tests` and `darkraise-core-tests` that log their name and print `total: 1`/`succeeded: 1`, run `CI=1 bash tools/test.sh --project core --no-build`; asserts all three executables ran; with filter text `FooTests`, asserts `Darkraise.Acceptance.Tests` neither built nor ran and the output holds `core (acceptance): skipped — the filter text names no Acceptance test`; with `GifCodecQaAcceptance`, asserts it ran; fails today because test.sh knows one xUnit assembly.
- `tools/tests/test_acceptance_assembly.py::test_ci_runs_the_acceptance_assembly` (unit): given `portable-tests.yml`, asserts the Linux `Test`, `Data tests` and `Corpus tests` steps and the macOS `Test` step each run `Darkraise.Acceptance.Tests` beside `Darkraise.Tests`, with the same trait filters; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_acceptance_assembly.py -v`
Expected: FAIL on the two new tests.

- [ ] **Step 3: Implement**

1. `tools/test.sh`: core builds `Darkraise.Tests` and, when selected by the Contracts selector, `Darkraise.Acceptance.Tests`; `run_core` runs the xUnit assemblies then the framework host, reports `core.trx` and `core-acceptance.trx`, and fails when any fails; a selected-but-empty acceptance run counts as "no match" like the others.
2. Workflows: build the acceptance project (it builds `Darkraise.Tests` through its reference) and run its executable in each step with the step's filters, writing its TRX into the same results directory. Split each `--minimum-expected-tests` between the two executables by their listed counts (floor to the nearest hundred). Check that `tools/ci-summary.py --same-counts data=… data-aot=…` sums every TRX in a directory; if it does not, make it.
````
### New
````text
- `tools/tests/test_acceptance_assembly.py::test_core_runs_both_assemblies` (integration): given a temp repository with copies of `tools/test.sh` and `tools/lib.sh`, PATH stub `dotnet` logging its arguments, and stub executables for `Darkraise.Tests`, `Darkraise.Acceptance.Tests` and `darkraise-core-tests` that log their name and print `total: 1`/`succeeded: 1`, run `CI=1 bash tools/test.sh --project core --no-build`; asserts all three executables ran; then, without `--no-build` (filter text skips the LFS check, and the stub `dotnet` logs each build), with filter text `FooTests` asserts the `dotnet` log names no `Darkraise.Acceptance.Tests` build, that executable did not run, and the output holds `core (acceptance): skipped — the filter text names no Acceptance test`; with `GifCodecQaAcceptance`, asserts the `dotnet` log names its build and it ran; fails today because test.sh knows one xUnit assembly.
- `tools/tests/test_acceptance_assembly.py::test_ci_runs_the_acceptance_assembly` (unit): given `portable-tests.yml`, asserts the Linux `Test` and `Corpus tests` steps and the macOS `Test` step each run `Darkraise.Acceptance.Tests` beside `Darkraise.Tests`, with the same trait filters, and the `Data tests` step does not (the `Category=Database` trait is allowed only on `BehaviourSuiteTests`, which stays in `Darkraise.Tests`, so the new executable would match no test there); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_acceptance_assembly.py -v`
Expected: FAIL on the two new tests.

- [ ] **Step 3: Implement**

1. `tools/test.sh`: core builds `Darkraise.Tests` and, when selected by the Contracts selector, `Darkraise.Acceptance.Tests`; `run_core` runs the xUnit assemblies then the framework host, reports `core.trx` and `core-acceptance.trx`, and fails when any fails; a selected-but-empty acceptance run counts as "no match" like the others. `IMAGES`, the pattern `cleanup` kills leftover test processes by, gains `Darkraise.Acceptance.Tests`.
2. Workflows: build the acceptance project (it builds `Darkraise.Tests` through its reference) and run its executable in the Linux `Test` and `Corpus tests` steps and the macOS `Test` step with the step's filters, writing its TRX into the same results directory; the `Data tests` step keeps running `Darkraise.Tests` alone. Split each `--minimum-expected-tests` between the two executables by their listed counts (floor to the nearest hundred, at least 1). Check that `tools/ci-summary.py` sums every TRX in a suite's results directory (the core suite now writes two); if it does not, make it.
````

## A9 — Task 8
Reason: a no-.NET `tools` job lets several tool tests skip with no red, the `darkraise-aot` journal rebuild would be dropped, and the shard filters and minimums are unchecked across two executables.
Cost if wrong: about a minute of .NET setup in the `tools` job, inside its 12-minute cap.
### Old
````text
1. Confirm `--filter-not-namespace` in `Darkraise.Tests --help`; without it, shard n lists its namespaces explicitly and the partition test asserts that the union of all shards' namespaces equals the namespaces of `--list-tests`.
2. Jobs, each with its own checkout, setup, build of only what it runs, `Summary` of its own suites and timeouts at most 12 minutes: `tools` (no .NET: `Tool tests`); `test` matrix of n shards (`Bench tools`, `Build`, `Test (<k>/<n>)`, `Upload encode differences`); `aot-app` (`Publish the AOT test app`, `AOT tests (linux-x64)`, the x86-64-v3 pair); `aot-framework` (`Build the framework tests` through `Rebuild reports from journals`, journals of its own steps only); `data-db` (`Publish the data test app`, servers, `Data tests`, `Data tests (NativeAOT)`, `Data runs agree`); `data-selection` (a default publish under its own step name for the map, the two single-provider publishes, `Data driver selection`, `Publish the data sample`, servers, `Data sample (linux-x64)`); `corpus` (if `inputs.corpus`: the corpus-only steps). Shard namespaces are chosen by test counts first, then rebalanced by Task 12's measured step times.
````
### New
````text
1. Confirm `--filter-not-namespace` in `Darkraise.Tests --help`, and whether `--filter-namespace` also selects sub-namespaces (compare the `--list-tests` count of one parent namespace with and without its children); no shard's namespace value may equal or be a dotted prefix of another shard's. Without `--filter-not-namespace`, shard n lists its namespaces explicitly and the partition test asserts that the union of all shards' namespaces equals the namespaces of `--list-tests`. Each `Test (<k>/<n>)` step runs `Darkraise.Tests` and `Darkraise.Acceptance.Tests` with the shard's namespace filters, each with its own `--minimum-expected-tests` (its listed count under that shard's filters, floored to the nearest hundred, at least 1); an executable that lists no test under a shard's filters is not run in that shard. `test_test_shards_partition_the_suite` also asserts the prefix rule and a `--minimum-expected-tests` on every executable a shard runs.
2. Jobs, each with its own checkout, setup, build of only what it runs, `Summary` of its own suites and timeouts at most 12 minutes: `tools` (every setup step the `09179e1b4` job ran before `Tool tests`, .NET included, then `Tool tests`: several tool tests skip themselves when `dotnet` is missing, so a job without it would drop their evidence with no red); `test` matrix of n shards (`Bench tools`, `Build`, `Test (<k>/<n>)`, `Upload encode differences`); `aot-app` (`Publish the AOT test app`, `AOT tests (linux-x64)`, the x86-64-v3 pair, then a step `Rebuild the AOT app report from its journal` that writes `darkraise-aot`'s report from its `<results>.journal` with `--report-from` when the host crashed, the part of today's `Rebuild reports from journals` that covered it); `aot-framework` (`Build the framework tests` through `Rebuild reports from journals`, journals of its own steps only); `data-db` (`Publish the data test app`, servers, `Data tests`, `Data tests (NativeAOT)`, `Data runs agree`); `data-selection` (a default publish under its own step name for the map, the two single-provider publishes, `Data driver selection`, `Publish the data sample`, servers, `Data sample (linux-x64)`); `corpus` (if `inputs.corpus`: the corpus-only steps). Shard namespaces are chosen by test counts first, then rebalanced by Task 12's measured step times.
````

## A10 — Task 11
Reason: "at most twice the record line" cannot hold for sub-second gates and would contradict Step 3 as amended by A1.
Cost if wrong: as A1.
### Old
````text
- `tools/tests/test_verification_speed_acceptance.py::test_a1_tiers_and_budgets` (unit): parsing `docs/dforge/gates.md` like `test_gates_manifest.parse`, asserts every gate has `Tier` and `Budget`; gates 4, 6, 10 are `Tier: sweep` with `CI: nightly.yml`; 7, 8, 9 have `Evidence: review`; gates 5, 15, 16 have `CI: ci.yml`; the `branch` budgets with 5, 13, 15 and 16 counted once at 900 s sum to at most 1,800; each script gate's budget is at most twice the `gate <n>: <seconds>s` line of the Task 1 record; the header no longer holds `re-fuzz`; fails today (no `Tier` fields).
````
### New
````text
- `tools/tests/test_verification_speed_acceptance.py::test_a1_tiers_and_budgets` (unit): parsing `docs/dforge/gates.md` like `test_gates_manifest.parse`, asserts every gate has `Tier` and `Budget`; gates 4, 6, 10 are `Tier: sweep` with `CI: nightly.yml`; 7, 8, 9 have `Evidence: review`; gates 5, 15, 16 have `CI: ci.yml`; the `branch` budgets with 5, 13, 15 and 16 counted once at 900 s sum to at most 1,800; each gate with a `gate <n>: <seconds>s` line in the Task 1 record has a budget of exactly `min(<spec value>, max(1, ceil(2 × <seconds>)))` whole seconds (spec values: 1 `10s`, 2 `10s`, 3 `60s`, 11 `30s`, 12 `30s`, 14 `30s`); the header no longer holds `re-fuzz`; fails today (no `Tier` fields).
````

## A11 — Header
Reason: The A13-reading Decision exempts a script's tests against fixture repositories, but the allowlist names only the scripts' own unit-test files, so Task 2 would delete about 120 fixture tests plus host-behaviour checks that no gate covers.
Cost if wrong: Ten more whole-file exemptions; a pipeline added later to one of them escapes the guard until review.
### Old
````text
- **Pipeline guard allowlist:** `tools/tests/test_no_pipelines_in_tests.py` holds `EXEMPT = {<repository-relative file>: <reason>}`; an entry is a reviewed change. It holds each gate or fuzz script's own unit-test file (`test_fuzz_floor.py`, `test_start_gate.py`, `test_ratchet_held.py`, `test_scene_budgets_gate.py`, `test_conformance_pending.py`, `test_fuzz_run.py`, `test_sweep_green.py`) and each file that runs a copy of `tools/test.sh` inside a temporary repository with a stubbed `dotnet` (`test_lfs_pointers.py`, `test_build_reuse.py`, `test_acceptance_assembly.py`). A `bash -n` syntax check is never a site.
````
### New
````text
- **Pipeline guard allowlist:** `tools/tests/test_no_pipelines_in_tests.py` holds `EXEMPT = {<repository-relative file>: <reason>}`; an entry is a reviewed change. It holds each gate or fuzz script's own unit-test file (`test_fuzz_floor.py`, `test_start_gate.py`, `test_ratchet_held.py`, `test_scene_budgets_gate.py`, `test_conformance_pending.py`, `test_fuzz_run.py`, `test_sweep_green.py`); each file that runs a copy of `tools/test.sh` inside a temporary repository with a stubbed `dotnet` (`test_lfs_pointers.py`, `test_build_reuse.py`, `test_acceptance_assembly.py`); each tool-test file whose every remaining site runs a gate script or `tools/fuzz/run.py` (with a fake `sharpfuzz`) against a repository the test builds in a temporary directory (`test_start_gate_acceptance.py`, `test_programme_gates_acceptance.py`, `test_register_sweep_2_acceptance.py`, `test_register_sweep_3_acceptance.py`, `test_gates_declared_acceptance.py`), after Task 2 deletes their real-repository runs (`test_programme_gates_acceptance.py` `test_a10_…`, cover gate 12; `test_register_sweep_3_acceptance.py` `test_a5_…`, cover the nightly fuzz jobs); and each C# file whose every remaining site starts its own test host filtered to one test or a few guard tests, on fixtures or with no server, to check how the host reports a result (`tests/Darkraise.Tests/Aot/core-aot.acceptance.cs`, `Data/Behaviour/data-ci-services.acceptance.cs`, `Data/Guards/data-gates.acceptance.cs`, `Data/Drivers/data-postgres-sweep.acceptance.cs`, and `Data/Drivers/data-postgres-driver.acceptance.cs` after Task 2 deletes its `a33_…` (cover `Data tests` / `Data tests (NativeAOT)`) and `a22_…` (cover the Core suite gate and the CI `Build` step, TreatWarningsAsErrors)). When Task 6 moves an exempt C# file, its key moves with it in the same commit. A `bash -n` syntax check is never a site.
````

## A12 — Task 11
Reason: ci-run prints every applying branch gate without a CI run as `local:`, so "no `local:` line" cannot hold; spec A2 requires only the two suite commands to be uncovered-free.
Cost if wrong: a stray `local:` line for another gate is not asserted here; the merge flow still runs that gate.
### Old
````text
- `::test_a2_ci_run_covers_the_suite_gates` (integration): locate dforge's root (`DFORGE_PLUGIN_ROOT`, else the highest version under `~/.claude*/plugins/cache/darkraise/dforge/`; `skipTest` naming the lookup when absent). Set up as `/root/repositories/darkraise-ai-plugins/tests/dforge/ci-run.test.sh` does (lines 40-140): `HOME` a temp directory; a bare `origin` (`git init --bare -b main`) and a clone `repo` with `master` as its first branch; the manifest written to the path `bash <root>/scripts/dforge-path docs gates.md` prints inside `repo` (a copy of this repository's `gates.md`); `.github/workflows/ci.yml` copied; the plan at `docs/dforge/plans/2026-12-13-t.md` holding this plan's header lines (Goal, Spec, Execution, Integration check, CI) and one task; `master` pushed; a branch `feat/t` with one commit changing `src/Darkraise/x.cs`; a PATH stub `gh` that answers `run list --workflow ci.yml --commit <sha>` with `[{"databaseId": 1, "headSha": "<sha>"}]` only when `<sha>` is `repo`'s `HEAD` (it reads `git rev-parse HEAD` there), and `[]` for any other query; `CI_RUN_FIND_SECONDS=1`. Run `bash <root>/scripts/ci-run push docs/dforge/plans/2026-12-13-t.md` in `repo` with a 120 s timeout; asserts lines `covered: tools/test.sh --project core --exclude-trait Category=Corpus` and `covered: python3 tools/tool-tests.py`, and no `local:` line; fails today because no gate carries those commands.
````
### New
````text
- `::test_a2_ci_run_covers_the_suite_gates` (integration): locate dforge's root (`DFORGE_PLUGIN_ROOT`, else the highest version under `~/.claude*/plugins/cache/darkraise/dforge/`; `skipTest` naming the lookup when absent). Set up as `/root/repositories/darkraise-ai-plugins/tests/dforge/ci-run.test.sh` does (lines 40-140): `HOME` a temp directory; a bare `origin` (`git init --bare -b main`) and a clone `repo` with `master` as its first branch; the manifest written to the path `bash <root>/scripts/dforge-path docs gates.md` prints inside `repo` (a copy of this repository's `gates.md`); `.github/workflows/ci.yml` copied; the plan at `docs/dforge/plans/2026-12-13-t.md` holding this plan's header lines (Goal, Spec, Execution, Integration check, CI) and one task; `master` pushed; a branch `feat/t` with one commit changing `src/Darkraise/x.cs`; a PATH stub `gh` that answers `run list --workflow ci.yml --commit <sha>` with `[{"databaseId": 1, "headSha": "<sha>"}]` only when `<sha>` is `repo`'s `HEAD` (it reads `git rev-parse HEAD` there), and `[]` for any other query; `CI_RUN_FIND_SECONDS=1`. Run `bash <root>/scripts/ci-run push docs/dforge/plans/2026-12-13-t.md` in `repo` with a 120 s timeout; asserts lines `covered: tools/test.sh --project core --exclude-trait Category=Corpus` and `covered: python3 tools/tool-tests.py`, and no `local:` line naming `tools/test.sh --project core --exclude-trait Category=Corpus` or `python3 tools/tool-tests.py` (the other applying branch gates, which no CI run covers, still print `local:`); fails today because no gate carries those commands.
````

## A13 — Task 11
Reason: ci-run covers a `**CI:**` local command whenever a named workflow has a run, so the A12 test passes without gates 15 and 16; a second plan without those locals isolates gate coverage.
Cost if wrong: one extra fixture per run; a gate 16 scoped to `tools/` would need the fixture commit to touch `tools/` as well.
### Old
````text
- `::test_a2_ci_run_covers_the_suite_gates` (integration): locate dforge's root (`DFORGE_PLUGIN_ROOT`, else the highest version under `~/.claude*/plugins/cache/darkraise/dforge/`; `skipTest` naming the lookup when absent). Set up as `/root/repositories/darkraise-ai-plugins/tests/dforge/ci-run.test.sh` does (lines 40-140): `HOME` a temp directory; a bare `origin` (`git init --bare -b main`) and a clone `repo` with `master` as its first branch; the manifest written to the path `bash <root>/scripts/dforge-path docs gates.md` prints inside `repo` (a copy of this repository's `gates.md`); `.github/workflows/ci.yml` copied; the plan at `docs/dforge/plans/2026-12-13-t.md` holding this plan's header lines (Goal, Spec, Execution, Integration check, CI) and one task; `master` pushed; a branch `feat/t` with one commit changing `src/Darkraise/x.cs`; a PATH stub `gh` that answers `run list --workflow ci.yml --commit <sha>` with `[{"databaseId": 1, "headSha": "<sha>"}]` only when `<sha>` is `repo`'s `HEAD` (it reads `git rev-parse HEAD` there), and `[]` for any other query; `CI_RUN_FIND_SECONDS=1`. Run `bash <root>/scripts/ci-run push docs/dforge/plans/2026-12-13-t.md` in `repo` with a 120 s timeout; asserts lines `covered: tools/test.sh --project core --exclude-trait Category=Corpus` and `covered: python3 tools/tool-tests.py`, and no `local:` line naming `tools/test.sh --project core --exclude-trait Category=Corpus` or `python3 tools/tool-tests.py` (the other applying branch gates, which no CI run covers, still print `local:`); fails today because no gate carries those commands.
````
### New
````text
- `::test_a2_ci_run_covers_the_suite_gates` (integration): locate dforge's root (`DFORGE_PLUGIN_ROOT`, else the highest version under `~/.claude*/plugins/cache/darkraise/dforge/`; `skipTest` naming the lookup when absent). Two cases, each in its own fresh fixture (its own temp `HOME`, `origin` and `repo`), differing only in the committed plan: (a) `docs/dforge/plans/2026-12-13-t.md` holding this plan's header lines (Goal, Spec, Execution, Integration check, CI) as written and one task, the real case of spec A2; (b) `docs/dforge/plans/2026-12-13-u.md`, identical except that its `**CI:**` line's local list is `` `echo local` `` alone, so the two suite commands can be covered only through counted gates (the integration check through the Core suite gate's key, `python3 tools/tool-tests.py` through the Tool tests gate's), because `ci-run` covers every `local:` command of the `**CI:**` line whenever a named workflow has a recorded run. Set each fixture up as `/root/repositories/darkraise-ai-plugins/tests/dforge/ci-run.test.sh` does (lines 40-140): `HOME` a temp directory; a bare `origin` (`git init --bare -b main`) and a clone `repo` with `master` as its first branch; the manifest written to the path `bash <root>/scripts/dforge-path docs gates.md` prints inside `repo` (a copy of this repository's `gates.md`); `.github/workflows/ci.yml` copied; the case's plan committed on `master`; `master` pushed; a branch `feat/t` with one commit changing `src/Darkraise/x.cs`; a PATH stub `gh` that answers `run list --workflow ci.yml --commit <sha>` with `[{"databaseId": 1, "headSha": "<sha>"}]` only when `<sha>` is `repo`'s `HEAD` (it reads `git rev-parse HEAD` there), and `[]` for any other query; `CI_RUN_FIND_SECONDS=1`. Run `bash <root>/scripts/ci-run push <the case's plan path>` in `repo` with a 120 s timeout; for each case asserts lines `covered: tools/test.sh --project core --exclude-trait Category=Corpus` and `covered: python3 tools/tool-tests.py`, and no `local:` line naming `tools/test.sh --project core --exclude-trait Category=Corpus` or `python3 tools/tool-tests.py` (the other applying branch gates, which no CI run covers, still print `local:`); case (b) fails today because no gate carries those commands (case (a) already passes through the `**CI:**` line's local list).
````

## A14 — Task 12
Reason: Step 3 allows only shard rebalancing, but `data-db` is over the 12-minute bound by its own steps since master added SQL Server 2025 (about 850 s), and A6 allows no step to be dropped.
Cost if wrong: the data work runs as three jobs where spec item 2 sketched one, and each push pays about 3 extra runner-minutes of setup.
### Old
````text
Merge `master` into the branch if it moved (gate 1). Push with `ALLOW_PUSH=1 git push -u origin feat/framework-verification-speed`, wait with `tools/ci-wait.sh --event push`, and read every job's duration (`gh run view <id> --json jobs`). Over target (a run over 900 s or a job over 12 minutes): rebalance the shard namespaces by the measured times, re-run Task 8's tests, commit `perf(ci): rebalance the test shards`, push again. Record three consecutive runs that meet A7. For the `auto/**` run, ask the owner for consent to push `auto/framework-verification-speed`; without it, set row 2's note in `docs/dforge/registers/2026-12-13-verification-speed.md` to the missing run and leave the row `verify`. `nightly.yml` cannot be dispatched before it is on `master` (Assumptions): dispatch its legs through `ci.yml` on the branch instead, `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` and the gate 10 `aot=true` command, and record both run URLs and conclusions; gate 14 is green by its bootstrap rule at this merge, and add a register row `Dispatch nightly.yml on master right after the merge (gh workflow run nightly.yml --ref master) and record its URL and conclusion` in state `open`.
````
### New
````text
Merge `master` into the branch if it moved (gate 1). Push with `ALLOW_PUSH=1 git push -u origin feat/framework-verification-speed`, wait with `tools/ci-wait.sh --event push`, and read every job's duration (`gh run view <id> --json jobs`). Over target (a run over 900 s or a job over 12 minutes): when a `test` shard is over, rebalance the shard namespaces by the measured times, re-run Task 8's tests, commit `perf(ci): rebalance the test shards`, push again.
When `data-db` is over 12 minutes (beyond the Files list, this may change `.github/workflows/portable-tests.yml`, `tools/tests/test_data_ci_services_acceptance.py`, `tools/tests/test_workflows.py`, `tools/tests/test_push_run_split.py`, any other tool test `timeout 900 python3 tools/tool-tests.py` reports red for the move, and `CLAUDE.md`'s CI paragraph), replace it in `portable-tests.yml` with three jobs, each `if: ${{ inputs.database }}`:
- `data-jit` (`timeout-minutes: 12`): `data-db`'s setup steps (checkout through setup-dotnet), `Build`, `Start database servers` (id `data-servers`, unchanged), `Data tests` (unchanged), `Stop database servers`, `Summary` adding `--suite data=test-results/data` when that directory exists, an `actions/upload-artifact@v4` step (`if: always()`) of `test-results/data` named `data-results`, `Shut down the build server`.
- `data-aot` (`timeout-minutes: 12`): the same setup steps without `Build`, `Publish the data test app` (id `data-aot`, unchanged), `Start database servers` (id `data-servers`), `Data tests (NativeAOT)` (unchanged except its step `timeout-minutes: 11`), `Stop database servers`, `Summary` adding `--suite data-aot=test-results/data-aot` when the publish succeeded, an upload (`if: always()`) of `test-results/data-aot` named `data-aot-results`, `Shut down the build server`.
- `data-agree` (`needs: [data-jit, data-aot]`, job `if: ${{ inputs.database && !cancelled() }}`, `timeout-minutes: 5`): checkout, two `actions/download-artifact@v4` steps (ids `jit-results` and `aot-results`, `continue-on-error: true`) into `test-results/data` and `test-results/data-aot`, then `Data runs agree` with its `run` unchanged and `if: ${{ steps.jit-results.outcome == 'success' && steps.aot-results.outcome == 'success' }}`.
`DARKRAISE_DATA_SERVERS` and `DARKRAISE_DATA_REQUIRE` stay set only on `Data tests` and `Data tests (NativeAOT)`. Update the tool tests to the new jobs and keep each assertion: `Start database servers` follows `Build` in `data-jit` and follows `Publish the data test app` in `data-aot`; each of the three jobs has `if: ${{ inputs.database }}` (with `&& !cancelled()` on `data-agree`); the variable holders are `Data tests` in `data-jit` and `Data tests (NativeAOT)` in `data-aot`; the server-starting jobs are `["data-aot", "data-jit", "data-selection"]`; every step name outside the per-job set is in exactly one job. The per-job set now includes the upload and download steps. Rewrite `CLAUDE.md`'s mention of `data-db` to name the three jobs. Run `python3 -m unittest discover -s tools/tests -p test_push_run_split.py -v` and `timeout 900 python3 tools/tool-tests.py` (PASS), commit `perf(ci): split the data job by host`, and push again. Record in the demo record that the data work runs as `data-jit`, `data-aot`, `data-agree` and `data-selection` because `data-db` measured about 850 s, over A7's 12-minute bound.
When a test fails on the push run only because it is an unmarked wall-clock bound (`tests/Darkraise.Acceptance.Tests/Imaging/webp-codec-qa.acceptance.cs` `a24_…`), add `[Trait("Category", "Timing")]` to that method, commit `test(imaging): mark the WebP worst-seed bound Timing`, and push again.
The three consecutive runs that meet A7 are counted from the last push that changed the workflow or a test. Record three consecutive runs that meet A7. For the `auto/**` run, ask the owner for consent to push `auto/framework-verification-speed`; without it, set row 2's note in `docs/dforge/registers/2026-12-13-verification-speed.md` to the missing run and leave the row `verify`. `nightly.yml` cannot be dispatched before it is on `master` (Assumptions): dispatch its legs through `ci.yml` on the branch instead, `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` and the gate 10 `aot=true` command, and record both run URLs and conclusions; gate 14 is green by its bootstrap rule at this merge, and add a register row `Dispatch nightly.yml on master right after the merge (gh workflow run nightly.yml --ref master) and record its URL and conclusion` in state `open`.
````
