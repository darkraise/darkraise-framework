# Imaging Phase 2a-3 — the Editor Projects, Testing Library and Test Sort Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make darkfoto's editor a project of its own, `Darkfoto.Editor`, with a public testing library and its own test suite, so the compiler proves the editor reaches no shell code and darkfoto's staying tests reach editor internals only through the testing library's drivers.

**Architecture:** Phase 2a-3 of step 2 (editor spec §3.6 steps 6 and 7, as amended by §9, §10 and §11). Task 1 makes the one internal member the shell calls public. Task 2 moves the ten editor folders into `src/Darkfoto.Editor` with a script and renames their namespaces, granting `Darkfoto.App.Tests` internals for the time being so every test still compiles. Tasks 3 and 4 create `Darkfoto.Editor.Testing` (the shared fakes) and `Darkfoto.Editor.Tests` (the assembly guard), and Task 5 sorts the tests into the new suite: 132 files whole and eight split by fact. Task 6 routes the staying tests through twelve driver classes and removes the temporary grant, which is when the compiler starts proving the boundary. Task 7 points CI and the startup-path gate at the new projects, and Task 8 checks the phase against its baseline.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Win32UI, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT, csharpier 1.2.6 (width 100 in darkfoto), PowerShell 7, Git Bash, Python 3 (`python -I`, used only by Task 5's helper).

**Spec:** `docs/superpowers/specs/2026-10-06-imaging-editor-design.md` (decisions D-ED1 to D-ED10; §9, §10 and §11 govern where they differ from §3). Read §3.1, §3.6, §5 and §11 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — two of eight tasks are heavy (Tasks 2 and 5, delegated); the highest self-implemented total is 4.

**Program:** docs/superpowers/specs/2026-10-06-imaging-editor-design.md — sub-project 5 of 6 — next: Imaging 2b, the move into the framework (plan written after 2a-3 lands, spec §3.8)

**Plan review:** 2026-10-06 — dr-superpowers:judge-opus — executability 17 / coherence 18 / coverage 17 / assumptions 17 (round 1; its nine Minor findings applied)

## Global Constraints

- **Repositories.** darkfoto: `C:/Repositories/Personal/darkfoto`, a new branch `build/imaging-2a3` cut from `main` (`96dcb0ea` or later). darkfoto builds against the framework working tree through `DarkraisePath` (default `../../Personal/darkraise-framework`); the framework stays on `master` and **no framework source or test file changes in this phase**. The framework changes only under `docs/superpowers/` (this plan, the checkpoint note, the 2a-2 baseline note, the register), which is git-ignored: a new file there needs `git add -f`, and those commits go on the framework's `master`. Each task's commit block names the repository it runs in.
- **darkfoto's index holds 20 staged deletions under `.claude/agents/`** that predate this plan. Never commit them: stage only the files a task names and commit with `git commit -m "…" -- <paths>`, then confirm with `git -C C:/Repositories/Personal/darkfoto show --stat HEAD` that nothing under `.claude/` is in the commit.
- **Behaviour is unchanged** (spec §4). The only source edit that is not a move or a namespace rename is `CanvasControl.TakeFocus` becoming public (Task 1, spec §11.6). Test code changes only as the tasks list: namespaces, usings, `FakePlaceSourcePort` extracted into its own file and made public, the new testing-library and editor-suite files, the split of eight files by fact, one copied helper, and the driver call sites.
- **Moved code keeps its text and its comments**, apart from namespace and path substitutions the scripts make.
- **The namespace map** (spec §11.1): `Darkfoto.App.Editor` → `Darkfoto.Editor`; `Darkfoto.App.{Canvas, Controls, Develop, Dialogs, Input, Mvvm, Panels, Ports, Tools}` → `Darkfoto.Editor.{same}`; `Darkfoto.App.Tests.Fakes` → `Darkfoto.Editor.Testing.Fakes` for the twenty fakes that move; moved tests `Darkfoto.App.Tests.<Folder>` → `Darkfoto.Editor.Tests.<Folder>`, except tests from `Shell/`, `Services/` and `Editor/`, which go to `Darkfoto.Editor.Tests`.
- **Scripts the plan supplies are saved outside the repository**, under `C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/`, and run from the darkfoto root with `bash <script>`. They are never committed. Fifteen test files start with a byte-order mark, so every pattern a script matches against a `using` line is unanchored.
- Native AOT stays warning-free: `pwsh build/verify-aot.ps1` (darkfoto) passes at the checkpoint (NFR-12).
- darktable is GPL-3.0 and is not read.
- darkfoto sets `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended` for every project, tests included; new code builds with zero warnings. Ignore warning lines whose path is under `darkraise-framework`.
- **Formatting:** `csharpier format <paths>` (the standalone CLI, never `dotnet csharpier`; width 100, LF), and `pwsh build/verify-format.ps1` must print `formatting gate PASSED` after every task. csharpier sorts using directives, so a task that renames namespaces gets a second commit holding only csharpier's changes.
- **darkfoto test commands** (Release, in-process runner; this machine has 8 GB, so one suite at a time):
  - Build: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 1500 s)
  - App suite: `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe`
  - Editor suite (from Task 4): `tests/Darkfoto.Editor.Tests/bin/Release/net10.0-windows/Darkfoto.Editor.Tests.exe`
  - Native suite: `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe`
  - Verification suite: `tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe`
  - One class: add `--filter-class <Namespace.Class>`; one namespace: `--filter-namespace <Namespace>` (exact; sub-namespaces are separate). **Mixing filter kinds in one call ANDs them and can run zero tests with a green summary**: run each kind in its own call and read the `total:` line. `--list-tests` prints one indented line per test; count them with `grep -cE '^\s+Darkfoto\.'`.
  - The App suite is run namespace by namespace (`--filter-namespace Darkfoto.App.Tests.<Folder>` for each folder, plus `--filter-namespace Darkfoto.App.Tests` for the root), checking free memory between runs with `pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)"` (GB) and waiting, or stopping to report, when it is below 1.5: the whole suite has been killed under memory pressure (register row 15), and one non-desktop run of the staying suite took free memory down to 0.5 GB while this plan was written. From Task 2 on, `Darkfoto.App.Tests.Architecture` holds no tests: skip it, since its run would report `total: 0`. The Editor suite runs in one call (about 1,900 tests in under ten seconds).
  - GuiVerify: `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe [check-or-tool-name]` (opens a real window; needs the desktop; nothing else running).
  - Benchmarks: `tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench <rows…>`
- **The shell-touching checks** (register row 33). After a task that changes what the shell builds or links (Tasks 1 and 2), run every App namespace, `Darkfoto.App.Tests.Desktop` included (it drives GuiVerify against the real window), and `Darkfoto.GuiVerify.exe photo-reaches-canvas`. Expected: every run `failed: 0`, and the check prints PASS.
- Run every build and test command with an explicit timeout. Never use a watch mode. After any build or test session run `dotnet build-server shutdown`, and confirm no `testhost`, `Darkfoto.*.Tests`, `Darkfoto.GuiVerify`, `dfverify` or `Darkfoto.App` process you started is still running (`pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"` for one you started; never a blanket kill).
- Comments: none unless the WHY is non-obvious; never reference a task or this plan in a comment. Decision ids (`D-ED9`) and spec sections may appear.
- Commit after every task with a conventional message, subject ≤ 50 characters, imperative, no period. Nothing is pushed; the owner pushes and merges.

## Contracts

Every path below is under `C:/Repositories/Personal/darkfoto` unless it names the framework.

- **`src/Darkfoto.Editor/Darkfoto.Editor.csproj`** (Task 2): `net10.0-windows`; references `$(DarkraisePath)/src/Darkraise.Imaging/Darkraise.Imaging.csproj` and `$(DarkraisePath)/src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` only; `InternalsVisibleTo` `Darkfoto.Editor.Testing` and `Darkfoto.Editor.Tests`, plus the **temporary grant** `Darkfoto.App.Tests` with the XML comment `<!-- Temporary: the staying app tests reach editor internals directly until they go through the testing library's drivers. -->`, which Task 6 removes. `IsAotCompatible` comes from `Directory.Build.props`. `src/Darkfoto.App/Darkfoto.App.csproj` references it.
- **The editor's layout** (Task 2): `src/Darkfoto.Editor/{Canvas, Controls, Develop, Dialogs, Input, Mvvm, Panels, Ports, Tools}/` (177 files with the root ones) and the former `src/Darkfoto.App/Editor/*.cs` at `src/Darkfoto.Editor/` (namespace `Darkfoto.Editor`). `src/Darkfoto.App/` keeps `AppServices.cs`, `Program.cs`, `Diagnostics/`, `Preferences/`, `Services/`, `Shell/` and `Startup/`.
- **`tests/Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj`** (Task 3): `net10.0-windows`, references the editor and `$(DarkraisePath)/tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj`; not a test project, so `IsAotCompatible`. `tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj` references it.
- **The shared fakes** (Task 3): twenty files in `tests/Darkfoto.Editor.Testing/Fakes/` (namespace `Darkfoto.Editor.Testing.Fakes`, all public), plus `FakePlaceSourcePort.cs` extracted from `tests/Darkfoto.App.Tests/Shell/PlaceFileCommandTests.cs` and made public. `FakeRecoveryPort` and `FakeTabDocument` stay in `tests/Darkfoto.App.Tests/Fakes/` (namespace `Darkfoto.App.Tests.Fakes`): they implement shell ports.
- **`EditorTestTheme`** (Task 3, `tests/Darkfoto.Editor.Testing/EditorTestTheme.cs`, namespace `Darkfoto.Editor.Testing`): `public const Density Density = Darkraise.Win32UI.Theming.Density.Compact;` and `public static void Initialize()`, which calls `ThemeManager.Initialize(AppTheme.Dark, density: Density)`.
- **`tests/Darkfoto.Editor.Tests/Darkfoto.Editor.Tests.csproj`** (Task 4): an MTP xUnit v3 exe like `Darkfoto.App.Tests`, referencing the editor and the testing library only.
- **`EditorAssemblyTests`** (Task 4, `tests/Darkfoto.Editor.Tests/Architecture/EditorAssemblyTests.cs`): four facts; its `AllowedGrants` lists `"Darkfoto.App.Tests"` until Task 6 deletes that line with the temporary grant.
- **`TestRecoveryRootInitializer`** (Task 4, `tests/Darkfoto.Editor.Tests/TestRecoveryRootInitializer.cs`, internal): a module initializer that sweeps with `TempHygieneOptions.Default` and points `DARKRAISE_IMAGING_RECOVERY_ROOT` at a per-process directory under `%TEMP%\darkraise-imaging-test-recovery`; `internal static string RecoveryRootVariable`.
- **`ThemeInitializer`** (Task 5, `tests/Darkfoto.Editor.Tests/ThemeInitializer.cs`, internal, namespace `Darkfoto.Editor.Tests`): `[ModuleInitializer] internal static void Initialize() => EditorTestTheme.Initialize();`. The moved tests call `ThemeInitializer.Initialize()` by that name.
- **The drivers** (Task 6, `tests/Darkfoto.Editor.Testing/Drivers/<Type>Driver.cs`, namespace `Darkfoto.Editor.Testing`, `public static class`es): `CanvasControlDriver`, `RulerControlDriver`, `LayersTreeViewDriver`, `DevelopSessionCoordinatorDriver`, `FreeTransformControllerDriver`, `ToolOptionsBarViewDriver`, `ToolRailViewDriver`, `DevelopPanelViewDriver`, `PropertiesPanelViewDriver`, `ColorPanelViewDriver`, `QuickMaskToggleDriver`, `EngineDocumentOpenPortDriver`. Each member is a one-line forward to the internal member it names (spec §11.3).
- **The checkpoint note** (framework, `docs/superpowers/notes/2026-10-06-imaging-2a3-checkpoint.md`): Task 8 writes it.

## Assumptions (evidence)

- **The whole phase was rehearsed before this plan was written** (2026-10-06, throwaway worktrees of darkfoto `96dcb0ea` under the session scratchpad, since deleted). The editor folders built as a project of their own with no error; `Darkfoto.App` had one error, `CanvasControl.TakeFocus` being internal (Task 1); GuiVerify and Benchmarks built unchanged. After the sort, all 1,884 moved tests passed in `Darkfoto.Editor.Tests` (5.6 s) and the staying non-desktop suite passed 1,095 of 1,098, the three failures being the `EditorLayerTests` facts Task 2 deletes. A second, clean rehearsal ran this plan's scripts and files verbatim, task by task, building after each: every task built with 0 errors and 0 warnings; Task 2 left 2,993 tests; Task 4's suite ran 5 of 5; the splitter printed exactly Task 5 Step 2's counts; Tasks 5 and 6 left App at 1,109 and Editor at 1,889 listed tests; `csharpier check src tests` was clean at the end. On that end state the Editor suite passed 1,889 of 1,889 and created nothing under `%LOCALAPPDATA%\darkraise-imaging`, and the staying non-desktop suite passed 1,094 of 1,095 (the one failure is the timing test named below).
- **The test counts reconcile:** `main`'s App suite lists 2,996 tests, which equals the per-folder run totals in the 2a-2 checkpoint record (framework `docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md`, "After phase 2a-2"). The sort leaves 1,112 in App (1,109 once `EditorLayerTests`' three are gone) and moves 1,884; Task 4 adds five.
- **The staying tests use exactly 29 internal editor members**, in 15 files under `tests/Darkfoto.App.Tests/Shell/`: the rehearsal's build of the staying suite without the temporary grant listed them (CS0117, CS1061, CS1729), and no CS0122 remained once the sort was done. Task 6's twelve drivers cover all 29.
- **No moved test reads a string derived from the application name** (`rg -i "darkfoto-|DARKFOTO_|worker-|scratch|ApplicationName|VerificationHooks"` over the moved files, 2026-10-06, finds only temp-directory prefixes), so the editor suite runs under the neutral name (spec §11.4). Every engine locks a session directory under its recovery root (framework `src/Darkraise.Imaging/Recovery/RecoveryManager.cs:122-130`): the first rehearsal, run before the redirect existed, left 64 session locks under `%LOCALAPPDATA%\darkraise-imaging\recovery` (removed). Task 4's initializer prevents that, and Task 8 checks the directory is absent.
- **`dotnet sln add` in .NET 10 also adds the projects a project references** (observed: it added the framework's `Darkraise.Win32UI.Generators`), so every `sln add` here passes `--include-references false`.
- **csharpier normalises line endings to LF and sorts usings** (`.csharpierrc.json`: `endOfLine: lf`; the rehearsal's `csharpier check` flagged reordered usings), which is why renaming tasks get a formatting commit of their own.
- **Fifteen test files begin with a UTF-8 byte-order mark** (`grep -rlI $'^\xEF\xBB\xBF'`, 2026-10-06); a `using` on their first line is missed by a `^using` pattern, which the second rehearsal hit. The scripts' using patterns are unanchored.
- **No fixture moves:** the one fixture a moved test reads (`MinimalHostTests`, `golden/blend-modes/inputs/source.png` through `VerificationAssets.Locate()`) is found by walking up from the editor suite's output to darkfoto's `assets/verification`. 2b must solve the framework side (register row 39).
- **`StarterPresetTests` and `ShortcutDocParser` stay** because they read darkfoto's own content (`assets/presets/develop`, `docs/shortcuts.md`); `StarterPresetTests`' own comment says it lives with the app.
- **The startup-path gate scans by folder** (`build/verify-startup-path.ps1:7`), so after Task 2 it no longer sees the editor's code until Task 7 widens it. Nothing between Tasks 2 and 7 adds code, so the gap holds nothing.
- **GuiVerify needs no change:** it references `Darkfoto.App` and gets the editor transitively; it uses no editor internal (it has no grant today).
- **The modder is unaffected:** no framework source changes, and the modder references only the framework; Task 8 confirms the framework's `src` and `tests` are untouched.
- **The 2a-2 plan's assumption "construction before window.Add changes nothing" was false** (register row 33; fixed by darkfoto `96dcb0ea`, a hidden control with no parent is never arranged). This plan builds no control in a new order, so nothing here relies on it.
- **One staying test compares two timings and can fail under load:** `BenchmarkHarnessDevelopRawProfileScrubRowTests.DevelopRawProfileScrub_DrivesARealDevelopScrub_AndTimesEveryFrame` failed once in the rehearsal's single-process run of the staying suite ("with-tables mean 209.880 ms should exceed without-tables mean 241.105 ms") and passed when rerun alone, twice; it predates this phase (register row 40). If it fails in a task's run, rerun it alone with `--filter-class`; only a failure alone is a finding.
- **No external executor is offered:** `scripts/executors list` names only `codex`, whose gate printed `usable=false reason=plugin-not-enabled lane=false` (2026-10-06).
- **unverified — Task 8 verifies it:** that the tab-switch median and `develop.scrub` stay within spec §5.1's allowance against the `96dcb0ea` build, and that GuiVerify and `verify-aot.ps1` pass with the editor in its own assembly.

## Task index

1. Make CanvasControl.TakeFocus public
2. Move the editor source into Darkfoto.Editor
3. Create the testing library and move the shared fakes
4. Create the editor test project and its assembly guard
5. Sort the tests into the editor suite
6. Route the staying tests through drivers and end the temporary grant
7. Point CI and the startup-path gate at the editor
8. Phase 2a-3 checkpoint

---

### Task 1: Make CanvasControl.TakeFocus public

**Files:**
- Modify: `src/Darkfoto.App/Canvas/CanvasControl.cs` (`TakeFocus` and its doc comment, around line 627)

**Interfaces:**
- Consumes: nothing.
- Produces: `public void CanvasControl.TakeFocus()`, which `ShellWindowBuilder` (`status` bar focus return) calls once the canvas lives in another assembly (Task 2).

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

This changes accessibility only; the build and the canvas and shell suites are the check.

- [ ] **Step 1: Cut the branch**

```bash
cd C:/Repositories/Personal/darkfoto
git switch -c build/imaging-2a3 main
git log --oneline -1
git status --short | grep -v '^D  \.claude/' || true
```

Expected: the log shows `96dcb0ea` or a later commit; the last command prints nothing (only the 20 staged deletions are in the index).

- [ ] **Step 2: Make it public**

In `src/Darkfoto.App/Canvas/CanvasControl.cs` replace

```csharp
    /// <summary>
    /// Pull keyboard focus onto the canvas. Internal rather than private since v0.12: the type tool's
    /// options strip hands focus back here after each of its controls commits, because the canvas needs
    /// focus to receive WM_CHAR and every control in that strip takes focus when it is clicked.
    /// </summary>
    internal void TakeFocus()
```

with

```csharp
    /// <summary>
    /// Pull keyboard focus onto the canvas. Public because controls outside the canvas hand focus back
    /// here after each commit: the type tool's options strip, since the canvas needs focus to receive
    /// WM_CHAR and every control in that strip takes focus when it is clicked, and a host's own fields,
    /// such as darkfoto's status bar zoom.
    /// </summary>
    public void TakeFocus()
```

- [ ] **Step 3: Build and run the shell-touching checks**

Build (Global Constraints), then run every App namespace (Global Constraints) and `Darkfoto.GuiVerify.exe photo-reaches-canvas`.
Expected: the build reports 0 errors and 0 warnings; every run `failed: 0`; the per-namespace totals equal the "After phase 2a-2" counts in the framework's `docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md` (2,996 in all); the GuiVerify check passes.

- [ ] **Step 4: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.App/Canvas/CanvasControl.cs
pwsh build/verify-format.ps1
git commit -m "refactor: let a host return focus to the canvas" -- src/Darkfoto.App/Canvas/CanvasControl.cs
git show --stat HEAD
```

Expected: `formatting gate PASSED`; the commit holds the one file.

---

### Task 2: Move the editor source into Darkfoto.Editor

**Files:**
- Create: `src/Darkfoto.Editor/Darkfoto.Editor.csproj`
- Move: `src/Darkfoto.App/{Canvas, Controls, Develop, Dialogs, Input, Mvvm, Panels, Ports, Tools}/` → `src/Darkfoto.Editor/`, and `src/Darkfoto.App/Editor/*.cs` → `src/Darkfoto.Editor/`
- Modify: every `.cs` under `src` and `tests` that names an editor namespace (the script renames them); `src/Darkfoto.App/Darkfoto.App.csproj`; `darkfoto.sln`
- Delete: `tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs`

**Interfaces:**
- Consumes: `public CanvasControl.TakeFocus()` (Task 1).
- Produces: the editor project, its layout and its namespaces, and the temporary grant (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

`EditorLayerTests` scanned `Darkfoto.App` for editor types reaching the shell; with the editor in its own assembly the compiler proves that, and its window key-hook fact returns in Task 4 as part of the editor's own guard (spec §11.5).

- [ ] **Step 1: Save and run the move script**

Save as `C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/move-editor.sh`:

```bash
#!/usr/bin/env bash
# Run from the darkfoto root.
set -euo pipefail
mkdir -p src/Darkfoto.Editor
for d in Canvas Controls Develop Dialogs Input Mvvm Panels Ports Tools; do
  git mv "src/Darkfoto.App/$d" "src/Darkfoto.Editor/$d"
done
for f in src/Darkfoto.App/Editor/*.cs; do
  git mv "$f" src/Darkfoto.Editor/
done
rmdir src/Darkfoto.App/Editor
grep -rlE --include='*.cs' --exclude-dir=bin --exclude-dir=obj \
  'Darkfoto\.App\.(Editor|Canvas|Controls|Develop|Dialogs|Input|Mvvm|Panels|Ports|Tools)\b' src tests |
  while read -r f; do
    sed -i -E \
      -e 's/\bDarkfoto\.App\.Editor\b/Darkfoto.Editor/g' \
      -e 's/\bDarkfoto\.App\.(Canvas|Controls|Develop|Dialogs|Input|Mvvm|Panels|Ports|Tools)\b/Darkfoto.Editor.\1/g' \
      "$f"
  done
grep -rlE --include='*.cs' '// src/Darkfoto\.App/' src/Darkfoto.Editor |
  while read -r f; do
    sed -i -E '1s#// src/Darkfoto\.App/#// src/Darkfoto.Editor/#' "$f"
  done
git rm -q tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs
```

Run it from the darkfoto root: `bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/move-editor.sh`.

- [ ] **Step 2: Check the move**

```bash
cd C:/Repositories/Personal/darkfoto
ls src/Darkfoto.App
find src/Darkfoto.Editor -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*' | wc -l
grep -rlE --include='*.cs' --exclude-dir=bin --exclude-dir=obj 'Darkfoto\.App\.(Editor|Canvas|Controls|Develop|Dialogs|Input|Mvvm|Panels|Ports|Tools)\b' src tests || true
```

Expected: `ls` prints `AppServices.cs Darkfoto.App.csproj Diagnostics Preferences Program.cs Services Shell Startup` (and `bin`/`obj` if built); the count is `177`; the grep prints nothing.

- [ ] **Step 3: Create the project and reference it**

Create `src/Darkfoto.Editor/Darkfoto.Editor.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$(DarkraisePath)/src/Darkraise.Imaging/Darkraise.Imaging.csproj" />
    <ProjectReference Include="$(DarkraisePath)/src/Darkraise.Win32UI/Darkraise.Win32UI.csproj" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Darkfoto.Editor.Testing" />
    <InternalsVisibleTo Include="Darkfoto.Editor.Tests" />
    <!-- Temporary: the staying app tests reach editor internals directly until they go through the
         testing library's drivers. -->
    <InternalsVisibleTo Include="Darkfoto.App.Tests" />
  </ItemGroup>
</Project>
```

In `src/Darkfoto.App/Darkfoto.App.csproj` add, directly above the `Darkfoto.Engine.Native` reference:

```xml
    <ProjectReference Include="../Darkfoto.Editor/Darkfoto.Editor.csproj" />
```

Then:

```bash
cd C:/Repositories/Personal/darkfoto
dotnet sln darkfoto.sln add --include-references false src/Darkfoto.Editor/Darkfoto.Editor.csproj
git diff darkfoto.sln | grep '^+Project'
```

Expected: exactly one added `Project` line, `Darkfoto.Editor`, nested under the existing `src` folder.

- [ ] **Step 4: Build and run the shell-touching checks**

Build, then run every App namespace, `Darkfoto.App.Tests.Desktop` included, and `Darkfoto.GuiVerify.exe photo-reaches-canvas`.
Expected: 0 errors, 0 warnings; every run `failed: 0`; the totals are Task 1's minus `Architecture` (3), 2,993 in all; the GuiVerify check passes.

- [ ] **Step 5: Commit the move, then the formatting**

```bash
cd C:/Repositories/Personal/darkfoto
git add src/Darkfoto.Editor/Darkfoto.Editor.csproj
git commit -m "refactor: move the editor into Darkfoto.Editor" -m "The ten editor folders become a project of their own, so the compiler
proves the editor reaches no shell code (editor spec §3.6, §11.1).
Darkfoto.App.Tests keeps a temporary grant until its tests reach the
editor through the testing library." -- src tests darkfoto.sln
git show --stat HEAD | grep -c '\.claude/' || true
csharpier format src tests
pwsh build/verify-format.ps1
git commit -m "style: format the moved editor" -- src tests
```

Expected: the grep counts `0`; `formatting gate PASSED`; the second commit holds only csharpier's changes (using order and wrapping). If csharpier changed nothing, skip the second commit.

---

### Task 3: Create the testing library and move the shared fakes

**Files:**
- Create: `tests/Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj`, `tests/Darkfoto.Editor.Testing/EditorTestTheme.cs`, `tests/Darkfoto.Editor.Testing/Fakes/FakePlaceSourcePort.cs`
- Move: twenty files of `tests/Darkfoto.App.Tests/Fakes/` → `tests/Darkfoto.Editor.Testing/Fakes/`
- Modify: `tests/Darkfoto.App.Tests/Shell/PlaceFileCommandTests.cs` (the fake leaves it), the App tests' fake usings (the script), `tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj`, `darkfoto.sln`

**Interfaces:**
- Consumes: the editor project (Task 2).
- Produces: the testing library, the shared fakes and `EditorTestTheme` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Save and run the fakes script**

Save as `C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/move-fakes.sh`:

```bash
#!/usr/bin/env bash
# Run from the darkfoto root.
set -euo pipefail
A=tests/Darkfoto.App.Tests
T=tests/Darkfoto.Editor.Testing
mkdir -p "$T/Fakes"
for f in FakeAdjustmentPorts FakeClipboard FakeDevelopPort FakeDocumentSurface FakeDocumentTextPort \
  FakeEditorDocuments FakeEditorSettingsStore FakeExportPort FakeFontCatalog FakeFrameSource \
  FakeHistoryFeed FakeInpaintPort FakeLayerPorts FakePaintPort FakeSavePort FakeSelectionPort \
  FakeThumbnailRenderer FakeTransformPort HeadlessDrawingContext RecordingDrawingContext; do
  git mv "$A/Fakes/$f.cs" "$T/Fakes/$f.cs"
done
sed -i -E 's/\bDarkfoto\.App\.Tests\.Fakes\b/Darkfoto.Editor.Testing.Fakes/g' "$T"/Fakes/*.cs
# The two fakes that stay implement shell ports and keep their namespace.
grep -rlE --include='*.cs' --exclude-dir=bin --exclude-dir=obj 'Darkfoto\.App\.Tests\.Fakes' "$A" |
  grep -v "/Fakes/" |
  while read -r f; do
    sed -i -E \
      -e 's/\bDarkfoto\.App\.Tests\.Fakes\.(FakeDocumentSurface|FakeDevelopPort)\b/Darkfoto.Editor.Testing.Fakes.\1/g' \
      -e 's/\busing Darkfoto\.App\.Tests\.Fakes;/using Darkfoto.Editor.Testing.Fakes;/' \
      "$f"
    if grep -qE '\b(FakeRecoveryPort|FakeTabDocument)\b' "$f"; then
      sed -i -E '0,/\busing Darkfoto\.Editor\.Testing\.Fakes;/s//using Darkfoto.App.Tests.Fakes;\nusing Darkfoto.Editor.Testing.Fakes;/' "$f"
    fi
  done
```

Run it from the darkfoto root.
Expected: `ls tests/Darkfoto.App.Tests/Fakes` prints only `FakeRecoveryPort.cs FakeTabDocument.cs`.

- [ ] **Step 2: Extract FakePlaceSourcePort**

In `tests/Darkfoto.App.Tests/Shell/PlaceFileCommandTests.cs` delete everything from the doc comment that begins `/// Store-less uniform surfaces have no buffer references` (the `/// <summary>` line above it included) to the end of the file, so the file ends with the closing brace of the class before it. Create `tests/Darkfoto.Editor.Testing/Fakes/FakePlaceSourcePort.cs` with the deleted class, now public:

```csharp
using System.Collections.Immutable;
using Darkfoto.Editor.Ports;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkfoto.Editor.Testing.Fakes;

/// <summary>
/// Store-less uniform surfaces have no buffer references, so PlacedSourceResult.Dispose is a safe no-op
/// against this fake. Nothing here can observe the release; that is what the real-engine tests are for.
/// </summary>
public sealed class FakePlaceSourcePort : IPlaceSourcePort
{
    public int LoadCount { get; private set; }
    public int PlaceCount { get; private set; }
    public string? LastPath { get; private set; }

    /// <summary>Every path handed to <see cref="LoadAsync"/>, in call order — a caller that forwards a
    /// batch is only pinned by identity, never by a count that a repeated path also satisfies.</summary>
    public List<string> LoadedPaths { get; } = [];

    public IProgress<OperationProgress>? LastProgress { get; private set; }
    public IDocumentSurface? LastTarget { get; private set; }
    public TileSurface? LastSource { get; private set; }
    public string? LastLayerName { get; private set; }
    public SizeI SourceSize { get; set; } = new(8, 8);
    public ImmutableArray<ImportWarning> Warnings { get; set; } = [];
    public Exception? LoadThrows { get; set; }
    public Exception? PlaceThrows { get; set; }
    public CommandResult Result { get; set; } = CommandResult.Ok();

    /// <summary>Holds the decode open so a test can act while Place is suspended inside it.</summary>
    public Task? LoadGate { get; set; }

    /// <summary>
    /// Full control over timing, progress reporting and cancellation observation per call — the plain
    /// gate/throw fields above cannot simulate an in-flight decode that reports progress. Takes priority
    /// over <see cref="LoadGate"/> and <see cref="LoadThrows"/> when set, matching FakeDocumentOpenPort's
    /// AsyncSurfaceFactory shape.
    /// </summary>
    public Func<
        string,
        IProgress<OperationProgress>?,
        CancellationToken,
        Task<PlacedSourceResult>
    >? AsyncLoadFactory { get; set; }

    public async Task<PlacedSourceResult> LoadAsync(
        string path,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        LoadCount++;
        LastPath = path;
        LoadedPaths.Add(path);
        LastProgress = progress;
        if (AsyncLoadFactory is { } factory)
            return await factory(path, progress, ct).ConfigureAwait(false);
        if (LoadGate is { } gate)
            await gate.ConfigureAwait(false);
        if (LoadThrows is { } ex)
            throw ex;
        return new PlacedSourceResult(
            TileSurface.CreateUniform(SourceSize, TileFormat.Bgra8, 0ul),
            Warnings
        );
    }

    public Task<CommandResult> PlaceAsync(
        IDocumentSurface target,
        TileSurface source,
        string layerName,
        CancellationToken ct
    )
    {
        PlaceCount++;
        LastTarget = target;
        LastSource = source;
        LastLayerName = layerName;
        if (PlaceThrows is { } ex)
            return Task.FromException<CommandResult>(ex);
        return Task.FromResult(Result);
    }
}
```

- [ ] **Step 3: The theme for headless editor tests**

Create `tests/Darkfoto.Editor.Testing/EditorTestTheme.cs`:

```csharp
using Darkraise.Win32UI.Theming;

namespace Darkfoto.Editor.Testing;

/// <summary>
/// Several framework controls read <see cref="ThemeManager.Current"/> from their constructor, and it throws
/// until the theme is initialized; a headless suite never runs an application's bootstrap, so it calls this.
/// </summary>
public static class EditorTestTheme
{
    /// <summary>The density darkfoto ships with; the editor's layout facts were written against it.</summary>
    public const Density Density = Darkraise.Win32UI.Theming.Density.Compact;

    public static void Initialize() => ThemeManager.Initialize(AppTheme.Dark, density: Density);
}
```

- [ ] **Step 4: The project**

Create `tests/Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <!-- Not a test project (no .Tests suffix), so Directory.Build.props makes it IsAotCompatible:
       dfverify publishes AOT and may reference it (editor spec §3.1). -->
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkfoto.Editor/Darkfoto.Editor.csproj" />
    <ProjectReference Include="$(DarkraisePath)/tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj" />
  </ItemGroup>
</Project>
```

In `tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj` add, after the `Darkfoto.GuiVerify` reference:

```xml
    <ProjectReference Include="../Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj" />
```

Then `dotnet sln darkfoto.sln add --include-references false tests/Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj`.

- [ ] **Step 5: Build and run the App suite**

Build, then run every App namespace.
Expected: 0 errors, 0 warnings; every run `failed: 0`; the totals equal Task 2's (2,993).

- [ ] **Step 6: Commit, then format**

```bash
cd C:/Repositories/Personal/darkfoto
git add tests/Darkfoto.Editor.Testing
git commit -m "test: move the shared fakes into a testing library" -m "Darkfoto.Editor.Testing holds the fakes both suites use and the
theme initializer, as D-ED9 describes." -- tests darkfoto.sln
csharpier format tests
pwsh build/verify-format.ps1
git commit -m "style: format the moved fakes" -- tests
```

Expected: `formatting gate PASSED`; skip the second commit if csharpier changed nothing; the `test:` commit (`HEAD~1` if the style commit was made, otherwise `HEAD`) lists nothing under `.claude/` in `git show --stat`.

---

### Task 4: Create the editor test project and its assembly guard

**Files:**
- Create: `tests/Darkfoto.Editor.Tests/Darkfoto.Editor.Tests.csproj`, `tests/Darkfoto.Editor.Tests/Architecture/EditorAssemblyTests.cs`, `tests/Darkfoto.Editor.Tests/TestRecoveryRootInitializer.cs`, `tests/Darkfoto.Editor.Tests/TestRecoveryRootInitializerTests.cs`
- Modify: `darkfoto.sln`

**Interfaces:**
- Consumes: the editor project and the testing library (Tasks 2 and 3).
- Produces: the editor suite, `EditorAssemblyTests` and `TestRecoveryRootInitializer` (Contracts).

**Items:** 23

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: The project and the failing recovery-root test**

Create `tests/Darkfoto.Editor.Tests/Darkfoto.Editor.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <IsTestProject>true</IsTestProject>
    <OutputType>Exe</OutputType>
    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkfoto.Editor/Darkfoto.Editor.csproj" />
    <ProjectReference Include="../Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj" />
  </ItemGroup>
</Project>
```

Create `tests/Darkfoto.Editor.Tests/TestRecoveryRootInitializerTests.cs`:

```csharp
using Darkraise.Imaging;
using Xunit;

namespace Darkfoto.Editor.Tests;

public sealed class TestRecoveryRootInitializerTests
{
    [Fact]
    public void EnginesInThisSuiteRecoverUnderTheTempDirectory()
    {
        Assert.Equal(ImagingProcess.DefaultApplicationName, ImagingProcess.ApplicationName);

        string? root = Environment.GetEnvironmentVariable(
            TestRecoveryRootInitializer.RecoveryRootVariable
        );

        Assert.NotNull(root);
        Assert.StartsWith(Path.GetTempPath(), root, StringComparison.OrdinalIgnoreCase);
    }
}
```

and, so the test compiles before the redirect exists, a first `tests/Darkfoto.Editor.Tests/TestRecoveryRootInitializer.cs` holding only the variable name:

```csharp
using Darkraise.Imaging;

namespace Darkfoto.Editor.Tests;

internal static class TestRecoveryRootInitializer
{
    internal static string RecoveryRootVariable { get; } =
        ApplicationPaths.RecoveryRootVariable(ImagingProcess.DefaultApplicationName);
}
```

Then `dotnet sln darkfoto.sln add --include-references false tests/Darkfoto.Editor.Tests/Darkfoto.Editor.Tests.csproj`.

- [ ] **Step 2: Run it to see it fail**

Build, then run the Editor suite.
Expected: `total: 1`, `failed: 1`: `Assert.NotNull() Failure` (no redirect is set). If the variable is set in your environment the failure is the `StartsWith`; either way it fails.

- [ ] **Step 3: The redirect**

Replace `tests/Darkfoto.Editor.Tests/TestRecoveryRootInitializer.cs` with:

```csharp
using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;

namespace Darkfoto.Editor.Tests;

// Runs once at assembly load, before any test builds an engine. Every engine locks a session directory under
// its recovery root, and this suite configures no application name, so without the redirect each test engine
// would leave one under %LOCALAPPDATA%\darkraise-imaging\recovery. Darkraise.Imaging.Tests installs the same
// redirect.
internal static class TestRecoveryRootInitializer
{
    private static string? s_root;

    internal static string RecoveryRootVariable { get; } =
        ApplicationPaths.RecoveryRootVariable(ImagingProcess.DefaultApplicationName);

    [ModuleInitializer]
    internal static void RedirectRecoveryRoot()
    {
        // Before the redirect: the sweep captures the variable as this process inherited it.
        TempHygiene.SweepInBackground(TempHygieneOptions.Default);

        string root = Path.Combine(
            Path.GetTempPath(),
            "darkraise-imaging-test-recovery",
            Guid.NewGuid().ToString("N")
        );
        Environment.SetEnvironmentVariable(RecoveryRootVariable, root);
        s_root = root;
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => TryDeleteOwnRoot();
    }

    /// <summary>
    /// Best-effort and silent: a test run must not fail over a scratch directory it could not remove at
    /// exit. Whatever this misses, the next run's sweep collects.
    /// </summary>
    private static void TryDeleteOwnRoot()
    {
        if (s_root is not { Length: > 0 } root)
            return;
        try
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
```

- [ ] **Step 4: The assembly guard**

Create `tests/Darkfoto.Editor.Tests/Architecture/EditorAssemblyTests.cs`:

```csharp
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkfoto.Editor.Tests.Architecture;

// The rules that keep Darkfoto.Editor movable into the framework (editor spec §3.1): it references only .NET
// and the three framework assemblies it is built on, grants internals only to its testing library and its
// tests, calls only Windows system libraries, and never hooks a window's key events (D-ED5).
public sealed class EditorAssemblyTests
{
    private static readonly Assembly Editor = typeof(ImageEditorSession).Assembly;

    private static readonly string[] FrameworkAssemblies =
    [
        "Darkraise",
        "Darkraise.Imaging",
        "Darkraise.Win32UI",
    ];

    private static readonly string[] AllowedGrants =
    [
        "Darkfoto.App.Tests",
        "Darkfoto.Editor.Testing",
        "Darkfoto.Editor.Tests",
    ];

    private static readonly string[] AllowedNativeLibraries =
    [
        "GDI32",
        "KERNEL32",
        "SHELL32",
        "USER32",
    ];

    private const BindingFlags Declared =
        BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    // .NET is the shared framework this suite runs on, by file, not by name: a NuGet package named System.*
    // is not in it and fails here.
    [Fact]
    public void ReferencesOnlyDotNetAndTheFramework()
    {
        string runtime = RuntimeEnvironment.GetRuntimeDirectory();
        var names = Editor.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();
        Assert.Contains("Darkraise.Imaging", names);

        var offenders = names.Where(name =>
            !FrameworkAssemblies.Contains(name)
            && !File.Exists(Path.Combine(runtime, name + ".dll"))
        );

        Assert.Empty(offenders);
    }

    [Fact]
    public void GrantsInternalsOnlyToItsTestingLibraryAndTests()
    {
        var grants = Editor
            .GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(a => a.AssemblyName)
            .Order(StringComparer.Ordinal);

        Assert.Equal(AllowedGrants, grants);
    }

    [Fact]
    public void CallsOnlyWindowsSystemLibraries()
    {
        var libraries = Editor
            .GetTypes()
            .SelectMany(t => t.GetMethods(Declared))
            .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.Value)
            .OfType<string>()
            .Select(v => Path.GetFileNameWithoutExtension(v).ToUpperInvariant())
            .Distinct()
            .ToList();
        Assert.NotEmpty(libraries);

        Assert.All(libraries, library => Assert.Contains(library, AllowedNativeLibraries));
    }

    [Fact]
    public void NeverHooksAWindowsKeyEvents()
    {
        Assert.NotEmpty(WindowKeyHooks([typeof(HookingProbe)]));

        Assert.Empty(WindowKeyHooks(Editor.GetTypes()));
    }

    private sealed class HookingProbe
    {
        public static void Hook(Window window) => window.PreviewKeyDown += _ => false;
    }

    // Window.PreviewKeyDown is an event and Window.AppPreviewKeyDown a static property; a hook on either
    // takes every key from the host (D-ED5).
    private static SortedSet<string> WindowKeyHooks(IEnumerable<Type> types)
    {
        var hooks = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            foreach (var method in MethodsOf(type))
            {
                var body = method.GetMethodBody();
                if (body is null)
                    continue;
                foreach (var member in IlMembers(type, method, body.GetILAsByteArray() ?? []))
                {
                    if (
                        member
                            is MethodBase
                            {
                                Name: "add_PreviewKeyDown" or "set_AppPreviewKeyDown"
                            } called
                        && called.DeclaringType == typeof(Window)
                    )
                    {
                        hooks.Add(Outermost(type).FullName!);
                    }
                }
            }
        }
        return hooks;
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } declaring)
            type = declaring;
        return type;
    }

    private static IEnumerable<MethodBase> MethodsOf(Type type) =>
        type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    private static List<MemberInfo> IlMembers(Type type, MethodBase method, byte[] il)
    {
        var members = new List<MemberInfo>();
        Type[]? typeArguments = type.IsGenericType ? type.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        int position = 0;
        while (position < il.Length)
        {
            short value = il[position++];
            if (value == 0xFE)
                value = (short)(0xFE00 | il[position++]);
            var opCode = OpCodesByValue[value];
            int size = opCode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget
                or OperandType.ShortInlineI
                or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                _ => 4,
            };
            if (
                opCode.OperandType
                is OperandType.InlineType
                    or OperandType.InlineMethod
                    or OperandType.InlineField
                    or OperandType.InlineTok
            )
            {
                int token = BitConverter.ToInt32(il, position);
                if (type.Module.ResolveMember(token, typeArguments, methodArguments) is { } member)
                    members.Add(member);
            }
            position += size;
        }
        return members;
    }
}
```

- [ ] **Step 5: Run the suite, and prove the grant guard bites**

Build, then run the Editor suite.
Expected: `total: 5`, `failed: 0`.
Then delete the line `"Darkfoto.App.Tests",` from `AllowedGrants`, rebuild with `dotnet build tests/Darkfoto.Editor.Tests/Darkfoto.Editor.Tests.csproj -c Release -v q -nologo` and rerun: expected `failed: 1` (`GrantsInternalsOnlyToItsTestingLibraryAndTests`, the grant list differs). Restore the line, rebuild, rerun: `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.Editor.Tests
pwsh build/verify-format.ps1
git add tests/Darkfoto.Editor.Tests
git commit -m "test: guard the editor assembly's boundary" -m "The editor references only .NET and the framework, grants internals to
its testing library and tests, calls only Windows system libraries and
never hooks a window's keys (editor spec §3.1, §11.5). Its suite keeps
test engines off any real recovery root (§11.4)." -- tests darkfoto.sln
```

Expected: `formatting gate PASSED`; nothing under `.claude/` in the commit.

---

### Task 5: Sort the tests into the editor suite

**Files:**
- Move: 132 test files from `tests/Darkfoto.App.Tests/` to `tests/Darkfoto.Editor.Tests/` (the list in Step 1's script)
- Split: eight files, each staying in `tests/Darkfoto.App.Tests/` with the facts that need darkfoto and gaining a moved half in `tests/Darkfoto.Editor.Tests/` (the list in Step 2's script)
- Create: `tests/Darkfoto.Editor.Tests/ThemeInitializer.cs`
- Modify: `tests/Darkfoto.App.Tests/Shell/ToolOptionsBarViewTests.cs` (the staying half's empty tool context)

**Interfaces:**
- Consumes: the shared fakes, `EditorTestTheme` (Task 3); the editor suite (Task 4).
- Produces: the sorted suites; `ThemeInitializer` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

The rule (spec §11.2): a file moves when it names nothing but editor code, the engine, the framework and the shared fakes. `StarterPresetTests` and `ShortcutDocParser` are editor-only but read darkfoto's own content, so they stay; the fact in `ShortcutManagerTests` that reads `docs/shortcuts.md` stays with them.

- [ ] **Step 1: Move the whole files**

Save as `C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/move-tests.sh` and run it from the darkfoto root:

```bash
#!/usr/bin/env bash
# Run from the darkfoto root. Moves every editor-only test file whole, then fixes the moved files' namespaces.
set -euo pipefail
A=tests/Darkfoto.App.Tests
E=tests/Darkfoto.Editor.Tests
moved=()
while read -r src dest; do
  dest=${dest:-$src}
  mkdir -p "$(dirname "$E/$dest")"
  git mv "$A/$src" "$E/$dest"
  moved+=("$E/$dest")
done <<'LIST'
Canvas/AntsModelTests.cs
Canvas/AntsPaintingTests.cs
Canvas/CanvasControlTests.cs
Canvas/CanvasInputReducerTests.cs
Canvas/CanvasInputWiringTests.cs
Canvas/CanvasToolRoutingTests.cs
Canvas/CanvasViewStateTests.cs
Canvas/CaretBlinkTests.cs
Canvas/CompareBadgeTests.cs
Canvas/DocumentViewModeTests.cs
Canvas/DocumentWorkspaceTests.cs
Canvas/GridScaleTests.cs
Canvas/GuideOverlayTests.cs
Canvas/RefitOnArrangeTests.cs
Canvas/RulerScaleTests.cs
Canvas/SnapPolicyTests.cs
Canvas/ViewportFramePumpTests.cs
Canvas/ZoomLadderTests.cs
Controls/CanvasFocusTests.cs
Controls/ControlRowTests.cs
Controls/ValueFieldTests.cs
Develop/CropFrameMathTests.cs
Develop/DevelopCropControllerTests.cs
Dialogs/CanvasSizeDialogTests.cs
Dialogs/ExportAsDialogTests.cs
Dialogs/ExportAsViewModelOperationTrackerTests.cs
Dialogs/ExportAsViewModelTests.cs
Dialogs/ExportPresetTests.cs
Dialogs/FormLayoutTests.cs
Dialogs/ImageSizeDialogTests.cs
Dialogs/ImageSizeViewModelTests.cs
Dialogs/NewDocumentDialogTests.cs
Dialogs/NewDocumentViewModelTests.cs
Dialogs/TextPromptDialogTests.cs
Input/CommandDispatcherTests.cs
Input/KeyChordTextTests.cs
Input/ShortcutCaptureTests.cs
Input/ShortcutOverrideTests.cs
Input/ShortcutScopeInventoryTests.cs
Input/UnavailableTests.cs
Mvvm/ObservableObjectTests.cs
Panels/AdjustmentDefaultsTests.cs
Panels/AdjustmentFormSpecTests.cs
Panels/AdjustmentScrubBinderTests.cs
Panels/AdjustmentScrubIntegrationTests.cs
Panels/AdjustmentsPanelViewTests.cs
Panels/ClipToBelowTests.cs
Panels/ColorPanelViewModelTests.cs
Panels/ColorPanelViewTests.cs
Panels/ColorSquareControlTests.cs
Panels/ColorStateTests.cs
Panels/CurveEditorControlTests.cs
Panels/CurveModelTests.cs
Panels/DevelopPanelCropSectionTests.cs
Panels/DevelopPanelCropTests.cs
Panels/DevelopPanelViewModelCurveHslTests.cs
Panels/DevelopPanelViewModelDetailTests.cs
Panels/DevelopPanelViewModelOwnershipTests.cs
Panels/DevelopPanelViewModelTests.cs
Panels/DevelopPanelViewPresetsTests.cs
Panels/DevelopPanelViewTests.cs
Panels/DevelopPresetsViewModelTests.cs
Panels/GradientStopModelTests.cs
Panels/HistogramPainterTests.cs
Panels/HistoryPanelViewModelTests.cs
Panels/HistoryPanelViewTests.cs
Panels/LayerMaskViewModelTests.cs
Panels/LayerOperationsTests.cs
Panels/LayerPlannersTests.cs
Panels/LayerThumbnailQueueTests.cs
Panels/LayerTreeProjectionTests.cs
Panels/LayersPanelStripTests.cs
Panels/LayersPanelViewModelTests.cs
Panels/LayersPanelViewTests.cs
Panels/PropertiesPanelViewModelTests.cs
Panels/PropertiesPanelViewTests.cs
Panels/RecordingDevelopPort.cs
Ports/DocumentDevelopPortTests.cs
Ports/DocumentInpaintPortTests.cs
Ports/DocumentTextPortTests.cs
Ports/DocumentTransformPortTests.cs
Ports/FontCatalogPortTests.cs
Ports/GradientSessionTests.cs
Ports/GuideRoundTripTests.cs
Ports/LayerRowInfoAdjustmentTests.cs
Ports/PaintPortTests.cs
Ports/QuickMaskPortTests.cs
Ports/SaveOutcomeTests.cs
Ports/SelectionPortTests.cs
Ports/ShapeRoundTripTests.cs
Ports/TextRoundTripTests.cs
Tools/BrushOutlineTests.cs
Tools/BrushResizeTests.cs
Tools/BrushToolControllerTests.cs
Tools/BucketAndGradientToolTests.cs
Tools/CloneToolControllerTests.cs
Tools/CropFrameOverlayTests.cs
Tools/CropToolControllerTests.cs
Tools/EyedropperToolControllerTests.cs
Tools/LassoToolControllerTests.cs
Tools/MarqueeToolControllerTests.cs
Tools/MoveToolControllerTests.cs
Tools/QuickMaskToggleTests.cs
Tools/SelectionModeStateTests.cs
Tools/ShapeOptionsViewModelTests.cs
Tools/ShapesToolControllerTests.cs
Tools/SnappingToolTests.cs
Tools/SpotHealToolControllerTests.cs
Tools/ToolContextTests.cs
Tools/ToolManagerControllerTests.cs
Tools/ToolManagerTests.cs
Tools/TransformHandlesTests.cs
Tools/TypeToolControllerTests.cs
Tools/WandToolControllerTests.cs
Editor/EditorStatusTests.cs EditorStatusTests.cs
Editor/EditorTestHost.cs EditorTestHost.cs
Editor/ImageCommandRegistrarTests.cs ImageCommandRegistrarTests.cs
Editor/ImageEditorSessionTests.cs ImageEditorSessionTests.cs
Editor/ImageEditorWorkspaceTests.cs ImageEditorWorkspaceTests.cs
Editor/MinimalHostTests.cs MinimalHostTests.cs
Editor/WorkspaceKeyTests.cs WorkspaceKeyTests.cs
Services/ClipboardServiceTests.cs ClipboardServiceTests.cs
Services/OperationTrackerTests.cs OperationTrackerTests.cs
Shell/AddAdjustmentLayerCommandTests.cs AddAdjustmentLayerCommandTests.cs
Shell/AdjustmentCoordinatorTests.cs AdjustmentCoordinatorTests.cs
Shell/AdjustmentSelectionTests.cs AdjustmentSelectionTests.cs
Shell/ClipboardCommandTests.cs ClipboardCommandTests.cs
Shell/FreeTransformControllerTests.cs FreeTransformControllerTests.cs
Shell/InpaintRunnerTests.cs InpaintRunnerTests.cs
Shell/PanelRegionTests.cs PanelRegionTests.cs
Shell/SelectionCommandTests.cs SelectionCommandTests.cs
Shell/ToolRailViewTests.cs ToolRailViewTests.cs
LIST
for f in "${moved[@]}"; do
  sed -i -E 's/\bDarkfoto\.App\.Tests\b/Darkfoto.Editor.Tests/g' "$f"
  sed -i -E 's/^namespace Darkfoto\.Editor\.Tests\.(Shell|Services|Editor);/namespace Darkfoto.Editor.Tests;/' "$f"
  sed -i -E "1s#// tests/Darkfoto\.App\.Tests/[^ ]*\.cs\$#// $f#" "$f"
done
```

- [ ] **Step 2: Split the eight mixed files**

Save the splitter as `C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/split-facts.py`:

```python
"""Split one xUnit test class by fact.

usage: python -I split-facts.py <source> <moved-out> <StayingFact>...

The named facts, with the attributes and doc comments above them, stay in <source>. Every other fact is
written to <moved-out>. A member that is not a fact (a helper, field or constructor) is copied into each half
whose members reference it by name, transitively, and the constructor goes to both. The text before the
class body (usings, namespace, the class's own comment and declaration) is copied to both halves unchanged.
The file must hold one top-level type whose members are separated by blank lines.
"""

import re
import sys

STRING = re.compile(r'"(?:\\.|[^"\\])*"')
CHAR = re.compile(r"'(?:\\.|[^'\\])'")
DECLARATION = re.compile(r"\b([A-Z][A-Za-z0-9_]*)\s*(?:<[^>()]*>)?\s*\(")
FIELD = re.compile(r"\b([A-Z][A-Za-z0-9_]*)\s*(?:=|;|\{\s*get|=>)")


def members(lines):
    """The class-body line where the type opens, and its members as [first, last] line ranges."""
    depth = 0
    found = []
    current = None
    opened = None
    for i, raw in enumerate(lines):
        code = CHAR.sub("''", STRING.sub('""', raw)).split("//", 1)[0]
        stripped = raw.strip()
        if depth == 1 and opened is not None:
            if stripped == "":
                if current:
                    found.append(current)
                    current = None
            elif not (stripped == "}" and current is None):
                if current is None:
                    current = [i, i]
        for ch in code:
            if ch == "{":
                depth += 1
                if depth == 1 and opened is None:
                    opened = i
            elif ch == "}":
                depth -= 1
        if current is not None:
            if depth >= 1:
                current[1] = i
            if depth == 0:
                found.append(current)
                current = None
    return opened, found


def name_of(lines, first, last):
    for j in range(first, last + 1):
        s = lines[j].strip()
        if s == "" or s.startswith(("[", "///", "//")):
            continue
        m = DECLARATION.search(s) or FIELD.search(s)
        return m.group(1) if m else "?"
    return "?"


def main():
    source, moved_out, *staying = sys.argv[1:]
    with open(source, encoding="utf-8-sig") as f:
        lines = f.read().split("\n")
    opened, ranges = members(lines)
    parts = [(a, b, name_of(lines, a, b)) for a, b in ranges]
    type_name = re.search(r"class\s+(\w+)", "\n".join(lines[: opened + 1])).group(1)

    def text(a, b):
        return "\n".join(lines[a : b + 1])

    def is_fact(a, b):
        return any(re.match(r"\s*\[(Fact|Theory)\b", lines[j]) for j in range(a, b + 1))

    facts = [p for p in parts if is_fact(p[0], p[1])]
    helpers = [p for p in parts if not is_fact(p[0], p[1])]
    unknown = set(staying) - {p[2] for p in facts}
    if unknown:
        sys.exit(f"not a fact of {source}: {sorted(unknown)}")

    def closure(seed):
        chosen = list(seed)
        grew = True
        while grew:
            grew = False
            body = "\n".join(text(a, b) for a, b, _ in chosen)
            for h in helpers:
                if h not in chosen and (
                    h[2] == type_name or re.search(r"\b" + re.escape(h[2]) + r"\b", body)
                ):
                    chosen.append(h)
                    grew = True
        return sorted(chosen)

    stay = closure([p for p in facts if p[2] in staying])
    move = closure([p for p in facts if p[2] not in staying])
    head = "\n".join(lines[: opened + 1])
    tail = "\n".join(lines[max(i for i, l in enumerate(lines) if l.strip() == "}") :])

    def write(path, part):
        body = "\n\n".join(text(a, b) for a, b, _ in part)
        with open(path, "w", encoding="utf-8", newline="") as f:
            f.write(head + "\n" + body + "\n" + tail)

    write(source, stay)
    write(moved_out, move)
    print(f"{source}: stays {len([p for p in stay if p in facts])}, moves {len([p for p in move if p in facts])}")


if __name__ == "__main__":
    main()
```

and the driver as `C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/split-tests.sh`:

```bash
#!/usr/bin/env bash
# Run from the darkfoto root: bash split-tests.sh <path to split-facts.py>
set -euo pipefail
SPLIT=$1
A=tests/Darkfoto.App.Tests
E=tests/Darkfoto.Editor.Tests
split() {
  local src=$1 dest=$2
  shift 2
  mkdir -p "$(dirname "$E/$dest")"
  python -I "$SPLIT" "$A/$src" "$E/$dest" "$@"
  sed -i -E \
    -e 's/\bDarkfoto\.App\.Tests\b/Darkfoto.Editor.Tests/g' \
    -e 's/^namespace Darkfoto\.Editor\.Tests\.Shell;/namespace Darkfoto.Editor.Tests;/' \
    -e '/^using Darkfoto\.App\.(Shell|Services)(\.[A-Za-z.]+)?;/d' \
    -e '/^using Darkfoto\.Verification;/d' \
    -e '/^using Darkfoto\.Editor\.Tests\.Shell;/d' \
    -e "1s#// tests/Darkfoto\.App\.Tests/[^ ]*\.cs\$#// $E/$dest#" \
    "$E/$dest"
}
split Input/ShortcutManagerTests.cs Input/ShortcutManagerTests.cs \
  UserOverride_BeatsTheDefault_AndTravelsThroughPreferences \
  ShortcutsDoc_MatchesDefaultTable_InBothDirections
split Tools/CropOptionsViewModelTests.cs Tools/CropOptionsViewModelTests.cs \
  LoadAndPersist_RoundTripThroughTheirOwnSlot_WithoutDisturbingOthers
split Tools/TextOptionsViewModelTests.cs Tools/TextOptionsViewModelTests.cs \
  ItPersistsIntoItsOwnSlot_AndComesBack
split Tools/ToolOptionsTests.cs Tools/ToolOptionsTests.cs \
  BrushOptions_PersistAcrossReload_WithoutDisturbingTheRestOfTheFile \
  PersistingOneTool_DoesNotClobberAnother \
  SpotHealOptions_PersistInTheirOwnSlot \
  HealingBrushOptions_PersistInTheirOwnSlot_AndLeaveTheCloneStampsAlone
split Dialogs/FillViewModelTests.cs Dialogs/FillViewModelTests.cs \
  TheCommandIsRegisteredAndNeedsALayer
split Tools/PencilToolTests.cs Tools/PencilToolTests.cs \
  PencilAndBrushSizes_RoundTripIndependently
split Input/TextInputFocusTests.cs Input/TextInputFocusTests.cs \
  WithATextFieldFocused_TheBrushChordDoesNotSwitchTools \
  WithNothingFocused_TheBrushChordStillSelectsTheBrush \
  CtrlChordsStayLive_WhileATextFieldHasFocus \
  WithTheTypeToolTypingOnTheCanvas_TheShellSuppressesTheBrushChord
split Shell/ToolOptionsBarViewTests.cs ToolOptionsBarViewTests.cs \
  WithNoDocumentOpen_ThereIsNoViewSwitcher \
  TheViewSwitcherOpensOnTheActiveDocumentsOwnView \
  ChoosingDevelopRunsTheCommand_RatherThanWritingTheViewModeItself \
  TheViewSwitcherFollowsTheCommandWhenItIsRunFromTheMenu \
  TheViewSwitcherRepointsOnATabSwitch \
  InDevelopTheBandOffersResetAndEditInEditor \
  TheViewSwitcherSurvivesAWindowTooNarrowForTheOptions
```

Run from the darkfoto root: `bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/split-tests.sh C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/split-facts.py`.
Expected output, one line per file: `ShortcutManagerTests.cs: stays 2, moves 16`, `CropOptionsViewModelTests.cs: stays 1, moves 7`, `TextOptionsViewModelTests.cs: stays 1, moves 8`, `ToolOptionsTests.cs: stays 4, moves 5`, `FillViewModelTests.cs: stays 1, moves 6`, `PencilToolTests.cs: stays 1, moves 4`, `TextInputFocusTests.cs: stays 4, moves 5`, `ToolOptionsBarViewTests.cs: stays 7, moves 35`. A different count, or a `not a fact` exit, is a stop-and-report.

- [ ] **Step 3: The editor suite's theme initializer**

Create `tests/Darkfoto.Editor.Tests/ThemeInitializer.cs`:

```csharp
using System.Runtime.CompilerServices;
using Darkfoto.Editor.Testing;

namespace Darkfoto.Editor.Tests;

internal static class ThemeInitializer
{
    [ModuleInitializer]
    internal static void Initialize() => EditorTestTheme.Initialize();
}
```

- [ ] **Step 4: Give the staying view-switch facts their own empty tool context**

The staying half of `tests/Darkfoto.App.Tests/Shell/ToolOptionsBarViewTests.cs` builds its tool manager from `ToolContextTests.EmptyContext()`, which moved with `ToolContextTests`. In that file:
- replace `new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());` with `new ToolManager(new CommandDispatcher(), EmptyContext());`;
- add, directly after the closing brace of `NewAttachedManager`, a copy of the moved helper:

```csharp

    private static ToolContext EmptyContext() =>
        new(
            () => new CanvasViewState(1.0, new PointD(0, 0)),
            _ => { },
            new ToolColorState(),
            () => null,
            () => null
        );
```

- delete `using Darkfoto.App.Tests.Tools;` and add `using Darkraise.Imaging.Primitives;`.

- [ ] **Step 5: Build, count and run both suites**

Build, then count each suite with `--list-tests`.
Expected: 0 errors, 0 warnings. App: 1,109, per namespace (root) 19, Desktop 1, Develop 2, Diagnostics 30, Dialogs 69, Input 6, Ports 35, Preferences 81, Services 101, Shell 713, Spikes 15, Startup 14, Tools 13, Verification 10. Editor: 1,889, per namespace (root) 267, Architecture 4, Canvas 225, Controls 38, Develop 21, Dialogs 153, Input 122, Mvvm 1, Panels 578, Ports 62, Tools 418. Together 2,998: Task 4's 2,998 (2,993 + 5) unchanged. Any other count is a stop-and-report.
Then run every App namespace and the Editor suite. Expected: every run `failed: 0`.

- [ ] **Step 6: Commit, then format**

```bash
cd C:/Repositories/Personal/darkfoto
git add tests/Darkfoto.Editor.Tests
git commit -m "test: sort the editor's tests into their own suite" -m "A test moves when it needs only editor code; a test that builds
darkfoto's shell, persists through its preferences or reads its
content stays (editor spec §11.2). Eight files are split by fact." -- tests
csharpier format tests
pwsh build/verify-format.ps1
git commit -m "style: format the sorted tests" -- tests
```

Expected: `formatting gate PASSED`; skip the second commit if csharpier changed nothing; nothing under `.claude/` in either commit.

---

### Task 6: Route the staying tests through drivers and end the temporary grant

**Files:**
- Create: twelve files in `tests/Darkfoto.Editor.Testing/Drivers/` (Step 3)
- Modify: `src/Darkfoto.Editor/Darkfoto.Editor.csproj` (the temporary grant goes), `tests/Darkfoto.Editor.Tests/Architecture/EditorAssemblyTests.cs` (`AllowedGrants`), and 15 files in `tests/Darkfoto.App.Tests/Shell/` (Step 4's script)

**Interfaces:**
- Consumes: the temporary grant (Task 2), `EditorAssemblyTests` (Task 4), the sorted suites (Task 5).
- Produces: the drivers (Contracts); from here the editor grants internals only to its testing library and tests.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: End the grant**

In `src/Darkfoto.Editor/Darkfoto.Editor.csproj` delete the temporary-grant comment and `<InternalsVisibleTo Include="Darkfoto.App.Tests" />`. In `tests/Darkfoto.Editor.Tests/Architecture/EditorAssemblyTests.cs` delete the line `"Darkfoto.App.Tests",` from `AllowedGrants`.

- [ ] **Step 2: See the staying tests fail to compile**

Build.
Expected: FAIL. Every error is in `tests/Darkfoto.App.Tests/Shell/` and is CS0117, CS1061 or CS1729 on one of the 29 internal members the drivers forward: `CanvasControl.HandleMouseDown`, `HandleMouseMove`, `HandleMouseUp`, `HandleKeyUp`, `HandleLostFocus`, `InvalidateOverlay`, `OverlayRepaintCount`; `RulerControl.HandleMouseDown`, `HandleMouseMove`, `HandleMouseUp`; `LayersTreeView.MouseDownForTest`; `DevelopSessionCoordinator.DrainForTest`, `RecapturedNotice`; `FreeTransformController.GrabRadiusForTest`; `ToolOptionsBarView.ControlsForTest`, `ViewSwitcherGroupName`, `DevelopResetText`, `DevelopCommitText`; `ToolRailView.IsQuickMaskHighlightedForTest`; `DevelopPanelView.SlidersForTest`, `SliderForTest`, `PresetListForTest`; `PropertiesPanelView.SlidersForTest`, `LabelsForTest`; `ColorPanelView.SetHexForTest`, `ControlForTest`; `QuickMaskToggle.FinishingStroke`, `OtherToolRefused`; and the three-argument `EngineDocumentOpenPort` constructor. List the files with errors and compare them with the 15 names in Step 4's loop (`ColorPanelWiringTests` … `ToolOptionsBarViewTests`): they must be the same set. An error of any other kind, outside that folder, or in a file not in the loop, is a stop-and-report.

- [ ] **Step 3: The drivers**

Create each file in `tests/Darkfoto.Editor.Testing/Drivers/`:

`CanvasControlDriver.cs`:

```csharp
using Darkfoto.Editor.Canvas;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.Editor.Testing;

/// <summary>
/// The canvas's internal input seams for tests outside the editor (editor spec D-ED9). Each forward keeps
/// the internal member's name, so a call site reads the same here as in the editor's own tests, where the
/// internal member binds first.
/// </summary>
public static class CanvasControlDriver
{
    public static void HandleMouseDown(
        this CanvasControl canvas,
        MouseButton button,
        int x,
        int y
    ) => canvas.HandleMouseDown(button, x, y);

    public static void HandleMouseMove(this CanvasControl canvas, int x, int y) =>
        canvas.HandleMouseMove(x, y);

    public static void HandleMouseUp(this CanvasControl canvas, MouseButton button, int x, int y) =>
        canvas.HandleMouseUp(button, x, y);

    public static void HandleKeyUp(this CanvasControl canvas, int keyCode) =>
        canvas.HandleKeyUp(keyCode);

    public static void HandleLostFocus(this CanvasControl canvas) => canvas.HandleLostFocus();

    public static void InvalidateOverlay(this CanvasControl canvas) => canvas.InvalidateOverlay();

    public static int OverlayRepaintCount(this CanvasControl canvas) => canvas.OverlayRepaintCount;
}
```

`ColorPanelViewDriver.cs`:

```csharp
using Darkfoto.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.Editor.Testing;

/// <summary>The Color panel's internal hex entry and control lookup (D-ED9).</summary>
public static class ColorPanelViewDriver
{
    public static void SetHexForTest(IDisposable attachment, string hex) =>
        ColorPanelView.SetHexForTest(attachment, hex);

    public static Control? ControlForTest(Panel host, string name) =>
        ColorPanelView.ControlForTest(host, name);
}
```

`DevelopPanelViewDriver.cs`:

```csharp
using Darkfoto.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.Editor.Testing;

/// <summary>The Develop panel's internal control lookups (D-ED9).</summary>
public static class DevelopPanelViewDriver
{
    public static IEnumerable<PanelSlider> SlidersForTest(Panel host) =>
        DevelopPanelView.SlidersForTest(host);

    public static PanelSlider SliderForTest(Panel host, string label) =>
        DevelopPanelView.SliderForTest(host, label);

    public static ListBox PresetListForTest(Panel host) => DevelopPanelView.PresetListForTest(host);
}
```

`DevelopSessionCoordinatorDriver.cs`:

```csharp
namespace Darkfoto.Editor.Testing;

/// <summary>The develop coordinator's internal seams, forwarded under their own names (D-ED9).</summary>
public static class DevelopSessionCoordinatorDriver
{
    public const string RecapturedNotice = DevelopSessionCoordinator.RecapturedNotice;

    public static Task DrainForTest(this DevelopSessionCoordinator coordinator) =>
        coordinator.DrainForTest();
}
```

`EngineDocumentOpenPortDriver.cs`:

```csharp
using Darkfoto.Editor.Ports;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Dcp;

namespace Darkfoto.Editor.Testing;

/// <summary>The open port's internal camera-profile scan seam (D-ED9).</summary>
public static class EngineDocumentOpenPortDriver
{
    public static EngineDocumentOpenPort Create(
        EngineRuntime engine,
        Action<Action>? post,
        Func<Task<CameraProfileStore>> scanCameraProfilesAsync
    ) => new(engine, post, scanCameraProfilesAsync);
}
```

`FreeTransformControllerDriver.cs`:

```csharp
namespace Darkfoto.Editor.Testing;

/// <summary>The free transform's internal grab radius, read through a method (D-ED9).</summary>
public static class FreeTransformControllerDriver
{
    public static double GrabRadiusForTest(this FreeTransformController controller) =>
        controller.GrabRadiusForTest;
}
```

`LayersTreeViewDriver.cs`:

```csharp
using Darkfoto.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.Editor.Testing;

/// <summary>The Layers tree's internal press seam, forwarded under its own name (D-ED9).</summary>
public static class LayersTreeViewDriver
{
    public static void MouseDownForTest(
        this LayersTreeView tree,
        MouseButton button,
        int x,
        int y,
        bool ctrl = false,
        bool shift = false
    ) => tree.MouseDownForTest(button, x, y, ctrl, shift);
}
```

`PropertiesPanelViewDriver.cs`:

```csharp
using Darkfoto.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.Editor.Testing;

/// <summary>The Properties panel's internal control lookups (D-ED9).</summary>
public static class PropertiesPanelViewDriver
{
    public static IEnumerable<PanelSlider> SlidersForTest(Panel host) =>
        PropertiesPanelView.SlidersForTest(host);

    public static IEnumerable<Label> LabelsForTest(Panel host) =>
        PropertiesPanelView.LabelsForTest(host);
}
```

`QuickMaskToggleDriver.cs`:

```csharp
using Darkfoto.Editor.Tools;

namespace Darkfoto.Editor.Testing;

/// <summary>Quick Mask's internal status messages (D-ED9).</summary>
public static class QuickMaskToggleDriver
{
    public const string FinishingStroke = QuickMaskToggle.FinishingStroke;

    public const string OtherToolRefused = QuickMaskToggle.OtherToolRefused;
}
```

`RulerControlDriver.cs`:

```csharp
using Darkfoto.Editor.Canvas;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.Editor.Testing;

/// <summary>The ruler band's internal guide-drag seams, forwarded under their own names (D-ED9).</summary>
public static class RulerControlDriver
{
    public static void HandleMouseDown(this RulerControl ruler, MouseButton button, int x, int y) =>
        ruler.HandleMouseDown(button, x, y);

    public static void HandleMouseMove(this RulerControl ruler, int x, int y) =>
        ruler.HandleMouseMove(x, y);

    public static void HandleMouseUp(this RulerControl ruler, MouseButton button, int x, int y) =>
        ruler.HandleMouseUp(button, x, y);
}
```

`ToolOptionsBarViewDriver.cs`:

```csharp
using Darkraise.Win32UI.Controls;

namespace Darkfoto.Editor.Testing;

/// <summary>The options bar's internal names and control walk (D-ED9).</summary>
public static class ToolOptionsBarViewDriver
{
    public const string ViewSwitcherGroupName = ToolOptionsBarView.ViewSwitcherGroupName;

    public const string DevelopResetText = ToolOptionsBarView.DevelopResetText;

    public const string DevelopCommitText = ToolOptionsBarView.DevelopCommitText;

    public static IReadOnlyList<T> ControlsForTest<T>(ToolOptionsBar bar)
        where T : Control => ToolOptionsBarView.ControlsForTest<T>(bar);
}
```

`ToolRailViewDriver.cs`:

```csharp
namespace Darkfoto.Editor.Testing;

/// <summary>The tool rail's internal Quick Mask highlight (D-ED9).</summary>
public static class ToolRailViewDriver
{
    public static bool IsQuickMaskHighlightedForTest(ToolRail rail) =>
        ToolRailView.IsQuickMaskHighlightedForTest(rail);
}
```

- [ ] **Step 4: Route the call sites**

Save as `C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3/route-drivers.sh` and run it from the darkfoto root:

```bash
#!/usr/bin/env bash
# Run from the darkfoto root, after the driver classes exist.
set -euo pipefail
A=tests/Darkfoto.App.Tests
find "$A" -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -print0 |
  xargs -0 sed -i -E \
    -e 's/\bToolOptionsBarView\.(ControlsForTest|ViewSwitcherGroupName|DevelopResetText|DevelopCommitText)\b/ToolOptionsBarViewDriver.\1/g' \
    -e 's/\bToolRailView\.IsQuickMaskHighlightedForTest\b/ToolRailViewDriver.IsQuickMaskHighlightedForTest/g' \
    -e 's/\bDevelopPanelView\.(SlidersForTest|SliderForTest|PresetListForTest)\b/DevelopPanelViewDriver.\1/g' \
    -e 's/\bPropertiesPanelView\.(SlidersForTest|LabelsForTest)\b/PropertiesPanelViewDriver.\1/g' \
    -e 's/\bColorPanelView\.(SetHexForTest|ControlForTest)\b/ColorPanelViewDriver.\1/g' \
    -e 's/\bQuickMaskToggle\.(FinishingStroke|OtherToolRefused)\b/QuickMaskToggleDriver.\1/g' \
    -e 's/\bDevelopSessionCoordinator\.RecapturedNotice\b/DevelopSessionCoordinatorDriver.RecapturedNotice/g' \
    -e 's/\.GrabRadiusForTest\b/.GrabRadiusForTest()/g' \
    -e 's/\.OverlayRepaintCount\b/.OverlayRepaintCount()/g'
sed -i 's/new EngineDocumentOpenPort(/EngineDocumentOpenPortDriver.Create(/' \
  "$A/Shell/ShellTestHost.cs" "$A/Shell/DevelopSessionTests.cs"
for f in ColorPanelWiringTests DevelopChromeAndNoticeTests DevelopCommandTests DevelopHoverLifetimeTests \
  DevelopSessionTests DevelopUndoTests EditInEditorTests GuideGestureTests LayerOperationCommandTests \
  PropertiesPanelDocumentSyncTests ShellCommandsTests ShellQuickMaskTests ShellTestHost \
  ShellWindowBuilderTests ToolOptionsBarViewTests; do
  sed -i -E '0,/\busing Darkfoto\.Editor/s//using Darkfoto.Editor.Testing;\n&/' "$A/Shell/$f.cs"
done
```

- [ ] **Step 5: Build, count and run both suites**

Build.
Expected: 0 errors, 0 warnings. The `--list-tests` counts equal Task 5's (App 1,109, Editor 1,889). Run every App namespace and the Editor suite: every run `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add tests/Darkfoto.Editor.Testing/Drivers
git commit -m "test: reach editor internals through drivers" -m "Darkfoto.App.Tests loses its grant: its tests drive the editor through
one-line forwards in Darkfoto.Editor.Testing (D-ED9, editor spec
§11.3), so the compiler now proves no darkfoto code reaches an editor
internal." -- src tests
```

Expected: `formatting gate PASSED`; nothing under `.claude/` in the commit.

---

### Task 7: Point CI and the startup-path gate at the editor

**Files:**
- Modify: `.github/workflows/build-test.yml` (one step), `build/verify-startup-path.ps1` (line 7)

**Interfaces:**
- Consumes: the editor project and suite (Tasks 2 and 4).
- Produces: nothing later tasks consume.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Show the gate misses the editor**

```bash
cd C:/Repositories/Personal/darkfoto
printf '// probe\nclass Probe { object F = "InstalledFontCollection"; }\n' > src/Darkfoto.Editor/StartupPathProbe.cs
pwsh build/verify-startup-path.ps1; echo "exit $?"
```

Expected: `NFR-02 startup-path gate PASSED`, `exit 0`: the gate does not see the editor's folder.

- [ ] **Step 2: Widen it**

In `build/verify-startup-path.ps1` replace

```powershell
$files = Get-ChildItem -Path "$root/src/Darkfoto.App" -Recurse -Filter *.cs -File |
```

with

```powershell
$files = Get-ChildItem -Path "$root/src/Darkfoto.App", "$root/src/Darkfoto.Editor" -Recurse -Filter *.cs -File |
```

Run `pwsh build/verify-startup-path.ps1; echo "exit $?"`. Expected: it prints the probe's line and fails, `exit 1`. Then `rm src/Darkfoto.Editor/StartupPathProbe.cs` and rerun: `NFR-02 startup-path gate PASSED`, `exit 0`.

- [ ] **Step 3: Run the editor suite in CI**

In `.github/workflows/build-test.yml`, directly after the `App tests (non-desktop subset)` step, add:

```yaml
      - name: Editor tests
        run: dotnet test tests/Darkfoto.Editor.Tests -c Release --no-build
```

Check: `grep -n -A1 "Editor tests" .github/workflows/build-test.yml` shows the step with the same indentation as its neighbours. The editor suite has no `RequiresDesktop` facts (`grep -rl RequiresDesktop tests/Darkfoto.Editor.Tests` prints nothing), so it needs no filter. CI itself runs only after the owner pushes.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
git status --short -- src/Darkfoto.Editor | grep -c StartupPathProbe || true
git commit -m "ci: run the editor tests and scan its code" -- .github/workflows/build-test.yml build/verify-startup-path.ps1
```

Expected: the grep counts `0` (the probe is gone); nothing under `.claude/` in the commit.

---

### Task 8: Phase 2a-3 checkpoint

**Files:**
- Create: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/notes/2026-10-06-imaging-2a3-checkpoint.md`
- Modify: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md` (one sentence, register row 33)
- Modify: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/registers/2026-10-05-imaging-programme.md` (through `scripts/register` only)

**Interfaces:**
- Consumes: everything above.
- Produces: the phase checkpoint.

**Items:** 33

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 1 = 3

- [ ] **Step 1: darkfoto's suites, counted**

Build darkfoto, then run every App namespace, the Editor suite, the Native suite and the Verification suite (Global Constraints), and count each with `--list-tests`.
Expected: every run `failed: 0` (Native: 28 passed, 1 skipped). App 1,109 and Editor 1,889 per namespace as Task 5 lists; Native 29; Verification 53. Any other difference is a finding: report it.
Then `ls "$LOCALAPPDATA/darkraise-imaging" 2>/dev/null | wc -l` prints `0`: the editor suite left nothing under a real recovery root.

- [ ] **Step 2: The gates, GuiVerify and AOT**

From the darkfoto root: `pwsh build/verify-format.ps1`, `pwsh build/verify-register.ps1`, `pwsh build/verify-licenses.ps1`, `pwsh build/verify-startup-path.ps1`, `pwsh build/verify-aot.ps1` (timeout 1800 s), then `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe` with no argument (every check; timeout 1800 s; nothing else running).
Expected: every gate passes; GuiVerify exits 0 with every check passed (57 at `96dcb0ea`).

- [ ] **Step 3: The framework did not change**

```bash
git -C C:/Repositories/Personal/darkraise-framework status --short -- src tests
git -C C:/Repositories/Personal/darkraise-framework log --oneline -1 -- src tests
```

Expected: the first prints nothing; the second prints `1ab1f0a8 test(imaging): pin a named engine's wiring`, the framework's last source change, made in phase 2a-1. That is why this phase reruns neither the framework's suites nor the modder's regression: nothing they build changed (spec §11.10).

- [ ] **Step 4: Timing against the baseline build, in alternating pairs**

Build the baseline beside the working tree, without touching it:

```bash
S=C:/Users/Darkraise/AppData/Local/Temp/imaging-2a3-baseline
git -C C:/Repositories/Personal/darkfoto worktree add --detach $S/darkfoto 96dcb0ea
printf '<Project>\n  <PropertyGroup>\n    <DarkraisePath>%s</DarkraisePath>\n  </PropertyGroup>\n</Project>\n' "C:/Repositories/Personal/darkraise-framework" > $S/darkfoto/Directory.Build.local.props
dotnet build $S/darkfoto/tests/Darkfoto.GuiVerify/Darkfoto.GuiVerify.csproj -c Release -v q -nologo
dotnet build $S/darkfoto/tests/Darkfoto.Benchmarks/Darkfoto.Benchmarks.csproj -c Release -v q -nologo
```

(The projects are built one by one because the solution's sibling `..\darkraise-framework` paths do not exist under the temp directory.) Then alternate three times: the baseline's `Darkfoto.GuiVerify.exe tab-switch-timing`, then this branch's; and three times: the baseline's `dfverify.exe bench develop.scrub develop.scrub.detail`, then this branch's.
Expected: for the tab-switch median and for each `develop.scrub` row, this branch's median of three is within 5% of the baseline's median of three, or within the baseline's own spread across its three runs when that is wider (spec §5.1). A row outside the allowance is a finding to report, not to tune.
Then remove the worktree: `git -C C:/Repositories/Personal/darkfoto worktree remove --force $S/darkfoto` (if it reports "Filename too long", delete the directory with `pwsh -NoProfile -Command "Remove-Item -LiteralPath ('\\?\' + '<the directory, backslashed>') -Recurse -Force"` and run `git -C C:/Repositories/Personal/darkfoto worktree prune`).

- [ ] **Step 5: Clear processes and build servers**

Run `dotnet build-server shutdown`, then `pwsh -NoProfile -Command "Get-Process testhost,Darkfoto.App.Tests,Darkfoto.Editor.Tests,Darkfoto.Engine.Native.Tests,Darkfoto.Verification.Tests,Darkfoto.GuiVerify,dfverify,Darkfoto.App -ErrorAction SilentlyContinue | Select-Object Id,Name"`.
Expected: no process listed (kill only ones this plan started).

- [ ] **Step 6: The record and the register**

Create the checkpoint note with: the darkfoto branch head; the baseline (`96dcb0ea`) and framework ids; the per-namespace counts of Step 1; the gates, GuiVerify and AOT results of Step 2; Step 3's output; all twelve timing results of Step 4 with the medians and verdicts.

In `docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md` replace the sentence `Absolute develop.scrub values sit at or above the 88.55 target in both builds; that target miss is pre-existing and not a 2a-2 change.` with `The develop.scrub target of 88.55 was missed in five of the six runs; the branch's second run (86.148) met it. The miss is pre-existing and not a 2a-2 change.`

Using the dr-superpowers plugin's register script (at the time of writing `C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register`; run it as `bash <that path> …`):

```bash
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register
FILE=C:/Repositories/Personal/darkraise-framework/docs/superpowers/registers/2026-10-05-imaging-programme.md
bash $REG set $FILE 2 open --note "2a-1, 2a-2 and 2a-3 done (docs/superpowers/plans/2026-10-06-imaging-2a3-projects.md); 2b plan not written yet"
bash $REG set $FILE 23 done --note "replaced by Darkfoto.Editor.Tests' EditorAssemblyTests in 2a-3 (editor spec §11.5)"
bash $REG set $FILE 33 done --note "2a-3 plan's shell-touching checks and the 2a-2 baseline note corrected"
bash $REG check $FILE
```

Expected: `check` reports no errors.

- [ ] **Step 7: Commit the record**

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/notes/2026-10-06-imaging-2a3-checkpoint.md docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md docs/superpowers/registers/2026-10-05-imaging-programme.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record phase 2a-3"
```

The darkfoto branch `build/imaging-2a3` stays as it is: the owner merges it.
