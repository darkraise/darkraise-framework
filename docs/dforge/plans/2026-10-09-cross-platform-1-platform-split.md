# Cross-platform spec 1 — platform split Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move Windows-only Automation, AutomationApp and CrashDump out of portable core `Darkraise` into `Darkraise.Win32UI`, split the test project along the same line, and add the guardrails and Ubuntu/macOS CI that keep core portable.

**Architecture:** A scripted `git mv` plus an ordered `sed` namespace rename moves the code (`Darkraise.Automation` → `Darkraise.Win32UI.Automation` and so on). A second scripted move creates `tests/Darkraise.Win32UI.Tests` and retargets `tests/Darkraise.Tests` to `net10.0`. CA1416-as-error and a reflection test guard core; a reusable workflow runs the core suite on Ubuntu and macOS from both `ci.yml` and `publish.yml`.

**Tech Stack:** .NET 10 (`net10.0`, `net10.0-windows`), xUnit v2 on VSTest, MSBuild, GitHub Actions, Git Bash.

**Spec:** docs/superpowers/specs/2026-10-09-cross-platform-1-platform-split-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the project's standing rule (CLAUDE.md: plans are executed subagent-driven via `/next-phase`); one of eight tasks is heavy (Task 2, total 5)

**Plan review:** 2026-10-09 — dr-superpowers:judge-opus — executability 16 / coherence 17 / coverage 17 / assumptions 17 (round 1)

## Global Constraints

- Repositories: framework `FW` = `C:/Repositories/Personal/darkraise-framework`; darkfoto `DF` = `C:/Repositories/Personal/darkfoto`. darkraise-modder source is never edited by this plan (spec R8).
- Scratch directory `T` = `C:/Users/Darkraise/AppData/Local/Temp/cross-platform-1` (create with `mkdir -p`); scratch files are never committed.
- Ledger directory `L` = `FW/.superpowers/sdd/2026-10-09-cross-platform-1-platform-split`; it is git-ignored.
- Shell state does not persist between Bash calls: start every Bash call that uses `$T` or `$L` with
  `T=C:/Users/Darkraise/AppData/Local/Temp/cross-platform-1; L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-09-cross-platform-1-platform-split; mkdir -p "$T" "$L"`.
- Namespace map (spec R4), applied as whole words: `Darkraise.AutomationApp` → `Darkraise.Win32UI.AutomationApp`; `Darkraise.Automation` → `Darkraise.Win32UI.Automation`; `Darkraise.Diagnostics` → `Darkraise.Win32UI.Diagnostics`. `Darkraise.AutomationHelper` is a sample's own namespace and never changes.
- Test namespace map (spec R6), applied in this order: `Darkraise.Tests.Win32UI` → `Darkraise.Win32UI.Tests`, then every remaining `Darkraise.Tests` → `Darkraise.Win32UI.Tests` — only inside `tests/Darkraise.Win32UI.Tests` and `tools/qr-kat.ts`.
- No behaviour change: inside moved files the only edits are namespaces, usings, aliases, qualified names, `cref`s and comments that name them.
- Build with `bash tools/build.sh [target]` (it deduplicates diagnostics and never filters). Trust the test run over the build summary.
- Long runs (whole suites, the darkfoto App sequence) start as background Bash tasks with an explicit `timeout`, watched with the Monitor tool; never a `sleep` loop, never a watch mode.
- After every `dotnet build` or `dotnet test`: `dotnet build-server shutdown` in that repository, then confirm no `testhost`, `vstest.console`, `Darkraise.*Tests` or `Darkfoto.*` process you started is still running (`pwsh -NoProfile -File tools/orphans.ps1`). Kill only PIDs you started, with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"` (never `taskkill /F` from Git Bash). Never kill MSBuild nodes parented by `devenv`.
- Tests never create a real window handle, except the existing `PumpedTestWindow` users in the `"AutomationWindows"` collection (CLAUDE.md).
- Formatting: `csharpier format <files>` (the standalone CLI, never `dotnet csharpier`), width 130, on the C# files a task changed, before its commit. Files that were already unformatted before this plan and that the task did not otherwise touch are left alone.
- Comments: none unless the WHY is non-obvious; never name a task, a register row or this plan in a comment.
- Commits are local, conventional (`<type>(<scope>): <subject>`, 50 characters max). Never push; never merge.

## Contracts

- **C1 — Baseline file** `L/baseline.md`, written by Task 1, read by Tasks 2, 3, 4 and 8. Sections: `## Framework suite` holding the `tools/test.sh` summary lines verbatim (the VSTest `Passed!`/`Failed!` line with `Failed`, `Passed`, `Skipped`, `Total`) and every failed test's full name, one per line; `## darkfoto App suite` holding, per namespace, the `total:` and `failed:` lines the App sequence printed. Task 3 appends `## After the split` with the core and Win32UI summary lines; Task 4 compares against its core `Total`.
- **C2 — Move commit subject** (Task 2): exactly `refactor(win32ui): move Automation into Win32UI` — Task 4 finds the pre-move commit as its parent with `git log -1 --format=%H -F --grep='refactor(win32ui): move Automation into Win32UI'`.
- **C3 — Test projects** (Task 3): `tests/Darkraise.Tests/Darkraise.Tests.csproj` (`net10.0`, references only `src/Darkraise`) and `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` (`net10.0-windows`). Root namespaces `Darkraise.Tests` and `Darkraise.Win32UI.Tests`.
- **C4 — Guardrail test** (Task 4): `tests/Darkraise.Tests/Portability/CorePortabilityTests.cs`, fully qualified `Darkraise.Tests.Portability.CorePortabilityTests.CoreAssembly_DeclaresNoPlatformInvokeMethods`.
- **C5 — Test script** (Task 5): `tools/lib.sh` defines `CORE_TESTS_PROJ` and `WIN32UI_TESTS_PROJ` (no `TESTS_PROJ`); `tools/test.sh [--project core|win32ui|all] [--timeout N] [--no-build] [--raw] [filter]`, default `all`, exit 2 on an unknown project, non-zero when any suite fails or times out.
- **C6 — Reusable workflow** (Task 6): `.github/workflows/portable-tests.yml`, `on: workflow_call`; callers name their job `portable`.
- **C7 — Branches:** framework work happens on the current implementation branch; darkfoto work happens on a new in-place branch `feat/cross-platform-spec1` in `DF` (Task 8).

## Assumptions (evidence)

- The production rename touches exactly 206 `.cs` files under `src`, `samples` and `tests`: `rg -l 'Darkraise\.(Automation|AutomationApp|Diagnostics)\b' src samples tests -g '*.cs' | wc -l` printed 206 on 2026-10-09 (152 moved + 3 Win32UI + 1 `DialogEnums.cs` + 22 AutomationHelper + 28 tests).
- `AutomationHelper`'s code generator emits `using Darkraise.Automation.*;` text (`samples/Darkraise.AutomationHelper/Services/CodeGenerator.cs:18-174`, `ViewModels/ImageFinderViewModel.cs:345-346`); the rename updating those strings is intended, since generated code must name the new namespaces.
- No moved production file uses a simple name that binds to a Win32UI namespace, and no type sits directly in `namespace Darkraise.Win32UI` (spec §2, §3.2; Fable review 2026-10-09).
- `Win32UI/FileBrowserView.cs:449` and `FileBrowserCommands.cs:155-174` reach `Automation.Input.Clipboard` relatively and rebind without an edit (spec §3.3).
- Test leftovers the two ordered test rules catch (2026-10-09 `rg`): `Generators/ThemeLiteralAnalyzerTests.cs:151,171`, `Win32UI/ImageSourceTests.cs:139`, `Win32UI/SliderTests.cs:354`, `Win32UI/TokenGalleryCoverageTests.cs:9`, `TestInputState.cs:4`; each stays correct after the rename.
- `tests/Darkraise.Tests/Win32UI/` subfolders are `Assets`, `CodeHighlighting`, `Draml`, `Layout`, `Responsive`, `Showcase` (2026-10-09 `ls`): none collides with `Automation`, `Generators` or `Diagnostics` at the new project root. `Assets/` holds only `solid.png`.
- `TokenGalleryCoverageTests` finds the repository by walking up to `Darkraise Framework.slnx` (`Win32UI/TokenGalleryCoverageTests.cs:52-66`), so the move does not break it.
- No moving test uses a core `internal` type (2026-10-09 `rg` over 97 internal core types: only word coincidences `Attributes`, `ContentType`, `Html`). Internal members could not be checked by name: unverified — Task 3 verifies it by building.
- The Windows-assumption sweep was run while planning (2026-10-09): no drive letters, no backslash path literals, no `cmd`/`powershell` processes; `Environment.NewLine` only in `Games/SpaceRanger/ModuleInfoExtraLanguagesTests.cs:68,150,192`, which compares against `ModuleInfo.ToString()` built with the same `Environment.NewLine`; `\r\n` only in protocol or file-format data (SMTP, Space Rangers scripts, `.qmm` text, `ModuleInfo` files); `OrdinalIgnoreCase` only on message text or a sort (`PkgBuilderTests.cs:69`); temp paths via `Path.GetTempPath()`. Task 4 re-runs the patterns to confirm.
- `Darkraise Framework.slnx`, `tools/qr-kat.ts`, `src/Darkraise/Darkraise.csproj` and `tests/Darkraise.Tests/Darkraise.Tests.csproj` use CRLF line endings (2026-10-09 `file`); edits to them use the Edit tool, which keeps the endings.
- The five project files that grant `InternalsVisibleTo` hold the exact text `<InternalsVisibleTo Include="Darkraise.Tests" />` (2026-10-09 `rg`): `src/Darkraise/Darkraise.csproj:18` (stays), `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj:28`, `src/Darkraise.Win32UI.Generators/Darkraise.Win32UI.Generators.csproj:27`, `samples/Darkraise.Win32UIShowcase.Core/Darkraise.Win32UIShowcase.Core.csproj:13`, `samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj:30`.
- `dotnet test` with a filter that matches nothing in one project: its exit code under VSTest is unverified — Task 5 verifies it, and the script treats the "No test matches the given testcase filter" case as success either way.
- `tests/Darkraise.Tests` cross-builds for `linux-x64` and `osx-arm64` once it targets `net10.0`: unverified — Task 4 verifies it (the libraries alone cross-built on 2026-10-08, per the programme overview).
- No YAML validator is installed (`python -c "import yaml"` failed 2026-10-09; no `actionlint`); Node is (`/c/Program Files/nodejs/node`). Task 6 validates with `npx --yes js-yaml@4.1.0`.
- The Codex executor lane is off: `codex-gate usable=false reason=plugin-not-enabled` (2026-10-09); the plan is Claude-only.
- The Execution line says `subagent` although only one task is heavy, which `plan-lint` may dispute: the project CLAUDE.md's standing rule is that plans are executed subagent-driven.
- The three-OS CI result (spec §11.8) exists only after the owner pushes the branch as `feat/**`; no task can push (a hook denies it). Any core portability failure that CI then reveals is fixed on the same branch, test first, whatever its size (spec §4.2), before the final review.
- `tests/Darkraise.Tests/bin` holds recursively nested `bin/Debug/net10.0-windows/...` folders (2026-10-09); not in this spec (register row 13). Use `rg`, never `find`, under `tests/`.

## Task index

1. AutomationHelper reference and baselines
2. Move Automation and CrashDump into Win32UI
3. Split the tests into Darkraise.Win32UI.Tests
4. Core guardrails, sweep and cross-build
5. tools/test.sh runs either suite
6. Ubuntu and macOS CI for the core
7. Version, changelog and docs
8. darkfoto uses the Win32UI namespace

---

### Task 1: AutomationHelper reference and baselines

**Files:**
- Modify: `samples/Darkraise.AutomationHelper/Darkraise.AutomationHelper.csproj:17-20`
- Create (git-ignored ledger): `L/baseline.md`

**Interfaces:**
- Consumes: nothing.
- Produces: C1 (`L/baseline.md`).

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 0 = 2

- [ ] **Step 1: Add the Win32UI reference to AutomationHelper**

With the Edit tool, in `samples/Darkraise.AutomationHelper/Darkraise.AutomationHelper.csproj` replace

```xml
    <ProjectReference Include="..\..\src\Darkraise\Darkraise.csproj" />
    <ProjectReference Include="..\..\src\Darkraise.WpfEx\Darkraise.WpfEx.csproj" />
```

with

```xml
    <ProjectReference Include="..\..\src\Darkraise\Darkraise.csproj" />
    <ProjectReference Include="..\..\src\Darkraise.Win32UI\Darkraise.Win32UI.csproj" />
    <ProjectReference Include="..\..\src\Darkraise.WpfEx\Darkraise.WpfEx.csproj" />
```

- [ ] **Step 2: Build AutomationHelper**

Run (from `FW`): `bash tools/build.sh samples/Darkraise.AutomationHelper/Darkraise.AutomationHelper.csproj`
Expected: no error lines; the build succeeds. Then `dotnet build-server shutdown`.

- [ ] **Step 3: Run the framework baseline**

Run from `FW` as a background Bash task watched with Monitor: `timeout 3900 bash tools/test.sh --timeout 3600 > "$T/baseline-framework.txt" 2>&1` (create `T` first with `mkdir -p`).
Expected: the run ends; `$T/baseline-framework.txt` holds a `--- summary` section with a `Passed!` or `Failed!` line giving `Failed`, `Passed`, `Skipped` and `Total`, and a `--- failed tests` section (empty when nothing failed).

- [ ] **Step 4: Run the darkfoto App baseline**

Save this script as `$T/app-sequence.sh`:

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
```

Then, from `DF` (which must be on `main` with a clean `git status`; if it is not, stop and report the branch and the dirty paths instead of continuing): `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'` — expected: prints nothing. Then run `timeout 7200 bash "$T/app-sequence.sh" > "$T/baseline-darkfoto.txt" 2>&1` as a background task watched with Monitor. Then `dotnet build-server shutdown` in `DF`.
Expected: one `== <namespace>` block per namespace with `total:` and `failed:` lines. Known flakes: `Darkfoto.App.Tests.Desktop` when Windows refuses the foreground, and `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load; rerun either alone with `timeout 1800 C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-namespace <ns>` and keep the alone-run's lines.

- [ ] **Step 5: Write the baseline file**

Create `L/baseline.md` (`mkdir -p` the directory first) with this shape, the bracketed parts copied verbatim from the two output files:

```markdown
# Baseline before the move (2026-10-09 or the day it ran)

## Framework suite

[the summary lines from $T/baseline-framework.txt]

Failed tests:
[each full test name from the "--- failed tests" section, one per line, or "none"]

## darkfoto App suite

[each "== <namespace>" line followed by its total: and failed: lines]
```

- [ ] **Step 6: Confirm no process is left and commit**

Run `pwsh -NoProfile -File tools/orphans.ps1`; expected: no process you started. Then:

```bash
git add samples/Darkraise.AutomationHelper/Darkraise.AutomationHelper.csproj
git commit -m "build(samples): AutomationHelper uses Win32UI"
```

### Task 2: Move Automation and CrashDump into Win32UI

**Files:**
- Move: `src/Darkraise/Automation/**` (95 files) → `src/Darkraise.Win32UI/Automation/**`
- Move: `src/Darkraise/AutomationApp/**` (56 files) → `src/Darkraise.Win32UI/AutomationApp/**`
- Move: `src/Darkraise/Diagnostics/CrashDump.cs` → `src/Darkraise.Win32UI/Diagnostics/CrashDump.cs`
- Modify (rename only): the 206 files listed by Step 3, including `src/Darkraise.Win32UI/Draml/DramlFileWatcher.cs:4`, `src/Darkraise.Win32UI/Graphics/ImageSource.cs:4`, `src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs:107`, `src/Darkraise/Dialogs/DialogEnums.cs:29`, 22 files under `samples/Darkraise.AutomationHelper`, 28 files under `tests/Darkraise.Tests/{Automation,Diagnostics}`

**Interfaces:**
- Consumes: C1.
- Produces: the namespace map in Global Constraints; C2 (the commit subject).

**Items:** 1, 7

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 0 - spec 0 - coupling 3 - risk 2 = 5

- [ ] **Step 1: Confirm the starting point**

Run: `test -s "$L/baseline.md" && git status --short -- src samples tests tools .github | wc -l` (with `L` set to the ledger directory).
Expected: prints `0` (the baseline exists and no code path has uncommitted changes; changes under `docs/` do not matter).

- [ ] **Step 2: Move the folders**

Run from `FW`:

```bash
git mv src/Darkraise/Automation src/Darkraise.Win32UI/Automation
git mv src/Darkraise/AutomationApp src/Darkraise.Win32UI/AutomationApp
mkdir -p src/Darkraise.Win32UI/Diagnostics
git mv src/Darkraise/Diagnostics/CrashDump.cs src/Darkraise.Win32UI/Diagnostics/CrashDump.cs
rmdir src/Darkraise/Diagnostics
ls src/Darkraise | grep -E '^(Automation|AutomationApp|Diagnostics)$'
```

Expected: the final `ls | grep` prints nothing.

- [ ] **Step 3: Rename the namespaces**

Run from `FW`:

```bash
mkdir -p "$T"
rg -l --path-separator / -g '*.cs' 'Darkraise\.(Automation|AutomationApp|Diagnostics)\b' src samples tests > "$T/t2-files.txt"
wc -l < "$T/t2-files.txt"
while IFS= read -r f; do
  sed -i -E 's/\bDarkraise\.AutomationApp\b/Darkraise.Win32UI.AutomationApp/g; s/\bDarkraise\.Automation\b/Darkraise.Win32UI.Automation/g; s/\bDarkraise\.Diagnostics\b/Darkraise.Win32UI.Diagnostics/g' "$f"
done < "$T/t2-files.txt"
rg -n 'Darkraise\.(Automation|AutomationApp|Diagnostics)\b' src samples tests -g '*.cs'
```

Expected: `wc -l` prints `206`; the final `rg` prints nothing (every old name now reads `Darkraise.Win32UI.…`, which that pattern does not match).

- [ ] **Step 4: Build the solution**

Run: `bash tools/build.sh`
Expected: no error lines. If an error is a name that now binds to a Win32UI namespace (for example `CS0234`/`CS0118` naming `Application`, `Core`, `Controls`, `Graphics`, `Layout`, `Dialogs`, `Binding`, `Builder`, `Draml`, `Forms`, `Mvvm`, `Registration` or `Theming` inside a moved file), fix it by qualifying the name (`global::System.…` or the full `Darkraise.Win32UI.Automation.…` name) and rebuild; record each such fix in `L/notes.md`. No other edit inside a moved file is allowed. The same applies to an error of that kind in a file that did not move (a test, AutomationHelper or Win32UI): qualify the name and record it. Then `dotnet build-server shutdown`.

- [ ] **Step 5: Format the renamed files**

Run: `csharpier format $(cat "$T/t2-files.txt")`
Then: `git diff --stat | tail -1`
Expected: csharpier reports the files it formatted; the diff stays limited to renames and namespace lines (spot-check three files with `git diff -- <file>`).

- [ ] **Step 6: Run the whole suite and compare with the baseline**

Run from `FW` as a background task watched with Monitor: `timeout 3900 bash tools/test.sh --timeout 3600 > "$T/t2-tests.txt" 2>&1`
Expected: the summary's `Total` equals the baseline `Total` in `L/baseline.md`; every failed test it lists also appears in the baseline's failed list. A failure absent from the baseline is a finding: fix it before committing (rerun a suspected flake alone with `bash tools/test.sh --timeout 900 <TestName>`; only a failure that repeats alone counts).

- [ ] **Step 7: Confirm no process is left and commit**

Run `pwsh -NoProfile -File tools/orphans.ps1`; expected: no process you started.

```bash
git add -A src samples tests
git commit -m "refactor(win32ui): move Automation into Win32UI" -m "Automation, AutomationApp and CrashDump leave the portable core and
join Darkraise.Win32UI under Darkraise.Win32UI.Automation,
Darkraise.Win32UI.AutomationApp and Darkraise.Win32UI.Diagnostics.
Only namespaces and usings change."
```

### Task 3: Split the tests into Darkraise.Win32UI.Tests

**Files:**
- Create: `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj`
- Move: `tests/Darkraise.Tests/Win32UI/*` → `tests/Darkraise.Win32UI.Tests/` (root); `tests/Darkraise.Tests/{Automation,Generators,Diagnostics}` → `tests/Darkraise.Win32UI.Tests/{Automation,Generators,Diagnostics}`; `tests/Darkraise.Tests/TestInputState.cs` → `tests/Darkraise.Win32UI.Tests/TestInputState.cs`
- Modify (rename only): every moved `.cs` and `.draml` file naming `Darkraise.Tests`; `tools/qr-kat.ts:12,29-30`
- Modify (comments only): `src/Darkraise.Win32UI.Generators/ThemeLiteralAnalyzer.cs:17,60`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (whole file); `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj:28`, `src/Darkraise.Win32UI.Generators/Darkraise.Win32UI.Generators.csproj:27`, `samples/Darkraise.Win32UIShowcase.Core/Darkraise.Win32UIShowcase.Core.csproj:13`, `samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj:30`; `Darkraise Framework.slnx:31`

**Interfaces:**
- Consumes: C1; the namespace map (Task 2).
- Produces: C3.

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Move the Windows-side test files**

Run from `FW`:

```bash
OLD=tests/Darkraise.Tests
NEW=tests/Darkraise.Win32UI.Tests
mkdir -p "$NEW"
for entry in "$OLD"/Win32UI/*; do git mv "$entry" "$NEW/"; done
rmdir "$OLD/Win32UI"
git mv "$OLD/Automation" "$NEW/Automation"
git mv "$OLD/Generators" "$NEW/Generators"
git mv "$OLD/Diagnostics" "$NEW/Diagnostics"
git mv "$OLD/TestInputState.cs" "$NEW/TestInputState.cs"
rg --files "$NEW" -g '*.cs' | wc -l
rg --files "$OLD" -g '*.cs' -g '!**/bin/**' -g '!**/obj/**' | wc -l
```

Expected: the first count is `800` (762 + 28 + 7 + 2 + 1); the second is `113` (71 Games + 42 core-side files).

- [ ] **Step 2: Rename the test namespaces**

Run from `FW`:

```bash
NEW=tests/Darkraise.Win32UI.Tests
rg -l --path-separator / -g '*.cs' -g '*.draml' 'Darkraise\.Tests\b' "$NEW" > "$T/t3-files.txt"
while IFS= read -r f; do
  sed -i -E 's/\bDarkraise\.Tests\.Win32UI\b/Darkraise.Win32UI.Tests/g; s/\bDarkraise\.Tests\b/Darkraise.Win32UI.Tests/g' "$f"
done < "$T/t3-files.txt"
rg -n 'Darkraise\.Tests\b' "$NEW" -g '*.cs' -g '*.draml'
rg -n 'ViewModel=' "$NEW/Generators/Views"
```

Expected: the first `rg` prints nothing; the second prints `ViewModel="Darkraise.Win32UI.Tests.Generators.CompiledLoginViewModel"` for both `CompiledLoginView.draml` and `CompiledAvatarGroupView.draml`.

- [ ] **Step 3: Point tools/qr-kat.ts at the new project**

With the Edit tool, in `tools/qr-kat.ts` replace `"namespace Darkraise.Tests.Win32UI;\n\n" +` with `"namespace Darkraise.Win32UI.Tests;\n\n" +`, replace `writeFileSync("tests/Darkraise.Tests/Win32UI/QrKnownAnswers.cs", out)` with `writeFileSync("tests/Darkraise.Win32UI.Tests/QrKnownAnswers.cs", out)`, and replace `console.log("wrote tests/Darkraise.Tests/Win32UI/QrKnownAnswers.cs")` with `console.log("wrote tests/Darkraise.Win32UI.Tests/QrKnownAnswers.cs")`.

- [ ] **Step 4: Create the new project file**

Create `tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="coverlet.collector" Version="6.0.4" />
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.8.0" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\Darkraise.Win32UI\Darkraise.Win32UI.csproj" />
    <ProjectReference Include="..\..\samples\Darkraise.Win32UIShowcase.Core\Darkraise.Win32UIShowcase.Core.csproj" />
    <ProjectReference Include="..\..\samples\Darkraise.Win32UIShowcase\Darkraise.Win32UIShowcase.csproj" />
    <ProjectReference Include="..\..\samples\Darkraise.Win32UIDramlShowcase\Darkraise.Win32UIDramlShowcase.csproj" />
    <ProjectReference
      Include="..\..\src\Darkraise.Win32UI.Generators\Darkraise.Win32UI.Generators.csproj"
      OutputItemType="Analyzer"
    />
  </ItemGroup>

  <ItemGroup>
    <AdditionalFiles Include="Generators\Views\*.draml" />
  </ItemGroup>

  <!-- DruiSchemaParityTests reads the shipped XSD itself; the generator never loads it at runtime. -->
  <ItemGroup>
    <None
      Include="..\..\src\Darkraise.Win32UI.Generators\DruiSchema.xsd"
      Link="Generators\DruiSchema.xsd"
      CopyToOutputDirectory="PreserveNewest"
    />
  </ItemGroup>

  <ItemGroup>
    <EmbeddedResource Include="Assets\solid.png" LogicalName="Darkraise.Win32UI.Tests.Assets.solid.png" />
  </ItemGroup>
</Project>
```

- [ ] **Step 5: Retarget tests/Darkraise.Tests to the portable core**

Replace the whole of `tests/Darkraise.Tests/Darkraise.Tests.csproj` with (Write tool; keep CRLF line endings by running `unix2dos tests/Darkraise.Tests/Darkraise.Tests.csproj` afterwards if `file` reports LF):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="coverlet.collector" Version="6.0.4" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="../../src/Darkraise/Darkraise.csproj" />
  </ItemGroup>

  <ItemGroup>
    <EmbeddedResource Include="Games/SpaceRanger/Quests/Fixtures/*.qmm" LogicalName="Darkraise.Tests.Quests.%(Filename)%(Extension)" />
    <EmbeddedResource Include="Games/SpaceRanger/Quests/Fixtures/*.qm" LogicalName="Darkraise.Tests.Quests.%(Filename)%(Extension)" />
  </ItemGroup>
</Project>
```

- [ ] **Step 6: Switch the four InternalsVisibleTo grants and add the project to the solution**

Run from `FW`:

```bash
for p in src/Darkraise.Win32UI/Darkraise.Win32UI.csproj src/Darkraise.Win32UI.Generators/Darkraise.Win32UI.Generators.csproj samples/Darkraise.Win32UIShowcase.Core/Darkraise.Win32UIShowcase.Core.csproj samples/Darkraise.Win32UIShowcase/Darkraise.Win32UIShowcase.csproj; do
  sed -i 's|<InternalsVisibleTo Include="Darkraise.Tests" />|<InternalsVisibleTo Include="Darkraise.Win32UI.Tests" />|' "$p"
done
rg -n 'InternalsVisibleTo Include="Darkraise\.(Win32UI\.)?Tests"' src samples -g '*.csproj'
```

Expected: five lines — `src/Darkraise/Darkraise.csproj` still says `Darkraise.Tests`; the four edited files say `Darkraise.Win32UI.Tests`.

With the Edit tool, in `src/Darkraise.Win32UI.Generators/ThemeLiteralAnalyzer.cs` replace `<c>Darkraise.Tests.Win32UI.LiteralBaselineTests</c>` with `<c>Darkraise.Win32UI.Tests.LiteralBaselineTests</c>`, and replace `<c>Darkraise.Tests</c> and <c>Darkraise.Win32UIDemo</c>` with `<c>Darkraise.Win32UI.Tests</c> and <c>Darkraise.Win32UIDemo</c>`.

Then, with the Edit tool, in `Darkraise Framework.slnx` replace

```xml
    <Project Path="tests/Darkraise.Tests/Darkraise.Tests.csproj" />
```

with

```xml
    <Project Path="tests/Darkraise.Tests/Darkraise.Tests.csproj" />
    <Project Path="tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj" />
```

- [ ] **Step 7: Build**

Run: `bash tools/build.sh`
Expected: no error lines. If a moved test reports `CS0122` (inaccessible due to its protection level) for a member of the core `Darkraise` assembly, add `<InternalsVisibleTo Include="Darkraise.Win32UI.Tests" />` next to the existing grant in `src/Darkraise/Darkraise.csproj`, rebuild, and record the member names in `L/notes.md`. If an error inside `tests/Darkraise.Win32UI.Tests` is a simple name that now binds to a `Darkraise.Win32UI.*` namespace (such as `Automation`, `Diagnostics` or `Generators`), qualify it with its full namespace and record it in `L/notes.md`. Then `dotnet build-server shutdown`.

- [ ] **Step 8: Format the renamed files**

Run: `csharpier format $(rg -N '\.cs$' "$T/t3-files.txt")`
Expected: csharpier reports success.

- [ ] **Step 9: Run both suites and compare with the baseline**

Run from `FW`, each as a background task watched with Monitor, one after the other:

```bash
timeout 1900 dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --nologo -v q > "$T/t3-core.txt" 2>&1
timeout 3900 dotnet test tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj --nologo -v q > "$T/t3-win32ui.txt" 2>&1
dotnet build-server shutdown
grep -E "^(Passed!|Failed!)|^[[:space:]]*Failed " "$T/t3-core.txt" "$T/t3-win32ui.txt"
```

Expected: the two `Total` values add up to the baseline `Total`; every failed test is in the baseline's failed list (under its new `Darkraise.Win32UI.Tests.…` name for moved tests). Append to `L/baseline.md` a section `## After the split` holding the two `Passed!`/`Failed!` lines, labelled `core:` and `win32ui:`. Then `pwsh -NoProfile -File tools/orphans.ps1`: no `testhost` you started; kill any with `Stop-Process`.

- [ ] **Step 10: Commit**

```bash
git add -A tests tools/qr-kat.ts src samples "Darkraise Framework.slnx"
git commit -m "test: split Windows tests into Win32UI.Tests" -m "Darkraise.Win32UI.Tests (net10.0-windows) takes the Win32UI,
Automation, generator and CrashDump tests under
Darkraise.Win32UI.Tests.*; Darkraise.Tests now targets net10.0 and
references only the core."
```

### Task 4: Core guardrails, sweep and cross-build

**Files:**
- Modify: `src/Darkraise/Darkraise.csproj:14`
- Create: `tests/Darkraise.Tests/Portability/CorePortabilityTests.cs`

**Interfaces:**
- Consumes: C1, C2, C3.
- Produces: C4.

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the guardrail test**

Create `tests/Darkraise.Tests/Portability/CorePortabilityTests.cs`:

```csharp
using System.Reflection;
using Darkraise.DependencyInjection;

namespace Darkraise.Tests.Portability;

public class CorePortabilityTests
{
    [Fact]
    public void CoreAssembly_DeclaresNoPlatformInvokeMethods()
    {
        const BindingFlags everyMethod =
            BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        string[] offenders = typeof(ServiceContainer)
            .Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(everyMethod).Select(method => (type, method)))
            .Where(pair => (pair.method.Attributes & MethodAttributes.PinvokeImpl) != 0)
            .Select(pair => $"{pair.type.FullName}.{pair.method.Name}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            offenders.Length == 0,
            "Core must stay portable; these methods call native code:\n" + string.Join("\n", offenders)
        );
    }
}
```

- [ ] **Step 2: Run it red against the pre-move core**

Run from `FW`:

```bash
BASE=$(git log -1 --format=%H -F --grep='refactor(win32ui): move Automation into Win32UI')~1
GIT_LFS_SKIP_SMUDGE=1 git worktree add --detach "$T/pre-move" "$BASE"
mkdir -p "$T/pre-move/tests/Darkraise.Tests/Portability"
cp tests/Darkraise.Tests/Portability/CorePortabilityTests.cs "$T/pre-move/tests/Darkraise.Tests/Portability/"
timeout 1500 dotnet test "$T/pre-move/tests/Darkraise.Tests/Darkraise.Tests.csproj" --nologo -v q --filter "FullyQualifiedName~CorePortabilityTests" > "$T/red.txt" 2>&1
dotnet build-server shutdown
grep -E "^(Passed!|Failed!)|Darkraise\.(Automation|Diagnostics)\." "$T/red.txt" | head -20
git worktree remove --force "$T/pre-move"
```

Expected: `Failed!  - Failed: 1, Passed: 0` and offender lines beginning `Darkraise.Automation.` and `Darkraise.Diagnostics.CrashDump`. Copy the `Failed!` line and the first ten offender lines into `L/red-run.md`. Then `pwsh -NoProfile -File tools/orphans.ps1`: no process you started.

- [ ] **Step 3: Make CA1416 an error in core**

With the Edit tool, in `src/Darkraise/Darkraise.csproj` replace

```xml
    <NoWarn>$(NoWarn);CS1591</NoWarn>
```

with

```xml
    <NoWarn>$(NoWarn);CS1591</NoWarn>
    <WarningsAsErrors>$(WarningsAsErrors);CA1416</WarningsAsErrors>
```

- [ ] **Step 4: Prove CA1416 now fails the build**

Create the temporary file `src/Darkraise/Ca1416Probe.cs`:

```csharp
namespace Darkraise;

internal static class Ca1416Probe
{
    internal static void Probe() => Console.SetWindowSize(80, 25);
}
```

Run: `bash tools/build.sh src/Darkraise/Darkraise.csproj`
Expected: an `error CA1416` line naming `Console.SetWindowSize`. Then delete the file: `rm src/Darkraise/Ca1416Probe.cs`, and run `bash tools/build.sh src/Darkraise/Darkraise.csproj` again — expected: no error lines.

- [ ] **Step 5: Run the core suite green**

Run: `timeout 1900 dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --nologo -v q > "$T/t4-core.txt" 2>&1; dotnet build-server shutdown; grep -E "^(Passed!|Failed!)" "$T/t4-core.txt"`
Expected: `Total` is the `core:` `Total` under `## After the split` in `L/baseline.md`, plus 1; `CorePortabilityTests` passes; failures only those already in the baseline's failed list.

- [ ] **Step 6: Re-run the Windows-assumption sweep**

Run from `FW/tests/Darkraise.Tests`:

```bash
L2=$(rg --files -g '*.cs' -g '!**/bin/**' -g '!**/obj/**' .)
rg -n '[A-Za-z]:\\\\|"[A-Za-z]:/' $L2
rg -n '"cmd|\.exe"|powershell|pwsh' $L2
rg -n 'Environment\.NewLine' $L2
rg -l -F '\r\n' $L2
rg -n 'IgnoreCase' $L2
rg -n '@"[^"]*\\' $L2
```

Expected: the first prints nothing; the second prints only `Games/SpaceRanger/CommonHelpersTests.cs:99,109` (`"file.exe"` as test data); the third prints only `Games/SpaceRanger/ModuleInfoExtraLanguagesTests.cs:68,150,192`; the fourth lists only `Mailing/SmtpClientTests.cs` (SMTP's mandated CRLF), `Text/Html/HtmlParserTests.cs` (CRLF as parser input) and ten files under `Games/SpaceRanger/` (`ModuleInfoLoaderTests`, `QmmTextPatcherTests`, `Quests/FormulaEvaluatorTests`, `Quests/FormulaParserTests`, `ScrReaderTests`, `ScrStructureTests`, `ScriptCompilerTextTests`, `ScriptDecomposeTests`, `ScriptDeriverTests`, `ScriptTextTableReaderTests`: the game's file formats); the fifth prints only `Text/Html/HtmlParserTests.cs:1175`, `Games/SpaceRanger/ComparersTests.cs:152`, `Games/SpaceRanger/PkgBuilderTests.cs:69`, `Games/SpaceRanger/ScriptSchemaTests.cs:106,107` and `Jobs/Server/JobExecutorTests.cs:232,476` (message text, a sort and a comment, none a path comparison); the sixth prints nothing. Any other hit: read it, and if it assumes Windows, fix the test without weakening what it asserts (a core bug it reveals gets a register row with `bash C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register add docs/superpowers/registers/2026-10-09-cross-platform.md "<the bug>"` and is fixed test-first in this task). Record the outcome in `L/notes.md`.

- [ ] **Step 7: Cross-build the core suite for Linux and macOS**

Run from `FW`:

```bash
timeout 1500 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -r linux-x64 --artifacts-path "$T/xbuild-linux" -v q -nologo 2>&1 | grep -E "error|Build succeeded" | awk '!s[$0]++'
timeout 1500 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -r osx-arm64 --artifacts-path "$T/xbuild-osx" -v q -nologo 2>&1 | grep -E "error|Build succeeded" | awk '!s[$0]++'
dotnet build-server shutdown
```

Expected: `Build succeeded` for both, no `error` line. If the only error is about the app host or a runtime pack for the RID, rerun that line with `-p:UseAppHost=false` added and record that in `L/notes.md`.

- [ ] **Step 8: Format, check processes and commit**

Run: `csharpier format tests/Darkraise.Tests/Portability/CorePortabilityTests.cs` and `pwsh -NoProfile -File tools/orphans.ps1` (no process you started).

```bash
git add src/Darkraise/Darkraise.csproj tests/Darkraise.Tests/Portability/CorePortabilityTests.cs
git commit -m "test(core): guard core against native imports" -m "CA1416 is an error in Darkraise, and CorePortabilityTests fails
when any method in the assembly is a platform invoke."
```

### Task 5: tools/test.sh runs either suite

**Files:**
- Modify: `tools/lib.sh:5`
- Modify: `tools/test.sh` (whole file)

**Interfaces:**
- Consumes: C3.
- Produces: C5.

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Name both test projects in lib.sh**

With the Edit tool, in `tools/lib.sh` replace

```bash
TESTS_PROJ="$ROOT/tests/Darkraise.Tests/Darkraise.Tests.csproj"
```

with

```bash
CORE_TESTS_PROJ="$ROOT/tests/Darkraise.Tests/Darkraise.Tests.csproj"
WIN32UI_TESTS_PROJ="$ROOT/tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj"
```

Then run `rg -n 'TESTS_PROJ' tools` — expected: only `lib.sh` (the two new names) and, after Step 2, `test.sh`.

- [ ] **Step 2: Rewrite tools/test.sh**

Replace the whole of `tools/test.sh` with:

```bash
#!/usr/bin/env bash
# Run the framework test suites the safe way: bounded by a timeout, failures printed once, leftover
# test hosts from this run killed, the build server shut down afterwards.
#
#   tools/test.sh                          both suites: core, then Win32UI
#   tools/test.sh --project core           tests/Darkraise.Tests only (the portable core)
#   tools/test.sh --project win32ui        tests/Darkraise.Win32UI.Tests only
#   tools/test.sh NodeGraph                FullyQualifiedName~NodeGraph in each suite run
#   tools/test.sh --timeout 900 Card       custom budget per suite in seconds (default 1800)
#   tools/test.sh --no-build               skip the build step (suites were built already)
#   tools/test.sh --raw ...                also print the untouched dotnet output
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

TIMEOUT=1800; FILTER=""; NOBUILD=""; RAW=""; PROJECT=all
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout) TIMEOUT="$2"; shift 2 ;;
    --project) PROJECT="$2"; shift 2 ;;
    --no-build) NOBUILD="--no-build"; shift ;;
    --raw) RAW=1; shift ;;
    -h|--help) sed -n '2,12p' "$0"; exit 0 ;;
    *) FILTER="$1"; shift ;;
  esac
done

case "$PROJECT" in
  core) SUITES=(core) ;;
  win32ui) SUITES=(win32ui) ;;
  all) SUITES=(core win32ui) ;;
  *) echo "unknown --project '$PROJECT' (core|win32ui|all)" >&2; exit 2 ;;
esac

START=$(date +%s)
OVERALL=0

run_suite() {
  local name=$1 proj=$2 log rc
  log="$RUN_DIR/test-$name-$(date +%Y%m%d-%H%M%S).log"
  local args=(test "$proj" --nologo -v q)
  [ -n "$NOBUILD" ] && args+=("$NOBUILD")
  [ -n "$FILTER" ] && args+=(--filter "FullyQualifiedName~$FILTER")

  echo "=== $name: dotnet ${args[*]}  (timeout ${TIMEOUT}s, log: $(winpath "$log"))"
  timeout "$TIMEOUT" dotnet "${args[@]}" >"$log" 2>&1
  rc=$?
  # A filter aimed at one suite matches nothing in the other; that is not a failure.
  if [ $rc -ne 0 ] && [ $rc -ne 124 ] && grep -q "No test matches the given testcase filter" "$log" \
    && ! grep -qE "error [A-Z]+[0-9]+" "$log"; then
    echo "$name: no test matches the filter"
    rc=0
  fi

  if [ -n "$RAW" ]; then cat "$log"; fi
  echo "--- $name: build errors"
  grep -E "error [A-Z]+[0-9]+" "$log" | awk '!seen[$0]++' | head -50
  echo "--- $name: failed tests"
  grep -E "^[[:space:]]*(Failed|\[FAIL\]) " "$log" | sed -E 's/^[[:space:]]+//' | awk '!seen[$0]++' | head -100
  echo "--- $name: summary"
  grep -E "^(Passed!|Failed!|Test summary|  Total tests|  Failed:|  Passed:|  Skipped:|Test Run )" "$log" | awk '!seen[$0]++'
  if [ $rc -eq 124 ]; then echo "$name: TIMED OUT after ${TIMEOUT}s"; fi
  echo "$name: exit $rc"
  if [ $rc -ne 0 ]; then OVERALL=1; fi
}

for suite in "${SUITES[@]}"; do
  case "$suite" in
    core) run_suite core "$CORE_TESTS_PROJ" ;;
    win32ui) run_suite win32ui "$WIN32UI_TESTS_PROJ" ;;
  esac
done

kill_spawned_since 'testhost' "$START"
build_server_shutdown
echo "exit $OVERALL"
exit $OVERALL
```

- [ ] **Step 3: Verify the argument handling**

Run: `bash tools/test.sh --project bogus; echo "rc=$?"`
Expected: `unknown --project 'bogus' (core|win32ui|all)` and `rc=2`.

Run: `bash tools/test.sh --help`
Expected: the eleven usage lines.

- [ ] **Step 4: Verify each mode**

Run from `FW`, one at a time:

```bash
timeout 1000 bash tools/test.sh --project core --timeout 900 CorePortabilityTests
timeout 2000 bash tools/test.sh --timeout 900 InputStateTests
```

Expected: the first prints only a `=== core:` block whose summary shows `Passed: 1` and `exit 0`. The second prints a `=== core:` block (either `core: no test matches the filter` or a zero-test summary, then `core: exit 0`) followed by a `=== win32ui:` block with passing `InputStateTests`, and ends `exit 0`. Record in `L/notes.md` which of the two no-match behaviours `dotnet test` showed. Then `pwsh -NoProfile -File tools/orphans.ps1`: no process you started.

- [ ] **Step 5: Commit**

```bash
git add tools/lib.sh tools/test.sh
git commit -m "build(tools): let test.sh run either test suite"
```

### Task 6: Ubuntu and macOS CI for the core

**Files:**
- Create: `.github/workflows/portable-tests.yml`
- Modify: `.github/workflows/ci.yml:33-57`
- Modify: `.github/workflows/publish.yml:36,78-100`

**Interfaces:**
- Consumes: C3.
- Produces: C6.

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Create the reusable workflow**

Create `.github/workflows/portable-tests.yml`:

```yaml
name: Portable tests

# Called by ci.yml and publish.yml: the core must build and pass its suite off Windows.
# Windows needs no leg here, because the callers' Windows jobs already run this suite.
on:
  workflow_call:

jobs:
  core:
    strategy:
      fail-fast: false
      matrix:
        os: [ubuntu-latest, macos-latest]
    runs-on: ${{ matrix.os }}
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x

      # Wall-clock gates (Category=Timing) are calibrated to a dev machine; see ci.yml.
      - name: Test
        run: dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release --filter "Category!=Timing" --logger "trx"

      - name: Upload test results
        if: failure()
        continue-on-error: true
        uses: actions/upload-artifact@v4
        with:
          name: portable-test-results-${{ matrix.os }}
          path: tests/Darkraise.Tests/TestResults
          if-no-files-found: ignore
          retention-days: 7
```

- [ ] **Step 2: Test both projects in ci.yml and call the portable job**

With the Edit tool, in `.github/workflows/ci.yml` replace

```yaml
      - name: Test
        run: dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-build -c Release --filter "Category!=Timing" --logger "trx"
```

with

```yaml
      - name: Core tests
        run: dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-build -c Release --filter "Category!=Timing" --logger "trx"

      - name: Win32UI tests
        run: dotnet test tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj --no-build -c Release --filter "Category!=Timing" --logger "trx"
```

Replace

```yaml
          path: |
            tests/Darkraise.Tests/TestResults
            test-results
          if-no-files-found: ignore
          retention-days: 7
```

with

```yaml
          path: |
            tests/Darkraise.Tests/TestResults
            tests/Darkraise.Win32UI.Tests/TestResults
            test-results
          if-no-files-found: ignore
          retention-days: 7

  portable:
    uses: ./.github/workflows/portable-tests.yml
```

- [ ] **Step 3: Do the same in publish.yml and gate the publish job**

With the Edit tool, in `.github/workflows/publish.yml` replace

```yaml
      - name: Test
        run: dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-build -c Release -p:Version=${{ steps.version.outputs.version }} --filter "Category!=Timing" --logger "trx"
```

with

```yaml
      - name: Core tests
        run: dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --no-build -c Release -p:Version=${{ steps.version.outputs.version }} --filter "Category!=Timing" --logger "trx"

      - name: Win32UI tests
        run: dotnet test tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj --no-build -c Release -p:Version=${{ steps.version.outputs.version }} --filter "Category!=Timing" --logger "trx"
```

Replace

```yaml
          path: |
            tests/Darkraise.Tests/TestResults
            test-results
```

with

```yaml
          path: |
            tests/Darkraise.Tests/TestResults
            tests/Darkraise.Win32UI.Tests/TestResults
            test-results
```

Replace

```yaml
jobs:
  publish:
    runs-on: windows-latest
```

with

```yaml
jobs:
  portable:
    uses: ./.github/workflows/portable-tests.yml

  publish:
    needs: portable
    runs-on: windows-latest
```

- [ ] **Step 4: Validate the YAML**

Run from `FW`:

```bash
for f in .github/workflows/portable-tests.yml .github/workflows/ci.yml .github/workflows/publish.yml; do
  npx --yes js-yaml@4.1.0 "$f" > /dev/null && echo "ok $f"
done
rg -n 'Darkraise\.(Win32UI\.)?Tests|portable|needs:' .github/workflows
```

Expected: three `ok` lines; the `rg` shows two test steps per Windows workflow, both `TestResults` paths in each upload, the `portable` job in `ci.yml` and `publish.yml`, and `needs: portable` on `publish`.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml .github/workflows/publish.yml
git commit -m "ci: run the core suite on Ubuntu and macOS" -m "A reusable portable-tests workflow runs Darkraise.Tests on Ubuntu and
macOS. ci.yml calls it on every branch build; publish.yml makes
publishing wait for it. Both Windows jobs test the two suites."
```

### Task 7: Version, changelog and docs

**Files:**
- Modify: `Directory.Build.props:3`
- Modify: `CHANGELOG.md:8,67,80,99`
- Modify: `src/Darkraise/Darkraise.csproj:11-12`; `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj:11-12`
- Modify: `src/Darkraise/README.md:18,25,80-81`; `src/Darkraise.Win32UI/README.md:27`; `README.md:11-12,45,133`
- Modify: `CLAUDE.md` (sections named in the steps); `docs/win32ui/extending-controls.md:27,315,322,374`

**Interfaces:**
- Consumes: the namespace map (Task 2), C3, C5.
- Produces: nothing other tasks consume.

**Items:** 6

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

- [ ] **Step 1: Bump the version**

With the Edit tool, in `Directory.Build.props` replace `<VersionPrefix>1.0.0</VersionPrefix>` with `<VersionPrefix>2.0.0</VersionPrefix>`.

- [ ] **Step 2: Update the changelog**

With the Edit tool in `CHANGELOG.md`:

(a) Directly below the line `### Added` that follows `## [Unreleased]` (line 8) and its blank line, insert as the first bullet:

```markdown
- Ubuntu and macOS CI for the core: `Darkraise.Tests` runs on both on every branch build, and publishing waits
  for it.
```

(b) Replace `` - `Darkraise.Diagnostics.CrashDump`: local minidumps of this process through a helper copy of the `` with `` - `Darkraise.Win32UI.Diagnostics.CrashDump` (in `Darkraise.Win32UI`): local minidumps of this process through a helper copy of the ``.

(c) Directly below the `### Changed` heading (line 80) and its blank line, insert as the first bullet:

```markdown
- **Breaking:** Windows automation and crash dumps moved from `Darkraise` to `Darkraise.Win32UI`, with new
  namespaces: `Darkraise.Automation[.*]` → `Darkraise.Win32UI.Automation[.*]`, `Darkraise.AutomationApp[.*]` →
  `Darkraise.Win32UI.AutomationApp[.*]`, `Darkraise.Diagnostics` → `Darkraise.Win32UI.Diagnostics`. A consumer of
  these types now references `Darkraise.Win32UI`. `Darkraise` is portable: it builds and its tests pass on
  Windows, Linux and macOS. Every package moves to 2.0.0.
```

(d) Directly above the `### Fixed` heading (line 99), insert:

```markdown
### Removed

- `Darkraise` no longer contains `Darkraise.Automation` or `Darkraise.AutomationApp`; both continue in
  `Darkraise.Win32UI` under `Darkraise.Win32UI.*` (see Changed).

```

- [ ] **Step 3: Update the package metadata**

With the Edit tool, in `src/Darkraise/Darkraise.csproj` replace

```xml
    <Description>Zero-dependency .NET application framework core: DI container, repository pattern, CQRS, logging, jobs, REST client, SMTP, Telegram, HTML/XPath parsing, Windows automation, and shared MVVM abstractions.</Description>
    <PackageTags>framework;dependency-injection;ioc;cqrs;repository;logging;jobs;cron;rest;http-client;smtp;email;telegram;html;xpath;automation;mvvm;zero-dependencies</PackageTags>
```

with

```xml
    <Description>Zero-dependency, cross-platform .NET application framework core: DI container, repository pattern, CQRS, logging, jobs, REST client, SMTP, Telegram, HTML/XPath parsing, and shared MVVM abstractions.</Description>
    <PackageTags>framework;dependency-injection;ioc;cqrs;repository;logging;jobs;cron;rest;http-client;smtp;email;telegram;html;xpath;mvvm;cross-platform;zero-dependencies</PackageTags>
```

In `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` replace

```xml
    <Description>Pure Win32/Direct2D desktop UI framework: 90+ themed controls, fluent builder API, MVVM, data binding, NativeAOT compatible, zero third-party dependencies.</Description>
    <PackageTags>win32;direct2d;directwrite;desktop;ui;gui;controls;mvvm;theming;dark-mode;nativeaot;windows;data-grid;code-editor</PackageTags>
```

with

```xml
    <Description>Pure Win32/Direct2D desktop UI framework: 90+ themed controls, fluent builder API, MVVM, data binding, NativeAOT compatible, zero third-party dependencies. Includes Windows automation (input, windows, screen capture, OCR, triggers) and crash dumps.</Description>
    <PackageTags>win32;direct2d;directwrite;desktop;ui;gui;controls;mvvm;theming;dark-mode;nativeaot;windows;data-grid;code-editor;automation</PackageTags>
```

- [ ] **Step 4: Update the READMEs**

With the Edit tool in `src/Darkraise/README.md`: delete the table row that begins `| Diagnostics | \`CrashDump\``; delete the table row that begins `| Windows automation |`; replace

```markdown
Targets `net10.0` and runs anywhere .NET 10 does. The `Darkraise.Automation` namespace wraps Win32 APIs and only
functions on Windows — the rest of the library is platform-neutral.
```

with

```markdown
Targets `net10.0` and runs on Windows, Linux and macOS. Windows automation and crash dumps live in the
`Darkraise.Win32UI` package.
```

In `src/Darkraise.Win32UI/README.md`, directly after the bullet that ends `` Start with `Run(args)` or `RunAot(args)` to make the command line available as `Arguments`. `` insert:

```markdown
- **Windows automation** — windows, UI elements, keyboard and mouse input, clipboard, screen capture and image search,
  OCR, triggers and dialogs (`Darkraise.Win32UI.Automation`), a script framework on top
  (`Darkraise.Win32UI.AutomationApp`), and local crash dumps (`Darkraise.Win32UI.Diagnostics.CrashDump`).
```

In `README.md`: in the `Darkraise` table row replace `HTML/XPath parsing, Windows automation, shared MVVM` with `HTML/XPath parsing, shared MVVM`, and append ` Runs on Windows, Linux and macOS.` before the row's closing ` |`; in the `Darkraise.Win32UI` row replace `NativeAOT compatible. No WPF, no WinForms.` with `NativeAOT compatible. No WPF, no WinForms. Also Windows automation (input, windows, screen capture, OCR, triggers) and crash dumps.`; replace `` `Darkraise.Win32UI` targets `net10.0-windows`; the core `Darkraise` library targets `net10.0`. `` with `` `Darkraise.Win32UI` targets `net10.0-windows`; the core `Darkraise` library targets `net10.0` and runs on Windows, Linux and macOS. ``; replace

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj   # run the test suite
```

with

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj                 # portable core suite (any OS)
dotnet test tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj # Win32UI suite (Windows)
```

- [ ] **Step 5: Update the controls guide**

Run from `FW`:

```bash
sed -i 's#tests/Darkraise.Tests/Darkraise.Tests.csproj#tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj#g; s#tests/Darkraise.Tests/Win32UI/#tests/Darkraise.Win32UI.Tests/#g; s#Darkraise\.Tests\.Win32UI#Darkraise.Win32UI.Tests#g' docs/win32ui/extending-controls.md
rg -n 'Darkraise\.Tests' docs/win32ui/extending-controls.md
```

Expected: the `rg` prints nothing.

- [ ] **Step 6: Update CLAUDE.md**

With the Edit tool in `CLAUDE.md`:

(a) Replace `tools/test.sh [filter] [--no-build]      # dotnet test with a timeout; failures once; leftover testhosts killed; build server shut down` with `tools/test.sh [--project core|win32ui|all] [filter] [--no-build]  # dotnet test per suite with a timeout; failures once; leftover testhosts killed; build server shut down`.

(b) Replace ``Raw equivalents: `dotnet build "Darkraise Framework.slnx"`, `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`.`` with ``Raw equivalents: `dotnet build "Darkraise Framework.slnx"`, `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` (portable core), `dotnet test tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` (Win32UI, Automation, generators).``

(c) Replace `` `tests/Darkraise.Tests/Automation/Windows/PumpedTestWindow.cs` `` with `` `tests/Darkraise.Win32UI.Tests/Automation/Windows/PumpedTestWindow.cs` ``.

(d) Replace ``the source generator omits `ImplicitUsings`; `Darkraise.Tests` omits `LangVersion`)`` with ``the source generator omits `ImplicitUsings`; `Darkraise.Tests` and `Darkraise.Win32UI.Tests` omit `LangVersion`)``.

(e) Replace `- Suite size is ~9,000 facts; run the whole suite in the background with a timeout, and a namespace filter while iterating.` with `- Suite size is ~9,000 facts across the two test projects; run the whole suite in the background with a timeout, and a namespace filter while iterating.`

(f) Under `## Project Architecture`, replace the line `Modular .NET 10 framework. Zero third-party dependencies in core library.` with `Modular .NET 10 framework. Zero third-party dependencies in core library, which is cross-platform (\`net10.0\`): CA1416 is an error there and \`CorePortabilityTests\` fails on any native import.`

(g) Cut the three bullets `- **Diagnostics/** - ...`, `- **Automation/** - Low-level Windows automation primitives (zero deps):` together with its indented sub-bullets, and `- **AutomationApp/** - ...` from the Core Library list, and paste them, text unchanged, at the end of the `### Win32UI Framework (\`Darkraise.Win32UI\`)` bullet list (after the `- **Generators**` bullet).

(h) In `## Namespace Conventions`, remove `` `Automation` (+sub), `AutomationApp` (+sub)`` from the core list (with the comma before it, so the list ends at `` `Games.SpaceRanger` (+sub)``), and in the Win32UI sentence replace `` `Core`, `Registration`.`` with `` `Core`, `Registration`, `Automation` (+sub), `AutomationApp` (+sub), `Diagnostics`.``

(i) Replace the `- **Darkraise.Tests** - xUnit tests for HTML/XPath, Jobs, Mailing, Automation, Net/Http, Telegram, SpaceRanger, plus an extensive Win32UI suite under \`Win32UI/\` (~89 files: controls, layout, theming, and the \`CodeDisplay\` editor)` bullet with:

```markdown
- **Darkraise.Tests** - xUnit tests for the portable core (`net10.0`): DI, HTML/XPath, Jobs, Mailing, Net/Http, Telegram, Settings, SpaceRanger, and `CorePortabilityTests`; CI runs it on Windows, Ubuntu and macOS
- **Darkraise.Win32UI.Tests** - xUnit tests for Win32UI (controls, layout, theming, the `CodeDisplay` editor), Automation, CrashDump and the source generators (`net10.0-windows`)
```

Then run: `rg -n 'tests/Darkraise\.Tests/(Win32UI|Automation)|Darkraise\.Automation\b|Darkraise\.Diagnostics\b' CLAUDE.md README.md src/Darkraise/README.md src/Darkraise.Win32UI/README.md docs/win32ui/extending-controls.md`
Expected: prints nothing.

- [ ] **Step 7: Build the two packages' projects and commit**

Run: `bash tools/build.sh src/Darkraise.Win32UI/Darkraise.Win32UI.csproj` — expected: no error lines; then `dotnet build-server shutdown`.

```bash
git add Directory.Build.props CHANGELOG.md src/Darkraise/Darkraise.csproj src/Darkraise.Win32UI/Darkraise.Win32UI.csproj src/Darkraise/README.md src/Darkraise.Win32UI/README.md README.md CLAUDE.md docs/win32ui/extending-controls.md
git commit -m "docs: record the platform split and 2.0.0" -m "Every package moves to 2.0.0. The changelog, package metadata,
READMEs, CLAUDE.md and the controls guide name the new namespaces
and the two test projects."
```

### Task 8: darkfoto uses the Win32UI namespace

**Files:**
- Modify (in `DF`): `src/Darkfoto.App/Program.cs`, `src/Darkfoto.App/Diagnostics/DiagnosticsBootstrap.cs`, `src/Darkfoto.App/Services/DiagnosticsService.cs`, `tests/Darkfoto.App.Tests/SmokeArgsTests.cs`, `tests/Darkfoto.App.Tests/Diagnostics/DiagnosticsTests.cs`, `tests/Darkfoto.App.Tests/Shell/CompositionRootTests.cs:94`

**Interfaces:**
- Consumes: C1 (darkfoto App baseline); the namespace map (Task 2); C7.
- Produces: nothing.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 1 = 2

- [ ] **Step 1: Cut the darkfoto branch**

Run from `DF`: `git status --short | wc -l; git branch --show-current`
Expected: `0` and `main`. Then: `git switch -c feat/cross-platform-spec1`.

- [ ] **Step 2: Rename the namespace**

Run from `DF`:

```bash
rg -l --path-separator / -g '*.cs' 'Darkraise\.Diagnostics\b' src tests > "$T/t8-files.txt"
wc -l < "$T/t8-files.txt"
while IFS= read -r f; do sed -i -E 's/\bDarkraise\.Diagnostics\b/Darkraise.Win32UI.Diagnostics/g' "$f"; done < "$T/t8-files.txt"
rg -n 'Darkraise\.(Win32UI\.)?Diagnostics\b' src tests -g '*.cs'
```

Expected: `wc -l` prints `6`; the final `rg` prints six lines, all naming `Darkraise.Win32UI.Diagnostics` (five `using` lines and `CompositionRootTests.cs:94`).

- [ ] **Step 3: Build darkfoto**

Run from `DF` (the framework checkout at `FW` must be on this plan's branch):
`timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'`
Expected: prints nothing. Then `dotnet build-server shutdown`.

- [ ] **Step 4: Run the App suite and compare with the baseline**

Run `timeout 7200 bash "$T/app-sequence.sh" > "$T/t8-darkfoto.txt" 2>&1` as a background task watched with Monitor (the script is from Task 1 Step 4; recreate it from there if `$T` was cleaned). Then `dotnet build-server shutdown` in `DF` and `pwsh -NoProfile -File C:/Repositories/Personal/darkraise-framework/tools/orphans.ps1` (no process you started).
Expected: every namespace's `total:` and `failed:` equal the baseline's in `L/baseline.md` (rerun a known flake alone, as Task 1 Step 4 describes; only a failure that repeats alone and is not in the baseline is a finding).

- [ ] **Step 5: Format and commit in darkfoto**

Run from `DF`: `csharpier format $(cat "$T/t8-files.txt")`

```bash
git add src tests
git commit -m "refactor(app): use Darkraise.Win32UI.Diagnostics" -m "CrashDump moved from Darkraise to Darkraise.Win32UI with the
framework's platform split."
```
