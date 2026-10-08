# Imaging Step 4-3 — The Engine Benchmarks Move Into the Framework Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Plan review:** 2026-10-08 — dr-superpowers:judge-opus — executability 15 / coherence 16 / coverage 14 / assumptions 14 (round 1)

**Goal:** Move the benchmark harness and the nineteen engine-only rows from darkfoto into a framework library with a runner and `tools/bench-imaging.sh`, split the targets between the two repositories, and keep darkfoto's `dfverify bench` measuring the same thirty rows.

**Architecture:** Spec §3.4. Task 1 takes the baseline, including a full `dfverify bench` run. Tasks 2 to 7 build `tests/Darkraise.Imaging.Benchmarks`: the harness core, its tests in the imaging suite, a targets loader that reads several files, the engine rows, the framework's targets file, and the rows' tests. Task 8 adds the runner and the script. Tasks 9 and 10 switch darkfoto to the library and split its targets. Task 11 documents; Task 12 is the checkpoint, comparing `dfverify bench` before and after.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Imaging, Darkraise.Imaging.Testing, System.Text.Json source generation, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT (darkfoto's `dfverify` publishes AOT), csharpier at width 130, Git Bash.

**Spec:** `docs/superpowers/specs/2026-10-08-imaging-step4-design.md` — read §1.4, §2 (D-S4-7, D-S4-8), §3.4, §5 and §9 before any task.

**Execution:** inline — `claude --model sonnet --effort medium` — no task is heavy (the highest total is 4, no risk 3), so every task is self-implemented; the highest self-implemented total is 4.

## Global Constraints

- **Starts after 4-2 is merged.** Cut both branches only once `feat/imaging-4-2-single-instance` is merged to framework `master` and darkfoto `main`. Task 1 checks it.
- **Repositories and branches.** Framework: `C:/Repositories/Personal/darkraise-framework` (`FW`), a new branch `feat/imaging-4-3-benchmarks` from `master`. darkfoto: `C:/Repositories/Personal/darkfoto` (`DF`), a new branch `feat/imaging-4-3-benchmarks` from `main`, in place, never a worktree (darkfoto builds against the framework's working tree through `DarkraisePath`). darkraise-modder: `C:/Repositories/Personal/darkraise-modder` (`MD`), built, never changed, by Tasks 1 and 12. New files under `FW/docs/superpowers/` need `git add -f`.
- **Local commits only; the owner pushes and merges.** One conventional commit per task and repository (subject ≤ 50 characters, imperative, no period).
- **darkfoto commits name their paths:** `git -C "$DF" commit -m "…" -- <paths>`; afterwards `git -C "$DF" show --stat HEAD | grep -c '\.claude/'` prints `0`.
- **Nothing measured changes** (spec §4): moved rows keep their code, ids and targets; no target value changes; `dfverify bench` keeps its thirty rows in its current order.
- **Namespaces after the move:** `Darkfoto.Verification` → `Darkraise.Imaging.Benchmarks`, `Darkfoto.Verification.Rows` → `Darkraise.Imaging.Benchmarks.Rows`, `Darkfoto.Verification.Kernels` → `Darkraise.Imaging.Benchmarks.Kernels`; moved tests: `Darkfoto.Verification.Tests` → `Darkraise.Imaging.Tests.Benchmarks`, `Darkfoto.Verification.Tests.Kernels` → `Darkraise.Imaging.Tests.Benchmarks.Kernels`. Moved files keep their comments; only namespace and `using` lines change unless a step says otherwise.
- **Warnings.** Every touched project sets `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended`: zero warnings. The library keeps `IsAotCompatible` (darkfoto's `dfverify` publishes AOT through it): no reflection-based serialization, source-generated JSON only.
- **Analyzer warnings in moved files.** darkfoto and the framework apply the same `TreatWarningsAsErrors` and `latest-recommended` settings, but the imaging suite's `NoWarn` list may differ from darkfoto's. A warning the build reports in a moved file is fixed in that file the smallest way that keeps the test's meaning (for example an explicit `CultureInfo.InvariantCulture`); never by a project-wide `NoWarn`, and never by changing what a test asserts.
- **Formatting:** `csharpier format <paths>` (the standalone CLI), width 130, on every C# file a task touches before its commit.
- **Commands** (Release; explicit timeouts; never a watch mode; kill only processes you started, with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`):
  - Framework builds: `timeout 1200 dotnet build <project> -c Release -v q -nologo` from `FW`. Imaging tests: build `tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`, run `FW/tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class <Namespace.Class>` or `--filter-namespace <Namespace>` (exact; one kind per call), read `| grep -aE '^\s+(total|failed|skipped):|^failed '`. Whole suite: `timeout 7200 bash tools/test-imaging.sh` as a background task watched with Monitor.
  - darkfoto build: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'` from `DF`: must print nothing. App executable `DF/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe`; Verification `DF/tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe`; App suite `bash T/app-sequence.sh`; GuiVerify `DF/tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe` (timeout 1800 s, desktop free); dfverify `DF/tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe`; gates from `DF`, timeout 1800 s each: `pwsh build/verify-format.ps1`, `verify-register.ps1`, `verify-licenses.ps1`, `verify-startup-path.ps1`, `verify-tolerances.ps1`, `verify-aot.ps1` (with no darkfoto running).
  - **`dfverify bench` runs from `T`** (`cd T && timeout 3600 "$DF/tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe" bench > <file>`), so its `artifacts/bench-report.json` lands in scratch, never in a repository.
  - Modder build (build only): `pwsh -NoProfile -File scripts/build.ps1 -Repo modder` from `MD`, timeout 1500 s.
  - After any build or test run: `dotnet build-server shutdown` in the repository you built; confirm no `testhost`, `Darkraise.*Tests`, `Darkfoto.*`, `dfverify` or `imaging-bench` process you started is running.
- **Scratch files** under `C:/Users/Darkraise/AppData/Local/Temp/imaging-4-3/` (`T`), never committed. **`T/app-sequence.sh`** (saved by Task 1):

  ```bash
  #!/usr/bin/env bash
  # The App suite one namespace per process, free memory checked first.
  cd C:/Repositories/Personal/darkfoto
  EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
  for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
    free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
    if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
    echo "== $ns (free $free GB)"
    timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
  done
  ```

  A green run prints `failed: 0` for every namespace. Two known flakes, neither caused by this plan: `Darkfoto.App.Tests.Desktop` inside the sequence when Windows refuses the foreground, and `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load. Rerun either alone; only a failure that repeats alone is a finding.
- **Comments:** none unless the WHY is non-obvious; never reference a task, a register row or this plan in a comment.
- **Register:** `docs/superpowers/registers/2026-10-08-imaging-step4.md`; this plan discharges row 2. Task 12 sets it with `bash C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register set`.

## Contracts

- **The library** (Task 2): `FW/tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj`, a `net10.0` class library referencing `src/Darkraise.Imaging` and `tests/Darkraise.Imaging.Testing`, in the solution. It holds, public, with darkfoto's members unchanged: `BenchSample`, `BenchRow`, `BenchRowResult`, `HarnessOptions`, `BenchmarkReport`, `BenchmarkHarness` (`BenchmarkHarness.cs`); `BenchTarget`, `ReferenceFingerprint`, `BenchmarkTargets` (`BenchmarkTargets.cs`); `HardwareFingerprint`; `SimdSpike` and `SimdSpikeReport`; `Kernels.TileBlend`; `Rows.EngineBuildGuard`; and `TargetsFile`, `ReferenceDto`, `TargetRow` and `BenchmarkJsonContext` (`BenchmarkJsonContext.cs`, camel case, comments skipped, serializing `TargetsFile`, `BenchmarkReport`, `SimdSpikeReport`).
- **`BenchmarkTargets.Load(params string[] paths)`** (Task 4): rows from every file; every file carries a `reference`. Throws `ArgumentException` for no path, `MissingAssetException` for a missing file or one whose JSON is `null`, `JsonException` for malformed JSON (from the deserializer), and `InvalidDataException` when a row id appears twice or two files name different reference machines.
- **The engine rows** (Task 5): the fourteen row classes in `FW/tests/Darkraise.Imaging.Benchmarks/Rows/`, namespace `Darkraise.Imaging.Benchmarks.Rows`; **`ImagingBenchmarks.Rows()`** (`public static class ImagingBenchmarks` in `ImagingBenchmarks.cs`); `TransformPreviewVariant` moves with `TransformPreviewBenchRow` into `Darkraise.Imaging.Benchmarks.Rows` returns the nineteen rows in this order: TileBlend, OpenJpeg24, HistoryJump50, ExportEstimate, PanZoomFrame, TransformPreview, TransformPreview(ActualAffine), TransformPreview(FitPerspective), InpaintFill, InpaintSpotHeal, MoveDrag, RecompositeFull, ThumbnailStorm, StrokePreview, StrokePreview(CloneStamp), HealCommit, HealCommit(worstCase), PanZoomFrame(quickMask), QuickMaskStroke.
- **The framework targets** (Task 6): `FW/tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json`, copied to the output of the library and every project referencing it; `ImagingBenchmarks.TargetsPath` = `Path.Combine(AppContext.BaseDirectory, "targets", "imaging-benchmarks.json")`.
- **The runner** (Task 8): `FW/tests/Darkraise.Imaging.Benchmarks.Runner/`, `AssemblyName` `imaging-bench`, `imaging-bench bench [row ids...] [--force-gate]`, exit 2 for any other command line, otherwise the report's exit code; it writes `artifacts/imaging-bench-report.json` under the current directory. **`tools/bench-imaging.sh [row ids...] [--force-gate]`** builds it in Release and runs `bench`.
- **The rows-test collection** (Task 3): `BenchmarkRowsCollection.Name` = `"Benchmark rows"`, `[CollectionDefinition(..., DisableParallelization = true)]`, in `FW/tests/Darkraise.Imaging.Tests/Benchmarks/BenchmarkRowsCollection.cs`.
- **darkfoto after Task 9:** `Darkfoto.Verification.Core` references the library and keeps `DarkfotoProcess`, `CrashInjectionRunner`, `SessionPlayer`, `JobObject`, `AssemblyRefInspector`, `Rows/TabSwitchBenchRow` and a `VerificationJsonContext` serializing only the session types.
- **darkfoto after Task 10:** `assets/verification/targets/benchmarks.json` holds thirteen rows (`tab.switch`, ten `develop.*`, two `spike.*`); `dfverify bench` loads `ImagingBenchmarks.TargetsPath` and that file.
- **The checkpoint note** (Task 12): `FW/docs/superpowers/notes/2026-10-08-imaging-4-3-checkpoint.md`; baseline `T/baseline.md`, `T/bench-before.txt`, `T/bench-before.json`.

## Assumptions (evidence)

- **The benchmark set depends only on the engine and its testing library** (`DF/tests/Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj`, read 2026-10-08), and on no internal member of either (`Darkraise.Imaging.csproj:17-18` grants internals only to `Darkraise.Imaging.Tests` and `Darkraise.Imaging.Testing`).
- **Nineteen ids from fourteen classes are engine-only; `TabSwitchBenchRow` launches `Darkfoto.App.exe`** (spec §1.4; `benchmarks.json` read 2026-10-08 holds 32 rows).
- **`DfverifyCommandTests.BenchRows_IncludeEveryShippedRowId` asserts the exact order of `DfverifyProgram.BenchRows()`** (`DF/tests/Darkfoto.App.Tests/DfverifyCommandTests.cs:31-70`), so Task 10 keeps that list and constructs the framework's row types in place rather than splicing `ImagingBenchmarks.Rows()`.
- **The moved tests read the targets through `VerificationAssets.Locate()`** (`BenchmarkHarnessRowsTests.cs:94,193,264,333,398,450`), which in the framework would find the imaging suite's own assets folder; Task 7 points them at `ImagingBenchmarks.TargetsPath` instead (spec §9, D-S4-8).
- **A `None` item with `CopyToOutputDirectory` reaches the output of projects that reference its project, transitively** (MSBuild's `GetCopyToOutputDirectoryItems` over project references). unverified for the darkfoto chain `Darkfoto.App.Tests` → `Darkfoto.Benchmarks` → `Darkfoto.Verification.Core` → library — Task 9 Step 4 verifies it by listing the file in both outputs, with a linked fallback.
- **The imaging suite runs collections sixteen at a time** (`FW/tests/Darkraise.Imaging.Tests/ParallelismCap.cs:41`); darkfoto's Verification suite sets no cap. The moved row tests drive real gestures and time them, so Task 3 puts them in a collection with parallelization disabled.
- **darkfoto's `benchmarks.json` has a UTF-8 BOM** and is listed in its asset register without a hash (`DF/assets/verification/register.json:23`), so trimming it with `sed` keeps the BOM and needs no register change.
- **Packing is opt-in** (`FW/Directory.Build.props:15` sets `IsPackable` false; `publish.yml` packs a named list), so the new projects are not packed.
- **The computed Execution line is inline:** no task is heavy, so every task is self-implemented and the `Implementer` lines are the skill's required assignment, read only for delegated tasks. CLAUDE.md says plans run subagent-driven through `/next-phase`; the owner may override the line.
- **Plan review round 1 passed every criterion (14 or above):** all five Important findings (the merge check, the inlined App sequence, the RecompositeFull comment, the targets-copy check moved before its first use, the two missing suites) and the Minor ones were applied; no finding was Critical, so no second round ran.
- **No external executor is offered:** `scripts/executors list` names only `codex`, whose gate printed `usable=false reason=plugin-not-enabled review=false lane=false` (2026-10-08).

## Task index

1. Branch and baseline
2. The benchmark library and its harness core
3. The harness core's tests in the imaging suite
4. Targets from several files
5. The engine rows
6. The framework's targets file
7. The engine rows' tests
8. The runner and tools/bench-imaging.sh
9. darkfoto uses the framework's library
10. darkfoto's targets split
11. Documentation
12. Checkpoint

---

### Task 1: Branch and baseline

**Files:**
- Create: `T/app-sequence.sh`, `T/baseline.md`, `T/bench-before.txt`, `T/bench-before.json` (scratch)

**Interfaces:**
- Consumes: nothing
- Produces: the baseline files (Contracts)

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Check 4-2 is merged and cut the branches**

```bash
FW=C:/Repositories/Personal/darkraise-framework; DF=C:/Repositories/Personal/darkfoto
git -C "$FW" merge-base --is-ancestor feat/imaging-4-2-single-instance master && echo "framework: 4-2 merged"
git -C "$DF" merge-base --is-ancestor feat/imaging-4-2-single-instance main && echo "darkfoto: 4-2 merged"
test -f "$FW/src/Darkraise.Win32UI/Application/ArgumentChannel.cs" && echo "4-2 on framework master"
git -C "$FW" status --short; git -C "$DF" status --short -- src tests docs assets
git -C "$FW" switch -c feat/imaging-4-3-benchmarks master
git -C "$DF" switch -c feat/imaging-4-3-benchmarks main
```

Expected: both `merged` lines (if the owner deleted a merged branch, its `merge-base` line errors instead; then `git -C <repo> log --oneline -30` must show the 4-2 commits), the `test` prints its line, both status commands print nothing. If 4-2 is not merged, or a status prints anything, stop and ask the owner.

- [ ] **Step 2: Scratch and App sequence**

`mkdir -p C:/Users/Darkraise/AppData/Local/Temp/imaging-4-3`, write `T/app-sequence.sh` with the exact content in Global Constraints, and `chmod +x` it.

- [ ] **Step 3: Run the baseline**

One at a time, each as a background task watched with Monitor, recording every summary and the name of every failing test in `T/baseline.md`: `Darkraise.Tests` (`timeout 3900 bash tools/test.sh --timeout 3600` from `FW`), the editor suite (`timeout 1800 bash tools/test-imaging.sh --project editor`), the imaging suite (`timeout 7200 bash tools/test-imaging.sh`), the darkfoto build then `bash T/app-sequence.sh`, the Verification suite, GuiVerify, the six gates (`verify-aot.ps1` with no darkfoto running), the modder build. Then the bench:

```bash
cd C:/Users/Darkraise/AppData/Local/Temp/imaging-4-3
timeout 3600 C:/Repositories/Personal/darkfoto/tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench > bench-before.txt 2>&1; echo "exit $?"
cp artifacts/bench-report.json bench-before.json
grep -cE '^\s+\S+\s+[0-9.]+ \(target' bench-before.txt
```

Expected: the last command prints `30`. Record the exit code.

- [ ] **Step 4: Count the tests that will move**

```bash
cd C:/Repositories/Personal/darkfoto/tests/Darkfoto.Verification.Tests
for f in BenchmarkHarnessTests BenchmarkHarnessRowsTests BenchmarkTargetsTests TileBlendBenchRowTests SimdSpikeTests Kernels/TileBlendTests; do printf '%s facts=%s theories=%s\n' $f "$(rg -c '\[Fact' $f.cs)" "$(rg -c '\[Theory' $f.cs || echo 0)"; done
```

Expected (2026-10-08): 2/0, 23/2, 3/0, 1/0, 1/0, 4/0. Record the output in `T/baseline.md`. `dotnet build-server shutdown` in both repositories.

---

### Task 2: The benchmark library and its harness core

**Files:**
- Create: `FW/tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj`, `FW/tests/Darkraise.Imaging.Benchmarks/BenchmarkJsonContext.cs`
- Create (moved copies from `DF/tests/Darkfoto.Verification.Core/`): `BenchmarkHarness.cs`, `BenchmarkTargets.cs`, `HardwareFingerprint.cs`, `SimdSpike.cs`, `Kernels/TileBlend.cs`, `Rows/EngineBuildGuard.cs`
- Modify: `FW/Darkraise Framework.slnx`

**Interfaces:**
- Consumes: nothing
- Produces: the library (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: The project**

Create `FW/tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <RootNamespace>Darkraise.Imaging.Benchmarks</RootNamespace>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <!-- darkfoto's dfverify publishes AOT and references this through Darkfoto.Verification.Core. -->
    <IsAotCompatible>true</IsAotCompatible>
  </PropertyGroup>
  <ItemGroup>
    <AssemblyAttribute Include="System.Runtime.Versioning.SupportedOSPlatform">
      <_Parameter1>windows</_Parameter1>
    </AssemblyAttribute>
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkraise.Imaging/Darkraise.Imaging.csproj" />
    <ProjectReference Include="../Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj" />
  </ItemGroup>
</Project>
```

In `FW/Darkraise Framework.slnx`, add `    <Project Path="tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj" />` on the line before `    <Project Path="tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj" />`.

- [ ] **Step 2: Copy the harness core and rename its namespaces**

```bash
FW=C:/Repositories/Personal/darkraise-framework; DF=C:/Repositories/Personal/darkfoto
SRC="$DF/tests/Darkfoto.Verification.Core"; DST="$FW/tests/Darkraise.Imaging.Benchmarks"
mkdir -p "$DST/Kernels" "$DST/Rows"
for f in BenchmarkHarness.cs BenchmarkTargets.cs HardwareFingerprint.cs SimdSpike.cs Kernels/TileBlend.cs Rows/EngineBuildGuard.cs; do cp "$SRC/$f" "$DST/$f"; done
cd "$DST"
sed -i 's/Darkfoto\.Verification/Darkraise.Imaging.Benchmarks/g; s/VerificationJsonContext/BenchmarkJsonContext/g' BenchmarkHarness.cs BenchmarkTargets.cs HardwareFingerprint.cs SimdSpike.cs Kernels/TileBlend.cs Rows/EngineBuildGuard.cs
sed -i 's/Build dfverify with -c Release\./Build in Release (tools\/bench-imaging.sh does)./' Rows/EngineBuildGuard.cs
rg -n 'Darkfoto|dfverify' .
```

Expected: the final `rg` prints only comment lines (provenance), no `namespace` or `using` line.

- [ ] **Step 3: The JSON context**

Create `FW/tests/Darkraise.Imaging.Benchmarks/BenchmarkJsonContext.cs`:

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Benchmarks;

public sealed record TargetsFile(int SchemaVersion, ReferenceDto Reference, TargetRow[] Rows);

public sealed record ReferenceDto(string CpuBrandRegex, long MinRamBytes, int MinOsBuild);

public sealed record TargetRow(string Id, double Target, string Unit, bool Gated);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip
)]
[JsonSerializable(typeof(TargetsFile))]
[JsonSerializable(typeof(BenchmarkReport))]
[JsonSerializable(typeof(SimdSpikeReport))]
public sealed partial class BenchmarkJsonContext : JsonSerializerContext;
```

- [ ] **Step 4: Build clean**

`timeout 1200 dotnet build tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | awk '!s[$0]++'` from `FW`: no output.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Benchmarks
git add "Darkraise Framework.slnx" tests/Darkraise.Imaging.Benchmarks
git commit -m "feat(imaging): add the benchmark harness library"
dotnet build-server shutdown
```

---

### Task 3: The harness core's tests in the imaging suite

**Files:**
- Modify: `FW/tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
- Create: `FW/tests/Darkraise.Imaging.Tests/Benchmarks/BenchmarkRowsCollection.cs`
- Create (moved copies from `DF/tests/Darkfoto.Verification.Tests/`): `Benchmarks/BenchmarkHarnessTests.cs`, `Benchmarks/BenchmarkTargetsTests.cs`, `Benchmarks/SimdSpikeTests.cs`, `Benchmarks/Kernels/TileBlendTests.cs`

**Interfaces:**
- Consumes: the library (Task 2)
- Produces: the rows-test collection (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Reference the library and copy the tests**

In `FW/tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`, add `    <ProjectReference Include="../Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj" />` inside the `ItemGroup` that holds the two existing `ProjectReference` lines. Then:

```bash
FW=C:/Repositories/Personal/darkraise-framework; DF=C:/Repositories/Personal/darkfoto
SRC="$DF/tests/Darkfoto.Verification.Tests"; DST="$FW/tests/Darkraise.Imaging.Tests/Benchmarks"
mkdir -p "$DST/Kernels"
for f in BenchmarkHarnessTests.cs BenchmarkTargetsTests.cs SimdSpikeTests.cs Kernels/TileBlendTests.cs; do cp "$SRC/$f" "$DST/$f"; done
cd "$DST"
sed -i 's/Darkfoto\.Verification\.Tests/Darkraise.Imaging.Tests.Benchmarks/g; s/Darkfoto\.Verification/Darkraise.Imaging.Benchmarks/g' BenchmarkHarnessTests.cs BenchmarkTargetsTests.cs SimdSpikeTests.cs Kernels/TileBlendTests.cs
```

- [ ] **Step 2: The collection the row tests will join**

Create `FW/tests/Darkraise.Imaging.Tests/Benchmarks/BenchmarkRowsCollection.cs`:

```csharp
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

// The row tests drive real gestures and time every frame; the suite runs sixteen collections at once,
// which would put their frames in competition with everything else.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BenchmarkRowsCollection
{
    public const string Name = "Benchmark rows";
}
```

- [ ] **Step 3: Build and run**

Build the imaging tests (Commands): no error or warning. Then `--filter-namespace Darkraise.Imaging.Tests.Benchmarks` (expected `total: 6`: 2 harness, 3 targets, 1 SIMD) and `--filter-namespace Darkraise.Imaging.Tests.Benchmarks.Kernels` (expected `total: 4`), `failed: 0` each.

- [ ] **Step 4: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Tests/Benchmarks
git add tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj tests/Darkraise.Imaging.Tests/Benchmarks
git commit -m "test(imaging): move the benchmark harness tests"
dotnet build-server shutdown
```

---

### Task 4: Targets from several files

**Files:**
- Modify: `FW/tests/Darkraise.Imaging.Benchmarks/BenchmarkTargets.cs` (`Load`)
- Test: `FW/tests/Darkraise.Imaging.Tests/Benchmarks/BenchmarkTargetsTests.cs`

**Interfaces:**
- Consumes: the library (Task 2)
- Produces: `BenchmarkTargets.Load(params string[] paths)` (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

In `FW/tests/Darkraise.Imaging.Tests/Benchmarks/BenchmarkTargetsTests.cs`, add these members to the class, after the existing `Load()` helper:

```csharp
    private static string WriteTargets(string cpuBrandRegex, params string[] rowIds)
    {
        var path = Path.Combine(Path.GetTempPath(), $"bt_{Guid.NewGuid():N}.json");
        var rows = string.Join(",", rowIds.Select(id => $$"""{ "id": "{{id}}", "target": 1.0, "unit": "ms", "gated": false }"""));
        File.WriteAllText(
            path,
            $$"""
            { "schemaVersion": 1,
              "reference": { "cpuBrandRegex": "{{cpuBrandRegex}}", "minRamBytes": 0, "minOsBuild": 0 },
              "rows": [ {{rows}} ] }
            """
        );
        return path;
    }

    [Fact]
    public void Load_SeveralFiles_ServesRowsFromEvery()
    {
        var a = WriteTargets(".*", "blend.tile");
        var b = WriteTargets(".*", "tab.switch", "develop.scrub");
        try
        {
            var targets = BenchmarkTargets.Load(a, b);

            Assert.Equal(new[] { "blend.tile", "develop.scrub", "tab.switch" }, targets.RowIds.Order(StringComparer.Ordinal));
            Assert.Equal(1.0, targets.For("develop.scrub").Target);
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Fact]
    public void Load_ARowInTwoFiles_Throws()
    {
        var a = WriteTargets(".*", "blend.tile");
        var b = WriteTargets(".*", "blend.tile");
        try
        {
            var ex = Assert.Throws<InvalidDataException>(() => BenchmarkTargets.Load(a, b));
            Assert.Contains("blend.tile", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Fact]
    public void Load_FilesNamingDifferentReferenceMachines_Throws()
    {
        var a = WriteTargets("Ryzen", "blend.tile");
        var b = WriteTargets("Core", "tab.switch");
        try
        {
            Assert.Throws<InvalidDataException>(() => BenchmarkTargets.Load(a, b));
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Fact]
    public void Load_NoPath_Throws()
    {
        Assert.Throws<ArgumentException>(() => BenchmarkTargets.Load());
    }
```

- [ ] **Step 2: Build and see it fail**

Build the imaging tests: expected `CS1501` (no overload of `Load` takes 2 arguments).

- [ ] **Step 3: Load several files**

In `FW/tests/Darkraise.Imaging.Benchmarks/BenchmarkTargets.cs`, replace the whole `public static BenchmarkTargets Load(string path)` method with:

```csharp
    /// <summary>
    /// Reads every targets file: the framework's engine rows and a host's own rows load together. A row id may
    /// appear in one file only, and every file must name the same reference machine.
    /// </summary>
    public static BenchmarkTargets Load(params string[] paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Length == 0)
            throw new ArgumentException("At least one targets file is required.", nameof(paths));

        ReferenceFingerprint? reference = null;
        var rows = new Dictionary<string, BenchTarget>(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            if (!File.Exists(path))
                throw new MissingAssetException($"Benchmark targets not found: {path}");
            var file =
                JsonSerializer.Deserialize(File.ReadAllText(path), BenchmarkJsonContext.Default.TargetsFile)
                ?? throw new MissingAssetException($"Benchmark targets empty: {path}");

            var fileReference = new ReferenceFingerprint(
                file.Reference.CpuBrandRegex,
                file.Reference.MinRamBytes,
                file.Reference.MinOsBuild
            );
            if (reference is { } first && first != fileReference)
                throw new InvalidDataException($"{path} names a different reference machine than {paths[0]}.");
            reference = fileReference;

            foreach (var row in file.Rows)
            {
                if (!rows.TryAdd(row.Id, new BenchTarget(row.Id, row.Target, row.Unit, row.Gated)))
                    throw new InvalidDataException($"Benchmark row '{row.Id}' is defined twice (again in {path}).");
            }
        }

        return new BenchmarkTargets(reference!.Value, rows);
    }
```

- [ ] **Step 4: Build and run**

Build the imaging tests: no error or warning. `--filter-class Darkraise.Imaging.Tests.Benchmarks.BenchmarkTargetsTests`: `total: 7`, `failed: 0`. `--filter-class Darkraise.Imaging.Tests.Benchmarks.BenchmarkHarnessTests`: `failed: 0`.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Benchmarks/BenchmarkTargets.cs tests/Darkraise.Imaging.Tests/Benchmarks/BenchmarkTargetsTests.cs
git add tests/Darkraise.Imaging.Benchmarks/BenchmarkTargets.cs tests/Darkraise.Imaging.Tests/Benchmarks/BenchmarkTargetsTests.cs
git commit -m "feat(imaging): load benchmark targets from many files"
dotnet build-server shutdown
```

---

### Task 5: The engine rows

**Files:**
- Create (moved copies from `DF/tests/Darkfoto.Verification.Core/Rows/`): the fourteen engine row classes in `FW/tests/Darkraise.Imaging.Benchmarks/Rows/`
- Create: `FW/tests/Darkraise.Imaging.Benchmarks/ImagingBenchmarks.cs`

**Interfaces:**
- Consumes: the library (Task 2)
- Produces: the engine rows and `ImagingBenchmarks.Rows()` (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Copy the rows and rename their namespaces**

```bash
FW=C:/Repositories/Personal/darkraise-framework; DF=C:/Repositories/Personal/darkfoto
SRC="$DF/tests/Darkfoto.Verification.Core/Rows"; DST="$FW/tests/Darkraise.Imaging.Benchmarks/Rows"
ROWS="ExportEstimateBenchRow HealCommitBenchRow HistoryJump50BenchRow InpaintFillBenchRow InpaintSpotHealBenchRow MoveDragBenchRow OpenJpeg24BenchRow PanZoomFrameBenchRow QuickMaskStrokeBenchRow RecompositeFullBenchRow StrokePreviewBenchRow ThumbnailStormBenchRow TileBlendBenchRow TransformPreviewBenchRow"
for r in $ROWS; do cp "$SRC/$r.cs" "$DST/$r.cs"; sed -i 's/Darkfoto\.Verification/Darkraise.Imaging.Benchmarks/g' "$DST/$r.cs"; done
ls "$DST" | wc -l
rg -n '^(namespace|using) .*Darkfoto' "$DST"
```

Expected: `15` files (the fourteen rows and `EngineBuildGuard.cs`), and the `rg` prints nothing. In `RecompositeFullBenchRow.cs`, replace the two comment lines that begin `// Darkraise.Imaging.Benchmarks (the enclosing namespace) declares its own RectI` and `// (ImageCompare.cs), which the unqualified name` (spec §9: the namespace declares no `RectI` and that file no longer exists) with the single line `// Fully qualified so a host namespace that declares its own RectI cannot capture the name.`.

- [ ] **Step 2: The row list**

Create `FW/tests/Darkraise.Imaging.Benchmarks/ImagingBenchmarks.cs`:

```csharp
using Darkraise.Imaging.Benchmarks.Rows;
using Darkraise.Imaging.Ops.Paint;

namespace Darkraise.Imaging.Benchmarks;

/// <summary>The engine's own benchmark rows and their targets, for the framework's runner and a host's.</summary>
public static class ImagingBenchmarks
{
    /// <summary>The engine rows, one per target in <see cref="TargetsPath"/>.</summary>
    public static IReadOnlyList<BenchRow> Rows() =>
        [
            new TileBlendBenchRow(),
            new OpenJpeg24BenchRow(),
            new HistoryJump50BenchRow(),
            new ExportEstimateBenchRow(),
            new PanZoomFrameBenchRow(),
            new TransformPreviewBenchRow(),
            new TransformPreviewBenchRow(TransformPreviewVariant.ActualAffine),
            new TransformPreviewBenchRow(TransformPreviewVariant.FitPerspective),
            new InpaintFillBenchRow(),
            new InpaintSpotHealBenchRow(),
            new MoveDragBenchRow(),
            new RecompositeFullBenchRow(),
            new ThumbnailStormBenchRow(),
            new StrokePreviewBenchRow(),
            new StrokePreviewBenchRow(BrushToolKind.CloneStamp),
            new HealCommitBenchRow(),
            new HealCommitBenchRow(worstCase: true),
            new PanZoomFrameBenchRow(quickMask: true),
            new QuickMaskStrokeBenchRow(),
        ];
}
```

If the build reports `TransformPreviewVariant` or `BrushToolKind` in another namespace, add the `using` it names; change nothing else.

- [ ] **Step 3: Build clean**

Build the library (Task 2 Step 4's command): no output.

- [ ] **Step 4: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Benchmarks
git add tests/Darkraise.Imaging.Benchmarks
git commit -m "feat(imaging): move the engine benchmark rows"
dotnet build-server shutdown
```

---

### Task 6: The framework's targets file

**Files:**
- Create: `FW/tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json`
- Modify: `FW/tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj`, `FW/tests/Darkraise.Imaging.Benchmarks/ImagingBenchmarks.cs`
- Test: `FW/tests/Darkraise.Imaging.Tests/Benchmarks/ImagingBenchmarksTests.cs`

**Interfaces:**
- Consumes: `ImagingBenchmarks.Rows()` (Task 5), `BenchmarkTargets.Load` (Task 4)
- Produces: the framework targets and `ImagingBenchmarks.TargetsPath` (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `FW/tests/Darkraise.Imaging.Tests/Benchmarks/ImagingBenchmarksTests.cs`:

```csharp
using Darkraise.Imaging.Benchmarks;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

public sealed class ImagingBenchmarksTests
{
    // A row without a target cannot be judged, and a target without a row is an NFR nobody measures.
    [Fact]
    public void EveryRowHasATarget_AndEveryTargetHasARow()
    {
        var targets = BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath);

        Assert.Equal(
            targets.RowIds.Order(StringComparer.Ordinal),
            ImagingBenchmarks.Rows().Select(r => r.Id).Order(StringComparer.Ordinal)
        );
        Assert.Equal(19, ImagingBenchmarks.Rows().Count);
    }
}
```

- [ ] **Step 2: Build and see it fail**

Build the imaging tests: expected `CS0117` (`ImagingBenchmarks` has no `TargetsPath`).

- [ ] **Step 3: The file, its copy, its path**

Create `FW/tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json`:

```json
{
  "schemaVersion": 1,
  "reference": { "cpuBrandRegex": "Ryzen 7 5800X|Core.* i7-12700", "minRamBytes": 34359738368, "minOsBuild": 22631 },
  "rows": [
    { "id": "blend.tile", "target": 3.0, "unit": "ms-per-megapixel", "gated": true },
    { "id": "open.jpeg24", "target": 1000, "unit": "ms", "gated": true },
    { "id": "history.jump50", "target": 500, "unit": "ms", "gated": true },
    { "id": "export.estimate", "target": 0.10, "unit": "fraction", "gated": true },
    { "id": "panzoom.frame", "target": 16.67, "unit": "ms", "gated": true },
    { "id": "transform.preview", "target": 16.67, "unit": "ms", "gated": false },
    { "id": "transform.preview.actual", "target": 16.67, "unit": "ms", "gated": false },
    { "id": "transform.preview.perspective", "target": 16.67, "unit": "ms", "gated": false },
    { "id": "inpaint.fill", "target": 5000, "unit": "ms", "gated": false },
    { "id": "inpaint.spotheal", "target": 500, "unit": "ms", "gated": false },
    { "id": "move.drag", "target": 16.67, "unit": "ms", "gated": false },
    { "id": "recomposite.full", "target": 250, "unit": "ms", "gated": true },
    { "id": "thumbnail.storm", "target": 500, "unit": "ms", "gated": false },
    { "id": "stroke.preview", "target": 16.67, "unit": "ms", "gated": false },
    { "id": "clone.preview", "target": 16.67, "unit": "ms", "gated": false },
    { "id": "heal.commit", "target": 100, "unit": "ms", "gated": false },
    { "id": "heal.commit.worst", "target": 1000, "unit": "ms", "gated": false },
    { "id": "panzoom.frame.quickmask", "target": 16.67, "unit": "ms", "gated": false },
    { "id": "quickmask.stroke", "target": 100, "unit": "ms", "gated": false }
  ]
}
```

In `FW/tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj`, add before `</Project>`:

```xml
  <ItemGroup>
    <!-- Copied to every referencing project's output too, where ImagingBenchmarks.TargetsPath looks. -->
    <None Include="targets/imaging-benchmarks.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
```

In `FW/tests/Darkraise.Imaging.Benchmarks/ImagingBenchmarks.cs`, add inside the class, before `Rows()`:

```csharp
    /// <summary>The engine rows' targets, shipped beside this assembly in every output that references it.</summary>
    public static string TargetsPath => Path.Combine(AppContext.BaseDirectory, "targets", "imaging-benchmarks.json");

```

- [ ] **Step 4: Compare the values with darkfoto's file**

```bash
cd C:/Repositories/Personal
for id in $(rg -o '"id": "[^"]+"' darkraise-framework/tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json | sed 's/"id": //; s/"//g'); do
  a=$(rg -F "\"id\": \"$id\"" darkraise-framework/tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json)
  b=$(rg -F "\"id\": \"$id\"" darkfoto/assets/verification/targets/benchmarks.json)
  [ "$(echo $a | tr -d ' ,')" = "$(echo $b | tr -d ' ,')" ] || echo "DIFF $id"
done; echo compared
```

Expected: only `compared` (every row line is identical to darkfoto's).

- [ ] **Step 5: Build and run**

Build the imaging tests: no error or warning; `ls tests/Darkraise.Imaging.Tests/bin/Release/net10.0/targets/` lists `imaging-benchmarks.json`. `--filter-class Darkraise.Imaging.Tests.Benchmarks.ImagingBenchmarksTests`: `total: 1`, `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Benchmarks/ImagingBenchmarks.cs tests/Darkraise.Imaging.Tests/Benchmarks/ImagingBenchmarksTests.cs
git add tests/Darkraise.Imaging.Benchmarks tests/Darkraise.Imaging.Tests/Benchmarks/ImagingBenchmarksTests.cs
git commit -m "feat(imaging): ship the engine benchmark targets"
dotnet build-server shutdown
```

---

### Task 7: The engine rows' tests

**Files:**
- Create (moved copies from `DF/tests/Darkfoto.Verification.Tests/`): `FW/tests/Darkraise.Imaging.Tests/Benchmarks/BenchmarkHarnessRowsTests.cs`, `FW/tests/Darkraise.Imaging.Tests/Benchmarks/TileBlendBenchRowTests.cs`

**Interfaces:**
- Consumes: the engine rows, `ImagingBenchmarks.TargetsPath`, the rows-test collection (Tasks 3, 5, 6)
- Produces: nothing

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Copy and point at the framework**

```bash
FW=C:/Repositories/Personal/darkraise-framework; DF=C:/Repositories/Personal/darkfoto
SRC="$DF/tests/Darkfoto.Verification.Tests"; DST="$FW/tests/Darkraise.Imaging.Tests/Benchmarks"
cp "$SRC/BenchmarkHarnessRowsTests.cs" "$SRC/TileBlendBenchRowTests.cs" "$DST/"
cd "$DST"
sed -i 's/Darkfoto\.Verification\.Tests/Darkraise.Imaging.Tests.Benchmarks/g; s/Darkfoto\.Verification/Darkraise.Imaging.Benchmarks/g' BenchmarkHarnessRowsTests.cs TileBlendBenchRowTests.cs
sed -i 's#Path\.Combine(VerificationAssets\.Locate()\.Root, "targets", "benchmarks\.json")#ImagingBenchmarks.TargetsPath#g' BenchmarkHarnessRowsTests.cs
sed -i 's/\bbenchmarks\.json/imaging-benchmarks.json/g' BenchmarkHarnessRowsTests.cs
rg -n 'VerificationAssets|benchmarks\.json' BenchmarkHarnessRowsTests.cs
```

Expected: the `rg` prints only comment lines naming `imaging-benchmarks.json`.

- [ ] **Step 2: Keep the engine's rows only**

In `FW/tests/Darkraise.Imaging.Tests/Benchmarks/BenchmarkHarnessRowsTests.cs`:
- add `[Collection(BenchmarkRowsCollection.Name)]` on the line above `public sealed class BenchmarkHarnessRowsTests`; do the same above the class in `TileBlendBenchRowTests.cs`;
- in `PinnedGating`, delete the entry `["tab.switch"] = false,`; delete the contiguous block from the comment line beginning `// GATED from v0.19 (spec §11, R2's over-33ms branch)` through the entry `["develop.crop.angle"] = false,` inclusive; delete the entries `["spike.tree-redraw"] = true,` and `["spike.canvas-only"] = true,`. Nineteen entries remain;
- delete the `TabSwitch_SpawnsTheApp_AndPairsRealSwitchMarks` fact with the comment block above it (from `// The app row, which spawns the real Darkfoto.App` to the fact's closing brace).

Then build the imaging tests. If the build reports `using Darkraise.Imaging.Testing;` as unnecessary, delete that line.

- [ ] **Step 3: Count and run**

```bash
cd C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/Benchmarks
rg -c '\[Fact' BenchmarkHarnessRowsTests.cs; rg -c '\[Theory' BenchmarkHarnessRowsTests.cs; rg -c '^\s+\["' BenchmarkHarnessRowsTests.cs
```

Expected: `22`, `2`, `19`. Then run `--filter-class Darkraise.Imaging.Tests.Benchmarks.BenchmarkHarnessRowsTests` and `--filter-class Darkraise.Imaging.Tests.Benchmarks.TileBlendBenchRowTests`: `failed: 0` each.

- [ ] **Step 4: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Tests/Benchmarks
git add tests/Darkraise.Imaging.Tests/Benchmarks
git commit -m "test(imaging): move the engine benchmark row tests"
dotnet build-server shutdown
```

---

### Task 8: The runner and tools/bench-imaging.sh

**Files:**
- Create: `FW/tests/Darkraise.Imaging.Benchmarks.Runner/Darkraise.Imaging.Benchmarks.Runner.csproj`, `FW/tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs`, `FW/tools/bench-imaging.sh`
- Modify: `FW/Darkraise Framework.slnx`

**Interfaces:**
- Consumes: the library, `ImagingBenchmarks` (Tasks 2, 5, 6)
- Produces: the runner and the script (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: The runner**

Create `FW/tests/Darkraise.Imaging.Benchmarks.Runner/Darkraise.Imaging.Benchmarks.Runner.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <AssemblyName>imaging-bench</AssemblyName>
    <RootNamespace>Darkraise.Imaging.Benchmarks.Runner</RootNamespace>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
  </PropertyGroup>
  <ItemGroup>
    <AssemblyAttribute Include="System.Runtime.Versioning.SupportedOSPlatform">
      <_Parameter1>windows</_Parameter1>
    </AssemblyAttribute>
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj" />
  </ItemGroup>
</Project>
```

Create `FW/tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs`:

```csharp
using System.Text.Json;
using Darkraise.Imaging.Benchmarks;

namespace Darkraise.Imaging.Benchmarks.Runner;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] != "bench")
        {
            Console.WriteLine("Usage: imaging-bench bench [row id...] [--force-gate]");
            return 2;
        }

        string[] rest = args[1..];
        var harness = new BenchmarkHarness(
            BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath),
            ImagingBenchmarks.Rows(),
            HardwareFingerprint.Current()
        );
        var report = harness.Run(
            new HarnessOptions(
                [.. rest.Where(a => !a.StartsWith("--", StringComparison.Ordinal))],
                Array.IndexOf(rest, "--force-gate") >= 0
            )
        );

        Console.WriteLine(
            report.OnReferenceHardware ? "[reference hardware — gating]" : "[non-reference hardware — informational]"
        );
        foreach (var r in report.Results)
        {
            string spread = r.Worst is { } w ? $" [worst {w:F3}]" : "";
            string fps = r.SustainedFps is { } f ? $" [{f:F1} fps]" : "";
            Console.WriteLine(
                $"  {r.Id, -16} {r.Value, 8:F3} (target {r.Target:F3}) {(r.Pass ? "PASS" : "FAIL")}{spread}{fps}"
            );
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(
            Path.Combine("artifacts", "imaging-bench-report.json"),
            JsonSerializer.Serialize(report, BenchmarkJsonContext.Default.BenchmarkReport)
        );
        return report.ExitCode;
    }
}
```

In `FW/Darkraise Framework.slnx`, add `    <Project Path="tests/Darkraise.Imaging.Benchmarks.Runner/Darkraise.Imaging.Benchmarks.Runner.csproj" />` on the line after the `tests/Darkraise.Imaging.Benchmarks/...` line Task 2 added.

- [ ] **Step 2: The script**

Create `FW/tools/bench-imaging.sh`:

```bash
#!/usr/bin/env bash
# The engine's benchmark rows (tests/Darkraise.Imaging.Benchmarks), in Release: rows measured against an
# unoptimised engine are refused. Gating applies only on the reference machine named in
# targets/imaging-benchmarks.json; elsewhere the run is informational.
#   tools/bench-imaging.sh                    every row
#   tools/bench-imaging.sh blend.tile ...     the named rows
#   tools/bench-imaging.sh --force-gate       gate even off the reference machine
# The JSON report goes to artifacts/imaging-bench-report.json under the repository.
set -uo pipefail
cd "$(dirname "$0")/.."
PROJECT=tests/Darkraise.Imaging.Benchmarks.Runner/Darkraise.Imaging.Benchmarks.Runner.csproj
EXE=tests/Darkraise.Imaging.Benchmarks.Runner/bin/Release/net10.0/imaging-bench.exe

if ! timeout 1200 dotnet build "$PROJECT" -c Release -v q -nologo; then
  dotnet build-server shutdown >/dev/null 2>&1
  exit 1
fi
dotnet build-server shutdown >/dev/null 2>&1

timeout 3600 "$EXE" bench "$@"
```

`chmod +x tools/bench-imaging.sh`.

- [ ] **Step 3: Run it**

From `FW`: `git check-ignore -q artifacts/x && echo ignored` (expected `ignored`; if not, stop and ask the owner where the report should go). Then `timeout 4000 bash tools/bench-imaging.sh blend.tile history.jump50` as a background task watched with Monitor. Expected: a header line, two row lines with `PASS` or `FAIL` and a target, exit 0 off reference hardware. Then `timeout 60 tests/Darkraise.Imaging.Benchmarks.Runner/bin/Release/net10.0/imaging-bench.exe; echo "exit $?"`: the usage line and `exit 2`.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs
git add "Darkraise Framework.slnx" tests/Darkraise.Imaging.Benchmarks.Runner tools/bench-imaging.sh
git commit -m "feat(tools): add the engine benchmark runner"
```

---

### Task 9: darkfoto uses the framework's library

**Files:**
- Modify: `DF/tests/Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj`, `DF/tests/Darkfoto.Verification.Core/VerificationJsonContext.cs`, `DF/tests/Darkfoto.Benchmarks/DfverifyProgram.cs` (two serializer calls), and every darkfoto file the compiler names in Step 3 (`using` lines)
- Delete: from `DF/tests/Darkfoto.Verification.Core/`: `BenchmarkHarness.cs`, `BenchmarkTargets.cs`, `HardwareFingerprint.cs`, `SimdSpike.cs`, `Kernels/TileBlend.cs`, `Rows/EngineBuildGuard.cs` and the fourteen engine rows of Task 5; from `DF/tests/Darkfoto.Verification.Tests/`: `BenchmarkHarnessTests.cs`, `BenchmarkTargetsTests.cs`, `TileBlendBenchRowTests.cs`, `SimdSpikeTests.cs`, `Kernels/TileBlendTests.cs`

**Interfaces:**
- Consumes: the library (Tasks 2 to 6)
- Produces: darkfoto after Task 9 (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Reference the library, delete the moved copies**

In `DF/tests/Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj`, add `    <ProjectReference Include="$(DarkraisePath)/tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj" />` after the `Darkraise.Imaging.Testing` reference, and list the project in darkfoto's solution beside the other framework projects: `dotnet sln darkfoto.sln add --in-root ../darkraise-framework/tests/Darkraise.Imaging.Benchmarks/Darkraise.Imaging.Benchmarks.csproj` from `DF`. Then:

```bash
cd C:/Repositories/Personal/darkfoto/tests
C=Darkfoto.Verification.Core; V=Darkfoto.Verification.Tests
git rm -q $C/BenchmarkHarness.cs $C/BenchmarkTargets.cs $C/HardwareFingerprint.cs $C/SimdSpike.cs $C/Kernels/TileBlend.cs $C/Rows/EngineBuildGuard.cs
for r in ExportEstimateBenchRow HealCommitBenchRow HistoryJump50BenchRow InpaintFillBenchRow InpaintSpotHealBenchRow MoveDragBenchRow OpenJpeg24BenchRow PanZoomFrameBenchRow QuickMaskStrokeBenchRow RecompositeFullBenchRow StrokePreviewBenchRow ThumbnailStormBenchRow TileBlendBenchRow TransformPreviewBenchRow; do git rm -q $C/Rows/$r.cs; done
git rm -q $V/BenchmarkHarnessTests.cs $V/BenchmarkTargetsTests.cs $V/TileBlendBenchRowTests.cs $V/SimdSpikeTests.cs $V/Kernels/TileBlendTests.cs
ls $C $C/Rows
```

Expected (besides `bin` and `obj`): `Darkfoto.Verification.Core` lists `AssemblyRefInspector.cs`, `CrashInjectionRunner.cs`, `DarkfotoProcess.cs`, `JobObject.cs`, `SessionPlayer.cs`, `VerificationJsonContext.cs`, the csproj and `Rows`; `Rows` lists `TabSwitchBenchRow.cs` only.

- [ ] **Step 2: Reduce the JSON context; serialize reports through the framework's**

Replace `DF/tests/Darkfoto.Verification.Core/VerificationJsonContext.cs` with:

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Darkfoto.Verification;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip
)]
[JsonSerializable(typeof(SessionScript))]
[JsonSerializable(typeof(CaptureHashArgs))]
[JsonSerializable(typeof(AssertHashArgs))]
[JsonSerializable(typeof(UndoArgs))]
[JsonSerializable(typeof(PaintArgs))]
[JsonSerializable(typeof(AddLayerArgs))]
[JsonSerializable(typeof(DeleteLayerArgs))]
[JsonSerializable(typeof(SaveArgs))]
[JsonSerializable(typeof(CopyFileArgs))]
[JsonSerializable(typeof(EmitHashArgs))]
public sealed partial class VerificationJsonContext : JsonSerializerContext;
```

In `DF/tests/Darkfoto.Benchmarks/DfverifyProgram.cs`, replace `VerificationJsonContext.Default.BenchmarkReport` with `BenchmarkJsonContext.Default.BenchmarkReport` and `VerificationJsonContext.Default.SimdSpikeReport` with `BenchmarkJsonContext.Default.SimdSpikeReport`.

- [ ] **Step 3: Build and add the usings the compiler asks for**

`timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E "error CS(0246|0103|0234)" | awk '!s[$0]++'` from `DF`. For each file named, add `using Darkraise.Imaging.Benchmarks;` and/or `using Darkraise.Imaging.Benchmarks.Rows;` / `using Darkraise.Imaging.Benchmarks.Kernels;` (whichever namespace the missing type now lives in, per Contracts) in alphabetical order, and delete a `using Darkfoto.Verification.Rows;` or `using Darkfoto.Verification.Kernels;` the build reports as naming a namespace that no longer exists — except in files that still use `TabSwitchBenchRow`, which stays in `Darkfoto.Verification.Rows`. Repeat until it prints nothing. Then, for each darkfoto file still holding `using Darkfoto.Verification.Rows;` or `using Darkfoto.Verification.Kernels;`: if it names no type that stays in that namespace (`rg -n TabSwitchBenchRow <file>` finds nothing for `.Rows`; `.Kernels` has no type left), delete that `using`.

- [ ] **Step 4: Build clean and run**

darkfoto build with its filter: no output. Then:

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1800 tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe 2>&1 | grep -aE '^\s+(total|failed):|^failed '
EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
timeout 1800 $EXE --filter-class Darkfoto.App.Tests.DfverifyCommandTests 2>&1 | grep -aE '^\s+(total|failed):'
timeout 1800 $EXE --filter-namespace Darkfoto.App.Tests.Spikes 2>&1 | grep -aE '^\s+(total|failed):'
```

Expected: `failed: 0` in each. The Verification total is the baseline's minus 11 (2 + 3 + 1 + 1 + 4 moved facts); `BenchmarkHarnessRowsTests` still runs all its facts here against darkfoto's untrimmed file.

Then confirm the framework's targets reached darkfoto's outputs: `ls tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/targets/imaging-benchmarks.json tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/targets/imaging-benchmarks.json` lists both. If either is missing, add to `DF/tests/Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj` an `ItemGroup` with `<None Include="$(DarkraisePath)/tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json" Link="targets/imaging-benchmarks.json" CopyToOutputDirectory="PreserveNewest" />`, rebuild, and check again.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
CHANGED=$(git diff --name-only -- tests src | grep -E '\.(cs|csproj)$')
git add darkfoto.sln
csharpier format $(echo "$CHANGED" | grep '\.cs$')
git add $CHANGED
DELETED=$(git diff --cached --name-only --diff-filter=D)
git commit -m "refactor(bench): use the framework's harness" -- darkfoto.sln $CHANGED $DELETED
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

---

### Task 10: darkfoto's targets split

**Files:**
- Modify: `DF/assets/verification/targets/benchmarks.json`, `DF/tests/Darkfoto.Benchmarks/DfverifyProgram.cs` (`Bench`), `DF/tests/Darkfoto.App.Tests/DfverifyCommandTests.cs`
- Replace: `DF/tests/Darkfoto.Verification.Tests/BenchmarkHarnessRowsTests.cs`

**Interfaces:**
- Consumes: `ImagingBenchmarks.TargetsPath`, `BenchmarkTargets.Load(params string[])` (Tasks 4, 6), darkfoto after Task 9
- Produces: darkfoto after Task 10 (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

In `DF/tests/Darkfoto.App.Tests/DfverifyCommandTests.cs`, add after `BenchRows_IncludeEveryShippedRowId` (add `using Darkraise.Imaging.Benchmarks;` and `using Darkraise.Imaging.Testing;` if missing):

```csharp
    // dfverify measures the framework's engine rows and darkfoto's own; a row added to either targets file
    // without being wired in would otherwise go unmeasured.
    [Fact]
    public void BenchRows_CoverEveryTargetInBothFiles()
    {
        var targets = BenchmarkTargets.Load(
            ImagingBenchmarks.TargetsPath,
            Path.Combine(VerificationAssets.Locate().Root, "targets", "benchmarks.json")
        );

        Assert.Equal(
            targets.RowIds.Where(id => !id.StartsWith("spike.", StringComparison.Ordinal)).Order(StringComparer.Ordinal),
            DfverifyProgram.BenchRows().Select(r => r.Id).Order(StringComparer.Ordinal)
        );
    }
```

Build darkfoto and run `--filter-class Darkfoto.App.Tests.DfverifyCommandTests`: expected `BenchRows_CoverEveryTargetInBothFiles` fails with an `InvalidDataException` naming a row defined twice (darkfoto's file still holds the engine rows).

- [ ] **Step 2: Trim darkfoto's file and load both**

```bash
cd C:/Repositories/Personal/darkfoto
sed -i -E '/"id": "(blend\.tile|open\.jpeg24|history\.jump50|export\.estimate|panzoom\.frame|transform\.preview|transform\.preview\.actual|transform\.preview\.perspective|inpaint\.fill|inpaint\.spotheal|move\.drag|recomposite\.full|thumbnail\.storm|stroke\.preview|clone\.preview|heal\.commit|heal\.commit\.worst|panzoom\.frame\.quickmask|quickmask\.stroke)"/d' assets/verification/targets/benchmarks.json
rg -c '"id"' assets/verification/targets/benchmarks.json; head -c 3 assets/verification/targets/benchmarks.json | od -An -c
```

Expected: `13`, and the BOM (`357 273 277`) is still there. In `DF/tests/Darkfoto.Benchmarks/DfverifyProgram.cs`, in `Bench`, replace

```csharp
        var targets = BenchmarkTargets.Load(
            Path.Combine(assets.Root, "targets", "benchmarks.json")
        );
```

with

```csharp
        var targets = BenchmarkTargets.Load(
            ImagingBenchmarks.TargetsPath,
            Path.Combine(assets.Root, "targets", "benchmarks.json")
        );
```

- [ ] **Step 3: darkfoto's row tests keep its own rows**

Replace `DF/tests/Darkfoto.Verification.Tests/BenchmarkHarnessRowsTests.cs` with:

```csharp
using Darkfoto.Verification.Rows;
using Darkraise.Imaging.Benchmarks;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkfoto.Verification.Tests;

// darkfoto's own rows: the tab switch, Develop and the spikes. The engine's rows, their pins and their
// anti-vacuity cases live with the rows in the framework (Darkraise.Imaging.Tests.Benchmarks).
public sealed class BenchmarkHarnessRowsTests
{
    // Every darkfoto row's Gated flag pinned in one place, so a flip anywhere in benchmarks.json fails a test
    // before it fails (or silently stops failing) a bench run.
    private static readonly Dictionary<string, bool> PinnedGating = new(StringComparer.Ordinal)
    {
        ["tab.switch"] = false,
        // GATED from v0.19 (spec §11, R2's over-33ms branch) -- TARGET PROVISIONAL, see spec §11:
        // this row was measured on non-reference hardware (BenchmarkHarness.Run's `informational`
        // check means the gate cannot fire here), and has not yet run on hardware where it can.
        // Three runs measured P99 at 75.6, 76.2 and 196.1 ms; the last has a worst/P99 ratio (2.16x)
        // far wider than the other two (~1.1x), which is consistent with a transient stall but was
        // not confirmed against any observed system load -- no load telemetry was captured. 76.2 ms
        // (the median) is the figure the rule was applied to, against the pre-LUT v0.18 figure of
        // 78.2/88.3 ms P99/worst. R2's over-target branch applies: gate at the measured P99 rounded
        // up (77 ms) plus a 15% margin, 88.55 ms, not at 33. See spec §11 for the full reasoning,
        // the alternative statistics considered, and why the target was not re-derived from them.
        ["develop.scrub"] = true,
        // NOT GATED: this is a FIRST measurement of the raw-plus-profile scrub, with no prior figure on
        // any hardware to compare against -- unlike develop.scrub, which at least has a provisional
        // number from a previous release. v0.25 spec §5.5 says plainly "the number is reported, not
        // gated"; that sentence plus C4 of the task brief is the authority, not v0.19 spec §11 -- v0.19
        // §11 is a DIFFERENT document's section (this row's own spec ends at §9 and has no §11) and it
        // gated develop.scrub on a non-reference measurement rather than declining to gate (a fix-round-1
        // review finding: an earlier draft of this comment misattributed both claims to one document).
        // The target in benchmarks.json is a no-worse-than ceiling, not the measurement -- see
        // DevelopRawProfileScrubBench's header for the paired with/without-tables measurement this row's
        // Value is one half of, and for the ceiling's own derivation.
        ["develop.scrub.raw-profile"] = false,
        // NOT GATED: v0.30's first measurement of the tone curve and HSL stages, informational until it
        // runs on reference hardware -- the develop.scrub.raw-profile precedent.
        ["develop.scrub.curve-hsl"] = false,
        // GATED at v0.35 (D109, re-gated by D111): the spatial stage's scrub at fit is held to 195.5 ms,
        // R2's over-target rule applied to the worse measured P99 (169.4 ms, rounded up to 170, plus 15%),
        // because D109's 88.55 ms proved out of reach. Like develop.scrub, the gate fires only on
        // reference hardware; on the VM it is applied by hand from the recorded run.
        ["develop.scrub.detail"] = true,
        // NOT GATED: v0.35's first measurements, informational until they run on reference hardware.
        ["develop.scrub.detail.100pct"] = false,
        ["develop.scrub.detail.tone"] = false,
        ["develop.commit"] = false,
        ["develop.commit.allocated"] = false,
        // NOT GATED: v0.36's first measurements, informational until they run on reference hardware.
        ["develop.scrub.straightened"] = false,
        ["develop.crop.angle"] = false,
        ["spike.tree-redraw"] = true,
        ["spike.canvas-only"] = true,
    };

    private static BenchmarkTargets ShippedTargets() =>
        BenchmarkTargets.Load(Path.Combine(VerificationAssets.Locate().Root, "targets", "benchmarks.json"));

    [Fact]
    public void EveryRowsGatedFlagIsPinned()
    {
        var targets = ShippedTargets();

        // Asserted as a whole map rather than row by row so the failure message names every drifted row at
        // once instead of stopping at the first.
        var actual = PinnedGating.Keys.ToDictionary(id => id, id => targets.For(id).Gated, StringComparer.Ordinal);
        Assert.Equal(PinnedGating, actual);
    }

    // The pin table must cover the whole file, not an arbitrary subset: a row ADDED to benchmarks.json
    // without a pin would otherwise be gated (or not) with nothing asserting it.
    [Fact]
    public void EveryRowInTheTargetsFileHasAPinnedGatedFlag()
    {
        Assert.Equal(
            ShippedTargets().RowIds.OrderBy(x => x, StringComparer.Ordinal),
            PinnedGating.Keys.OrderBy(x => x, StringComparer.Ordinal)
        );
    }

    // The app row, which spawns the real Darkfoto.App and parses its marks file. Small counts keep it quick;
    // the fidelity gap (no window, so no paint) is documented on the row itself and is why tab.switch is
    // registered informational rather than gated.
    //
    // Anti-vacuity has real teeth here: an earlier probe returned "OK" while measuring nothing, because
    // Activate() schedules no render on its own and every frame wait expired. That run wrote an empty marks
    // file, so LastPairedSwitches would be 0 and Samples would be 0 — both asserted below.
    [Fact]
    public void TabSwitch_SpawnsTheApp_AndPairsRealSwitchMarks()
    {
        var row = new TabSwitchBenchRow(documents: 3, switches: 4);

        var sample = row.Measure();

        Assert.True(double.IsFinite(sample.Value));
        Assert.True(sample.Value > 0.0); // a zero interval would mean the marks bracketed no work
        Assert.NotNull(row.LastPairedSwitches);
        Assert.Equal(4, row.LastPairedSwitches);
        Assert.Equal(4, sample.Samples);
    }
}
```

- [ ] **Step 4: Build clean, check the copy, run**

darkfoto build with its filter: no output. Then:

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1800 tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe --filter-class Darkfoto.Verification.Tests.BenchmarkHarnessRowsTests 2>&1 | grep -aE '^\s+(total|failed):'
EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
timeout 1800 $EXE --filter-class Darkfoto.App.Tests.DfverifyCommandTests 2>&1 | grep -aE '^\s+(total|failed):'
timeout 1800 $EXE --filter-namespace Darkfoto.App.Tests.Spikes 2>&1 | grep -aE '^\s+(total|failed):'
timeout 1800 $EXE --filter-namespace Darkfoto.App.Tests 2>&1 | grep -aE '^\s+(total|failed):'
```

Expected: `total: 3` for the row tests, `failed: 0` everywhere.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
P="assets/verification/targets/benchmarks.json tests/Darkfoto.Benchmarks/DfverifyProgram.cs tests/Darkfoto.App.Tests/DfverifyCommandTests.cs tests/Darkfoto.Verification.Tests/BenchmarkHarnessRowsTests.cs"
csharpier format tests/Darkfoto.Benchmarks/DfverifyProgram.cs tests/Darkfoto.App.Tests/DfverifyCommandTests.cs tests/Darkfoto.Verification.Tests/BenchmarkHarnessRowsTests.cs
git add $P
git commit -m "refactor(bench): split targets with the framework" -- $P $(git diff --name-only -- tests/Darkfoto.Verification.Core)
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

---

### Task 11: Documentation

**Files:**
- Modify: `FW/CLAUDE.md`, `FW/CHANGELOG.md`

**Interfaces:**
- Consumes: the library, the runner and the script (Contracts)
- Produces: nothing

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: CLAUDE.md and CHANGELOG**

In `FW/CLAUDE.md`, in the `## Build Commands` code block, after the `tools/test-imaging.sh …` line add:

```bash
tools/bench-imaging.sh [row ids] [--force-gate]  # the engine's benchmark rows in Release; gated only on the reference machine
```

and in the `### Tests & Samples` list add after the `**Darkraise.Tests**` line:

```markdown
- **Darkraise.Imaging.Benchmarks** - the engine's benchmark harness and nineteen rows with their targets (`targets/imaging-benchmarks.json`), moved from darkfoto; `Darkraise.Imaging.Benchmarks.Runner` (`imaging-bench`) runs them through `tools/bench-imaging.sh`. darkfoto's `dfverify bench` measures them alongside its own rows.
```

In `FW/CHANGELOG.md`, append to `### Added` under `## [Unreleased]`:

```markdown
- `Darkraise.Imaging.Benchmarks` (not packed): the engine's benchmark harness and its nineteen rows with
  their targets, moved from darkfoto, and `tools/bench-imaging.sh` to run them. `BenchmarkTargets.Load`
  reads several targets files, so a host measures the engine's rows beside its own.
```

- [ ] **Step 2: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add CLAUDE.md CHANGELOG.md
git commit -m "docs: document the engine benchmarks"
```

---

### Task 12: Checkpoint

**Files:**
- Create: `FW/docs/superpowers/notes/2026-10-08-imaging-4-3-checkpoint.md`, `T/bench-after.txt`, `T/bench-after.json`
- Modify: `FW/docs/superpowers/registers/2026-10-08-imaging-step4.md` (row 2)

**Interfaces:**
- Consumes: the baseline files and every earlier task (Contracts)
- Produces: the checkpoint note (Contracts)

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: The bench, before and after**

```bash
cd C:/Users/Darkraise/AppData/Local/Temp/imaging-4-3
rm -rf artifacts
timeout 3600 C:/Repositories/Personal/darkfoto/tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench > bench-after.txt 2>&1; echo "exit $?"
cp artifacts/bench-report.json bench-after.json
diff <(grep -oE '^\s+\S+' bench-before.txt | sort) <(grep -oE '^\s+\S+' bench-after.txt | sort) && echo "same rows"
```

Expected: the same exit code as `T/bench-before.txt`'s run and `same rows`. Then, for each row, put the before and after `Value` side by side (from the two JSON reports) in a table in the checkpoint note, with the row's target. A row whose verdict differs between the two runs is re-run alone (`dfverify.exe bench <id>`) twice; only a difference that repeats is a finding. Then `timeout 4000 bash tools/bench-imaging.sh` from `FW` as a background task: nineteen row lines.

- [ ] **Step 2: Suites, gates, modder**

Run Task 1 Step 3's list again the same way. Expected against the baseline: `Darkraise.Tests` and the editor suite unchanged; imaging suite +43 test cases (2 harness facts; 7 targets facts, 4 of them new; 1 SIMD; 4 kernel; 1 wiring fact; 22 row facts and the 5 cases of the 2 row theories; 1 tile-blend row fact); Verification −36 (the 11 moved facts, and its row tests going from 23 facts and 5 theory cases to 3 facts); App sequence +1 (`BenchRows_CoverEveryTargetInBothFiles`); failed counts unchanged; GuiVerify and the six gates as at baseline; the modder builds. Record exact numbers; reconcile every difference against the moved-fact table of Task 1 Step 4 and write that reconciliation in the note.

- [ ] **Step 3: Write the checkpoint note**

Create `FW/docs/superpowers/notes/2026-10-08-imaging-4-3-checkpoint.md` with: the branches and heads in `FW` and `DF`; the bench table of Step 1 and `tools/bench-imaging.sh`'s output; the baseline-versus-now table of Step 2 with the reconciliation; any finding with its evidence; and "Merge order on the owner's 'merge it': framework first, then darkfoto."

- [ ] **Step 4: Close the register row**

```bash
cd C:/Repositories/Personal/darkraise-framework
R=docs/superpowers/registers/2026-10-08-imaging-step4.md; S=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts
bash $S/register set $R 2 done --note "4-3: tests/Darkraise.Imaging.Benchmarks with nineteen engine rows and tools/bench-imaging.sh; dfverify bench measures the same thirty rows; see notes/2026-10-08-imaging-4-3-checkpoint.md"
bash $S/register check $R
```

If a regression the plan caused was found, leave the row at `planned` and record the finding instead.

- [ ] **Step 5: Commit and clean up**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -f docs/superpowers/notes/2026-10-08-imaging-4-3-checkpoint.md docs/superpowers/registers/2026-10-08-imaging-step4.md
git commit -m "docs(imaging): record the 4-3 checkpoint"
dotnet build-server shutdown
```

Confirm no process you started is running (`pwsh -NoProfile -File tools/orphans.ps1` lists none of yours).
