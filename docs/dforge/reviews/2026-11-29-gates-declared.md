# Review record: 2026-11-29-gates-declared

Plan: docs/dforge/plans/2026-11-29-gates-declared.md
Retained: 2026-11-29

Review depth: standard (spec)
Final review: fix-wave plan written to .dforge/sdd/2026-11-29-gates-declared/final-fix-plan.md (one list; waiting for QA before the wave)
Acceptance QA: complete — 16 pass, 2 fail, 0 flaky, 0 cannot-test, 3 demo
Final review: QA complete; fix wave next per final-fix-plan.md (items 1-14 fix, Reject list for the re-review); no seat running
Final review: fix wave committed (db3b77a46..52ec565ce, items 1-14; REJECTED A16 rows and two lens findings in final-fix-report.md); pushed; scoped re-review next (FIX_BASE 065c76f34)
Final review: scoped re-review 065c76f34..52ec565ce — 14 addressed, 5 rejections upheld (fuzz_floor sourcePaths x3, corpus skip, A16); 1 Important open: the A16 model test fails 3 rows and turns push run 46226459111 red (Tool tests)
Final review: gates rerun at 68aabb980 (base a8385b20e): 1 contains master; 2 no new project; 3 conformance pending: none (png); 4 fuzz floor: met (4 targets); 5 push run 46226828910 exit 0 (Integration check suite pass); 6 corpus dispatch 46226835511 exit 0, Corpus tests success; 7 unchanged since Task 11 (no parser or decoder in the fix wave), judged green; 8 skipped (no public type added under src/); merged-tree check 7059 passed, 1 failed (known ColorRows host failure)
final review lens security — 0 Critical, 1 Important, 0 Minor; fixed 0, rejected 1
final review lens silent-failures — 0 Critical, 2 Important, 0 Minor; fixed 0, rejected 2
final review lens test-quality — 0 Critical, 4 Important, 0 Minor; fixed 4, rejected 0
final review lens code-quality — 0 Critical, 2 Important, 0 Minor; fixed 1, rejected 1; parts lang-bash=1,lang-csharp=0,lang-python=1,type-design=0,docs-comments=0
Test ratio: 2413 test / 422 code lines (a8385b2..68aabb9)
Final review: clean (commits a8385b2..68aabb9)

## Amendments

## A1 — Task 11
Reason: Concurrent campaigns on one commit make `ci-dispatch.sh` refuse and make `ci-wait.sh --event workflow_dispatch` read the other campaign's run.
Cost if wrong: Campaigns serialised; about two extra pool hours.
### Old
````text
2. For each of `png-decode`, `tiff-ifd`, `riff`, `isobmff`: `gh workflow run ci.yml --ref feat/gates-declared -f fuzz=<id> -f fuzz_minutes=61`; wait with `tools/ci-dispatch.sh`'s run-id approach or `tools/ci-wait.sh --event workflow_dispatch`; download the artifact (`gh run download <id>`), then `python3 tools/fuzz/run.py take <artifact dir>` as the fuzz README says. Two campaigns may run at once (two pool hosts). A finding stops the task: record it, debug it, and repeat the target's campaign after the fix (Global Constraints).
````
### New
````text
2. For each of `png-decode`, `tiff-ifd`, `riff`, `isobmff`, at most two at a time (two pool hosts): read the existing ids with `gh run list --workflow ci.yml --event workflow_dispatch --commit "$(git rev-parse HEAD)" --json databaseId --jq '.[].databaseId'`; dispatch `gh workflow run ci.yml --ref feat/gates-declared -f fuzz=<id> -f fuzz_minutes=61`; poll the same list every 10 s (up to 300 s) until exactly one new id appears, which is this campaign's run id, and dispatch the next campaign only after that; wait with `tools/ci-wait.sh --run <run id>` as a background task; download the artifact (`gh run download <run id>`), then `python3 tools/fuzz/run.py take <artifact dir>` as the fuzz README says. While another campaign of the same commit is in flight, use neither `tools/ci-dispatch.sh` (it refuses two new runs) nor `tools/ci-wait.sh --event workflow_dispatch` (it reads the newest run, not this campaign's). A finding stops the task: record it, debug it, and repeat the target's campaign after the fix (Global Constraints).
````

## A2 — Task 1
Reason: A14 requires exactly one CS1591, at the `IO` path, and the owner's commit convention has no `build` type.
Cost if wrong: One extra core rebuild.
### Old
````text
   Expected: the build fails, and `rg "error CS1591" /tmp/claude-0/cs1591-probe.log | sed 's/ \[.*//' | sort -u` prints CS1591 lines only for paths under `src/Darkraise/IO/`, `GatesProbe.cs` among them, and none under `src/Darkraise/Imaging/Formats/` (MSBuild double-emits; `sort -u` folds the pairs).
6. If CS1591 is reported outside `IO`, or not at all, the mechanism fails: stop and take the fallback through the ruling seat (decision 4 named the reflection test as the fallback; amend the plan with `scripts/plan-amend`).
7. Delete both probe files. Record the probe's distinct CS1591 lines in the ledger note.

- [ ] **Step 3: Implement**

1. Create the same `.editorconfig` in `src/Darkraise/Imaging/Codecs` and `src/Darkraise/Imaging/Pixels`.
2. Build core as in Step 2.5. For each distinct CS1591 reported under the three folders, write a doc comment that states what the member is or does in the existing XML-doc style of its file; change no code.

- [ ] **Step 4: Run the build and the Task check**

Run: the Step 2.5 build, then the Task check.
Expected: the build has 0 errors and 0 warnings; the Task check passes.

- [ ] **Step 5: Commit**

```bash
git add .editorconfig src/Darkraise/Darkraise.csproj src/Darkraise/Imaging/Codecs src/Darkraise/Imaging/Pixels src/Darkraise/IO
git commit -m "build(core): make CS1591 a per-folder error"
````
### New
````text
   Expected: the build fails, and `rg "error CS1591" /tmp/claude-0/cs1591-probe.log | sed 's/ \[.*//' | sort -u` prints exactly one line, at `src/Darkraise/IO/GatesProbe.cs`, and none under `src/Darkraise/Imaging/Formats/` (MSBuild double-emits; `sort -u` folds the pairs). If it also prints lines for other files under `src/Darkraise/IO/` and nowhere else, document those members as Step 3.2 says, rerun Step 2.5, and repeat until `GatesProbe.cs` is the only line (A14 asks for exactly one).
6. If CS1591 is reported outside `IO`, or not at all, the mechanism fails: stop and take the fallback through the ruling seat (decision 4 named the reflection test as the fallback; amend the plan with `scripts/plan-amend`).
7. Delete both probe files. Record the probe's final distinct CS1591 line in the ledger note.

- [ ] **Step 3: Implement**

1. Create the same `.editorconfig` in `src/Darkraise/Imaging/Codecs` and `src/Darkraise/Imaging/Pixels`.
2. Build core as in Step 2.5. For each distinct CS1591 reported under the three folders, write a doc comment that states what the member is or does in the existing XML-doc style of its file; change no code.

- [ ] **Step 4: Run the build and the Task check**

Run: the Step 2.5 build, then the Task check.
Expected: the build has 0 errors and 0 warnings; the Task check passes.

- [ ] **Step 5: Commit**

```bash
git add .editorconfig src/Darkraise/Darkraise.csproj src/Darkraise/Imaging/Codecs src/Darkraise/Imaging/Pixels src/Darkraise/IO
git commit -m "chore(core): make CS1591 a per-folder error"
````

## A3 — Task 3
Reason: Four of the eight flakes already carry `Category=Timing` (`RestClientBodyTimeoutTests.cs:304`, `AskpassServerTests.cs:314`, `EditorServerTests.cs:362`, `CrawlClientTests.cs:848`), so the "seven unmarked" count and two Files entries are wrong; the created test file is unlisted; the commit has no scope.
Cost if wrong: None; the test still asserts all eight.
### Old
````text
**Files:**
- Modify: `tests/Darkraise.Tests/Net/Http/RestClientBodyTimeoutTests.cs` (`StreamingBody_DefaultTimeoutAllowsAProgressingBodyToOutliveIt`, `ResponseHeaders_StallObservesDeadline`)
- Modify: `tests/Darkraise.Tests/Git/AskpassServerTests.cs` (`A_failing_pipe_creation_is_retried_rather_than_ending_the_server`)
- Modify: `tests/Darkraise.Tests/Git/GitWriteSuppressionTests.cs` (`A_queued_write_under_suppression_ends_in_one_full_refresh`)
- Modify: `tests/Darkraise.Tests/Imaging/Kernels/TileJobsTests.cs` (`PreCancelledToken_ThrowsOceWithoutHanging`)
- Modify: `tests/Darkraise.Tests/Git/EditorServerTests.cs` (`The_server_keeps_listening_after_failing_to_create_a_pipe_instance`)
- Modify: `tests/Darkraise.Tests/Git/Sourced11HardeningAcceptanceTests.cs` (`A17_an_outside_work_tree_edit_inside_the_grace_window_after_an_index_only_write_is_reported`)
- Modify: `tests/Darkraise.Tests/Games/DontStarve/Anim/Scml/DstAnimScml.acceptance.cs` (`a16_no_scml_path_starts_a_process`)
- Modify: `tests/Darkraise.Tests/Games/DontStarve/Anim/DstCorpus.cs` (`RequireInstall`)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 10

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Portability/TimingTraitTests.cs::The_tracked_pool_flakes_are_timing_gated` (unit): reflects over the eight tracked flakes by declaring type and method name (the seven listed in this task's Files except `a16`, plus `CrawlClientTests.RobotsLoad_QueuedAdmissionAndSchedulingRetainFullTransportBudget`, already Timing at `CrawlClientTests.cs:848`), and asserts each carries `[Trait("Category", "Timing")]` on the method or its class; fails today for the seven unmarked ones.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check with the filter `FullyQualifiedName~TimingTraitTests`.
Expected: FAIL listing seven methods.

- [ ] **Step 3: Implement**

1. Add `[Trait("Category", "Timing")]` to each of the seven unmarked methods.
````
### New
````text
**Files:**
- Create: `tests/Darkraise.Tests/Portability/TimingTraitTests.cs`
- Modify: `tests/Darkraise.Tests/Net/Http/RestClientBodyTimeoutTests.cs` (`ResponseHeaders_StallObservesDeadline`)
- Modify: `tests/Darkraise.Tests/Git/GitWriteSuppressionTests.cs` (`A_queued_write_under_suppression_ends_in_one_full_refresh`)
- Modify: `tests/Darkraise.Tests/Imaging/Kernels/TileJobsTests.cs` (`PreCancelledToken_ThrowsOceWithoutHanging`)
- Modify: `tests/Darkraise.Tests/Git/Sourced11HardeningAcceptanceTests.cs` (`A17_an_outside_work_tree_edit_inside_the_grace_window_after_an_index_only_write_is_reported`)
- Modify: `tests/Darkraise.Tests/Games/DontStarve/Anim/Scml/DstAnimScml.acceptance.cs` (`a16_no_scml_path_starts_a_process`)
- Modify: `tests/Darkraise.Tests/Games/DontStarve/Anim/DstCorpus.cs` (`RequireInstall`)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 10

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Portability/TimingTraitTests.cs::The_tracked_pool_flakes_are_timing_gated` (unit): reflects over the eight tracked flakes by declaring type and method name (`RestClientBodyTimeoutTests.StreamingBody_DefaultTimeoutAllowsAProgressingBodyToOutliveIt` and `RestClientBodyTimeoutTests.ResponseHeaders_StallObservesDeadline`, `AskpassServerTests.A_failing_pipe_creation_is_retried_rather_than_ending_the_server`, `GitWriteSuppressionTests.A_queued_write_under_suppression_ends_in_one_full_refresh`, `TileJobsTests.PreCancelledToken_ThrowsOceWithoutHanging`, `EditorServerTests.The_server_keeps_listening_after_failing_to_create_a_pipe_instance`, `Sourced11HardeningAcceptanceTests.A17_an_outside_work_tree_edit_inside_the_grace_window_after_an_index_only_write_is_reported`, `CrawlClientTests.RobotsLoad_QueuedAdmissionAndSchedulingRetainFullTransportBudget`), and asserts each carries `[Trait("Category", "Timing")]` on the method or its class; four already do (`StreamingBody_…`, `A_failing_pipe_creation_…`, `The_server_keeps_listening_…`, `RobotsLoad_…`), so it fails today for the four unmarked ones.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check with the filter `FullyQualifiedName~TimingTraitTests`.
Expected: FAIL listing four methods: `ResponseHeaders_StallObservesDeadline`, `A_queued_write_under_suppression_ends_in_one_full_refresh`, `PreCancelledToken_ThrowsOceWithoutHanging`, `A17_an_outside_work_tree_edit_inside_the_grace_window_after_an_index_only_write_is_reported`.

- [ ] **Step 3: Implement**

1. Add `[Trait("Category", "Timing")]` to each of the four unmarked methods named in Step 2.
````

## A4 — Task 5
Reason: "Imports `code_hash` … by path, with `--repo` as the repository" can be read as loading `run.py` from the temporary repository, which has none; and `code_hash` raises on a path missing at HEAD.
Cost if wrong: None; this is a clarification.
### Old
````text
2. `tools/gates/fuzz_floor.py`: imports `code_hash` from `tools/fuzz/run.py` by path (`importlib.util`, with `--repo` as the repository) and applies every rule of the Contracts entry, in its order: register, per-line validity, `runId` grouping, findings, sum, output, exit code.
````
### New
````text
2. `tools/gates/fuzz_floor.py`: loads `run.py` from its own checkout (`Path(__file__).resolve().parents[1] / "fuzz" / "run.py"` through `importlib.util.spec_from_file_location`), never from `--repo` (the tests' temporary repositories hold no `tools/`), and calls `run.code_hash(<--repo path>, sourcePaths)` only after `git cat-file -e HEAD:<path>` succeeded for every path of the line (`code_hash` raises on a missing path); it applies every rule of the Contracts entry, in its order: register, per-line validity, `runId` grouping, findings, sum, output, exit code.
````

## A5 — Task 7
Reason: `ci-wait.sh` sends every `gh` query through `--jq`, which a fake that only reads a JSON scenario cannot answer; whether the pool hosts have a `jq` binary is unknown.
Cost if wrong: The filter table needs an edit whenever a script's filter changes.
### Old
````text
- Create: `tools/tests/fixtures/fake-gh/gh` (an executable fake reading a JSON scenario file named by `FAKE_GH_SCENARIO`)
````
### New
````text
- Create: `tools/tests/fixtures/fake-gh/gh` (an executable Python fake reading a JSON scenario file named by `FAKE_GH_SCENARIO`; it answers `--jq` by applying the filter to the response JSON through a table keyed by the exact filter strings `ci-wait.sh` and `ci-dispatch.sh` pass, and exits 99 naming any filter not in the table, so the tests need no `jq` binary and a changed filter fails loudly)
````

## A6 — Task 9
Reason: Package validation runs in `pack`, so the properties set only on restore validate nothing; `dotnet restore` documents no `-c` option; the register edit is not listed in Files; the commit type `ci` is outside the owner's convention.
Cost if wrong: Two redundant properties on one pack line.
### Old
````text
**Files:**
- Modify: `.github/workflows/publish.yml` (the pack step)
- Modify: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 6

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `test_workflows.py::test_patch_tags_validate_the_package_api` (unit): reads the `run` text of `publish.yml`'s pack step and asserts four facts: it contains the literal regex `^2\.(\d+)\.([1-9]\d*)(-.+)?$` matched against `$env:VERSION`; inside an `if ($baseline)` block it contains a `dotnet restore $project` line carrying `-p:EnablePackageValidation=true` and `-p:PackageValidationBaselineVersion=$baseline`; that block precedes the step's `dotnet pack` line; and `EnablePackageValidation` occurs nowhere else in `publish.yml`, `ci.yml` or `portable-tests.yml`; fails today because the step has none of it (A16).

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_workflows.py -v`
Expected: FAIL.

- [ ] **Step 3: Implement**

In the PowerShell pack step, set `$baseline = "2.$($Matches[1]).0"` when `$env:VERSION -match` that regex (else `$null`); inside the per-project loop, `if ($baseline)` run `dotnet restore $project -c Release -p:EnablePackageValidation=true -p:PackageValidationBaselineVersion=$baseline` and throw on a non-zero exit, before that project's `dotnet pack ... --no-build`. Set `docs/dforge/registers/2026-11-29-gates-declared.md` row 7's note to name this step.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/publish.yml tools/tests/test_workflows.py
git add -f docs/dforge/registers/2026-11-29-gates-declared.md
git commit -m "ci(publish): validate the API on patch tags"
````
### New
````text
**Files:**
- Modify: `.github/workflows/publish.yml` (the pack step)
- Modify: `tools/tests/test_workflows.py`
- Modify: `docs/dforge/registers/2026-11-29-gates-declared.md` (row 7's note, through `scripts/register`)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 6

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `test_workflows.py::test_patch_tags_validate_the_package_api` (unit): reads the `run` text of `publish.yml`'s pack step and asserts five facts: it contains the literal regex `^2\.(\d+)\.([1-9]\d*)(-.+)?$` matched against `$env:VERSION`; inside an `if ($baseline)` block it contains a `dotnet restore $project` line carrying `-p:Configuration=Release`, `-p:EnablePackageValidation=true` and `-p:PackageValidationBaselineVersion=$baseline`, followed in the same block by a `dotnet pack $project --no-build` line carrying the same two validation properties; the `dotnet pack` line of the no-baseline path carries neither; and `EnablePackageValidation` occurs nowhere in `publish.yml` outside the pack step, nor anywhere in `ci.yml` or `portable-tests.yml`; fails today because the step has none of it (A16).

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_workflows.py -v`
Expected: FAIL.

- [ ] **Step 3: Implement**

In the PowerShell pack step, set `$baseline = "2.$($Matches[1]).0"` when `$env:VERSION -match` that regex (else `$null`). Inside the per-project loop, when `$baseline` is set: run `dotnet restore $project -p:Configuration=Release -p:EnablePackageValidation=true -p:PackageValidationBaselineVersion=$baseline` (restore takes no `-c`) and throw on a non-zero exit, then `dotnet pack $project --no-build -c Release -o packages -p:Version=$env:VERSION -p:EnablePackageValidation=true -p:PackageValidationBaselineVersion=$baseline` (validation runs in pack; the restore only fetches the baseline). Otherwise the existing `dotnet pack` line runs unchanged. Keep the existing throw on a pack failure. Set row 7's note with `scripts/register set docs/dforge/registers/2026-11-29-gates-declared.md 7 deferred --note "publish.yml Pack step: restore fetches the 2.<n>.0 baseline, pack validates; first run on v2.0.1"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/publish.yml tools/tests/test_workflows.py
git add -f docs/dforge/registers/2026-11-29-gates-declared.md
git commit -m "chore(publish): validate the API on patch tags"
````

## A7 — Header
Reason: Read literally, gate 8 applies to public test classes, which can never meet its Green, and that contradicts Task 11's "gate 8 skipped".
Cost if wrong: Gate 8 is judged instead of skipped on epics that add only test types.
### Old
````text
  - 8 **Documentation** — Command `true`; Evidence judgment; Applies a public type added; Green: each new public type is in a folder whose `.editorconfig` makes CS1591 an `error`, and each new module has a section in its folder's `README.md` whose sample equals the test body between `// README:<name>` and `// README:end`, checked by a test as `CodecDocumentationTests` does for `src/Darkraise/Imaging/README.md`; Why: R7.
````
### New
````text
  - 8 **Documentation** — Command `true`; Evidence judgment; Applies a public type added under `src/`; Green: each new public type is in a folder whose `.editorconfig` makes CS1591 an `error`, and each new module has a section in its folder's `README.md` whose sample equals the test body between `// README:<name>` and `// README:end`, checked by a test as `CodecDocumentationTests` does for `src/Darkraise/Imaging/README.md`; Why: R7.
````

## A8 — Header
Reason: The Global Constraints require an explicit timeout on every dev-host build and test, but the Task check's Python tests and build have none.
Cost if wrong: A slow cold build exceeds 1200 s and is rerun.
### Old
````text
**Task check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'python3 -m unittest discover -s tools/tests && dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Imaging.Tests|FullyQualifiedName~DstAnimScml"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: a namespace filter on the suite's own executable plus the tool tests, on the dev host under the memory cap (spec decision 8)
````
### New
````text
**Task check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 600 python3 -m unittest discover -s tools/tests && timeout 1200 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Imaging.Tests|FullyQualifiedName~DstAnimScml"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: a namespace filter on the suite's own executable plus the tool tests, on the dev host under the memory cap (spec decision 8)
````
