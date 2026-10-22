# Imaging Phase 1d — Move the Core Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move the rest of darkfoto's engine, its tests and their assets into `Darkraise.Imaging`, delete `Darkfoto.Engine`, and leave darkfoto building on the framework with nothing it can see changed.

**Architecture:** Phase 1d of the imaging engine move (spec §3.4 to §3.7, amended by §9 and §10). The framework side lands first and stands alone: the core is copied into `src/Darkraise.Imaging` (Task 1), the imaging assets into the test project's asset root (Task 2), and the remaining engine tests plus the two core-dependent support types into the test projects (Task 3), so the full suite runs in the framework while darkfoto still builds its own copy. Task 4 then deletes `Darkfoto.Engine` and its tests from darkfoto, rewrites darkfoto's references, and withdraws D-IM11's grants; Task 5 trims darkfoto's assets to what it still reads. A D23 gate (Task 6) and the release record (Task 7) close the phase.

**Tech Stack:** C# 13 / .NET 10, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT, Git LFS, csharpier 1.2.6 (width 100 in darkfoto, 130 in the framework), Git Bash, PowerShell 7.

**Spec:** `docs/superpowers/specs/2026-10-05-imaging-engine-design.md` (D-IM1 to D-IM14, §9 and §10). Read §3.4 to §3.7, §5, §7, §9 and §10 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — no task is heavy (the highest total is 4); every task is self-implemented.

**Plan review:** 2026-10-05 — dr-superpowers:judge-opus — executability 13 / coherence 16 / coverage 15 / assumptions 14 (round 1)

## Global Constraints

- **Two repositories, one in-place branch each.** darkfoto: `C:/Repositories/Personal/darkfoto`, a new branch `build/imaging-1d` cut from `main` once the owner has merged phase 1c, otherwise from `build/imaging-1c`. Framework: `C:/Repositories/Personal/darkraise-framework`, `feat/imaging-engine` (in place, never a worktree). Commit with `git -C <repo>`; new files under the framework's git-ignored `docs/superpowers/` need `git add -f`.
- **darkfoto's index holds 20 staged deletions under `.claude/agents/`** that predate this plan. Never commit them: stage only the paths a task names and commit with `git commit -m "…" -- <paths>`.
- **No darkfoto feature work runs while this plan is open** (spec §6, the 1c window): the scripts copy darkfoto's engine as it stands.
- **darkfoto does not build between Task 1 and Task 4.** darkfoto builds against the framework's working tree, and once Task 1 copies the core there, darkfoto's app files that import both `Darkfoto.Engine` and `Darkraise.Imaging` see two `EngineRuntime`s (`CS0104`). Tasks 1 to 3 therefore verify on the framework side only; Task 4 deletes darkfoto's copy and restores its build. The modder references no imaging project and is unaffected.
- **Behaviour is unchanged** (spec §4). `PreMoveDfpTests` must stay green throughout: the moved engine writes every `.dfp` byte for byte as the pre-move build did.
- **Strings stay** (D-IM14): `DARKFOTO_*` variables, `darkfoto-scratch-`, `%LOCALAPPDATA%\darkfoto\recovery`, `darkfoto-worker-`, `application/x-darkfoto`, and the `darkfoto-*` temp prefixes in tests move unchanged. The `.dfp` format, its `Dfp*` types and schema numbers do not change (D-IM6).
- `Darkraise.Imaging` references only .NET (D-IM7), calls only Windows system DLLs (D-IM2), and after Task 4 grants internals only to `Darkraise.Imaging.Tests` and `Darkraise.Imaging.Testing` (D-IM11).
- **D-IM10:** a framework move commit holds copies, namespace edits, the removals Task 3 names and the project-file edits the move needs; the csharpier pass (framework width 130) is its own commit straight after. darkfoto's rewrite commits format their own edits with darkfoto's csharpier (width 100) in the same commit.
- Native AOT stays warning-free: darkfoto's `pwsh build/verify-aot.ps1` passes at the checkpoint (NFR-12).
- darktable is GPL-3.0 and is not read.
- Scripts run from Git Bash, from the darkfoto root. Every `find … | xargs` excludes `bin` and `obj`.
- Build and test commands (Release; 8 GB machine, one suite at a time; explicit timeouts; no watch modes):
  - darkfoto: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s); ignore warnings under `darkraise-framework` paths other than the three imaging projects, which must have none.
  - Framework imaging: `bash tools/test-imaging.sh [namespace…]` (timeout 3600 s for the whole suite; the `Formats` shard needs about 3.4 GB); build alone with `dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo` (timeout 1200 s).
  - darkfoto suites: `Darkfoto.Engine.Native.Tests.exe`, `Darkfoto.Verification.Tests.exe`, `Darkfoto.App.Tests.exe` under each project's `bin/Release/<tfm>/`.
  - **Mixing filter kinds ANDs them and can run zero tests with a green summary.** Read the `total:` line.
  - After any build or test session: `dotnet build-server shutdown` in each repository; confirm no `testhost`, `Darkfoto.*.Tests`, `Darkraise.Imaging.Tests` or `Darkfoto.GuiVerify` process you started is still running.
- Comments: none unless the WHY is non-obvious; never reference a task or this plan. Decision ids and spec sections may appear.
- Commit after every task, conventional messages, subject ≤ 50 characters, imperative, no period. Nothing is pushed or merged; the owner does both, framework first.

## Contracts

`DF` = `C:/Repositories/Personal/darkfoto`, `FW` = `C:/Repositories/Personal/darkraise-framework`.

- **The core:** every tracked file in `DF/src/Darkfoto.Engine` except `Darkfoto.Engine.csproj`, as phase 1c left it. Its root-namespace types are `EngineInfo`, `EngineOptions`, `EngineRuntime`, `GpuMode`, `HistoryChangedEventArgs`, `HistoryEntryId`, `HistoryEntryInfo`, `HistoryEntryKind`, `HistoryGroupScope`, `HistoryLog`, `HistoryRecord`, `HistorySnapshot`, `IHistoryRecorder`, `RecoveryCandidate`, `RecoveryCandidateId`, `RecoveryManager`, `RecoveryOptions`, `StorageHealthChangedEventArgs`, `StorageHealthKind`, `TileDeltaBundle`, `UndoSpillStore`.
- **Renames** (D-IM6): `Darkfoto.Engine` → `Darkraise.Imaging` and `Darkfoto.Engine.X` → `Darkraise.Imaging.X` everywhere, except the darkfoto project namespaces `Darkfoto.Engine.Native` and `Darkfoto.Engine.Gpu`, which keep their names. `Darkfoto.Engine.Tests` → `Darkraise.Imaging.Tests`. No type is renamed in this phase (`DarkfotoEngineException` became `ImagingException` in 1c).
- **`Darkraise.Imaging.Testing`** gains `ReferenceDocumentFactory.cs` (with `ReferenceDocumentKind`) and `RenderProbe.cs`, and a `ProjectReference` to `Darkraise.Imaging` (Task 3).
- **Framework asset root** `FW/tests/Darkraise.Imaging.Tests/assets/verification/` after Task 2: `golden/`, `develop/`, `effects/`, `paint/`, `shapes/`, `raw-fixtures/`, `icc/`, `corpus/{dcp,format-roundtrip,psd,malformed,dfp-premove}/`, darkfoto's `tolerances.json` (all 63 rows), a `register.json` holding darkfoto's entries except `benchmark-targets`, `corpus.raw`, `session.undo-200-steps` and `session.crash-save-recover`, and `shared-assets.sha256`.
- **darkfoto asset root** `DF/assets/verification/` after Task 5: `golden/blend-modes/inputs/`, `raw-fixtures/`, `corpus/{dcp,raw}/`, `sessions/`, `targets/`, a `tolerances.json` with no rows, a `register.json` holding `tolerances`, `benchmark-targets`, `corpus.raw`, `corpus.dcp`, `session.undo-200-steps`, `session.crash-save-recover` and a new `golden.blend-mode-inputs`, and `shared-assets.sha256`.
- **`shared-assets.sha256`** (both roots, identical): `sha256sum` format, one line per asset both repositories hold, paths relative to the asset root:
  `golden/blend-modes/inputs/backdrop.png`, `golden/blend-modes/inputs/source.png`, `corpus/dcp/sony-ilce6400-adobe-standard-no-tables.dcp`, `corpus/dcp/sony-ilce6400-adobe-standard.dcp`, `raw-fixtures/sony-ilce6400.camera.txt`. **`SharedAssetsTests.SharedAssets_MatchTheirRecordedHashes`** checks it, in `FW/tests/Darkraise.Imaging.Tests/Verification/` (Task 2) and `DF/tests/Darkfoto.Verification.Tests/` (Task 5).
- **`StarterPresetTests`** (`DF/tests/Darkfoto.App.Tests/Develop/StarterPresetTests.cs`, Task 4): the two facts that check darkfoto's shipped `assets/presets/develop` pack. **`RawProbeTests`** (`DF/tests/Darkfoto.Engine.Native.Tests/RawProbeTests.cs`, Task 4): the five probe facts that read the real Sony frame. Both moved out of the engine tests, whose framework copies drop them (Task 3).
- **`ToleranceGateTests.NoToleranceIsLoosenedWithoutANewDecision`** (`FW/tests/Darkraise.Imaging.Tests/Verification/ToleranceGateTests.cs`, Task 6): D23 in the framework.
- **Scripts** (darkfoto `build/migration/`): `1d-move-core.sh` (Task 1), `1d-move-tests.sh` (Task 3), `1d-point-darkfoto.sh` (Task 4). Task 7 deletes the whole folder.

## Assumptions (evidence)

- **The phase was dry-run on 2026-10-05** in throwaway worktrees, on top of the dry-run end states of phases 1b and 1c, with the scripts below: the framework's `Darkraise.Imaging.Tests` built with zero warnings after one fix (a qualified name csharpier had wrapped across lines, `DevelopParametersTests.cs:292`, which `1d-move-tests.sh`'s multi-line rewrite now covers); darkfoto's app, app tests, native tests, verification tests and Gpu placeholder built against it; the full imaging suite ran shard by shard with the assets of Task 2 in place, and its only failures were seven facts that read darkfoto-only assets: two starter-preset facts that read `assets/presets/develop`, and five `RawProbeTests` facts that read the real Sony frame, which stays in darkfoto (D-IM8). Task 3 removes them from the framework copy; Task 4 re-homes them in darkfoto's app and native tests, where those assets are.
- **Assets darkfoto still reads after the move** (`rg` over `src/Darkfoto.App`, `src/Darkfoto.Engine.Native`, `tests/Darkfoto.App.Tests`, `Darkfoto.GuiVerify`, `Darkfoto.Benchmarks`, `Darkfoto.Verification.Core`, `Darkfoto.Verification.Tests`, `Darkfoto.Engine.Native.Tests`, 2026-10-05): `corpus/raw`, `corpus/dcp` (app tests, benchmarks), `golden/blend-modes/inputs/source.png` (app tests' stock image, written by `dfverify gen-golden-inputs`), `raw-fixtures/sony-ilce6400.camera.txt` (`RawCameraFixtureTests`), `targets/benchmarks.json`, `sessions/*`, and `assets/presets/develop` (outside the verification tree, untouched). The three shared sets are duplicated, hash-checked on both sides (spec §3.4).
- **Tolerance rows are read only by engine tests** (`rg` of every row id outside `Darkfoto.Engine.Tests`, 2026-10-05), so all 63 rows move and darkfoto's file keeps its schema with an empty `rows` array, which `ToleranceTable.Load` accepts (the 1c framework file is the same shape and loads).
- The SHA-256 values in Task 2 were computed from darkfoto's working tree on 2026-10-05 (`sha256sum`, LFS objects smudged). The framework checks the camera fixture out byte for byte only if Git leaves its line endings alone, hence Task 2's `-text` rule: this machine converts LF to CRLF on checkout in the framework (`git add` warnings, 2026-10-05).
- Nothing in darkfoto or the framework matches on the string `Darkfoto.Engine` except messages and doc comments, which the rename rewrites: `EngineBuildGuard.cs:23,37` (spec §3.4 asks for exactly that), `DfverifyProgram.cs:42`, and `<see cref>`s in `Darkfoto.App` and `Darkfoto.GuiVerify` (`rg`, 2026-10-05). One assertion matches on it as an assembly name: phase 1c's `AssemblyRefInspectorTests` (`r == "Darkfoto.Engine"`, and `ReferencesNamed`'s expected list), which the rewrite turns into `Darkraise.Imaging`; that holds because `Darkfoto.Verification.Tests` uses engine types and so references `Darkraise.Imaging` in its metadata. Task 4 Step 5 runs it.
- Only `SeparationGuardTests` of the remaining engine tests depends on `Darkfoto.Engine` existing as an assembly; it is not moved (D-IM7's `ImagingAssemblyTests` replaces it, spec §3.4), and `build/verify-deps.ps1` goes with it.
- darkfoto's `CHANGELOG.md` says internal moves earn no version and ride along with the next one (`CHANGELOG.md:5-7`), while spec §3.5 names this step `v0.37`; spec §10 resolves it: the move is recorded under `Unreleased`, and the owner cuts the version.
- The framework's `publish.yml` packs an explicit list (`publish.yml:92-97`); Task 7 adds `Darkraise.Imaging` to it, which is what makes D-IM9's "packable" real.
- **The release train** (`docs/implementation-plan.md` §2a) gains its row when the owner cuts the version (spec §10.13); this plan records the move in `CHANGELOG.md` only.
- The modder regression baseline is the five suites recorded in spec §10.

- **Borderline review score, decided:** executability scored 13 in review round 1; every finding behind it (a failing `git add`, missing commands, missing count baselines, an unproven gate) is fixed in place, and the rewritten gate and tests were compiled and run in the dry worktrees, so no second round was spent.

## Task index

1. Copy the core into Darkraise.Imaging
2. Move the imaging assets into the framework
3. Move the engine tests into the framework
4. Point darkfoto at the moved engine
5. Trim darkfoto's assets to what it reads
6. Gate tolerance loosening in the framework
7. Record the move
8. Phase 1d checkpoint

---

### Task 1: Copy the core into Darkraise.Imaging

**Files:**
- Create: `DF/build/migration/1d-move-core.sh`
- Create: `FW/src/Darkraise.Imaging/{Adjustments,Compositing,Develop,Documents,Effects,Formats,History,Interop,Ops,Recovery,Selections,Text,Transforms,Vector,Viewports}/…` and `FW/src/Darkraise.Imaging/{EngineInfo,EngineOptions,EngineRuntime}.cs` (copied and renamed)

**Interfaces:**
- Consumes: the core (Contracts).
- Produces: the whole engine in `Darkraise.Imaging`.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Cut the branches and record the starting counts**

Phase 1c's last darkfoto commit is `test(verification): give the harness its own tests`. If `git -C C:/Repositories/Personal/darkfoto log --oneline main -5` shows it, the base is `main`; otherwise use `build/imaging-1c`:

```bash
git -C C:/Repositories/Personal/darkfoto switch -c build/imaging-1d main   # or: ... build/imaging-1d build/imaging-1c
git -C C:/Repositories/Personal/darkraise-framework switch feat/imaging-engine
```

Confirm `C:/Repositories/Personal/darkraise-framework/src/Darkraise.Imaging/Darkraise.Imaging.csproj` exists. Then, while darkfoto still builds (it stops building at Step 2 until Task 4), record per-namespace discovery counts for every suite the move touches, from the darkfoto root:

```bash
W=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-05-imaging-1d-move-core
mkdir -p $W
dotnet build darkfoto.sln -c Release -v q -nologo
dotnet build C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo
{ tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --list-tests
  tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe --list-tests
  tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe --list-tests
  tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --list-tests
  C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --list-tests
} | sed -nE 's/^[[:space:]]+((Darkfoto\.Engine|Darkfoto\.Engine\.Native|Darkfoto\.Verification|Darkfoto\.App|Darkraise\.Imaging)\.Tests(\.[A-Za-z0-9_]+)*)\.[^ .(]+\.[^ .(]+([ (].*)?$/\1/p' | sort | uniq -c > $W/counts-before.txt
cat $W/counts-before.txt
```

Expected: the `Darkfoto.Engine.Tests*`, `Darkfoto.Verification.Tests*` and `Darkraise.Imaging.Tests*` lines sum to 2764, phase 1c's checkpoint total.

- [ ] **Step 2: Write the script and run it**

Create `build/migration/1d-move-core.sh`:

```bash
#!/usr/bin/env bash
# Phase 1d of the imaging engine move: copy darkfoto's engine core into darkraise-framework's
# src/Darkraise.Imaging, renamed. darkfoto keeps its copy until 1d-point-darkfoto.sh deletes it.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
FW=${FW:-C:/Repositories/Personal/darkraise-framework}
I="$FW/src/Darkraise.Imaging"
git ls-files src/Darkfoto.Engine | grep -v '\.csproj$' | while read -r f; do
  rel=${f#src/Darkfoto.Engine/}
  mkdir -p "$I/$(dirname "$rel")"
  cp "$f" "$I/$rel"
  sed -i 's/\bDarkfoto\.Engine\b/Darkraise.Imaging/g' "$I/$rel"
done
# AssemblyInfo.cs already declares the platform; EngineInfo.cs declared it for the old assembly.
sed -i '/^\[assembly: SupportedOSPlatform("windows")\]$/d; /^using System\.Runtime\.Versioning;$/d' "$I/EngineInfo.cs"
```

Run: `bash build/migration/1d-move-core.sh` from the darkfoto root.
Expected: no output; `rg -n "Darkfoto" C:/Repositories/Personal/darkraise-framework/src/Darkraise.Imaging -g '*.cs'` lists only `darkfoto` string literals, the `DARKFOTO_*` variables and comments (D-IM14), never a `Darkfoto.Engine` namespace.

- [ ] **Step 3: Build the engine alone**

Run, from the framework root: `dotnet build src/Darkraise.Imaging/Darkraise.Imaging.csproj -c Release -v q -nologo` (timeout 900 s).
Expected: `Build succeeded`, 0 warnings, 0 errors. Then `dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo` and `bash tools/test-imaging.sh --no-build Darkraise.Imaging.Tests.Architecture` → `failed 0` (the guards hold with the core inside).

- [ ] **Step 4: Commit the move, then its formatting**

```bash
cd C:/Repositories/Personal/darkfoto
git add build/migration/1d-move-core.sh
git commit -m "build: add the 1d core copy script" -- build/migration/1d-move-core.sh
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging
git commit -m "feat(imaging): add the engine core"
csharpier format src/Darkraise.Imaging
git add src/Darkraise.Imaging
git diff --cached --quiet || git commit -m "style(imaging): format the moved core"
```

---

### Task 2: Move the imaging assets into the framework

**Files:**
- Create: `FW/tests/Darkraise.Imaging.Tests/assets/verification/{golden,develop,effects,paint,shapes,raw-fixtures}/…`, `…/corpus/{format-roundtrip,psd,malformed,dfp-premove}/…`, `…/shared-assets.sha256`
- Modify: `FW/tests/Darkraise.Imaging.Tests/assets/verification/{register.json,tolerances.json}`, `FW/.gitattributes`
- Test: `FW/tests/Darkraise.Imaging.Tests/Verification/SharedAssetsTests.cs` (create)

**Interfaces:**
- Consumes: none.
- Produces: the framework asset root and `shared-assets.sha256` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Imaging.Tests/Verification/SharedAssetsTests.cs`:

```csharp
using System.Security.Cryptography;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

// darkfoto keeps its own copies of a few assets these tests also read (spec §3.4). Both repositories
// record the same hashes, so a regeneration on one side fails here until the other side follows.
public sealed class SharedAssetsTests
{
    [Fact]
    public void SharedAssets_MatchTheirRecordedHashes()
    {
        string root = VerificationAssets.Locate().Root;
        var lines = File.ReadAllLines(Path.Combine(root, "shared-assets.sha256"))
            .Where(l => l.Length > 0)
            .ToList();
        Assert.Equal(5, lines.Count);
        foreach (string line in lines)
        {
            string recorded = line[..64];
            string relative = line[66..];
            string actual = Convert.ToHexStringLower(
                SHA256.HashData(File.ReadAllBytes(Path.Combine(root, relative)))
            );
            Assert.True(
                recorded == actual,
                $"{relative} changed: recorded {recorded}, now {actual}. Update the copy and "
                    + "shared-assets.sha256 in both darkfoto and darkraise-framework."
            );
        }
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Verification` (timeout 900 s).
Expected: one failure, `FileNotFoundException` for `shared-assets.sha256`.

- [ ] **Step 3: Keep the binary fixtures byte-exact**

Append to `FW/.gitattributes`, after the imaging block phase 1c added:

```gitattributes
tests/Darkraise.Imaging.Tests/assets/verification/raw-fixtures/** -text
```

- [ ] **Step 4: Copy the assets and write the tables**

From the darkfoto root, in Git Bash:

```bash
set -euo pipefail
A=assets/verification
FA=C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/assets/verification
for d in golden develop effects paint shapes raw-fixtures corpus/format-roundtrip corpus/psd corpus/malformed corpus/dfp-premove; do
  mkdir -p "$FA/$(dirname "$d")"; cp -r "$A/$d" "$FA/$d"
done
cp "$A/tolerances.json" "$FA/tolerances.json"
cd "$FA"
sha256sum golden/blend-modes/inputs/backdrop.png golden/blend-modes/inputs/source.png corpus/dcp/sony-ilce6400-adobe-standard-no-tables.dcp corpus/dcp/sony-ilce6400-adobe-standard.dcp raw-fixtures/sony-ilce6400.camera.txt | sed 's/ \*/  /' > shared-assets.sha256
cat shared-assets.sha256
```

Expected `shared-assets.sha256` (if a value differs, a fixture changed since planning; stop and report it):

```text
e40aced09ce867d51a4ee4160bca2c5d5b476ba8b1fa5707244a3536adb3c832  golden/blend-modes/inputs/backdrop.png
9bb3e2db6fc1e7d39a0f85ca8c51df7b51672d3423d4fdb342f704c2caebf4ae  golden/blend-modes/inputs/source.png
6696c0fd11f9271535dde578aa554e63284e84bbc11e12d03228c88d84e8b458  corpus/dcp/sony-ilce6400-adobe-standard-no-tables.dcp
9d5f0bef5a089823f3da8c38c64fe284ad4635796222315922b7415c46049001  corpus/dcp/sony-ilce6400-adobe-standard.dcp
74cb11b9fbf6efe132ec9aae875df7c1187f4e661b7a85691818cead747c1e6b  raw-fixtures/sony-ilce6400.camera.txt
```

Write the framework register from darkfoto's, in PowerShell from the darkfoto root:

```powershell
$fa = "C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/assets/verification"
$register = Get-Content assets/verification/register.json -Raw | ConvertFrom-Json
$register.assets = @($register.assets | Where-Object { $_.id -notin @('benchmark-targets', 'corpus.raw', 'session.undo-200-steps', 'session.crash-save-recover') })
$register | ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8NoBOM "$fa/register.json"
($register.assets | ForEach-Object id) -join ', '
```

Expected: 17 ids — `tolerances`, `corpus.format-roundtrip`, `corpus.psd`, `corpus.psb`, `corpus.dcp`, `corpus.malformed-dcp`, `corpus.malformed`, `corpus.dfp-premove`, `golden.blend-modes`, `golden.compositing`, `golden.curves`, `golden.text`, `xfrm.resample-corpus`, `golden.paint`, `shapes.goldens`, `effects.goldens`, `develop.goldens`.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Verification Darkraise.Imaging.Tests.Architecture` (timeout 900 s).
Expected: `failed 0` in both shards (`EveryRegisteredAssetIsPresent` now checks all 17 entries).

- [ ] **Step 6: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add .gitattributes tests/Darkraise.Imaging.Tests/assets tests/Darkraise.Imaging.Tests/Verification/SharedAssetsTests.cs
git lfs ls-files | grep -c "Darkraise.Imaging.Tests/assets/verification/corpus/"
git commit -m "test(imaging): move the imaging assets"
```

Expected: the LFS count covers the PSD corpus, `format-roundtrip`, `dcp` and `dfp-premove` files (about 25); `corpus/malformed` and `dfp-premove/README.md` stay out of LFS.

---

### Task 3: Move the engine tests into the framework

**Files:**
- Create: `DF/build/migration/1d-move-tests.sh`
- Create: `FW/tests/Darkraise.Imaging.Tests/…` (every engine test file phase 1c left in darkfoto, except `SeparationGuardTests.cs` and files 1c already copied)
- Create: `FW/tests/Darkraise.Imaging.Testing/{ReferenceDocumentFactory,RenderProbe}.cs`
- Modify: `FW/tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj`
- Modify: `FW/tests/Darkraise.Imaging.Tests/Develop/{DevelopPresetSeedTests,DevelopPresetTests}.cs` and `FW/tests/Darkraise.Imaging.Tests/Formats/RawProbeTests.cs` (remove the facts that read darkfoto-only assets)

**Interfaces:**
- Consumes: the whole engine in `Darkraise.Imaging` (Task 1), the framework asset root (Task 2).
- Produces: the complete imaging suite in the framework.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the script and run it**

Create `build/migration/1d-move-tests.sh`:

```bash
#!/usr/bin/env bash
# Phase 1d of the imaging engine move: copy the rest of darkfoto's engine tests, and the two support
# types that use the core, into darkraise-framework. darkfoto keeps its copies until 1d-point-darkfoto.sh.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
FW=${FW:-C:/Repositories/Personal/darkraise-framework}
TT="$FW/tests/Darkraise.Imaging.Tests"
TS="$FW/tests/Darkraise.Imaging.Testing"
dedupe_usings() { awk '!(/^using [A-Za-z.]+;\r?$/ && seen[$0]++)' "$1" > "$1.tmp"; if cmp -s "$1" "$1.tmp"; then rm "$1.tmp"; else mv "$1.tmp" "$1"; fi; }

# Phase 1c already copied the shared helpers; SeparationGuardTests guarded an assembly that is going away.
git ls-files tests/Darkfoto.Engine.Tests | grep '\.cs$' | grep -v '/SeparationGuardTests\.cs$' | while read -r f; do
  rel=${f#tests/Darkfoto.Engine.Tests/}
  [ -e "$TT/$rel" ] && continue
  mkdir -p "$TT/$(dirname "$rel")"
  cp "$f" "$TT/$rel"
  sed -i -E 's/\bDarkfoto\.Engine\.Tests\b/Darkraise.Imaging.Tests/g; s/\bDarkfoto\.Engine\b/Darkraise.Imaging/g; s/^using Darkfoto\.Verification;/using Darkraise.Imaging.Testing;/; s/\bDarkfoto\.Verification\./Darkraise.Imaging.Testing./g' "$TT/$rel"
  # csharpier wraps long qualified names across lines, out of reach of the line-based pass above.
  perl -0pi -e 's/\bDarkfoto(\s*\.\s*)Engine\b/Darkraise${1}Imaging/g' "$TT/$rel"
  dedupe_usings "$TT/$rel"
done

for f in ReferenceDocumentFactory.cs RenderProbe.cs; do
  cp "tests/Darkfoto.Verification.Core/$f" "$TS/$f"
  sed -i 's/^namespace Darkfoto\.Verification;/namespace Darkraise.Imaging.Testing;/; s/\bDarkfoto\.Engine\b/Darkraise.Imaging/g' "$TS/$f"
done
```

Run: `bash build/migration/1d-move-tests.sh` from the darkfoto root.
Expected: no output; `rg -n "Darkfoto\.(Engine|Verification)" C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Testing -g '*.cs'` finds nothing.

- [ ] **Step 2: Give the testing library the engine, and leave darkfoto-only assets to darkfoto**

In `FW/tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj`, add before `</Project>`:

```xml
  <ItemGroup>
    <ProjectReference Include="../../src/Darkraise.Imaging/Darkraise.Imaging.csproj" />
  </ItemGroup>
```

In `FW/tests/Darkraise.Imaging.Tests/Develop/DevelopPresetSeedTests.cs`, delete the fact `TheShippedStarterPack_LoadsWithNothingSkipped` and the private helper `StarterPackDir` below it. In `FW/tests/Darkraise.Imaging.Tests/Develop/DevelopPresetTests.cs`, delete the fact `TheShippedStarters_CarryNeitherNewGroup`. Both read darkfoto's shipped `assets/presets/develop`, which is app content; Task 4 re-homes them in darkfoto.

In `FW/tests/Darkraise.Imaging.Tests/Formats/RawProbeTests.cs`, delete the five facts that read the real Sony frame, which stays in darkfoto with LibRaw (D-IM8): `TheCorpusRaw_ProbesAsCameraRaw_NeedingDevelop`, `OpenAsync_OnRaw_DivertsToDevelop`, `TheCorpusRaw_UnderAnyRawExtension_IsStillCameraRaw`, `TheCorpusRaw_RenamedToTif_IsTreatedAsATiff` and `PlacingARaw_ReportsItRatherThanDecodingItAsTiff`, and the two helpers only they use, `CorpusRaw` and `CopyAs`. The three synthetic-TIFF facts stay. In the class's header comment, delete the sentence beginning `register.json's own acceptance wording for this corpus` (and the sentence after it), which describe the corpus facts. Task 4 re-homes the five in darkfoto's native tests.

- [ ] **Step 3: Build and run the whole suite**

Run, from the framework root: `dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo` (timeout 1200 s).
Expected: `Build succeeded`, 0 warnings. A `CS0103`/`CS0246` naming `Darkfoto` is a qualified form the passes missed; rewrite it to `Darkraise.Imaging` and rebuild.

Run: `bash tools/test-imaging.sh --no-build --timeout 2400` (timeout 5400 s).
Expected: every shard `failed 0`, including `Formats` (`PreMoveDfpTests` 5 of 5: the framework's engine writes the pre-move bytes).

Then compare shard by shard with Task 1's `counts-before.txt`: for every namespace `X`, the framework's `--list-tests` count for `Darkraise.Imaging.Tests.X` must equal the before-count of `Darkraise.Imaging.Tests.X` plus that of `Darkfoto.Engine.Tests.X`, except: the root namespace loses 2 (`SeparationGuardTests` is not moved), `Develop` loses 2 and `Formats` loses 5 (the facts Step 2 removed), and `Verification` gains 1 (`SharedAssetsTests`, Task 2). Write the framework's counts with the Step 1 pipeline to `C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-05-imaging-1d-move-core/counts-framework.txt` and show the comparison in the report; any other difference is a test lost or duplicated in the move, so stop and report it.

- [ ] **Step 4: Commit the move, then its formatting**

```bash
cd C:/Repositories/Personal/darkfoto
git add build/migration/1d-move-tests.sh
git commit -m "build: add the 1d test copy script" -- build/migration/1d-move-tests.sh
cd C:/Repositories/Personal/darkraise-framework
git add tests/Darkraise.Imaging.Tests tests/Darkraise.Imaging.Testing
git commit -m "test(imaging): move the engine tests"
csharpier format tests/Darkraise.Imaging.Tests tests/Darkraise.Imaging.Testing
git add tests/Darkraise.Imaging.Tests tests/Darkraise.Imaging.Testing
git diff --cached --quiet || git commit -m "style(imaging): format the moved tests"
```

---

### Task 4: Point darkfoto at the moved engine

**Files:**
- Create: `DF/build/migration/1d-point-darkfoto.sh`
- Delete: `DF/src/Darkfoto.Engine/`, `DF/tests/Darkfoto.Engine.Tests/`, `DF/tests/Darkfoto.Verification.Core/{ReferenceDocumentFactory,RenderProbe}.cs`, `DF/build/verify-deps.ps1`
- Modify: darkfoto `.cs` and `.csproj` files (written by the script), `DF/darkfoto.sln`, `DF/.github/workflows/build-test.yml`
- Create: `DF/tests/Darkfoto.App.Tests/Develop/StarterPresetTests.cs`, `DF/tests/Darkfoto.Engine.Native.Tests/RawProbeTests.cs`
- Modify: `FW/src/Darkraise.Imaging/Darkraise.Imaging.csproj`, `FW/tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs`

**Interfaces:**
- Consumes: the complete engine and suite in the framework (Tasks 1 and 3).
- Produces: darkfoto on `Darkraise.Imaging`; D-IM11's grants withdrawn.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Withdraw the temporary grants (the failing test)**

In `FW/tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs`, make the grant list and its comment:

```csharp
    // D-IM11: internals reach the imaging test projects and nothing else.
    private static readonly string[] AllowedGrants =
    [
        "Darkraise.Imaging.Testing",
        "Darkraise.Imaging.Tests",
    ];
```

Run, from the framework root: `dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo` (timeout 1200 s) and `bash tools/test-imaging.sh --no-build Darkraise.Imaging.Tests.Architecture`.
Expected: `GrantsInternalsOnlyToTheAllowedAssemblies` fails, naming the two darkfoto grants.

In `FW/src/Darkraise.Imaging/Darkraise.Imaging.csproj`, delete the comment `<!-- D-IM11: darkfoto's core compiles against the base's internals until phase 1d moves it here. -->` and the two items `<InternalsVisibleTo Include="Darkfoto.Engine" />` and `<InternalsVisibleTo Include="Darkfoto.Engine.Tests" />`. Rebuild and rerun the shard: `failed 0`.

- [ ] **Step 2: Write the script and run it**

Create `build/migration/1d-point-darkfoto.sh`:

```bash
#!/usr/bin/env bash
# Phase 1d of the imaging engine move: delete darkfoto's engine, its tests and the two moved support
# types, and point every darkfoto project at darkraise-framework's Darkraise.Imaging.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
CORE='Adjustments|Compositing|Develop|Documents|Effects|Formats|History|Interop|Ops|Recovery|Selections|Text|Transforms|Vector|Viewports'
ROOT_TYPES='EngineInfo,EngineOptions,EngineRuntime,GpuMode,HistoryChangedEventArgs,HistoryEntryId,HistoryEntryInfo,HistoryEntryKind,HistoryGroupScope,HistoryLog,HistoryRecord,HistorySnapshot,IHistoryRecorder,RecoveryCandidate,RecoveryCandidateId,RecoveryManager,RecoveryOptions,StorageHealthChangedEventArgs,StorageHealthKind,TileDeltaBundle,UndoSpillStore'
dedupe_usings() { awk '!(/^using [A-Za-z.]+;\r?$/ && seen[$0]++)' "$1" > "$1.tmp"; if cmp -s "$1" "$1.tmp"; then rm "$1.tmp"; else mv "$1.tmp" "$1"; fi; }

git rm -rq src/Darkfoto.Engine tests/Darkfoto.Engine.Tests
# git rm leaves the untracked bin/ and obj/ trees behind.
rm -rf src/Darkfoto.Engine tests/Darkfoto.Engine.Tests
sed -i 's/Darkfoto\.App\.Tests, Darkfoto\.GuiVerify and Darkfoto\.Engine\.Tests locate/Darkfoto.App.Tests and Darkfoto.GuiVerify locate/' src/Darkfoto.App/Darkfoto.App.csproj
git rm -q tests/Darkfoto.Verification.Core/ReferenceDocumentFactory.cs tests/Darkfoto.Verification.Core/RenderProbe.cs build/verify-deps.ps1
pwsh -NoProfile -File build/migration/Add-NamespaceUsing.ps1 -Namespace Darkraise.Imaging.Testing -Types ReferenceDocumentFactory,ReferenceDocumentKind,RenderProbe -Roots src,tests -OnlyWhereNamespace Darkfoto.Verification

# Darkfoto.Engine.Native and the Gpu placeholder are darkfoto projects and keep their namespaces.
cs_files() { find src tests -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -not -path 'src/Darkfoto.Engine.Gpu/*' -print0; }
cs_files | xargs -0 perl -pi -e 's/\bDarkfoto\.Engine\b(?!\.(?:Native|Gpu)\b)/Darkraise.Imaging/g'
cs_files | xargs -0 perl -pi -e "s/(?<![\\w.])Engine\\.($CORE)\\./Darkraise.Imaging.\$1./g"
# Code in namespace Darkfoto.Engine.Native saw the engine's root types through its enclosing namespace.
pwsh -NoProfile -File build/migration/Add-NamespaceUsing.ps1 -Namespace Darkraise.Imaging -Types "$ROOT_TYPES" -Roots src,tests
cs_files | while IFS= read -r -d '' f; do dedupe_usings "$f"; done

find src tests -name '*.csproj' -not -path '*/bin/*' -not -path '*/obj/*' -print0 \
  | xargs -0 perl -pi -e 's#Include="(?:\.\./)+(?:src/)?Darkfoto\.Engine/Darkfoto\.Engine\.csproj"#Include="\$(DarkraisePath)/src/Darkraise.Imaging/Darkraise.Imaging.csproj"#'
dotnet sln darkfoto.sln remove src/Darkfoto.Engine/Darkfoto.Engine.csproj tests/Darkfoto.Engine.Tests/Darkfoto.Engine.Tests.csproj
```

Run: `bash build/migration/1d-point-darkfoto.sh` from the darkfoto root (timeout 900 s).
Expected: the root-type pass reports about 12 files, then two `removed from the solution` lines; `rg -n "Darkfoto\.Engine\b(?!\.(Native|Gpu))" --pcre2 -g '*.cs' -g '*.csproj' src tests` finds nothing, and `test ! -e src/Darkfoto.Engine && test ! -e tests/Darkfoto.Engine.Tests && echo gone` prints `gone`.

- [ ] **Step 3: Re-home the facts that read darkfoto-only assets**

Create `tests/Darkfoto.App.Tests/Develop/StarterPresetTests.cs`:

```csharp
using System.Text.Json;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkfoto.App.Tests.Develop;

// darkfoto's shipped starter presets (assets/presets/develop), checked against the engine that reads
// them. They are app content, so their tests live with the app rather than the engine.
public sealed class StarterPresetTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "darkfoto-preset-seed",
        Guid.NewGuid().ToString("N")
    );

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public void TheShippedStarterPack_LoadsWithNothingSkipped()
    {
        var store = new DevelopPresetStore(_root);
        Assert.True(store.SeedFrom(StarterPackDir()));

        var scan = store.Scan();
        Assert.Empty(scan.SkippedFiles);
        Assert.Equal(4, scan.Presets.Length);
    }

    [Fact]
    public void TheShippedStarters_CarryNeitherNewGroup()
    {
        var files = Directory.GetFiles(StarterPackDir(), "*.dfpreset");
        Assert.NotEmpty(files);

        foreach (string file in files)
        {
            var preset = JsonSerializer.Deserialize(
                File.ReadAllText(file),
                DevelopJsonContext.Default.DevelopPreset
            )!;
            Assert.Equal(
                DevelopPresetGroups.None,
                preset.Groups & (DevelopPresetGroups.ToneCurve | DevelopPresetGroups.Hsl)
            );
        }
    }

    private static string StarterPackDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "assets/presets/develop");
    }
}
```

Create `tests/Darkfoto.Engine.Native.Tests/RawProbeTests.cs`, the five facts that need the real Sony frame, unchanged except that they find it through `NativeRawCorpus`:

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Gpu;
using Xunit;

namespace Darkfoto.Engine.Native.Tests;

// Camera raw discrimination (FR-FILE-09, doc 10 §Probe funnel) on the real corpus frame, which stays in
// darkfoto with LibRaw (D-IM8). Probing is managed and needs no decoder; the synthetic-TIFF halves of
// these rules are tested with the engine in darkraise-framework.
public sealed class RawProbeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<string> CopyAs(string source, string extension)
    {
        string path = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, await File.ReadAllBytesAsync(source, Ct), Ct);
        return path;
    }

    [Fact]
    public async Task TheCorpusRaw_ProbesAsCameraRaw_NeedingDevelop()
    {
        // The control this test needs is in its own first line: the file really does open with TIFF
        // magic, so matching it as camera raw cannot be an accident of some other signature.
        await using var engine = NewEngine();
        string path = NativeRawCorpus.RealSonyArwPath();
        byte[] head = new byte[4];
        using (var stream = File.OpenRead(path))
        {
            await stream.ReadExactlyAsync(head, Ct);
        }
        Assert.Equal<byte[]>([0x49, 0x49, 0x2A, 0x00], head); // II*\0 — a TIFF header

        var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);

        Assert.Equal(FileFormat.CameraRaw, probe.Format);
        Assert.True(probe.NeedsDevelop);
    }

    [Fact]
    public async Task OpenAsync_OnRaw_DivertsToDevelop()
    {
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAsync<NeedsDevelopException>(() =>
            engine.Documents.OpenAsync(NativeRawCorpus.RealSonyArwPath(), ct: Ct)
        );

        Assert.Contains("sony-ilce6400", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheCorpusRaw_UnderAnyRawExtension_IsStillCameraRaw()
    {
        // The extension list has to be a list, not one entry: the corpus is one camera from one
        // manufacturer, so copying its bytes under other vendors' extensions is the only reach it has.
        await using var engine = NewEngine();
        foreach (string extension in new[] { ".nef", ".cr2", ".dng", ".raf" })
        {
            string path = await CopyAs(NativeRawCorpus.RealSonyArwPath(), extension);
            try
            {
                var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);
                Assert.Equal(FileFormat.CameraRaw, probe.Format);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task TheCorpusRaw_RenamedToTif_IsTreatedAsATiff()
    {
        // The extension half of the rule is load-bearing: raw bytes carrying Make=SONY still come back
        // TIFF when nothing but the extension says otherwise.
        await using var engine = NewEngine();
        string path = await CopyAs(NativeRawCorpus.RealSonyArwPath(), ".tif");
        try
        {
            var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);

            Assert.Equal(FileFormat.Tiff, probe.Format);
            Assert.False(probe.NeedsDevelop);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task PlacingARaw_ReportsItRatherThanDecodingItAsTiff()
    {
        // Place shares the probe funnel so the divert is decided in one place.
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<NeedsDevelopException>(() =>
            engine.Documents.PlacedSources.LoadAsync(NativeRawCorpus.RealSonyArwPath(), null, Ct)
        );
    }
}
```

- [ ] **Step 4: Drop the engine's CI steps**

In `.github/workflows/build-test.yml`, delete the step `- name: Engine tests (unit / golden / parity / separation)` with its comment block and `run:` line (the suite now runs in the framework's CI), and delete the step `- name: Gate — NFR-18 engine/framework separation` with its `shell:` and `run:` lines (D-IM7 replaces it). In the `Verification harness tests` step, change the comment `# CrashInjection runs in the nightly desktop job, as in the engine step above.` to `# CrashInjection runs in the nightly desktop job: it spawns a dfverify crashhost victim.`

- [ ] **Step 5: Build and test**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s).
Expected: `Build succeeded`, no darkfoto error or warning. A `CS0246` for an engine root type in `Darkfoto.Engine.Native` means a file the using pass missed: add `using Darkraise.Imaging;` and rebuild.

Run, one at a time, from the darkfoto root: `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe` (timeout 1200 s), `tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe --filter-not-trait "Category=CrashInjection"` (timeout 1200 s), `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Develop.StarterPresetTests` (timeout 300 s).
Expected: `failed: 0`; the native suite includes `RawProbeTests` 5 of 5; `StarterPresetTests` 2 of 2.

- [ ] **Step 6: Commit both repositories, framework first**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs
git add src/Darkraise.Imaging/Darkraise.Imaging.csproj tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs
git commit -m "feat(imaging): withdraw darkfoto's internals grants"
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add build/migration/1d-point-darkfoto.sh src tests darkfoto.sln .github/workflows/build-test.yml
git commit -m "refactor: build darkfoto on Darkraise.Imaging" -- build/migration/1d-point-darkfoto.sh src tests build/verify-deps.ps1 darkfoto.sln .github/workflows/build-test.yml
```

---

### Task 5: Trim darkfoto's assets to what it reads

**Files:**
- Delete: `DF/assets/verification/{develop,effects,paint,shapes,icc}/`, `DF/assets/verification/corpus/{format-roundtrip,psd,malformed,dfp-premove}/`, everything under `DF/assets/verification/golden/` except `golden/blend-modes/inputs/`
- Modify: `DF/assets/verification/{register.json,tolerances.json}`, `DF/.gitattributes`
- Create: `DF/assets/verification/shared-assets.sha256`
- Test: `DF/tests/Darkfoto.Verification.Tests/SharedAssetsTests.cs` (create)

**Interfaces:**
- Consumes: `shared-assets.sha256` (Task 2).
- Produces: the darkfoto asset root (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the failing test**

Create `tests/Darkfoto.Verification.Tests/SharedAssetsTests.cs`:

```csharp
using System.Security.Cryptography;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkfoto.Verification.Tests;

// darkraise-framework's imaging tests keep their own copies of a few assets darkfoto reads (spec §3.4).
// Both repositories record the same hashes, so a regeneration on one side fails here until the other
// side follows.
public sealed class SharedAssetsTests
{
    [Fact]
    public void SharedAssets_MatchTheirRecordedHashes()
    {
        string root = VerificationAssets.Locate().Root;
        var lines = File.ReadAllLines(Path.Combine(root, "shared-assets.sha256"))
            .Where(l => l.Length > 0)
            .ToList();
        Assert.Equal(5, lines.Count);
        foreach (string line in lines)
        {
            string recorded = line[..64];
            string relative = line[66..];
            string actual = Convert.ToHexStringLower(
                SHA256.HashData(File.ReadAllBytes(Path.Combine(root, relative)))
            );
            Assert.True(
                recorded == actual,
                $"{relative} changed: recorded {recorded}, now {actual}. Update the copy and "
                    + "shared-assets.sha256 in both darkfoto and darkraise-framework."
            );
        }
    }
}
```

Run: the build and `Darkfoto.Verification.Tests.exe --filter-class Darkfoto.Verification.Tests.SharedAssetsTests` (timeout 300 s).
Expected: one failure, `FileNotFoundException` for `shared-assets.sha256`.

- [ ] **Step 2: Remove what moved, keep what darkfoto reads**

From the darkfoto root, in Git Bash:

```bash
set -euo pipefail
A=assets/verification
git rm -rq $A/develop $A/effects $A/paint $A/shapes $A/icc $A/corpus/format-roundtrip $A/corpus/psd $A/corpus/malformed $A/corpus/dfp-premove
git ls-files $A/golden | grep -v '^assets/verification/golden/blend-modes/inputs/' | xargs git rm -q
cp C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/assets/verification/shared-assets.sha256 $A/shared-assets.sha256
printf '{ "schemaVersion": 1, "rows": [] }\n' > $A/tolerances.json
git ls-files $A | sed 's#^assets/verification/##' | awk -F/ '{print $1"/"$2}' | sort -u
```

Expected listing: `corpus/dcp`, `corpus/raw`, `golden/blend-modes`, `raw-fixtures/sony-ilce6400.camera.txt`, `register.json/`, `sessions/…`, `targets/benchmarks.json`, `tolerances.json/` (and `shared-assets.sha256` once added).

Replace `assets/verification/register.json` with darkfoto's remaining entries, in PowerShell from the darkfoto root:

```powershell
$register = Get-Content assets/verification/register.json -Raw | ConvertFrom-Json
$kept = @($register.assets | Where-Object { $_.id -in @('tolerances', 'benchmark-targets', 'corpus.raw', 'corpus.dcp', 'session.undo-200-steps', 'session.crash-save-recover') })
$kept += [pscustomobject]@{
    id = 'golden.blend-mode-inputs'; kind = 'golden'; requirementIds = @('FR-DOC-04'); owningDoc = '02'
    pathGlob = 'golden/blend-modes/inputs/*'; storage = 'git'; gate = 'commit'
    provenance = 'written by dfverify gen-golden-inputs; the app tests'' stock image. The framework keeps its own copy (shared-assets.sha256).'
}
$register.assets = $kept
$register | ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8NoBOM assets/verification/register.json
```

In `.gitattributes`, delete the rules this task leaves matching nothing: the ICC block (`# Committed ICC fixtures …` and `assets/verification/icc/*.icc -text`), the pre-move README block (`# The pre-move .dfp fixtures …` and its rule), `assets/verification/corpus/malformed/** !filter !diff !merge text`, and the two `corpus/malformed` binary blocks with their comments (`assets/verification/corpus/malformed/*.dfp -text`, `assets/verification/corpus/malformed/*.dcp -text`). Leave the `preset-mapping` and `luts` exemptions, which predate this programme.

- [ ] **Step 3: Run the tests and gates to verify they pass**

Run: the build, then `Darkfoto.Verification.Tests.exe --filter-not-trait "Category=CrashInjection"` (timeout 1200 s), `Darkfoto.App.Tests.exe` (timeout 3600 s), `Darkfoto.Engine.Native.Tests.exe` (timeout 1200 s), then `pwsh build/verify-register.ps1` and `pwsh build/verify-tolerances.ps1` (timeout 900 s each).
Expected: `failed: 0` everywhere; both gates pass (removing rows loosens nothing).

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.Verification.Tests/SharedAssetsTests.cs
git add assets/verification .gitattributes tests/Darkfoto.Verification.Tests/SharedAssetsTests.cs
git commit -m "test(assets): keep only what darkfoto reads" -- assets/verification .gitattributes tests/Darkfoto.Verification.Tests/SharedAssetsTests.cs
```

---

### Task 6: Gate tolerance loosening in the framework

**Files:**
- Test: `FW/tests/Darkraise.Imaging.Tests/Verification/ToleranceGateTests.cs` (create)

**Interfaces:**
- Consumes: the framework's `tolerances.json` (Task 2).
- Produces: `ToleranceGateTests` (Contracts).

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Write the gate**

Create `tests/Darkraise.Imaging.Tests/Verification/ToleranceGateTests.cs`:

```csharp
using System.Diagnostics;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

// D23: a tolerance row may loosen only with a new decisionRef. The baseline is the row set on
// origin/master; until this file first reaches origin/master there is none, and the gate passes
// with a notice (spec §3.4). A checkout without origin/master is broken, not passing.
public sealed class ToleranceGateTests
{
    private const string BaseRef = "origin/master";

    private const string TolerancesPath =
        "tests/Darkraise.Imaging.Tests/assets/verification/tolerances.json";

    [Fact]
    public void NoToleranceIsLoosenedWithoutANewDecision()
    {
        string root = RepositoryRoot();
        Assert.True(
            Git(root, "rev-parse", "--verify", "--quiet", BaseRef) is not null,
            $"{BaseRef} is not available; fetch it (a CI checkout needs fetch-depth: 0)."
        );
        string? baseline = Git(root, "show", $"{BaseRef}:{TolerancesPath}");
        if (baseline is null)
        {
            TestContext.Current.SendDiagnosticMessage(
                $"No {TolerancesPath} on {BaseRef} yet; nothing to compare against."
            );
            return;
        }

        var offenders = ToleranceLoosening.Compare(
            baseline,
            File.ReadAllText(Path.Combine(root, TolerancesPath))
        );

        Assert.Empty(offenders);
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }

    private static string? Git(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(root);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using var git = Process.Start(start)!;
        var error = git.StandardError.ReadToEndAsync();
        string output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        _ = error.Result;
        return git.ExitCode == 0 ? output : null;
    }
}
```

- [ ] **Step 2: Run it**

Run, from the framework root: `dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo` (timeout 1200 s) and `bash tools/test-imaging.sh --no-build Darkraise.Imaging.Tests.Verification` (timeout 900 s).
Expected: `failed 0`. Until the owner pushes the moved `tolerances.json` to `origin/master`, the gate passes with its notice.

- [ ] **Step 3: Prove the gate bites, then revert**

Task 2 committed `tolerances.json`, so `HEAD` can stand in for the baseline. Temporarily change `BaseRef` to `"HEAD"`, and in `tests/Darkraise.Imaging.Tests/assets/verification/tolerances.json` raise the first row's `maxPerChannelDelta` by 1 without touching its `decisionRef`. Rebuild and run the shard: `NoToleranceIsLoosenedWithoutANewDecision` fails, naming that row. Then change `BaseRef` to `"no/such-ref"` and run again: it fails with the `is not available` message. Restore both files (`git checkout -- tests/Darkraise.Imaging.Tests/assets/verification/tolerances.json`, and `BaseRef` back to `"origin/master"`), rebuild, and run: `failed 0`.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Tests/Verification/ToleranceGateTests.cs
git add tests/Darkraise.Imaging.Tests/Verification/ToleranceGateTests.cs
git commit -m "test(imaging): gate tolerance loosening (D23)"
```

---

### Task 7: Record the move

**Files:**
- Modify: `FW/src/Darkraise.Imaging/README.md`, `FW/CHANGELOG.md`, `FW/CLAUDE.md`, `FW/.github/workflows/ci.yml`, `FW/.github/workflows/publish.yml`
- Modify: `DF/CHANGELOG.md`, `DF/CLAUDE.md`
- Delete: `DF/build/migration/`

**Interfaces:**
- Consumes: every earlier task.
- Produces: the release record.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 3 - spec 0 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Complete the README's namespace map**

In `FW/src/Darkraise.Imaging/README.md`, change the heading `## Namespaces so far` to `## Namespaces`, and add these rows to its table after the `Darkraise.Imaging.Gpu` row:

```markdown
| `Darkraise.Imaging` (also) | `Darkfoto.Engine` | `EngineRuntime`, `EngineOptions`, `EngineInfo`, the history log and the recovery manager |
| `Darkraise.Imaging.Documents` | `Darkfoto.Engine.Documents` | documents, revisions, layers, commands, interactive sessions |
| `Darkraise.Imaging.Compositing` | `Darkfoto.Engine.Compositing` | the compositor, blend modes, pyramids |
| `Darkraise.Imaging.Adjustments` | `Darkfoto.Engine.Adjustments` | adjustment layers and their parameters |
| `Darkraise.Imaging.Effects` | `Darkfoto.Engine.Effects` | layer effects |
| `Darkraise.Imaging.Develop` | `Darkfoto.Engine.Develop` | the raw develop pipeline, camera profiles, presets |
| `Darkraise.Imaging.Formats` | `Darkfoto.Engine.Formats` | `.dfp`, PSD, WIC codecs, DCP, export, `IRawDecoder`, `IImageCodecPlugin` |
| `Darkraise.Imaging.Ops` | `Darkfoto.Engine.Ops` | painting, healing, inpainting |
| `Darkraise.Imaging.Selections` | `Darkfoto.Engine.Selections` | selections and their commands |
| `Darkraise.Imaging.Text` | `Darkfoto.Engine.Text` | text layers (DirectWrite) |
| `Darkraise.Imaging.Vector` | `Darkfoto.Engine.Vector` | shapes and their rasterizer |
| `Darkraise.Imaging.Transforms` | `Darkfoto.Engine.Transforms` | free transform, crop, rotate, resize |
| `Darkraise.Imaging.Viewports` | `Darkfoto.Engine.Viewports` | render director and viewport rendering |
| `Darkraise.Imaging.Recovery` | `Darkfoto.Engine.Recovery` | autosave, crash recovery, storage hygiene |
| `Darkraise.Imaging.Interop` | `Darkfoto.Engine.Interop` | DirectWrite interop |
```

Replace the README's first paragraph's opening, `The tiled, layered image engine that darkfoto was built on, moving into the framework in phases`, with `The tiled, layered image engine darkfoto is built on, moved into the framework`, and add this paragraph after the namespace table:

```markdown
Strings the engine writes still carry darkfoto's name, so existing users' files and folders are found:
the recovery root (`%LOCALAPPDATA%\darkfoto\recovery`, `DARKFOTO_RECOVERY_ROOT`), scratch files
(`darkfoto-scratch-*`), worker thread names, the `DARKFOTO_*` verification hooks and the `.dfp` mime type.
Making them host-supplied is step 2 of the programme.
```

- [ ] **Step 2: Changelogs, packaging and CI**

In `FW/CHANGELOG.md`, add at the top of `## [Unreleased]` → `### Added`:

```markdown
- `Darkraise.Imaging`: a tiled, layered image engine (documents, layers and history, compositing and
  blend modes, colour management with a managed ICC reader, raw develop, `.dfp`, PSD and WIC formats,
  text and shapes), moved from darkfoto. Windows only, NativeAOT compatible, references only .NET; raw
  and WebP decoders plug in through `IRawDecoder` and `IImageCodecPlugin`.
- `Darkraise.Imaging.Testing`: image comparison, tolerance tables and asset registers for imaging tests
  (not packed).
```

In `FW/.github/workflows/publish.yml`, add `'src/Darkraise.Imaging/Darkraise.Imaging.csproj',` to the `$projects` list after `'src/Darkraise/Darkraise.csproj',`.

In `FW/.github/workflows/ci.yml`, add `fetch-depth: 0` under the checkout's `with:` (beside `lfs: true`), so `origin/master` exists for the D23 gate, and change the imaging step's `run:` line to:

```yaml
        # SystemFontDependent goldens were pinned against a Windows-shipped font that hosted runners
        # render differently; they run on the reference machine (darkfoto's CI made the same call).
        run: tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-not-trait "Category=SystemFontDependent"
```

In `FW/CLAUDE.md`, add under "Key Design Principles", after principle 1:

```markdown
1a. **Darkraise.Imaging is Windows-only and references only .NET** - WIC, DirectWrite and other Windows system DLLs are allowed; third-party native libraries are not (raw and WebP decoders are host plug-ins). Its tests use xUnit v3 under Microsoft Testing Platform: `tools/test-imaging.sh`.
```

In `DF/CHANGELOG.md`, replace the `Nothing yet.` under `## Unreleased` with:

```markdown
darkfoto's engine now lives in the Darkraise framework, as `Darkraise.Imaging`. Nothing you can see
changes: every file opens and saves exactly as before (a test re-saves files written before the move and
compares them byte for byte), your recovery files, presets and settings stay where they were, and the app
starts and edits as quickly as it did. The engine no longer depends on LittleCMS.
```

In `DF/CLAUDE.md`, replace `LibRaw and libwebp live in Darkfoto.Engine.Native, which the engine never references;` with `LibRaw and libwebp live in Darkfoto.Engine.Native, which the engine (darkraise-framework's \`Darkraise.Imaging\` since the imaging move) never references;`.

- [ ] **Step 3: Remove the migration scripts**

```bash
git -C C:/Repositories/Personal/darkfoto rm -rq build/migration
```

- [ ] **Step 4: Build and commit both repositories**

Run: darkfoto's build and `pwsh build/verify-format.ps1`; the framework's `dotnet build "Darkraise Framework.slnx" -c Release -v q -nologo` (timeout 1800 s) → 0 errors.

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/README.md CHANGELOG.md CLAUDE.md .github/workflows/ci.yml .github/workflows/publish.yml
git commit -m "docs(imaging): record the engine move"
cd C:/Repositories/Personal/darkfoto
git add CHANGELOG.md CLAUDE.md
git commit -m "docs: record the move to Darkraise.Imaging" -- CHANGELOG.md CLAUDE.md build/migration
```

---

### Task 8: Phase 1d checkpoint

**Files:**
- Modify: `FW/docs/superpowers/registers/2026-10-05-imaging-programme.md` (through `scripts/register`)

**Interfaces:**
- Consumes: every earlier task.
- Produces: step 1 of the programme, done.

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Run every suite, one at a time, and count**

With free memory checked between runs (`pwsh -NoProfile -Command "(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory"`):
1. Framework, from its root: `bash tools/test-imaging.sh --timeout 2400` (timeout 5400 s); `bash tools/test.sh --timeout 3600` in the background.
2. darkfoto, from its root: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s); `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe` (timeout 1200 s); `tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe` with no filter (timeout 1800 s; its crash tests spawn `dfverify crashhost`); `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe` (timeout 3600 s).
Expected: `failed: 0` everywhere.

Then write `counts-after.txt` with Task 1 Step 1's pipeline over the four suites that still exist (darkfoto verification, native and app; framework imaging) into `C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-05-imaging-1d-move-core`, and compare with `counts-before.txt`. The darkfoto engine and framework imaging lines of `counts-before.txt` sum to the framework imaging total after, less 9 and plus 2 (−2 `SeparationGuardTests`, −2 starter facts, −5 raw-probe facts; +1 `SharedAssetsTests`, +1 `ToleranceGateTests`); darkfoto's app tests gain 2 (`StarterPresetTests`), its native tests 5 (`RawProbeTests`) and its verification tests 1 (`SharedAssetsTests`). Every test before is accounted for after. The report shows both files and the arithmetic.

- [ ] **Step 2: Run the gates, the GUI checks and the timing**

darkfoto, from its root: `pwsh build/verify-aot.ps1`, `pwsh build/verify-format.ps1`, `pwsh build/verify-licenses.ps1`, `pwsh build/verify-register.ps1`, `pwsh build/verify-startup-path.ps1`, `pwsh build/verify-tolerances.ps1` (timeout 1800 s each): all pass. GUI checks, each standalone: `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe <name>` for `raw-opens`, `raw-reopen`, `develop-mode`, `develop-detail`, `develop-crop`, `develop-preset`, `crop-and-rotate` and `layer-mask` (timeout 600 s each): all pass. Framework, from its root: `csharpier check src/Darkraise.Imaging tests/Darkraise.Imaging.Testing tests/Darkraise.Imaging.Tests` passes.

Then the timing check of spec §5.1, against the pre-move build:

```bash
cd C:/Repositories/Personal
git -C darkfoto worktree add ../darkfoto-baseline efe773ef
cd darkfoto-baseline && dotnet publish tests/Darkfoto.Benchmarks/Darkfoto.Benchmarks.csproj -c Release -r win-x64 -o publish/dfverify
```

(timeout 1800 s for the publish; `verify-aot.ps1` has already published this branch's `publish/dfverify`.) Run three alternating pairs, baseline first, each from its own repository root: `publish/dfverify/dfverify.exe bench develop.scrub develop.scrub.detail` in `C:/Repositories/Personal/darkfoto-baseline`, then the same in `C:/Repositories/Personal/darkfoto` (timeout 1800 s each). Record each run's P99 for both rows. Expected: for each row, this branch's median P99 is at most 1.05 × the baseline's median P99. If a row is slower, stop and report both medians and all six runs; tune nothing. Afterwards `git -C C:/Repositories/Personal/darkfoto worktree remove ../darkfoto-baseline --force`.

Spec §7's done conditions, each confirmed by command from the darkfoto root: `test ! -e src/Darkfoto.Engine && echo gone` prints `gone`; `test ! -e native/win-x64/lcms2.dll && echo gone` prints `gone`; `ImagingAssemblyTests` passes (references only .NET, grants only to its two test projects).

- [ ] **Step 3: Confirm the modder still builds and passes**

From `C:/Repositories/Personal/darkraise-modder`: `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug -v q -nologo` (timeout 900 s) → 0 errors; `pwsh -NoProfile -File scripts/run-regression.ps1` (timeout 1800 s) → no FAIL outside the five-suite baseline of spec §10.

- [ ] **Step 4: Record step 1 as done**

From the framework root:

```bash
R=C:/Users/Darkraise/.claude-alt/plugins/cache/darkraise/dr-superpowers/1.23.0/scripts/register
F=docs/superpowers/registers/2026-10-05-imaging-programme.md
D=$(git -C C:/Repositories/Personal/darkfoto rev-parse --short HEAD)
W=$(git rev-parse --short HEAD)
bash $R set $F 1 done --note "phases 1a-1d complete; darkfoto $D, framework $W; merge framework first"
bash $R check $F
bash $R open $F
```

Expected: rows 2 and 3 (steps 2 and 3 of the programme) and row 7 (the owner's CI run) are still open. Then `dotnet build-server shutdown` in both repositories, and confirm no process this plan started is running.

- [ ] **Step 5: Commit the register**

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/registers/2026-10-05-imaging-programme.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record phase 1d"
```
