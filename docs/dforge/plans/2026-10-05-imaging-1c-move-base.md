# Imaging Phase 1c — Move the Base Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move darkfoto's engine base into the framework as `Darkraise.Imaging`, with its test-support half as `Darkraise.Imaging.Testing` and its tests as `Darkraise.Imaging.Tests`, while darkfoto's core compiles against it and every suite stays green.

**Architecture:** Phase 1c of the imaging engine move (spec §3.3, amended by §9 and §10). A script copies the base's nine namespaces and its root exceptions into `src/Darkraise.Imaging`, renaming `Darkfoto.Engine` to `Darkraise.Imaging` and `DarkfotoEngineException` to `ImagingException`, and a second pass rewrites darkfoto's references. `Darkraise.Imaging` grants internals to `Darkfoto.Engine` and `Darkfoto.Engine.Tests` for this phase only (D-IM11). The support half of `Darkfoto.Verification.Core` and the 32 test classes that compile against the base alone move the same way; the harness's own tests move to a new darkfoto project. Framework tests guard the assembly's references, grants and native calls, and a shard script runs the new Microsoft Testing Platform suite.

**Tech Stack:** C# 13 / .NET 10, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT, Git LFS, csharpier 1.2.6 (width 100 in darkfoto, 130 in the framework), Git Bash, PowerShell 7.

**Spec:** `docs/superpowers/specs/2026-10-05-imaging-engine-design.md` (D-IM1 to D-IM14, §9 and §10). Read §1.1, §3.3, §5.1, §9 and §10 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — no task is heavy (the highest total is 4); every task is self-implemented.

**Plan review:** 2026-10-05 — dr-superpowers:judge-opus — executability 14 / coherence 17 / coverage 17 / assumptions 15 (round 1)

## Global Constraints

- **Two repositories, one in-place branch each.** darkfoto: `C:/Repositories/Personal/darkfoto`, a new branch `build/imaging-1c` cut from `main` once the owner has merged phase 1b, otherwise from `build/imaging-1b`. Framework: `C:/Repositories/Personal/darkraise-framework`, the existing branch `feat/imaging-engine` (never a worktree: darkraise-modder builds against the framework's working tree). Commit in each with `git -C <repo>`. The framework's `docs/superpowers/` is git-ignored, so new files there need `git add -f`.
- **darkfoto's index holds 20 staged deletions under `.claude/agents/`** that predate this plan. Never commit them: stage only the paths a task names and commit with `git commit -m "…" -- <paths>`.
- **Behaviour is unchanged** (spec §4). The only visible difference is the renamed exception: `CommandFailure.Code` reads `ImagingException` where it read `DarkfotoEngineException` (`Document.cs:657`), and nothing matches on that string (`rg '"DarkfotoEngineException"'` finds nothing, 2026-10-05).
- **Strings stay** (D-IM14): `DARKFOTO_*` environment variables, `darkfoto-scratch-`, `%LOCALAPPDATA%\darkfoto\recovery`, `darkfoto-worker-` and `application/x-darkfoto` move unchanged.
- `Darkraise.Imaging` references only .NET (D-IM7); `Darkraise` itself is untouched. Windows system DLLs only, never a third-party native library (D-IM2).
- Every new framework project sets `Nullable`, `ImplicitUsings`, `LangVersion latest`, `AllowUnsafeBlocks`, `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended` in its own project file (D-IM9); the framework's `Directory.Build.props` sets none of them.
- **D-IM10:** a framework move commit holds copies and namespace edits only; the csharpier pass (framework width 130) is its own commit straight after. darkfoto's rewrite commits format their own edits with darkfoto's csharpier (width 100) in the same commit, since they move nothing.
- Native AOT stays warning-free: `pwsh build/verify-aot.ps1` in darkfoto must pass at the checkpoint (NFR-12).
- darktable is GPL-3.0 and is not read.
- Scripts in this plan run from Git Bash. Every `find … | xargs sed` excludes `bin` and `obj`: a generated file there survives an incremental build and silently undoes a rename.
- Build and test commands (Release; this machine has 8 GB, one suite at a time; every command with an explicit timeout; never a watch mode):
  - darkfoto build: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s). Ignore warnings whose path is under `darkraise-framework` (the framework's own projects emit hundreds); darkfoto's projects and the three new framework projects must have none.
  - darkfoto engine shard: `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-namespace <Namespace>`; class: `--filter-class <Namespace.Class>`.
  - darkfoto verification suite (from Task 8): `tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe --filter-not-trait "Category=CrashInjection"`.
  - Framework imaging: `bash tools/test-imaging.sh` (from Task 7; before it exists, `tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-namespace <Namespace>`).
  - Framework suite: `bash tools/test.sh` (VSTest, about 9,000 facts; run it in the background with its own timeout).
  - Several `--filter-class` switches OR together; **mixing filter kinds ANDs them and can run zero tests with a green summary**. Read the `total:` line.
  - After any build or test session: `dotnet build-server shutdown` in each repository, and confirm no `testhost`, `Darkfoto.*.Tests`, `Darkraise.Imaging.Tests` or `Darkfoto.GuiVerify` process you started is still running.
- Comments: none unless the WHY is non-obvious; never reference a task or this plan. Decision ids and spec sections may appear.
- Commit after every task, conventional messages, subject ≤ 50 characters, imperative, no period. Nothing is pushed or merged; the owner does both, framework first.

## Contracts

`DF` = `C:/Repositories/Personal/darkfoto`, `FW` = `C:/Repositories/Personal/darkraise-framework`.

- **The base** (spec §3.2): the namespaces `Primitives`, `Memory`, `Diagnostics`, `Tiles`, `Color`, `Kernels`, `Scheduling`, `Rendering`, `Gpu`, plus the root exceptions (`FileFormatException.cs`, `DarkfotoEngineException.cs` with its siblings) and `ImportWarning.cs`, as phase 1b left them.
- **`Darkraise.Imaging`** (`FW/src/Darkraise.Imaging/Darkraise.Imaging.csproj`, Task 2): `net10.0`, D-IM9 settings, `IsAotCompatible`, `IsPackable`; `InternalsVisibleTo` exactly `Darkraise.Imaging.Tests`, `Darkraise.Imaging.Testing`, `Darkfoto.Engine`, `Darkfoto.Engine.Tests`; `AssemblyInfo.cs` with `[assembly: SupportedOSPlatform("windows")]`; `README.md`. Namespaces `Darkraise.Imaging.<Base namespace>`; root types in `Darkraise.Imaging`; `DarkfotoEngineException` renamed **`ImagingException`** (file `ImagingException.cs`).
- **darkfoto's reference** (Task 3): `src/Darkfoto.Engine/Darkfoto.Engine.csproj` gains `<ProjectReference Include="$(DarkraisePath)/src/Darkraise.Imaging/Darkraise.Imaging.csproj" />`; `darkfoto.sln` lists `Darkraise.Imaging` (and from Task 4 `Darkraise.Imaging.Testing`) under `_platform`.
- **`Darkraise.Imaging.Testing`** (`FW/tests/Darkraise.Imaging.Testing`, Task 4): the files `ImageCompare.cs`, `ToleranceTable.cs`, `ToleranceLoosening.cs`, `GoldenInputs.cs`, `PixelBuffer.cs`, `Png.cs`, `VerificationAssets.cs`, `AssetRegister.cs`, `TempHygiene.cs`, `MissingAssetException.cs`, namespace `Darkraise.Imaging.Testing`, plus `ImagingTestingJsonContext.cs` holding `ToleranceFile`, `ToleranceRow`, `RegisterFile`, `RegisterAsset` and `ImagingTestingJsonContext`. References nothing (the support half never touches the engine). `Darkfoto.Verification.Core` references it through `$(DarkraisePath)`.
- **`Darkraise.Imaging.Tests`** (`FW/tests/Darkraise.Imaging.Tests`, Task 5): xUnit v3 1.0.0, Microsoft.Testing.Platform 1.9.1, TrxReport 1.9.1, pinned in the project file; namespace root `Darkraise.Imaging.Tests`; its asset root `assets/verification/` with `register.json` (entries `tolerances`, `corpus.dcp`), `tolerances.json` (no rows), `icc/*.icc` and `corpus/dcp/*.dcp`.
- **`ImagingAssemblyTests`** (`FW/tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs`, Task 6): facts `ReferencesOnlyDotNet`, `GrantsInternalsOnlyToTheAllowedAssemblies` (its `AllowedGrants` array lists the four grants above; phase 1d removes the two darkfoto ones), `CallsOnlyWindowsSystemLibraries`, `EveryRegisteredAssetIsPresent`.
- **`tools/test-imaging.sh`** (framework, Task 7): `[--timeout s] [--no-build] [namespace…]`; with no namespace it runs every namespace the suite lists, one process each; prints `total`/`failed` per shard and a summary; exit 0 only when every shard passed.
- **`Darkfoto.Verification.Tests`** (`DF/tests/Darkfoto.Verification.Tests`, Task 8): the harness's tests, namespace `Darkfoto.Verification.Tests` (and `.Recovery`, `.Kernels`).
- **NFR-18 by exact name** (Task 1): `AssemblyRefInspector.ReferencesNamed(string assemblyPath, IEnumerable<string> names)` returns the referenced assembly names that are in `names`; `dfverify check-refs <assemblyPath> <name>[,<name>…]` fails on any listed name; the forbidden names are `Darkraise` and `Darkraise.Win32UI`.
- **Migration scripts** (darkfoto `build/migration/`): `Add-NamespaceUsing.ps1` from phase 1b, gaining `-OnlyWhereNamespace <ns>` in Task 4; `1c-move-base.sh` (Task 3), `1c-move-support.sh` (Task 4) and `1c-move-tests.sh` (Task 5), each run once from the darkfoto root. Phase 1d deletes the folder.

## Assumptions (evidence)

- **The whole phase was dry-run on 2026-10-05** in throwaway worktrees (`darkfoto-dry` on the end state of phase 1b's tasks, `darkraise-framework-dry` on `feat/imaging-engine` `786f297f`), with the scripts as written below: `Darkraise.Imaging` built alone with zero warnings; darkfoto's app, engine, native and benchmark projects built against it; 183 engine tests in two shards and the `Documents` shard (175) passed; `PreMoveDfpTests` passed (the move writes byte-identical `.dfp`); `Darkraise.Imaging.Tests` ran 208 tests in 10 shards through `tools/test-imaging.sh`, all green; `Darkfoto.Verification.Tests` built and ran 41 non-crash tests with one expected failure, the `AssemblyRefInspector` prefix assertion that Task 1 rewrites.
- **Not covered by the dry run, verified by the task that owns it:** Task 1's rewritten `AssemblyRefInspectorTests` and `SeparationGuardTests` (the dry run compiled and exercised only `ReferencesNamed` and the new `check-refs`, which flagged `dfverify` and passed `Darkfoto.Engine.Native`) — Task 1 Step 5; the `CrashInjection` run from the new `Darkfoto.Verification.Tests` project — Task 8 Step 3; the three temporary guard probes — Task 6 Step 3.
- **Accessibility inventory** (spec §3.2), computed from the 1b dry build by scanning the core's and the engine tests' IL for non-public base types: `Color.Matrix3`, `Color.RobertsonLocus`, `Color.SrgbTransfer`, `Color.SrgbToneCurve`, `Color.ToneCurve`, `Color.ToneCurveSet`, `Color.WhiteBalanceMath`, `Color.Xyz`, `Color.IccProfileReader`, `Kernels.ColorConvert`, `Kernels.DepthConvert`, `Memory.ScratchFile`, `Rendering.IBufferParametricContent`, `Scheduling.EngineJob`, `Scheduling.EngineJobContext`, `Scheduling.IEngineJob`, `Scheduling.WorkerPool`, `Tiles.MaskCoverage`, `Tiles.TileBuffer`, `Tiles.TileBufferPool`, `Tiles.TileStore` (21 types), plus internal members of public base types. D-IM11's assembly-wide grant covers all of them; nothing needs widening.
- **The test sort.** An IL scan of the 1b dry build sorted every engine test class by what it reaches; a source check then removed `EngineSmokeTests`, whose `EngineInfo.Version` constant is inlined and invisible to IL. 32 classes compile against the base and the support half alone (Task 5's list, 204 test cases); 9 harness classes (the 8 the scan flagged, plus `TileBlendTests`, which tests the harness's `TileBlend` kernel) and `CrashInjectionAttribute` move to `Darkfoto.Verification.Tests` (none uses an engine internal); `IccFixtures`, `IccTestProfiles`, `DcpTableOracle`, `DcpTestCorpus` and `HangGuard` are used on both sides and are copied, darkfoto's copies going in phase 1d.
- Partially qualified base references in darkfoto are exactly `Tiles.TileSurface`, `Tiles.TileDeltaSet`, `Tiles.MaskSurface`, `Gpu.ITileAccelerator`, `Color.ColorEngine`, `Color.ColorTransform`, `Primitives.PointI`, `Kernels.DepthConvert` and one `Engine.Primitives.PointD` (`rg`, 2026-10-05); the script rewrites both forms. `Color.Dispose`, `Color.R` and `Diagnostics.AddGpuFallbacks` are member accesses the patterns do not match.
- `src/Darkfoto.Engine.Gpu/GpuMarker.cs` declares `namespace Darkfoto.Engine.Gpu` for the placeholder project; the script leaves that project alone.
- The framework's `.editorconfig` warnings (`csharp_style_namespace_declarations`, `dotnet_style_prefer_collection_expression`) are IDE-only rules that the build enforces only under `EnforceCodeStyleInBuild`, which the framework does not set (2026-10-05), so moved code builds unchanged.
- Git LFS 3.7.1 is installed and its filter is configured system-wide (`git config --get filter.lfs.clean`, 2026-10-05); the framework has used no LFS before, so pushing needs LFS on its remote (owner).
- darkfoto's CI checks the framework out at `ref: feat/win32ui-framework` (`.github/workflows/build-test.yml:47`, `aot-gate.yml:38`), which has no `Darkraise.Imaging`; Task 3 points it at `master`, which works once the owner merges this phase's framework branch.
- The framework's `publish.yml` packs an explicit project list (`publish.yml:89-94`), so `IsPackable` on `Darkraise.Imaging` publishes nothing until phase 1d adds it to that list.
- Microsoft Testing Platform lists tests as `  <Namespace>.<Class>.<Method>` lines under `--list-tests` (2026-10-05), which `tools/test-imaging.sh` parses.
- The modder regression baseline is the five suites recorded in spec §10.

## Task index

1. Narrow NFR-18 to exact assembly names
2. Create Darkraise.Imaging from the base
3. Point darkfoto at Darkraise.Imaging
4. Create Darkraise.Imaging.Testing from the support half
5. Move the base's tests into Darkraise.Imaging.Tests
6. Guard the imaging assembly
7. Add the imaging shard script and CI step
8. Move the harness tests into Darkfoto.Verification.Tests
9. Phase 1c checkpoint

---

### Task 1: Narrow NFR-18 to exact assembly names

**Files:**
- Modify: `DF/tests/Darkfoto.Verification.Core/AssemblyRefInspector.cs`
- Modify: `DF/tests/Darkfoto.Engine.Tests/SeparationGuardTests.cs`
- Modify: `DF/tests/Darkfoto.Engine.Tests/Verification/AssemblyRefInspectorTests.cs`
- Modify: `DF/tests/Darkfoto.Benchmarks/DfverifyProgram.cs:198-218`
- Modify: `DF/build/verify-deps.ps1`

**Interfaces:**
- Consumes: none.
- Produces: NFR-18 by exact name (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Cut the branches and record the starting counts**

Phase 1b's last darkfoto commit is `test(formats): drop the pre-move fixture generator`. If `git -C C:/Repositories/Personal/darkfoto log --oneline main -5` shows it, the owner has merged 1b and the base is `main`; otherwise use `build/imaging-1b`:

```bash
git -C C:/Repositories/Personal/darkfoto switch -c build/imaging-1c main   # or: ... build/imaging-1c build/imaging-1b
git -C C:/Repositories/Personal/darkraise-framework switch feat/imaging-engine
```

Record the per-shard discovery counts every later check compares against, from the darkfoto root:

```bash
mkdir -p C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-05-imaging-1c-move-base
dotnet build darkfoto.sln -c Release -v q -nologo
tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --list-tests | sed -nE 's/^[[:space:]]+((Darkfoto\.Engine|Darkfoto\.Verification|Darkraise\.Imaging)\.Tests(\.[A-Za-z0-9_]+)*)\.[^ .(]+\.[^ .(]+([ (].*)?$/\1/p' | sort | uniq -c > C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-05-imaging-1c-move-base/counts-before.txt
awk '{s+=$1} END {print s}' C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-05-imaging-1c-move-base/counts-before.txt
```

Expected: 2761 (phase 1b's checkpoint total).

- [ ] **Step 2: Write the failing test**

Replace the whole of `tests/Darkfoto.Engine.Tests/Verification/AssemblyRefInspectorTests.cs` with:

```csharp
using Darkfoto.Verification;
using Xunit;

namespace Darkfoto.Engine.Tests.Verification;

public sealed class AssemblyRefInspectorTests
{
    private static string ThisAssembly => typeof(AssemblyRefInspectorTests).Assembly.Location;

    [Fact]
    public void ReferencedAssemblyNames_FindsKnownRefs()
    {
        var refs = AssemblyRefInspector.ReferencedAssemblyNames(ThisAssembly);
        Assert.Contains(refs, r => r == "Darkfoto.Engine"); // the test project references the engine
    }

    [Fact]
    public void HasReferenceWithPrefix_DetectsAndRejectsCorrectly()
    {
        Assert.True(AssemblyRefInspector.HasReferenceWithPrefix(ThisAssembly, "Darkfoto"));
        Assert.False(AssemblyRefInspector.HasReferenceWithPrefix(ThisAssembly, "Darkraise.Win32UI"));
    }

    [Fact]
    public void ReferencesNamed_ReturnsOnlyTheListedReferencesPresent()
    {
        Assert.Equal(
            ["Darkfoto.Engine"],
            AssemblyRefInspector.ReferencesNamed(
                ThisAssembly,
                ["Darkfoto.Engine", "Darkraise.Win32UI", "Darkraise"]
            )
        );
    }
}
```

- [ ] **Step 3: Run it to verify it fails**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s).
Expected: `CS0117` — `AssemblyRefInspector` does not contain a definition for `ReferencesNamed`.

- [ ] **Step 4: Write the implementation**

In `tests/Darkfoto.Verification.Core/AssemblyRefInspector.cs`, add after `HasReferenceWithPrefix`:

```csharp

    public static IReadOnlyList<string> ReferencesNamed(
        string assemblyPath,
        IEnumerable<string> names
    )
    {
        var wanted = names.ToHashSet(StringComparer.Ordinal);
        return [.. ReferencedAssemblyNames(assemblyPath).Where(wanted.Contains)];
    }
```

Replace the whole of `tests/Darkfoto.Engine.Tests/SeparationGuardTests.cs` with:

```csharp
using Darkfoto.Engine;
using Darkfoto.Verification;
using Xunit;

namespace Darkfoto.Engine.Tests;

// NFR-18 as narrowed by the imaging engine move (spec §3.3): the engine may reference the framework's
// Darkraise.Imaging, but never the framework core or its UI.
public sealed class SeparationGuardTests
{
    private static readonly string[] ForbiddenAssemblies = ["Darkraise", "Darkraise.Win32UI"];

    [Fact]
    public void EngineAssembly_ReferencesNeitherDarkraiseNorItsUi()
    {
        string engine = typeof(EngineInfo).Assembly.Location;
        Assert.Empty(AssemblyRefInspector.ReferencesNamed(engine, ForbiddenAssemblies));
    }

    [Fact]
    public void EngineTestProcess_LoadsNoUiAssembly()
    {
        Assert.DoesNotContain(
            AppDomain.CurrentDomain.GetAssemblies(),
            a => ForbiddenAssemblies.Contains(a.GetName().Name)
        );
    }
}
```

In `tests/Darkfoto.Benchmarks/DfverifyProgram.cs`, replace the body of `CheckRefs` with:

```csharp
    private static int CheckRefs(string[] rest, TextWriter stdout)
    {
        if (rest.Length < 2)
        {
            stdout.WriteLine("Usage: dfverify check-refs <assemblyPath> <forbiddenName>[,<forbiddenName>...]");
            return 2;
        }
        string path = rest[0];
        string[] forbidden = rest[1].Split(',', StringSplitOptions.RemoveEmptyEntries);
        var offenders = AssemblyRefInspector.ReferencesNamed(path, forbidden);
        if (offenders.Count > 0)
        {
            stdout.WriteLine(
                $"NFR-18 VIOLATION: {Path.GetFileName(path)} references {string.Join(", ", offenders)}"
            );
            return 1;
        }
        stdout.WriteLine(
            $"OK: {Path.GetFileName(path)} references none of {string.Join(", ", forbidden)}"
        );
        return 0;
    }
```

In `build/verify-deps.ps1`, replace the first line with
`# build/verify-deps.ps1  — NFR-18: Darkfoto.Engine must not reference Darkraise or Darkraise.Win32UI (Darkraise.Imaging is allowed).`,
replace `Write-Host "== NFR-18 gate: Darkfoto.Engine vs 'Darkraise' =="` with `Write-Host "== NFR-18 gate: Darkfoto.Engine vs Darkraise, Darkraise.Win32UI =="`, replace `dotnet $dfverify check-refs $engine "Darkraise"` with `dotnet $dfverify check-refs $engine "Darkraise,Darkraise.Win32UI"`, and replace `Write-Host "NFR-18 violation: engine references Darkraise."` with `Write-Host "NFR-18 violation: engine references Darkraise or Darkraise.Win32UI."`.

- [ ] **Step 5: Run the tests and the gate to verify they pass**

Run the build, then `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.SeparationGuardTests --filter-class Darkfoto.Engine.Tests.Verification.AssemblyRefInspectorTests` (timeout 300 s), then `pwsh build/verify-deps.ps1` (timeout 900 s).
Expected: `total: 5, failed: 0`; `NFR-18 gate PASSED`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.Verification.Core/AssemblyRefInspector.cs tests/Darkfoto.Engine.Tests/SeparationGuardTests.cs tests/Darkfoto.Engine.Tests/Verification/AssemblyRefInspectorTests.cs tests/Darkfoto.Benchmarks/DfverifyProgram.cs
pwsh build/verify-format.ps1
git add tests/Darkfoto.Verification.Core/AssemblyRefInspector.cs tests/Darkfoto.Engine.Tests/SeparationGuardTests.cs tests/Darkfoto.Engine.Tests/Verification/AssemblyRefInspectorTests.cs tests/Darkfoto.Benchmarks/DfverifyProgram.cs build/verify-deps.ps1
git commit -m "test(deps): check NFR-18 by exact assembly name" -- tests/Darkfoto.Verification.Core/AssemblyRefInspector.cs tests/Darkfoto.Engine.Tests/SeparationGuardTests.cs tests/Darkfoto.Engine.Tests/Verification/AssemblyRefInspectorTests.cs tests/Darkfoto.Benchmarks/DfverifyProgram.cs build/verify-deps.ps1
```

---

### Task 2: Create Darkraise.Imaging from the base

**Files:**
- Create: `FW/src/Darkraise.Imaging/` — the base's 53 source files copied and renamed, `Darkraise.Imaging.csproj`, `AssemblyInfo.cs`, `README.md`
- Modify: `FW/Darkraise Framework.slnx`

**Interfaces:**
- Consumes: the base as phase 1b left it (Contracts).
- Produces: `Darkraise.Imaging` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Copy and rename the base**

From Git Bash:

```bash
set -euo pipefail
DF=C:/Repositories/Personal/darkfoto
I=C:/Repositories/Personal/darkraise-framework/src/Darkraise.Imaging
mkdir -p "$I"
for d in Primitives Memory Diagnostics Tiles Color Kernels Scheduling Rendering Gpu; do cp -r "$DF/src/Darkfoto.Engine/$d" "$I/$d"; done
cp "$DF/src/Darkfoto.Engine/FileFormatException.cs" "$DF/src/Darkfoto.Engine/ImportWarning.cs" "$I/"
cp "$DF/src/Darkfoto.Engine/DarkfotoEngineException.cs" "$I/ImagingException.cs"
find "$I" -name '*.cs' -print0 | xargs -0 sed -i 's/\bDarkfoto\.Engine\b/Darkraise.Imaging/g; s/\bDarkfotoEngineException\b/ImagingException/g'
# The rename made this comment claim the framework implements the seam; darkfoto's placeholder does.
sed -i 's#// implemented by Darkraise\.Imaging\.Gpu (Stage 9)#// implemented by darkfoto'"'"'s Darkfoto.Engine.Gpu placeholder (Stage 9)#' "$I/Gpu/ITileAccelerator.cs"
find "$I" -name '*.cs' | wc -l
rg -n "Darkfoto" "$I"
```

Expected: `53` files, and `rg` lists only `Gpu/ITileAccelerator.cs:27`, the comment just restored. (The base folders hold no `bin` or `obj`.)

- [ ] **Step 2: Add the project files**

Create `src/Darkraise.Imaging/Darkraise.Imaging.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <IsAotCompatible>true</IsAotCompatible>
    <IsPackable>true</IsPackable>
    <Title>Darkraise Imaging</Title>
    <Description>Tiled, layered image editing engine: documents, layers, compositing, colour management, raw develop and file formats. Windows only (WIC, DirectWrite), NativeAOT compatible, no third-party dependencies.</Description>
    <PackageTags>imaging;image-editor;layers;compositing;color-management;icc;psd;raw;nativeaot;windows</PackageTags>
  </PropertyGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Darkraise.Imaging.Tests" />
    <InternalsVisibleTo Include="Darkraise.Imaging.Testing" />
    <!-- D-IM11: darkfoto's core compiles against the base's internals until phase 1d moves it here. -->
    <InternalsVisibleTo Include="Darkfoto.Engine" />
    <InternalsVisibleTo Include="Darkfoto.Engine.Tests" />
  </ItemGroup>
</Project>
```

Create `src/Darkraise.Imaging/AssemblyInfo.cs`:

```csharp
using System.Runtime.Versioning;

[assembly: SupportedOSPlatform("windows")]
```

Create `src/Darkraise.Imaging/README.md`:

```markdown
# Darkraise.Imaging

The tiled, layered image engine that darkfoto was built on, moving into the framework in phases
(spec `docs/superpowers/specs/2026-10-05-imaging-engine-design.md`). It references only .NET and
calls only Windows system libraries (WIC, DirectWrite, ole32, shlwapi, kernel32); raw and WebP
decoding reach it through `IRawDecoder` and `IImageCodecPlugin`, supplied by the host.

## Namespaces so far

| Namespace | Was | Holds |
|---|---|---|
| `Darkraise.Imaging` | `Darkfoto.Engine` | `ImagingException` (was `DarkfotoEngineException`) and the other engine exceptions, `FileFormatException` and its subclasses, `ImportWarning` |
| `Darkraise.Imaging.Primitives` | `Darkfoto.Engine.Primitives` | sizes, rectangles, points, matrices, tile formats |
| `Darkraise.Imaging.Memory` | `Darkfoto.Engine.Memory` | the memory budget and the scratch file |
| `Darkraise.Imaging.Diagnostics` | `Darkfoto.Engine.Diagnostics` | engine counters and verification hooks |
| `Darkraise.Imaging.Tiles` | `Darkfoto.Engine.Tiles` | tiles, tile surfaces, the tile store and pool, masks |
| `Darkraise.Imaging.Color` | `Darkfoto.Engine.Color` | profiles, the managed ICC reader, transforms, tone curves, white balance |
| `Darkraise.Imaging.Kernels` | `Darkfoto.Engine.Kernels` | SIMD kernels and their dispatch |
| `Darkraise.Imaging.Scheduling` | `Darkfoto.Engine.Scheduling` | the worker pool and its job lanes |
| `Darkraise.Imaging.Rendering` | `Darkfoto.Engine.Rendering` | parametric content seams |
| `Darkraise.Imaging.Gpu` | `Darkfoto.Engine.Gpu` | the accelerator seam |

darkfoto's design documents remain its design record: `docs/design/` in the darkfoto repository.

## Performance floor

Several kernels have 256-bit and scalar paths only. darkfoto publishes with
`<IlcInstructionSet>x86-64-v3</IlcInstructionSet>`; an AOT consumer without that floor gets the
scalar paths, which are correct but slower.
```

In `Darkraise Framework.slnx`, add inside `<Folder Name="/src/">`, after the `src/Darkraise.DataProvider.EFCore/Darkraise.DataProvider.EFCore.csproj` line (before `Darkraise.Jobs.EFCore`):

```xml
    <Project Path="src/Darkraise.Imaging/Darkraise.Imaging.csproj" />
```

- [ ] **Step 3: Build it alone**

Run from the framework root: `dotnet build src/Darkraise.Imaging/Darkraise.Imaging.csproj -c Release -v q -nologo` (timeout 600 s).
Expected: `Build succeeded`, 0 warnings, 0 errors. A failure here means a base file still names a core namespace, which phase 1b's `BaseLayerTests` should have caught; stop and report it.

- [ ] **Step 4: Commit the move, then its formatting**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add "Darkraise Framework.slnx" src/Darkraise.Imaging
git commit -m "feat(imaging): add Darkraise.Imaging with the base"
csharpier format src/Darkraise.Imaging
git add src/Darkraise.Imaging
git diff --cached --quiet || git commit -m "style(imaging): format the moved base"
```

---

### Task 3: Point darkfoto at Darkraise.Imaging

**Files:**
- Create: `DF/build/migration/1c-move-base.sh`
- Delete: `DF/src/Darkfoto.Engine/{Primitives,Memory,Diagnostics,Tiles,Color,Kernels,Scheduling,Rendering,Gpu}/`, `DF/src/Darkfoto.Engine/{FileFormatException,ImportWarning,DarkfotoEngineException}.cs`, `DF/tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs`
- Modify: about 140 darkfoto `.cs` files (written by the script)
- Modify: `DF/src/Darkfoto.Engine/Darkfoto.Engine.csproj`, `DF/darkfoto.sln`, `DF/.github/workflows/build-test.yml:47`, `DF/.github/workflows/aot-gate.yml:38`

**Interfaces:**
- Consumes: `Darkraise.Imaging` (Task 2), `Add-NamespaceUsing.ps1` (phase 1b).
- Produces: darkfoto's reference (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the script**

Create `build/migration/1c-move-base.sh`:

```bash
#!/usr/bin/env bash
# Phase 1c of the imaging engine move: delete the base from darkfoto (it now lives in
# darkraise-framework's src/Darkraise.Imaging) and rewrite every reference to it.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
BASE_DIRS="Primitives Memory Diagnostics Tiles Color Kernels Scheduling Rendering Gpu"
B='Primitives|Memory|Diagnostics|Tiles|Color|Kernels|Scheduling|Rendering|Gpu'
ROOT_TYPES='ImagingException|ScratchStorageException|GpuUnavailableException|ColorManagementException|FileFormatException|MalformedFileException|UnsupportedFormatVersionException|DiskFullException|ReadOnlyDestinationException|FileInUseException|CodecUnavailableException|RawDecodeException|UnsupportedFormatException|UnsupportedPlaceSourceException|NeedsDevelopException|ImportWarning|ImportWarningKind'

for d in $BASE_DIRS; do git rm -rq "src/Darkfoto.Engine/$d"; done
git rm -q src/Darkfoto.Engine/FileFormatException.cs src/Darkfoto.Engine/ImportWarning.cs src/Darkfoto.Engine/DarkfotoEngineException.cs
git rm -q tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs

# The Gpu placeholder project keeps its own Darkfoto.Engine.Gpu namespace.
cs_files() { find src tests -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -not -path 'src/Darkfoto.Engine.Gpu/*' -print0; }
cs_files | xargs -0 sed -i -E "s/\bDarkfoto\.Engine\.($B)\b/Darkraise.Imaging.\1/g; s/\bDarkfotoEngineException\b/ImagingException/g"
cs_files | xargs -0 sed -i -E "s/\bDarkfoto\.Engine\.($ROOT_TYPES)\b/Darkraise.Imaging.\1/g"
cs_files | xargs -0 perl -pi -e 's/(?<![\w.])(Tiles|Gpu|Color|Primitives|Kernels)\.(TileSurface|TileDeltaSet|MaskSurface|ITileAccelerator|ColorEngine|ColorTransform|PointI|DepthConvert)\b/Darkraise.Imaging.$1.$2/g'
cs_files | xargs -0 perl -pi -e 's/(?<![\w.])Engine\.(Primitives|Memory|Diagnostics|Tiles|Color|Kernels|Scheduling|Rendering|Gpu)\./Darkraise.Imaging.$1./g'
pwsh -NoProfile -File build/migration/Add-NamespaceUsing.ps1 -Namespace Darkraise.Imaging -Types "${ROOT_TYPES//|/,}" -Roots src,tests
```

- [ ] **Step 2: Run it and wire the reference**

```bash
cd C:/Repositories/Personal/darkfoto
bash build/migration/1c-move-base.sh
rg -n "Darkfoto\.Engine\.(Primitives|Memory|Diagnostics|Tiles|Color|Kernels|Scheduling|Rendering)\b|DarkfotoEngineException" -g '*.cs' src tests || echo "no stale references"
```

Expected: the script's last line reads `added 'using Darkraise.Imaging;' to 139 files` (within a few is fine), then `no stale references`.

In `src/Darkfoto.Engine/Darkfoto.Engine.csproj`, add after the `InternalsVisibleTo` item group:

```xml
  <ItemGroup>
    <ProjectReference Include="$(DarkraisePath)/src/Darkraise.Imaging/Darkraise.Imaging.csproj" />
  </ItemGroup>
```

Add the project to the solution's `_platform` folder: `dotnet sln darkfoto.sln add --solution-folder _platform ../darkraise-framework/src/Darkraise.Imaging/Darkraise.Imaging.csproj` (timeout 120 s).

In `.github/workflows/build-test.yml` (line 47) and `.github/workflows/aot-gate.yml` (line 38), change the framework checkout's `ref: feat/win32ui-framework` to `ref: master`.

- [ ] **Step 3: Build and test**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s).
Expected: `Build succeeded`, no darkfoto or `Darkraise.Imaging` error or warning. A `CS0246` naming a root type means a file the using pass missed: add `using Darkraise.Imaging;` and rebuild. A `CS0234` naming `Darkfoto.Engine.<base namespace>` means a qualified form the script missed: rewrite it to `Darkraise.Imaging.<namespace>` and rebuild.

Run the engine shards `Darkfoto.Engine.Tests.Tiles`, `Darkfoto.Engine.Tests.Color`, `Darkfoto.Engine.Tests.Documents` and `Darkfoto.Engine.Tests.Formats` (Formats alone, timeout 1800 s), then `--filter-class Darkfoto.Engine.Tests.Formats.PreMoveDfpTests --filter-class Darkfoto.Engine.Tests.SeparationGuardTests` and `pwsh build/verify-deps.ps1`.
Expected: `failed: 0` everywhere; `PreMoveDfpTests` 5 of 5 (the move writes byte-identical `.dfp`); `NFR-18 gate PASSED`.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add build/migration/1c-move-base.sh src tests darkfoto.sln .github/workflows/build-test.yml .github/workflows/aot-gate.yml
git commit -m "refactor(engine): build on Darkraise.Imaging" -- build/migration/1c-move-base.sh src tests darkfoto.sln .github/workflows/build-test.yml .github/workflows/aot-gate.yml
```

---

### Task 4: Create Darkraise.Imaging.Testing from the support half

**Files:**
- Create: `FW/tests/Darkraise.Imaging.Testing/` — ten support files copied and renamed, `ImagingTestingJsonContext.cs`, `Darkraise.Imaging.Testing.csproj`
- Modify: `FW/Darkraise Framework.slnx`
- Create: `DF/build/migration/1c-move-support.sh`
- Modify: `DF/build/migration/Add-NamespaceUsing.ps1`
- Delete: the ten support files from `DF/tests/Darkfoto.Verification.Core/`
- Modify: `DF/tests/Darkfoto.Verification.Core/VerificationJsonContext.cs`, `DF/tests/Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj`, `DF/darkfoto.sln`, and about 93 darkfoto files that gain `using Darkraise.Imaging.Testing;`

**Interfaces:**
- Consumes: none.
- Produces: `Darkraise.Imaging.Testing` (Contracts); `-OnlyWhereNamespace` on `Add-NamespaceUsing.ps1`.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Teach the using-fixer to stay inside one namespace's users**

Support type names such as `Png` also occur in app code (`FileFormat.Png`), which must not gain a using for a library it cannot see. In `build/migration/Add-NamespaceUsing.ps1`, change the `param` block to:

```powershell
param(
    [Parameter(Mandatory)][string]$Namespace,
    [Parameter(Mandatory)][string[]]$Types,
    [Parameter(Mandatory)][string[]]$Roots,
    # When set, only files that import or declare this namespace (or a child of it) are touched.
    [string]$OnlyWhereNamespace
)
```

and directly after the line `$ns = [regex]::Match($text, '(?m)^\s*namespace\s+([\w.]+)')` insert:

```powershell
            if ($OnlyWhereNamespace) {
                $escaped = [regex]::Escape($OnlyWhereNamespace)
                $imports = $text -match "(?m)^\s*using\s+$escaped(\.[\w.]+)?\s*;"
                $declares = $ns.Success -and ($ns.Groups[1].Value -eq $OnlyWhereNamespace -or $ns.Groups[1].Value.StartsWith("$OnlyWhereNamespace."))
                if (-not ($imports -or $declares)) { return }
            }
```

- [ ] **Step 2: Write the move script and run it**

Create `build/migration/1c-move-support.sh`:

```bash
#!/usr/bin/env bash
# Phase 1c of the imaging engine move: the test-support half of Darkfoto.Verification.Core becomes
# darkraise-framework's Darkraise.Imaging.Testing.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
FW=${FW:-C:/Repositories/Personal/darkraise-framework}
SUPPORT_FILES="ImageCompare.cs ToleranceTable.cs ToleranceLoosening.cs GoldenInputs.cs PixelBuffer.cs Png.cs VerificationAssets.cs AssetRegister.cs TempHygiene.cs MissingAssetException.cs"
SUPPORT_TYPES="ImageCompare,ImageDiffResult,MaskMetrics,ReferenceBasis,ToleranceSpec,ToleranceTable,ToleranceLoosening,GoldenInputs,PixelBuffer,BitDepth,Png,VerificationAssets,AssetRegister,AssetGate,AssetKind,AssetStorage,RegisteredAsset,MissingCheckResult,TempHygiene,MissingAssetException,ToleranceFile,ToleranceRow,RegisterFile,RegisterAsset"

TS="$FW/tests/Darkraise.Imaging.Testing"
mkdir -p "$TS"
for f in $SUPPORT_FILES; do cp "tests/Darkfoto.Verification.Core/$f" "$TS/$f"; done
sed -i 's/^namespace Darkfoto\.Verification;/namespace Darkraise.Imaging.Testing;/; s/\bVerificationJsonContext\b/ImagingTestingJsonContext/g' "$TS"/*.cs
for f in $SUPPORT_FILES; do git rm -q "tests/Darkfoto.Verification.Core/$f"; done

# RectI is deliberately absent from the using pass: the engine has its own RectI, and every file that
# meant the support one also names another support type.
QUALIFIED="RectI|${SUPPORT_TYPES//,/|}"
find src tests -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -print0 | xargs -0 sed -i -E "s/\bDarkfoto\.Verification\.($QUALIFIED)\b/Darkraise.Imaging.Testing.\1/g"
pwsh -NoProfile -File build/migration/Add-NamespaceUsing.ps1 -Namespace Darkraise.Imaging.Testing -Types "$SUPPORT_TYPES" -Roots src,tests -OnlyWhereNamespace Darkfoto.Verification
```

Run: `bash build/migration/1c-move-support.sh` from the darkfoto root.
Expected: the last line reads `added 'using Darkraise.Imaging.Testing;' to 93 files` (within a few is fine).

- [ ] **Step 3: Split the JSON context**

In darkfoto's `tests/Darkfoto.Verification.Core/VerificationJsonContext.cs`, cut the four records `ToleranceFile`, `ToleranceRow` (with the `depth` comment above it), `RegisterFile` and `RegisterAsset`, delete the lines `[JsonSerializable(typeof(ToleranceFile))]` and `[JsonSerializable(typeof(RegisterFile))]`, and delete a `using Darkraise.Imaging.Testing;` line if the script added one. The file keeps `TargetsFile`, `ReferenceDto`, `TargetRow` and the context.

Create `FW/tests/Darkraise.Imaging.Testing/ImagingTestingJsonContext.cs` holding the four records, unchanged apart from a stale task reference dropped from one comment:

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Testing;

public sealed record ToleranceFile(int SchemaVersion, ToleranceRow[] Rows);

// `depth` is 8 | 16 | "both" — a JsonElement so both numbers and the string parse; the loader
// (and ToleranceLoosening) inspect ValueKind. Every other DTO field is strongly typed.
public sealed record ToleranceRow(
    string Id,
    JsonElement Depth,
    string Basis,
    double MaxPerChannelDelta,
    double? MeanDelta = null,
    double? MinSsim = null,
    double? MinIoU = null,
    string? DecisionRef = null
);

public sealed record RegisterFile(int SchemaVersion, RegisterAsset[] Assets);

public sealed record RegisterAsset(
    string Id,
    string Kind,
    string[] RequirementIds,
    string OwningDoc,
    string PathGlob,
    string Storage,
    string Gate,
    string? Provenance = null,
    string? PassCriteriaRef = null
);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip
)]
[JsonSerializable(typeof(ToleranceFile))]
[JsonSerializable(typeof(RegisterFile))]
public sealed partial class ImagingTestingJsonContext : JsonSerializerContext;
```

- [ ] **Step 4: Add the project and the references**

Create `FW/tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <RootNamespace>Darkraise.Imaging.Testing</RootNamespace>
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
</Project>
```

In `Darkraise Framework.slnx`, add inside `<Folder Name="/tests/">`, after the `Darkraise.Tests` line:

```xml
    <Project Path="tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj" />
```

In darkfoto's `tests/Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj`, add after the engine reference:

```xml
    <ProjectReference Include="$(DarkraisePath)/tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj" />
```

Then `dotnet sln darkfoto.sln add --solution-folder _platform ../darkraise-framework/tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj` (timeout 120 s).

- [ ] **Step 5: Build and test**

Run: from the framework root `dotnet build tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj -c Release -v q -nologo` (timeout 600 s): 0 warnings. Then from the darkfoto root `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s): no darkfoto error or warning. A `CS0246` for a support type means a file that used it without importing `Darkfoto.Verification`; add `using Darkraise.Imaging.Testing;`.

Run: the engine shard `Darkfoto.Engine.Tests.Verification` and `Darkfoto.Engine.Tests.Formats` (alone, timeout 1800 s), then `pwsh build/verify-register.ps1` and `pwsh build/verify-tolerances.ps1` (timeout 900 s each).
Expected: `failed: 0`; both gates pass (they now run through `Darkraise.Imaging.Testing`'s types).

- [ ] **Step 6: Commit both repositories, framework first, then the formatting**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add "Darkraise Framework.slnx" tests/Darkraise.Imaging.Testing
git commit -m "feat(imaging): add Darkraise.Imaging.Testing"
csharpier format tests/Darkraise.Imaging.Testing
git add tests/Darkraise.Imaging.Testing
git diff --cached --quiet || git commit -m "style(imaging): format the testing library"
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add build/migration src tests darkfoto.sln
git commit -m "refactor(tests): use Darkraise.Imaging.Testing" -- build/migration src tests darkfoto.sln
```

---

### Task 5: Move the base's tests into Darkraise.Imaging.Tests

**Files:**
- Create: `DF/build/migration/1c-move-tests.sh`
- Create: `FW/tests/Darkraise.Imaging.Tests/` — 32 test files and 7 copied helpers, `Darkraise.Imaging.Tests.csproj`, `assets/verification/{register.json,tolerances.json,icc/*,corpus/dcp/*}`
- Modify: `FW/Darkraise Framework.slnx`, `FW/.gitattributes`
- Delete: the 32 moved test files from `DF/tests/Darkfoto.Engine.Tests/`

**Interfaces:**
- Consumes: `Darkraise.Imaging`, `Darkraise.Imaging.Testing`.
- Produces: `Darkraise.Imaging.Tests` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Add the LFS and binary rules first**

Append to `FW/.gitattributes`:

```gitattributes

# Imaging test assets, adopted from darkfoto (spec D-IM8): binary fixtures are never EOL-normalized,
# and the photographic corpus lives in Git LFS except the small malformed set and READMEs.
tests/Darkraise.Imaging.Tests/assets/verification/icc/*.icc -text
tests/Darkraise.Imaging.Tests/assets/verification/golden/**/*.png -text
tests/Darkraise.Imaging.Tests/assets/verification/corpus/** filter=lfs diff=lfs merge=lfs -text
tests/Darkraise.Imaging.Tests/assets/verification/corpus/malformed/** !filter !diff !merge text
tests/Darkraise.Imaging.Tests/assets/verification/corpus/malformed/*.dfp -text
tests/Darkraise.Imaging.Tests/assets/verification/corpus/malformed/*.dcp -text
tests/Darkraise.Imaging.Tests/assets/verification/corpus/dfp-premove/README.md !filter !diff !merge text
```

- [ ] **Step 2: Write the move script and run it**

Create `build/migration/1c-move-tests.sh`:

```bash
#!/usr/bin/env bash
# Phase 1c of the imaging engine move: the 32 test classes that compile against the base and the
# support half alone move to darkraise-framework's Darkraise.Imaging.Tests, with copies of the helpers
# they share with tests that stay until phase 1d.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
FW=${FW:-C:/Repositories/Personal/darkraise-framework}
CORE='Adjustments|Compositing|Develop|Documents|Effects|Formats|History|Interop|Ops|Recovery|Selections|Text|Transforms|Vector|Viewports'
MOVED_TESTS="Color/ColorPoliciesTests.cs Color/DepthMathTests.cs Color/HslMathTests.cs Color/HsvMathTests.cs Color/IccProfileLoadTests.cs Color/IccProfileReaderTests.cs Color/IccProfileRegistryTests.cs Color/ProPhotoPrimariesTests.cs Color/RobertsonLocusTests.cs Color/WhiteBalanceMathTests.cs Diagnostics/DiagnosticsTests.cs Formats/DcpTableOracleTests.cs Formats/FormatFoundationsTests.cs Kernels/KernelDispatchTests.cs Kernels/TileJobsTests.cs Memory/EvictionTests.cs Memory/MemoryManagerTests.cs Memory/ScratchFileTests.cs Primitives/GeometryTests.cs Scheduling/WorkerPoolTests.cs Tiles/MaskCoverageTests.cs Tiles/MaskSurfaceTests.cs Tiles/SurfaceWriterTests.cs Tiles/TileBufferPoolTests.cs Tiles/TileRefTests.cs Tiles/TileSurfaceTests.cs Verification/AssetRegisterTests.cs Verification/ImageCompareTests.cs Verification/PixelBufferTests.cs Verification/PngTests.cs Verification/ToleranceLooseningTests.cs Verification/ToleranceTableTests.cs"
COPIED_HELPERS="Color/IccFixtures.cs Color/IccTestProfiles.cs Formats/DcpTableOracle.cs Formats/DcpTestCorpus.cs HangGuard.cs ParallelismCap.cs TestRecoveryRootInitializer.cs"
TT="$FW/tests/Darkraise.Imaging.Tests"
for f in $MOVED_TESTS $COPIED_HELPERS; do mkdir -p "$TT/$(dirname "$f")"; cp "tests/Darkfoto.Engine.Tests/$f" "$TT/$f"; done
for f in $MOVED_TESTS $COPIED_HELPERS; do
  sed -i -E "/^using Darkfoto\.Engine\.($CORE)(\.[A-Za-z.]+)?;/d; s/\bDarkfoto\.Engine\.Tests\b/Darkraise.Imaging.Tests/g; s/^using Darkfoto\.Verification;/using Darkraise.Imaging.Testing;/; s/^using Darkfoto\.Engine;/using Darkraise.Imaging;/" "$TT/$f"
  # Converting `using Darkfoto.Engine;` can duplicate a `using Darkraise.Imaging;` the base move added.
  awk '!(/^using [A-Za-z.]+;\r?$/ && seen[$0]++)' "$TT/$f" > "$TT/$f.tmp" && mv "$TT/$f.tmp" "$TT/$f"
done
for f in $MOVED_TESTS; do git rm -q "tests/Darkfoto.Engine.Tests/$f"; done

A="$TT/assets/verification"
mkdir -p "$A/icc" "$A/corpus/dcp"
cp assets/verification/icc/*.icc assets/verification/icc/README.md "$A/icc/"
cp assets/verification/corpus/dcp/*.dcp "$A/corpus/dcp/"
```

Before running it, note the engine's discovery total: `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --list-tests | tail -3` (the `found N test(s)` line). Then run `bash build/migration/1c-move-tests.sh` from the darkfoto root.
Expected: no error; `ls C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/assets/verification/icc | wc -l` → 26; `rg -n "Darkfoto" C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests -g '*.cs'` lists only comments (for example in the copied `TestRecoveryRootInitializer.cs` and `ParallelismCap.cs`); the lower-case `darkfoto-` and upper-case `DARKFOTO_` strings stay by design (D-IM14).

- [ ] **Step 3: Add the project and its asset root**

Create `FW/tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <IsTestProject>true</IsTestProject>
    <OutputType>Exe</OutputType>
    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
    <TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>
    <!-- CA1707: xUnit's Method_Scenario_Result names; CA1861: literal arrays in assertions. -->
    <NoWarn>$(NoWarn);CA1707;CA1861</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <AssemblyAttribute Include="System.Runtime.Versioning.SupportedOSPlatform">
      <_Parameter1>windows</_Parameter1>
    </AssemblyAttribute>
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3" Version="1.0.0" />
    <PackageReference Include="Microsoft.Testing.Platform" Version="1.9.1" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="1.9.1" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkraise.Imaging/Darkraise.Imaging.csproj" />
    <ProjectReference Include="../Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj" />
  </ItemGroup>
</Project>
```

Create `FW/tests/Darkraise.Imaging.Tests/assets/verification/register.json`:

```json
{
  "schemaVersion": 1,
  "assets": [
    { "id": "tolerances", "kind": "table", "requirementIds": ["NFR-13"], "owningDoc": "14",
      "pathGlob": "tolerances.json", "storage": "git", "gate": "commit" },
    { "id": "corpus.dcp", "kind": "corpus", "requirementIds": ["FR-FILE-09"], "owningDoc": "10",
      "pathGlob": "corpus/dcp/*.dcp", "storage": "lfs", "gate": "nightly" }
  ]
}
```

Create `FW/tests/Darkraise.Imaging.Tests/assets/verification/tolerances.json`:

```json
{ "schemaVersion": 1, "rows": [] }
```

In `Darkraise Framework.slnx`, add after the `Darkraise.Imaging.Testing` line:

```xml
    <Project Path="tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj" />
```

- [ ] **Step 4: Build and run both sides**

Run, from the framework root: `dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo` (timeout 900 s), then `tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe` (timeout 900 s; the suite is small at this phase).
Expected: 0 warnings; `total: 204, failed: 0`. A moved file that fails to compile because it uses a core type is a sort error: move it back (restore it in darkfoto with `git checkout HEAD -- <path>`, delete the framework copy), and record it in the checkpoint report.

Run, from the darkfoto root: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s), then each engine shard one at a time (list with `--list-tests`; `Formats` alone).
Expected: `failed: 0` everywhere; the engine's `--list-tests` total is 204 lower than the figure noted before the script.

- [ ] **Step 5: Commit both repositories, framework first, then the formatting**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add .gitattributes "Darkraise Framework.slnx" tests/Darkraise.Imaging.Tests
git lfs ls-files | grep "corpus/dcp"
git commit -m "test(imaging): move the base's tests"
csharpier format tests/Darkraise.Imaging.Tests
git add tests/Darkraise.Imaging.Tests
git diff --cached --quiet || git commit -m "style(imaging): format the moved tests"
cd C:/Repositories/Personal/darkfoto
git add build/migration/1c-move-tests.sh tests/Darkfoto.Engine.Tests
git commit -m "test(engine): drop tests now in the framework" -- build/migration/1c-move-tests.sh tests/Darkfoto.Engine.Tests
```

Expected: `git lfs ls-files` lists the two `.dcp` files.

---

### Task 6: Guard the imaging assembly

**Files:**
- Test: `FW/tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs` (create)

**Interfaces:**
- Consumes: `Darkraise.Imaging`, `Darkraise.Imaging.Testing`.
- Produces: `ImagingAssemblyTests` (Contracts).

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Write the guards**

Create `tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs`:

```csharp
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Architecture;

// The rules that keep Darkraise.Imaging a framework assembly rather than a piece of darkfoto.
public sealed class ImagingAssemblyTests
{
    private static readonly Assembly Imaging = typeof(ImagingException).Assembly;

    // D-IM11: the two darkfoto grants exist only while darkfoto's core still compiles against the base.
    private static readonly string[] AllowedGrants =
    [
        "Darkfoto.Engine",
        "Darkfoto.Engine.Tests",
        "Darkraise.Imaging.Testing",
        "Darkraise.Imaging.Tests",
    ];

    // D-IM2: Windows system libraries only, never a third-party native library.
    private static readonly string[] AllowedNativeLibraries = ["dwrite", "kernel32", "ole32", "shlwapi"];

    // D-IM7
    [Fact]
    public void ReferencesOnlyDotNet()
    {
        var offenders = Imaging
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(name =>
                !(
                    name == "System"
                    || name.StartsWith("System.", StringComparison.Ordinal)
                    || name.StartsWith("Microsoft.Win32.", StringComparison.Ordinal)
                    || name == "netstandard"
                )
            );

        Assert.Empty(offenders);
    }

    [Fact]
    public void GrantsInternalsOnlyToTheAllowedAssemblies()
    {
        var grants = Imaging
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName)
            .Order(StringComparer.Ordinal);

        Assert.Equal(AllowedGrants, grants);
    }

    [Fact]
    public void CallsOnlyWindowsSystemLibraries()
    {
        const BindingFlags all =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance
            | BindingFlags.DeclaredOnly;
        var libraries = Imaging
            .GetTypes()
            .SelectMany(t => t.GetMethods(all))
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.Value)
            .OfType<string>()
            .Select(v => Path.GetFileNameWithoutExtension(v).ToUpperInvariant())
            .Distinct();

        Assert.All(
            libraries,
            library =>
                Assert.Contains(library, AllowedNativeLibraries.Select(l => l.ToUpperInvariant()))
        );
    }

    [Fact]
    public void EveryRegisteredAssetIsPresent()
    {
        var assets = VerificationAssets.Locate();
        var result = assets.Register.CheckCompleteness(assets.Root);

        Assert.True(result.Ok, string.Join(Environment.NewLine, result.Problems));
    }
}
```

- [ ] **Step 2: Run them**

From the framework root, run `dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo` (timeout 900 s) and `tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Architecture.ImagingAssemblyTests` (timeout 300 s).
Expected: `total: 4, failed: 0`.

- [ ] **Step 3: Prove each guard bites, then revert**

One at a time, rebuild and run the class after each temporary change, then undo it with `git checkout -- <file>`:
1. Add `<InternalsVisibleTo Include="Somebody.Else" />` to `src/Darkraise.Imaging/Darkraise.Imaging.csproj` → `GrantsInternalsOnlyToTheAllowedAssemblies` fails.
2. Add `<ProjectReference Include="../Darkraise/Darkraise.csproj" />` to `Darkraise.Imaging.csproj`, and append to `src/Darkraise.Imaging/AssemblyInfo.cs` the line `internal static class ReferenceProbe { internal static readonly Type Probe = typeof(Darkraise.PauseTokenSource); }` (an unused reference is dropped from metadata, so the probe must use a type) → `ReferencesOnlyDotNet` fails.
3. Create `src/Darkraise.Imaging/Memory/LibRawProbe.cs` with `namespace Darkraise.Imaging.Memory; internal static partial class LibRawProbe { [System.Runtime.InteropServices.LibraryImport("libraw")] internal static partial void Probe(); }` (the `LibraryImport` form darkfoto's code uses; its generated stub carries the `DllImport` the guard reads) → `CallsOnlyWindowsSystemLibraries` fails. Delete the file afterwards. The guard has nothing to find in the base today, which has no native calls; this probe is what shows it would see one, and phase 1d's core brings the real ones.
Expected: each variant fails its own fact; after the reverts (and deleting `LibRawProbe.cs`), `git status --short src/Darkraise.Imaging` is empty and the class passes again.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Tests/Architecture
git add tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs
git commit -m "test(imaging): guard references, grants and natives"
```

---

### Task 7: Add the imaging shard script and CI step

**Files:**
- Create: `FW/tools/test-imaging.sh`
- Modify: `FW/.github/workflows/ci.yml`, `FW/CLAUDE.md`

**Interfaces:**
- Consumes: `Darkraise.Imaging.Tests`.
- Produces: `tools/test-imaging.sh` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the script**

Create `tools/test-imaging.sh` (LF line endings; `.gitattributes` enforces them for `*.sh`):

```bash
#!/usr/bin/env bash
# Run Darkraise.Imaging.Tests the safe way: one namespace shard per run (the corpus shards need gigabytes,
# so they never share a process), each bounded by a timeout, leftover test processes from this run killed,
# the build server shut down afterwards. The suite uses Microsoft Testing Platform, which tools/test.sh
# (VSTest, testhost) does not drive.
#
#   tools/test-imaging.sh                                    every namespace, one at a time
#   tools/test-imaging.sh Darkraise.Imaging.Tests.Color      one namespace (exact; children are separate)
#   tools/test-imaging.sh --timeout 3600 --no-build ...      per-shard budget in seconds (default 1800)
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

TIMEOUT=1800; NOBUILD=""; SHARDS=()
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout) TIMEOUT="$2"; shift 2 ;;
    --no-build) NOBUILD=1; shift ;;
    -h|--help) sed -n '2,9p' "$0"; exit 0 ;;
    *) SHARDS+=("$1"); shift ;;
  esac
done

PROJ="$ROOT/tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj"
EXE="$ROOT/tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe"
START=$(date +%s)
LOG="$RUN_DIR/test-imaging-$(date +%Y%m%d-%H%M%S).log"

if [ -z "$NOBUILD" ]; then
  timeout 900 dotnet build "$PROJ" -c Release -v q -nologo >"$LOG" 2>&1 \
    || { grep -E "error [A-Z]+[0-9]+" "$LOG" | awk '!seen[$0]++' | head -50; build_server_shutdown; exit 1; }
fi

if [ ${#SHARDS[@]} -eq 0 ]; then
  mapfile -t SHARDS < <("$EXE" --list-tests 2>/dev/null \
    | sed -nE 's/^[[:space:]]+(Darkraise\.Imaging\.Tests\.[^ (]+)\.[^ .(]+\.[^ .(]+([ (].*)?$/\1/p' | sort -u)
fi

RC=0; TOTAL=0
for ns in "${SHARDS[@]}"; do
  OUT=$(timeout "$TIMEOUT" "$EXE" --filter-namespace "$ns" 2>&1); SHARD_RC=$?
  echo "$OUT" >>"$LOG"
  COUNT=$(echo "$OUT" | sed -nE 's/^[[:space:]]+total: ([0-9]+).*/\1/p' | tail -1)
  FAILED=$(echo "$OUT" | sed -nE 's/^[[:space:]]+failed: ([0-9]+).*/\1/p' | tail -1)
  printf '%-60s total %5s  failed %s\n' "$ns" "${COUNT:-?}" "${FAILED:-?}"
  [ $SHARD_RC -eq 124 ] && echo "  TIMED OUT after ${TIMEOUT}s"
  [ $SHARD_RC -ne 0 ] && { RC=1; echo "$OUT" | grep -E "^failed " | head -20; }
  TOTAL=$((TOTAL + ${COUNT:-0}))
done
echo "--- summary: $TOTAL tests in ${#SHARDS[@]} shards (log: $(winpath "$LOG"))"

kill_spawned_since 'Darkraise\.Imaging\.Tests' "$START"
build_server_shutdown
echo "exit $RC"
exit $RC
```

Run: `chmod +x tools/test-imaging.sh && bash tools/test-imaging.sh` (timeout 1800 s).
Expected: ten shard lines, `--- summary: 208 tests in 10 shards`, `exit 0`.

- [ ] **Step 2: Run the suite in CI and document the command**

In `.github/workflows/ci.yml`, give the checkout LFS:

```yaml
      - uses: actions/checkout@v4
        with:
          lfs: true
```

and add after the `Test` step:

```yaml
      # Microsoft Testing Platform, not VSTest: the suite is its own executable.
      - name: Imaging tests
        run: tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe
```

In `CLAUDE.md`, add under "Build Commands", after the `tools/test.sh` line:

```bash
tools/test-imaging.sh [namespace] [--no-build]  # Darkraise.Imaging.Tests (Microsoft Testing Platform), one namespace shard per process
```

- [ ] **Step 3: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add tools/test-imaging.sh .github/workflows/ci.yml CLAUDE.md
git commit -m "build(imaging): run the imaging suite by shard"
```

---

### Task 8: Move the harness tests into Darkfoto.Verification.Tests

**Files:**
- Create: `DF/tests/Darkfoto.Verification.Tests/Darkfoto.Verification.Tests.csproj`
- Move: `DF/tests/Darkfoto.Engine.Tests/Recovery/{CrashRecoveryTests,CrashInjectionAttribute}.cs` → `DF/tests/Darkfoto.Verification.Tests/Recovery/`; `DF/tests/Darkfoto.Engine.Tests/Verification/{AssemblyRefInspectorTests,BenchmarkHarnessTests,BenchmarkHarnessRowsTests,BenchmarkTargetsTests,SessionPlayerTests,SimdSpikeTests,TileBlendBenchRowTests}.cs` → `DF/tests/Darkfoto.Verification.Tests/`; `DF/tests/Darkfoto.Engine.Tests/Kernels/TileBlendTests.cs` (it tests the harness's own `TileBlend` reference kernel, not the engine) → `DF/tests/Darkfoto.Verification.Tests/Kernels/`
- Create: `DF/tests/Darkfoto.Verification.Tests/TestRecoveryRootInitializer.cs` (copy)
- Modify: `DF/darkfoto.sln`, `DF/.github/workflows/build-test.yml`

**Interfaces:**
- Consumes: NFR-18 by exact name (Task 1).
- Produces: `Darkfoto.Verification.Tests` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Move the files**

From the darkfoto root, in Git Bash:

```bash
V=tests/Darkfoto.Verification.Tests
mkdir -p $V/Recovery $V/Kernels
git mv tests/Darkfoto.Engine.Tests/Kernels/TileBlendTests.cs $V/Kernels/
git mv tests/Darkfoto.Engine.Tests/Recovery/CrashRecoveryTests.cs $V/Recovery/
git mv tests/Darkfoto.Engine.Tests/Recovery/CrashInjectionAttribute.cs $V/Recovery/
for f in AssemblyRefInspectorTests BenchmarkHarnessTests BenchmarkHarnessRowsTests BenchmarkTargetsTests SessionPlayerTests SimdSpikeTests TileBlendBenchRowTests; do git mv tests/Darkfoto.Engine.Tests/Verification/$f.cs $V/; done
cp tests/Darkfoto.Engine.Tests/TestRecoveryRootInitializer.cs $V/
find $V -name '*.cs' -print0 | xargs -0 sed -i 's/\bDarkfoto\.Engine\.Tests\.Verification\b/Darkfoto.Verification.Tests/g; s/\bDarkfoto\.Engine\.Tests\b/Darkfoto.Verification.Tests/g'
```

The copied initializer redirects `DARKFOTO_RECOVERY_ROOT` for this test process, as the engine tests' does, because `SessionPlayerTests` and the benchmark rows create engines.

- [ ] **Step 2: Add the project**

Create `tests/Darkfoto.Verification.Tests/Darkfoto.Verification.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IsTestProject>true</IsTestProject>
    <OutputType>Exe</OutputType>
    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkfoto.Engine/Darkfoto.Engine.csproj" />
    <ProjectReference Include="../Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj" />
  </ItemGroup>
</Project>
```

Run `dotnet sln darkfoto.sln add --solution-folder tests tests/Darkfoto.Verification.Tests/Darkfoto.Verification.Tests.csproj` (timeout 120 s).

In `.github/workflows/build-test.yml`, add after the `Native codec tests` step:

```yaml
      - name: Verification harness tests
        # CrashInjection runs in the nightly desktop job, as in the engine step above.
        run: dotnet test tests/Darkfoto.Verification.Tests -c Release --no-build -- --filter-not-trait "Category=CrashInjection"
```

- [ ] **Step 3: Build and test**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s), then `tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe --filter-not-trait "Category=CrashInjection"` (timeout 900 s), then `tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe --filter-trait "Category=CrashInjection"` (timeout 1800 s; it spawns `dfverify crashhost`, which the solution build produced).
Expected: `failed: 0` in both runs.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.Verification.Tests
pwsh build/verify-format.ps1
git add tests/Darkfoto.Verification.Tests tests/Darkfoto.Engine.Tests darkfoto.sln .github/workflows/build-test.yml
git commit -m "test(verification): give the harness its own tests" -- tests/Darkfoto.Verification.Tests tests/Darkfoto.Engine.Tests darkfoto.sln .github/workflows/build-test.yml
```

---

### Task 9: Phase 1c checkpoint

**Files:**
- Modify: `FW/docs/superpowers/registers/2026-10-05-imaging-programme.md` (through `scripts/register`)

**Interfaces:**
- Consumes: every earlier task.
- Produces: the recorded checkpoint.

**Items:** 1, 6

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Run every suite, one at a time, and count**

With free memory checked between runs (`pwsh -NoProfile -Command "(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory"`):
1. darkfoto, from its root: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s); every engine shard, `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-namespace <ns>` (list them with `--list-tests`; `Formats` alone; timeout 1800 s each); `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe` (timeout 1200 s); `tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe` without a filter (timeout 1800 s); `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe` (timeout 3600 s).
2. Framework, from its root: `bash tools/test-imaging.sh` (timeout 3600 s); `bash tools/test.sh --timeout 3600` in the background.
Expected: `failed: 0` everywhere.

Then the counts. Write the after-figures with the same discovery command as Task 1 Step 1, run on all three suites, into `counts-after.txt` beside `counts-before.txt`:

```bash
S=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-05-imaging-1c-move-base
{ C:/Repositories/Personal/darkfoto/tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --list-tests
  C:/Repositories/Personal/darkfoto/tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe --list-tests
  C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --list-tests
} | sed -nE 's/^[[:space:]]+((Darkfoto\.Engine|Darkfoto\.Verification|Darkraise\.Imaging)\.Tests(\.[A-Za-z0-9_]+)*)\.[^ .(]+\.[^ .(]+([ (].*)?$/\1/p' | sort | uniq -c > $S/counts-after.txt
awk '{s+=$1} END {print s}' $S/counts-after.txt
```

Expected: 2764 = 2761 − 2 (`BaseLayerTests`) + 1 (`ReferencesNamed`) + 4 (`ImagingAssemblyTests`). The report lists both files side by side; a moved shard's before-figure must equal the sum of its after-figures across the three suites.

- [ ] **Step 2: Run the gates and the GUI checks**

darkfoto, from its root: `pwsh build/verify-aot.ps1`, `pwsh build/verify-format.ps1`, `pwsh build/verify-deps.ps1`, `pwsh build/verify-licenses.ps1`, `pwsh build/verify-register.ps1`, `pwsh build/verify-startup-path.ps1`, `pwsh build/verify-tolerances.ps1` (timeout 1800 s each): all pass. GUI checks, each standalone: `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe <name>` for `raw-opens`, `raw-reopen`, `develop-mode`, `develop-detail`, `develop-crop`, `develop-preset`, `crop-and-rotate` and `layer-mask` (timeout 600 s each): all pass. Framework, from its root: `csharpier check src/Darkraise.Imaging tests/Darkraise.Imaging.Testing tests/Darkraise.Imaging.Tests` passes.

Then the timing check of spec §5.1, against the pre-move build:

```bash
cd C:/Repositories/Personal
git -C darkfoto worktree add ../darkfoto-baseline efe773ef
cd darkfoto-baseline && dotnet publish tests/Darkfoto.Benchmarks/Darkfoto.Benchmarks.csproj -c Release -r win-x64 -o publish/dfverify
```

(timeout 1800 s for the publish; `verify-aot.ps1` has already published this branch's `publish/dfverify`.) Run three alternating pairs, baseline first, each from its own repository root: `publish/dfverify/dfverify.exe bench develop.scrub develop.scrub.detail` in `C:/Repositories/Personal/darkfoto-baseline`, then the same in `C:/Repositories/Personal/darkfoto` (timeout 1800 s each). Record each run's P99 for both rows. Expected: for each row, this branch's median P99 is at most 1.05 × the baseline's median P99. If a row is slower, stop and report both medians and all six runs; tune nothing. Afterwards `git -C C:/Repositories/Personal/darkfoto worktree remove ../darkfoto-baseline --force`.

- [ ] **Step 3: Confirm the modder still builds and passes**

From `C:/Repositories/Personal/darkraise-modder`: `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug -v q -nologo` (timeout 900 s) → 0 errors; `pwsh -NoProfile -File scripts/run-regression.ps1` (timeout 1800 s) → no FAIL outside the five-suite baseline of spec §10.

- [ ] **Step 4: Record the checkpoint**

From the framework root:

```bash
R=C:/Users/Darkraise/.claude-alt/plugins/cache/darkraise/dr-superpowers/1.23.0/scripts/register
F=docs/superpowers/registers/2026-10-05-imaging-programme.md
D=$(git -C C:/Repositories/Personal/darkfoto rev-parse --short HEAD)
W=$(git rev-parse --short HEAD)
bash $R set $F 6 done --note "ImagingAssemblyTests.CallsOnlyWindowsSystemLibraries, framework $W (retargeted from Darkfoto.Engine to Darkraise.Imaging)"
bash $R set $F 1 planned --note "phases 1a, 1b done; phase 1c at darkfoto $D, framework $W; 1d follows"
bash $R check $F
```

Then `dotnet build-server shutdown` in both repositories, and confirm no process this plan started is running. Tell the owner, in the checkpoint report, that merging needs the framework first (darkfoto's CI now checks out framework `master`), and that the framework branch now carries Git LFS objects its remote must accept.

- [ ] **Step 5: Commit the register**

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/registers/2026-10-05-imaging-programme.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record phase 1c"
```
