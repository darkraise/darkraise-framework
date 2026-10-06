# Imaging Phase 2b — Move the Editor into the Framework Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move darkfoto's editor, its testing library and its tests into the framework as `Darkraise.Imaging.Editor`, `Darkraise.Imaging.Editor.Testing` and `Darkraise.Imaging.Editor.Tests`, delete darkfoto's three `Darkfoto.Editor*` projects, and leave darkfoto building on the framework's editor with nothing a person can see changed.

**Architecture:** Phase 2b of step 2 (editor spec §3.7, as amended by §9 to §12). The move commits hold only copies, namespace edits and project files, so everything else lands first in darkfoto, where its suites prove it: the `EditorDocument` rename (Task 1), D-ED7's narrowing with GuiVerify routed through drivers (Tasks 2 and 3), and register row 42's fixes (Task 4). The framework side then copies the editor (Task 5) and its testing library and tests (Task 6) and runs them in its tooling and CI (Task 7), while darkfoto still builds its own copy. Task 8 deletes darkfoto's copy and points it at the framework, Task 9 records the move, and Task 10 checks both repositories against the phase's baseline.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Win32UI, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT, csharpier 1.2.6 (width 100 in darkfoto, 130 in the framework), PowerShell 7, Git Bash, Python 3 (`python -I`, Task 2's helper only).

**Spec:** `docs/superpowers/specs/2026-10-06-imaging-editor-design.md` (decisions D-ED1 to D-ED10; §9 to §12 govern where they differ from §3). Read §3.1, §3.7, §5, §7, §11 and §12 before any task.

**Execution:** inline — `claude --model sonnet --effort medium` — no task is heavy (the highest total is 4, risk at most 2); every task is self-implemented.

**Program:** docs/superpowers/specs/2026-10-06-imaging-editor-design.md — sub-project 6 of 6 — next: Step 3, darkraise-modder replaces its E6 editor with the embedded editor (its own spec, not yet written; register row 3)

**Plan review:** 2026-10-07 — dr-superpowers:judge-opus — executability 17 / coherence 16 / coverage 18 / assumptions 16 (round 1; eleven of its twelve Minor findings applied)

## Global Constraints

- **Repositories and branches.** darkfoto: `C:/Repositories/Personal/darkfoto` (`DF` below), a new branch `build/imaging-2b` cut from `main` (`6bb8ee86` or later). Framework: `C:/Repositories/Personal/darkraise-framework` (`FW` below), a new branch `feat/imaging-editor` cut from `master`, in place, never a worktree: darkfoto builds against the framework's working tree through `DarkraisePath` (default `../../Personal/darkraise-framework`), and so does the modder. New files under the framework's `docs/superpowers/` are git-ignored and need `git add -f`. Each step's commands name the repository they run in.
- **darkfoto's index holds 20 staged deletions under `.claude/agents/`** that predate this plan. Never commit them: commit with `git commit -m "…" -- <paths>` and confirm with `git -C C:/Repositories/Personal/darkfoto show --stat HEAD | grep -c '\.claude/'` printing `0`.
- **darkfoto builds at every task.** Until Task 8 it builds its own `Darkfoto.Editor`, whose namespaces differ from the framework's copy, so the two never meet; from Task 8 it references the framework's.
- **Behaviour is unchanged** (spec §4). Source edits that are not moves or renames are exactly: `EditorDocument` (Task 1), the seven classes and one method made internal (Task 3), four reworded doc comments, one reworded code comment and one internal property on `ClipboardCommandRegistrar` (Task 4), and the `Color` aliases (Tasks 5 and 6). Test code changes only as the tasks list.
- **Move commits (D-ED8, D-IM10).** A framework move commit holds the copies, the namespace edits (the `Darkfoto.Editor` → `Darkraise.Imaging.Editor` substitution and the `Color` aliases), the project files and the solution entries; csharpier at width 130 is its own commit, made before the task ends (Task 6 commits its fixture edits between the two). Moved code keeps its text and comments otherwise.
- **The namespace map:** `Darkfoto.Editor` → `Darkraise.Imaging.Editor`, and `Darkfoto.Editor.X` → `Darkraise.Imaging.Editor.X`, for every X, in both repositories. `Darkfoto.Editor.Testing` → `Darkraise.Imaging.Editor.Testing`; `Darkfoto.Editor.Tests` → `Darkraise.Imaging.Editor.Tests`. Folders map folder for folder.
- **Scripts the plan supplies are saved outside both repositories**, under `C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/` (`T` below), and are never committed. Shell scripts run with `bash <script>`; the Python helper with `python -I <script> <args>`.
- `Darkraise.Imaging.Editor` references only .NET, `Darkraise`, `Darkraise.Win32UI` and `Darkraise.Imaging`, calls only Windows system libraries, never hooks a window's key events, and grants internals only to `Darkraise.Imaging.Editor.Testing` and `Darkraise.Imaging.Editor.Tests` (spec §3.1, D-ED5, D-ED9). The framework's tests never create a real window handle.
- Native AOT stays warning-free: darkfoto's `pwsh build/verify-aot.ps1` passes at the checkpoint (NFR-12).
- darktable is GPL-3.0 and is not read.
- Both repositories set `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended` for the projects this plan touches; new code builds with zero warnings. The framework's `Darkraise`, `Darkraise.Win32UI` and `Darkraise.WpfEx` print pre-existing warnings: ignore warning lines under `darkraise-framework/src/Darkraise/`, `…/src/Darkraise.Win32UI/` and `…/src/Darkraise.WpfEx/` only.
- **Formatting.** `csharpier format <paths>` (the standalone CLI, never `dotnet csharpier`). darkfoto: width 100, LF; `pwsh build/verify-format.ps1` must print `formatting gate PASSED` after every darkfoto task; csharpier sorts using directives, so a darkfoto task that renames namespaces gets a second commit holding only csharpier's changes. Framework: width 130; `csharpier check src/Darkraise.Imaging.Editor tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests` must report no unformatted file from Task 6 on.
- **Commands** (Release; one suite at a time; explicit timeouts; never a watch mode):
  - darkfoto build: `dotnet build darkfoto.sln -c Release -v q -nologo` from `DF` (timeout 1500 s).
  - Framework builds: `dotnet build <project> -c Release -v q -nologo` from `FW` (timeout 1200 s).
  - darkfoto App suite: `DF/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe`, run with `bash T/app-sequence.sh` (below), never in one process: the whole suite has been killed under memory pressure (register row 15).
  - darkfoto Editor suite (Tasks 1 to 7 only): `DF/tests/Darkfoto.Editor.Tests/bin/Release/net10.0-windows/Darkfoto.Editor.Tests.exe`, one call (about 1,900 tests in under ten seconds).
  - darkfoto Native suite: `DF/tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe`; Verification suite: `DF/tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe`.
  - Framework editor suite (from Task 6): `FW/tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe`, and from Task 7 `bash tools/test-imaging.sh --project editor`.
  - One class: `--filter-class <Namespace.Class>`; one namespace: `--filter-namespace <Namespace>` (exact). **Mixing filter kinds in one call ANDs them and can run zero tests with a green summary**: one kind per call, and read the `total:` line. `--list-tests` prints one indented line per test; count them with `grep -cE '^\s+(Darkfoto|Darkraise)\.'`.
  - GuiVerify: `DF/tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe [check-name]` (opens a real window; needs the desktop and nothing else running; timeout 1800 s).
- **`T/app-sequence.sh`**, saved by Task 1 Step 1 and used by every task that runs the App suite:

  ```bash
  #!/usr/bin/env bash
  # The App suite one namespace per process, free memory checked first (register row 15).
  cd C:/Repositories/Personal/darkfoto
  EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
  for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
    free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
    if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
    echo "== $ns (free $free GB)"
    timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
  done
  ```

  Expected for a green run: every namespace prints `failed: 0`. Two known exceptions, neither caused by this phase: `Darkfoto.App.Tests.Desktop` fails in the sequence when Windows refuses the test the foreground (GuiVerify exit 95, `SetForegroundWindow was refused`; register row 41), so on that message rerun it alone with `--filter-namespace Darkfoto.App.Tests.Desktop` and count the solo result; and `BenchmarkHarnessDevelopRawProfileScrubRowTests.DevelopRawProfileScrub_DrivesARealDevelopScrub_AndTimesEveryFrame` compares two timings and can fail under load (register row 40), so rerun it alone with `--filter-class`. Only a failure that repeats alone is a finding.
- **The shell-touching checks** (register row 33): after Tasks 3 and 8, which change what darkfoto's window builds against, run `bash T/app-sequence.sh` and GuiVerify as each task says.
- After any build or test session run `dotnet build-server shutdown` in the repository you built, and confirm no `testhost`, `Darkfoto.*.Tests`, `Darkraise.Imaging*.Tests`, `Darkfoto.GuiVerify`, `dfverify` or `Darkfoto.App` process you started is still running (`pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"` for one you started; never a blanket kill).
- Comments: none unless the WHY is non-obvious; never reference a task or this plan in a comment. Decision ids (`D-ED9`) and spec sections may appear.
- Commit after every task with a conventional message, subject ≤ 50 characters, imperative, no period. Nothing is pushed or merged; the owner does both, framework first.

## Contracts

- **`EditorDocument`** (Task 1): the type `DocumentWorkspace` renamed, in `src/Darkfoto.Editor/Canvas/EditorDocument.cs` (namespace `Darkfoto.Editor.Canvas`, later `Darkraise.Imaging.Editor.Canvas`); its tests are `EditorDocumentTests` in `tests/Darkfoto.Editor.Tests/Canvas/EditorDocumentTests.cs`. Members keep their names (`IEditorDocuments.Workspaces`, `CanvasControl.Workspace`).
- **`EditorControlsDriver`** (Task 2; `tests/Darkfoto.Editor.Testing/Drivers/EditorControlsDriver.cs`, namespace `Darkfoto.Editor.Testing`, `public static class`):
  `bool IsPanelSlider(Control control)`, `bool IsCurveEditor(Control control)`, `bool IsControlRow(Control control)`, `Label? RowLabel(Control control)`, `int RowLabelWidth(Control row)`, `DockPanel NewControlRow(string label, Control control, int labelWidth)`.
- **`LayersPanelViewDriver`** (Task 2; `…/Drivers/LayersPanelViewDriver.cs`): `(Slider Opacity, ComboBox Blend) StripFor(Panel host)`.
- **GuiVerify references the testing library** from Task 2: `tests/Darkfoto.GuiVerify/Darkfoto.GuiVerify.csproj` gains `<ProjectReference Include="../Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj" />` (Task 8 points it at the framework).
- **Internal from Task 3:** `ControlRow`, `ControlRowGroup`, `PanelSlider`, `ColorSquareControl`, `CurveEditorControl`, `GradientStopStrip`, `HistogramPainter`, and `LayersPanelView.StripFor`. `DevelopPanelViewDriver.SlidersForTest` and `PropertiesPanelViewDriver.SlidersForTest` return `IEnumerable<Slider>`; `DevelopPanelViewDriver.SliderForTest` returns `Slider`.
- **Task 4's additions:** `internal Action<LayerId> SelectLayerForTest` on `ClipboardCommandRegistrar`; `ClipboardCommandRegistrarDriver.SelectLayerForTest(this ClipboardCommandRegistrar registrar)` (`…/Drivers/ClipboardCommandRegistrarDriver.cs`); `DriverForwardTests` (`tests/Darkfoto.Editor.Tests/Architecture/DriverForwardTests.cs`, one fact); the fact `DarkfotoThemeTests.TheEditorTestsUseTheSameDensityTheAppDoes`.
- **Framework projects** (Tasks 5 and 6): `FW/src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj`, `FW/tests/Darkraise.Imaging.Editor.Testing/Darkraise.Imaging.Editor.Testing.csproj`, `FW/tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj`, with the contents Tasks 5 and 6 give, all three in `Darkraise Framework.slnx`.
- **The `Color` alias** (Tasks 5 and 6): the line `using Color = Darkraise.Win32UI.Graphics.Color;`, inserted after a blank line directly below the file-scoped namespace line, in exactly the 21 files the move script names.
- **The minimal host's fixture** (Task 6): `fixtures/source.png` in the editor suite's output directory, linked from `FW/tests/Darkraise.Imaging.Tests/assets/verification/golden/blend-modes/inputs/source.png`.
- **`tools/test-imaging.sh --project imaging|editor`** (Task 7): default `imaging`; `editor` runs `Darkraise.Imaging.Editor.Tests` shard by shard; any other value prints `unknown --project '<value>' (imaging or editor)` and exits 2.
- **Test counts:** at `6bb8ee86`, App lists 1,109 and Editor 1,889; Native 29 (28 run, 1 skipped); Verification 53. Task 4 adds one fact to each of App and Editor: App 1,110, Editor 1,890. After Task 8 the editor suite lives only in the framework (1,890).
- **The checkpoint note** (Task 10): `FW/docs/superpowers/notes/2026-10-07-imaging-2b-checkpoint.md`.

## Assumptions (evidence)

- **The whole phase was rehearsed before this plan was written** (2026-10-07, throwaway worktrees of darkfoto `6bb8ee86` and framework `e853f906` under the session scratchpad, since removed), with the scripts and files below. Task 1's rename built with 0 errors; Task 3's narrowing built with 0 errors after the drivers of Task 2 (the first attempt showed exactly the two public members Task 3 also narrows, `ControlRowGroup.Add` and `LayersPanelView.StripFor`); Task 4's guard ran 5 of 5 in `Architecture`, and `DarkfotoThemeTests` plus `ShellWindowBuilderTests` ran 103 of 103. In the framework the editor and its tests built with 0 errors and no editor warning, the suite passed 1,890 of 1,890, and `tools/test-imaging.sh --project editor --no-build` ran 11 shards and 1,890 tests (root 267, Architecture 5, Canvas 225, Controls 38, Develop 21, Dialogs 153, Input 122, Mvvm 1, Panels 578, Ports 62, Tools 418). darkfoto then built against the framework's editor with 0 errors, its non-desktop App suite passed (1,096 tests), and GuiVerify passed 57 of 57 (189 s). The csharpier pass at 130 reformatted 282 files and the result built clean.
- **The `Color` clash** (spec §12.5): the first framework build reported CS0118 `'Color' is a namespace but is used like a type` in waves as the compiler got further; the 21 files Tasks 5 and 6 list are the union over five builds, after which the build was clean. Every one of them imports `Darkraise.Win32UI.Graphics` and means its `Color` record (`src/Darkraise.Win32UI/Graphics/Color.cs:6`); no type named `Color` exists in `Darkraise.Imaging.Color`.
- **The rehearsal's seven App failures were its own checkout's:** the rehearsal skipped Git LFS smudging, so the raw and DCP corpus were pointer files ("LibRaw failed to open the file", "missing the little-endian 'II' byte order mark"); after `git lfs checkout` the 30 tests of `DevelopSessionTests` and the benchmark row passed. A normal checkout has the files.
- **GuiVerify reaches the narrowed types in 13 files and one app test** (`rg` 2026-10-07): `PanelSlider` and `CurveEditorControl` through its own `Descendants<T>` and `Find<T>` walkers, `ControlRow` through `LabelControl`, `LabelWidth` and construction, and `LayersPanelView.StripFor` once. Every member it reads besides those three is on the public base type (`Slider.Value`, `Enabled`, `Name`, bounds). Task 2's script is the one the rehearsal ran.
- **A documentation build finds more than row 42 listed** (`dotnet build src/Darkfoto.Editor -p:GenerateDocumentationFile=true`, 2026-10-07): 23 CS1574, 3 CS0419, 17 CS1587, 3 CS1734. Neither `Darkraise.Imaging` nor the new editor project generates a documentation file (`rg GenerateDocumentationFile src/*/*.csproj` lists only `Darkraise`, `Darkraise.Win32UI` and `Darkraise.WpfEx`), so Task 4 fixes only the six crefs in row 42's four groups and Task 10 records the rest as a deferred register row (spec §12.4).
- **Reflection into editor internals:** of the staying tests' `BindingFlags.NonPublic` reads (`rg`, 2026-10-07), only `ShellWindowBuilderTests.cs:713-718` reads an editor type's private state (`ClipboardCommandRegistrar`); the others read framework or engine types (`Control.Click`, engine commands) and are outside row 42.
- **The editor suite has no traits** (`rg "Trait\(" tests/Darkfoto.Editor.Tests` finds none), so CI runs it unfiltered, as darkfoto's CI does today.
- **`dotnet sln add` in .NET 10 can add referenced projects too** (observed in phase 2a-3 on 2026-10-06 with SDK 10.0.401: it added the framework's `Darkraise.Win32UI.Generators`), so Task 8 passes `--include-references false`. darkfoto's solution keeps every framework project in its `_platform` folder (`darkfoto.sln:20`), so the editor's two projects go there.
- **The editor's platform attribute comes from its target framework:** the SDK generates `SupportedOSPlatform("windows…")` for a `net10.0-windows` project, which meets spec §3.1 and satisfies the platform analyzer; the rehearsal built with no CA1416. The project files therefore add no `AssemblyAttribute` item.
- **darkfoto's startup-path gate finds the framework through `DarkraisePath` or the default sibling path only.** CI sets the environment variable (`build-test.yml:17`); a machine that relies on `Directory.Build.local.props` instead must set the variable too, which the gate's error message says.
- **The modder references no imaging project** (`DarkraiseModder.csproj:16-17`: `Darkraise` and `Darkraise.Win32UI`) and this plan changes no existing framework project's source, so its build and regression are a formality the checkpoint still runs (spec §5.1); register row 8's five suites are its baseline FAILs.
- **The timing baseline** is darkfoto `6bb8ee86` built against framework `master` before this plan's framework commits (Task 10 builds both in a temporary directory, so the solution's sibling `..\darkraise-framework` path resolves).
- **No external executor is offered:** `scripts/executors list` names only `codex`, whose gate printed `usable=false reason=plugin-not-enabled lane=false` (2026-10-07).
- **unverified — Task 10 verifies it:** that `verify-aot.ps1` publishes and smokes the app with the editor from the framework, and that the timings stay within spec §5.1's allowance.

## Task index

1. Rename DocumentWorkspace to EditorDocument
2. Reach the editor's controls from GuiVerify through drivers
3. Make the editor's generic controls internal
4. Close review row 42 before the move
5. Copy the editor into Darkraise.Imaging.Editor
6. Move the editor's testing library and tests into the framework
7. Run the editor suite in the framework's tooling and CI
8. Point darkfoto at the framework's editor
9. Record the move
10. Phase 2b checkpoint

---

### Task 1: Rename DocumentWorkspace to EditorDocument

**Files:**
- Create: `T/app-sequence.sh`, `T/rename-document.sh`
- Modify (by script): `DF/src/Darkfoto.Editor/Canvas/DocumentWorkspace.cs` → `EditorDocument.cs`, `DF/tests/Darkfoto.Editor.Tests/Canvas/DocumentWorkspaceTests.cs` → `EditorDocumentTests.cs`, and every `.cs` under `DF/src` and `DF/tests` that names `DocumentWorkspace` (61 files)

**Interfaces:**
- Consumes: nothing.
- Produces: `EditorDocument` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 1 = 3

- [ ] **Step 1: Cut the branches and save the sequence script**

```bash
git -C C:/Repositories/Personal/darkfoto switch -c build/imaging-2b main
git -C C:/Repositories/Personal/darkfoto log --oneline -1
git -C C:/Repositories/Personal/darkraise-framework switch -c feat/imaging-editor master
git -C C:/Repositories/Personal/darkraise-framework status --short -- src tests tools .github
mkdir -p C:/Users/Darkraise/AppData/Local/Temp/imaging-2b
```

Expected: darkfoto's log shows `6bb8ee86` or later; the framework's status prints nothing. Save `T/app-sequence.sh` with the text in Global Constraints.

- [ ] **Step 2: Record the starting counts**

```bash
cd C:/Repositories/Personal/darkfoto
dotnet build darkfoto.sln -c Release -v q -nologo
tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --list-tests | grep -cE '^\s+Darkfoto\.'
tests/Darkfoto.Editor.Tests/bin/Release/net10.0-windows/Darkfoto.Editor.Tests.exe --list-tests | grep -cE '^\s+Darkfoto\.'
ls "$LOCALAPPDATA/darkraise-imaging/recovery" 2>/dev/null | wc -l
```

Expected: `1109` and `1889`. Anything else is a finding: stop and report. The last number is the recovery baseline, `R0`: write it down, since Tasks 6 and 10 compare against it.

- [ ] **Step 3: Write the rename script and run it**

Save as `T/rename-document.sh`:

```bash
#!/usr/bin/env bash
# DocumentWorkspace becomes EditorDocument (editor spec §3.2, §12.2): the type and its two files only.
set -euo pipefail
cd C:/Repositories/Personal/darkfoto
git mv src/Darkfoto.Editor/Canvas/DocumentWorkspace.cs src/Darkfoto.Editor/Canvas/EditorDocument.cs
git mv tests/Darkfoto.Editor.Tests/Canvas/DocumentWorkspaceTests.cs tests/Darkfoto.Editor.Tests/Canvas/EditorDocumentTests.cs
git ls-files -- 'src/*.cs' 'tests/*.cs' | xargs grep -l 'DocumentWorkspace' \
  | xargs sed -i -E 's/\bDocumentWorkspaceTests\b/EditorDocumentTests/g; s/\bDocumentWorkspace\b/EditorDocument/g'
```

```bash
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/rename-document.sh
cd C:/Repositories/Personal/darkfoto
rg -c "DocumentWorkspace" src tests --glob '*.cs' || echo none
git diff --stat HEAD -- src tests | tail -1
```

Expected: `none`; the stat line begins `61 files changed` (two of them renames; the rehearsal replaced 205 occurrences).

- [ ] **Step 4: Format, build and run**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
dotnet build darkfoto.sln -c Release -v q -nologo
timeout 600 tests/Darkfoto.Editor.Tests/bin/Release/net10.0-windows/Darkfoto.Editor.Tests.exe | grep -aE '^\s+(total|failed):'
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/app-sequence.sh
```

Expected: `formatting gate PASSED`; build 0 errors and no warning outside the ignored framework paths; Editor `total: 1889`, `failed: 0`; the App sequence green as Global Constraints defines it.

- [ ] **Step 5: Commit**

The rename changes no using directive, so csharpier's line changes go in the same commit.

```bash
cd C:/Repositories/Personal/darkfoto
git commit -m "refactor: rename the document type EditorDocument" -- src tests
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

Expected: `0`.

---

### Task 2: Reach the editor's controls from GuiVerify through drivers

**Files:**
- Create: `DF/tests/Darkfoto.Editor.Testing/Drivers/EditorControlsDriver.cs`, `DF/tests/Darkfoto.Editor.Testing/Drivers/LayersPanelViewDriver.cs`, `T/guiverify-drivers.py`
- Modify: `DF/tests/Darkfoto.GuiVerify/Darkfoto.GuiVerify.csproj`; by script, 13 files under `DF/tests/Darkfoto.GuiVerify/` (`LayoutRules.cs` and `Checks/{CameraProfileCheck, CurvesEditorCheck, DevelopCropCheck, DevelopCurveHslCheck, DevelopDetailCheck, DevelopModeCheck, DevelopPresetCheck, LayersPanelOperationsCheck, LayoutRulesCheck, RawOpensCheck, RawReopenCheck, RawWhiteBalanceCheck}.cs`)

**Interfaces:**
- Consumes: nothing.
- Produces: `EditorControlsDriver`, `LayersPanelViewDriver`, GuiVerify's reference to the testing library (Contracts).

**Items:** 37

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

The three controls are still public in this task, so GuiVerify keeps building and the change can be checked on its own before Task 3 narrows them.

- [ ] **Step 1: Write the drivers**

`tests/Darkfoto.Editor.Testing/Drivers/EditorControlsDriver.cs`:

```csharp
using Darkfoto.Editor.Controls;
using Darkfoto.Editor.Panels;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkfoto.Editor.Testing;

/// <summary>
/// The editor's internal controls (D-ED7) as a host's tests find them in a live tree: by their public base
/// type plus these checks (D-ED9).
/// </summary>
public static class EditorControlsDriver
{
    public static bool IsPanelSlider(Control control) => control is PanelSlider;

    public static bool IsCurveEditor(Control control) => control is CurveEditorControl;

    public static bool IsControlRow(Control control) => control is ControlRow;

    public static Label? RowLabel(Control control) => (control as ControlRow)?.LabelControl;

    public static int RowLabelWidth(Control row) => ((ControlRow)row).LabelWidth;

    public static DockPanel NewControlRow(string label, Control control, int labelWidth) =>
        new ControlRow(label, control) { LabelWidth = labelWidth };
}
```

`tests/Darkfoto.Editor.Testing/Drivers/LayersPanelViewDriver.cs`:

```csharp
using Darkfoto.Editor.Panels;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.Editor.Testing;

/// <summary>The Layers panel's internal control lookups (D-ED9).</summary>
public static class LayersPanelViewDriver
{
    public static (Slider Opacity, ComboBox Blend) StripFor(Panel host) => LayersPanelView.StripFor(host);
}
```

- [ ] **Step 2: Reference the testing library from GuiVerify**

In `tests/Darkfoto.GuiVerify/Darkfoto.GuiVerify.csproj`, directly below

```xml
    <ProjectReference Include="../Darkfoto.Verification.Core/Darkfoto.Verification.Core.csproj" />
```

add

```xml
    <ProjectReference Include="../Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj" />
```

- [ ] **Step 3: Write the rewrite helper and run it**

Save as `T/guiverify-drivers.py`:

```python
import pathlib, re, sys

root = pathlib.Path(sys.argv[1])  # tests/Darkfoto.GuiVerify
subs = [
    (r"Descendants<PanelSlider>\(([^()]*)\)", r"Descendants<Slider>(\1).Where(EditorControlsDriver.IsPanelSlider)"),
    (r"Descendants<CurveEditorControl>\(([^()]*)\)", r"Descendants<Control>(\1).Where(EditorControlsDriver.IsCurveEditor)"),
    (r"Descendants<ControlRow>\(([^()]*)\)", r"Descendants<Control>(\1).Where(EditorControlsDriver.IsControlRow)"),
    (r"\.OfType<ControlRow>\(\)", r".Where(EditorControlsDriver.IsControlRow)"),
    (r"\.Select\(r => r\.LabelWidth\)", r".Select(EditorControlsDriver.RowLabelWidth)"),
    (r"LayersPanelView\.StripFor\(", r"LayersPanelViewDriver.StripFor("),
    (r"Find<CurveEditorControl>\(([^()]*)\)\)\s*is not null",
     r"Find<Control>(\1)) is not null\n                && EditorControlsDriver.IsCurveEditor(control)"),
    (r"new ControlRow\(([^()]*?), (new Panel(?:\(\))?(?: \{[^{}]*\})?)\)\s*\{\s*LabelWidth = (\d+),?\s*\}",
     r"EditorControlsDriver.NewControlRow(\1, \2, labelWidth: \3)"),
    (r"c is ControlRow row && row\.LabelControl\.Text\.Length > 0",
     r"EditorControlsDriver.RowLabel(c) is { Text.Length: > 0 } label"),
    (r"row\.LabelControl", r"label"),
    (r"\bCurveEditorControl\? control", r"Control? control"),
    (r"private CurveEditorControl WaitForCurveEditor", r"private Control WaitForCurveEditor"),
    (r"\bPanelSlider (?=[a-z_]\w*\b|[A-Z]\w*\()", r"Slider "),
]
touched = []
for path in sorted(root.rglob("*.cs")):
    if any(p in ("bin", "obj") for p in path.parts):
        continue
    raw = path.read_bytes()
    bom = raw.startswith(b"\xef\xbb\xbf")
    text = raw.decode("utf-8-sig")
    new = text
    for pattern, repl in subs:
        new = re.sub(pattern, repl, new)
    if new != text:
        if "using Darkfoto.Editor.Testing;" not in new:
            new = re.sub(r"^(using [^\n]+;\n)", r"using Darkfoto.Editor.Testing;\n\1", new, count=1, flags=re.M)
        path.write_bytes((b"\xef\xbb\xbf" if bom else b"") + new.encode("utf-8"))
        touched.append(str(path.relative_to(root)))
print("\n".join(touched))
print(len(touched), "files")
```

```bash
cd C:/Repositories/Personal/darkfoto
python -I C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/guiverify-drivers.py tests/Darkfoto.GuiVerify
rg -n "\b(PanelSlider|CurveEditorControl|ControlRow)\b" tests/Darkfoto.GuiVerify --glob '*.cs' | grep -vE ':\s*(//|///)'
```

Expected: the script lists the 13 files of this task and prints `13 files`. The `rg` prints exactly one line, the message string in `CurvesEditorCheck.cs` (`…holds no CurveEditorControl named 'Curve'…`), which names the control for a reader and stays.

- [ ] **Step 4: Read the three hand-shaped rewrites**

Run `git diff -U1 -- tests/Darkfoto.GuiVerify/LayoutRules.cs tests/Darkfoto.GuiVerify/Checks/LayoutRulesCheck.cs tests/Darkfoto.GuiVerify/Checks/CurvesEditorCheck.cs`. Expected: `LayoutRules.LabelsFit` tests `EditorControlsDriver.RowLabel(c) is { Text.Length: > 0 } label` and measures `label.Text` against `label.Width`; `RowAlignment` filters `.Children.Where(EditorControlsDriver.IsControlRow)` and selects `EditorControlsDriver.RowLabelWidth`; the three `new ControlRow(…) { LabelWidth = n }` become `EditorControlsDriver.NewControlRow(…, labelWidth: n)` with the same label, content and width; `WaitForCurveEditor` returns `Control` and waits until `Find<Control>(ctx.Panels.PropertiesHost, "Curve")` is not null and `EditorControlsDriver.IsCurveEditor(control)`.

- [ ] **Step 5: Format and build**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.GuiVerify tests/Darkfoto.Editor.Testing
pwsh build/verify-format.ps1
dotnet build darkfoto.sln -c Release -v q -nologo
```

Expected: `formatting gate PASSED`; 0 errors, no warning outside the ignored framework paths. GuiVerify runs in Task 3, once the controls are internal, so one run proves both tasks.

- [ ] **Step 6: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
git commit -m "test: find editor controls through drivers" -- tests/Darkfoto.GuiVerify tests/Darkfoto.Editor.Testing
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

Expected: `0`.

---

### Task 3: Make the editor's generic controls internal

**Files:**
- Modify: `DF/src/Darkfoto.Editor/Controls/ControlRow.cs:12`, `Controls/ControlRowGroup.cs:10`, `Panels/PanelSlider.cs:21`, `Panels/ColorSquareControl.cs:14`, `Panels/CurveEditorControl.cs:20`, `Panels/GradientStopStrip.cs:19`, `Panels/HistogramPainter.cs:18`, `Panels/LayersPanelView.cs:38`
- Modify: `DF/tests/Darkfoto.Editor.Testing/Drivers/DevelopPanelViewDriver.cs`, `DF/tests/Darkfoto.Editor.Testing/Drivers/PropertiesPanelViewDriver.cs`, `DF/tests/Darkfoto.App.Tests/Shell/DevelopSessionTests.cs:477`

**Interfaces:**
- Consumes: `EditorControlsDriver`, `LayersPanelViewDriver` (Task 2).
- Produces: the internal set and the driver return types (Contracts).

**Items:** 37

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Narrow the eight declarations**

```bash
cd C:/Repositories/Personal/darkfoto/src/Darkfoto.Editor
sed -i -E 's/^public (sealed class (ControlRow|ControlRowGroup|ColorSquareControl|CurveEditorControl|GradientStopStrip|PanelSlider)|static class HistogramPainter)\b/internal \1/' \
  Controls/ControlRow.cs Controls/ControlRowGroup.cs Panels/ColorSquareControl.cs Panels/CurveEditorControl.cs \
  Panels/GradientStopStrip.cs Panels/HistogramPainter.cs Panels/PanelSlider.cs
sed -i 's/^    public static (PanelSlider Opacity, ComboBox Blend) StripFor(/    internal static (PanelSlider Opacity, ComboBox Blend) StripFor(/' Panels/LayersPanelView.cs
git diff --stat -- . | tail -1
```

Expected: `8 files changed, 8 insertions(+), 8 deletions(-)`.

- [ ] **Step 2: Return the public base type from the existing drivers**

```bash
cd C:/Repositories/Personal/darkfoto/tests/Darkfoto.Editor.Testing/Drivers
sed -i -E 's/IEnumerable<PanelSlider> SlidersForTest/IEnumerable<Slider> SlidersForTest/; s/public static PanelSlider SliderForTest/public static Slider SliderForTest/' DevelopPanelViewDriver.cs PropertiesPanelViewDriver.cs
cd C:/Repositories/Personal/darkfoto
sed -i 's/    private static PanelSlider Exposure(ShellTestHost host) =>/    private static Slider Exposure(ShellTestHost host) =>/' tests/Darkfoto.App.Tests/Shell/DevelopSessionTests.cs
rg -n "PanelSlider" tests/Darkfoto.Editor.Testing tests/Darkfoto.App.Tests --glob '*.cs'
```

Expected: the `rg` prints nothing.

- [ ] **Step 3: Build**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.Editor tests/Darkfoto.Editor.Testing tests/Darkfoto.App.Tests/Shell/DevelopSessionTests.cs
pwsh build/verify-format.ps1
dotnet build darkfoto.sln -c Release -v q -nologo
```

Expected: 0 errors. This build is the proof that nothing outside the editor and its testing library reaches the narrowed types any more; a CS0122, CS0050 or CS0051 names a use this plan missed: stop and report it.

- [ ] **Step 4: Run the suites and GuiVerify**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 600 tests/Darkfoto.Editor.Tests/bin/Release/net10.0-windows/Darkfoto.Editor.Tests.exe | grep -aE '^\s+(total|failed):'
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/app-sequence.sh
timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe | tail -3
```

Expected: Editor `total: 1889`, `failed: 0`; the App sequence green; GuiVerify prints `57/57 passed, 0 failed` and exits 0.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
git commit -m "refactor(editor): make generic controls internal" -- src/Darkfoto.Editor tests/Darkfoto.Editor.Testing tests/Darkfoto.App.Tests/Shell/DevelopSessionTests.cs
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

Expected: `0`.

---

### Task 4: Close review row 42 before the move

**Files:**
- Modify: `DF/src/Darkfoto.Editor/LenientEnumConverter.cs:7-15`, `DF/src/Darkfoto.Editor/Ports/IDocumentOpenPort.cs:32`, `DF/src/Darkfoto.Editor/Tools/CropToolController.cs:29,40-41`, `DF/src/Darkfoto.Editor/ClipboardCommandRegistrar.cs` (after the `NothingToPaste` constant), `DF/tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs:710-718`, `DF/tests/Darkfoto.App.Tests/Shell/DarkfotoThemeTests.cs`
- Create: `DF/tests/Darkfoto.Editor.Testing/Drivers/ClipboardCommandRegistrarDriver.cs`, `DF/tests/Darkfoto.Editor.Tests/Architecture/DriverForwardTests.cs`

**Interfaces:**
- Consumes: the driver convention (spec §11.3).
- Produces: Task 4's additions (Contracts).

**Items:** 42

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

Row 42's five items, decided in spec §12.4: (1) the six crefs in its four groups are reworded; (2) `DriverForwardTests`; (3) the registrar seam and driver; (4) the density fact; (5) accepted, recorded by Task 10.

- [ ] **Step 1: Write the driver guard**

`tests/Darkfoto.Editor.Tests/Architecture/DriverForwardTests.cs`:

```csharp
using System.Reflection;
using System.Runtime.CompilerServices;
using Darkfoto.Editor.Canvas;
using Darkfoto.Editor.Testing;
using Xunit;

namespace Darkfoto.Editor.Tests.Architecture;

// An extension driver takes the name of the internal member it forwards to (D-ED9), and inside the testing
// library the internal member binds first. If that member is renamed or removed, the forward binds to the
// driver itself and recurses until the stack overflows; this fact fails first.
public sealed class DriverForwardTests
{
    [Fact]
    public void EveryExtensionDriverNamesAnInternalMemberOfItsTarget()
    {
        var forwards = ExtensionMethods(typeof(EditorTestTheme).Assembly.GetExportedTypes());
        Assert.NotEmpty(forwards);
        Assert.NotEmpty(MissingTargets(ExtensionMethods([typeof(UnforwardedProbe)])));

        Assert.Empty(MissingTargets(forwards));
    }

    private static List<MethodInfo> ExtensionMethods(IEnumerable<Type> types) =>
        types
            .Where(t => t.IsAbstract && t.IsSealed)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.IsDefined(typeof(ExtensionAttribute), inherit: false))
            .ToList();

    private static List<string> MissingTargets(IEnumerable<MethodInfo> forwards) =>
        forwards
            .Where(m =>
                m.GetParameters()[0]
                    .ParameterType.GetMember(m.Name, BindingFlags.NonPublic | BindingFlags.Instance)
                    .Length == 0
            )
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .ToList();
}

internal static class UnforwardedProbe
{
    public static void NoSuchInternalMember(this CanvasControl canvas) => _ = canvas;
}
```

- [ ] **Step 2: Add the registrar seam and its driver, and replace the reflection read**

In `src/Darkfoto.Editor/ClipboardCommandRegistrar.cs`, replace

```csharp
    internal const string NothingToPaste = "There is nothing to paste.";
```

with

```csharp
    internal const string NothingToPaste = "There is nothing to paste.";

    internal Action<LayerId> SelectLayerForTest => selectLayer;
```

`tests/Darkfoto.Editor.Testing/Drivers/ClipboardCommandRegistrarDriver.cs`:

```csharp
using Darkraise.Imaging.Documents;

namespace Darkfoto.Editor.Testing;

/// <summary>The clipboard registrar's layer-selection delegate, as the host wired it (D-ED9).</summary>
public static class ClipboardCommandRegistrarDriver
{
    public static Action<LayerId> SelectLayerForTest(this ClipboardCommandRegistrar registrar) =>
        registrar.SelectLayerForTest;
}
```

In `tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs`, replace

```csharp
        // The registrar keeps its collaborators as primary-constructor parameters, so this reaches the
        // one delegate by TYPE rather than by a compiler-generated field name. Action<LayerId> is unique
        // among them, and Single fails loudly the moment that stops being true.
        var selectLayer =
            (Action<LayerId>)
                typeof(ClipboardCommandRegistrar)
                    .GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
                    .Single(f => f.FieldType == typeof(Action<LayerId>))
                    .GetValue(built.ClipboardCommands)!;
```

with

```csharp
        var selectLayer = built.ClipboardCommands.SelectLayerForTest();
```

`using System.Reflection;` stays: the file's other reflection reads use it.

- [ ] **Step 3: Pin the editor tests' density to darkfoto's**

In `tests/Darkfoto.App.Tests/Shell/DarkfotoThemeTests.cs`, add `using Darkfoto.Editor.Testing;` below `using Darkfoto.App.Shell;`, and after the fact `TheTestSuiteUsesTheSameDensityTheAppDoes` add:

```csharp

    [Fact]
    public void TheEditorTestsUseTheSameDensityTheAppDoes() =>
        Assert.Equal(DarkfotoTheme.Density, EditorTestTheme.Density);
```

- [ ] **Step 4: Reword the six crefs that name darkfoto's shell**

In `src/Darkfoto.Editor/LenientEnumConverter.cs`, replace

```csharp
/// FR-UI-12's "never a crash" clause. <see cref="SettingsJsonContext"/>'s
/// <c>UseStringEnumConverter</c> throws <see cref="JsonException"/> on an unmapped name by default,
/// and <see cref="PreferencesStore.Load"/> treats that as whole-file corruption: every section resets,
/// not just the one field. Applied to a property via <c>[JsonConverter]</c>, this converter instead
/// falls back to <c>default(TEnum)</c> for that field alone, leaving the rest of the file — and
/// <see cref="PreferencesStore.LoadedCorrupt"/> — untouched.
```

with

```csharp
/// FR-UI-12's "never a crash" clause. A source-generated context's <c>UseStringEnumConverter</c>
/// throws <see cref="JsonException"/> on an unmapped name by default, and a store that treats that as
/// whole-file corruption resets every section, not just the one field. Applied to a property via
/// <c>[JsonConverter]</c>, this converter instead falls back to <c>default(TEnum)</c> for that field
/// alone, leaving the rest of the file untouched.
```

In `src/Darkfoto.Editor/Ports/IDocumentOpenPort.cs`, replace

```csharp
    /// state. Reached only from <see cref="Shell.OpenRouter"/>'s NeedsDevelopException handler, because
```

with

```csharp
    /// state. Reached only from the host's NeedsDevelopException handler, because
```

In `src/Darkfoto.Editor/Tools/CropToolController.cs`, replace `exactly as <see cref="Shell.FreeTransformController"/>'s own handles are.` with `exactly as <see cref="FreeTransformController"/>'s own handles are.`; replace the comment `// Same two virtual-key codes, same names, as Shell.FreeTransformController's own Enter/Escape.` with `// Same two virtual-key codes, same names, as FreeTransformController's own Enter/Escape.`; and replace

```csharp
    /// Marshals an <see cref="Action"/> onto the UI thread, the same <c>postToUi</c>
    /// <see cref="Shell.ShellWindowBuilder"/> already threads through the report sink
```

with

```csharp
    /// Marshals an <see cref="Action"/> onto the UI thread, the same <c>postToUi</c> the workspace
    /// already threads through the report sink
```

(`ImageEditorWorkspace` takes `host.Post` as `postToUi` and threads it through the report sink and the recent-colour settle point, `ImageEditorWorkspace.cs:58,766-776`.)

- [ ] **Step 5: Build, prove the crefs resolve, run**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.Editor tests/Darkfoto.Editor.Testing tests/Darkfoto.Editor.Tests/Architecture tests/Darkfoto.App.Tests/Shell
pwsh build/verify-format.ps1
dotnet build darkfoto.sln -c Release -v q -nologo
dotnet build src/Darkfoto.Editor/Darkfoto.Editor.csproj -c Release -v q -nologo -p:GenerateDocumentationFile=true -p:TreatWarningsAsErrors=false "-p:NoWarn=CS1591" -p:OutDir=C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/docbuild/ 2>&1 \
  | grep -E "CS1574" | grep -cE "LenientEnumConverter|IDocumentOpenPort|CropToolController"
timeout 600 tests/Darkfoto.Editor.Tests/bin/Release/net10.0-windows/Darkfoto.Editor.Tests.exe | grep -aE '^\s+(total|failed):'
timeout 600 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Shell.DarkfotoThemeTests | grep -aE '^\s+(total|failed):'
timeout 900 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Shell.ShellWindowBuilderTests | grep -aE '^\s+(total|failed):'
```

Expected: build 0 errors; the cref count prints `0` (before Step 4 these six crefs printed, each twice, since MSBuild emits every diagnostic twice); Editor `total: 1890`, `failed: 0` (the guard is the new one); `DarkfotoThemeTests` `total: 3`, `failed: 0`; `ShellWindowBuilderTests` `failed: 0`. Then delete `T/docbuild`.

- [ ] **Step 6: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
git commit -m "test(editor): close the review's minors" -- src/Darkfoto.Editor tests/Darkfoto.Editor.Testing tests/Darkfoto.Editor.Tests tests/Darkfoto.App.Tests
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

Expected: `0`.

---

### Task 5: Copy the editor into Darkraise.Imaging.Editor

**Files:**
- Create: `T/move-editor.sh`; `FW/src/Darkraise.Imaging.Editor/**` (177 `.cs` files, copied and renamed) and `FW/src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj`
- Modify: `FW/Darkraise Framework.slnx`

**Interfaces:**
- Consumes: darkfoto's editor as Tasks 1 to 4 left it, committed.
- Produces: `Darkraise.Imaging.Editor` (Contracts).

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the move script**

Save as `T/move-editor.sh`:

```bash
#!/usr/bin/env bash
# Copies darkfoto's editor projects into darkraise-framework, renamed (editor spec §3.7, §12).
#   move-editor.sh src     the editor source
#   move-editor.sh tests   its testing library and tests
set -euo pipefail
DF=C:/Repositories/Personal/darkfoto
FW=C:/Repositories/Personal/darkraise-framework

copy() { # <darkfoto dir> <framework dir>
  [ ! -e "$FW/$2" ] || { echo "$FW/$2 already exists"; exit 1; }
  git -C "$DF" ls-files "$1" | grep -v '\.csproj$' | while read -r f; do
    rel=${f#"$1"/}
    mkdir -p "$FW/$2/$(dirname "$rel")"
    cp "$DF/$f" "$FW/$2/$rel"
    sed -i -E 's/\bDarkfoto\.Editor\b/Darkraise.Imaging.Editor/g' "$FW/$2/$rel"
  done
  echo "$2: $(git -C "$DF" ls-files "$1" | grep -c '\.cs$') .cs files copied"
}

# Inside Darkraise.Imaging.Editor.*, a bare Color finds the namespace Darkraise.Imaging.Color before the
# file's usings (CS0118); an alias below the file-scoped namespace binds first (spec §12.5).
alias_color() { # <framework dir> <file>...
  local dir=$1; shift
  for f in "$@"; do
    sed -i -E '0,/^namespace [A-Za-z.]+;$/s//&\n\nusing Color = Darkraise.Win32UI.Graphics.Color;/' "$FW/$dir/$f"
    [ "$(grep -c '^using Color = Darkraise.Win32UI.Graphics.Color;$' "$FW/$dir/$f")" = 1 ] \
      || { echo "alias missing or doubled in $dir/$f"; exit 1; }
  done
}

case "${1:-}" in
  src)
    copy src/Darkfoto.Editor src/Darkraise.Imaging.Editor
    alias_color src/Darkraise.Imaging.Editor \
      Canvas/CanvasControl.cs Canvas/RulerControl.cs FreeTransformController.cs Panels/ColorPanelView.cs \
      Panels/ColorState.cs Panels/GradientStopStrip.cs Panels/HistogramPainter.cs ToolOptionsBarView.cs \
      Tools/BrushToolController.cs Tools/CloneToolController.cs Tools/CropFrameOverlay.cs \
      Tools/LassoToolController.cs Tools/MarqueeToolController.cs Tools/SpotHealToolController.cs \
      Tools/TypeToolController.cs
    ;;
  tests)
    copy tests/Darkfoto.Editor.Testing tests/Darkraise.Imaging.Editor.Testing
    copy tests/Darkfoto.Editor.Tests tests/Darkraise.Imaging.Editor.Tests
    alias_color tests/Darkraise.Imaging.Editor.Testing Fakes/HeadlessDrawingContext.cs Fakes/RecordingDrawingContext.cs
    alias_color tests/Darkraise.Imaging.Editor.Tests \
      Develop/DevelopCropControllerTests.cs Dialogs/NewDocumentDialogTests.cs Panels/ColorStateTests.cs \
      Tools/CropFrameOverlayTests.cs
    ;;
  *) echo "usage: move-editor.sh src|tests"; exit 2 ;;
esac
```

- [ ] **Step 2: Run it for the source**

```bash
git -C C:/Repositories/Personal/darkfoto status --short -- src/Darkfoto.Editor
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/move-editor.sh src
cd C:/Repositories/Personal/darkraise-framework
rg -c "Darkfoto\.Editor" src/Darkraise.Imaging.Editor || echo none
```

Expected: the first command prints nothing (Tasks 1 to 4 are committed, so the copy takes them); the script prints `src/Darkraise.Imaging.Editor: 177 .cs files copied`; the `rg` prints `none`.

- [ ] **Step 3: Write the project file and add it to the solution**

`src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <IsAotCompatible>true</IsAotCompatible>
    <IsPackable>true</IsPackable>
    <Title>Darkraise Imaging Editor</Title>
    <Description>An embeddable image editor over Darkraise.Imaging: canvas, tools, options bar, layers, history, properties, colour, adjustments and raw develop panels, and the editing dialogs, hosted through an EditorHost. Windows only, NativeAOT compatible, no third-party dependencies.</Description>
    <PackageTags>imaging;image-editor;layers;raw;win32;direct2d;nativeaot;windows</PackageTags>
  </PropertyGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Darkraise.Imaging.Editor.Testing" />
    <InternalsVisibleTo Include="Darkraise.Imaging.Editor.Tests" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../Darkraise.Imaging/Darkraise.Imaging.csproj" />
    <ProjectReference Include="../Darkraise.Win32UI/Darkraise.Win32UI.csproj" />
  </ItemGroup>
</Project>
```

In `Darkraise Framework.slnx`, directly below `    <Project Path="src/Darkraise.Imaging/Darkraise.Imaging.csproj" />` add `    <Project Path="src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj" />`.

- [ ] **Step 4: Build it**

```bash
cd C:/Repositories/Personal/darkraise-framework
dotnet build src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj -c Release -v q -nologo > C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/editor-build.log 2>&1; echo "build exit $?"
grep -E ": (error|warning) " C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/editor-build.log | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
```

Expected: `build exit 0`, and the filter prints nothing. A CS0118 `'Color'` names a file the alias list missed: stop and report it.

- [ ] **Step 5: Commit the move, then the formatting**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging.Editor "Darkraise Framework.slnx"
git commit -m "feat(imaging): move the editor into the framework"
csharpier format src/Darkraise.Imaging.Editor
dotnet build src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj -c Release -v q -nologo 2>&1 | tail -3
git add src/Darkraise.Imaging.Editor
git commit -m "style(imaging): format the editor at width 130"
dotnet build-server shutdown
```

Expected: the rebuild after formatting reports `0 Error(s)`. The darkfoto tree is unchanged by this task.

---

### Task 6: Move the editor's testing library and tests into the framework

**Files:**
- Create: `FW/tests/Darkraise.Imaging.Editor.Testing/**` (37 `.cs` files) and its `.csproj`; `FW/tests/Darkraise.Imaging.Editor.Tests/**` (145 `.cs` files) and its `.csproj`
- Modify: `FW/Darkraise Framework.slnx`; after the move commit, `FW/tests/Darkraise.Imaging.Editor.Tests/MinimalHostTests.cs` (`Fixture`), `…/EditorTestHost.cs:19`, `…/Architecture/EditorAssemblyTests.cs` (top comment)

**Interfaces:**
- Consumes: `Darkraise.Imaging.Editor` (Task 5); `T/move-editor.sh` (Task 5).
- Produces: the testing library and the editor suite in the framework; the fixture link (Contracts).

**Items:** 39

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Run the move script for the tests**

```bash
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/move-editor.sh tests
cd C:/Repositories/Personal/darkraise-framework
rg -c "Darkfoto\.Editor" tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests || echo none
```

Expected: the script prints `tests/Darkraise.Imaging.Editor.Testing: 37 .cs files copied` (34 at `6bb8ee86` plus the three drivers of Tasks 2 and 4) and `tests/Darkraise.Imaging.Editor.Tests: 145 .cs files copied` (144 plus `DriverForwardTests`); the `rg` prints `none`.

- [ ] **Step 2: Write the two project files and add them to the solution**

`tests/Darkraise.Imaging.Editor.Testing/Darkraise.Imaging.Editor.Testing.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>latest</LangVersion>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <!-- darkfoto's dfverify publishes AOT and may reference this (editor spec §3.1). -->
    <IsAotCompatible>true</IsAotCompatible>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj" />
    <ProjectReference Include="../Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj" />
  </ItemGroup>
</Project>
```

`tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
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
    <PackageReference Include="xunit.v3" Version="1.0.0" />
    <PackageReference Include="Microsoft.Testing.Platform" Version="1.9.1" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="1.9.1" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj" />
    <ProjectReference Include="../Darkraise.Imaging.Editor.Testing/Darkraise.Imaging.Editor.Testing.csproj" />
  </ItemGroup>
  <ItemGroup>
    <!-- The minimal host's one picture, shared with the imaging tests rather than copied. -->
    <None
      Include="../Darkraise.Imaging.Tests/assets/verification/golden/blend-modes/inputs/source.png"
      Link="fixtures/source.png"
      CopyToOutputDirectory="PreserveNewest"
    />
  </ItemGroup>
</Project>
```

In `Darkraise Framework.slnx`, directly above `    <Project Path="tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj" />` add:

```xml
    <Project Path="tests/Darkraise.Imaging.Editor.Testing/Darkraise.Imaging.Editor.Testing.csproj" />
    <Project Path="tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj" />
```

- [ ] **Step 3: Build and commit the move**

```bash
cd C:/Repositories/Personal/darkraise-framework
dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
git add tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests "Darkraise Framework.slnx"
git commit -m "test(imaging): move the editor tests"
```

Expected: nothing printed by the build filter.

- [ ] **Step 4: Show the minimal host cannot find its picture yet**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 300 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.MinimalHostTests | grep -aE '^\s+(total|failed):|MissingAsset|Could not locate'
```

Expected: `failed: 1`, with `Could not locate assets/verification above the base directory.` (`VerificationAssets.Locate()` walks up from the test output and the framework's asset root is under `tests/Darkraise.Imaging.Tests`).

- [ ] **Step 5: Read the linked fixture; give the suite the framework's names**

In `tests/Darkraise.Imaging.Editor.Tests/MinimalHostTests.cs`, replace

```csharp
    internal static string Fixture() =>
        Path.Combine(
            VerificationAssets.Locate().Root,
            "golden",
            "blend-modes",
            "inputs",
            "source.png"
        );
```

with

```csharp
    internal static string Fixture() => Path.Combine(AppContext.BaseDirectory, "fixtures", "source.png");
```

Then delete the line `using Darkraise.Imaging.Testing;` from the same file: `VerificationAssets` was the only type it used from that namespace.

In `tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs` replace `Directory.CreateTempSubdirectory("darkfoto-editor-host-")` with `Directory.CreateTempSubdirectory("darkraise-imaging-editor-host-")`: the framework's sweep owns names that start with the neutral application name (spec §12.7).

In `tests/Darkraise.Imaging.Editor.Tests/Architecture/EditorAssemblyTests.cs` replace `// The rules that keep Darkraise.Imaging.Editor movable into the framework (editor spec §3.1): it references only .NET` with `// The rules that keep Darkraise.Imaging.Editor a framework library (editor spec §3.1): it references only .NET`.

- [ ] **Step 6: Run the whole suite and check it left nothing behind**

```bash
cd C:/Repositories/Personal/darkraise-framework
dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | tail -3
ls tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/fixtures/
timeout 1200 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe | grep -aE '^\s+(total|failed):|^failed '
tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --list-tests | grep -cE '^\s+Darkraise\.'
ls "$LOCALAPPDATA/darkraise-imaging/recovery" 2>/dev/null | wc -l
ls -d "$TEMP"/darkraise-imaging-editor-host-* 2>/dev/null | wc -l
```

Expected: `0 Error(s)`; `source.png`; `total: 1890`, `failed: 0`; `1890`; Task 1's `R0`; `0`.

- [ ] **Step 7: Commit the edits, then the formatting**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add tests/Darkraise.Imaging.Editor.Tests
git commit -m "test(imaging): link the editor suite's fixture"
csharpier format tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests
csharpier check src/Darkraise.Imaging.Editor tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests
dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | tail -3
timeout 1200 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe | grep -aE '^\s+(total|failed):'
git add tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests
git commit -m "style(imaging): format the editor tests at 130"
dotnet build-server shutdown
```

Expected: `csharpier check` reports no unformatted file; `0 Error(s)`; `total: 1890`, `failed: 0`.

---

### Task 7: Run the editor suite in the framework's tooling and CI

**Files:**
- Modify: `FW/tools/test-imaging.sh` (whole file below), `FW/.github/workflows/ci.yml` (one step), `FW/.github/workflows/publish.yml` (one step, one pack entry)

**Interfaces:**
- Consumes: the editor suite (Task 6).
- Produces: `tools/test-imaging.sh --project` (Contracts).

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Show the runner knows one suite**

```bash
cd C:/Repositories/Personal/darkraise-framework
grep -c -- "--project" tools/test-imaging.sh
```

Expected: `0`: the runner has no way to name the editor's suite.

- [ ] **Step 2: Replace the runner**

Replace the whole of `tools/test-imaging.sh` with:

```bash
#!/usr/bin/env bash
# Run Darkraise.Imaging.Tests or Darkraise.Imaging.Editor.Tests the safe way: one namespace shard per run
# (the corpus shards need gigabytes, so they never share a process), each bounded by a timeout, leftover
# test processes from this run killed, the build server shut down afterwards. Both suites use Microsoft
# Testing Platform, which tools/test.sh (VSTest, testhost) does not drive.
#
#   tools/test-imaging.sh                                    every namespace, one at a time
#   tools/test-imaging.sh Darkraise.Imaging.Tests.Color      one namespace (exact; children are separate)
#   tools/test-imaging.sh --project editor [namespace...]    the editor's suite (default: --project imaging)
#   tools/test-imaging.sh --timeout 3600 --no-build ...      per-shard budget in seconds (default 1800)
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

TIMEOUT=1800; NOBUILD=""; PROJECT=imaging; SHARDS=()
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout) TIMEOUT="$2"; shift 2 ;;
    --no-build) NOBUILD=1; shift ;;
    --project) PROJECT="$2"; shift 2 ;;
    -h|--help) sed -n '2,10p' "$0"; exit 0 ;;
    *) SHARDS+=("$1"); shift ;;
  esac
done

case "$PROJECT" in
  imaging) SUITE=Darkraise.Imaging.Tests; TFM=net10.0 ;;
  editor) SUITE=Darkraise.Imaging.Editor.Tests; TFM=net10.0-windows ;;
  *) echo "unknown --project '$PROJECT' (imaging or editor)"; exit 2 ;;
esac
SUITE_RE="${SUITE//./\\.}"
PROJ="$ROOT/tests/$SUITE/$SUITE.csproj"
EXE="$ROOT/tests/$SUITE/bin/Release/$TFM/$SUITE.exe"
START=$(date +%s)
LOG="$RUN_DIR/test-imaging-$PROJECT-$(date +%Y%m%d-%H%M%S).log"

if [ -z "$NOBUILD" ]; then
  timeout 900 dotnet build "$PROJ" -c Release -v q -nologo >"$LOG" 2>&1 \
    || { grep -E "error [A-Z]+[0-9]+" "$LOG" | awk '!seen[$0]++' | head -50; build_server_shutdown; exit 1; }
fi

LISTED=""
if [ ${#SHARDS[@]} -eq 0 ]; then
  [ -x "$EXE" ] || { echo "test executable not found: $EXE"; build_server_shutdown; exit 1; }
  LISTING=$("$EXE" --list-tests 2>/dev/null)
  LISTED=$(echo "$LISTING" | sed -nE 's/^Test discovery summary: found ([0-9]+) test.*/\1/p' | tail -1)
  mapfile -t SHARDS < <(echo "$LISTING" \
    | sed -nE "s/^[[:space:]]+($SUITE_RE(\\.[^ .(]+)*)\\.[^ .(]+\\.[^ .(]+([ (].*)?\$/\\1/p" | sort -u)
  if [ -z "$LISTED" ]; then
    echo "the suite's listing reports no test count"; build_server_shutdown; exit 1
  fi
  if [ ${#SHARDS[@]} -eq 0 ]; then
    echo "no test shards discovered (listing reported ${LISTED:-no count})"; build_server_shutdown; exit 1
  fi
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
# A theory's data rows run as separate tests but list as one, so the run total may exceed the listing;
# fewer than listed means a namespace was never run.
if [ -n "$LISTED" ] && [ "$TOTAL" -lt "$LISTED" ]; then
  echo "shards ran $TOTAL tests but the suite lists $LISTED: a namespace is missing"
  RC=1
fi

kill_spawned_since "$SUITE_RE" "$START"
build_server_shutdown
echo "exit $RC"
exit $RC
```

- [ ] **Step 3: Run it both ways**

```bash
cd C:/Repositories/Personal/darkraise-framework
bash -n tools/test-imaging.sh && echo syntax-ok
timeout 1800 bash tools/test-imaging.sh --project editor --no-build | tail -14
timeout 60 bash tools/test-imaging.sh --project nope; echo "exit $?"
timeout 2400 bash tools/test-imaging.sh Darkraise.Imaging.Tests.Primitives | tail -3
```

Expected: `syntax-ok`; eleven shard lines (root 267, Architecture 5, Canvas 225, Controls 38, Develop 21, Dialogs 153, Input 122, Mvvm 1, Panels 578, Ports 62, Tools 418), each `failed 0`, then `--- summary: 1890 tests in 11 shards` and `exit 0`; `unknown --project 'nope' (imaging or editor)` and `exit 2`; the imaging shard (default project, with a build) ends `exit 0`.

- [ ] **Step 4: Run the suite in CI and before packing**

In `.github/workflows/ci.yml`, directly after the `Imaging tests` step (its `run:` line ends `--filter-not-trait "Category=SystemFontDependent"`), add:

```yaml

      - name: Imaging editor tests
        run: tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe
```

In `.github/workflows/publish.yml`, directly after the `Test` step (its `run:` line is the `dotnet test tests/Darkraise.Tests/…` command) and before `Upload test results`, add:

```yaml

      # The editor ships as a package below, so its suite runs first (Microsoft Testing Platform: the
      # suite is its own executable).
      - name: Imaging editor tests
        run: tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe
```

and in the `Pack` step's `$projects` list, directly below `'src/Darkraise.Imaging/Darkraise.Imaging.csproj',` add `'src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj',`.

Check: `grep -n -B1 -A1 "Imaging editor tests" .github/workflows/ci.yml .github/workflows/publish.yml` shows both steps at their neighbours' indentation, and `grep -n "Darkraise.Imaging.Editor.csproj" .github/workflows/publish.yml` shows the pack entry. The editor suite has no traits, so it needs no filter. The workflows run only after the owner pushes.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add tools/test-imaging.sh .github/workflows/ci.yml .github/workflows/publish.yml
git commit -m "ci(imaging): run the editor suite"
```

---

### Task 8: Point darkfoto at the framework's editor

**Files:**
- Create: `T/point-darkfoto.sh`
- Delete: `DF/src/Darkfoto.Editor/`, `DF/tests/Darkfoto.Editor.Testing/`, `DF/tests/Darkfoto.Editor.Tests/`
- Modify: `DF/darkfoto.sln`, `DF/src/Darkfoto.App/Darkfoto.App.csproj`, `DF/tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj`, `DF/tests/Darkfoto.GuiVerify/Darkfoto.GuiVerify.csproj`; by script every `.cs` under `DF/src` and `DF/tests` naming `Darkfoto.Editor` (174 files); `DF/build/verify-startup-path.ps1`; `DF/.github/workflows/build-test.yml`

**Interfaces:**
- Consumes: the framework's editor and testing library (Tasks 5 and 6).
- Produces: darkfoto on the framework's editor.

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the script and run it**

Save as `T/point-darkfoto.sh`:

```bash
#!/usr/bin/env bash
# Deletes darkfoto's Darkfoto.Editor projects and points darkfoto at the framework's (editor spec §3.7).
set -euo pipefail
cd C:/Repositories/Personal/darkfoto
git rm -rq src/Darkfoto.Editor tests/Darkfoto.Editor.Testing tests/Darkfoto.Editor.Tests
rm -rf src/Darkfoto.Editor tests/Darkfoto.Editor.Testing tests/Darkfoto.Editor.Tests
dotnet sln darkfoto.sln remove src/Darkfoto.Editor/Darkfoto.Editor.csproj \
  tests/Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj tests/Darkfoto.Editor.Tests/Darkfoto.Editor.Tests.csproj
dotnet sln darkfoto.sln add --include-references false --solution-folder _platform \
  ../darkraise-framework/src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj
dotnet sln darkfoto.sln add --include-references false --solution-folder _platform \
  ../darkraise-framework/tests/Darkraise.Imaging.Editor.Testing/Darkraise.Imaging.Editor.Testing.csproj
sed -i 's#<ProjectReference Include="../Darkfoto.Editor/Darkfoto.Editor.csproj" />#<ProjectReference Include="$(DarkraisePath)/src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj" />#' \
  src/Darkfoto.App/Darkfoto.App.csproj
sed -i 's#<ProjectReference Include="../Darkfoto.Editor.Testing/Darkfoto.Editor.Testing.csproj" />#<ProjectReference Include="$(DarkraisePath)/tests/Darkraise.Imaging.Editor.Testing/Darkraise.Imaging.Editor.Testing.csproj" />#' \
  tests/Darkfoto.App.Tests/Darkfoto.App.Tests.csproj tests/Darkfoto.GuiVerify/Darkfoto.GuiVerify.csproj
git ls-files -- 'src/*.cs' 'tests/*.cs' | xargs grep -l 'Darkfoto\.Editor' \
  | xargs sed -i -E 's/\bDarkfoto\.Editor\b/Darkraise.Imaging.Editor/g'
```

```bash
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/point-darkfoto.sh
cd C:/Repositories/Personal/darkfoto
rg -n "Darkfoto\.Editor" src tests darkfoto.sln --glob '!**/bin/**' --glob '!**/obj/**' || echo none
git diff --name-only --diff-filter=M HEAD -- src tests darkfoto.sln | wc -l
git diff --name-only --diff-filter=D HEAD -- src tests | wc -l
```

Expected: `none`; `178` modified (the sln, three project files and 174 `.cs` files); `362` deleted (the three projects' files: 178, 38 and 146, each counting its project file).

- [ ] **Step 2: Build**

```bash
cd C:/Repositories/Personal/darkfoto
dotnet build darkfoto.sln -c Release -v q -nologo
```

Expected: 0 errors and no warning outside the ignored framework paths (the editor's projects now build from the framework and must have none).

- [ ] **Step 3: Commit the repoint, then csharpier's using order**

```bash
cd C:/Repositories/Personal/darkfoto
git commit -m "build: use the framework's editor" -- src tests darkfoto.sln
csharpier format src tests
pwsh build/verify-format.ps1
git commit -m "style: order usings after the editor move" -- src tests
git show --stat HEAD~1 | grep -c '\.claude/'; git show --stat HEAD | grep -c '\.claude/'
```

Expected: `formatting gate PASSED`; both counts `0`.

- [ ] **Step 4: Point the startup-path gate at the framework's editor**

First show the gate's current blind spot:

```bash
cd C:/Repositories/Personal/darkfoto
printf '// probe\nclass Probe { object F = "InstalledFontCollection"; }\n' > ../darkraise-framework/src/Darkraise.Imaging.Editor/StartupPathProbe.cs
pwsh build/verify-startup-path.ps1; echo "exit $?"
```

Expected: it fails because `src/Darkfoto.Editor` no longer exists (`Get-ChildItem` cannot find the path), or passes without seeing the probe; either way it does not report the probe line.

In `build/verify-startup-path.ps1` replace

```powershell
$files = Get-ChildItem -Path "$root/src/Darkfoto.App", "$root/src/Darkfoto.Editor" -Recurse -Filter *.cs -File |
```

with

```powershell
# The editor is framework code (Darkraise.Imaging.Editor) that darkfoto's startup path runs.
$framework = if ($env:DarkraisePath) { $env:DarkraisePath } else { Join-Path $root '../../Personal/darkraise-framework' }
$editor = Join-Path $framework 'src/Darkraise.Imaging.Editor'
if (-not (Test-Path $editor)) { Write-Error "NFR-02: the editor's source was not found at $editor (set DarkraisePath)"; exit 1 }
$files = Get-ChildItem -Path "$root/src/Darkfoto.App", $editor -Recurse -Filter *.cs -File |
```

```bash
pwsh build/verify-startup-path.ps1; echo "exit $?"
rm ../darkraise-framework/src/Darkraise.Imaging.Editor/StartupPathProbe.cs
pwsh build/verify-startup-path.ps1; echo "exit $?"
git -C ../darkraise-framework status --short -- src
```

Expected: the first run prints the probe's line and `exit 1`; after removing the probe, `NFR-02 startup-path gate PASSED` and `exit 0`; the framework status prints nothing.

- [ ] **Step 5: Drop the editor-tests step from darkfoto's CI**

In `.github/workflows/build-test.yml` delete the two lines

```yaml
      - name: Editor tests
        run: dotnet test tests/Darkfoto.Editor.Tests -c Release --no-build
```

The framework's CI runs that suite now (Task 7). Check: `grep -c "Editor" .github/workflows/build-test.yml` prints `0`.

- [ ] **Step 6: Run the shell-touching checks**

```bash
cd C:/Repositories/Personal/darkfoto
dotnet build darkfoto.sln -c Release -v q -nologo
tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --list-tests | grep -cE '^\s+Darkfoto\.'
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/app-sequence.sh
timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe photo-reaches-canvas | tail -2
```

Expected: `1110`; the App sequence green; GuiVerify prints PASS for `photo-reaches-canvas` and exits 0. (The full GuiVerify run is Task 10's.)

- [ ] **Step 7: Commit the gates**

```bash
cd C:/Repositories/Personal/darkfoto
git commit -m "ci: scan and test the editor in the framework" -- build/verify-startup-path.ps1 .github/workflows/build-test.yml
git show --stat HEAD | grep -c '\.claude/'
dotnet build-server shutdown
```

Expected: `0`.

---

### Task 9: Record the move

**Files:**
- Create: `FW/src/Darkraise.Imaging.Editor/README.md`
- Modify: `FW/CHANGELOG.md` (`[Unreleased]` → `Added`), `FW/CLAUDE.md` (line 10 and principle 1a), `DF/CHANGELOG.md` (`Unreleased`)

**Interfaces:**
- Consumes: the move (Tasks 5 to 8).
- Produces: nothing later tasks consume.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

- [ ] **Step 1: The editor's README**

`src/Darkraise.Imaging.Editor/README.md`:

````markdown
# Darkraise.Imaging.Editor

The embeddable image editor darkfoto is built on, moved into the framework (spec
`docs/superpowers/specs/2026-10-06-imaging-editor-design.md`): canvas and rulers, tool rail and tools, options bar,
the Layers, History, Properties, Color, Adjustments and Develop panels, free transform, content-aware fill, and the
New, Image Size, Canvas Size, Fill, Rotate, Gradient Editor and Export As dialogs. It references only .NET,
`Darkraise`, `Darkraise.Win32UI` and `Darkraise.Imaging`, and grants internals only to
`Darkraise.Imaging.Editor.Testing` and its own tests. A host's tests reach the editor's internal seams through
the testing library's drivers.

## Namespaces

| Namespace | Was | Holds |
|---|---|---|
| `Darkraise.Imaging.Editor` | `Darkfoto.Editor` | `ImageEditorSession`, `ImageEditorWorkspace`, `EditorHost`, `EditorSessionOptions`, `IEditorDocuments`, `IEditorSettingsStore` and `EditorSettings`, `EditorStatus`, `OperationTracker`, `ClipboardService`, the command registrars, free transform, inpainting, the rail, options bar and panel region |
| `Darkraise.Imaging.Editor.Canvas` | `Darkfoto.Editor.Canvas` | `EditorDocument` (was `DocumentWorkspace`), `CanvasControl`, rulers, guides, the zoom ladder |
| `Darkraise.Imaging.Editor.Controls` | `Darkfoto.Editor.Controls` | `ValueField`, `ValueFormat`, `CanvasFocus` |
| `Darkraise.Imaging.Editor.Develop` | `Darkfoto.Editor.Develop` | develop crop |
| `Darkraise.Imaging.Editor.Dialogs` | `Darkfoto.Editor.Dialogs` | the editing dialogs and `FormLayout` |
| `Darkraise.Imaging.Editor.Input` | `Darkfoto.Editor.Input` | `CommandId`, `CommandDispatcher`, `ShortcutTable`, `ShortcutResolver`, `ShortcutManager`, `KeyChordText` |
| `Darkraise.Imaging.Editor.Mvvm` | `Darkfoto.Editor.Mvvm` | `ObservableObject` |
| `Darkraise.Imaging.Editor.Panels` | `Darkfoto.Editor.Panels` | the panels and their view-models |
| `Darkraise.Imaging.Editor.Ports` | `Darkfoto.Editor.Ports` | `IDocumentSurface`, its sub-ports and their engine adapters |
| `Darkraise.Imaging.Editor.Tools` | `Darkfoto.Editor.Tools` | tool controllers, `ToolManager`, tool option view-models |

## A minimal host

The host owns the window, the document list and the document lifecycle (New, Open, Save, Close); the editor owns
the canvas, tools, panels and their commands. One session holds one workspace in this version.

```csharp
ImagingProcess.Configure("myapp"); // recovery root, scratch files and test hooks follow this name
var engine = EngineRuntime.Create(new EngineOptions());
var host = new EditorHost
{
    Documents = documents,          // IEditorDocuments: the open EditorDocuments and the active one
    Settings = settings,            // IEditorSettingsStore over the host's settings file
    ReportError = ShowError,
    ReportWarning = ShowWarning,
    PickExportPath = PickExportPathAsync,
    DialogHost = () => window,
    PerformLayout = window.PerformLayout,
    FocusedControl = () => window.FocusedControl,
    IsModalOpen = () => window.Children.OfType<ModalDialog>().Any(d => d.IsOpen),
    Post = MessageLoop.BeginInvoke,
};
var session = ImageEditorSession.Create(
    engine,
    host,
    new EditorSessionOptions
    {
        Clipboard = new ClipboardService(new ClipboardInterop(() => windowHandle), new ClipboardCodecAdapter(engine)),
        DevelopPresets = new DevelopPresetStore(Path.Combine(appDataFolder, "Presets", "Develop")),
    }
);
var workspace = new ImageEditorWorkspace(session);
window.Add(workspace.CreateView());
documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;
window.PreviewKeyDown += workspace.TryHandleKey; // the editor never hooks a window itself (D-ED5)
```

darkfoto's `ShellWindowBuilder` is the full host: it docks the workspace's parts individually instead of
`CreateView()`, builds its menu from `session.Commands`, and mirrors `session.Status` in its status bar.
````

- [ ] **Step 2: The framework's changelog and guidance**

In `CHANGELOG.md`, under `## [Unreleased]` → `### Added`, directly after the line `  (not packed).` that ends the `Darkraise.Imaging.Testing` bullet, add:

```markdown
- `Darkraise.Imaging.Editor`: an embeddable image editor over `Darkraise.Imaging` (canvas, rulers, tool rail
  and tools, options bar, the Layers, History, Properties, Color, Adjustments and Develop panels, free
  transform, content-aware fill, and the New, Image Size, Canvas Size, Fill, Rotate, Gradient Editor and
  Export As dialogs), moved from darkfoto. A host creates an `ImageEditorSession` from an `EditorHost` and
  shows an `ImageEditorWorkspace`. Windows only, NativeAOT compatible.
- `Darkraise.Imaging.Editor.Testing`: drivers over the editor's internal seams, shared fakes and a test theme,
  for a host's own tests (not packed).
- `tools/test-imaging.sh --project editor` runs the editor's suite shard by shard.
```

In `CLAUDE.md`, replace the line

```
tools/test-imaging.sh [namespace] [--no-build]  # Darkraise.Imaging.Tests (Microsoft Testing Platform), one namespace shard per process
```

with

```
tools/test-imaging.sh [--project editor] [namespace] [--no-build]  # Darkraise.Imaging.Tests, or the editor's suite (Microsoft Testing Platform), one namespace shard per process
```

and at the end of principle `1a.` (after `Its tests use xUnit v3 under Microsoft Testing Platform: \`tools/test-imaging.sh\`.`) append ` \`Darkraise.Imaging.Editor\`, the embeddable editor, references only .NET, \`Darkraise\`, \`Darkraise.Win32UI\` and \`Darkraise.Imaging\`, and grants internals only to \`Darkraise.Imaging.Editor.Testing\` and its tests, whose drivers are how a host's tests reach its seams; its suite runs with \`tools/test-imaging.sh --project editor\`.`

- [ ] **Step 3: darkfoto's changelog**

In darkfoto's `CHANGELOG.md`, under `## Unreleased`, after the paragraph that ends `The engine no longer depends on LittleCMS.`, add a blank line and:

```markdown
The editor itself, its canvas, tools, panels and editing dialogs, now lives in the Darkraise framework too, as
`Darkraise.Imaging.Editor`. Nothing you can see changes: every tool, panel, dialog and shortcut works as before,
and your settings, presets and shortcuts stay where they were.
```

- [ ] **Step 4: Commit in each repository**

```bash
git -C C:/Repositories/Personal/darkraise-framework add src/Darkraise.Imaging.Editor/README.md CHANGELOG.md CLAUDE.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): describe the editor assembly"
git -C C:/Repositories/Personal/darkfoto commit -m "docs: record the editor's move" -- CHANGELOG.md
git -C C:/Repositories/Personal/darkfoto show --stat HEAD | grep -c '\.claude/'
```

Expected: `0`.

---

### Task 10: Phase 2b checkpoint

**Files:**
- Create: `FW/docs/superpowers/notes/2026-10-07-imaging-2b-checkpoint.md`
- Modify: `FW/docs/superpowers/registers/2026-10-05-imaging-programme.md` (through `scripts/register` only)

**Interfaces:**
- Consumes: everything above.
- Produces: the phase checkpoint.

**Items:** 37, 39, 42

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: darkfoto's suites, counted**

```bash
cd C:/Repositories/Personal/darkfoto
dotnet build darkfoto.sln -c Release -v q -nologo
tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --list-tests | grep -cE '^\s+Darkfoto\.'
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-2b/app-sequence.sh
timeout 900 tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe | grep -aE '^\s+(total|failed|skipped):'
timeout 900 tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe | grep -aE '^\s+(total|failed):'
ls "$LOCALAPPDATA/darkraise-imaging/recovery" 2>/dev/null | wc -l
```

Expected: App `1110`, the sequence green (Global Constraints' two exceptions apply); Native `total: 29`, `failed: 0`, `skipped: 1`; Verification `total: 53`, `failed: 0`; Task 1's `R0`.

- [ ] **Step 2: The framework's suites**

From `FW`, one at a time, each in the background with its timeout:

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 3900 bash tools/test.sh --timeout 3600
timeout 7200 bash tools/test-imaging.sh
timeout 1800 bash tools/test-imaging.sh --project editor
```

Expected: `tools/test.sh` reports no failure; the imaging run ends `exit 0` with no shard failed; the editor run prints the eleven shards of Task 7 and `--- summary: 1890 tests in 11 shards`, `exit 0`. A failure in `Darkraise.Tests` or the imaging suite is compared against `master` before it is called a finding: this phase changes no existing framework project.

- [ ] **Step 3: The modder**

```bash
cd C:/Repositories/Personal/darkraise-modder
git status --short | head -3
timeout 1200 dotnet build DarkraiseModder.slnx -v q -nologo 2>&1 | tail -3
timeout 3600 pwsh -NoProfile -File scripts/run-regression.ps1 2>&1 | tail -15
dotnet build-server shutdown
```

Expected: the build reports `0 Error(s)`; the regression shows FAIL for exactly `CONTENTSEARCHTEST`, `MODINFOCORPUSTEST`, `PALETTEKEYTEST`, `SAVEKEYTEST` and `SCRIPTEDITTEST` (register row 8, spec §10.1) and PASS or SKIP for every other suite.

- [ ] **Step 4: The gates, GuiVerify and AOT**

From `DF`: `pwsh build/verify-format.ps1`, `pwsh build/verify-register.ps1`, `pwsh build/verify-licenses.ps1`, `pwsh build/verify-startup-path.ps1`, `pwsh build/verify-aot.ps1` (timeout 1800 s), then `timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe` with no argument (every check; nothing else running). From `FW`: `csharpier check src/Darkraise.Imaging.Editor tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests`.
Expected: every gate passes; GuiVerify prints `57/57 passed, 0 failed` and exits 0; csharpier reports no unformatted file.

- [ ] **Step 5: Timing against the baseline build, in alternating pairs**

Build the baseline, darkfoto `6bb8ee86` on framework `master`, beside the working trees without touching them:

```bash
S=C:/Users/Darkraise/AppData/Local/Temp/imaging-2b-baseline
git -C C:/Repositories/Personal/darkraise-framework worktree add --detach $S/darkraise-framework master
git -C C:/Repositories/Personal/darkfoto worktree add --detach $S/darkfoto 6bb8ee86
printf '<Project>\n  <PropertyGroup>\n    <DarkraisePath>%s</DarkraisePath>\n  </PropertyGroup>\n</Project>\n' "$S/darkraise-framework" > $S/darkfoto/Directory.Build.local.props
timeout 1500 dotnet build $S/darkfoto/darkfoto.sln -c Release -v q -nologo | tail -3
```

Then alternate three times: the baseline's `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe tab-switch-timing`, then this branch's; and three times: the baseline's `tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench develop.scrub develop.scrub.detail`, then this branch's.
Expected: for the tab-switch median and for each `develop.scrub` row, this branch's median of three is within 5% of the baseline's median of three, or within the baseline's own spread across its three runs when that is wider (spec §5.1). A row outside the allowance is a finding to report, not to tune.
Then `dotnet build-server shutdown` and remove both worktrees: `git -C C:/Repositories/Personal/darkfoto worktree remove --force $S/darkfoto` and `git -C C:/Repositories/Personal/darkraise-framework worktree remove --force $S/darkraise-framework` (on "Filename too long", delete the directory with `pwsh -NoProfile -Command 'Remove-Item -LiteralPath ("\\?\" + "C:\Users\Darkraise\AppData\Local\Temp\imaging-2b-baseline\darkfoto") -Recurse -Force'`, or `…\darkraise-framework`, in single quotes so Git Bash leaves the `\\?\` prefix alone, and run `git worktree prune` in that repository).

- [ ] **Step 6: Clear processes and build servers**

Run `dotnet build-server shutdown` in both repositories, then `pwsh -NoProfile -Command "Get-Process testhost,Darkfoto.App.Tests,Darkfoto.Engine.Native.Tests,Darkfoto.Verification.Tests,Darkraise.Imaging.Tests,Darkraise.Imaging.Editor.Tests,Darkfoto.GuiVerify,dfverify,Darkfoto.App,DarkraiseModder -ErrorAction SilentlyContinue | Select-Object Id,Name"`.
Expected: no process listed (kill only ones this plan started).

- [ ] **Step 7: The record and the register**

Create the checkpoint note with: both branch heads; the baseline ids (darkfoto `6bb8ee86`, framework `master` as it was); the counts and results of Steps 1 to 3; the gates, GuiVerify, AOT and csharpier results of Step 4; all twelve timing results of Step 5 with the medians and verdicts; Step 6's output.

Using the dr-superpowers plugin's register script (at the time of writing `C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register`; run it as `bash <that path> …`):

```bash
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register
FILE=C:/Repositories/Personal/darkraise-framework/docs/superpowers/registers/2026-10-05-imaging-programme.md
bash $REG set $FILE 37 done --note "D-ED7 held (owner, 2026-10-07): seven classes and StripFor internal; GuiVerify uses EditorControlsDriver and LayersPanelViewDriver (2b Tasks 2-3)"
bash $REG set $FILE 39 done --note "the editor suite links fixtures/source.png from the imaging tests' assets (2b Task 6)"
bash $REG set $FILE 42 done --note "(1) six crefs reworded, (2) DriverForwardTests, (3) SelectLayerForTest driver, (4) density fact, (5) accepted: the editor names two used ProjectReferences and a third is a reviewed change (spec §12.4)"
bash $REG add $FILE "Imaging 2b follow-up: a documentation build of Darkraise.Imaging.Editor reports 17 unresolved crefs (CS1574) and 23 other comment warnings (CS0419, CS1587, CS1734); harmless while the editor generates no documentation file, which Darkraise.Imaging does not either" --state deferred --note "spec §12.4; fix before the editor ever sets GenerateDocumentationFile"
bash $REG check $FILE
```

Expected: `check` reports no errors. Row 2's final state is set when the branches are finished, not here.

- [ ] **Step 8: Commit the record**

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/notes/2026-10-07-imaging-2b-checkpoint.md docs/superpowers/registers/2026-10-05-imaging-programme.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record phase 2b"
```

Both branches stay as they are: the owner merges, framework first.
