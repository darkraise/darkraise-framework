# Cross-platform spec 4c — the Imaging move Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Merge the portable half of `Darkraise.Imaging` into core, move its WIC and DirectWrite half into `Darkraise.Win32UI`, delete the `Darkraise.Imaging` project, split its tests between a portable host and a Windows host, and make darkfoto follow, with every suite green and the strict builds clean.

**Architecture:** The whole change was dry-run end to end in scratch worktrees (three runs, 2026-10-11) and left as ten verified commits on the branch `kit/cross-platform-4c`. Tasks 2 to 8 replay those commits with `git cherry-pick -n` in six groups, format and verify each group, and commit it; the replay was proven to reproduce the dry-run tree exactly. Tasks 9 to 11 do what the dry runs did not (documentation, darkfoto, registers); Task 12 runs the spec's acceptance list.

**Tech Stack:** .NET 10 SDK 10.0.401 (`net10.0`, `net10.0-windows`), C# latest, xUnit v3 on Microsoft Testing Platform, Git Bash, git cherry-pick and git-lfs, csharpier 1.2.6, GitHub Actions workflows.

**Spec:** docs/superpowers/specs/2026-10-09-cross-platform-4-portable-imaging-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the repository's standing rule (CLAUDE.md) is that plans are executed subagent-driven; 2 of 12 tasks are heavy (Tasks 3 and 6), and every task waits on suites of 2 to 25 minutes.

**Parallelism:** sequential — one working tree, and every task builds on the previous task's commit

**Plan review:** 2026-10-11 — dr-superpowers:judge-opus — executability 12 / coherence 16 / coverage 14 / assumptions 12 (round 1)

## Global Constraints

- Repositories: framework `FW` = `C:/Repositories/Personal/darkraise-framework`; darkfoto `DF` = `C:/Repositories/Personal/darkfoto`. darkraise-modder is not edited by this plan (register rows 26 and 28 are a modder-repo session).
- Branches: the in-place branch `feat/cross-platform-4c` in `FW` (from `master` `0bad24f3`) and in `DF` (from `main` `0ae589ba`); Task 1 creates both. Every task works in `FW` or `DF` themselves, never in a worktree: darkfoto builds against the `FW` path.
- Owner rules that bind every task: commits are local only, never push, never merge by hand; no `[SuppressMessage]`, `#pragma warning disable`, `NoWarn` entry or `.editorconfig` line is added; tests never create a real window or popup HWND; English only; commit subjects are conventional (`<type>(<scope>): <subject>`, 50 characters at most, imperative, no period), bodies wrapped at 72.
- Ledger directory `L` = `C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-11-cross-platform-4c-the-move` (git-ignored; it already holds the dry-run reports named under Contracts). Shell state does not persist between Bash calls: a call that uses `L` defines it first.
- `rg` is a function of the Bash tool, not a program: run it directly, never from a script file.
- `PLUGIN` = `C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1` (the dr-superpowers plugin root, which holds `scripts/register`).
- **The kit:** branch `kit/cross-platform-4c` (head `e1cc2c30`) holds ten commits on top of `master` `0bad24f3`. If it is missing, restore it from the bundle: `git fetch docs/superpowers/plans/2026-10-11-cross-platform-4c-the-move.kit.bundle kit/cross-platform-4c:kit/cross-platform-4c`. The darkfoto kit is the branch `kit/cross-platform-4c` in `DF` (head `de89dfd0`, three commits on top of `main` `0ae589ba`); its bundle is `docs/superpowers/plans/2026-10-11-cross-platform-4c-the-move.darkfoto-kit.bundle` (Task 10 says how to restore it).
- `REPLAY <sha> ...` means, from `FW`, for each sha in the order given: `git cherry-pick -n <sha>`. The tree must be clean before the first one. A conflict, or any message containing `error:`, ends the task as BLOCKED with the output and the `git status --short` listing; never resolve a conflict by hand and never `git reset` the work away.
- `FMT` means: `git diff --cached --name-only --diff-filter=AMR -- '*.cs' | xargs -r csharpier format; git add -u` (the standalone CLI, never `dotnet csharpier`; about 2 minutes; it changes only `using` order and the like).
- `BUILD` means `bash tools/build.sh` (the whole solution; read `errors: 0`). `BLD <csproj>` means `bash tools/build.sh --warnings <csproj>` (read `errors: 0` and `warnings: 0`). `COUNT core` and `COUNT win32ui` mean `bash tools/warnings.sh core | tail -1` and `bash tools/warnings.sh win32ui | tail -1` (expected `total: 0`).
- `TEST <suite> [text]` means `bash tools/test.sh --project <suite> [text]` (read `<suite>: passed` and the `total` line). `SUITES` means `bash tools/test.sh --project <the suites the task names>`, started as a background Bash task with a 3600000 ms timeout and waited for with the Monitor tool (an until-loop on the output file, never a sleep loop). The suites need the LFS corpus: it is real content in this checkout, and `LFSCHECK` (below) proves it.
- `LFSCHECK` means, from `FW`: `git lfs ls-files | wc -l` (expected `25`) and `git lfs ls-files -n | grep -m1 'corpus/dcp/sony-ilce6400-adobe-standard.dcp' | xargs head -c 4` (expected `IIRC`; a pointer file starts with `vers`). If it prints `vers`, run `git lfs checkout` and repeat.
- Known flakes: `UiThreadWatchdogTests.ActivityLabel_IsCarriedByTheReport` (Win32UI) and `WorkerPoolTests.InteractiveJob_PreemptsSlicedBackgroundJob` (core) fail now and then in a full parallel run: rerun the class alone with `TEST <suite> <ClassName>`; if it passes, note it as a concurrent-run collision and continue.
- Process hygiene: every shell, test host and child process a task starts is its own to end. Kill only PIDs it started (`pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`; `taskkill /F` does not work from Git Bash); after builds `dotnet build-server shutdown` (the `tools/` scripts do it); before reporting, `pwsh -NoProfile -File tools/orphans.ps1` must list nothing the task started.
- Linux and macOS cannot be run on this machine. The portable host's first Linux and macOS pass happens when the owner pushes a `feat/**` branch; the doubts reading could not settle are listed in Assumptions as `NEEDS CI`.
- Line endings: `.cs` and `.sh` files are LF; `.csproj`, `.slnx`, `.yml` and `.ps1` files are CRLF in a Windows checkout. Edit them with the Edit tool and never rewrite a whole file.

## Contracts

- **C1 — The kit** (`kit/cross-platform-4c`, from `master` `0bad24f3`), one commit per row:

  | sha | subject | task |
  |---|---|---|
  | `abde2316` | chore(imaging): build with documentation generation | 2 |
  | `0716e513` | refactor(imaging): move the engine into core and its Windows half into Win32UI | 3 |
  | `1dbffcaa` | build(imaging): re-point the editor, testing and benchmark projects at core and Win32UI | 3 |
  | `644d639e` | test(imaging): move the engine suite into Darkraise.Win32UI.Tests | 3 |
  | `88b965ab` | test(imaging): follow the moved assets and project graph in two architecture tests | 3 |
  | `8b0388d2` | test(imaging): one shared asset folder and one asset locator | 4 |
  | `5f682392` | test(imaging): portable Darkraise.Imaging.Testing with a fake text backend | 5 |
  | `89bc78a1` | test(imaging): split the engine tests between the portable and the Windows host | 6 |
  | `9eae5271` | test(imaging): corpus trait and the portable fixes for Linux and macOS | 7 |
  | `e1cc2c30` | build(tests): drop the imaging suite from the runner and the workflows | 8 |

- **C2 — The final layout** (after Task 8): the engine is `src/Darkraise/Imaging/**` (namespaces `Darkraise.Imaging.*` unchanged); its Windows half is `src/Darkraise.Win32UI/Imaging/**` (`Wic/`, `Interop/`, `Text/` and the four backend files, namespace `Darkraise.Win32UI.Imaging`: `WindowsImaging.Codecs`, `.Text`, `.Fonts`, `EngineOptions.UseWindowsImaging()`); `src/Darkraise.Imaging/` and `tests/Darkraise.Imaging.Tests/` no longer exist. Tests: portable host `tests/Darkraise.Tests/Imaging/**` (net10.0, three operating systems), Windows host `tests/Darkraise.Win32UI.Tests/Imaging/**`, shared helpers in `tests/Darkraise.Imaging.Testing` (net10.0, core only), assets in `tests/assets/verification/**`.
- **C3 — `Darkraise.Imaging.Testing` surface:** `TestEngines.Use(codecs, text, fonts)`, `.Create(options)`, `.Codecs` (nullable until a host registers), `.Text` (default `FakeTextBackend.Instance`), `.Fonts`; `FakeTextBackend`, `FakeFontCatalog`; `VerificationAssets.LocateRoot()` and `VerificationAssets.Path(relative)`; `TestRecoveryRoot.Redirect()`. Each Windows test executable (`Darkraise.Win32UI.Tests`, `Darkraise.Imaging.Editor.Tests`) registers the Windows backends from a `[ModuleInitializer]` named `WindowsTestBackends`; `Darkraise.Imaging.Benchmarks` keeps its own `BenchEngines.Create`.
- **C4 — Traits:** `Category=Corpus` on every test class that reads an LFS fixture (a `[Corpus]` attribute copied into each host); `Category=SystemFontDependent` (goldens pinned from a Windows font); `Category=Timing` (wall-clock gates). Runner lines per context: the portable jobs on Ubuntu and macOS exclude `Category=Timing` and `Category=Corpus`; the Windows jobs check out LFS and exclude only `Timing` and, on hosted runners, `SystemFontDependent`.
- **C5 — Dry-run records** (all under `L`): `dry-run-report.md` (source move, project graph, other files naming the old project), `dry-run-2-report.md` and `dry-run-2-split.tsv` (the test split, the fake backend, the runner), `dry-run-3-report.md` (darkfoto and the modder), `test-classification.md` (every test file's category and reason). Task 1 writes `baseline.md`, `baseline-darkfoto.txt` and `app-sequence.sh`; Task 12 writes `acceptance.md`.

## Assumptions (evidence)

- The kit reproduces on a fresh checkout: on 2026-10-11 the ten commits were cherry-picked onto a new worktree of `master` `0bad24f3` (Task 2's commit alone, Task 3's four together, then the rest one by one) and `git diff --stat kit/cross-platform-4c HEAD` printed nothing; `git lfs ls-files` listed 25 files and the DCP corpus file began with `IIRC`, so the LFS content survives the renames.
- `csharpier format` over the 733 `.cs` files the kit changes reformatted 44 of them (using order and the like), 2026-10-11; `FMT` does the same per task.
- darkfoto (dry run 3, 2026-10-11, scratch worktree with the merged framework): the three-commit kit applies cleanly to `main` `0ae589ba`; `darkfoto.sln` builds Release with 0 errors and 0 warnings; the baseline of 1,137 tests (App 1,092, Engine.Native.Tests 29, Verification.Tests 16) had 0 failures, and after the merge the same tests fail only on LFS pointer files (23) and on two `AssemblyRefInspectorTests` that the kit fixes, and fail nothing once the real corpus is supplied; `build/verify-aot.ps1` printed `NFR-12 aot-gate PASSED`. All 31 darkfoto engine-creation sites already select the Windows backends, so no new `UseWindowsImaging()` call is needed. `Darkfoto.Verification.Core` now references `Darkraise.Win32UI` (forced by the Windows-only Benchmarks), against its doc 14 design note: Task 11 records it.
- The modder never had the Windows backends since the 4a seams (`EngineRuntime` has no defaults), so its `UseWindowsImaging()` call is a behaviour change, not a repair of this merge: register rows 26 and 28 and Task 11.
- Totals measured in the scratch worktrees without LFS content (2026-10-11), the failures being exactly the `Category=Corpus` classes: before the move, core 2,155, Win32UI 11,972, imaging 3,476 in 32 shards, editor 2,015; after the split, core 5,390 (217 corpus failures, 18 skipped), Win32UI 12,218 (5 corpus failures, 1 skipped), editor 2,015; `--exclude-trait Category=Corpus` leaves core at 5,012 with 0 failed. With the real LFS content every test passes: on 2026-10-11 a fresh checkout of `master` with the whole kit replayed and formatted (the state after Task 8) ran `tools/test.sh --project core,win32ui,editor` to core 5,390 total, 0 failed, 18 skipped; win32ui 12,218 total, 0 failed, 1 skipped; editor 2,015 in 11 shards, 0 failed (exit 0). Tasks 3 to 7 repeat the runs at their intermediate states.
- Wall clock on this 6-core machine: the split portable host costs 13 m 48 s in Debug inside the core suite (the dry-run merged Win32UI suite had 18 m 49 s), Win32UI 1 m 10 s, editor 58 s. The old sharded imaging run took about 10 minutes in Release. `tools/test.sh` keeps `core` a whole Debug suite, so the default `core,win32ui` run is now about 15 minutes; Task 9 says so in CLAUDE.md.
- `NEEDS CI` (cannot be settled by reading, all in the portable host; Task 11 records them as a register row): `Develop/DevelopChainGoldenTests` (16-bit goldens recorded on Windows x64, libm differences on glibc and Apple libm); `Compositing/CompositeKernelParityTests`, `Develop/SpatialKernelsTests` and `Kernels/KernelDispatchTests` prove less on arm64; load-sensitive waits on 3 to 4 core runners (`InteractiveSessionTests`, `RevisionReadConcurrencyTests`, `WorkerPoolTests`, `RenderDirectorTests`, `DocumentSpineTests`); `Runtime/ApplicationNameTests`; `Recovery/RecoveryProbe`'s Windows retry filter; `Diagnostics/TempHygieneTests` on macOS temp paths; the first Linux and macOS run of the fake text backend's tests and of `Text/`, `Transforms/`, `Compositing/` and `Effects/`.
- Spec corrections found by the dry runs and already in the kit (the spec is not edited): `Darkraise.Imaging.Testing` cannot be Windows-free without a registration hook for the Windows backends (`TestEngines.Use`), and `TestDocs` stays internal with `InternalsVisibleTo` to both hosts; `[CollectionDefinition]` and the `[Corpus]` attribute cannot live in Testing and are copied per host; the `WicDecoder.Decode(…, TileStore, …)` overload had 12 callers in three Windows test files, not five, so it survives as a test-side extension method and core keeps granting `Darkraise.Win32UI.Tests`; the engine's LFS corpus tests carried no trait before; `ParallelismCap` is deleted (dropping it did not slow the engine tests); `Darkraise.Imaging.Testing` declares its own public `RectI`, so a test file that names `RectI` uses an alias or the relative `Testing.X` form, and no host may declare a namespace segment `Testing` under `Darkraise.Imaging.Tests`.
- Spec §6 says the corpus shards are kept, but spec 3 built `core` and `win32ui` as whole suites and `tools/test.sh` shards only the editor. This plan therefore replaces the shards by the trait: the corpus classes carry `Category=Corpus`, run inside the whole Debug suites on Windows where LFS is checked out, and are excluded elsewhere by the trait. The old comment that the corpus needs gigabytes per namespace is unmeasured (`L/test-classification.md` section (f) found no test that needs it); Task 3 Step 5 checks free memory first and records the peak.
- Known gap carried to a register row (Task 11): `ToleranceGateTests` compares against `origin/master:tests/assets/verification/tolerances.json`, which exists only once this lands on `origin/master`, so the loosening gate passes with a warning until then.
- Open choices the dry runs raised, decided here: `Darkraise.Imaging.Testing.RectI` keeps its name (renaming it changes the public surface darkfoto's dfverify consumes; the aliasing is the house style); `PortableAttribute` stays (it is redundant but harmless); the DCP files stay in LFS; `WindowsImagingAssemblyTests` stays under `Imaging/Architecture/` in the Windows host; the engine's `README.md` stays at `src/Darkraise/Imaging/README.md` with its false sentences corrected (Task 9). Task 11 records each as a register row so none is lost.
- `plan-lint` may dispute the subagent Execution line (2 heavy tasks of 12): the repository's standing rule in CLAUDE.md decides it.
- The Codex executor lane is off (`codex-gate usable=false reason=plugin-not-enabled`, 2026-10-11), so no task carries an Executor line.
- Plan review round 1 (2026-10-11, judge-opus) scored executability 12, coherence 16, coverage 14 and assumptions 12, with no Critical finding. The borderline scores (executability and assumptions) are answered by fixing every Important finding in the plan (the Task 4 layout and untracked-file checks on a case-insensitive disk, the Task 6 duplicate-file list, the CHANGELOG fragment that left a stray backtick, acceptance item 9 reported as the modder session, the darkfoto build command written out in Task 12, the corpus-sharding decision above, and the dirty register, which the plan commit takes in); no second round is run because no score is at or below 8 and nothing Critical is open.

## Task index

1. Branches, the kit and the baselines
2. Documentation build of the engine
3. The merge into core and Win32UI
4. One asset folder and one asset locator
5. A portable Darkraise.Imaging.Testing with a fake text backend
6. The test split
7. The corpus trait and the Linux and macOS fixes
8. The runner, the workflows and the CI floor
9. Documentation and package descriptions
10. darkfoto follows the merge
11. Registers and the follow-up rows
12. Acceptance run

---

### Task 1: Branches, the kit and the baselines

**Files:**
- Create: `L/app-sequence.sh`, `L/baseline.md`, `L/baseline-darkfoto.txt` (git-ignored)
- No source file changes and no commit.

**Interfaces:**
- Consumes: the kit (C1).
- Produces: the branches every later task works on; C5 (`L/baseline.md`, `L/baseline-darkfoto.txt`, `L/app-sequence.sh`).

**Items:** 5

**Depends on:** none

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Check the starting point**

From `FW`: `git rev-parse --short HEAD && git branch --show-current && git status --short | wc -l` — expected `0bad24f3` (or a later commit that changed only files under `docs/superpowers/`), `master`, `0`. Check what a later commit changed: `git diff --name-only 0bad24f3 HEAD | grep -v '^docs/superpowers/' | wc -l` — expected `0`; otherwise stop NEEDS_CONTEXT with the list.
From `DF`: `git rev-parse --short HEAD && git branch --show-current && git status --short | wc -l` — expected `0ae589ba`, `main`, `0`.

- [ ] **Step 2: Check the kit**

From `FW`: `git rev-parse --short kit/cross-platform-4c` — expected `e1cc2c30`. If the branch is missing, restore it with the command under Global Constraints and run this step again. Then `git log --oneline 0bad24f3..kit/cross-platform-4c | wc -l` — expected `10`.

- [ ] **Step 3: Create the branches**

```bash
cd C:/Repositories/Personal/darkraise-framework && git checkout -b feat/cross-platform-4c
cd C:/Repositories/Personal/darkfoto && git checkout -b feat/cross-platform-4c
```

Expected: `Switched to a new branch 'feat/cross-platform-4c'` twice.

- [ ] **Step 4: Save the darkfoto test sequence**

Save this script as `L/app-sequence.sh` with the Write tool:

```bash
#!/usr/bin/env bash
# The darkfoto App suite one namespace per process, free memory checked first.
cd C:/Repositories/Personal/darkfoto
EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
  free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
  if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
  echo "== $ns (free $free GB)"
  timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
done
# The two other darkfoto suites; their target framework folder is the first argument
# (net10.0 before the framework merge, net10.0-windows after it).
TFM=${1:-net10.0}
for proj in Darkfoto.Engine.Native.Tests Darkfoto.Verification.Tests; do
  echo "== $proj ($TFM)"
  timeout 1800 "tests/$proj/bin/Release/$TFM/$proj.exe" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
done
```

- [ ] **Step 5: Record the framework baselines**

From `FW`: `bash tools/build.sh | tail -3` (expected `errors: 0`; note the `warnings:` number). `COUNT core` and `COUNT win32ui` (expected `total: 0` twice). `LFSCHECK` (expected `25`, `IIRC`). Then run `SUITES` with `--project all` (core, win32ui, imaging, editor) as a background Bash task and wait for it: expected `core: passed`, `win32ui: passed`, `imaging: passed`, `editor: passed`; note each suite's `total` (about 2,155, 11,972, 3,476 and 2,015). Run the benchmark rows the spec's acceptance names: `bash tools/bench-imaging.sh open.jpeg24 export.estimate`; note each row's printed value and whether the run gated (it gates only on the reference machine).

- [ ] **Step 6: Record the darkfoto baseline**

From `DF`, with the framework on its baseline: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; dotnet build-server shutdown` — expected: prints nothing. Then run `timeout 7200 bash "$L/app-sequence.sh" > "$L/baseline-darkfoto.txt" 2>&1` (with `L` defined) as a background Bash task waited for with the Monitor tool, then `dotnet build-server shutdown` in `DF`. Expected: one `== <namespace>` block per App namespace and two `== Darkfoto.Engine.Native.Tests (net10.0)` and `== Darkfoto.Verification.Tests (net10.0)` blocks (1,137 tests in all, 0 failed, with the real corpus); known flakes: `Darkfoto.App.Tests.Desktop` when Windows refuses the foreground, and `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load (rerun either alone with `timeout 1800 C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-namespace <ns>`; the alone-run's lines are the baseline).

- [ ] **Step 7: Write the baseline file**

Write `L/baseline.md` with the sections `## Build` (the `errors:`/`warnings:` line), `## Suites` (the four `total` lines), `## Benchmarks` (the two rows' values and whether the run gated), `## darkfoto` (a pointer to `baseline-darkfoto.txt` and its per-namespace `total:`/`failed:` lines). Then `pwsh -NoProfile -File tools/orphans.ps1` — nothing of this task's remains.

---

### Task 2: Documentation build of the engine

**Files:**
- Modify: 17 files of `src/Darkraise.Imaging/` (the kit commit `abde2316`): `Darkraise.Imaging.csproj` and 16 `.cs` files whose documentation comments are repaired.

**Interfaces:**
- Consumes: C1 row `abde2316`.
- Produces: an engine that builds with `GenerateDocumentationFile` and no warning while it is still its own project, so the merge into strict core stays green.

**Items:** 5

**Depends on:** Task 1

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

What the commit does (dry run 1, step 1): the engine project gains `<GenerateDocumentationFile>true</GenerateDocumentationFile>` and `<NoWarn>$(NoWarn);CS1591</NoWarn>` (core has the same `NoWarn`); one unclosed `<para>` in `Documents/PinnedPreviewSession.cs` (two `CS1570` errors that mask all others) is closed; then 40 documentation errors are fixed: `CS1573` 30 (missing `<param>` tags), `CS1734` 5 (`<paramref>` on a type-level comment becomes `<c>`), `CS0419` 4 and `CS1574` 1 (crefs qualified or pointed at the member that exists, `OverNormal` is `OverOnePixel`). No code changes.

- [ ] **Step 1: Replay the commit**

From `FW`: `REPLAY abde2316`. Then `git diff --cached --shortstat` — expected `17 files changed, 43 insertions(+), 11 deletions(-)`.

- [ ] **Step 2: Verify the engine builds with documentation on**

`BLD src/Darkraise.Imaging.Windows|Darkraise.Imaging.Darkraise.Imaging.csproj` — expected `errors: 0` and `warnings: 0`. Then `BUILD` — expected `errors: 0`.

- [ ] **Step 3: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git diff --cached --name-only --diff-filter=AMR -- '*.cs' | xargs -r csharpier format; git add -u
git commit -m "chore(imaging): generate engine documentation" -m "The engine builds with GenerateDocumentationFile and no warning, so merging it into the strict core stays green. Repairs 42 documentation comments."
git status --short | wc -l
```

Expected: the commit succeeds and the last line prints `0`.

---

### Task 3: The merge into core and Win32UI

**Files:**
- Move: `src/Darkraise.Imaging/**` to `src/Darkraise/Imaging/**` (337 files, namespaces unchanged) and 15 Windows-half files to `src/Darkraise.Win32UI/Imaging/**` (namespace `Darkraise.Win32UI.Imaging`); delete `src/Darkraise.Imaging/` (its csproj and `AssemblyInfo.cs`).
- Modify: `src/Darkraise/Darkraise.csproj`, `Darkraise Framework.slnx`, the csproj files of `Darkraise.Imaging.Editor`, `Darkraise.Imaging.Testing`, `Darkraise.Imaging.Benchmarks` and its Runner, `tools/bench-imaging.sh`, `.gitattributes`, the test project `Darkraise.Win32UI.Tests.csproj`, and the moved tests.
- Move: the whole of `tests/Darkraise.Imaging.Tests/**` into `tests/Darkraise.Win32UI.Tests/Imaging/**` (the intermediate state Task 6 splits).

**Interfaces:**
- Consumes: C1 rows `0716e513`, `1dbffcaa`, `644d639e`, `88b965ab`.
- Produces: C2 (the engine in core, the Windows half in Win32UI, the project deleted); the engine's tests running in the Windows host.

**Items:** 5

**Depends on:** Task 2

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

What the four commits do (dry run 1, steps 2 to 4 and the two expectation fixes):
- `0716e513`: the sources move. Core (`net10.0`, strict, CA1416 an error) builds the 336 portable files and Win32UI the 15 Windows files (`Formats/Wic/*`, `Interop/DWrite*.cs`, `Text/GlyphRasterizer.cs`, `Text/TextLayoutBuilder.cs`, `Windows/*`) with no warning; the namespaces of the Windows files become `Darkraise.Win32UI.Imaging`, three relative names in `WindowsImaging.cs` (`Formats.IImageCodecBackend`, `Text.ITextBackend`, `Text.IFontCatalog`) become simple names under new `using`s; core's `InternalsVisibleTo` gains `Darkraise.Win32UI`, `Darkraise.Win32UI.Tests`, `Darkraise.Imaging.Testing` (Task 6 drops the first); `[assembly: SupportedOSPlatform("windows")]` is gone.
- `1dbffcaa`: `Darkraise.Imaging.Editor` and `Darkraise.Imaging.Testing` reference core; `Testing` drops its Windows platform attribute (it becomes portable in Task 5); `Benchmarks` and its Runner become `net10.0-windows` and reference core and Win32UI; the benchmark rows use `BenchEngines.Create` (a module initializer would be `CA2255` there); `tools/bench-imaging.sh` follows the new output folder; `.gitattributes` and the editor tests' linked fixture follow the asset folder.
- `644d639e`: the engine's 347 test files and 142 asset files move into `Darkraise.Win32UI.Tests` (`Imaging/` and `assets/`; the project's own `Assets/` is merged into `assets/`), a `WindowsTestBackends` module initializer registers the Windows backends for `TestEngines`, and the project references `Darkraise.Imaging.Testing` and `Darkraise.Imaging.Benchmarks`.
- `88b965ab`: `ToleranceGateTests` and `EditorAssemblyTests` follow the moved paths and projects.

- [ ] **Step 1: Check the LFS content is present**

`LFSCHECK` — expected `25` and `IIRC`.

- [ ] **Step 2: Replay the four commits**

From `FW`: `REPLAY 0716e513 1dbffcaa 644d639e 88b965ab`. Then:

```bash
cd C:/Repositories/Personal/darkraise-framework
git ls-files src/Darkraise.Imaging tests/Darkraise.Imaging.Tests | wc -l
find src/Darkraise/Imaging -type f | wc -l
find src/Darkraise.Win32UI/Imaging -type f | wc -l
```

Expected: `0`, `337`, `15`. Remove the untracked build leftovers of the deleted folders: `rm -rf src/Darkraise.Imaging tests/Darkraise.Imaging.Tests`, then `git status --short | grep -v '^[ADMR]' | wc -l` — expected `0`.

- [ ] **Step 3: Check the project graph**

`rg -n "Darkraise\.Imaging\.csproj|Darkraise\.Imaging\.Tests" -g '*.csproj' -g '*.slnx' -g '*.props' .` — expected: no output. `LFSCHECK` — expected `25` and `IIRC` (the assets moved; if it prints `vers`, run `git lfs checkout` and repeat).

- [ ] **Step 4: Format and build**

Run `FMT`. Then `BUILD` (expected `errors: 0`), `COUNT core` and `COUNT win32ui` (expected `total: 0` twice: the merged code is strict-clean).

- [ ] **Step 5: Run the suites**

Free memory first: `pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)"` — expected at least `4` (GB); the corpus tests (PSD files up to 33 MB, camera profiles) now run inside the one Debug Win32UI process instead of one process per namespace, and their peak memory was never measured with the real files, so note the free figure before and, with Task Manager or `pwsh -NoProfile -Command "(Get-Process Darkraise.Win32UI.Tests).PeakWorkingSet64/1MB"` run while the suite is up, the peak. Then run `SUITES` with `--project core,win32ui,editor` as a background task. Expected: `core: passed` (2,155 total), `win32ui: passed` (15,448 total: the 11,972 Win32UI tests plus the engine's 3,476), `editor: passed` (2,015 in 11 shards), nothing failed. The core suite includes `CorePortabilityTests`: the engine in core has no native import. Time: about 25 minutes. A failure that is not a known flake ends the task as BLOCKED with the failing names.

- [ ] **Step 6: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -u
git commit -m "refactor(imaging): merge the engine into core" -m "The portable half of Darkraise.Imaging moves into Darkraise, its WIC and DirectWrite half into Darkraise.Win32UI, and the project is deleted. The engine's tests move into Darkraise.Win32UI.Tests until the split."
git status --short | wc -l; dotnet build-server shutdown
```

Expected: the commit succeeds and `0` is printed.

---

### Task 4: One asset folder and one asset locator

**Files:**
- Move: `tests/Darkraise.Win32UI.Tests/assets/verification/**` to `tests/assets/verification/**` (143 files); restore `tests/Darkraise.Win32UI.Tests/Assets/solid.png`.
- Modify: `tests/Darkraise.Imaging.Testing/VerificationAssets.cs`, the six test helpers that walked up to an `assets` folder, `.gitattributes`, two csproj files, `ToleranceGateTests.cs`.

**Interfaces:**
- Consumes: C1 row `8b0388d2`.
- Produces: C3 `VerificationAssets.LocateRoot()` and `VerificationAssets.Path(relative)`; the shared folder `tests/assets/verification` both hosts will reach.

**Items:** 5

**Depends on:** Task 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

What the commit does (dry run 2, stage 1): the assets move to one folder next to both test projects, so neither host needs a copy; twelve helpers that walked up to the first `assets` directory (and would have stopped in the Win32UI project's own `Assets/` on a case-insensitive disk) call the single locator in `Darkraise.Imaging.Testing`; the nine `.gitattributes` lines (LFS and `-text`) follow the folder; the editor tests' linked fixture and `ToleranceGateTests.TolerancesPath` follow it.

- [ ] **Step 1: Replay the commit**

From `FW`: `REPLAY 8b0388d2`. Then `test -f tests/assets/verification/register.json && test -f tests/Darkraise.Win32UI.Tests/Assets/solid.png && echo layout-ok` — expected `layout-ok`. The disk is case-insensitive, so ask the index (case-sensitive) that the old folder is gone: `git ls-files | grep -c "^tests/Darkraise.Win32UI.Tests/assets/"` — expected `0`. `LFSCHECK` — expected `25` and `IIRC`.

- [ ] **Step 2: Format and build**

Run `FMT`, then `BUILD` (expected `errors: 0`).

- [ ] **Step 3: Run the suites**

Run `SUITES` with `--project win32ui,editor` in the background. Expected: `win32ui: passed` (15,448 total) and `editor: passed` (2,015). Every asset lookup found the shared folder: a missing golden is written fresh by the bootstrapping golden tests and would hide a wrong root, so also run `git status --short | grep -c "^??"` after the suites (the replay staged its renames, so count only untracked files) — expected `0` (no new golden file appeared).

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -u
git commit -m "test(imaging): share one asset folder" -m "The verification assets move to tests/assets so both test hosts reach them, and twelve helpers that walked up to the first assets folder call VerificationAssets instead."
git status --short | wc -l; dotnet build-server shutdown
```

Expected: the commit succeeds and `0` is printed.

---

### Task 5: A portable Darkraise.Imaging.Testing with a fake text backend

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/FakeTextBackend.cs`, `FakeFontCatalog.cs`, `TestRecoveryRoot.cs`, `TestImages.cs` (renamed from `WicTestImages.cs`), `TestDocs.cs`, `MemoryRasterSink.cs`, `PngFixture.cs`, `PngFixture.Encode.cs`, `BmpFixture.cs`, `FixtureWebP.cs`, `IccFixtures.cs`, `IccTestProfiles.cs`; `tests/Darkraise.Tests/Imaging/Text/FakeTextBackendTests.cs`.
- Modify: `tests/Darkraise.Imaging.Testing/TestEngines.cs`, `Darkraise.Imaging.Testing.csproj`, `tests/Darkraise.Tests/Darkraise.Tests.csproj`, the `TestRecoveryRootInitializer.cs` of the Win32UI and editor test hosts, and the Windows host's test files that name a moved helper (`tests/Darkraise.Tests/Imaging/TestRecoveryRootInitializer.cs` is new).
- Delete: `ParallelismCap.cs`.

**Interfaces:**
- Consumes: C1 row `5f682392`; Task 4's locator.
- Produces: C3 (`TestEngines.Use/Create/Codecs/Text/Fonts`, `FakeTextBackend`, `FakeFontCatalog`, `TestRecoveryRoot.Redirect()`); closes register row 29.

**Items:** 29, 5

**Depends on:** Task 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

What the commit does (dry run 2, stage 2): `Darkraise.Imaging.Testing` stops naming the Windows backends. `TestEngines.Create(options)` fills the three backend options the caller left null: text from `FakeTextBackend` (306 lines, an arithmetic-only layout where each grapheme cluster is one filled box 0.6 em wide and 0.8 em tall, identical on every CPU and OS), fonts from `FakeFontCatalog`, codecs null; `TestEngines.Use(codecs, text, fonts)` is the registration hook the Windows hosts call from a module initializer. The recovery-root redirect becomes one public call, `TestRecoveryRoot.Redirect()`, that each host's initializer invokes. Helpers both hosts use move into `Testing` (`WicTestImages.cs` becomes `TestImages.cs`, the one rename: it holds `SyntheticImage`, `PngBuilder`, `BmpBuilder`, `MalformedImages`, `Crc32` and no WIC); `TestDocs` stays internal with `InternalsVisibleTo` to both hosts. `ParallelismCap.cs` is deleted. Five new facts in `FakeTextBackendTests` pin the fake's contract.

- [ ] **Step 1: Prove the tests need the implementation**

From `FW`: `REPLAY 5f682392`. Then move the implementation aside and build the portable host:

```bash
cd C:/Repositories/Personal/darkraise-framework
mv tests/Darkraise.Imaging.Testing/FakeTextBackend.cs "$TEMP/FakeTextBackend.cs.aside"
bash tools/build.sh tests/Darkraise.Tests/Darkraise.Tests.csproj
```

Expected: `errors:` above 0, all of them `CS0103` or `CS0246` naming `FakeTextBackend` (the dry run saw three `CS0103`). Restore the file: `mv "$TEMP/FakeTextBackend.cs.aside" tests/Darkraise.Imaging.Testing/FakeTextBackend.cs`. This shows the five facts cannot compile, let alone pass, without the implementation; the dry run wrote the test first and recorded the same `CS0103` failure before the implementation (`L/dry-run-2-report.md`, stage 2).


- [ ] **Step 2: Build with the implementation and run the new tests**

`BUILD` — expected `errors: 0`. `TEST core FakeTextBackendTests` — expected `core: passed`, 5 total.

- [ ] **Step 3: Format, run the suites and commit**

Run `FMT`. Run `SUITES` with `--project core,win32ui,editor` in the background. Expected: `core: passed` (2,160 total: 2,155 plus the five new facts), `win32ui: passed` (15,448), `editor: passed` (2,015). Then:

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -u
git commit -m "test(imaging): portable Darkraise.Imaging.Testing" -m "TestEngines no longer names the Windows backends: it defaults to a deterministic fake text backend and takes a registration hook that each Windows test host calls from a module initializer. Shared helpers move into the testing library."
git status --short | wc -l; dotnet build-server shutdown
```

Expected: the commit succeeds and `0` is printed.

---

### Task 6: The test split

**Files:**
- Move: 311 test files from `tests/Darkraise.Win32UI.Tests/Imaging/**` to `tests/Darkraise.Tests/Imaging/**`; the 36 Windows-required files stay (`dry-run-2-split.tsv` lists every file's host, category and action).
- Create (Windows host): `Imaging/Formats/ExportServiceJpegTests.cs`, `Imaging/Formats/OpenAsyncGifTests.cs`, `Imaging/Formats/WicDecoderTestExtensions.cs`, `Imaging/Text/WindowsFontCatalogTests.cs`, `Imaging/Architecture/WindowsImagingAssemblyTests.cs`; copies of `HangGuard.cs` and `VerificationHooksCollection.cs` in both hosts.
- Modify: `ExportServiceTests`, `OpenAsyncTests`, `TextModelTests`, `ImagingAssemblyTests` (cut or retargeted at core), four tests that decoded through WIC (`CompositeSamplerParallelTests`, `AutosaveTests`, `RawProbeTests`, `DfpEntryCapTests`), `PngDecoderTests` and `PngWicParityTests`; `src/Darkraise.Win32UI/Imaging/Wic/WicDecoder.cs` (the internal `TileStore` overload is deleted); `src/Darkraise/Darkraise.csproj` (`InternalsVisibleTo` for `Darkraise.Win32UI` is removed).

**Interfaces:**
- Consumes: C1 row `89bc78a1`; `L/dry-run-2-split.tsv`; C3.
- Produces: C2's two test hosts; `Darkraise.Tests` carries the portable engine tests.

**Items:** 5

**Depends on:** Task 5

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

What the commit does (dry run 2, stage 3): categories 2, 3 and 4 of `L/test-classification.md` and the unsure file move to the portable host; category 1 (Windows-required: WIC, DirectWrite, system-codec, benchmark and `PreMoveDfp` tests) stays. `ExportServiceTests`, `OpenAsyncTests` and `TextModelTests` are cut into a portable and a Windows file; `ImagingAssemblyTests` is rewritten for core (`ReferencesOnlyDotNet`, the friend list `["Darkraise.Imaging.Testing", "Darkraise.Tests", "Darkraise.Win32UI.Tests"]`, the asset register) and its native-library rule moves to `WindowsImagingAssemblyTests` against `Darkraise.Win32UI`'s 19 system libraries. Four tests that decoded WIC output now use the managed `PngDecoder`, a hand-built 38-byte TIFF or a created `.dfp`. The `WicDecoder.Decode(…, TileStore, …)` overload becomes a test-side extension method. A test namespace named `Testing` is forbidden (it shadows `Darkraise.Imaging.Testing`).

- [ ] **Step 1: Replay the commit**

From `FW`: `REPLAY 89bc78a1`. Then:

```bash
cd C:/Repositories/Personal/darkraise-framework
find tests/Darkraise.Tests/Imaging -name '*.cs' | wc -l
find tests/Darkraise.Win32UI.Tests/Imaging -name '*.cs' | wc -l
```

Expected: `312` and `36` (Task 7 adds one file to each host, `313` and `37`). Then check that no engine test file is left in both hosts: `comm -12 <(cd tests/Darkraise.Tests/Imaging && find . -name '*.cs' | sort) <(cd tests/Darkraise.Win32UI.Tests/Imaging && find . -name '*.cs' | sort)` — expected exactly `./HangGuard.cs`, `./TestRecoveryRootInitializer.cs` and `./VerificationHooksCollection.cs` (each host keeps its own copy; after Task 7 `./CorpusAttribute.cs` joins them).

- [ ] **Step 2: Format and build**

Run `FMT`. `BUILD` — expected `errors: 0`. `COUNT core` — expected `total: 0`.

- [ ] **Step 3: Run the suites**

Run `SUITES` with `--project core,win32ui,editor` in the background. Expected, with the LFS content present: `core: passed` with 5,390 total (18 skipped), `win32ui: passed` with 12,218 total (1 skipped), `editor: passed` with 2,015. The core run takes about 14 minutes in Debug. The sums must agree: 5,390 + 12,218 = 17,608 = 2,155 + 5 + 11,972 + 3,476. A failing test that is not a known flake: classify it (a wrong fix, a test that really needs Windows, a defect) and end the task as BLOCKED with the names; never delete or skip a test to get green.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -u
git commit -m "test(imaging): split the engine tests by host" -m "The portable engine tests move into Darkraise.Tests, where they run on Windows, Ubuntu and macOS against the fake text backend; the WIC, DirectWrite, system-codec and benchmark tests stay in Darkraise.Win32UI.Tests."
git status --short | wc -l; dotnet build-server shutdown
```

Expected: the commit succeeds and `0` is printed.

---

### Task 7: The corpus trait and the Linux and macOS fixes

**Files:**
- Create: `tests/Darkraise.Tests/Imaging/CorpusAttribute.cs`, `tests/Darkraise.Win32UI.Tests/Imaging/CorpusAttribute.cs`.
- Modify: 32 test files (the commit `9eae5271`): the 20 classes that read an LFS fixture, the disk-full fault tests, five Windows-file-semantics facts, the hang bounds and three timing gates.

**Interfaces:**
- Consumes: C1 row `9eae5271`; C4.
- Produces: C4's `Category=Corpus` trait on exactly the LFS-reading classes, so a checkout without LFS can leave them out.

**Items:** 5

**Depends on:** Task 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

What the commit does (dry run 2, stage 4): `[Corpus]` (an `ITraitAttribute`, `Category=Corpus`) goes on the 20 classes that read LFS fixtures (19 portable, `PreMoveDfpTests` in the Windows host); six fault-injection files inject `IoErrors.DiskFullError` instead of Windows code 112; five facts that rely on Windows file semantics (a read-only or held-open destination, a deletable open file) get `Assert.SkipUnless(OperatingSystem.IsWindows(), …)`; wall-clock waits use `HangGuard.Timeout`; three speed gates carry `[Trait("Category", "Timing")]`; `CameraProfileStoreTests.PlaceCorpus` takes a nullable default so the two-level layout exists on Unix.

- [ ] **Step 1: Replay the commit**

From `FW`: `REPLAY 9eae5271`. Then `rg -l "\[Corpus\]" tests | wc -l` — expected `20`.

- [ ] **Step 2: Format and build**

Run `FMT`, then `BUILD` (expected `errors: 0`).

- [ ] **Step 3: Run the suites, with and without the trait**

Run `SUITES` with `--project core,win32ui,editor` in the background. Expected: all three passed with the totals of Task 6 (core 5,390, win32ui 12,218, editor 2,015). Then run, in the background: `bash tools/test.sh --project core --no-build --exclude-trait Category=Corpus` — expected `core: passed` with 5,012 total (18 skipped); and `bash tools/test.sh --project win32ui --no-build --exclude-trait Category=Corpus` — expected `win32ui: passed` with 12,213 total (derived: 12,218 less the five `PreMoveDfpTests` facts; the dry run measured only that the filter then matched nothing).

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -u
git commit -m "test(imaging): corpus trait and portable fixes" -m "Tests that read LFS fixtures carry Category=Corpus so a checkout without LFS can leave them out. Disk-full injection, Windows-only file semantics, hang bounds and speed gates are made portable for Ubuntu and macOS."
git status --short | wc -l; dotnet build-server shutdown
```

Expected: the commit succeeds and `0` is printed.

---

### Task 8: The runner, the workflows and the CI floor

**Files:**
- Modify: `tools/lib.sh`, `tools/test.sh`, `tools/orphans.ps1`, `.github/workflows/ci.yml`, `.github/workflows/publish.yml`, `.github/workflows/portable-tests.yml` (the commit `e1cc2c30`); then `.github/workflows/portable-tests.yml` again for the test floor.

**Interfaces:**
- Consumes: C1 row `e1cc2c30`; C4.
- Produces: a runner with three suites (`core`, `win32ui`, `editor`); CI jobs that match C4; the package list without `Darkraise.Imaging`.

**Items:** 5

**Depends on:** Task 7

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

What the commit does (dry run 2, stage 6): the `imaging` suite disappears from `tools/lib.sh` and `tools/test.sh` (`--project imaging` is refused with exit 2; `--shard` applies to the editor only); `ci.yml` and `publish.yml` lose their Imaging step and the Win32UI step gains `--exclude-trait Category=SystemFontDependent` (the exclusion moves exactly from the deleted step), `publish.yml` no longer packs `Darkraise.Imaging`; `portable-tests.yml` loses its `imaging` job and its core job excludes `Category=Corpus`; `tools/orphans.ps1`'s pattern drops `Imaging.Tests`. The `.yml` and `.ps1` files are CRLF; a replay runs once on fresh files.

- [ ] **Step 1: Replay the commit**

From `FW`: `REPLAY e1cc2c30`. Then `bash tools/test.sh --project imaging; echo "exit $?"` — expected `unknown suite 'imaging' (core, win32ui, editor or all)` and `exit 2`. `rg -n "Darkraise\.Imaging\.csproj|Darkraise\.Imaging\.Tests" -g '*.yml' -g '*.sh' -g '*.ps1' -g '*.csproj' -g '*.slnx' .` — expected: no output.

- [ ] **Step 2: Run the whole runner end to end**

Format (`FMT`), then run `bash tools/test.sh --project all` as a background task with a 3600000 ms timeout and wait for it. Expected: `core: passed` (5,390), `win32ui: passed` (12,218), `editor: passed` (2,015), exit 0.

- [ ] **Step 3: Commit the runner**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -u
git commit -m "build(tests): drop the imaging suite from runner" -m "The engine's tests live in Darkraise.Tests and Darkraise.Win32UI.Tests now. The runner has three suites; the workflows run the corpus where LFS is checked out and leave it out on Ubuntu and macOS; the package list no longer names Darkraise.Imaging."
git status --short | wc -l
```

Expected: the commit succeeds and `0` is printed.

- [ ] **Step 4: Add the test floor to the portable core job**

Open `.github/workflows/portable-tests.yml` with the Read tool and find the core job's `Test` step: its `run` is a folded command that ends with `--report-trx --results-directory test-results/core`. With the Edit tool, insert `--minimum-expected-tests 4000` into that command directly before `--report-trx` (one more space-separated option on the same line as the other options, keeping the file's CRLF line ends). The floor guards against a filter that silently drops the suite: the Ubuntu run executes about 5,100 tests (5,390 less 217 corpus, the `Timing` tests and 18 skipped).

- [ ] **Step 5: Verify and commit the floor**

`rg -n "minimum-expected-tests" .github/workflows` — expected: exactly one line, in `portable-tests.yml`, with `4000`. Then:

```bash
cd C:/Repositories/Personal/darkraise-framework
git add .github/workflows/portable-tests.yml
git commit -m "ci(tests): add a test floor to the portable job" -m "The portable core job now runs the engine tests too, so it fails when fewer than 4000 tests execute instead of passing on an empty filter."
git status --short | wc -l; dotnet build-server shutdown
```

Expected: the commit succeeds and `0` is printed.

---

### Task 9: Documentation and package descriptions

**Files:**
- Modify: `CHANGELOG.md`, `CLAUDE.md`, `src/Darkraise/README.md`, `src/Darkraise/Imaging/README.md`, `src/Darkraise/Darkraise.csproj` (Description and PackageTags), `src/Darkraise.Win32UI/README.md`, `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` (Description and PackageTags), `src/Darkraise.Imaging.Editor/README.md`, `src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj` (Description).

**Interfaces:**
- Consumes: C2, C3, C4.
- Produces: documentation that matches the merged layout (spec §8).

**Items:** 5

**Depends on:** Task 8

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

**How the edits below read.** Each edit is an `OLD` and `NEW` pair in a text block, applied with the Edit tool to the file named above it. `OLD` is a fragment of one line, never spanning a line end (the Markdown and project files here are CRLF, so a multi-line match would fail); it must occur once in the file, and if the tool reports it is not unique, extend it with the words before it on the same line. `NEW` replaces it exactly; where `NEW` spans several lines, they are separated by a line feed, and a new line inserted after a CRLF line is normalised by git on commit. Nothing in a block is escaped: a backtick is a backtick. Read each file before editing it.

- [ ] **Step 1: CHANGELOG, the engine entries**

`CHANGELOG.md`, under `## [Unreleased]` / `### Added`:

```text
OLD: - `Darkraise.Imaging`: a tiled, layered image engine (documents, layers and history, compositing and
NEW: - `Darkraise.Imaging.*` (in `Darkraise`): a tiled, layered image engine (documents, layers and history, compositing and
```

```text
OLD: PSD and WIC formats,
NEW: PSD, managed PNG and BMP,
```

```text
OLD: Windows only, NativeAOT compatible, references only .NET; raw
NEW: cross-platform, NativeAOT compatible, references only .NET; raw
```

```text
OLD: and WebP decoders plug in through `IRawDecoder` and `IImageCodecPlugin`.
NEW: and WebP decoders plug in through `IRawDecoder` and `IImageCodecPlugin`.
  JPEG, TIFF and GIF come from an `IImageCodecBackend` and text from an `ITextBackend` and `IFontCatalog`,
  which a host sets on `EngineOptions`; `Darkraise.Win32UI` supplies the Windows ones (WIC, DirectWrite)
  through `EngineOptions.UseWindowsImaging()`. An engine without a text backend loads and saves documents
  with text layers unchanged and draws the text transparent.
```

```text
OLD: tolerance tables and asset registers for imaging tests
NEW: tolerance tables, asset registers and a deterministic fake text backend for imaging tests, portable (`net10.0`)
```

- [ ] **Step 2: CHANGELOG, the build line and the Breaking item**

`CHANGELOG.md`, under `### Changed`. The first two edits fix the sentence "builds with ..., as `Darkraise.Imaging` does", which spans two lines:

```text
OLD: latest-recommended`, as
NEW: latest-recommended`, the engine
```

```text
OLD: `Darkraise.Imaging` does. Five rules
NEW: included. Five rules
```

If the first OLD is not unique, include `` `Darkraise` (core) builds with `TreatWarningsAsErrors` and `AnalysisLevel=`  `` before it. Then the Breaking item, inserted before the existing first Breaking bullet:

```text
OLD: - **Breaking:** `Darkraise.Win32UI` public names changed so that every naming rule passes.
NEW: - **Breaking:** `Darkraise.Imaging` is no longer a project or a package: its code is part of `Darkraise`, under the
  same `Darkraise.Imaging.*` namespaces, and its Windows half is in `Darkraise.Win32UI`.
  - Replace a `ProjectReference` or `PackageReference` to `Darkraise.Imaging` with one to `Darkraise`; a host
    that wants JPEG, TIFF and GIF or text also references `Darkraise.Win32UI` (`net10.0-windows`) and creates its
    engine with `EngineOptions.UseWindowsImaging()` (`using Darkraise.Win32UI.Imaging;`). Without it an engine
    has no system codecs and no text backend.
  - `Darkraise.Imaging.Windows.WindowsImaging` is `Darkraise.Win32UI.Imaging.WindowsImaging`; `WicFactory`,
    `WicDecoder`, `WicEncoder` and the DirectWrite types are in `Darkraise.Win32UI.Imaging` too.
  - `ExportService` comes from `EngineRuntime.Export`; `TextParametricContent`'s constructor takes the text
    backend; `DecodedImage`, `MetadataBlocks`, `ChromaSubsampling`, `TiffCompression` and `PixelDepthOption` moved
    from `Darkraise.Imaging.Formats.Wic` to `Darkraise.Imaging.Formats`.
  - `Darkraise.Imaging.Benchmarks` and its runner target `net10.0-windows`; `Darkraise.Imaging.Testing`'s
    `TestEngines.Create` no longer registers the Windows backends: a Windows test host calls
    `TestEngines.Use(WindowsImaging.Codecs, WindowsImaging.Text, WindowsImaging.Fonts)` once.
- **Breaking:** `Darkraise.Win32UI` public names changed so that every naming rule passes.
```

- [ ] **Step 3: CLAUDE.md**

`CLAUDE.md` (each `OLD` is inside one line of the file):

```text
OLD: [--project core|win32ui|imaging|editor|all]
NEW: [--project core|win32ui|editor|all]
```

```text
OLD: imaging and editor run one namespace per process
NEW: the editor runs one namespace per process, and core runs the engine's tests too (about 14 minutes in Debug: use a filter text while iterating, and `--exclude-trait Category=Corpus` where the LFS corpus is not checked out)
```

```text
OLD: **Darkraise.Imaging is Windows-only and references only .NET** - WIC, DirectWrite and other Windows system DLLs are allowed; third-party native libraries are not (raw and WebP decoders are host plug-ins). Its suite runs with `tools/test.sh --project imaging`.
NEW: **The image engine is in core and is cross-platform; its Windows half is in Win32UI** - `src/Darkraise/Imaging` (namespaces `Darkraise.Imaging.*`) references only .NET and has no native import (`CorePortabilityTests`); JPEG/TIFF/GIF (WIC) and text (DirectWrite) are backends behind `IImageCodecBackend`, `ITextBackend` and `IFontCatalog`, implemented in `src/Darkraise.Win32UI/Imaging` and selected with `EngineOptions.UseWindowsImaging()`; without them text layers load and save unchanged and draw transparent. Raw and WebP decoders are host plug-ins; third-party native libraries are not allowed. The engine's portable tests run in `Darkraise.Tests` on three operating systems, its Windows tests in `Darkraise.Win32UI.Tests`.
```

```text
OLD: references only .NET, `Darkraise`, `Darkraise.Win32UI` and `Darkraise.Imaging`, and grants
NEW: references only .NET, `Darkraise` and `Darkraise.Win32UI`, and grants
```

```text
OLD: in `Darkraise`, `Darkraise.Win32UI`, the imaging projects and the Imaging editor
NEW: in `Darkraise` (engine included), `Darkraise.Win32UI` and the Imaging editor
```

```text
OLD: ~19,600 tests across four suites (core 2,155, Win32UI 11,972, imaging 3,476 in 32 shards, editor 2,015 in 11 shards)
NEW: ~19,600 tests across three suites (core 5,390 including 3,235 engine tests, Win32UI 12,218, editor 2,015 in 11 shards)
```

```text
OLD: **All four suites are Microsoft Testing Platform executables**
NEW: **All three suites are Microsoft Testing Platform executables**
```

```text
OLD: or use only the simple options.
NEW: or use only the simple options.
- **Test traits:** `Category=Corpus` marks the classes that read the Git LFS corpus (`tests/assets/verification/corpus`), `Category=SystemFontDependent` the goldens pinned from a Windows font, `Category=Timing` the wall-clock gates; the portable CI jobs exclude Timing and Corpus. Test assets live in `tests/assets/verification` and are reached only through `VerificationAssets.Path`.
```

```text
OLD: SpaceRanger, and `CorePortabilityTests`
NEW: SpaceRanger, the engine's portable tests (`Imaging/`, against a fake text backend) and `CorePortabilityTests`
```

```text
OLD: Automation, CrashDump and the source generators
NEW: Automation, CrashDump, the source generators and the engine's Windows tests (WIC, DirectWrite, system codecs, benchmarks)
```

```text
OLD: darkfoto's `dfverify bench` measures them alongside its own rows.
NEW: darkfoto's `dfverify bench` measures them alongside its own rows.
- **Darkraise.Imaging.Testing** - the engine's test support (`net10.0`, core only): image comparison, tolerance tables, asset registers, `VerificationAssets`, `TestEngines` (portable, with `FakeTextBackend`; a Windows test host registers the Windows backends with `TestEngines.Use`) and shared fixtures. Not packed.
```

```text
OLD: shared by the WpfEx/Win32UI implementations.
NEW: shared by the WpfEx/Win32UI implementations.
- **Imaging/** - the image engine (namespaces `Darkraise.Imaging.*`): documents, layers, history, compositing, colour, raw develop, `.dfp`/PSD/PNG/BMP formats, text, the backend seams (`IImageCodecBackend`, `ITextBackend`, `IFontCatalog`) and recovery.
```

```text
OLD: `TryWriteFor` dumps another process), `DumpKind`.
NEW: `TryWriteFor` dumps another process), `DumpKind`.
- **Imaging/** - the engine's Windows backends (WIC codecs, DirectWrite text and fonts): `WindowsImaging`, `UseWindowsImaging()`, namespace `Darkraise.Win32UI.Imaging`.
```

- [ ] **Step 4: READMEs, descriptions and tags**

`src/Darkraise/README.md`:

```text
OLD: | Settings and config | `IApplicationSettings<T>`, `IAppConfig<T>` with JSON and INI providers |
NEW: | Settings and config | `IApplicationSettings<T>`, `IAppConfig<T>` with JSON and INI providers |
| Imaging | a tiled, layered image engine: documents, layers and history, compositing, colour management, raw develop, `.dfp`, PSD, managed PNG and BMP, text and shapes; the Windows codecs and text come from `Darkraise.Win32UI` |
```

`src/Darkraise/Darkraise.csproj`:

```text
OLD: HTML/XPath parsing, and shared MVVM abstractions.
NEW: HTML/XPath parsing, shared MVVM abstractions, and a tiled, layered image engine.
```

```text
OLD: ;cross-platform;zero-dependencies
NEW: ;cross-platform;zero-dependencies;imaging;image-editor
```

`src/Darkraise.Win32UI/README.md`:

```text
OLD:   folding, multi-caret and find/replace.
NEW:   folding, multi-caret and find/replace.
- **The image engine's Windows backends** — WIC codecs for JPEG, TIFF and GIF and DirectWrite text for the engine in `Darkraise`, enabled with `EngineOptions.UseWindowsImaging()`.
```

`src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`:

```text
OLD: Includes Windows automation (input, windows, screen capture, OCR, triggers) and crash dumps.
NEW: Includes Windows automation (input, windows, screen capture, OCR, triggers), crash dumps, and the image engine's Windows codecs and DirectWrite text.
```

```text
OLD: ;code-editor;automation
NEW: ;code-editor;automation;imaging
```

`src/Darkraise.Imaging.Editor/README.md`:

```text
OLD: `Darkraise`, `Darkraise.Win32UI` and `Darkraise.Imaging`, and grants internals only to
NEW: `Darkraise` and `Darkraise.Win32UI`, and grants internals only to
```

`src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj`:

```text
OLD: An embeddable image editor over Darkraise.Imaging:
NEW: An embeddable image editor over the Darkraise image engine:
```

`src/Darkraise/Imaging/README.md` (LF file):

```text
OLD: calls only Windows system libraries (WIC, DirectWrite, ole32, shlwapi); raw and WebP
NEW: has no native import and runs on every OS (JPEG, TIFF, GIF and text come from the Windows backends in `Darkraise.Win32UI.Imaging`); raw and WebP
```

```text
OLD: `.dfp`, PSD, WIC codecs, DCP, export, `IRawDecoder`, `IImageCodecPlugin`
NEW: `.dfp`, PSD, managed PNG and BMP, the codec backend seam, DCP, export, `IRawDecoder`, `IImageCodecPlugin`
```

```text
OLD: text layers (DirectWrite)
NEW: text layers and the text backend seam
```

```text
OLD: | `Darkraise.Imaging.Interop` | `Darkfoto.Engine.Interop` | DirectWrite interop |
NEW: | `Darkraise.Win32UI.Imaging` | `Darkfoto.Engine.Interop` and the Windows backends | WIC codecs, DirectWrite text and interop (in `Darkraise.Win32UI`) |
```

- [ ] **Step 5: Verify and commit**

`rg -n "Windows only|Windows-only|calls only Windows" CHANGELOG.md src/Darkraise/Imaging/README.md` — read each hit: none may still describe the engine as Windows-only (entries about the editor, which says `Windows only`, stay). `rg -n "imaging\)|--project imaging|four suites" CLAUDE.md` — expected: no output. `BUILD` — expected `errors: 0` (the csproj text edits). Then:

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -u
git commit -m "docs(imaging): describe the merged engine" -m "Records the move of Darkraise.Imaging into Darkraise and its Windows half into Darkraise.Win32UI as a breaking change, and brings CLAUDE.md, the READMEs and the package descriptions up to date."
git status --short | wc -l; dotnet build-server shutdown
```

Expected: the commit succeeds and `0` is printed.

---

### Task 10: darkfoto follows the merge

**Files:**
- Modify (darkfoto, the dry-run 3 commits): `src/Darkfoto.App/Darkfoto.App.csproj`, `src/Darkfoto.Engine.Gpu/Darkfoto.Engine.Gpu.csproj`, `src/Darkfoto.Engine.Native/Darkfoto.Engine.Native.csproj`, `tests/Darkfoto.Benchmarks/Darkfoto.Benchmarks.csproj`, `tests/Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj`, `tests/Darkfoto.Verification.Tests/Darkfoto.Verification.Tests.csproj`, `tests/Darkfoto.Engine.Native.Tests/Darkfoto.Engine.Native.Tests.csproj`, `darkfoto.sln`, `tests/Directory.Build.props`, the 14 `.cs` files that name `Darkraise.Imaging.Windows`, `tests/Darkfoto.Verification.Tests/AssemblyRefInspectorTests.cs`.
- Modify (a second darkfoto commit): `CLAUDE.md`, `assets/verification/corpus/dcp/README.md`, `docs/design/14-verification-infrastructure.md`, `src/Darkfoto.App/Shell/ITabDocument.cs`, `src/Darkfoto.App/Shell/WorkspaceTabDocument.cs`.

**Interfaces:**
- Consumes: the framework branch with Tasks 2 to 9 committed (darkfoto builds against `FW` in place through `$(DarkraisePath)`, whose default is the framework checkout two directories up); the darkfoto kit (`kit/cross-platform-4c` in `DF`, head `de89dfd0`; if missing, restore it with `git fetch <FW>/docs/superpowers/plans/2026-10-11-cross-platform-4c-the-move.darkfoto-kit.bundle kit/cross-platform-4c:kit/cross-platform-4c` from `DF`); `L/dry-run-3-report.md`.
- Produces: darkfoto on its branch building strict-clean against the merged framework, with its suites equal to the baseline.

**Items:** 5

**Depends on:** Task 9

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

What the kit does (dry run 3): every `ProjectReference` to `Darkraise.Imaging.csproj` becomes one to `Darkraise.csproj` (plus `Darkraise.Win32UI` where the project names `UseWindowsImaging()` and did not reference it); exactly four projects move to `net10.0-windows` (`Engine.Native`, `Engine.Native.Tests`, `Verification.Core`, `Verification.Tests`: each reverted probe failed with `NU1201` or `CS0234`; `Engine.Gpu` stays `net10.0`); `darkfoto.sln` loses the `Darkraise.Imaging` project block (its other framework entries are literal `..\darkraise-framework\` paths and stay); 14 files change `using Darkraise.Imaging.Windows;` to `using Darkraise.Win32UI.Imaging;`; `tests/Directory.Build.props`' comment is corrected; two `AssemblyRefInspectorTests` expectations name the new assembly graph. No site needs a new `UseWindowsImaging()` call: all 31 engine-creation sites already select the Windows backends. darkfoto's NativeAOT gate passed against the merged framework in the dry run, and its AOT closure gains no assembly.

- [ ] **Step 1: Check the starting point**

From `FW`: `git branch --show-current && git status --short | wc -l && git log --oneline master..HEAD | wc -l` — expected `feat/cross-platform-4c`, `0`, and the number of commits Tasks 2 to 9 made (9). From `DF`: `git branch --show-current && git status --short | wc -l && git rev-parse --short kit/cross-platform-4c` — expected `feat/cross-platform-4c`, `0`, `de89dfd0`.

- [ ] **Step 2: Replay the kit**

From `DF`: `git cherry-pick -n 4a143411 354a01dd de89dfd0` (one command, in this order). A conflict or `error:` ends the task as BLOCKED with the output. Then:

```bash
cd C:/Repositories/Personal/darkfoto
git diff --cached --shortstat
git diff --cached --name-only --diff-filter=AMR -- '*.cs' | xargs -r csharpier format; git add -u
git grep -n "Darkraise.Imaging.Windows\|Darkraise.Imaging.Darkraise.Imaging.csproj" -- '*.cs' '*.csproj' '*.props' '*.sln' | wc -l
```

Expected: `24 files changed, 32 insertions(+), 44 deletions(-)` (formatting may move one using line), and `0` from the `git grep`.

- [ ] **Step 3: Build darkfoto strict against the merged framework**

`timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; dotnet build-server shutdown` — expected: prints nothing (darkfoto is strict, so a warning is an error). Check the build used the framework checkout: `timeout 900 dotnet build src/Darkfoto.Engine.Native/Darkfoto.Engine.Native.csproj -c Release -v:n -nologo 2>&1 | grep -o "darkraise-framework[^ ]*csproj" | sort -u` — expected exactly `darkraise-framework\src\Darkraise\Darkraise.csproj` and `darkraise-framework\src\Darkraise.Win32UI\Darkraise.Win32UI.csproj`, and no `src\Darkraise.Imaging.Windows|Darkraise.Imaging.Darkraise.Imaging.csproj` path.

- [ ] **Step 4: Run the darkfoto suites**

Run `timeout 7200 bash "$L/app-sequence.sh" net10.0-windows > "$L/after-darkfoto.txt" 2>&1` (with `L` defined) in the background, waited for with the Monitor tool, then `dotnet build-server shutdown` in `DF`. The script's argument is the target framework folder of `Darkfoto.Engine.Native.Tests` and `Darkfoto.Verification.Tests` (they moved from `net10.0`). Expected: each namespace's `total:` and `failed:` lines equal `L/baseline-darkfoto.txt`'s (the baseline is 1,137 tests in all, 0 failed, with the real corpus); a known flake (`Darkfoto.App.Tests.Desktop` when Windows refuses the foreground, `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load) is rerun alone and the alone-run's lines are compared. The two `AssemblyRefInspectorTests` must pass (they failed in the dry run before the kit's last commit).

- [ ] **Step 5: Run darkfoto's NativeAOT gate**

`pwsh -NoProfile -File build/verify-aot.ps1` from `DF` (add `-r win-x64` if the script asks for it; use a 2400 s timeout and the Monitor tool). Expected: both publishes finish with no `IL2xxx`, `IL3xxx` or AOT diagnostic, `smoke OK` for `Darkfoto.App.exe --verify-smoke` and `dfverify.exe smoke-engine`, and `NFR-12 aot-gate PASSED`. The script writes `publish/` folders into `DF` (git-ignored): leave them. If the script refuses to run for a reason unrelated to the merge, note it and continue; the same script passed in the dry run.

- [ ] **Step 6: Commit the follow**

```bash
cd C:/Repositories/Personal/darkfoto
git commit -m "build: follow the framework's engine merge" -m "Darkraise.Imaging is part of Darkraise now and its Windows backends are in Darkraise.Win32UI: reference the merged projects, import Darkraise.Win32UI.Imaging, move the four projects that need Win32UI to net10.0-windows, and update the reference checks."
git status --short | wc -l
```

Expected: the commit succeeds and `0` is printed.

- [ ] **Step 7: Correct the darkfoto text the merge made false**

Five edits with the Edit tool (single-line fragments; read each file first; the files may be LF or CRLF, so match inside one line):

```text
CLAUDE.md
OLD: which the engine (darkraise-framework's `Darkraise.Imaging`
NEW: which the engine (part of darkraise-framework's `Darkraise`
```

```text
assets/verification/corpus/dcp/README.md
OLD: `tests/Darkraise.Imaging.Tests/assets/verification/corpus/dcp/README.md`
NEW: `tests/assets/verification/corpus/dcp/README.md`
```

```text
docs/design/14-verification-infrastructure.md
OLD: # net10.0 class library, no UI/engine-UI refs: asset register,
NEW: # net10.0-windows class library (Darkraise.Win32UI via the benchmarks): asset register,
```

```text
src/Darkfoto.App/Shell/ITabDocument.cs
OLD: constructor is internal to Darkraise.Imaging, so a strip bound to the workspace directly would be
NEW: constructor is internal to the Darkraise assembly, so a strip bound to the workspace directly would be
```

```text
src/Darkfoto.App/Shell/WorkspaceTabDocument.cs
OLD: Darkraise.Imaging — and EditorDocument already marshals its own IsDirty update onto the UI thread
NEW: the Darkraise assembly — and EditorDocument already marshals its own IsDirty update onto the UI thread
```

Rebuild the two projects that hold the `.cs` comments: `timeout 900 dotnet build src/Darkfoto.App/Darkfoto.App.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) "; dotnet build-server shutdown` — expected: prints nothing. Then:

```bash
cd C:/Repositories/Personal/darkfoto
git add -u
git commit -m "docs: follow the framework's engine merge" -m "Five places still named Darkraise.Imaging as a project or its old test folder."
git status --short | wc -l
```

Expected: the commit succeeds and `0` is printed. The other places that now read oddly (the `CHANGELOG.md` line about the engine, `docs/implementation-plan.md`, `docs/requirements.md`, some benchmark comments, the redundant platform attribute in `NativeInfo.cs`) are left for the owner; Task 11 records them.


---

### Task 11: Registers and the follow-up rows

**Files:**
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md` (through `scripts/register`), `docs/superpowers/plans/completed.md` is not touched (finishing writes it).

**Interfaces:**
- Consumes: the Assumptions list of this plan; `L/dry-run-3-report.md` section on the modder.
- Produces: rows 5 and 29 scheduled against this plan; follow-up rows so nothing the dry runs found is lost.

**Items:** 5, 29

**Depends on:** Task 10

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Check the rows**

From `FW`, with `PLUGIN` the dr-superpowers plugin root and `R=docs/superpowers/registers/2026-10-09-cross-platform.md`: `grep -E '^\| (5|29) ' "$R" | grep -c planned` — expected `2` (the plan author assigned rows 5 and 29 to this plan; both are in the state `planned`).

- [ ] **Step 2: Add the follow-up rows**

Run items 1, 2, 3 and 5 with `bash "$PLUGIN/scripts/register" add "$R" "<item>" --state open --note "<note>"` (use `--state deferred` where the item says so); item 4 updates two existing rows:

1. Item `Spec 4c NEEDS CI: the portable host's first Ubuntu and macOS run: DevelopChainGoldenTests (16-bit libm goldens), the kernel parity tests, load-sensitive waits on 3 to 4 core runners (InteractiveSessionTests, RevisionReadConcurrencyTests, WorkerPoolTests, RenderDirectorTests, DocumentSpineTests), ApplicationNameTests, RecoveryProbe's Windows retry filter, TempHygieneTests on macOS, and the fake text backend's tests`; note `owner pushes a feat/** branch; fix what the runners show`.
2. Item `Spec 4c: ToleranceGateTests compares against origin/master:tests/assets/verification/tolerances.json, which exists only after the move lands on origin/master, so the loosening gate passes with a warning until then`; `--state deferred`; note `self-heals once pushed`.
3. Item `Spec 4c follow-ups: rename Darkraise.Imaging.Testing.RectI (public, used by ImageCompareResult and darkfoto's dfverify) to end the RectI aliasing; delete the redundant PortableAttribute and its 20 uses; consider moving WindowsImagingAssemblyTests next to Win32UI's own architecture tests; take the two DCP corpus files (241 KB) out of LFS so the Develop corpus tests run on Ubuntu and macOS; delete the editor tests' TestRecoveryRootInitializer indirection`; `--state deferred`; note `dry-run 2 open questions, none blocks anything`.
4. Update the two modder rows instead of adding a duplicate: `bash "$PLUGIN/scripts/register" set "$R" 26 open --note "framework 4c is on branch feat/cross-platform-4c: drop the Darkraise.Imaging project reference (DarkraiseModder.csproj:18); ImageEditorTest.cs:856-864 must read tests/assets/verification/icc, not tests/Darkraise.Imaging.Tests/assets/verification/icc; the modder session merges together with the framework branch"` and `bash "$PLUGIN/scripts/register" set "$R" 28 open --note "ImagingHost.cs:44-50 needs .UseWindowsImaging() and using Darkraise.Win32UI.Imaging; the modder engine has had no system codecs or text since the 4a seams (EngineRuntime has no defaults), so this is a behaviour change to test: JPEG, TIFF and GIF import and export and the text tool start working"`.

5. Item `darkfoto text the framework merge made odd, left for the owner: CHANGELOG.md:20 (the engine "lives in Darkraise.Imaging"), docs/implementation-plan.md:1049 and :1062 (Verification.Core is net10.0-windows now), docs/requirements.md:222 and :442 (D-IM7 and ImagingAssemblyTests now live in core), comments that name the Darkraise.Imaging.Tests project (BenchmarkHarnessDevelopRawProfileScrubRowTests.cs:9,72, BenchmarkHarnessDevelopScrubRowTests.cs:9-10, DevelopRawProfileScrubBench.cs:85,408-409, TempHygieneInitializer.cs:10), the now redundant [assembly: SupportedOSPlatform("windows")] in Darkfoto.Engine.Native/NativeInfo.cs, and darkfoto.sln naming the framework projects by a literal ..darkraise-framework path instead of DarkraisePath`; `--state deferred`; note `darkfoto session; Verification.Core now references Darkraise.Win32UI, which doc 14 said it would not`.

- [ ] **Step 3: Verify and commit**

`bash "$PLUGIN/scripts/register" check "$R" | tail -1` — expected `register: 0 errors`. Then:

```bash
cd C:/Repositories/Personal/darkraise-framework
git add docs/superpowers/registers/2026-10-09-cross-platform.md
git commit -m "docs(register): schedule spec 4c, add rows" -m "Rows 5 and 29 are assigned to the plan 4c; the modder adoption, the first Ubuntu and macOS run and the small cleanups the dry runs found become rows."
git status --short | wc -l
```

Expected: the commit succeeds and `0` is printed (`docs/superpowers/` is git-ignored but this file is tracked, so a plain `git add` works).

---

### Task 12: Acceptance run

**Files:**
- No source file. Writes `L/acceptance.md` (git-ignored).

**Interfaces:**
- Consumes: C5 (`L/baseline.md`, `L/baseline-darkfoto.txt`, `L/app-sequence.sh`); every earlier task's commits.
- Produces: the spec's §10 acceptance evidence; closes row 5 to `verify`.

**Items:** 5

**Depends on:** Task 11

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

Every command runs from `FW` unless it says otherwise. A step whose expectation is not met: stop BLOCKED with the output; this task changes no source.

- [ ] **Step 1: Item 1, core has no native import and builds strict**

`COUNT core` and `COUNT win32ui` — expected `total: 0` twice. `bash tools/test.sh --project core CorePortabilityTests` — expected `core: passed`. `rg -n "DllImport|LibraryImport|ComImport|GeneratedComInterface" src/Darkraise -g '*.cs'` — expected: no output.

- [ ] **Step 2: Item 10, the project, the package and the test project are gone**

```bash
cd C:/Repositories/Personal/darkraise-framework
test ! -e src/Darkraise.Imaging && test ! -e tests/Darkraise.Imaging.Tests && echo folders-gone
rg -n "Darkraise\.Imaging\.csproj|Darkraise\.Imaging\.Tests" -g '*.csproj' -g '*.slnx' -g '*.props' -g '*.yml' -g '*.sh' -g '*.ps1' .
```

Expected: `folders-gone` and no `rg` output.

- [ ] **Step 3: Items 3, 4, 7 and 8, the named tests exist and ran**

`rg -l "PortableEngineRoundTripTests|NoTextBackendTests" tests/Darkraise.Tests/Imaging | wc -l` — expected `2` (the `.dfp` round trip with a PNG preview and the load and save of a text layer without a text backend run in the portable host). `rg -l "SystemCodecOpenTests|DocumentMetadataTests" tests/Darkraise.Win32UI.Tests/Imaging | wc -l` — expected `2` (the oriented JPEG through the backend). `rg -l "PngWicParityTests" tests/Darkraise.Win32UI.Tests/Imaging | wc -l` — expected `1` (item 7, the managed PNG codec against WIC on every PNG fixture, runs in the Windows host). They run in Step 5.

- [ ] **Step 4: Item 5, the benchmark rows**

`bash tools/bench-imaging.sh open.jpeg24 export.estimate` — compare each row's value with `L/baseline.md`'s `## Benchmarks`: within the row's target if the run gated, and within 10 percent of the baseline value otherwise. Note whether the run gated (only on the reference machine).

- [ ] **Step 5: Item 6 and the suites**

Run `bash tools/test.sh --project all` in the background (3600000 ms timeout, Monitor). Expected: `core: passed` (5,390), `win32ui: passed` (12,218), `editor: passed` (2,015). Then, for item 6, from `DF`: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; dotnet build-server shutdown` (expected: prints nothing) and `timeout 7200 bash "$L/app-sequence.sh" net10.0-windows > "$L/acceptance-darkfoto.txt" 2>&1` (with `L` defined) in the background, then `dotnet build-server shutdown` in `DF`. Expected: each namespace's `total:` and `failed:` lines equal `L/baseline-darkfoto.txt`'s; a known flake is rerun alone and the alone-run's lines are compared.

- [ ] **Step 6: Write the evidence**

Write `L/acceptance.md`: one section per item (1, 3, 4, 5, 6, 7, 8, 10) with the command and its result lines, and a closing section listing what the plan cannot show: item 2 (the full suite green on Ubuntu and macOS, corpus shards on Windows) needs the owner's push, and item 9 (the modder builds against the merged framework) is the modder-repo session of register rows 26 and 28: the modder still references the deleted `Darkraise.Imaging` project until that session lands. Then `bash "$PLUGIN/scripts/register" set docs/superpowers/registers/2026-10-09-cross-platform.md 5 verify --note "plan 4c merged locally; items 1, 3 to 8 and 10 pass; item 2 (the Ubuntu and macOS run) needs the owner's push and item 9 (the modder) is rows 26 and 28"` and `bash "$PLUGIN/scripts/register" set docs/superpowers/registers/2026-10-09-cross-platform.md 29 done --note "TestEngines.Use; the fake text backend"`; commit the register: `git add docs/superpowers/registers/2026-10-09-cross-platform.md && git commit -m "docs(register): record the spec 4c acceptance"`. Finally `pwsh -NoProfile -File tools/orphans.ps1` — nothing this task started remains.
