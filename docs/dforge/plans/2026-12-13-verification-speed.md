# Framework Verification Speed Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Cut a framework plan's check time to under the owner's 30-minute pipeline ceiling without losing evidence: the push run proves the suites in parallel jobs, sweeps move to a nightly, focused local runs build less, and tests stop running pipelines.

**Architecture:** The push run (`ci.yml` → `portable-tests.yml`) becomes parallel Linux jobs and is named as every plan's integration check through two new `branch` gates with `CI: ci.yml`, so dforge's `ci-run` marks the core and tool suites covered. Fuzz, corpus and the NativeAOT matrix run in a new `nightly.yml` that calls `ci.yml`; gate 14 (`sweep_green.py`) blocks a merge on a red or stale sweep. Locally, acceptance tests move to their own assembly, linked worktrees share the compiler server, LFS pointers fail fast, and the Python tool tests run in parallel.

**Tech Stack:** GitHub Actions YAML, bash (`tools/test.sh`, `tools/lib.sh`), Python 3 (`unittest`, tool scripts), C# / .NET 10 with xUnit v3 on Microsoft Testing Platform, Markdown gates manifest read by dforge 5.10.

**Spec:** docs/dforge/specs/2026-12-13-verification-speed-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 7, and Task 5 has risk 3 (compiler server shared by concurrent worktrees)

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml` — platforms: ubuntu-24.04, windows-latest — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 tools/tool-tests.py` — uncovered: none

**Worktree setup:** `git lfs pull --include "$(python3 tools/lfs-include.py --gate commit)"`

**Plan review:** 2026-12-13 — dforge:judge-opus — executability 14 / coherence 15 / coverage 16 / assumptions 12 (round 2)

## Global Constraints

- No gate or test pipeline that blocks a merge runs longer than 30 minutes (owner rule 2026-12-13).
- Not taken, do not reintroduce: path-scoped push jobs, relaxing gate 1, a per-merge fuzz campaign (owner 2026-12-13).
- Every step the 2026-12-13 `portable / linux` job runs on a push keeps running on a push (A6); no evidence is dropped to gain time.
- Push run targets: wall time at most 900 s, no job over 12 minutes (A7).
- The shared dev host runs focused checks only; full suites run in the push run. Every dev-host `dotnet build`, `publish` or test executable outside `tools/test.sh` runs under `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%`, with `-m:2` and an explicit `timeout`.
- Commits are local, as `Darkraise <quangtc94@gmail.com>`, `<type>(<scope>): <subject>` with a subject of at most 50 characters after the prefix, no attribution lines. Files under `docs/dforge/` are added with `git add -f`.
- Pushes: only `feat/framework-verification-speed`, with `ALLOW_PUSH=1`, in Task 12. An `auto/**` push needs the owner's consent in the conversation (the framework CLAUDE.md allows `feat/**` only).
- Leave the primary checkout (`/root/repositories/darkraise-framework`) and its untracked owner files alone; do not edit the plugins repository's CLAUDE.md.
- English only. No code comment that explains what the code does or names this task.

## Contracts

- **Core suite gate command:** `tools/test.sh --project core --exclude-trait Category=Corpus` (equal to this plan's Integration check, byte for byte).
- **Tool tests gate command:** `python3 tools/tool-tests.py`.
- **`tools/tool-tests.py [--jobs N] [FILE ...]`:** runs each `tools/tests/test*.py` (or the named files) as its own `python3 -m unittest discover -s tools/tests -p <file>` process, `N` at a time (default `min(os.cpu_count(), 8)`). Prints one line per file, `<file>: ok|FAIL <tests> tests <seconds>s`, the full output of each failed file, then `tool tests: <tests> tests in <files> files, <failed> failed (<seconds> s)`. Exit 0 when every file passed, 1 when any failed or errored, 2 on bad arguments.
- **LFS check of a full core run:** `tools/test.sh` with core selected and no filter text runs `git lfs pull --include "<globs>"` (bounded by `timeout 600`), where `<globs>` is `python3 tools/lfs-include.py --gate commit`, then `python3 tools/lfs-pointers.py --gate commit`; on pointers it prints `core: LFS assets not fetched: <n> pointer files (first: <path>) — run git lfs pull --include "<globs>"` and exits 1 before any build.
- **`tools/lfs-pointers.py [--root DIR] (--gate G)...`:** prints each repository-relative file under the gate's `storage: lfs` path globs whose first line is `version https://git-lfs.github.com/spec/v1`, one per line; exit 0 when none, 1 when any, 2 on bad arguments.
- **`VerificationAssets.Path(relativePath)`:** when the resolved path is a file whose first line is `version https://git-lfs.github.com/spec/v1`, throws `MissingAssetException` with the message `asset not fetched: tests/assets/verification/<relativePath> — run git lfs pull --include tests/assets/verification/<relativePath>`.
- **`Darkraise.Acceptance.Tests`:** project `tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj`, assembly and executable `Darkraise.Acceptance.Tests`, xUnit v3 on MTP like `Darkraise.Tests`; it holds every C# file whose file name contains `acceptance` (case-insensitive) formerly under `tests/Darkraise.Tests/` (the `Data/Guards/AcceptanceFixtures/` directory is fixture data and stays). Every type declaring a `[Fact]` or `[Theory]` method there has a full name containing `Acceptance`.
- **Focused-run selector:** `tools/test.sh --project core` with no filter text runs `Darkraise.Tests`, `Darkraise.Acceptance.Tests` and the framework host; with filter text it builds and runs `Darkraise.Acceptance.Tests` only when an alternative contains `acceptance` (case-insensitive), and otherwise prints `core (acceptance): skipped — the filter text names no Acceptance test`.
- **`tools/gates/sweep_green.py`:** reads `gh run list --workflow nightly.yml`. Green, exit 0, printing `sweep: green <url>`, when the newest completed `nightly.yml` run on `master` concluded `success` and was created at most 36 hours ago, or when a `workflow_dispatch` run of `nightly.yml` for the current branch at `HEAD`'s commit concluded `success`. Otherwise exit 1 printing `sweep: red <reason> <url>`, `<reason>` one of `failed` (the newest completed master run did not succeed), `stale` (it succeeded more than 36 hours ago), `missing` (no completed master run), `<url>` the run's URL or `-`. Exit 2 when `gh` is missing or fails. `SWEEP_GREEN_NOW=<epoch seconds>` replaces the clock. Bootstrap: only when `git rev-parse --verify --quiet master` succeeds and `git cat-file -e master:.github/workflows/nightly.yml` fails (the nightly is not on `master` yet) it prints `sweep: green bootstrap — nightly.yml is not on master` and exits 0 without calling `gh`; with no `master` ref it exits 2 printing `sweep_green: no master ref`.
- **`nightly.yml`:** `on: schedule` (once a day, off the hour) and `workflow_dispatch`; calls `ci.yml` (which gains `on: workflow_call` with its dispatch inputs) for `corpus=true`, for `aot=true`, and once per registered `fuzz.` target with `fuzz=<id>` and `fuzz_minutes=61`, at most 20 jobs at a time.
- **Gate numbering:** 14 Last sweep green, 15 Core suite, 16 Tool tests.
- **Pipeline guard allowlist:** `tools/tests/test_no_pipelines_in_tests.py` holds `EXEMPT = {<repository-relative file>: <reason>}`; an entry is a reviewed change. It holds each gate or fuzz script's own unit-test file (`test_fuzz_floor.py`, `test_start_gate.py`, `test_ratchet_held.py`, `test_scene_budgets_gate.py`, `test_conformance_pending.py`, `test_fuzz_run.py`, `test_sweep_green.py`) and each file that runs a copy of `tools/test.sh` inside a temporary repository with a stubbed `dotnet` (`test_lfs_pointers.py`, `test_build_reuse.py`, `test_acceptance_assembly.py`). A `bash -n` syntax check is never a site.
- **Task 1 record:** `docs/dforge/records/2026-12-13-build-server-sharing.md` holds one line per timed gate, `gate <n>: <seconds>s` (gates 1, 2, 3, 11, 12; Task 10 appends `gate 14: <seconds>s`), one line `focused build before: <median seconds>s` (mode A, one lane, the reference-assembly edit below), and ends with one line `verdict: share` or `verdict: keep-flag`.
- **Reference-assembly edit:** a round's `src/` change adds `internal const int BuildProbe<k> = <k>;` to `src/Darkraise/Helpers/` in a new or existing file (internals are in the reference assembly through `InternalsVisibleTo`, so dependants recompile); a whitespace change would leave the reference assembly unchanged. Every round is reverted afterwards.
- **Focused build timing:** a round's build seconds are `/usr/bin/time -f %e` around `timeout 900 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -v q -nologo <the BUILD_FLAGS tools/test.sh passes in that checkout>` followed by the same for `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` (the two builds a focused `tools/test.sh --project core` run makes), summed, under the memory cap; Task 1 and Task 12 both time this way.

## Assumptions (evidence)

- dforge's `ci-run` counts a `branch` gate with a `CI:` field when its `Paths` match the change or it has none, and covers a heavy command whose text equals a counted gate's command (`plugins/cache/darkraise/dforge/5.10.0/scripts/ci-run:138-142,240-266`, `scripts/lib/gates.sh:99-118`, read 2026-12-13).
- `running-gates` 5.10.0 skips a `Tier: sweep` gate and reads `Tier`, `Budget`, `Paths`, `CI` (`skills/running-gates/SKILL.md:54-77`, read 2026-12-13). `Evidence: review` is introduced by the dforge verification-timing epic; until it ships, the value is declared but not enforced (spec §4).
- `ci-run` refuses one workflow under two different `CI:` values (`ci-run` `two_values`), so every counted gate names plain `ci.yml` and the sweep gates name `nightly.yml`.
- 47 acceptance-named C# files (78,459 lines) sit in `tests/Darkraise.Tests` (`rg --files … | rg -i acceptance`, 2026-12-13). Most test classes carry `Acceptance` in their names; exceptions found by a scan (nested `Qa*Tests`, `DataGroupingSubqueriesBaseline`) — Task 6's guard settles each.
- A test project referencing `Darkraise.Tests` builds and discovers only its own tests: unverified — Task 6 verifies.
- xUnit v3's MTP runner takes `--filter-namespace` (`tools/test.sh` `build_filter`); `--filter-not-namespace`: unverified — Task 8 verifies with `--help`.
- A workflow called through `workflow_call` sees the caller's `github.event_name` (`schedule` or `workflow_dispatch`), so `ci.yml`'s `event_name == 'workflow_dispatch'` expressions must change (docs.github.com, "Reusing workflows": the `github` context of a called workflow is always associated with the caller workflow). The nightly itself first runs after the merge: the epic's follow-up row (Task 12) dispatches `nightly.yml` on `master` right after the merge and records its URL and conclusion.
- Decision (plan review round 2, assumptions 12, borderline): the nightly cannot run before the merge (GitHub dispatch rule), so the residual risk is carried by Task 9's static evaluator, the branch dispatches of its `ci.yml` legs, and the post-merge dispatch row; accepted rather than delaying the epic.
- 13 acceptance files under `tools/tests` shell out to dotnet, `tools/test.sh` or gate scripts (`/root/repositories/darkraise-ai-plugins/.dforge/speed-review/fable-report.md:60`); after Task 2 the tool tests reach 120 s locally: unverified — Task 3 measures.
- Sharing the compiler server across concurrent linked worktrees is safe and saves at least 25% (spec, riskiest assumption): unverified — Task 1 verifies.
- Decision (A6 reading): steps every job needs for itself (checkout, `Remove the image's .NET`, `Host check`, `LFS objects`, `Bench tools`, setup-dotnet, `Build`, `Start database servers`, `Stop database servers`, `Summary`, `Shut down the build server`) repeat per job; `Test` becomes `Test (<k>/<n>)` shards whose namespace filters partition the suite; every other push step name appears in exactly one job.
- Decision (A13 reading): a script's own unit tests against fixture repositories, and tests of `tools/test.sh` that run a copy in a temporary repository with a stubbed `dotnet`, are unit tests of those scripts, not pipelines; the guard's allowlist (Contracts) names them. Every other invocation is flagged.
- Decision (Tool tests gate): spec item 1 names `python3 -m unittest discover tools/tests` "as run today"; spec item 3 makes CI run the files in parallel, so the gate names the parallel runner CI runs, `python3 tools/tool-tests.py`.
- GitHub starts `workflow_dispatch` and `schedule` runs only for a workflow file on the default branch, running the dispatched ref's version (docs.github.com, "Events that trigger workflows" → workflow_dispatch). So `nightly.yml` cannot run before this epic merges; this epic proves its corpus and AOT legs by dispatching `ci.yml` (already on `master`) on the branch, and gate 14's bootstrap rule (Contracts) covers its own merge.
- The 39-54 s focused-build baseline (spec Problem) came from session logs whose edits are unknown, so Task 1 measures its own before-number with the reference-assembly edit, and A12 compares against it.

## Task index

1. Measure build-server sharing and the script gates
2. Remove pipelines from tests and guard the rule
3. Run the tool tests in parallel
4. Fail fast on unfetched LFS assets
5. Share the compiler server in linked worktrees
6. Move the acceptance files into Darkraise.Acceptance.Tests
7. Run both core assemblies from tools/test.sh and CI
8. Split the push run into parallel jobs
9. Move fuzz, corpus and the NativeAOT matrix to a nightly sweep
10. Gate 14: Last sweep green
11. Declare tiers, budgets and the suite gates
12. Prove the push run and local targets

---

### Task 1: Measure build-server sharing and the script gates

**Files:**
- Create: `docs/dforge/records/2026-12-13-build-server-sharing.md`

**Interfaces:**
- Consumes: none
- Produces: the Task 1 record (Contracts): `verdict: share|keep-flag` read by Task 5; the gate timings read by Task 11.

**Items:** 7
**Evaluation:** files 0 - spec 2 - coupling 2 - risk 0 = 4

- [ ] **Step 1: No new test, because this task measures and records; it changes no code**

- [ ] **Step 2: Measure two concurrent lanes**

In two scratch linked worktrees of this branch's `HEAD` (create with `git worktree add --detach` under `/var/tmp`, remove them at the end after `git status --short --ignored` shows nothing to keep), for each mode run both lanes at once, each lane `timeout 900 systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -m:2 -v q -nologo <flags>` after a reference-assembly edit (Contracts) in each lane, three rounds each:
- mode A: `--disable-build-servers` (today);
- mode B: `-nodeReuse:false` only.

Record per round: each lane's wall seconds, exit code, error lines, and in mode B the PID of `VBCSCompiler` (`pgrep -a -f VBCSCompiler` listing only PIDs started after the round began) with its cgroup (`cat /proc/<pid>/cgroup`): name the scope that holds it. Then in mode B, end the lane whose scope holds the server while the other lane builds, and record whether that build fails or falls back. Kill every compiler server this step started by PID, and `dotnet build-server shutdown` in each scratch worktree.

Then, in one lane alone in mode A, five rounds of a reference-assembly edit followed by the focused build timing (Contracts): the median is `focused build before`.

- [ ] **Step 3: Time the script gates**

On this branch run gates 1, 2, 3, 11, 12 (`docs/dforge/gates.md` commands) with `GATES_BASE` unset, each under `/usr/bin/time -f %e`; record each as `gate <n>: <seconds>s`.

- [ ] **Step 4: Write the record and verdict**

Write the record: the tables of Steps 2 and 3, the median mode-B saving against mode A, and the last line `verdict: share` when mode B had no failure, the killed-scope case built or retried cleanly, and the median saving is at least 25%; otherwise `verdict: keep-flag` with the reason.

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/records/2026-12-13-build-server-sharing.md
git commit -m "docs(records): measure build-server sharing"
```

### Task 2: Remove pipelines from tests and guard the rule

**Files:**
- Create: `tools/tests/test_no_pipelines_in_tests.py`
- Modify (delete pipeline tests): `tests/Darkraise.Tests/Imaging/gif-codec-qa.acceptance.cs` (`a24_…fuzz_floor_is_met`), `tests/Darkraise.Tests/Imaging/webp-codec-qa.acceptance.cs` (the test around the `fuzz_floor.py` start), `tests/Darkraise.Tests/Imaging/simple-formats-qa.acceptance.cs` (`a25_the_fuzz_floor_is_met_for_the_five_new_targets`), `tests/Darkraise.Tests/Data/Drivers/data-postgres-driver.acceptance.cs` (the behaviour suite run twice), `tests/Darkraise.Tests/testing-platform-tooling.acceptance.cs` (nested test and NativeAOT steps), `tests/Darkraise.Tests/Data/data-context-saving.acceptance.cs` (its `publish` process), and, in each of `tools/tests/test_jpeg_codec_acceptance.py`, `test_image_metadata_acceptance.py`, `test_png_apng_qa_acceptance.py`, `test_aot_matrix_acceptance.py`, `test_data_base_exit_acceptance.py`, `core_suite_migration_acceptance.py`, `master_baseline_green_acceptance.py`, `test_data_postgres_sweep_acceptance.py` and any further file the guard names, only the tests the guard flags (a file is deleted only when every test in it is flagged)

**Interfaces:**
- Consumes: none
- Produces: the guard test and its allowlist (Contracts), which Tasks 3-12 keep green; Tasks 4, 5, 7 and 10 add no entry beyond the allowlist's.

**Items:** 10
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_no_pipelines_in_tests.py::test_no_test_runs_a_pipeline` (unit): given every `*.py` under `tools/tests/` and `*.cs` under `tests/`, asserts the list of invocation sites is empty, printing `<file>:<line>: <command>` per site; fails today because `gif-codec-qa.acceptance.cs` starts `tools/gates/fuzz_floor.py` and `test_jpeg_codec_acceptance.py` runs it. An invocation site is: in Python, a call to `subprocess.run|Popen|call|check_call|check_output` (or to a function in the same file whose body makes one) whose argument strings, with module-level string constants and `os.path.join`/`Path` parts resolved, contain `tools/gates/` (or the parts `gates` and a `.py` under it), `test.sh`, `fuzz/run.py`, `dotnet` followed by `publish` or `test`, `Darkraise.Tests.dll` or `Darkraise.Acceptance.Tests`; in C#, outside comments, in a file that starts a `Process`, a string literal `tools/gates/`, `tools/test.sh`, `tools/fuzz/run.py`, `Darkraise.Tests.dll` or `Darkraise.Acceptance.Tests`, or a `"publish"` or `"test"` argument next to `dotnet`. Starting `darkraise-core-tests` or a fixture executable is not a site (the testing platform's acceptance tests exercise that host). A `bash -n` check is not a site; files in the allowlist (Contracts) are skipped.
- `tools/tests/test_no_pipelines_in_tests.py::test_the_guard_flags_each_kind` (unit): given fixture sources in a temp directory — a Python `subprocess.run([sys.executable, FLOOR])` with `FLOOR = os.path.join(ROOT, "tools", "gates", "fuzz_floor.py")`, a Python `["bash", "tools/test.sh", "--project", "core"]`, a Python `["dotnet", "publish", P]`, a C# `start.ArgumentList.Add("tools/gates/fuzz_floor.py")` with `Process.Start`, a C# `"publish"` argument with `new ProcessStartInfo`, a C# `Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.dll")` passed to a started process — asserts six sites; and given a Python string `"dotnet publish tests/X.csproj"` inside an `assertIn`, a C# comment naming `tools/test.sh`, `subprocess.run(["bash", "-n", path("tools/test.sh")])`, and a C# start of `darkraise-core-tests`, asserts none; fails today because the guard does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_no_pipelines_in_tests -v` (from the repository root; or `python3 -m unittest discover -s tools/tests -p test_no_pipelines_in_tests.py -v`)
Expected: FAIL listing the sites, `test_the_guard_flags_each_kind` erroring on the missing guard.

- [ ] **Step 3: Implement**

1. Write the scanner the two contracts describe.
2. Delete the tests this task's Files list names, and for each further site the guard lists, delete the test (only that test method or `[Fact]`, plus helpers left unused). Before each deletion, append one ledger line naming the test and the gate or CI step that fails for the same fault: the nightly sweep's fuzz jobs for a fuzz-floor test; `Data tests` and `Data tests (NativeAOT)` for the behaviour suite; `Publish the framework tests` / `Framework tests (linux-x64)` for nested NativeAOT steps; `Publish the AOT test app` for the AOT publish; `Publish the data sample` / `Data sample (linux-x64)` for the sample publish; the Core suite gate for a `tools/test.sh` run. A check no gate or step covers is not deleted: stop and ask the owner whether it becomes a gate.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_no_pipelines_in_tests.py -v`, then `tools/test.sh --project core 'GifCodecQa|WebpCodecQa|SimpleFormatsQa|DataPostgresDriver|TestingPlatformTooling|DataContextSaving'` and `timeout 900 python3 -m unittest discover -s tools/tests -p 'test_*acceptance.py'`, plus `python3 -m unittest discover -s tools/tests -p core_suite_migration_acceptance.py` and `-p master_baseline_green_acceptance.py` when those files still hold tests
Expected: PASS; the edited C# files build and their remaining tests pass.

- [ ] **Step 5: Commit**

```bash
git add tools/tests tests/Darkraise.Tests
git commit -m "test(tools): remove pipelines from tests"
```

### Task 3: Run the tool tests in parallel

**Files:**
- Create: `tools/tool-tests.py`
- Test: `tools/tests/test_tool_tests.py`
- Modify: `.github/workflows/portable-tests.yml` (step `Tool tests`)

**Interfaces:**
- Consumes: none
- Produces: `tools/tool-tests.py` (Contracts), the Tool tests gate command.

**Items:** 3
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_tool_tests.py::test_runs_files_in_parallel_and_reports` (integration): given a temp directory laid out as `tools/tool-tests.py` plus `tools/tests/test_a.py` (one passing test that sleeps 2 s), `test_b.py` (same), `test_c.py` (one failing test), run with `--jobs 3`, asserts exit 1, lines `test_a.py: ok 1 tests`, `test_c.py: FAIL 1 tests`, the failure's traceback printed, a final line matching `tool tests: 3 tests in 3 files, 1 failed`, and wall time under 4 s; fails today because the runner does not exist.
- `tools/tests/test_tool_tests.py::test_passing_files_exit_zero` (integration): given only `test_a.py` and `test_b.py`, asserts exit 0 and `tool tests: 2 tests in 2 files, 0 failed`.
- `tools/tests/test_tool_tests.py::test_ci_runs_the_runner` (unit): given `.github/workflows/portable-tests.yml`, asserts the step named `Tool tests` runs `python3 tools/tool-tests.py`; fails today because it runs `unittest discover`.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_tool_tests.py -v`
Expected: FAIL (runner missing, CI step unchanged).

- [ ] **Step 3: Implement**

1. `tools/tool-tests.py` per Contracts, using `concurrent.futures` over subprocesses with `cwd` the repository root it lives under, each process bounded by `timeout=1800`.
2. The `Tool tests` step runs `python3 tools/tool-tests.py`.
3. Run the whole tool suite with the runner and write each file's seconds to the ledger. Over 120 s in total: each file above 20 s is either a pipeline Task 2's guard missed (extend the guard, delete it under Task 2's ledger rule) or slow for another reason (ask the owner before changing its evidence).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_tool_tests.py -v`, then `timeout 900 python3 tools/tool-tests.py`
Expected: PASS; the full run passes and prints its total seconds.

- [ ] **Step 5: Commit**

```bash
git add tools/tool-tests.py tools/tests .github/workflows/portable-tests.yml
git commit -m "perf(tools): run the tool tests in parallel"
```

### Task 4: Fail fast on unfetched LFS assets

**Files:**
- Create: `tools/lfs-pointers.py`
- Modify: `tools/test.sh` (before the build loop), `tests/Darkraise.Imaging.Testing/VerificationAssets.cs` (`Path`)
- Test: `tools/tests/test_lfs_pointers.py`, `tests/Darkraise.Tests/Imaging/VerificationAssetsPointerTests.cs`

**Interfaces:**
- Consumes: none
- Produces: the LFS check and `lfs-pointers.py` (Contracts), the `VerificationAssets.Path` refusal (Contracts).

**Items:** 9
**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_lfs_pointers.py::test_lists_pointer_files_of_the_gate` (unit): given a temp root with a `tests/assets/verification/register.json` holding a commit-gate `lfs` asset `a/**` and a nightly one `b/**`, files `a/x.bin` (pointer text), `a/y.bin` (real bytes), `b/z.bin` (pointer), run `--root <tmp> --gate commit`, asserts stdout `tests/assets/verification/a/x.bin` alone and exit 1; with `a/x.bin` real, exit 0 and no output.
- `tools/tests/test_lfs_pointers.py::test_full_core_run_stops_on_pointers` (integration): given a temp git repository holding copies of `tools/test.sh`, `tools/lib.sh`, `tools/lfs-include.py`, `tools/lfs-pointers.py` and the register of the previous test with `a/x.bin` a pointer, a PATH stub `git-lfs` that exits 1 and a PATH stub `dotnet` that appends to a log, with `CI=1`, run `bash tools/test.sh --project core`; asserts exit 1 within 10 s, output containing `git lfs pull --include` and `a/x.bin`, and an empty `dotnet` log; with filter text `Foo` it asserts the `dotnet` log is not empty (the focused run skips the check); fails today because `tools/test.sh` builds at once.
- `tests/Darkraise.Tests/Imaging/VerificationAssetsPointerTests.cs::Path_of_a_pointer_file_throws_asset_not_fetched` (unit): given a pointer file written under the located `assets/verification` root at a temp-named relative path (deleted in `finally`), asserts `MissingAssetException` with message `asset not fetched: tests/assets/verification/<rel> — run git lfs pull --include tests/assets/verification/<rel>`; fails today because `Path` returns the path.
- `tests/Darkraise.Tests/Imaging/VerificationAssetsPointerTests.cs::Path_of_a_real_file_returns_it` (unit): given `register.json`, asserts `Path("register.json")` ends with `register.json` and does not throw.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_lfs_pointers.py -v`; `tools/test.sh --project core VerificationAssetsPointer`
Expected: FAIL as described.

- [ ] **Step 3: Implement**

1. `tools/lfs-pointers.py` per Contracts, reusing `lfs-include.py`'s register reading (import it or share a function).
2. In `tools/test.sh`, when core is selected and no filter text was given and `--no-build` is absent, run the LFS check of Contracts before the build loop; with no `git lfs` on PATH skip the pull and still run the pointer check.
3. `VerificationAssets.Path` reads at most the first 64 bytes of an existing file and throws per Contracts; directories and missing paths behave as today.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 commands.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/lfs-pointers.py tools/test.sh tools/tests/test_lfs_pointers.py tests/Darkraise.Imaging.Testing/VerificationAssets.cs tests/Darkraise.Tests/Imaging/VerificationAssetsPointerTests.cs
git commit -m "feat(tools): fail fast on unfetched LFS assets"
```

### Task 5: Share the compiler server in linked worktrees

**Files:**
- Modify: `tools/lib.sh` (`BUILD_FLAGS`, `build_server_shutdown`), `tools/test.sh` (`cleanup`), `docs/dforge/registers/2026-12-13-verification-speed.md` (row 7 note, keep-flag case only), `CLAUDE.md` (the `dotnet build-server shutdown` line and the CI paragraph's memory-cap sentence)
- Test: `tools/tests/test_build_reuse.py`

**Interfaces:**
- Consumes: the Task 1 record's verdict (Contracts).
- Produces: none

**Items:** 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-bash, silent-failures

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_build_reuse.py::test_linked_worktree_build_flags` (integration): given a temp linked worktree of a temp repository holding copies of `tools/lib.sh` and `tools/test.sh`, a PATH stub `dotnet` logging its arguments and creating the expected test executables as stubs printing `total: 1` and `succeeded: 1`, run `CI=1 bash tools/test.sh --project core Foo`; asserts every logged `dotnet build` line contains `-nodeReuse:false` and none contains `--disable-build-servers`, and no logged line is `build-server shutdown`; fails today because lib.sh passes `--disable-build-servers`. With `verdict: keep-flag` in Task 1's record this contract instead asserts `--disable-build-servers` and still no `build-server shutdown`.
- `tools/tests/test_build_reuse.py::test_primary_checkout_does_not_shut_down` (integration): the same in the temp repository's primary checkout; asserts no logged `build-server shutdown`; fails today because `cleanup` calls it.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_build_reuse.py -v`
Expected: FAIL on both.

- [ ] **Step 3: Implement**

1. With `verdict: share`: linked worktrees set `BUILD_FLAGS=(-nodeReuse:false)`. With `verdict: keep-flag`: keep `--disable-build-servers` and set register row 7's note to the record's reason (A11's first clause and A12 then go to the owner as `verify`).
2. Remove `build_server_shutdown` and its call from `cleanup`.
3. CLAUDE.md: replace "After any `dotnet build`/`test`, run `dotnet build-server shutdown` (the scripts do)" and the CI paragraph's "then `dotnet build-server shutdown`" with: the scripts no longer shut the build server down; a session runs `dotnet build-server shutdown` once when it ends.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_build_reuse.py -v`, then `tools/test.sh --project core VerificationAssetsPointer` in this worktree and `pgrep -a -f VBCSCompiler` (note the server PID, then `dotnet build-server shutdown`)
Expected: PASS; the real focused run passes.

- [ ] **Step 5: Commit**

```bash
git add tools/lib.sh tools/test.sh tools/tests/test_build_reuse.py CLAUDE.md
git add -f docs/dforge/registers/2026-12-13-verification-speed.md
git commit -m "perf(tools): share the compiler server"
```

### Task 6: Move the acceptance files into Darkraise.Acceptance.Tests

**Files:**
- Create: `tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj`, `tests/Darkraise.Acceptance.Tests/AcceptanceNamingTests.cs`
- Move: the 47 acceptance-named `.cs` files from `tests/Darkraise.Tests/` to the same relative paths under `tests/Darkraise.Acceptance.Tests/` (`git mv`)
- Modify: `src/Darkraise/Darkraise.csproj` (`InternalsVisibleTo`), `tests/Darkraise.Tests/Darkraise.Tests.csproj` (`InternalsVisibleTo` for the new assembly), `Darkraise Framework.slnx`, `tools/gates/src-projects.txt` only if gate 2 requires (it lists `src/` only: expect no change)
- Test: `tools/tests/test_acceptance_assembly.py`

**Interfaces:**
- Consumes: none
- Produces: `Darkraise.Acceptance.Tests` (Contracts).

**Items:** 8
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7
**Approach:** inline - skip 2: a project reference to `Darkraise.Tests` keeps shared helpers in one place; Step 3 item 4 checks that no tests leak across and names the fallback

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_acceptance_assembly.py::test_no_acceptance_file_left_in_darkraise_tests` (unit): given `git ls-files tests/Darkraise.Tests`, asserts no `.cs` path whose file name contains `acceptance` (case-insensitive) outside `Data/Guards/AcceptanceFixtures/`; fails today with 47 paths.
- `tests/Darkraise.Acceptance.Tests/AcceptanceNamingTests.cs::Every_test_class_name_says_Acceptance` (unit): given every type of this assembly declaring a method with `[Fact]` or `[Theory]`, asserts its `FullName` contains `Acceptance`, listing the offenders; fails on the first build because `DataGroupingSubqueriesBaseline` (and any other scan offender) lacks it.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_acceptance_assembly.py -v`
Expected: FAIL with the 47 paths.

- [ ] **Step 3: Implement**

1. Create the project as a copy of `Darkraise.Tests.csproj`'s properties and package references, with a `ProjectReference` to `../Darkraise.Tests/Darkraise.Tests.csproj` for shared helpers, plus the `ReferenceOutputAssembly="false"` references and linked `Compile`/`EmbeddedResource` items the moved files need.
2. `git mv` the files. A helper a unit test in `Darkraise.Tests` uses that was declared in a moved file moves to a non-acceptance-named file in `Darkraise.Tests`. A moved test that finds an executable through `Darkraise.Tests`' own output folder resolves it from the repository root instead.
3. Rename each offender of the naming test so its full name contains `Acceptance` (rename the enclosing class or namespace, not test methods).
4. Verify the reference does not leak tests: the listing (`--list-tests`) of the new executable holds only tests from moved files, and `Darkraise.Tests`' listing drops by the same count. If the reference makes either assembly discover the other's tests or fails to build, move the shared helpers into a class library `tests/Darkraise.Tests.Shared` referenced by both instead, and record that in the ledger.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_acceptance_assembly.py -v`; `timeout 900 systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- dotnet build tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj -c Debug -m:2 -nologo -v q`; then run `tests/Darkraise.Acceptance.Tests/bin/Debug/net10.0/Darkraise.Acceptance.Tests --filter-class '*AcceptanceNamingTests' --no-ansi` and `--list-tests` counts of both executables
Expected: PASS; counts add up to the pre-move `Darkraise.Tests` count.

- [ ] **Step 5: Commit**

```bash
git add -A tests src/Darkraise/Darkraise.csproj "Darkraise Framework.slnx" tools/tests/test_acceptance_assembly.py
git commit -m "refactor(tests): move acceptance tests to own assembly"
```

### Task 7: Run both core assemblies from tools/test.sh and CI

**Files:**
- Modify: `tools/test.sh` (`run_core`, the build loop), `.github/workflows/portable-tests.yml` (Linux `Build`, `Test`, `Corpus tests`, `Data tests`; macOS `Build`, `Test`), `.github/workflows/ci.yml` (the Windows job, only if it runs `Darkraise.Tests` without `tools/test.sh`)
- Test: `tools/tests/test_acceptance_assembly.py`

**Interfaces:**
- Consumes: `Darkraise.Acceptance.Tests` (Contracts).
- Produces: the focused-run selector (Contracts).

**Items:** 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_acceptance_assembly.py`**

- `tools/tests/test_acceptance_assembly.py::test_core_runs_both_assemblies` (integration): given a temp repository with copies of `tools/test.sh` and `tools/lib.sh`, PATH stub `dotnet` logging its arguments, and stub executables for `Darkraise.Tests`, `Darkraise.Acceptance.Tests` and `darkraise-core-tests` that log their name and print `total: 1`/`succeeded: 1`, run `CI=1 bash tools/test.sh --project core --no-build`; asserts all three executables ran; with filter text `FooTests`, asserts `Darkraise.Acceptance.Tests` neither built nor ran and the output holds `core (acceptance): skipped — the filter text names no Acceptance test`; with `GifCodecQaAcceptance`, asserts it ran; fails today because test.sh knows one xUnit assembly.
- `tools/tests/test_acceptance_assembly.py::test_ci_runs_the_acceptance_assembly` (unit): given `portable-tests.yml`, asserts the Linux `Test`, `Data tests` and `Corpus tests` steps and the macOS `Test` step each run `Darkraise.Acceptance.Tests` beside `Darkraise.Tests`, with the same trait filters; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_acceptance_assembly.py -v`
Expected: FAIL on the two new tests.

- [ ] **Step 3: Implement**

1. `tools/test.sh`: core builds `Darkraise.Tests` and, when selected by the Contracts selector, `Darkraise.Acceptance.Tests`; `run_core` runs the xUnit assemblies then the framework host, reports `core.trx` and `core-acceptance.trx`, and fails when any fails; a selected-but-empty acceptance run counts as "no match" like the others.
2. Workflows: build the acceptance project (it builds `Darkraise.Tests` through its reference) and run its executable in each step with the step's filters, writing its TRX into the same results directory. Split each `--minimum-expected-tests` between the two executables by their listed counts (floor to the nearest hundred). Check that `tools/ci-summary.py --same-counts data=… data-aot=…` sums every TRX in a directory; if it does not, make it.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_acceptance_assembly.py -v`; `tools/test.sh --project core AcceptanceNaming`; `timeout 900 python3 tools/tool-tests.py`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/test.sh tools/tests .github/workflows tools/ci-summary.py
git commit -m "feat(tools): run the acceptance assembly"
```

### Task 8: Split the push run into parallel jobs

**Files:**
- Modify: `.github/workflows/portable-tests.yml` (the `linux` job), `.github/workflows/ci.yml` (`on.push.branches`), `.github/workflows/publish.yml` (its `needs`, only if a job name it reads changes)
- Test: `tools/tests/test_push_run_split.py`; update the workflow pins in `tools/tests/test_workflows.py`, `test_data_ci_services_acceptance.py`, `test_testing_framework_qa_acceptance.py`, `test_register_sweep_3_acceptance.py`, `test_aot_matrix_acceptance.py`, `core_suite_migration_acceptance.py`, `test_data_aot_test_app_acceptance.py` and any other file the tool run reports red for the move

**Interfaces:**
- Consumes: `tools/tool-tests.py` (Contracts), `Darkraise.Acceptance.Tests` (Contracts).
- Produces: the push run's job layout, read by gate 5 (`tools/ci-wait.sh`) and Task 12.

**Items:** 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_push_run_split.py::test_every_push_step_runs_in_exactly_one_job` (unit): given the step names the `linux` job ran on a push at `09179e1b4` (a literal list in the test, taken from `git show 09179e1b4:.github/workflows/portable-tests.yml`: every step whose `if` holds with `corpus=false`, `database=true`), and the jobs of `portable-tests.yml` now, asserts the push run has at least 5 Linux jobs, each name outside the per-job set (Assumptions, A6 reading) and outside `Test` occurs in exactly one job, and no list name is missing; fails today because one job holds every step (1 job < 5).
- `tools/tests/test_push_run_split.py::test_test_shards_partition_the_suite` (unit): given the `Test (<k>/<n>)` steps, asserts `n` is 3 or 4, shards 1 to n-1 each pass `--filter-namespace` values disjoint from each other, and shard n passes `--filter-not-namespace` for exactly the union of the others; fails today with one `Test` step.
- `tools/tests/test_push_run_split.py::test_ci_runs_on_auto_branches` (unit): asserts `ci.yml`'s `on.push.branches` is `["feat/**", "auto/**"]`; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_push_run_split.py -v`
Expected: FAIL on all three.

- [ ] **Step 3: Implement**

1. Confirm `--filter-not-namespace` in `Darkraise.Tests --help`; without it, shard n lists its namespaces explicitly and the partition test asserts that the union of all shards' namespaces equals the namespaces of `--list-tests`.
2. Jobs, each with its own checkout, setup, build of only what it runs, `Summary` of its own suites and timeouts at most 12 minutes: `tools` (no .NET: `Tool tests`); `test` matrix of n shards (`Bench tools`, `Build`, `Test (<k>/<n>)`, `Upload encode differences`); `aot-app` (`Publish the AOT test app`, `AOT tests (linux-x64)`, the x86-64-v3 pair); `aot-framework` (`Build the framework tests` through `Rebuild reports from journals`, journals of its own steps only); `data-db` (`Publish the data test app`, servers, `Data tests`, `Data tests (NativeAOT)`, `Data runs agree`); `data-selection` (a default publish under its own step name for the map, the two single-provider publishes, `Data driver selection`, `Publish the data sample`, servers, `Data sample (linux-x64)`); `corpus` (if `inputs.corpus`: the corpus-only steps). Shard namespaces are chosen by test counts first, then rebalanced by Task 12's measured step times.
3. Update each pinned tool test to the new layout, keeping what it asserts (a command, an order inside a job, a condition) rather than deleting the assertion.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_push_run_split.py -v`; `timeout 900 python3 tools/tool-tests.py`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows tools/tests
git commit -m "perf(ci): split the push run into parallel jobs"
```

### Task 9: Move fuzz, corpus and the NativeAOT matrix to a nightly sweep

**Files:**
- Create: `.github/workflows/nightly.yml`
- Modify: `.github/workflows/ci.yml` (`on.workflow_call` with the dispatch inputs; the dispatch-only jobs' `if:` conditions; `concurrency.group`)
- Test: `tools/tests/test_nightly_sweep.py`

**Interfaces:**
- Consumes: the push run's job layout (Task 8).
- Produces: `nightly.yml` (Contracts), read by Task 10 and Task 11.

**Items:** 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_nightly_sweep.py::test_nightly_triggers` (unit): asserts `nightly.yml`'s `on` holds `schedule` with one cron whose minute is not `0` and `workflow_dispatch`, and no `push`; fails today (no file).
- `tools/tests/test_nightly_sweep.py::test_nightly_calls_the_sweeps` (unit): asserts jobs calling `./.github/workflows/ci.yml` with `corpus: true`, with `aot: true`, and a matrix job with `fuzz: ${{ matrix.target }}`, `fuzz_minutes: 61`, `max-parallel` at most 20, whose target list is built from `tests/assets/verification/register.json`'s `fuzz.` asset ids (assert the build step reads that file, and that the id list it would produce equals the register's); fails today.
- `tools/tests/test_nightly_sweep.py::test_called_ci_runs_only_the_asked_jobs` (unit): given `ci.yml`, evaluates each job's `if` and each `with:` expression of the `portable` call for four contexts — `event_name=schedule` with `corpus=true` only (asserts `portable` runs with `corpus` true), — `event_name=schedule` with `fuzz=jpeg-decode` only, `event_name=push`, `event_name=workflow_dispatch` with `scenes=true` — by a small evaluator over the conditions' `==`, `!=`, `&&`, `||`, `!` forms, and asserts: the corpus context passes `corpus: true` to `portable`; the fuzz context runs `fuzz` alone; the push runs `portable` and `scenes` only; the scenes dispatch runs `scenes` only; a fifth context, `event_name=schedule` with `aot=true`, runs `aot`; fails today because under `schedule` `portable` runs, `fuzz` does not, and `corpus` evaluates false.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_nightly_sweep.py -v`
Expected: FAIL on all three.

- [ ] **Step 3: Implement**

1. `ci.yml`: add `workflow_call` with the same inputs and types; replace `github.event_name == 'workflow_dispatch'` with `github.event_name != 'push'` in every expression that tests it (job `if`s, the `portable` call's `with:` values, step-level conditions), and make `portable`'s condition `github.event_name == 'push' || (<today's input clause>)`; keep the concurrency group distinct per call (it already includes the inputs).
2. `nightly.yml` per Contracts, with `permissions: contents: read, actions: read` (a called workflow cannot widen the token, ci.yml's `permissions` comment): a `targets` job printing the ids as a JSON output, then the three calling jobs; the fuzz job's existing ledger upload in `ci.yml` stays, so each campaign's ledger lines are an artifact.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_nightly_sweep.py -v`; `timeout 900 python3 tools/tool-tests.py`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows tools/tests/test_nightly_sweep.py
git commit -m "feat(ci): run fuzz, corpus and AOT nightly"
```

### Task 10: Gate 14: Last sweep green

**Files:**
- Create: `tools/gates/sweep_green.py`
- Modify: `docs/dforge/records/2026-12-13-build-server-sharing.md` (append gate 14)
- Test: `tools/tests/test_sweep_green.py`

**Interfaces:**
- Consumes: `nightly.yml` (Contracts).
- Produces: `sweep_green.py` (Contracts).

**Items:** 6
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Each test runs the script in a temp git repository on branch `feat/x` with a PATH stub `gh` answering `run list` from a JSON file by `--branch`/`--event`, and `SWEEP_GREEN_NOW` fixed; the script does not exist today.
- `::test_recent_master_success_is_green`: newest completed master run `success`, created 35 h before now → exit 0, `sweep: green <url>`.
- `::test_branch_dispatch_at_head_is_green`: master newest `failure`, a `workflow_dispatch` run on `feat/x` at `HEAD` `success` → exit 0.
- `::test_failed_master_is_red`: newest completed master run `failure`, no branch run → exit 1, `sweep: red failed <url>`.
- `::test_stale_master_is_red`: success created 37 h ago → exit 1, `sweep: red stale <url>`.
- `::test_missing_is_red`: no runs, `nightly.yml` on the temp repository's `master` → exit 1, `sweep: red missing -`.
- `::test_bootstrap_without_nightly_on_master_is_green`: no `.github/workflows/nightly.yml` in `master`'s tree → exit 0, `sweep: green bootstrap — nightly.yml is not on master`, and the `gh` stub log is empty.
- `::test_no_master_ref_exits_2`: a repository with no `master` branch → exit 2, `sweep_green: no master ref`.
- `::test_in_progress_newest_reads_the_last_completed`: newest master run `in_progress`, the one before `success` 2 h ago → exit 0.
- `::test_branch_dispatch_at_older_commit_does_not_count`: branch dispatch `success` at a commit other than `HEAD`, master `failure` → exit 1.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_sweep_green.py -v`
Expected: FAIL (script missing).

- [ ] **Step 3: Implement**

`tools/gates/sweep_green.py` per Contracts, with `gh run list --workflow nightly.yml --branch <b> [--event workflow_dispatch] --limit 20 --json databaseId,status,conclusion,createdAt,headSha,url`, each call bounded by `timeout=60`. Time it once against the real repository and append `gate 14: <seconds>s` to the Task 1 record (Task 11's budget).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_sweep_green.py -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/gates/sweep_green.py tools/tests/test_sweep_green.py
git add -f docs/dforge/records/2026-12-13-build-server-sharing.md
git commit -m "feat(gates): add the last sweep green gate"
```

### Task 11: Declare tiers, budgets and the suite gates

**Files:**
- Modify: `docs/dforge/gates.md`, `CLAUDE.md` (the CI paragraph, the integration-check rule), `tools/tests/test_gates_manifest.py` (`TITLES`, `FIELDS`)
- Test: `tools/tests/test_verification_speed_acceptance.py`

**Interfaces:**
- Consumes: Task 1 record's gate timings, `sweep_green.py`, `nightly.yml`, the gate commands (Contracts).
- Produces: the manifest dforge reads.

**Items:** 1, 4
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_verification_speed_acceptance.py::test_a1_tiers_and_budgets` (unit): parsing `docs/dforge/gates.md` like `test_gates_manifest.parse`, asserts every gate has `Tier` and `Budget`; gates 4, 6, 10 are `Tier: sweep` with `CI: nightly.yml`; 7, 8, 9 have `Evidence: review`; gates 5, 15, 16 have `CI: ci.yml`; the `branch` budgets with 5, 13, 15 and 16 counted once at 900 s sum to at most 1,800; each script gate's budget is at most twice the `gate <n>: <seconds>s` line of the Task 1 record; the header no longer holds `re-fuzz`; fails today (no `Tier` fields).
- `::test_a2_ci_run_covers_the_suite_gates` (integration): locate dforge's root (`DFORGE_PLUGIN_ROOT`, else the highest version under `~/.claude*/plugins/cache/darkraise/dforge/`; `skipTest` naming the lookup when absent). Set up as `/root/repositories/darkraise-ai-plugins/tests/dforge/ci-run.test.sh` does (lines 40-140): `HOME` a temp directory; a bare `origin` (`git init --bare -b main`) and a clone `repo` with `master` as its first branch; the manifest written to the path `bash <root>/scripts/dforge-path docs gates.md` prints inside `repo` (a copy of this repository's `gates.md`); `.github/workflows/ci.yml` copied; the plan at `docs/dforge/plans/2026-12-13-t.md` holding this plan's header lines (Goal, Spec, Execution, Integration check, CI) and one task; `master` pushed; a branch `feat/t` with one commit changing `src/Darkraise/x.cs`; a PATH stub `gh` that answers `run list --workflow ci.yml --commit <sha>` with `[{"databaseId": 1, "headSha": "<sha>"}]` only when `<sha>` is `repo`'s `HEAD` (it reads `git rev-parse HEAD` there), and `[]` for any other query; `CI_RUN_FIND_SECONDS=1`. Run `bash <root>/scripts/ci-run push docs/dforge/plans/2026-12-13-t.md` in `repo` with a 120 s timeout; asserts lines `covered: tools/test.sh --project core --exclude-trait Category=Corpus` and `covered: python3 tools/tool-tests.py`, and no `local:` line; fails today because no gate carries those commands.
- `::test_a3_no_branch_gate_runs_a_sweep` (unit): asserts no `branch` gate's `Command` contains `fuzz=`, `fuzz_floor.py`, `corpus=true` or `aot=true`, and no plan under `docs/dforge/plans/` dated 2026-12-13 or later names in its `**Integration check:**` a script under `tools/` other than `tools/test.sh` and `tools/tool-tests.py` (a wrapper); fails today because gates 4, 6, 10 have no `Tier`.
- Extend `tools/tests/test_gates_manifest.py`: `TITLES` gains `Last sweep green`, `Core suite`, `Tool tests`; `FIELDS` gains `Paths`, `CI`.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p 'test_verification_speed_acceptance.py' -v`; `… -p test_gates_manifest.py -v`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `gates.md`: per spec §4, each gate gets `Tier` and `Budget` (script gates at most twice the measurement; 5 `900s`; 13 `720s`; 14 per Task 10; 15 and 16 `900s`), `Paths` mirroring each `Applies:` path list (shell patterns, `*` crossing `/`, e.g. `src/Darkraise/*`), `CI: ci.yml` on 5, `CI: nightly.yml` on 4, 6, 10, `Evidence: review` on 7, 8, 9; add gates 14 (`python3 tools/gates/sweep_green.py`, Green `sweep: green`), 15 and 16 (Contracts commands, Green exit 0, `Evidence: exit`, Why naming the push run). Drop "and re-fuzz any target whose source paths changed" from the header; gate 4's Why says the nightly runs the campaigns and the push run keeps the replay rows. Gate 14's Why says it is deleted once the dforge verification-timing release checks sweep gates itself.
2. CLAUDE.md: framework plans name the Core suite command as their `**Integration check:**` and `ci.yml` on their `**CI:**` line, so `ci-run` covers the suites; per-plan wrapper scripts stop. Rewrite the CI paragraph for Task 8's jobs, the `auto/**` trigger and the nightly (Task 9), keeping every fact about dispatch inputs that still holds.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 commands; `timeout 900 python3 tools/tool-tests.py`; `python3 tools/gates/start_gate.py`
Expected: PASS; `start gate: met`.

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/gates.md
git add CLAUDE.md tools/tests
git commit -m "docs(gates): declare tiers, budgets and suite gates"
```

### Task 12: Prove the push run and local targets

**Files:**
- Create: `docs/dforge/records/2026-12-13-verification-speed-demos.md`
- Modify (only for shard rebalancing): `.github/workflows/portable-tests.yml`; `docs/dforge/registers/2026-12-13-verification-speed.md` (row 2 note without the `auto/**` consent; a follow-up row for the first `master` nightly)

**Interfaces:**
- Consumes: every earlier task.
- Produces: the demo record behind A7, A8 and A12.

**Items:** 2, 3, 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because this task runs the demos A7, A8 and A12; Task 8's partition test guards any shard rebalancing**

- [ ] **Step 2: Local demos**

A8: `/usr/bin/time -f %e python3 tools/tool-tests.py` three times; record each total (target at most 120 s). A12: in this worktree, five rounds of a reference-assembly edit (Contracts) followed by the focused build timing (Contracts) and then `tools/test.sh --project core VerificationAssetsPointer --no-build` to show the run passes; record the median (target at most 15 s, against the Task 1 record's `focused build before` and the spec's 39-54 s). Revert the edits; run `dotnet build-server shutdown` at the end.

- [ ] **Step 3: Push run demos**

Merge `master` into the branch if it moved (gate 1). Push with `ALLOW_PUSH=1 git push -u origin feat/framework-verification-speed`, wait with `tools/ci-wait.sh --event push`, and read every job's duration (`gh run view <id> --json jobs`). Over target (a run over 900 s or a job over 12 minutes): rebalance the shard namespaces by the measured times, re-run Task 8's tests, commit `perf(ci): rebalance the test shards`, push again. Record three consecutive runs that meet A7. For the `auto/**` run, ask the owner for consent to push `auto/framework-verification-speed`; without it, set row 2's note in `docs/dforge/registers/2026-12-13-verification-speed.md` to the missing run and leave the row `verify`. `nightly.yml` cannot be dispatched before it is on `master` (Assumptions): dispatch its legs through `ci.yml` on the branch instead, `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` and the gate 10 `aot=true` command, and record both run URLs and conclusions; gate 14 is green by its bootstrap rule at this merge, and add a register row `Dispatch nightly.yml on master right after the merge (gh workflow run nightly.yml --ref master) and record its URL and conclusion` in state `open`.

- [ ] **Step 4: Write the record**

The record lists each demo's measurements with run URLs and the verdict per statement (A7, A8, A12: met or not, with the numbers).

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/records/2026-12-13-verification-speed-demos.md docs/dforge/registers/2026-12-13-verification-speed.md
git commit -m "docs(records): record the verification speed demos"
```
