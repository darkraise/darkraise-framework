# Gates Declared Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Declare `docs/dforge/gates.md`, the eight gates every epic passes before merge (R1, R2, R3 per target, R5, R6, R7), with the scripts, build configuration and fixes that let each gate run and go green.

**Architecture:** Gates 1 to 4 are local git and file checks (two new Python scripts under `tools/gates/` and a committed project list); gates 5 and 6 wait on CI runs of the pushed branch (`tools/ci-wait.sh --event push`, a new `tools/ci-dispatch.sh`); gates 7 and 8 are review judgments. Supporting changes make the checks meaningful: CS1591 as a per-folder build error, narrower fuzz-target source paths plus `sourcePaths` in ledger lines, an origin-header scan, package validation on patch tags, and three fixes that would otherwise keep a CI gate red (PNG `tbbn0g04`, `a16`, eight pool flakes).

**Tech Stack:** Python 3 (stdlib `unittest`), bash, `gh` 2.46.0, C# / .NET 10 xUnit v3 on Microsoft Testing Platform, GitHub Actions YAML, `.editorconfig` severities.

**Spec:** docs/dforge/specs/2026-11-29-gates-declared-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 6 (Tasks 1 and 7), which the floor table puts on Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'python3 -m unittest discover -s tools/tests && dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Imaging.Tests|FullyQualifiedName~DstAnimScml"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: a namespace filter on the suite's own executable plus the tool tests, on the dev host under the memory cap (spec decision 8)

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/gates-declared && tools/ci-wait.sh --event push`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** the spec, the register and this plan are committed on `master` in the primary checkout (`git add -f`); then `git worktree add ../darkraise-framework-gates-declared -b feat/gates-declared master` (spec `Worktree: worktree`). Task 2 fetches the PNG conformance corpus there with `git lfs pull --include "tests/assets/verification/conformance/png/**"`; the local checkout holds LFS pointers only. Nothing else is installed; the first Task check restores and builds.

**Plan review:** 2026-11-29 — dforge:judge-opus — executability 11 / coherence 15 / coverage 15 / assumptions 14 (round 1)

## Global Constraints

- Builds and tests on the dev host run only under the memory cap of the Task check line, with an explicit timeout, and are followed by `dotnet build-server shutdown` (spec decision 8). Pushes go only to `feat/gates-declared` with `ALLOW_PUSH=1`; `master` and tags are never pushed.
- Core (`src/Darkraise`) references only the BCL and keeps `TreatWarningsAsErrors` at `latest-recommended`; no package reference, native import or new project is added.
- File-scoped namespaces. `csharpier format <files>` (printWidth 130) on every C# file touched; never `dotnet csharpier`.
- Python scripts use the standard library only and run as `python3 <path>`; their tests live in `tools/tests/test_<name>.py` and run under `python3 -m unittest discover -s tools/tests`.
- A test never reads the owner's git config: tests that build temporary repositories set `GIT_CONFIG_GLOBAL=/dev/null`, `GIT_CONFIG_NOSYSTEM=1`, and an author name and email in the environment.
- A fuzz campaign runs only after every change under that target's `SourcePaths` has landed; a later change under those paths repeats it (spec §3.4).
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no attribution line. `docs/dforge` is git-ignored: files there need `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open; convert with `cygpath -m` first.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool; normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`; pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value; pass it in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` fails; import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument; write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`; use `date -r <epoch>` or compute in awk.
- macOS: BSD `readlink` lacks `-f` before macOS 12.3; resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Ledger field `sourcePaths`** (Task 5 writes, Task 5's `fuzz_floor.py` reads): every new line of `tests/assets/verification/fuzz/<id>/campaigns.jsonl` carries `"sourcePaths": [...]`, the target's `SourcePaths` from `darkraise-fuzz list`, in that order, as repository-relative strings. `code_hash(repo, source_paths)` in `tools/fuzz/run.py` is unchanged and is the one hash function.
- **`tools/gates/fuzz_floor.py`** (Task 5; gate 4): `python3 tools/gates/fuzz_floor.py [--repo <path>]`.
  - Targets: every asset of `tests/assets/verification/register.json` whose `id` is `fuzz.<id>`; its ledger is `tests/assets/verification/fuzz/<id>/campaigns.jsonl` (a missing file means no lines).
  - A line is **valid** when it carries a non-empty `sourcePaths`, every path in it exists at HEAD (`git cat-file -e HEAD:<path>`), and `run.code_hash(repo, sourcePaths)` equals its `codeHash`. A line whose path is missing prints `<id>: <path> missing at HEAD (line <runId> not counted)` and is not valid.
  - Lines are grouped by `runId`: identical lines count once; two lines with one `runId` that differ in `codeHash`, `cpuSeconds` or `findings` are a conflict.
  - A target **meets the floor** when no valid line has `findings` > 0 and the valid lines' `cpuSeconds` sum to at least 3600.
  - Output, one line per target in register order: `<id>: <seconds> s at <hash7>` (`<seconds>` with one decimal, `<hash7>` the first 7 hex digits of the valid lines' `codeHash`) or `<id>: below floor — <reason>`, reason exactly one of `no valid ledger line`, `<n> s of 3600` (`<n>` the floor of the clean sum), `findings at the current hash` (checked first).
  - Exit 0 with last line `fuzz floor: met (<n> targets)`; exit 1 when any target is below; exit 2 with a stderr message for a `runId` conflict, uncommitted changes (`git status --porcelain -- <paths>`) under any path of a valid line, a register with no `fuzz.` asset, or a register or ledger line that is not valid JSON.
- **`tools/gates/conformance_pending.py`** (Task 6; gate 3): `python3 tools/gates/conformance_pending.py [--base <sha> | --all] [--repo <path>]`, also reading `GATES_BASE` (`all` or a sha). Lists `<format>/<case id>: <pending>`, exit 1; else `conformance pending: none (<comma-separated formats, or "no format touched">)`, exit 0; exit 2 on an unparsable manifest or a format with no same-named folder under `src/Darkraise/Imaging/Codecs/`.
- **`GATES_BASE`** (gates.md prose, Task 10): the caller exports `GATES_BASE=<sha|all>` before each `Command` when it names a base.
- **`tools/ci-wait.sh`** (Task 7): `tools/ci-wait.sh [--until-started] [--event <push|workflow_dispatch>] [--run <id>] [<sha>]`. Existing exit codes unchanged (0, 1, 2, 3). On exit 1 it prints `gh run view <id> --log-failed` output after the job lines.
- **`tools/ci-dispatch.sh`** (Task 7; gate 6): `tools/ci-dispatch.sh [--expect-step <name>] <input>=<value>...`. Exit 2 without dispatching on a detached HEAD or when `git ls-remote origin refs/heads/<branch>` is not HEAD; otherwise it reads the ids of `workflow_dispatch` runs of HEAD, dispatches, and polls every 10 s up to 300 s until new ids appear: none in 300 s, exit 2 `no dispatch run appeared`; more than one new id, exit 2 `ambiguous dispatch runs: <ids>` (a concurrent dispatch of the same commit cannot be told apart, so the script refuses rather than adopt one); exactly one, the exit code of `ci-wait.sh --run <id>`, except exit 1 when `--expect-step` names a step that did not conclude `success` in any job of that run.
- **`tools/gates/src-projects.txt`** (Task 10; gate 2): the output of `git ls-files 'src/*.csproj' | LC_ALL=C sort`, one path per line, trailing newline.
- **`docs/dforge/gates.md` content** (Task 10). Opening prose, three sentences: when the caller names a base, export `GATES_BASE=<sha|all>` before each `Command`; gates 5 and 6 are evaluated on a pushed `feat/**` branch whose tree is the merge result, which gate 1 enforces (a branch waiting while another merges must merge `master`, push again and re-fuzz any target whose source paths changed); a milestone close runs the gates from a `feat/**` branch created at `master`'s commit, with `GATES_BASE=all`. Every gate has `Tier: branch` by omission and no `Known-flaky`.
  - **Programme paths** (gates 4, 5): `src/Darkraise/`, `tests/`, `tools/`, `.github/`, `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.editorconfig`, `Darkraise Framework.slnx`.
  - **Corpus paths** (gate 6): `src/Darkraise/Imaging/`, `src/Darkraise/IO/`, `src/Darkraise/Games/DontStarve/`, `tests/assets/verification/`, `tests/Darkraise.Imaging.Testing/`, `tests/Darkraise.Tests/Imaging/`, `tests/Darkraise.Tests/Games/DontStarve/`, `tools/conformance/`, `tools/lfs-include.py`, `.github/workflows/`.
  - 1 **Branch contains master** — Command `git merge-base --is-ancestor master HEAD && echo "contains master"`; Green `contains master`; Evidence output; Applies always; Why: R1-R7 are judged on the tree that merges, so a branch must hold `master` before its CI gates count.
  - 2 **No new project** — Command `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt && echo "no new project"`; Green `no new project`; Evidence output; Applies always; Why: R1 keeps every programme module in core; a new line in `src-projects.txt` needs the owner's ruling under programme constraint 1 (a module needing a specific environment or a third-party library may live elsewhere), recorded in the epic's register.
  - 3 **Conformance pending marks** — Command `python3 tools/gates/conformance_pending.py`; Green `conformance pending: none`; Evidence output; Applies always; Why: R5, no deviation from the reference is merged for a format the change touches; a change to shared code (`Imaging/Codecs/Dct/`, `IO/Compression/`, `Imaging/Pixels/`) touches no format and is covered by gates 5 and 6; the epic that first breaks the `Codecs/<Format>/` naming extends the mapping.
  - 4 **Fuzz floor** — Command `python3 tools/gates/fuzz_floor.py`; Green `fuzz floor: met`; Evidence output; Applies changes under the programme paths; Why: R2 and R3, each target's current code has had at least one clean hour; satisfy it per target with `gh workflow run ci.yml --ref <branch> -f fuzz=<id> -f fuzz_minutes=61`, `python3 tools/fuzz/run.py take <artifact dir>`, and a commit of the ledger line; the full 24 hours belong to M13.
  - 5 **Push run green** — Command `tools/ci-wait.sh --event push`; Green exit 0; Evidence exit; Applies changes under the programme paths; Why: the push run enforces the core build at zero warnings with CS1591 an error in the documented folders (R1, R7), `CorePortabilityTests` (R1), the fuzz replay rows (R2, R3), the commit-gate conformance rows (R5) and the origin-header scan (R6); a push that got no run is remedied by pushing an empty commit; a red run prints its failed log.
  - 6 **Full corpus** — Command `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true`; Green exit 0; Evidence exit; Applies changes under the corpus paths; Why: R5, the `Category=Corpus` tests and every conformance gate run only in this dispatch.
  - 7 **Untrusted-input contract** — Command `true`; Evidence judgment; Applies a parser or decoder of external input added or changed; Green: for each such parser or decoder, the reviewer names the line where each declared size (dimensions, pixel count, frame count, decompressed size, nesting depth) is checked against a caller-settable cap before the allocation it sizes, the `CancellationToken` check in each row, block or object loop, and that malformed input fails only with a `FileFormatException` subclass; and gate 4 covered the target that reaches it; Why: R2's three clauses are not all machine-checked.
  - 8 **Documentation** — Command `true`; Evidence judgment; Applies a public type added; Green: each new public type is in a folder whose `.editorconfig` makes CS1591 an `error`, and each new module has a section in its folder's `README.md` whose sample equals the test body between `// README:<name>` and `// README:end`, checked by a test as `CodecDocumentationTests` does for `src/Darkraise/Imaging/README.md`; Why: R7.

## Assumptions (evidence)

- Per-path `.editorconfig` severity for CS1591, including a nested `.editorconfig`, takes effect once core's `NoWarn` entry is gone: unverified — Task 1 verifies it.
- `gh` 2.46.0 on the dev host offers no way for `gh workflow run` to print the run id (`gh --version`, `gh workflow run --help`, 2026-11-29: no output or JSON flag for the created run), so `ci-dispatch.sh` always uses the before/after run-id difference the spec gives as its fallback.
- Both pool test steps exclude `Category=Timing`, the push step and the Corpus step (`.github/workflows/portable-tests.yml:71`, `:79`), so a Timing trait removes a test from gates 5 and 6.
- The PNG conformance files are LFS pointers in the local checkout (`file tests/assets/verification/conformance/png/cases/PngSuite.png`: "ASCII text", 2026-11-29); the conformance theory skips unfetched rows, so Task 2 fetches the PNG corpus before running it.
- The keyed-gray behaviour is pinned by the decoder's own header comment (`src/Darkraise/Imaging/Codecs/Png/PngNativeRows.cs:8-9`) and by `ExpectedNative` in `tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs:391`; the change touches both.
- The four targets list `tests/Darkraise.Imaging.Testing/Fuzzing` as a directory (`PngDecodeTarget.cs:53`, `TiffIfdTarget.cs:37`, `RiffTarget.cs:35`, `IsoBmffTarget.cs:62`) and `ContainerTargetTests.cs:22`, `:49` pin that entry.
- git-lfs is installed on the dev host (`git lfs version`: git-lfs/3.6.1, 2026-11-29).
- Each target's harness files (`tests/Darkraise.Imaging.Testing/Fuzzing`, 2026-11-29): every target uses `FuzzTarget.cs` (`FuzzTarget`, `FuzzBudgets`, `FuzzContext`); `FuzzOracle.cs`, which runs every target, uses `ContractSink.cs` and `FuzzVerdict.cs`; only `png-decode` also uses `PngCrcRepair.cs` and `ContractSink` directly; no target uses `ContainerSeeds.cs`, `FuzzCli.cs`, `FuzzTargets.cs` or `SelfTestTargets.cs` on its run path.
- `a16`'s framework folder holds 13 `.cs` files and the test asserts `files.Count > 15` over framework plus modder files (`DstAnimScml.acceptance.cs:1184`); `DstCorpus.RequireInstall` holds the only skip-or-fail logic (`DstCorpus.cs:11-23`).
- Plan review round 1 scored executability 11 (borderline); the round cap is 1, so its Important findings were fixed in place and execution proceeds with no second round.
- `systemd-run --scope` with memory and CPU limits works on this host for builds (`/usr/bin/systemd-run`; used by `docs/dforge/plans/2026-11-29-data-architecture.md`'s Task check in its worktree).

## Task index

1. Make CS1591 a per-folder build error
2. Fix PNG keyed-gray decoding
3. Make the CI gates deterministic
4. Narrow the fuzz targets' source paths
5. Record source paths and check the fuzz floor
6. Check conformance pending marks
7. Add dispatch-and-wait to the CI scripts
8. Scan every ported-file header
9. Validate the package API on patch tags
10. Declare the gates
11. Fuzz the targets and run the gates

---

### Task 1: Make CS1591 a per-folder build error

**Files:**
- Modify: `src/Darkraise/Darkraise.csproj` (the `<NoWarn>$(NoWarn);CS1591</NoWarn>` line)
- Modify: `.editorconfig` (root)
- Create: `src/Darkraise/Imaging/Codecs/.editorconfig`, `src/Darkraise/Imaging/Pixels/.editorconfig`, `src/Darkraise/IO/.editorconfig`
- Modify: any file under those three folders the build reports with CS1591 (doc comments only)

**Interfaces:**
- Consumes: none
- Produces: the per-folder `.editorconfig` mechanism gate 8 names (Task 10)

**Items:** 4

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: No new test, because the build itself is the check (A14): a probe proves the severity mechanism, and `TreatWarningsAsErrors` keeps it enforced on every later build**

- [ ] **Step 2: Probe the mechanism (riskiest assumption)**

1. Remove `CS1591` from core's `NoWarn` (keep any other entries; delete the element if it becomes `$(NoWarn)` alone).
2. In the root `.editorconfig`, add a section `[src/Darkraise/**.cs]` with `dotnet_diagnostic.CS1591.severity = none`, placed after the existing `[*.cs]` sections so it wins.
3. Create `src/Darkraise/IO/.editorconfig` holding `[*.cs]` and `dotnet_diagnostic.CS1591.severity = error` (no `root = true`).
4. Add a throwaway `public static class GatesProbe { public static int Value => 0; }` with no doc comment in `src/Darkraise/IO/GatesProbe.cs` and the same type named `GatesProbeFormats` in `src/Darkraise/Imaging/Formats/GatesProbeFormats.cs`.
5. Run `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet build src/Darkraise/Darkraise.csproj -c Release -m:2 2>&1 | tee /tmp/claude-0/cs1591-probe.log; dotnet build-server shutdown`.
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
```

### Task 2: Fix PNG keyed-gray decoding

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Png/PngNativeRows.cs` (`Unpack`, the BGRA unpack's `case PngColorType.Gray when depth < 16:` arm, and the header comment's keyed-gray sentence)
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs` (`ExpectedNative`)
- Modify: `tests/assets/verification/conformance/png/manifest.json` (the `tbbn0g04` case's `pending` key)
- Modify: `docs/dforge/registers/2026-11-27-conformance-corpora.md` (row 2, through `scripts/register`)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 8, 3

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs::ExpectedNative`**

- `CodecArchitectureAcceptanceTests::a3_png_decode_emits_the_native_format_and_converts_to_bgra_exactly` (unit): change `ExpectedNative` so a gray pixel of depth 1, 2, 4 or 8 whose stored sample `v` equals the tRNS key yields `GrayAlpha8` channels `[v * 255 / ((1 << depth) - 1), 0]` (the expression the method already uses for unkeyed gray), where it modelled `[0, 0]`; the BGRA expectation follows from `ExpectedBgra`; fails today because `PngNativeRows` writes gray 0 for a keyed pixel.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check with the filter narrowed to `FullyQualifiedName~CodecArchitectureAcceptanceTests`.
Expected: FAIL; the fact's message lists `<case name> (x,y): native [...]` entries for the type-0 keyed cases of depth 8 or less.

- [ ] **Step 3: Implement**

1. In `Unpack`'s `case PngColorType.Gray when depth < 16:`, a keyed pixel writes `destination[2 * x] = v` and alpha 0; in the BGRA unpack's same arm, `Put8(destination, x, v, v, v, 0)`. The key is still compared at the stored depth, before scaling; 16-bit gray and RGB keys are unchanged.
2. Rewrite the header comment's sentence to: a keyed pixel keeps its colour with alpha 0 at every depth, as libpng gives it.
3. Fetch the corpus in the worktree: `git lfs pull --include "tests/assets/verification/conformance/png/**"`.
4. Remove the `pending` key from the `tbbn0g04` case in `manifest.json` (edit only that key, as the conformance README says).
5. `scripts/register set docs/dforge/registers/2026-11-27-conformance-corpora.md 2 done --note "fixed by feat/gates-declared Task 2: keyed gray keeps its value under alpha 0"` (plugin-root path), and `git add -f` the register.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check, then with the filter `FullyQualifiedName~ConformanceTests`.
Expected: PASS; the `png/tbbn0g04` row runs (not skipped) and passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Png/PngNativeRows.cs tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs tests/assets/verification/conformance/png/manifest.json
git add -f docs/dforge/registers/2026-11-27-conformance-corpora.md
git commit -m "fix(png): keep keyed gray under zero alpha"
```

### Task 3: Make the CI gates deterministic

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
2. `DstCorpus`: extract `RequireInstall`'s last three statements into `internal static void SkipOrFail(string missing)` (fail with `no-corpus: <missing>` when `DARKRAISE_REQUIRE_CORPUS=1`, else `Assert.Skip` with it) and call it from `RequireInstall`; behaviour unchanged.
3. `a16`, in this order: (a) the framework pass: the framework files alone, `Assert.True(files.Count >= 13, ...)` and no offender among them; (b) when the modder source directory does not exist, `DstCorpus.SkipOrFail($"modder source not found at {modderSrc}; set DARKRAISE_MODDER_ROOT")`; (c) the modder pass: add the modder files, keep `Assert.True(files.Count > 15, ...)` over the combined list and the offender check over it. The offender predicate is shared by both passes.
4. Close the tracked rows with `scripts/register set` and `--note "Category=Timing, feat/gates-declared Task 3"`: `2026-11-25-ci-on-ghr.md` rows 7 and 8, `2026-11-27-conformance-corpora.md` row 4, `2026-11-27-fuzz-harness.md` row 2; and the `a16` rows `2026-11-27-conformance-corpora.md` row 3 and `2026-11-28-shared-codec-primitives.md` row 6 with `--note "skips without the modder checkout, feat/gates-declared Task 3"`. `git add -f` each register.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check with the filter `FullyQualifiedName~TimingTraitTests|FullyQualifiedName~DstAnimScml`.
Expected: PASS; `a16` reports skipped with `no-corpus: modder source not found at ...` (no modder checkout beside the worktree; A17's local half, the corpus dispatch of Task 11 proves the pool half). Then rerun the same filter with `DARKRAISE_REQUIRE_CORPUS=1` exported: `a16` fails with that message.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests
git add -f docs/dforge/registers
git commit -m "test: gate pool flakes and modder-less a16"
```

### Task 4: Narrow the fuzz targets' source paths

**Files:**
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/PngDecodeTarget.cs`, `TiffIfdTarget.cs`, `RiffTarget.cs`, `IsoBmffTarget.cs` (the `SourcePaths` lists)
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/ContainerTargetTests.cs` (the expected `Fuzzing` directory entry at lines 22 and 49)
- Modify: `tests/assets/verification/fuzz/README.md` ("Adding a target", step 1)

**Interfaces:**
- Consumes: none
- Produces: none (the hash input changes; Task 11's campaigns measure it)

**Items:** 2

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Imaging/Fuzzing/ContainerTargetTests.cs::Every_target_names_its_own_file_and_not_the_fuzzing_directory` (unit): for every target in `FuzzTargets.All` with `SelfTest` false, asserts `SourcePaths` contains an entry equal to, or a parent directory of, `tests/Darkraise.Imaging.Testing/Fuzzing/<declaring type of Run's method>.cs` (`target.Run.Method.DeclaringType`, outer type for a nested closure class), and that no entry equals `tests/Darkraise.Imaging.Testing/Fuzzing`; fails today because every target lists the directory (A10).
- `ContainerTargetTests::Each_target_hashes_exactly_its_harness_files` (unit, one row per target): the `SourcePaths` entries under `tests/Darkraise.Imaging.Testing/Fuzzing/` equal, as a set, `png-decode`: `PngDecodeTarget.cs`, `PngCrcRepair.cs`, `ContractSink.cs`, `FuzzTarget.cs`, `FuzzOracle.cs`, `FuzzVerdict.cs`; `tiff-ifd`, `riff`, `isobmff`: their own target file (`TiffIfdTarget.cs`, `RiffTarget.cs`, `IsoBmffTarget.cs`), `ContractSink.cs`, `FuzzTarget.cs`, `FuzzOracle.cs`, `FuzzVerdict.cs` (each prefixed with the folder path); fails today because each lists the folder.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check with the filter `FullyQualifiedName~ContainerTargetTests`.
Expected: FAIL for all four targets.

- [ ] **Step 3: Implement**

1. In each target, replace the `tests/Darkraise.Imaging.Testing/Fuzzing` entry with exactly the files of the Step 1 row for that target (Assumptions lists why these and no others), each as `tests/Darkraise.Imaging.Testing/Fuzzing/<file>`. The `src/` entries are unchanged.
2. Update `ContainerTargetTests`' expected lists to the new entries.
3. In the fuzz README step 1, say `SourcePaths` names the target's own file and the harness files it runs, never the `Fuzzing` directory, so adding a target leaves other targets' hashes unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check with the filter `FullyQualifiedName~Darkraise.Imaging.Tests.Fuzzing`.
Expected: PASS, including `FuzzCliTests` and `FuzzStoreTests` (every listed path exists).

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/Darkraise.Tests/Imaging/Fuzzing tests/assets/verification/fuzz/README.md
git commit -m "test(fuzz): hash only the files a target runs"
```

### Task 5: Record source paths and check the fuzz floor

**Files:**
- Modify: `tools/fuzz/run.py` (`ledger_line`)
- Create: `tools/gates/fuzz_floor.py`
- Modify: `tools/tests/test_fuzz_run.py`
- Create: `tools/tests/test_fuzz_floor.py`
- Modify: `tests/assets/verification/fuzz/README.md` ("Ledger and R3")

**Interfaces:**
- Consumes: none
- Produces: Contracts "Ledger field `sourcePaths`" and "`tools/gates/fuzz_floor.py`"

**Items:** 2

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing tests**

All `test_fuzz_floor.py` tests build a temporary git repository (Global Constraints) holding `tests/assets/verification/register.json` with `fuzz.<id>` assets, source files, and `campaigns.jsonl` lines whose `codeHash` is computed with `run.code_hash` over their `sourcePaths` at the committed HEAD, then run the script with `--repo`.
- Extend `tools/tests/test_fuzz_run.py::test_report_fields` (unit, the campaign run against the fake target list whose `png-decode` carries `SOURCES`): add `sourcePaths` to `self.LEDGER` and assert `report["ledger"]["sourcePaths"] == SOURCES`; fails today because neither `new_report` nor `ledger_line` carries the field (A9).
- `test_fuzz_floor.py::test_met_when_every_target_has_an_hour` (unit): two targets, each with clean valid lines of 1800.0 and 1800.5 s; asserts exit 0, stdout lines `t1: 3600.5 s at <hash7>` and last line `fuzz floor: met (2 targets)` (A6).
- `test_fuzz_floor.py::test_below_floor_reasons` (unit, one row per case, exit 1 and the named line each): 3599.9 clean s gives `t1: below floor — 3599 s of 3600`; a source file edited and committed after the campaigns gives `t1: below floor — no valid ledger line`; 3600 clean s plus one valid line with `findings` 1 gives `t1: below floor — findings at the current hash`; lines without `sourcePaths` give `t1: below floor — no valid ledger line`; a line whose source path `a.cs` was deleted and committed prints `t1: a.cs missing at HEAD (line r1 not counted)` and then `t1: below floor — no valid ledger line` (A7).
- `test_fuzz_floor.py::test_harness_errors_exit_2` (unit, one row per case, exit 2): two lines with one `runId` and different `cpuSeconds`; an uncommitted edit to a counted path; a register with no `fuzz.` asset; a `register.json` that is not JSON; a ledger line that is not JSON (A8).
- `test_fuzz_floor.py::test_a_run_id_counts_once` (unit): the same 1800 s line twice (identical) asserts `t1: below floor — 1800 s of 3600`, exit 1 (A8).

- [ ] **Step 2: Run tests to verify they fail**

Run: `python3 -m unittest tools/tests/test_fuzz_run.py tools/tests/test_fuzz_floor.py -v`
Expected: FAIL (`test_report_fields`: key lists differ; `fuzz_floor.py` not found).

- [ ] **Step 3: Implement**

1. `run.py`: `ledger_line` adds `sourcePaths` from the report; `new_report` stores the target's `sourcePaths` in the report. No other field or behaviour changes; `take` copies the line as it does today.
2. `tools/gates/fuzz_floor.py`: imports `code_hash` from `tools/fuzz/run.py` by path (`importlib.util`, with `--repo` as the repository) and applies every rule of the Contracts entry, in its order: register, per-line validity, `runId` grouping, findings, sum, output, exit code.
3. Fuzz README "Ledger and R3": add `sourcePaths` to the field list and state the gate's rule in one sentence pointing at `docs/dforge/gates.md` gate 4.

- [ ] **Step 4: Run tests to verify they pass**

Run: `python3 -m unittest discover -s tools/tests -v`
Expected: PASS. Then `python3 tools/gates/fuzz_floor.py` in the worktree exits 1 with `no valid ledger line` for all four targets (no line carries `sourcePaths` yet).

- [ ] **Step 5: Commit**

```bash
git add tools/fuzz/run.py tools/gates/fuzz_floor.py tools/tests/test_fuzz_run.py tools/tests/test_fuzz_floor.py tests/assets/verification/fuzz/README.md
git commit -m "feat(gates): check the fuzz floor per target"
```

### Task 6: Check conformance pending marks

**Files:**
- Create: `tools/gates/conformance_pending.py`
- Create: `tools/tests/test_conformance_pending.py`

**Interfaces:**
- Consumes: none
- Produces: Contracts "`tools/gates/conformance_pending.py`" and "`GATES_BASE`"

**Items:** 3

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Each test builds a temporary repository with `master` holding `tests/assets/verification/conformance/{png,gif}/manifest.json` and `src/Darkraise/Imaging/Codecs/{Png,Gif}/x.cs`, then a branch commit, and runs the script with `--repo`.
- `::test_touched_format_lists_pending_cases` (unit): `png` has case `a` with `"pending": "reg#2"`, the branch edits `Codecs/Png/x.cs`; asserts exit 1 and stdout `png/a: reg#2` (A2).
- `::test_untouched_pending_does_not_count` (unit): `png` pending, branch edits only `Codecs/Gif/x.cs`; asserts exit 0 and `conformance pending: none (gif)` (A3).
- `::test_every_format_checked` (unit, three rows): `--all`; `GATES_BASE=all`; and HEAD equal to `master` with neither; each asserts exit 1 and `png/a: reg#2` with no change touching `png` (A4).
- `::test_bad_input_exits_2` (unit, two rows): a manifest that is not JSON; a `jpeg` conformance directory with no `Codecs/Jpeg` folder; each asserts exit 2 and a stderr line naming the file or format (A5).

- [ ] **Step 2: Run tests to verify they fail**

Run: `python3 -m unittest tools/tests/test_conformance_pending.py -v`
Expected: FAIL (script not found).

- [ ] **Step 3: Implement**

`tools/gates/conformance_pending.py` per spec §3.2 and Contracts: base from `--base`, `--all`, `GATES_BASE`, else `git merge-base master HEAD`; change set `git diff --name-only <base> HEAD` plus `git status --porcelain` paths; case-insensitive folder match; formats sorted in output.

- [ ] **Step 4: Run tests to verify they pass**

Run: `python3 -m unittest discover -s tools/tests -v`
Expected: PASS. Then `python3 tools/gates/conformance_pending.py --all` in the worktree prints `conformance pending: none (png)` (Task 2 removed the only mark).

- [ ] **Step 5: Commit**

```bash
git add tools/gates/conformance_pending.py tools/tests/test_conformance_pending.py
git commit -m "feat(gates): check conformance pending marks"
```

### Task 7: Add dispatch-and-wait to the CI scripts

**Files:**
- Modify: `tools/ci-wait.sh`
- Create: `tools/ci-dispatch.sh`
- Create: `tools/tests/test_ci_wait.py`
- Create: `tools/tests/fixtures/fake-gh/gh` (an executable fake reading a JSON scenario file named by `FAKE_GH_SCENARIO`)
- Create: `tools/tests/fixtures/fake-gh/sleep` (an executable no-op)

**Interfaces:**
- Consumes: none
- Produces: Contracts "`tools/ci-wait.sh`" and "`tools/ci-dispatch.sh`"

**Items:** 3

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing tests**

The fake `gh` answers `repo view`, `run list` (honouring `--event`, `--commit`, `--workflow`), `run watch`, `api .../runs/<id>`, `api .../runs/<id>/jobs` (with `steps`), `run view --log-failed` and `workflow run` (appending a new run to the scenario file and logging its argv), from the scenario; tests put its directory first on `PATH`, set `sleep` to a no-op through a fixture `sleep` on the same `PATH`, and run the scripts inside a temporary git repository with a bare `origin`.
- `test_ci_wait.py::test_event_filter_reads_the_push_run` (unit): runs 11 (push, success) and 12 (newer workflow_dispatch, failure) on HEAD; `ci-wait.sh --event push` exits 0 and prints run 11's URL (A11).
- `test_ci_wait.py::test_red_run_prints_failed_log` (unit): run 11 failed with log text `boom`; exit 1 and stdout contains `boom` (A11).
- `test_ci_wait.py::test_dispatch_waits_for_its_own_run` (unit): before dispatch, runs 20 (workflow_dispatch, success) and 21 (workflow_dispatch, other inputs, in progress) exist on HEAD; `ci-dispatch.sh corpus=true` dispatches `ci.yml --ref <branch> -f corpus=true`, the fake creates run 22 (failure); exit 1 and the job lines are run 22's (A12).
- `test_ci_wait.py::test_expect_step` (unit, two rows): run 22 succeeded but its `Corpus tests` step concluded `skipped`; `--expect-step "Corpus tests"` exits 1; with the step `success`, exit 0 (A12).
- `test_ci_wait.py::test_dispatch_refuses_two_new_runs` (unit): the fake's `workflow run` creates runs 22 and 23 (both `workflow_dispatch` on HEAD); asserts exit 2 and stderr `ambiguous dispatch runs: 22 23` (A12).
- `test_ci_wait.py::test_dispatch_refuses_unpushed_head` (unit, two rows): detached HEAD; HEAD one commit ahead of `origin`; each exits 2 and the fake's argv log has no `workflow run` (A13).

- [ ] **Step 2: Run tests to verify they fail**

Run: `python3 -m unittest tools/tests/test_ci_wait.py -v`
Expected: FAIL (`ci-wait.sh` prints its usage line and exits 2 for `--event push`; `ci-dispatch.sh` not found).

- [ ] **Step 3: Implement**

1. `ci-wait.sh`: parse `--until-started`, `--event <e>` (only `push` or `workflow_dispatch`, else exit 2), `--run <id>` in any order before the optional sha; `--event` adds `--event <e>` to the `gh run list` call; `--run` skips the lookup. After the job lines, on the path that exits 1, print `gh run view "$run" --log-failed` (tolerating its failure). Existing behaviour without the new flags is unchanged.
2. `ci-dispatch.sh`: exactly the Contracts entry; the id lists come from `gh run list --workflow ci.yml --event workflow_dispatch --commit <sha> --json databaseId`, the dispatch is `gh workflow run ci.yml --ref <branch> -f <input>=<value>...`, and `--expect-step` reads `gh api repos/<repo>/actions/runs/<id>/jobs` steps.

- [ ] **Step 4: Run tests to verify they pass**

Run: `python3 -m unittest discover -s tools/tests -v`
Expected: PASS, including the existing `test_workflows.py`.

- [ ] **Step 5: Commit**

```bash
git add tools/ci-wait.sh tools/ci-dispatch.sh tools/tests/test_ci_wait.py tools/tests/fixtures/fake-gh
git commit -m "feat(ci): dispatch a run and wait for it"
```

### Task 8: Scan every ported-file header

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 5

**Depends on:** none

**Evaluation:** files 0 - spec 2 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Write the failing test**

- `PortedFileHeaderTests::Every_origin_header_is_complete_and_noticed` (unit): over `src/`, `tools/`, `tests/` and `samples/` (skipping `bin`, `obj`), every `.cs`, `.c`, `.cc`, `.cpp`, `.h` file whose first line starts `// Origin: ` passes the five-line form of the existing fact (line 2 starts `// Version: `, line 3 starts `// Licence: ` and ends `(THIRD-PARTY-NOTICES.md).`, lines 4 and 5 the attestation verbatim), and `THIRD-PARTY-NOTICES.md` contains its project link (`https://github.com/<owner>/<repo>` for a GitHub origin, else the first whitespace-delimited token) followed by a character outside `[A-Za-z0-9._~-]`; asserts no conviction and at least 13 files scanned; fails today because the method does not exist (A15).
- `PortedFileHeaderTests::The_header_rules_convict` (unit, rows over in-memory inputs through the same check function): a header with lines 2 and 3 swapped, one missing line 5, and an origin `https://github.com/Metalnem/libfuzzer` against notices holding only `https://github.com/Metalnem/libfuzzer-dotnet)` each produce one conviction naming the file (A15).

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check with the filter `FullyQualifiedName~PortedFileHeaderTests`.
Expected: FAIL (methods missing / compile error before Step 3's helper exists).

- [ ] **Step 3: Implement**

Extract the existing fact's five-line check into a static function taking a path, its first five lines and the notices text, returning a fault string or null; keep the existing fixed-list fact using it unchanged in what it asserts; the scan fact walks the four roots.

- [ ] **Step 4: Run test to verify it passes**

Run: the same filter.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs
git commit -m "test(notices): scan every ported-file header"
```

### Task 9: Validate the package API on patch tags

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
```

### Task 10: Declare the gates

**Files:**
- Create: `docs/dforge/gates.md`
- Create: `tools/gates/src-projects.txt`
- Create: `tools/tests/test_gates_manifest.py`
- Modify: `CLAUDE.md` (the "Build Commands" block and the "CI" section)

**Interfaces:**
- Consumes: Contracts "`tools/gates/fuzz_floor.py`", "`tools/gates/conformance_pending.py`", "`tools/ci-wait.sh`", "`tools/ci-dispatch.sh`", "`GATES_BASE`"
- Produces: Contracts "`tools/gates/src-projects.txt`" and "`docs/dforge/gates.md` content"

**Items:** 1, 9

**Depends on:** Task 5, Task 6, Task 7

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing tests**

- `test_gates_manifest.py::test_manifest_shape` (unit): parses `docs/dforge/gates.md` per the running-gates format (`## <n>. <title>`, `Field: value`, two-space continuations); asserts numbering 1..8 contiguous with the titles of the Contracts entry "`docs/dforge/gates.md` content", `Command` and `Green` on every gate, `Evidence` in `{output, exit, image, judgment}`, `Tier` absent or in `{task, branch, sweep}`, every `tools/...` path named in a `Command` exists, and each of `R1`, `R2`, `R3`, `R5`, `R6`, `R7` appears in some gate's `Why`; fails today because the file does not exist (A1).
- `test_gates_manifest.py::test_manifest_is_tracked` (unit): `git ls-files --error-unmatch docs/dforge/gates.md` exits 0 (A1).
- `test_gates_manifest.py::test_src_projects_list_is_current` (unit): the file equals `git ls-files 'src/*.csproj' | LC_ALL=C sort` output with a trailing newline (A18).

- [ ] **Step 2: Run tests to verify they fail**

Run: `python3 -m unittest tools/tests/test_gates_manifest.py -v`
Expected: FAIL (files missing).

- [ ] **Step 3: Implement**

1. `tools/gates/src-projects.txt`: generate with `git ls-files 'src/*.csproj' | LC_ALL=C sort > tools/gates/src-projects.txt`.
2. `docs/dforge/gates.md`: the H1 `# Gates`, then exactly the Contracts entry "`docs/dforge/gates.md` content": the opening prose, then gates 1-8 as `## <n>. <title>` with one `Field: value` line per field (`Command` values in backticks, `Applies` listing the paths). `git add -f`.
3. `CLAUDE.md`: add `tools/ci-dispatch.sh [--expect-step <name>] <input>=<value>...` and `tools/gates/*.py` to Build Commands, and one sentence to CI: an epic merges through `docs/dforge/gates.md`, whose CI gates run on the pushed branch at its end. Update the "No build or test runs on the dev host" sentence to the owner's 2026-11-29 rule (spec decision 8: filtered builds and tests under the memory cap; CI once per epic), which the owner asked to land in CLAUDE.md once the current branch was finished.

- [ ] **Step 4: Run tests to verify they pass**

Run: `python3 -m unittest discover -s tools/tests -v`, then gates 1-3 by hand from the worktree.
Expected: PASS; gate 1 prints `contains master`, gate 2 `no new project`, gate 3 `conformance pending: none (png)`.

- [ ] **Step 5: Commit**

```bash
git add tools/gates/src-projects.txt tools/tests/test_gates_manifest.py CLAUDE.md
git add -f docs/dforge/gates.md
git commit -m "docs(gates): declare the merge gates"
```

### Task 11: Fuzz the targets and run the gates

**Files:**
- Modify: `tests/assets/verification/fuzz/png-decode/campaigns.jsonl`, `tests/assets/verification/fuzz/tiff-ifd/campaigns.jsonl`, `tests/assets/verification/fuzz/riff/campaigns.jsonl`, `tests/assets/verification/fuzz/isobmff/campaigns.jsonl` and their stores (through `run.py take`)
- Modify: `docs/dforge/registers/2026-11-29-gates-declared.md` (through `scripts/register`)

**Interfaces:**
- Consumes: every Contracts entry
- Produces: none

**Items:** 2, 3

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7, Task 8, Task 9, Task 10

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Covered by Task 5's test `test_below_floor_reasons`** — its row for a source file edited after the campaigns catches the fault this task can make: a campaign taken before a change under the target's source paths, whose line no longer matches HEAD and leaves gate 4 red.

- [ ] **Step 2: Push and fuzz**

1. Run the Integration check (push, then `tools/ci-wait.sh --event push`). Expected: exit 0. A red run is debugged with dforge:systematic-debugging before any campaign.
2. For each of `png-decode`, `tiff-ifd`, `riff`, `isobmff`: `gh workflow run ci.yml --ref feat/gates-declared -f fuzz=<id> -f fuzz_minutes=61`; wait with `tools/ci-dispatch.sh`'s run-id approach or `tools/ci-wait.sh --event workflow_dispatch`; download the artifact (`gh run download <id>`), then `python3 tools/fuzz/run.py take <artifact dir>` as the fuzz README says. Two campaigns may run at once (two pool hosts). A finding stops the task: record it, debug it, and repeat the target's campaign after the fix (Global Constraints).
3. Commit the ledger lines and stores: `git add tests/assets/verification/fuzz && git commit -m "test(fuzz): take campaigns at the gated paths"`, then push (`ALLOW_PUSH=1 git push origin HEAD:feat/gates-declared`).

- [ ] **Step 3: Run the gates**

Run dforge:running-gates on the branch. Expected: gates 1-6 green (`contains master`, `no new project`, `conformance pending: none (png)`, `fuzz floor: met (4 targets)`, push run exit 0, corpus dispatch exit 0 with `Corpus tests` success and `a16` skipped in its log); gate 7 judged, since Task 2 changed the PNG decoder: for `PngNativeRows` and its caller in `src/Darkraise/Imaging/Codecs/Png/`, name the line where the declared dimensions are capped by `DecodeLimits` before the row buffers are sized, the per-row `CancellationToken` check, and that malformed input fails with a `FileFormatException` subclass, and note that gate 4 covered `png-decode`; gate 8 skipped (no public type added) — A19, A17.

- [ ] **Step 4: Close the register rows**

`scripts/register set docs/dforge/registers/2026-11-29-gates-declared.md <id> verify --acceptance <A-list>` for rows 1-6 and 8-10 with the acceptance statements each task proved, and `git add -f` the register.

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/registers/2026-11-29-gates-declared.md
git commit -m "docs(registers): record the gates epic"
```
