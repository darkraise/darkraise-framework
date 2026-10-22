# Imaging Phase 2a-1 — Editor Seams Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the imaging engine a host-supplied application name, and cut every reference from darkfoto's editor code to darkfoto's shell, proved by an architecture test, so phase 2a-2 can lift the editor into a project of its own.

**Architecture:** Phase 2a-1 of step 2 (editor spec §3.6, as amended by §9). The framework's engine derives its recovery root, scratch prefix, export-preset path, worker names and verification variables from an application name (`ImagingProcess`, `ApplicationPaths`); darkfoto configures `"darkfoto"`, so nothing moves for its users. In darkfoto, a script moves the editor classes that live in `Shell/` and `Services/` into `Darkfoto.App.Editor` and the shell's dialogs into `Darkfoto.App.Shell.Dialogs`; `EditorLayerTests` then lists every remaining reference from an editor namespace to a shell namespace, and four tasks shrink that list to empty: the settings records move and the editor writes them through `IEditorSettingsStore`, the shortcut manager stops hooking the window, and the editor reads documents through `IEditorDocuments`. Behaviour is unchanged throughout.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Win32UI, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT, csharpier 1.2.6 (width 100 in darkfoto, 130 in the framework), PowerShell 7.

**Spec:** `docs/superpowers/specs/2026-10-06-imaging-editor-design.md` (decisions D-ED1 to D-ED10; the planning amendments in §9 govern where they differ from §3). Read §1.3, §1.4, §3.3, §3.5 and §9 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — Tasks 3 and 5 are heavy (total 5, the engine's recovery root and darkfoto's) and are delegated; every other task is self-implemented, the highest self-implemented total being 4.

**Plan review:** 2026-10-06 — dr-superpowers:judge-opus — executability 16 / coherence 17 / coverage 18 / assumptions 14 (round 2)

## Global Constraints

- **Two repositories, two branches.** Framework: `C:/Repositories/Personal/darkraise-framework`, a new in-place branch `feat/imaging-editor` cut from `master` (at or after `30a9b8af`). Never a framework worktree for this work: darkraise-modder builds against the framework's working tree by relative path, so a worktree would leave it building `master`. The one exception is Task 13's read-only baseline build for timing, which nothing else builds against. darkfoto: `C:/Repositories/Personal/darkfoto`, a new branch `build/imaging-2a1` cut from `main` (`caf37dde` or later). darkfoto builds against the framework working tree through `DarkraisePath` (default `../../Personal/darkraise-framework`). Tasks 2 to 4 change the framework's code and Tasks 1 and 13 commit framework notes; every other task changes darkfoto. Commit with `git -C <repository>`.
- **This plan, its spec and the register live in the framework under `docs/superpowers/`, which is git-ignored:** a new file there needs `git add -f`.
- **darkfoto's index holds 20 staged deletions under `.claude/agents/`** that predate this plan. Never commit them: stage only the files a task names and commit with `git commit -m "…" -- <paths>`; for a task that moves files with `git mv`, commit with `git commit -m "…" -- src tests build` and confirm with `git show --stat HEAD` that nothing under `.claude/` is in it.
- **Behaviour is unchanged** (spec §4). The one intended change is the framework's own default name (D-ED6): with no `ImagingProcess.Configure` call, the engine now writes `darkraise-imaging` paths and reads `DARKRAISE_IMAGING_*` variables. darkfoto's strings stay byte-identical (Task 5 pins them).
- **Between Task 3 and Task 5 darkfoto's test suites are not run:** darkfoto configures its name only in Task 5, and until then its test engines would read the neutral recovery-root variable. darkfoto must still build in that window.
- Native AOT stays warning-free: `pwsh build/verify-aot.ps1` (darkfoto) passes at the checkpoint (NFR-12).
- darktable is GPL-3.0 and is not read.
- The spec's §9 amendments govern where they differ from its §3; a task that depends on a spec section names it.
- darkfoto sets `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended` for every project, tests included; new code builds with zero warnings there. Ignore warning lines whose path is under `darkraise-framework` when building darkfoto. The framework's imaging projects set the same (D-IM9).
- **Formatting.** darkfoto: `csharpier format <paths>` (the standalone CLI, never `dotnet csharpier`; width 100), and `pwsh build/verify-format.ps1` must pass after every darkfoto task. Framework: `csharpier format <files>` (width 130) on every file a task touches.
- **darkfoto test commands** (Release, in-process runner; this machine has 8 GB, so one suite at a time):
  - Build: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 1500 s)
  - App suite: `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe`
  - Native suite: `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe`
  - Verification suite: `tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe`
  - One class: add `--filter-class <Namespace.Class>`; one namespace: `--filter-namespace <Namespace>` (exact; sub-namespaces are separate). Several `--filter-class` switches OR together. **Mixing filter kinds in one call ANDs them and can run zero tests with a green summary**: run each kind in its own call and read the `total:` line.
  - The full App suite has been killed under memory pressure (register row 15): run it namespace by namespace (`--filter-namespace Darkfoto.App.Tests.<Folder>`, plus `--filter-namespace Darkfoto.App.Tests` for the root), checking free memory between runs.
  - GuiVerify: `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe [check-or-tool-name]` (opens a real window; needs the desktop).
  - Benchmarks: `tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench <rows…>`
- **Framework test commands:** `tools/test-imaging.sh <Namespace>` runs one namespace shard of `Darkraise.Imaging.Tests` (`tools/test-imaging.sh` alone runs every shard, one at a time); one class: `tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class <Namespace.Class>` after `dotnet build tests/Darkraise.Imaging.Tests -c Release -v q -nologo`. `tools/test.sh` runs `Darkraise.Tests`. The `Formats` shard needs about 3.4 GB: never run it beside another suite.
- Run every build and test command with an explicit timeout. Never use a watch mode. After any build or test session run `dotnet build-server shutdown`, and confirm no `testhost`, `Darkraise.Imaging.Tests`, `Darkfoto.*.Tests`, `Darkfoto.GuiVerify` or `dfverify` process you started is still running (`pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"` for one you started; never a blanket kill).
- Comments: none unless the WHY is non-obvious; never reference a task or this plan in a comment. Decision ids (`D-ED6`) and spec sections may appear.
- Commit after every task with a conventional message, subject ≤ 50 characters, imperative, no period. Nothing is pushed; the owner pushes and merges.

## Contracts

Paths are under the repository the entry names.

- **`ImagingProcess`** (framework, `src/Darkraise.Imaging/ImagingProcess.cs`, namespace `Darkraise.Imaging`, `public static class`): `public const string DefaultApplicationName = "darkraise-imaging";`, `public static string ApplicationName { get; }` (starts as the default), `public static void Configure(string applicationName)` (validates, sets the name, and from Task 3 reloads `VerificationHooks`). Task 2 creates it; Task 3 adds the hooks call.
- **`ApplicationPaths`** (framework, `src/Darkraise.Imaging/ApplicationPaths.cs`, `public static class`, pure): `Validate(string)` (throws `ArgumentException` unless the name is non-empty ASCII letters, digits and hyphens), `EnvironmentPrefix(string)` (upper case, hyphens as underscores), `RecoveryRootVariable`, `MarksVariable`, `CrashPointVariable`, `FaultVariable` (prefix plus `_RECOVERY_ROOT`, `_MARKS`, `_CRASHPOINT`, `_FAULT`), `DefaultRecoveryRoot(string)` (`%LOCALAPPDATA%\<name>\recovery`), `ScratchFilePrefix(string)` (`<name>-scratch-`), `ExportPresetPath(string)` (`%APPDATA%\<name>\export-presets.json`), `WorkerThreadName(string, int)` (`<name>-worker-<i>`). Task 2.
- **Engine wiring** (framework, Task 3): `EngineOptions.ApplicationName` (`string?`, null means `ImagingProcess.ApplicationName`); `EngineRuntime.ApplicationName` (`public string`, resolved and validated first in the constructor); `ScratchFile`, `WorkerPool` and `StorageHygiene` take a trailing `string applicationName = ImagingProcess.DefaultApplicationName`; `RecoveryManager` and `ExportPresetStore` derive their defaults through `ApplicationPaths`; `VerificationHooks.UseApplicationName(string)` (internal) and `VerificationHooks.ResetForTests(IDictionary<string, string?> env, string applicationName)` (internal overload).
- **`TempHygieneOptions`** (framework, `tests/Darkraise.Imaging.Testing/TempHygieneOptions.cs`, `public sealed record`): `ApplicationName` (default `ImagingProcess.DefaultApplicationName`), `ExtraPrefixes` (`IReadOnlyList<string>`, default empty), `Containers` (`IReadOnlyList<string>`, default empty), `EvidencePrefix` (`string?`), `static TempHygieneOptions Default` (the default name with containers `darkraise-imaging-test-recovery`, `darkraise-imaging-preset-tests`, `darkraise-imaging-preset-seed`). `TempHygiene.SweepInBackground(TempHygieneOptions? options = null)` and `TempHygiene.Sweep(string tempRoot, TimeSpan minimumAge, TimeSpan evidenceMinimumAge, DateTimeOffset nowUtc, string? protectedPath = null, TempHygieneOptions? options = null)`; null options mean `Default`. Task 4.
- **`DarkfotoProcess`** (darkfoto, `tests/Darkfoto.Verification.Core/DarkfotoProcess.cs`, namespace `Darkfoto.Verification`, `public static class`): `public const string ApplicationName = "darkfoto";`, `public static TempHygieneOptions TempHygiene { get; }` (darkfoto's name, extra prefix `df`, the five darkfoto containers, evidence prefix `darkfoto-guiverify-`), `public static void Configure()`. Task 5.
- **`build/migration/Move-Types.ps1`** (darkfoto): `-Files <comma-separated paths> -ToDirectory <dir> -ToNamespace <ns> -Roots <comma-separated dirs>`. Moves each file with `git mv`, rewrites its file-scoped namespace, then fixes `using` directives across every `*.cs` under the roots (outside `bin` and `obj`); prints each file it changed and a count. Task 7 creates it and uses it; Task 9 uses it again.
- **The editor set** (darkfoto, Task 7 onward): the namespaces `Darkfoto.App.{Canvas, Controls, Develop, Dialogs, Editor, Input, Mvvm, Panels, Ports, Tools}` and their children. Everything else in `Darkfoto.App` is the shell. After Task 7, `src/Darkfoto.App/Editor/` holds the editor classes that lived in `Shell/` and `Services/`, and `src/Darkfoto.App/Shell/Dialogs/` (namespace `Darkfoto.App.Shell.Dialogs`) the shell's dialogs.
- **`EditorLayerTests`** (darkfoto, `tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs`, namespace `Darkfoto.App.Tests.Architecture`): facts `EditorTypes_ReferenceNoShellType`, `EditorSources_ImportNoShellNamespace`, `EditorTypes_NeverHookAWindowsKeyEvents`; arrays `KnownUpwardReferences` (`"<from type> -> <to type>"`), `KnownShellUsings` (`"<path under src/Darkfoto.App>: <namespace>"`), `KnownWindowKeyHooks` (`"<type>"`). Task 8 creates it with the lists Task 8 gives; Tasks 9, 11 and 12 delete entries; all three are empty after Task 12.
- **Settings seam** (darkfoto): `Darkfoto.App.Editor.EditorSettings` (record: `ToolOptions`, `View`, `PanelLayout`, `ExportDefaults`, `Shortcuts`) and `Darkfoto.App.Editor.IEditorSettingsStore` (`EditorSettings Current { get; }`, `void Update(Func<EditorSettings, EditorSettings> mutate)`) in `src/Darkfoto.App/Editor/EditorSettings.cs`; `Darkfoto.App.Services.PreferencesEditorSettingsStore(PreferencesStore)` in `src/Darkfoto.App/Services/PreferencesEditorSettingsStore.cs`; `ShellComposition.EditorSettings` (`IEditorSettingsStore`). Task 10 creates them; Task 11 makes `ToolOptionsViewModel.Persist(IEditorSettingsStore)` and `PanelLayoutController(IEditorSettingsStore, ImmutableArray<string>)` take them. The settings records themselves move to `src/Darkfoto.App/Editor/EditorSettingsRecords.cs` (namespace `Darkfoto.App.Editor`) in Task 9, unchanged.
- **`IEditorDocuments`** (darkfoto, `src/Darkfoto.App/Editor/IEditorDocuments.cs`): `ReadOnlyObservableCollection<DocumentWorkspace> Workspaces { get; }`, `DocumentWorkspace? Active { get; }`, `event EventHandler? ActiveChanged;`. `DocumentRegistry` implements it; `DevelopSessionCoordinator`, `DocumentViewSwitch` and `PlaceFileCommand` take it. Task 12.
- **Settings fixtures** (darkfoto, Task 6): `tests/Darkfoto.App.Tests/Fixtures/settings-pre-seam.json` and `settings-pre-seam.resaved.json`, read by `Darkfoto.App.Tests.Services.SettingsCompatibilityTests`.
- **`tab-switch-timing`** (darkfoto, `tests/Darkfoto.GuiVerify/Checks/TabSwitchTimingTool.cs`, a GuiVerify developer tool run only by name): prints `tab-switch median <m> ms, min <a> ms, max <b> ms over 20 switches`. Task 1.
- **The baseline note** (framework, `docs/superpowers/notes/2026-10-06-imaging-2a1-baseline.md`): the per-folder test counts and timings Task 1 records and Task 13 compares against.

## Assumptions (evidence)

- **The namespace sort compiles and formats.** A dry run on 2026-10-06, in a throwaway worktree of darkfoto `caf37dde` against framework `30a9b8af`, applied Task 7's four `Move-Types.ps1` runs and the `SourceContext` extraction, then `csharpier format src tests`: `dotnet build darkfoto.sln -c Release` succeeded with zero errors and `build/verify-format.ps1` passed. The script reported 16, 5, 8, 2 and 1 files moved and 43, 40, 17, 13 and 4 files updated.
- **One framework test outside `TempHygiene` depends on darkfoto's scratch name:** `TempHygieneTests.LiveEngineScratchFile_SurvivesHoweverStaleItLooks` builds an engine and sweeps its scratch file with darkfoto's options (`tests/Darkraise.Imaging.Tests/Diagnostics/TempHygieneTests.cs:398-425`, found by the plan review), so Task 3 names that engine `darkfoto` and gives it a recovery directory under the test's own root, because a `darkfoto`-named engine would otherwise fall back to the real `%LOCALAPPDATA%\darkfoto\recovery` (the framework's test initializer sets only `DARKRAISE_IMAGING_RECOVERY_ROOT` from Task 3 on; found by the plan review's second round).
- **The upward edges after the sort are exactly Task 8's lists.** The same dry run built `EditorLayerTests` and ran it: it printed the 59 `KnownUpwardReferences`, 15 `KnownShellUsings` and 1 `KnownWindowKeyHooks` entries Task 8 lists, and nothing else. They match the spec's census (§1.3): the settings records and `PreferencesStore`, `RulerUnit`, `DocumentRegistry`, and `ShortcutManager`'s window hook.
- **No test names a moved type by string.** `rg '"Darkfoto\.App\.(Shell|Services|Dialogs|Ports)\.'` over `src` and `tests` finds only `<see cref>` comments (2026-10-06); doc comments are not compiled (no `GenerateDocumentationFile`), so a stale cref cannot fail a build. Task 7 corrects the one that names a moved type.
- **darkfoto has no `.editorconfig` and does not set `EnforceCodeStyleInBuild`,** so an unused `using` is not an error (read 2026-10-06); `EditorLayerTests`' source scan is what keeps editor files free of shell `using`s.
- **`SettingsJsonContext` lists only `DarkfotoSettings`** (`src/Darkfoto.App/Services/SettingsJsonContext.cs`), so every nested record is generated through that root: moving a record to another namespace changes no JSON as long as its property names and `[JsonConverter]` attributes stay (read 2026-10-06).
- **`PreferencesStore.Dispose` saves unconditionally** (`src/Darkfoto.App/Services/PreferencesStore.cs:116-120`), which is how Task 6 produces a re-save without changing anything.
- **Every `Persist` override writes only `ToolOptions`,** through `prefs.Update(s => s with { ToolOptions = … s.ToolOptions … })` (eleven overrides, read 2026-10-06), and `PanelLayoutController` only `PanelLayout` (`Shell/PanelLayoutController.cs:77-84`), so both keep their bodies when the parameter becomes `IEditorSettingsStore`, whose `EditorSettings` has the same member names.
- **The engine's darkfoto strings are exactly spec §1.4's** (`rg -i darkfoto src/Darkraise.Imaging`, 2026-10-06): `RecoveryManager.cs:429-430`, `ScratchFile.cs:28`, `StorageHygiene.cs:13`, `ExportPresetStore.cs:16`, `WorkerPool.cs:21`, `VerificationHooks.cs:35,66-68`, plus comments and the `.dfp` mime type.
- **The framework's tests carry darkfoto literals in 57 files** (`rg -c -i 'darkfoto|"df-'`, 2026-10-06), all in temp names, `DARKFOTO_*` variable keys and the `darkfoto-scratch-*.dat` names `StorageHygiene` must match; `TempHygiene.cs` and `TempHygieneTests.cs` are the only files whose darkfoto names are behaviour rather than labels.
- **Every darkfoto process and test assembly can configure its name before it builds an engine:** `SmokeRunner.Run` (`src/Darkfoto.App/Program.cs:22`), `DfverifyProgram.Run` (`tests/Darkfoto.Benchmarks/DfverifyProgram.cs:20`, which covers `crashhost`), GuiVerify's module initializer (`tests/Darkfoto.GuiVerify/RecoveryRootInitializer.cs:45`, which runs before `Main` and so before the crash-victim branch), and the module initializers of `Darkfoto.App.Tests` (`TempHygieneInitializer.cs:23`), `Darkfoto.Verification.Tests` (`TestRecoveryRootInitializer.cs:18`) and `Darkfoto.Engine.Native.Tests` (`NativeCodecsTests.cs:18`) (read 2026-10-06). `Darkfoto.Engine.Native.Tests` does not reference `Darkfoto.Verification.Core`, so it configures with the literal.
- **GuiVerify developer tools run only when named exactly** (`tests/Darkfoto.GuiVerify/CheckRunner.cs`, `Tools()`), never in the gate, so the timing tool adds nothing to a GuiVerify run or to `GuiVerifyGateTests`.
- **The modder regression baseline** is register row 8's: five FAIL suites predate this work (`MODDER_CONTENTSEARCHTEST`, `MODDER_MODINFOCORPUSTEST`, `MODDER_PALETTEKEYTEST`, `MODDER_SAVEKEYTEST`, `MODDER_SCRIPTEDITTEST`).
- **unverified — Tasks 9, 11 and 12 verify it:** which list entries each of those tasks removes. The dry run covered Tasks 7 and 8 only; Tasks 9 and 11 name the entries they expect to disappear, from the census and the dry-run lists, and each task's own rule (an entry "Found but not listed" stops the task) catches a prediction that is wrong.
- **unverified — Task 13 verifies it:** that the tab-switch median and `develop.scrub` stay within spec §5.1's allowance; nothing in this phase touches the rendering path, so a difference beyond it is a finding to report, not to tune.

## Task index

1. Add the tab-switch timing tool and record the baselines
2. Add the application name to the engine
3. Derive the engine's strings from the application name
4. Let the temp sweep name its application
5. Configure darkfoto's name in every darkfoto process
6. Pin the settings file before the seam
7. Sort the editor classes into editor namespaces
8. Add the editor-layer architecture test
9. Move the editor's settings records into the editor
10. Add the editor settings store
11. Persist tool options and panel layout through the store
12. Read documents through IEditorDocuments and stop hooking the window
13. Phase 2a-1 checkpoint

---

### Task 1: Add the tab-switch timing tool and record the baselines

**Files:**
- Create: `C:/Repositories/Personal/darkfoto/tests/Darkfoto.GuiVerify/Checks/TabSwitchTimingTool.cs`
- Modify: `C:/Repositories/Personal/darkfoto/tests/Darkfoto.GuiVerify/Checks/SeveralPicturesCheck.cs:59,276,301`
- Modify: `C:/Repositories/Personal/darkfoto/tests/Darkfoto.GuiVerify/CheckRunner.cs` (`Tools()`)
- Create: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/notes/2026-10-06-imaging-2a1-baseline.md`

**Interfaces:**
- Consumes: nothing.
- Produces: `tab-switch-timing` and the baseline note (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Cut both branches**

```bash
git -C C:/Repositories/Personal/darkraise-framework switch -c feat/imaging-editor master
git -C C:/Repositories/Personal/darkfoto switch -c build/imaging-2a1 main
```

Expected: both report the new branch. `git -C C:/Repositories/Personal/darkraise-framework status --short` shows nothing outside `docs/superpowers/` (git-ignored).

- [ ] **Step 2: Open `SeveralPicturesCheck`'s palette and pixel match to the new tool**

In `tests/Darkfoto.GuiVerify/Checks/SeveralPicturesCheck.cs` change three modifiers and nothing else:
- line 59: `private static readonly (string Label, QuadrantColors Colors)[] Palettes =` → `internal static readonly (string Label, QuadrantColors Colors)[] Palettes =`
- line 276: `private readonly record struct QuadrantSample(` → `internal readonly record struct QuadrantSample(`
- line 301: `private static bool Match(` → `internal static bool Match(`

- [ ] **Step 3: Write the tool**

Create `tests/Darkfoto.GuiVerify/Checks/TabSwitchTimingTool.cs`:

```csharp
using System.Diagnostics;

namespace Darkfoto.GuiVerify.Checks;

/// <summary>
/// Developer tool, run only by name: how long switching between two open pictures takes, from
/// <c>DocumentRegistry.SetActive</c> until the canvas shows the incoming picture's pixels. Editor spec §9.9:
/// phase 2a moves the code that switch runs, and this is the number that must not move with it. It asserts
/// only that every switch lands; the timing is printed, never judged, because one machine's number means
/// nothing except beside another build measured the same way.
/// </summary>
internal sealed class TabSwitchTimingTool : IGuiCheck
{
    private const int TimeoutMs = 20_000;
    private const int Switches = 20;

    public string Name => "tab-switch-timing";

    public void Run(GuiCheckContext ctx)
    {
        var region = CanvasSampling.CanvasRegion(ctx);
        ctx.CloseAllDocuments();
        var paths = new List<string>(2);
        try
        {
            for (int i = 0; i < 2; i++)
            {
                string path = PhotoReachesCanvasCheck.FixturePath(region, SeveralPicturesCheck.Palettes[i].Colors);
                paths.Add(path);
                ctx.NextOpenPath = path;
                ctx.Open.Execute();
                int expectedTabs = i + 1;
                Verify.That(
                    ctx.PumpUntil(
                        () => ctx.Canvas.Workspace?.FilePath == path && ctx.Tabs.Tabs.Count == expectedTabs,
                        TimeoutMs
                    ),
                    $"picture {expectedTabs} never opened; the open reported: {ctx.LastOpenError ?? "(nothing)"}"
                );
            }

            var workspaces = ctx.Documents.Workspaces.ToArray();
            var timings = new List<double>(Switches);
            for (int n = 0; n < Switches; n++)
            {
                int target = n % 2;
                var expected = SeveralPicturesCheck.Palettes[target].Colors;
                var clock = Stopwatch.StartNew();
                ctx.Documents.SetActive(workspaces[target]);
                var (_, matched) = CanvasSampling.PumpUntilOnScreen(
                    ctx,
                    shot => SeveralPicturesCheck.Match(ctx, shot, region, expected, out _),
                    TimeoutMs
                );
                clock.Stop();
                Verify.That(
                    matched,
                    $"switch {n + 1} to picture {target + 1} never reached the canvas within {TimeoutMs} ms"
                );
                timings.Add(clock.Elapsed.TotalMilliseconds);
            }

            timings.Sort();
            double median = (timings[(Switches / 2) - 1] + timings[Switches / 2]) / 2;
            Console.WriteLine(
                FormattableString.Invariant(
                    $"     tab-switch median {median:F1} ms, min {timings[0]:F1} ms, max {timings[^1]:F1} ms over {Switches} switches"
                )
            );
        }
        finally
        {
            try
            {
                ctx.CloseAllDocuments();
            }
            catch (GuiCheckFailedException ex)
            {
                Console.WriteLine($"     (closing the documents failed: {ex.Message})");
            }

            foreach (string path in paths)
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"     (could not delete the fixture at {path}: {ex.Message})");
                }
            }
        }
    }
}
```

The first switch targets index 0 because the second picture opened is the active one.

- [ ] **Step 4: Register it as a developer tool**

In `tests/Darkfoto.GuiVerify/CheckRunner.cs` change

```csharp
    internal static IGuiCheck[] Tools() => [new Checks.UiTourCheck()];
```

to

```csharp
    internal static IGuiCheck[] Tools() => [new Checks.UiTourCheck(), new Checks.TabSwitchTimingTool()];
```

- [ ] **Step 5: Build and format**

Run from `C:/Repositories/Personal/darkfoto`: `csharpier format tests/Darkfoto.GuiVerify`, then `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 1500 s), then `pwsh build/verify-format.ps1`.
Expected: the build succeeds with zero errors and the gate prints `formatting gate PASSED`.

- [ ] **Step 6: Run the tool three times**

Run `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe tab-switch-timing` (timeout 300 s) three times, nothing else running.
Expected: each run passes and prints one `tab-switch median … ms` line. Keep the three lines.

- [ ] **Step 7: Run develop.scrub three times**

Run `tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench develop.scrub develop.scrub.detail` (timeout 900 s) three times.
Expected: each prints a `develop.scrub` and a `develop.scrub.detail` line with a time in ms. Keep them.

- [ ] **Step 8: Record the test counts per folder**

Run this in PowerShell from `C:/Repositories/Personal/darkfoto` once per suite (`Darkfoto.App.Tests`, `Darkfoto.Engine.Native.Tests`, `Darkfoto.Verification.Tests`), with `$exe` the suite's executable from the Global Constraints and `$root` its assembly name:

```powershell
& $exe --list-tests |
    Where-Object { $_ -match '^\s+Darkfoto\.' } |
    ForEach-Object {
        $name = ($_.Trim() -split '\(')[0]
        $rest = $name.Substring($root.Length + 1).Split('.')
        if ($rest.Count -ge 3) { $rest[0] } else { '(root)' }
    } |
    Group-Object | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }
```

Then the framework: `dotnet build C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests -c Release -v q -nologo` and the same script with `$exe = 'C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe'`, `$root = 'Darkraise.Imaging.Tests'` and `'^\s+Darkraise\.'` as the match.
Expected: one `<folder> <count>` line per folder for each suite.

- [ ] **Step 9: Write the baseline note**

Create `C:/Repositories/Personal/darkraise-framework/docs/superpowers/notes/2026-10-06-imaging-2a1-baseline.md` holding: the darkfoto commit this task produces (fill it in after Step 10) and the framework commit (`git -C C:/Repositories/Personal/darkraise-framework rev-parse --short HEAD`), the three tab-switch lines, the three `develop.scrub` and `develop.scrub.detail` lines, and the four per-folder count lists, each under a heading naming its suite. Plain lists, no commentary.

- [ ] **Step 10: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add tests/Darkfoto.GuiVerify/Checks/TabSwitchTimingTool.cs tests/Darkfoto.GuiVerify/Checks/SeveralPicturesCheck.cs tests/Darkfoto.GuiVerify/CheckRunner.cs
git -C C:/Repositories/Personal/darkfoto commit -m "test(guiverify): time switching between pictures" -- tests/Darkfoto.GuiVerify
git -C C:/Repositories/Personal/darkfoto rev-parse --short HEAD
```

Write that commit id into the note as `BASELINE`, then:

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/notes/2026-10-06-imaging-2a1-baseline.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record the 2a-1 baselines"
```

---

### Task 2: Add the application name to the engine

**Files:**
- Create: `C:/Repositories/Personal/darkraise-framework/src/Darkraise.Imaging/ImagingProcess.cs`
- Create: `C:/Repositories/Personal/darkraise-framework/src/Darkraise.Imaging/ApplicationPaths.cs`
- Test: `C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Tests/Runtime/ApplicationNameTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `ImagingProcess` and `ApplicationPaths` (Contracts). Nothing reads them yet; Task 3 wires the engine to them.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Imaging.Tests/Runtime/ApplicationNameTests.cs`:

```csharp
using Xunit;

namespace Darkraise.Imaging.Tests.Runtime;

public sealed class ApplicationNameTests
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    [Fact]
    public void TheFrameworksTests_RunUnderTheDefaultName()
    {
        Assert.Equal("darkraise-imaging", ImagingProcess.DefaultApplicationName);
        Assert.Equal(ImagingProcess.DefaultApplicationName, ImagingProcess.ApplicationName);
    }

    [Fact]
    public void TheDefaultName_DerivesItsOwnStrings()
    {
        const string name = ImagingProcess.DefaultApplicationName;
        Assert.Equal("DARKRAISE_IMAGING_RECOVERY_ROOT", ApplicationPaths.RecoveryRootVariable(name));
        Assert.Equal("DARKRAISE_IMAGING_MARKS", ApplicationPaths.MarksVariable(name));
        Assert.Equal("DARKRAISE_IMAGING_CRASHPOINT", ApplicationPaths.CrashPointVariable(name));
        Assert.Equal("DARKRAISE_IMAGING_FAULT", ApplicationPaths.FaultVariable(name));
        Assert.Equal("darkraise-imaging-scratch-", ApplicationPaths.ScratchFilePrefix(name));
        Assert.Equal("darkraise-imaging-worker-3", ApplicationPaths.WorkerThreadName(name, 3));
        Assert.Equal(Path.Combine(LocalAppData, "darkraise-imaging", "recovery"), ApplicationPaths.DefaultRecoveryRoot(name));
        Assert.Equal(Path.Combine(AppData, "darkraise-imaging", "export-presets.json"), ApplicationPaths.ExportPresetPath(name));
    }

    [Fact]
    public void ANamedApplication_DerivesItsStringsFromItsName()
    {
        Assert.Equal("DARKFOTO_RECOVERY_ROOT", ApplicationPaths.RecoveryRootVariable("darkfoto"));
        Assert.Equal("darkfoto-scratch-", ApplicationPaths.ScratchFilePrefix("darkfoto"));
        Assert.Equal("MY_APP2_FAULT", ApplicationPaths.FaultVariable("my-app2"));
        Assert.Equal("my-app2-worker-0", ApplicationPaths.WorkerThreadName("my-app2", 0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("dark foto")]
    [InlineData("dark_foto")]
    [InlineData("darkf\u00f6to")]
    [InlineData("a/b")]
    public void AnInvalidName_IsRejectedAndLeavesTheProcessNameAlone(string name)
    {
        Assert.Throws<ArgumentException>(() => ApplicationPaths.Validate(name));
        Assert.Throws<ArgumentException>(() => ApplicationPaths.ScratchFilePrefix(name));
        Assert.Throws<ArgumentException>(() => ImagingProcess.Configure(name));
        Assert.Equal(ImagingProcess.DefaultApplicationName, ImagingProcess.ApplicationName);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet build tests/Darkraise.Imaging.Tests -c Release -v q -nologo` (from the framework root, timeout 900 s).
Expected: the build fails with CS0103 / CS0246 for `ImagingProcess` and `ApplicationPaths`.

- [ ] **Step 3: Write `ApplicationPaths`**

Create `src/Darkraise.Imaging/ApplicationPaths.cs`:

```csharp
namespace Darkraise.Imaging;

/// <summary>
/// Every string the engine writes or reads that names an application, derived from one application name
/// (editor spec D-ED6). Pure: a host can ask what its paths are without configuring anything.
/// </summary>
public static class ApplicationPaths
{
    /// <summary>
    /// A name becomes a path segment and part of environment-variable names, so it holds only ASCII
    /// letters, digits and hyphens.
    /// </summary>
    public static void Validate(string applicationName)
    {
        ArgumentException.ThrowIfNullOrEmpty(applicationName);
        foreach (char c in applicationName)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-')
                throw new ArgumentException(
                    $"An application name holds only ASCII letters, digits and hyphens: '{applicationName}'.",
                    nameof(applicationName)
                );
        }
    }

    public static string EnvironmentPrefix(string applicationName)
    {
        Validate(applicationName);
        return applicationName.ToUpperInvariant().Replace('-', '_');
    }

    public static string RecoveryRootVariable(string applicationName) => EnvironmentPrefix(applicationName) + "_RECOVERY_ROOT";

    public static string MarksVariable(string applicationName) => EnvironmentPrefix(applicationName) + "_MARKS";

    public static string CrashPointVariable(string applicationName) => EnvironmentPrefix(applicationName) + "_CRASHPOINT";

    public static string FaultVariable(string applicationName) => EnvironmentPrefix(applicationName) + "_FAULT";

    public static string DefaultRecoveryRoot(string applicationName)
    {
        Validate(applicationName);
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            applicationName,
            "recovery"
        );
    }

    public static string ScratchFilePrefix(string applicationName)
    {
        Validate(applicationName);
        return applicationName + "-scratch-";
    }

    public static string ExportPresetPath(string applicationName)
    {
        Validate(applicationName);
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            applicationName,
            "export-presets.json"
        );
    }

    public static string WorkerThreadName(string applicationName, int index)
    {
        Validate(applicationName);
        return $"{applicationName}-worker-{index}";
    }
}
```

- [ ] **Step 4: Write `ImagingProcess`**

Create `src/Darkraise.Imaging/ImagingProcess.cs`:

```csharp
namespace Darkraise.Imaging;

/// <summary>
/// The application name this process runs under (editor spec D-ED10). Every engine derives its recovery
/// root, scratch prefix, export-preset path, worker names and verification variables from it, unless
/// <see cref="EngineOptions.ApplicationName"/> names another.
/// </summary>
public static class ImagingProcess
{
    public const string DefaultApplicationName = "darkraise-imaging";

    private static string s_applicationName = DefaultApplicationName;

    public static string ApplicationName => Volatile.Read(ref s_applicationName);

    /// <summary>
    /// Process-wide on purpose: the verification hooks are static, so a host calls this once at start-up,
    /// before anything can mark, sweep or build an engine. Calling it again with the same name does nothing,
    /// so a second assembly's initializer cannot reset hooks a running test has armed.
    /// </summary>
    public static void Configure(string applicationName)
    {
        ApplicationPaths.Validate(applicationName);
        string previous = Interlocked.Exchange(ref s_applicationName, applicationName);
        if (string.Equals(previous, applicationName, StringComparison.Ordinal))
            return;
    }
}
```

The `<see cref="EngineOptions.ApplicationName"/>` resolves once Task 3 adds the member; doc comments are not compiled into errors here, but if the build reports CS1574 for it, write `<c>EngineOptions.ApplicationName</c>` instead.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet build tests/Darkraise.Imaging.Tests -c Release -v q -nologo`, then `tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Runtime.ApplicationNameTests` (timeout 300 s).
Expected: `total: 8` (three facts and the theory's five rows), `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/ImagingProcess.cs src/Darkraise.Imaging/ApplicationPaths.cs tests/Darkraise.Imaging.Tests/Runtime/ApplicationNameTests.cs
git add src/Darkraise.Imaging/ImagingProcess.cs src/Darkraise.Imaging/ApplicationPaths.cs tests/Darkraise.Imaging.Tests/Runtime/ApplicationNameTests.cs
git commit -m "feat(imaging): add the application name"
```

---

### Task 3: Derive the engine's strings from the application name

**Files:**
- Modify: `C:/Repositories/Personal/darkraise-framework/src/Darkraise.Imaging/EngineOptions.cs`
- Modify: `src/Darkraise.Imaging/EngineRuntime.cs:47-71` (framework)
- Modify: `src/Darkraise.Imaging/Memory/ScratchFile.cs:24-28`, `src/Darkraise.Imaging/Scheduling/WorkerPool.cs:16-23`, `src/Darkraise.Imaging/Recovery/StorageHygiene.cs:11-13`, `src/Darkraise.Imaging/Recovery/RecoveryManager.cs:14,125,427-430`, `src/Darkraise.Imaging/Formats/Export/ExportPresetStore.cs:8,15-16`, `src/Darkraise.Imaging/Diagnostics/VerificationHooks.cs`, `src/Darkraise.Imaging/ImagingProcess.cs` (framework)
- Modify: every `*.cs` under `tests/Darkraise.Imaging.Tests` and `tests/Darkraise.Imaging.Testing` that carries a darkfoto literal, except `TempHygiene.cs` and `Diagnostics/TempHygieneTests.cs` (scripted, Step 7)
- Test: `tests/Darkraise.Imaging.Tests/Runtime/ApplicationNameTests.cs` (framework)

**Interfaces:**
- Consumes: `ImagingProcess`, `ApplicationPaths` (Task 2).
- Produces: the engine wiring entry of Contracts.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing engine tests**

Append to the class in `tests/Darkraise.Imaging.Tests/Runtime/ApplicationNameTests.cs`, and add `using Darkraise.Imaging.Diagnostics;` and `using Darkraise.Imaging.Gpu;` at the top and `[Collection("VerificationHooks")]` above the class (it now resets the static hooks, as `DiagnosticsTests` does):

```csharp
    [Fact]
    public async Task AnEnginesOwnName_OverridesTheProcessName()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-appname-").FullName;
        try
        {
            await using var engine = EngineRuntime.Create(
                new EngineOptions
                {
                    ApplicationName = "override-test",
                    ScratchDirectory = dir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(dir, "recovery") },
                }
            );
            Assert.Equal("override-test", engine.ApplicationName);
            Assert.StartsWith("override-test-scratch-", Path.GetFileName(engine.Scratch.FilePath), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public async Task AnEngineWithNoName_TakesTheProcessName()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-appname-").FullName;
        try
        {
            await using var engine = EngineRuntime.Create(
                new EngineOptions
                {
                    ScratchDirectory = dir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(dir, "recovery") },
                }
            );
            Assert.Equal(ImagingProcess.ApplicationName, engine.ApplicationName);
            Assert.StartsWith("darkraise-imaging-scratch-", Path.GetFileName(engine.Scratch.FilePath), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void AnInvalidEngineName_ThrowsBeforeCreatingScratch()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-rt-{Guid.NewGuid():N}");
        Assert.Throws<ArgumentException>(() =>
            EngineRuntime.Create(
                new EngineOptions
                {
                    ApplicationName = "bad name",
                    ScratchDirectory = dir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                }
            )
        );
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public void VerificationHooks_ReadTheNamedApplicationsVariablesOnly()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-marks-{Guid.NewGuid():N}.log");
        try
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["OTHER_APP_MARKS"] = path }, "other-app");
            VerificationHooks.Mark("named");
            VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["DARKRAISE_IMAGING_MARKS"] = path }, "other-app");
            VerificationHooks.Mark("ignored");

            var marks = File.ReadAllLines(path).Select(line => line.Split(';')[0]).ToList();
            Assert.Contains("named", marks);
            Assert.DoesNotContain("ignored", marks);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>(), ImagingProcess.ApplicationName);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void UseApplicationName_ReloadsTheHooksFromTheEnvironment()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-marks-{Guid.NewGuid():N}.log");
        Environment.SetEnvironmentVariable("HOOKS_RELOAD_TEST_MARKS", path);
        try
        {
            VerificationHooks.UseApplicationName("hooks-reload-test");
            VerificationHooks.Mark("reloaded");

            Assert.Contains("reloaded", File.ReadAllLines(path).Select(line => line.Split(';')[0]));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOOKS_RELOAD_TEST_MARKS", null);
            VerificationHooks.ResetForTests(new Dictionary<string, string?>(), ImagingProcess.ApplicationName);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
```

- [ ] **Step 2: Run the build to verify it fails**

Run: `dotnet build tests/Darkraise.Imaging.Tests -c Release -v q -nologo` (timeout 900 s).
Expected: CS0117 / CS1061 for `EngineOptions.ApplicationName`, `EngineRuntime.ApplicationName`, `VerificationHooks.UseApplicationName` and the two-argument `ResetForTests`.

- [ ] **Step 3: Give the options and the runtime a name**

In `src/Darkraise.Imaging/EngineOptions.cs`, add as the record's first member:

```csharp
    public string? ApplicationName { get; init; } // null: ImagingProcess.ApplicationName (D-ED10)
```

In `src/Darkraise.Imaging/EngineRuntime.cs` add a public property beside `RawDecoder`:

```csharp
    public string ApplicationName { get; }
```

and make the constructor's first two statements, before `RawDecoder = options.RawDecoder;`:

```csharp
        ApplicationName = options.ApplicationName ?? ImagingProcess.ApplicationName;
        ApplicationPaths.Validate(ApplicationName);
```

Then change, in the same constructor:
- `Scratch = new ScratchFile(scratchDirectory, SessionId, Memory);` → `Scratch = new ScratchFile(scratchDirectory, SessionId, Memory, ApplicationName);`
- `Workers = new WorkerPool(options.WorkerThreads ?? Environment.ProcessorCount);` → `Workers = new WorkerPool(options.WorkerThreads ?? Environment.ProcessorCount, ApplicationName);`
- `Hygiene = new Recovery.StorageHygiene(Recovery.RecoveryRoot, scratchDirectory, options.Recovery);` → `Hygiene = new Recovery.StorageHygiene(Recovery.RecoveryRoot, scratchDirectory, options.Recovery, ApplicationName);`

- [ ] **Step 4: Derive the scratch, worker, hygiene, recovery and preset strings**

`src/Darkraise.Imaging/Memory/ScratchFile.cs`: the constructor becomes

```csharp
    public ScratchFile(
        string directory,
        string sessionId,
        MemoryManager memory,
        string applicationName = ImagingProcess.DefaultApplicationName
    )
```

and its file-name line becomes `FilePath = Path.Combine(directory, $"{ApplicationPaths.ScratchFilePrefix(applicationName)}{sessionId}.dat");`.

`src/Darkraise.Imaging/Scheduling/WorkerPool.cs`: the constructor becomes `public WorkerPool(int threadCount, string applicationName = ImagingProcess.DefaultApplicationName)` and the thread line `_threads[i] = new Thread(WorkerLoop) { IsBackground = true, Name = ApplicationPaths.WorkerThreadName(applicationName, i) };`.

`src/Darkraise.Imaging/Recovery/StorageHygiene.cs`: the primary constructor becomes

```csharp
internal sealed class StorageHygiene(
    string recoveryRoot,
    string scratchRoot,
    RecoveryOptions options,
    string applicationName = ImagingProcess.DefaultApplicationName
)
```

replace `private const string ScratchPrefix = "darkfoto-scratch-";` with `private readonly string _scratchPrefix = ApplicationPaths.ScratchFilePrefix(applicationName);`, and replace every other `ScratchPrefix` in the file with `_scratchPrefix` (they are in `SweepOrphanScratchFiles`).

`src/Darkraise.Imaging/Recovery/RecoveryManager.cs`: line 14's comment becomes `// default %LOCALAPPDATA%\<application name>\recovery (ApplicationPaths.DefaultRecoveryRoot)`; line 125 becomes `_recoveryRoot = ResolveBaseDirectory(options.RecoveryDirectory, runtime.ApplicationName);`; and `ResolveBaseDirectory` becomes

```csharp
    private static string ResolveBaseDirectory(string? configured, string applicationName) =>
        configured
        ?? Environment.GetEnvironmentVariable(ApplicationPaths.RecoveryRootVariable(applicationName))
        ?? ApplicationPaths.DefaultRecoveryRoot(applicationName);
```

`src/Darkraise.Imaging/Formats/Export/ExportPresetStore.cs`: line 8's comment starts `// %APPDATA%\<application name>\export-presets.json (doc 10 §Export pipeline)`, and `DefaultPath()` becomes `private static string DefaultPath() => ApplicationPaths.ExportPresetPath(ImagingProcess.ApplicationName);`.

- [ ] **Step 5: Let the verification hooks take the name**

In `src/Darkraise.Imaging/Diagnostics/VerificationHooks.cs`:
- add the field `private static string s_prefix = ApplicationPaths.EnvironmentPrefix(ImagingProcess.DefaultApplicationName);` above `s_marksPath`;
- in `Checkpoint`, `Environment.FailFast($"DARKFOTO_CRASHPOINT {name}");` → `Environment.FailFast($"{s_prefix}_CRASHPOINT {name}");`;
- in `LoadFrom`, read `get(s_prefix + "_MARKS")`, `get(s_prefix + "_CRASHPOINT")` and `get(s_prefix + "_FAULT")`;
- add, beside `ResetForTests`:

```csharp
    internal static void UseApplicationName(string applicationName)
    {
        s_prefix = ApplicationPaths.EnvironmentPrefix(applicationName);
        s_crashHits = s_faultHits = 0;
        LoadFrom(key => Environment.GetEnvironmentVariable(key));
    }

    internal static void ResetForTests(IDictionary<string, string?> env, string applicationName)
    {
        s_prefix = ApplicationPaths.EnvironmentPrefix(applicationName);
        ResetForTests(env);
    }
```

In `src/Darkraise.Imaging/ImagingProcess.cs`, add `Diagnostics.VerificationHooks.UseApplicationName(applicationName);` as `Configure`'s last statement, after the early `return` for an unchanged name, so only a real change reloads the hooks.

- [ ] **Step 6: Build the engine**

Run: `dotnet build src/Darkraise.Imaging -c Release -v q -nologo` (timeout 900 s).
Expected: success, zero warnings from `Darkraise.Imaging`.

- [ ] **Step 7: Move the framework's tests to the default name**

Run in PowerShell from the framework root:

```powershell
$files = Get-ChildItem tests/Darkraise.Imaging.Tests, tests/Darkraise.Imaging.Testing -Recurse -Filter *.cs -File |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Name -notin 'TempHygiene.cs', 'TempHygieneTests.cs' }
foreach ($file in $files) {
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $text = [Text.Encoding]::UTF8.GetString($bytes, ($bom ? 3 : 0), $bytes.Length - ($bom ? 3 : 0))
    $next = $text -replace 'DARKFOTO_', 'DARKRAISE_IMAGING_' `
                  -replace '(\$?)"darkfoto-', '$1"darkraise-imaging-' `
                  -replace '(\$?)"df-', '$1"darkraise-imaging-'
    if ($next -ne $text) {
        [IO.File]::WriteAllText($file.FullName, $next, [Text.UTF8Encoding]::new($bom))
        Resolve-Path -Relative $file.FullName
    }
}
```

Then: `rg -n 'DARKFOTO_|"darkfoto-|"df-' tests/Darkraise.Imaging.Tests tests/Darkraise.Imaging.Testing`.
Expected: matches only in `tests/Darkraise.Imaging.Testing/TempHygiene.cs` and `tests/Darkraise.Imaging.Tests/Diagnostics/TempHygieneTests.cs` (Task 4 owns both). `TestRecoveryRootInitializer.cs` now sets `DARKRAISE_IMAGING_RECOVERY_ROOT` under `darkraise-imaging-test-recovery`, and the `Hygiene*` files write `darkraise-imaging-scratch-*.dat`.

- [ ] **Step 8: Keep the live-engine sweep test darkfoto-shaped**

`TempHygieneTests.LiveEngineScratchFile_SurvivesHoweverStaleItLooks` (`tests/Darkraise.Imaging.Tests/Diagnostics/TempHygieneTests.cs:398-425`) builds a real engine and then expects the darkfoto-shaped sweep to collect that engine's scratch file once it is released. With no name the engine now writes `darkraise-imaging-scratch-…`, which that sweep does not own. In its `EngineOptions` initializer add `ApplicationName = "darkfoto",` as the first member, so the engine writes `darkfoto-scratch-…` as before (the test's doc comment already describes that name), and add `Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(_root, "recovery") },` as its last member. The second member is not optional: a `darkfoto`-named engine reads `DARKFOTO_RECOVERY_ROOT`, which this suite's initializer no longer sets, so without it the engine would lock a session in, and sweep, the real `%LOCALAPPDATA%\darkfoto\recovery`. A `recovery` folder carries no owned prefix, so both of the test's sweep counts stay as they are.

- [ ] **Step 9: Run the tests to verify they pass**

Run `dotnet build tests/Darkraise.Imaging.Tests -c Release -v q -nologo`, then these shards one at a time with `tools/test-imaging.sh`: `Darkraise.Imaging.Tests.Runtime`, `Darkraise.Imaging.Tests.Recovery`, `Darkraise.Imaging.Tests.Memory`, `Darkraise.Imaging.Tests.Scheduling`, `Darkraise.Imaging.Tests.Kernels`, `Darkraise.Imaging.Tests.Diagnostics`, `Darkraise.Imaging.Tests.History`, `Darkraise.Imaging.Tests.Develop`, `Darkraise.Imaging.Tests.Documents`, `Darkraise.Imaging.Tests` (the root), and these `Formats` classes through the executable (one call, several `--filter-class`): `Darkraise.Imaging.Tests.Formats.ExportPresetStoreTests`, `…Formats.AtomicSaveTests`, `…Formats.CameraProfileStoreTests`, `…Formats.DfpMetadataRoundTripTests`, `…Formats.DfpProfileRoundTripTests`, `…Formats.DfpRoundTripTests`, `…Formats.FaultInjectionTests`, `…Formats.FaultChannelIsolationTests`, `…Formats.ExportServiceTests`, `…Formats.DfpEntryCapTests`, `…Formats.DfpManifestCapTests` (the last five arm faults through the renamed variable).
Expected: every run `failed: 0`; `ApplicationNameTests` runs 13 tests (8 from Task 2, 5 added here).

- [ ] **Step 10: Format and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format $(git diff --name-only -- '*.cs')
git add -u src tests
git commit -m "feat(imaging): derive engine strings from the name" -m "The recovery root, scratch prefix, export-preset path, worker names
and verification variables derive from the application name (D-ED6,
D-ED10). The framework's own tests run under darkraise-imaging."
```

---

### Task 4: Let the temp sweep name its application

**Files:**
- Create: `C:/Repositories/Personal/darkraise-framework/tests/Darkraise.Imaging.Testing/TempHygieneOptions.cs`
- Modify: `tests/Darkraise.Imaging.Testing/TempHygiene.cs` (framework)
- Modify: `tests/Darkraise.Imaging.Tests/Diagnostics/TempHygieneTests.cs` (framework)
- Modify: `tests/Darkraise.Imaging.Tests/TestRecoveryRootInitializer.cs:6-11,28-32`, `tests/Darkraise.Imaging.Tests/ParallelismCap.cs:3`, `src/Darkraise.Imaging/README.md:38-42` (framework)

**Interfaces:**
- Consumes: `ApplicationPaths`, `ImagingProcess.DefaultApplicationName` (Task 2).
- Produces: `TempHygieneOptions` and the new `TempHygiene` signatures (Contracts).

**Items:** 17

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the options record**

Create `tests/Darkraise.Imaging.Testing/TempHygieneOptions.cs`:

```csharp
namespace Darkraise.Imaging.Testing;

/// <summary>
/// Whose leftovers <see cref="TempHygiene"/> may collect. A name is owned when it starts with the
/// application name or one of <see cref="ExtraPrefixes"/>, then a hyphen, and ends in a machine-made token.
/// </summary>
public sealed record TempHygieneOptions
{
    public static TempHygieneOptions Default { get; } =
        new()
        {
            Containers =
            [
                "darkraise-imaging-test-recovery",
                "darkraise-imaging-preset-tests",
                "darkraise-imaging-preset-seed",
            ],
        };

    public string ApplicationName { get; init; } = ImagingProcess.DefaultApplicationName;

    /// <summary>Prefixes owned besides the application name, such as darkfoto's short <c>df</c>.</summary>
    public IReadOnlyList<string> ExtraPrefixes { get; init; } = [];

    /// <summary>Fixed-name parents whose children are judged by their own ages; see <see cref="TempHygiene"/>.</summary>
    public IReadOnlyList<string> Containers { get; init; } = [];

    /// <summary>
    /// The prefix of files a person reads — a transcript or a failure capture — kept for
    /// <see cref="TempHygiene.EvidenceMinimumAge"/> rather than the ordinary age bar. Null: there are none.
    /// </summary>
    public string? EvidencePrefix { get; init; }

    internal IEnumerable<string> OwnedPrefixes => [ApplicationName, .. ExtraPrefixes];
}
```

- [ ] **Step 2: Make `TempHygiene` read the options**

In `tests/Darkraise.Imaging.Testing/TempHygiene.cs`:

1. Delete `private const string RecoveryRootVariable = "DARKFOTO_RECOVERY_ROOT";`, the `Containers` array with its doc comment, both `[GeneratedRegex]` declarations (`OwnedName`, `EvidenceName`) with their doc comments, and the three helpers `IsOwned`, `IsEvidence`, `IsContainer`.
2. Add, where `OwnedName` was:

```csharp
    /// <summary>
    /// A name an owner wrote: one of its prefixes, any dash-separated words, then a token only a machine
    /// produces. In order: <see cref="Path.GetRandomFileName"/>'s 8.3 form over its base-32 alphabet; a GUID
    /// in either format, bare or with up to two extensions; and, for files only, an engine session id (a
    /// scratch file) or a timestamp with an optional pid (a GuiVerify transcript or capture). Lower-case
    /// throughout because every producer is; nothing here case-folds.
    /// </summary>
    private static Regex OwnedName(TempHygieneOptions options) =>
        new(
            "^(?:" + string.Join('|', options.OwnedPrefixes.Select(Regex.Escape)) + ")-(?:.*-)?(?:"
                + @"[a-z0-5]{8}\.[a-z0-5]{3}"
                + @"|(?:[0-9a-f]{32}|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})(?:\.[a-z0-9]{1,8}){0,2}"
                + @"|(?:[0-9a-f]{12}|[0-9]{8}-[0-9]{6}-[0-9]{3}(?:-[0-9]{1,10})?)(?:\.[a-z0-9]{1,8}){1,2}"
                + ")$",
            RegexOptions.CultureInvariant
        );

    /// <summary>
    /// The files a person reads: the evidence prefix, any words, then a timestamp with an optional pid,
    /// ending <c>.log</c> or <c>.png</c>. The timestamp is what marks them; scratch under the same prefix
    /// carries GUIDs.
    /// </summary>
    private static Regex? EvidenceName(TempHygieneOptions options) =>
        options.EvidencePrefix is { } prefix
            ? new(
                "^" + Regex.Escape(prefix) + @"(?:.*-)?[0-9]{8}-[0-9]{6}-[0-9]{3}(?:-[0-9]{1,10})?\.(?:log|png)$",
                RegexOptions.CultureInvariant
            )
            : null;
```

3. `SweepInBackground()` becomes `SweepInBackground(TempHygieneOptions? options = null)`; its body starts `options ??= TempHygieneOptions.Default;` before the `Interlocked.Exchange` guard, reads `string? protectedPath = Environment.GetEnvironmentVariable(ApplicationPaths.RecoveryRootVariable(options.ApplicationName));`, and calls `Sweep(root, DefaultMinimumAge, EvidenceMinimumAge, DateTimeOffset.UtcNow, protectedPath, options);`.
4. `Sweep`'s signature gains a last parameter `TempHygieneOptions? options = null`, documented `<param name="options">Whose names are owned; null is <see cref="TempHygieneOptions.Default"/>.</param>`. Its body starts `options ??= TempHygieneOptions.Default; var owned = OwnedName(options); var evidence = EvidenceName(options);`, and inside the loop:
   - `if (entry is DirectoryInfo dir && IsContainer(dir.Name))` → `if (entry is DirectoryInfo dir && options.Containers.Contains(dir.Name, StringComparer.Ordinal))`
   - `if (!IsOwned(entry.Name) || Overlaps(entry.FullName, protectedFull))` → `if (!owned.IsMatch(entry.Name) || Overlaps(entry.FullName, protectedFull))`
   - `DateTime bar = IsEvidence(entry.Name) ? evidenceCutoff : cutoff;` → `DateTime bar = evidence?.IsMatch(entry.Name) == true ? evidenceCutoff : cutoff;`
5. Rewrite the type's summary so it names no repository: its first sentence becomes `Deletes an application's own stale leftovers from <c>%TEMP%</c>: the backstop for every temp directory a test run creates and then fails to remove.`; "darkfoto's prefixes" becomes "the owner's prefixes (<see cref="TempHygieneOptions"/>)"; "<c>darkfoto-exports</c>, <c>df-dcp-samples</c>" becomes "<c>darkfoto-exports</c>, say"; "Inside the five fixed containers in <c>Containers</c>" becomes "Inside the owner's fixed containers"; "those parents are darkfoto's own per-run folders" becomes "those parents are the owner's own per-run folders"; "The path in <c>DARKFOTO_RECOVERY_ROOT</c>" becomes "The path in the owner's <c>&lt;NAME&gt;_RECOVERY_ROOT</c>"; "the guard <c>RecoveryRootInitializer.TryDeleteRedirectedRoot</c> applies to that store applies here" becomes "a host's own guard on that store applies here too"; "<c>Darkfoto.Engine.Tests.Diagnostics.TempHygieneTests</c> holds each of these limits to account" becomes "<c>Darkraise.Imaging.Tests.Diagnostics.TempHygieneTests</c> holds each of these limits to account"; and "writes <c>darkfoto-scratch-&lt;session&gt;.dat</c>" becomes "writes <c>&lt;name&gt;-scratch-&lt;session&gt;.dat</c>". In `SweepInBackground`'s doc, "redirects <c>DARKFOTO_RECOVERY_ROOT</c>" becomes "redirects the owner's recovery-root variable".

- [ ] **Step 3: Hold the existing tests to darkfoto's shape and add the default name's**

In `tests/Darkraise.Imaging.Tests/Diagnostics/TempHygieneTests.cs`, add below `EvidenceBar`:

```csharp
    /// <summary>The cases below were written for darkfoto's names, so they sweep with darkfoto's options.</summary>
    private static readonly TempHygieneOptions DarkfotoShaped = new()
    {
        ApplicationName = "darkfoto",
        ExtraPrefixes = ["df"],
        Containers =
        [
            "darkfoto-test-recovery",
            "darkfoto-guiverify-recovery",
            "darkfoto-preset-tests",
            "darkfoto-preset-seed",
            "darkfoto-recovery-guard-test",
        ],
        EvidencePrefix = "darkfoto-guiverify-",
    };
```

change the helper at line 38 to `private int Sweep(string? protectedPath = null) => TempHygiene.Sweep(_root, Bar, EvidenceBar, _now, protectedPath, DarkfotoShaped);`, add `options: DarkfotoShaped` to the two direct `TempHygiene.Sweep(...)` calls, `TempHygiene.Sweep(Path.Combine(_root, "no-such-directory"), Bar, EvidenceBar, _now)` and `TempHygiene.Sweep(_root, Bar, EvidenceBar, DateTimeOffset.UtcNow + TimeSpan.FromDays(400))`, and append these facts to the class:

```csharp
    [Fact]
    public void TheDefaultOptions_CollectTheDefaultNamesLeftovers()
    {
        string dir = Dir("darkraise-imaging-rt-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));
        string scratch = File_("darkraise-imaging-scratch-3f2b9c1d4e5a.dat", TimeSpan.FromDays(3));
        string container = Dir("darkraise-imaging-test-recovery", TimeSpan.FromDays(400));
        string child = Path.Combine(container, Guid32());
        Directory.CreateDirectory(child);
        Directory.SetLastWriteTimeUtc(child, (_now - TimeSpan.FromDays(3)).UtcDateTime);

        int removed = TempHygiene.Sweep(_root, Bar, EvidenceBar, _now);

        Assert.False(Directory.Exists(dir), "a stale darkraise-imaging-* directory should be swept");
        Assert.False(File.Exists(scratch), "a stale default-named scratch file should be swept");
        Assert.False(Directory.Exists(child), "a stale child of a default container should be swept");
        Assert.Equal(3, removed);
    }

    [Fact]
    public void EachOwner_LeavesTheOthersLeftoversAlone()
    {
        string darkfotos = Dir("darkfoto-shell-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));
        string defaults = Dir("darkraise-imaging-rt-" + Path.GetRandomFileName(), TimeSpan.FromDays(3));

        TempHygiene.Sweep(_root, Bar, EvidenceBar, _now);
        Assert.True(Directory.Exists(darkfotos), "the default options must not sweep darkfoto's names");

        TempHygiene.Sweep(_root, Bar, EvidenceBar, _now, options: DarkfotoShaped);
        Assert.False(Directory.Exists(darkfotos));
        Assert.False(Directory.Exists(defaults), "the default sweep above should already have taken it");
    }

    [Fact]
    public void WithNoEvidencePrefix_ATimestampedLogIsOrdinaryScratch()
    {
        string log = File_("darkraise-imaging-run-20260904-180000-000-1234.log", TimeSpan.FromDays(3));

        Assert.Equal(1, TempHygiene.Sweep(_root, Bar, EvidenceBar, _now));
        Assert.False(File.Exists(log));
    }
```

The class-level `_root` (`Directory.CreateTempSubdirectory("df-temphygiene-tests-")`) keeps its name; it is this test's own stand-in root, not a swept entry.

- [ ] **Step 4: Run the tests**

Run `dotnet build tests/Darkraise.Imaging.Tests -c Release -v q -nologo`, then `tools/test-imaging.sh Darkraise.Imaging.Tests.Diagnostics`.
Expected: `failed: 0`; `TempHygieneTests` has three more passing facts than before.

- [ ] **Step 5: Correct the stale wording (register row 17) and the README**

- `tests/Darkraise.Imaging.Tests/TestRecoveryRootInitializer.cs`: in the comment above the class, "real %LOCALAPPDATA%\darkfoto\recovery" → "real recovery root (%LOCALAPPDATA%\<application name>\recovery)"; in the comment above `s_root = root;`, replace its two sentences with `// Unconditional, so this process is the only one that ever sets or deletes `root`: nothing else runs this initializer, and this suite starts no child process that could inherit the variable.`; and make the sweep call `TempHygiene.SweepInBackground(TempHygieneOptions.Default);`.
- `tests/Darkraise.Imaging.Tests/ParallelismCap.cs:3`: "Verified empirically (task 22g) that" → "Verified empirically that".
- `tests/Darkraise.Imaging.Tests/Formats/DcpTestCorpus.cs`: no change; its `<see cref="RawTestCorpus"/>` names a type the framework has (`tests/Darkraise.Imaging.Tests/Formats/RawTestCorpus.cs`).
- `src/Darkraise.Imaging/README.md`: replace the paragraph beginning "Strings the engine writes still carry darkfoto's name" and the line after it ("Making them host-supplied is step 2 of the programme.") with:

```markdown
Every string the engine writes that names an application derives from one application name (editor spec
D-ED6, D-ED10): the recovery root (`%LOCALAPPDATA%\<name>\recovery`, overridable by `<NAME>_RECOVERY_ROOT`),
the export presets file (`%APPDATA%\<name>\export-presets.json`), scratch files (`<name>-scratch-*`), worker
thread names, and the `<NAME>_MARKS`, `<NAME>_CRASHPOINT` and `<NAME>_FAULT` verification variables. A host
calls `ImagingProcess.Configure(name)` once at start-up, before anything can mark or build an engine;
`EngineOptions.ApplicationName` overrides it for one engine; with neither, the name is `darkraise-imaging`.
darkfoto configures `darkfoto`, so its users' files stay where they were. The `.dfp` mime type,
`application/x-darkfoto`, is format and does not change.
```

Then: `rg -n "task 22g|darkfoto\\\\recovery|CrashInjectionRunner|GuiVerify" tests/Darkraise.Imaging.Tests/TestRecoveryRootInitializer.cs tests/Darkraise.Imaging.Tests/ParallelismCap.cs tests/Darkraise.Imaging.Testing/TempHygiene.cs`.
Expected: no match except `GuiVerify` inside `TempHygiene.cs`'s description of evidence files (a transcript or capture), which describes a kind of file, not a repository.

- [ ] **Step 6: Format, build and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Testing/TempHygieneOptions.cs tests/Darkraise.Imaging.Testing/TempHygiene.cs tests/Darkraise.Imaging.Tests/Diagnostics/TempHygieneTests.cs tests/Darkraise.Imaging.Tests/TestRecoveryRootInitializer.cs tests/Darkraise.Imaging.Tests/ParallelismCap.cs
dotnet build tests/Darkraise.Imaging.Tests -c Release -v q -nologo
git add tests/Darkraise.Imaging.Testing/TempHygieneOptions.cs tests/Darkraise.Imaging.Testing/TempHygiene.cs tests/Darkraise.Imaging.Tests/Diagnostics/TempHygieneTests.cs tests/Darkraise.Imaging.Tests/TestRecoveryRootInitializer.cs tests/Darkraise.Imaging.Tests/ParallelismCap.cs src/Darkraise.Imaging/README.md
git commit -m "test(imaging): let the temp sweep name its owner"
```

Expected: the build succeeds before the commit.

---

### Task 5: Configure darkfoto's name in every darkfoto process

**Files:**
- Create: `C:/Repositories/Personal/darkfoto/tests/Darkfoto.Verification.Core/DarkfotoProcess.cs`
- Modify: `src/Darkfoto.App/Program.cs` (darkfoto, `SmokeRunner.Run`)
- Modify: `tests/Darkfoto.Benchmarks/DfverifyProgram.cs:20-22`, `tests/Darkfoto.GuiVerify/RecoveryRootInitializer.cs:45-53`, `tests/Darkfoto.App.Tests/TempHygieneInitializer.cs:21-24`, `tests/Darkfoto.Verification.Tests/TestRecoveryRootInitializer.cs:18-25`, `tests/Darkfoto.Engine.Native.Tests/NativeCodecsTests.cs:18-26` (darkfoto)
- Test: `tests/Darkfoto.App.Tests/Diagnostics/ApplicationNameTests.cs` (darkfoto)

**Interfaces:**
- Consumes: `ImagingProcess`, `ApplicationPaths` (Task 2), engine wiring (Task 3), `TempHygieneOptions` (Task 4).
- Produces: `DarkfotoProcess` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing pin test**

Create `tests/Darkfoto.App.Tests/Diagnostics/ApplicationNameTests.cs`:

```csharp
using Darkfoto.Verification;
using Darkraise.Imaging;
using Xunit;

namespace Darkfoto.App.Tests.Diagnostics;

/// <summary>
/// Editor spec §5.2: since D-ED6 darkfoto's engine strings derive from its application name, and they must
/// equal, byte for byte, the literals the engine carried before, or a darkfoto user's recovery files,
/// scratch sweep and export presets would move.
/// </summary>
public sealed class ApplicationNameTests
{
    [Fact]
    public void ThisProcess_RunsAsDarkfoto() => Assert.Equal("darkfoto", ImagingProcess.ApplicationName);

    [Fact]
    public void DarkfotosDerivedStrings_AreTheLiteralsTheEngineCarried()
    {
        const string name = DarkfotoProcess.ApplicationName;
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        Assert.Equal("darkfoto", name);
        Assert.Equal("DARKFOTO_RECOVERY_ROOT", ApplicationPaths.RecoveryRootVariable(name));
        Assert.Equal("DARKFOTO_MARKS", ApplicationPaths.MarksVariable(name));
        Assert.Equal("DARKFOTO_CRASHPOINT", ApplicationPaths.CrashPointVariable(name));
        Assert.Equal("DARKFOTO_FAULT", ApplicationPaths.FaultVariable(name));
        Assert.Equal("darkfoto-scratch-", ApplicationPaths.ScratchFilePrefix(name));
        Assert.Equal("darkfoto-worker-0", ApplicationPaths.WorkerThreadName(name, 0));
        Assert.Equal(Path.Combine(localAppData, "darkfoto", "recovery"), ApplicationPaths.DefaultRecoveryRoot(name));
        Assert.Equal(Path.Combine(appData, "darkfoto", "export-presets.json"), ApplicationPaths.ExportPresetPath(name));
    }

    [Fact]
    public async Task AnEngineBuiltWithoutAName_WritesDarkfotosScratchFile()
    {
        string dir = Directory.CreateTempSubdirectory("darkfoto-appname-").FullName;
        try
        {
            await using var engine = EngineRuntime.Create(
                new EngineOptions
                {
                    ScratchDirectory = dir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(dir, "recovery") },
                }
            );
            Assert.Equal("darkfoto", engine.ApplicationName);
            Assert.Single(Directory.GetFiles(dir, "darkfoto-scratch-*.dat"));
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
```

- [ ] **Step 2: Run the build to verify it fails**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 1500 s).
Expected: CS0103 for `DarkfotoProcess`.

- [ ] **Step 3: Write darkfoto's identity**

Create `tests/Darkfoto.Verification.Core/DarkfotoProcess.cs`:

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;

namespace Darkfoto.Verification;

/// <summary>
/// darkfoto's identity for the engine and the temp sweep (editor spec D-ED10). Every darkfoto process
/// configures it before it can mark, sweep or build an engine, which keeps the engine's darkfoto paths and
/// <c>DARKFOTO_*</c> variables exactly where they were before the name was host-supplied.
/// </summary>
public static class DarkfotoProcess
{
    public const string ApplicationName = "darkfoto";

    public static TempHygieneOptions TempHygiene { get; } =
        new()
        {
            ApplicationName = ApplicationName,
            ExtraPrefixes = ["df"],
            Containers =
            [
                "darkfoto-test-recovery",
                "darkfoto-guiverify-recovery",
                "darkfoto-preset-tests",
                "darkfoto-preset-seed",
                "darkfoto-recovery-guard-test",
            ],
            EvidencePrefix = "darkfoto-guiverify-",
        };

    public static void Configure() => ImagingProcess.Configure(ApplicationName);
}
```

- [ ] **Step 4: Configure the name in every darkfoto process**

- `src/Darkfoto.App/Program.cs`, in `SmokeRunner.Run`, directly after the `if (args.Length > 0 && args[0] == CrashDump.HelperSwitch) { … }` block and before the `TabSwitchProbe` check (`Darkfoto.App` does not reference `Darkfoto.Verification.Core`, so it names the literal):

```csharp
        // Before anything that can mark, sweep or build an engine (D-ED10). The dump helper above never
        // reaches the engine, so it does not need it.
        ImagingProcess.Configure("darkfoto");
```

- `tests/Darkfoto.Benchmarks/DfverifyProgram.cs`, first statement of `Run`: `DarkfotoProcess.Configure();` (the file already uses `Darkfoto.Verification`; add the `using` if it does not).
- `tests/Darkfoto.GuiVerify/RecoveryRootInitializer.cs`: add `using Darkfoto.Verification;`, then, in the `[ModuleInitializer]` method, as its first statement: `DarkfotoProcess.Configure();`, and change `Darkraise.Imaging.Testing.TempHygiene.SweepInBackground();` to `Darkraise.Imaging.Testing.TempHygiene.SweepInBackground(DarkfotoProcess.TempHygiene);`. This initializer runs before `Main`, so the crash-victim branch at the top of `Main` already runs as darkfoto.
- `tests/Darkfoto.App.Tests/TempHygieneInitializer.cs`: the method becomes

```csharp
    [ModuleInitializer]
    internal static void Sweep()
    {
        DarkfotoProcess.Configure();
        TempHygiene.SweepInBackground(DarkfotoProcess.TempHygiene);
    }
```

- `tests/Darkfoto.Verification.Tests/TestRecoveryRootInitializer.cs`: `TempHygiene.SweepInBackground();` → `DarkfotoProcess.Configure();` followed by `TempHygiene.SweepInBackground(DarkfotoProcess.TempHygiene);`.
- `tests/Darkfoto.Engine.Native.Tests/NativeCodecsTests.cs`, first statement of its `[ModuleInitializer]` method: `Darkraise.Imaging.ImagingProcess.Configure("darkfoto");` (this project does not reference `Darkfoto.Verification.Core`).

Then `rg -n "SweepInBackground\(\)" src tests` from the darkfoto root.
Expected: no match.

- [ ] **Step 5: Build and run the suites**

Run the darkfoto build (timeout 1500 s), then:
- `Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Diagnostics.ApplicationNameTests` → `total: 3`, `failed: 0`
- `Darkfoto.App.Tests.exe --filter-namespace Darkfoto.App.Tests.Diagnostics` and `--filter-namespace Darkfoto.App.Tests.Shell` (separately) → `failed: 0`
- the Native suite and the Verification suite, each in full (the Verification suite's crash-injection facts spawn `dfverify crashhost`, which now configures itself as darkfoto) → `failed: 0`

Expected: as listed. A failure in a recovery or crash test means a process still reads the neutral name: check that its module initializer or entry point calls `Configure` before it builds an engine.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.App/Program.cs tests/Darkfoto.Verification.Core/DarkfotoProcess.cs tests/Darkfoto.Benchmarks/DfverifyProgram.cs tests/Darkfoto.GuiVerify/RecoveryRootInitializer.cs tests/Darkfoto.App.Tests/TempHygieneInitializer.cs tests/Darkfoto.Verification.Tests/TestRecoveryRootInitializer.cs tests/Darkfoto.Engine.Native.Tests/NativeCodecsTests.cs tests/Darkfoto.App.Tests/Diagnostics/ApplicationNameTests.cs
pwsh build/verify-format.ps1
git add tests/Darkfoto.Verification.Core/DarkfotoProcess.cs tests/Darkfoto.App.Tests/Diagnostics/ApplicationNameTests.cs
git commit -m "feat: run every darkfoto process as darkfoto" -- src/Darkfoto.App/Program.cs tests/Darkfoto.Verification.Core/DarkfotoProcess.cs tests/Darkfoto.Benchmarks/DfverifyProgram.cs tests/Darkfoto.GuiVerify/RecoveryRootInitializer.cs tests/Darkfoto.App.Tests/TempHygieneInitializer.cs tests/Darkfoto.Verification.Tests/TestRecoveryRootInitializer.cs tests/Darkfoto.Engine.Native.Tests/NativeCodecsTests.cs tests/Darkfoto.App.Tests/Diagnostics/ApplicationNameTests.cs
```

---

### Task 6: Pin the settings file before the seam

**Files:**
- Create: `C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/Fixtures/settings-pre-seam.json`
- Create: `tests/Darkfoto.App.Tests/Fixtures/settings-pre-seam.resaved.json` (darkfoto; generated in Step 4)
- Test: `tests/Darkfoto.App.Tests/Services/SettingsCompatibilityTests.cs` (darkfoto)

**Interfaces:**
- Consumes: nothing (it must run on the code as it is before Task 9).
- Produces: the settings fixtures (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Write the input fixture**

Create `tests/Darkfoto.App.Tests/Fixtures/settings-pre-seam.json`. Every editor-owned member is set away from its default, `rulerUnits` names a unit that does not exist, and the shortcuts override one command and unbind another:

```json
{
  "schemaVersion": 2,
  "interface": { "theme": "Light" },
  "toolOptions": {
    "brush": { "size": 37, "hardness": 0.6, "opacity": 0.8, "flow": 0.7 },
    "pencil": { "size": 3, "hardness": 1, "opacity": 0.9, "flow": 1 },
    "eraser": { "size": 50, "hardness": 0.5, "opacity": 1, "flow": 0.5 },
    "cloneStamp": {
      "brush": { "size": 25, "hardness": 0.4, "opacity": 1, "flow": 1 },
      "aligned": false,
      "sampleAllLayers": true
    },
    "wand": { "tolerance": 12, "contiguous": false, "sampleAllLayers": true },
    "quickMask": { "r": 0, "g": 128, "b": 255, "opacity": 0.3 },
    "crop": {
      "preset": "Custom",
      "customWidth": 4,
      "customHeight": 3,
      "deleteCroppedPixels": true,
      "straightenMode": false
    },
    "move": { "autoSelect": true },
    "text": {
      "fontFamily": "Consolas",
      "sizePt": 18,
      "weight": 700,
      "style": "Italic",
      "colorR": 10,
      "colorG": 20,
      "colorB": 30,
      "colorA": 255,
      "alignment": "Center",
      "lineHeightFactor": 1.2,
      "trackingPerMille": 15
    },
    "shape": {
      "kind": "Ellipse",
      "fillR": 200,
      "fillG": 100,
      "fillB": 50,
      "fillA": 255,
      "hasFill": true,
      "strokeR": 0,
      "strokeG": 0,
      "strokeB": 0,
      "strokeA": 255,
      "hasStroke": true,
      "strokeWidth": 4,
      "cornerRadius": 6
    },
    "bucket": {
      "tolerance": 40,
      "contiguous": false,
      "antiAlias": false,
      "sampleAllLayers": true,
      "opacity": 0.75
    },
    "gradient": {
      "shape": "Radial",
      "reverse": true,
      "dither": false,
      "opacity": 0.5,
      "colorStops": [
        { "position": 0, "r": 255, "g": 0, "b": 0, "a": 255, "midpoint": 0.5 },
        { "position": 1, "r": 0, "g": 0, "b": 255, "a": 255, "midpoint": 0.5 }
      ],
      "alphaStops": [
        { "position": 0, "alpha": 1, "midpoint": 0.5 },
        { "position": 1, "alpha": 0.25, "midpoint": 0.5 }
      ]
    },
    "spotHeal": {
      "brush": { "size": 15, "hardness": 0.8, "opacity": 1, "flow": 1 },
      "sampleAllLayers": true
    },
    "healingBrush": {
      "brush": { "size": 30, "hardness": 0.7, "opacity": 1, "flow": 1 },
      "aligned": true,
      "sampleAllLayers": false
    }
  },
  "shortcuts": { "Undo": "Ctrl+Alt+U", "Save": null },
  "panelLayout": {
    "collapsed": { "history": true },
    "widths": { "pane": 320 },
    "order": ["layers", "history", "color", "properties", "adjustments"],
    "visible": { "color": false }
  },
  "view": {
    "rulerUnits": "Furlongs",
    "gridSpacingDocumentPx": 32,
    "gridSubdivisions": 2,
    "gridVisible": true,
    "snapEnabled": false,
    "guidesVisible": false,
    "rulersVisible": false
  },
  "exportDefaults": { "colorMode": "KeepWorkingProfile", "metadata": "StripAll" }
}
```

- [ ] **Step 2: Write the test**

Create `tests/Darkfoto.App.Tests/Services/SettingsCompatibilityTests.cs`:

```csharp
using System.Text.Json.Nodes;
using Darkfoto.App.Input;
using Darkfoto.App.Services;
using Xunit;

namespace Darkfoto.App.Tests.Services;

/// <summary>
/// Editor spec §5.2: a settings.json written before the editor's settings seam must load, fall back on an
/// enum name it does not know rather than quarantine the file, and re-save to what the pre-seam build
/// re-saved. The re-save fixture was produced by the pre-seam build itself
/// (<c>DARKFOTO_WRITE_SETTINGS_FIXTURE=1</c>), so every later build is held to that build's reading.
/// </summary>
public sealed class SettingsCompatibilityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("darkfoto-settings-compat-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [Fact]
    public void APreSeamSettingsFile_LoadsAndResavesAsThePreSeamBuildDid()
    {
        File.Copy(FixturePath("settings-pre-seam.json"), Path.Combine(_dir, "settings.json"));

        var store = PreferencesStore.Load(_dir);
        Assert.False(store.LoadedCorrupt);
        var settings = store.Current;
        Assert.Equal(37.0, settings.ToolOptions.Brush.Size);
        Assert.False(settings.ToolOptions.CloneStamp.Aligned);
        Assert.Equal(RulerUnit.Pixels, settings.View.RulerUnits);
        Assert.True(settings.PanelLayout.Collapsed["history"]);
        store.Dispose();

        string resaved = File.ReadAllText(Path.Combine(_dir, "settings.json"));
        string expectedPath = FixturePath("settings-pre-seam.resaved.json");
        if (Environment.GetEnvironmentVariable("DARKFOTO_WRITE_SETTINGS_FIXTURE") == "1")
        {
            File.WriteAllText(expectedPath, resaved);
            return;
        }

        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(expectedPath)), JsonNode.Parse(resaved)),
            $"the re-saved settings differ from {expectedPath}:\n{resaved}"
        );
    }

    [Fact]
    public void PersistedShortcutOverrides_StillApply()
    {
        File.Copy(FixturePath("settings-pre-seam.json"), Path.Combine(_dir, "settings.json"));
        using var store = PreferencesStore.Load(_dir);

        var effective = ShortcutResolver.Resolve(store.Current.Shortcuts);

        var undo = Assert.Single(effective, e => e.Binding.Command == CommandId.Undo);
        Assert.True(undo.IsUserOverride);
        Assert.True(ShortcutResolver.TryParseChord("Ctrl+Alt+U", out var chord));
        Assert.Equal(chord, undo.Binding.Chord);
        Assert.DoesNotContain(effective, e => e.Binding.Command == CommandId.Save);
    }

    private static string FixturePath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "darkfoto.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "tests", "Darkfoto.App.Tests", "Fixtures", name);
    }
}
```

- [ ] **Step 3: Build**

Run the darkfoto build (timeout 1500 s).
Expected: success.

- [ ] **Step 4: Generate the re-save fixture with this (pre-seam) build**

In PowerShell from the darkfoto root:

```powershell
$env:DARKFOTO_WRITE_SETTINGS_FIXTURE = '1'
tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Services.SettingsCompatibilityTests
Remove-Item Env:DARKFOTO_WRITE_SETTINGS_FIXTURE
```

Expected: `total: 2`, `failed: 0`, and `tests/Darkfoto.App.Tests/Fixtures/settings-pre-seam.resaved.json` now exists. Open it: it holds every member of `DarkfotoSettings`, `"rulerUnits": "Pixels"`, and the `toolOptions` values of Step 1.

- [ ] **Step 5: Run the tests in compare mode**

Run the same `--filter-class` call without the variable.
Expected: `total: 2`, `failed: 0`.

- [ ] **Step 6: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.App.Tests/Services/SettingsCompatibilityTests.cs
git add tests/Darkfoto.App.Tests/Fixtures/settings-pre-seam.json tests/Darkfoto.App.Tests/Fixtures/settings-pre-seam.resaved.json tests/Darkfoto.App.Tests/Services/SettingsCompatibilityTests.cs
git commit -m "test: pin the settings file before the seam" -- tests/Darkfoto.App.Tests/Fixtures tests/Darkfoto.App.Tests/Services/SettingsCompatibilityTests.cs
```

---

### Task 7: Sort the editor classes into editor namespaces

**Files:**
- Create: `C:/Repositories/Personal/darkfoto/build/migration/Move-Types.ps1`
- Create: `src/Darkfoto.App/Shell/SourceContext.cs` (darkfoto; then moved to `src/Darkfoto.App/Editor/SourceContext.cs`)
- Modify: `src/Darkfoto.App/Shell/OpenRouter.cs:17-18` (darkfoto)
- Move (script): 16 files `src/Darkfoto.App/Shell/*.cs` and 5 files `src/Darkfoto.App/Services/*.cs` → `src/Darkfoto.App/Editor/`; 8 files `src/Darkfoto.App/Dialogs/*.cs` → `src/Darkfoto.App/Shell/Dialogs/`; 2 files `src/Darkfoto.App/Ports/*.cs` → `src/Darkfoto.App/Shell/`
- Modify (script): about 120 files under `src` and `tests` gain or lose a `using`

**Interfaces:**
- Consumes: nothing.
- Produces: `Move-Types.ps1` and the editor set (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the script**

Create `build/migration/Move-Types.ps1`:

```powershell
#Requires -Version 7
<#
.SYNOPSIS
Moves C# source files to a folder and namespace, then fixes the using directives the move breaks.

.DESCRIPTION
For each file: git mv to -ToDirectory and rewrite its file-scoped namespace line to -ToNamespace.
Then, over every *.cs under -Roots (bin and obj excluded), with comments ignored when deciding:
  - a file outside -ToNamespace that names a moved type gains `using <ToNamespace>;`
  - a moved file that names a type still declared in its old namespace gains `using <old namespace>;`
  - a file that has `using <old namespace>;` but no longer names any type declared there loses it.
Keeps each file's BOM and line endings. Prints every file it changed and a count. -Files and -Roots
take comma-separated lists, because `pwsh -File` passes a comma list as one string.

.EXAMPLE
pwsh build/migration/Move-Types.ps1 -Files src/Darkfoto.App/Shell/InpaintRunner.cs `
  -ToDirectory src/Darkfoto.App/Editor -ToNamespace Darkfoto.App.Editor -Roots src,tests
#>
param(
    [Parameter(Mandatory)] [string[]] $Files,
    [Parameter(Mandatory)] [string] $ToDirectory,
    [Parameter(Mandatory)] [string] $ToNamespace,
    [Parameter(Mandatory)] [string[]] $Roots
)

$ErrorActionPreference = 'Stop'
$Files = @($Files | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$Roots = @($Roots | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$typePattern = '^(?:(?:public|internal|sealed|static|abstract|partial|readonly|file|unsafe)\s+)*(?:class|struct|interface|enum|record(?:\s+(?:struct|class))?)\s+(\w+)'
$namespacePattern = '^\s*namespace\s+([\w.]+)\s*;'
$usingPattern = '^\s*using\s+(?:static\s+)?[\w.]+(?:\s*=\s*[^;]+)?\s*;'

function Read-Source([string] $path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $offset = $bom ? 3 : 0
    [pscustomobject]@{
        Path = $path
        Bom = $bom
        Text = [System.Text.Encoding]::UTF8.GetString($bytes, $offset, $bytes.Length - $offset)
    }
}

function Write-Source($source, [string] $text) {
    [System.IO.File]::WriteAllText($source.Path, $text, [System.Text.UTF8Encoding]::new($source.Bom))
}

function Get-Code([string] $text) {
    $text -replace '(?m)//.*$', '' -replace '(?s)/\*.*?\*/', ''
}

function Get-Namespace([string] $text) {
    foreach ($line in $text -split "`r?`n") {
        if ($line -match $namespacePattern) { return $Matches[1] }
    }
    $null
}

function Get-TopLevelTypes([string] $text) {
    @(($text -split "`r?`n") | ForEach-Object { if ($_ -match $typePattern) { $Matches[1] } } | Select-Object -Unique)
}

function Test-Names([string] $code, [string[]] $names) {
    foreach ($name in $names) {
        if ($code -match "(?<![\w.])$([regex]::Escape($name))\b") { return $true }
    }
    $false
}

function Test-HasUsing([string] $text, [string] $ns) {
    $text -match "(?m)^\s*using\s+$([regex]::Escape($ns))\s*;"
}

function Add-Using([string] $text, [string] $ns) {
    if (Test-HasUsing $text $ns) { return $text }
    $newline = $text.Contains("`r`n") ? "`r`n" : "`n"
    $lines = [System.Collections.Generic.List[string]]::new([string[]]($text -split "`r?`n"))
    $lastUsing = -1
    $namespaceLine = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match $typePattern -or $lines[$i] -match '^\s*\[') { break }
        if ($lines[$i] -match $usingPattern -and $lines[$i] -notmatch '^\s*global\s') { $lastUsing = $i }
        elseif ($lines[$i] -match $namespacePattern) { $namespaceLine = $i }
    }
    $at = $lastUsing -ge 0 ? $lastUsing + 1 : ($namespaceLine -ge 0 ? $namespaceLine + 1 : 0)
    $lines.Insert($at, "using $ns;")
    $lines -join $newline
}

function Remove-Using([string] $text, [string] $ns) {
    $text -replace "(?m)^\s*using\s+$([regex]::Escape($ns))\s*;\r?\n", ''
}

function Get-SourceFiles {
    foreach ($root in $Roots) {
        Get-ChildItem -Path $root -Recurse -Filter *.cs -File |
            Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
            ForEach-Object { $_.FullName }
    }
}

New-Item -ItemType Directory -Force -Path $ToDirectory | Out-Null
$movedNames = @()
$oldNamespaces = @{}
foreach ($file in $Files) {
    $source = Read-Source $file
    $old = Get-Namespace $source.Text
    if (-not $old) { throw "No file-scoped namespace in $file" }
    $movedNames += Get-TopLevelTypes $source.Text
    $target = Join-Path $ToDirectory (Split-Path $file -Leaf)
    git mv $file $target
    if ($LASTEXITCODE -ne 0) { throw "git mv failed for $file" }
    $source = Read-Source $target
    $text = $source.Text -replace "(?m)^(\s*)namespace\s+$([regex]::Escape($old))\s*;", "`${1}namespace $ToNamespace;"
    Write-Source $source $text
    $oldNamespaces[(Resolve-Path $target).Path] = $old
}
$movedNames = @($movedNames | Select-Object -Unique)

$all = @(Get-SourceFiles | ForEach-Object { Read-Source $_ })
$declared = @{}
foreach ($source in $all) {
    $ns = Get-Namespace $source.Text
    if (-not $ns) { continue }
    if (-not $declared.ContainsKey($ns)) { $declared[$ns] = [System.Collections.Generic.HashSet[string]]::new() }
    foreach ($name in Get-TopLevelTypes $source.Text) { [void]$declared[$ns].Add($name) }
}

$changed = 0
$distinctOld = @($oldNamespaces.Values | Select-Object -Unique)
foreach ($source in $all) {
    $text = $source.Text
    $code = Get-Code $text
    $ns = Get-Namespace $text
    if ($ns -ne $ToNamespace -and (Test-Names $code $movedNames)) {
        $text = Add-Using $text $ToNamespace
    }
    if ($oldNamespaces.ContainsKey($source.Path)) {
        $old = $oldNamespaces[$source.Path]
        if ($declared.ContainsKey($old) -and (Test-Names $code @($declared[$old]))) {
            $text = Add-Using $text $old
        }
    }
    foreach ($old in $distinctOld) {
        if ((Test-HasUsing $text $old) -and $ns -ne $old) {
            $remaining = $declared.ContainsKey($old) ? @($declared[$old]) : @()
            if (-not (Test-Names (Get-Code $text) $remaining) -and $code -notmatch "(?<![\w.])$([regex]::Escape($old))\.") {
                $text = Remove-Using $text $old
            }
        }
    }
    if ($text -ne $source.Text) {
        Write-Source $source $text
        Write-Output (Resolve-Path -Relative $source.Path)
        $changed++
    }
}
Write-Output "Moved $($Files.Count) file(s) to $ToNamespace; updated $changed file(s)."
```

- [ ] **Step 2: Move the editor classes that live in `Shell/`**

From the darkfoto root (one line):

```bash
pwsh -NoProfile -File build/migration/Move-Types.ps1 -Files src/Darkfoto.App/Shell/ToolRailView.cs,src/Darkfoto.App/Shell/ToolOptionsBarView.cs,src/Darkfoto.App/Shell/PanelRegionView.cs,src/Darkfoto.App/Shell/PanelLayoutController.cs,src/Darkfoto.App/Shell/AdjustmentCoordinator.cs,src/Darkfoto.App/Shell/AdjustmentSelectionBinder.cs,src/Darkfoto.App/Shell/AddAdjustmentLayerCommand.cs,src/Darkfoto.App/Shell/DevelopSessionCoordinator.cs,src/Darkfoto.App/Shell/DevelopCommandRegistrar.cs,src/Darkfoto.App/Shell/EditInEditorCommand.cs,src/Darkfoto.App/Shell/FreeTransformController.cs,src/Darkfoto.App/Shell/InpaintRunner.cs,src/Darkfoto.App/Shell/SelectionCommandRegistrar.cs,src/Darkfoto.App/Shell/ClipboardCommandRegistrar.cs,src/Darkfoto.App/Shell/PasteFilesCommand.cs,src/Darkfoto.App/Shell/PlaceFileCommand.cs -ToDirectory src/Darkfoto.App/Editor -ToNamespace Darkfoto.App.Editor -Roots src,tests
```

Expected: last line `Moved 16 file(s) to Darkfoto.App.Editor; updated 43 file(s).` (the count may differ by a few if `main` has moved past `caf37dde`).

- [ ] **Step 3: Move the editor's `Services/` types**

```bash
pwsh -NoProfile -File build/migration/Move-Types.ps1 -Files src/Darkfoto.App/Services/OperationTracker.cs,src/Darkfoto.App/Services/ClipboardService.cs,src/Darkfoto.App/Services/ClipboardInterop.cs,src/Darkfoto.App/Services/IClipboardTransport.cs,src/Darkfoto.App/Services/LenientEnumConverter.cs -ToDirectory src/Darkfoto.App/Editor -ToNamespace Darkfoto.App.Editor -Roots src,tests
```

Expected: `Moved 5 file(s) to Darkfoto.App.Editor; updated 40 file(s).`

- [ ] **Step 4: Move the shell's dialogs out of `Dialogs/`**

```bash
pwsh -NoProfile -File build/migration/Move-Types.ps1 -Files src/Darkfoto.App/Dialogs/PreferencesDialog.cs,src/Darkfoto.App/Dialogs/PreferencesDialog.View.cs,src/Darkfoto.App/Dialogs/PreferencesDialog.Pages.cs,src/Darkfoto.App/Dialogs/RecoveryPromptDialog.cs,src/Darkfoto.App/Dialogs/RecoveryPromptViewModel.cs,src/Darkfoto.App/Dialogs/UnsavedChangesPrompt.cs,src/Darkfoto.App/Dialogs/ChoicePromptDialog.cs,src/Darkfoto.App/Dialogs/ShortcutCheatSheetDialog.cs -ToDirectory src/Darkfoto.App/Shell/Dialogs -ToNamespace Darkfoto.App.Shell.Dialogs -Roots src,tests
```

Expected: `Moved 8 file(s) to Darkfoto.App.Shell.Dialogs; updated 17 file(s).`

- [ ] **Step 5: Move the recovery port to the shell**

```bash
pwsh -NoProfile -File build/migration/Move-Types.ps1 -Files src/Darkfoto.App/Ports/IRecoveryPort.cs,src/Darkfoto.App/Ports/RecoveryAdapters.cs -ToDirectory src/Darkfoto.App/Shell -ToNamespace Darkfoto.App.Shell -Roots src,tests
```

Expected: `Moved 2 file(s) to Darkfoto.App.Shell; updated 13 file(s).`

- [ ] **Step 6: Give `SourceContext` its own file, then move it**

In `src/Darkfoto.App/Shell/OpenRouter.cs`, cut these two lines and the blank line after them:

```csharp
/// <summary>Doc 16 seam S8: the folder a request originated from. Stored in v1, consumed in v2.</summary>
public readonly record struct SourceContext(string? OriginFolder);
```

Create `src/Darkfoto.App/Shell/SourceContext.cs` holding exactly:

```csharp
namespace Darkfoto.App.Shell;

/// <summary>Doc 16 seam S8: the folder a request originated from. Stored in v1, consumed in v2.</summary>
public readonly record struct SourceContext(string? OriginFolder);
```

Then `git add src/Darkfoto.App/Shell/SourceContext.cs` and:

```bash
pwsh -NoProfile -File build/migration/Move-Types.ps1 -Files src/Darkfoto.App/Shell/SourceContext.cs -ToDirectory src/Darkfoto.App/Editor -ToNamespace Darkfoto.App.Editor -Roots src,tests
```

Expected: `Moved 1 file(s) to Darkfoto.App.Editor; updated 4 file(s).`

- [ ] **Step 7: Correct the one stale cref**

In `tests/Darkfoto.App.Tests/Shell/EditInEditorTests.cs:57`, `<see cref="Darkfoto.App.Services.RunningOperation.CanCancel"/>` → `<see cref="Darkfoto.App.Editor.RunningOperation.CanCancel"/>`.

- [ ] **Step 8: Format, build and check the format gate**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
dotnet build darkfoto.sln -c Release -v q -nologo
pwsh build/verify-format.ps1
```

Expected: the build succeeds with zero errors; the gate prints `formatting gate PASSED`. If the build reports CS0104 (an ambiguous name), qualify that one use with its namespace and say so in the commit body.

- [ ] **Step 9: Run the suites the move touches**

Run the App suite namespace by namespace (Global Constraints), then the Native and Verification suites.
Expected: every run `failed: 0`, with the same per-folder counts as the baseline note plus the facts Tasks 5 and 6 added (`Diagnostics` +3, `Services` +2).

- [ ] **Step 10: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add build/migration/Move-Types.ps1
git -C C:/Repositories/Personal/darkfoto commit -m "refactor: sort editor classes into editor namespaces" -m "Editor classes in Shell/ and Services/ move to Darkfoto.App.Editor;
the shell's dialogs to Darkfoto.App.Shell.Dialogs; the recovery port
to the shell (editor spec §9.6). Behaviour is unchanged." -- src tests build
git -C C:/Repositories/Personal/darkfoto show --stat HEAD | rg "\.claude" ; echo "no .claude paths above"
```

---

### Task 8: Add the editor-layer architecture test

**Files:**
- Test: `C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs`

**Interfaces:**
- Consumes: the editor set (Task 7).
- Produces: `EditorLayerTests` and its three lists (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Write the test with its lists**

Create `tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs`:

```csharp
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using Xunit;

namespace Darkfoto.App.Tests.Architecture;

// Editor spec §9.6: the editor half of Darkfoto.App must compile without darkfoto's shell before phase 2a-2
// moves it into a project of its own. No type in an editor namespace references a shell type, in its
// signatures or its IL; no editor source file imports a shell namespace; and no editor type hooks a
// window's key events (D-ED5). The compiler inlines constants, which the IL scan cannot see, so the source
// scan backs it up.
public sealed partial class EditorLayerTests
{
    private const string Root = "Darkfoto.App";

    private static readonly string[] EditorNamespaces =
    [
        "Canvas",
        "Controls",
        "Develop",
        "Dialogs",
        "Editor",
        "Input",
        "Mvvm",
        "Panels",
        "Ports",
        "Tools",
    ];

    private static readonly string[] KnownUpwardReferences =
    [
        "Darkfoto.App.Canvas.RulerControl -> Darkfoto.App.Services.RulerUnit",
        "Darkfoto.App.Canvas.RulerScale -> Darkfoto.App.Services.RulerUnit",
        "Darkfoto.App.Canvas.RulerView -> Darkfoto.App.Services.RulerUnit",
        "Darkfoto.App.Editor.DevelopSessionCoordinator -> Darkfoto.App.Shell.DocumentRegistry",
        "Darkfoto.App.Editor.DocumentViewSwitch -> Darkfoto.App.Shell.DocumentRegistry",
        "Darkfoto.App.Editor.PanelLayoutController -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Editor.PanelLayoutController -> Darkfoto.App.Services.PanelLayoutSettings",
        "Darkfoto.App.Editor.PanelLayoutController -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Editor.PlaceFileCommand -> Darkfoto.App.Shell.DocumentRegistry",
        "Darkfoto.App.Editor.ToolOptionsBarView -> Darkfoto.App.Shell.DocumentRegistry",
        "Darkfoto.App.Tools.BrushOptionsViewModel -> Darkfoto.App.Services.BrushOptions",
        "Darkfoto.App.Tools.BrushOptionsViewModel -> Darkfoto.App.Services.CloneToolOptions",
        "Darkfoto.App.Tools.BrushOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.BrushOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.BrushOptionsViewModel -> Darkfoto.App.Services.SpotHealToolOptions",
        "Darkfoto.App.Tools.BrushOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.BucketOptionsViewModel -> Darkfoto.App.Services.BucketOptions",
        "Darkfoto.App.Tools.BucketOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.BucketOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.BucketOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.CloneOptionsViewModel -> Darkfoto.App.Services.CloneToolOptions",
        "Darkfoto.App.Tools.CloneOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.CloneOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.CloneOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.CropOptionsViewModel -> Darkfoto.App.Services.CropOptions",
        "Darkfoto.App.Tools.CropOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.CropOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.CropOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.GradientOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.GradientOptionsViewModel -> Darkfoto.App.Services.GradientAlphaStopSetting",
        "Darkfoto.App.Tools.GradientOptionsViewModel -> Darkfoto.App.Services.GradientColorStopSetting",
        "Darkfoto.App.Tools.GradientOptionsViewModel -> Darkfoto.App.Services.GradientOptions",
        "Darkfoto.App.Tools.GradientOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.GradientOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.MoveOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.MoveOptionsViewModel -> Darkfoto.App.Services.MoveOptions",
        "Darkfoto.App.Tools.MoveOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.MoveOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.QuickMaskToggle -> Darkfoto.App.Services.QuickMaskSettings",
        "Darkfoto.App.Tools.ShapeOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.ShapeOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.ShapeOptionsViewModel -> Darkfoto.App.Services.ShapeOptions",
        "Darkfoto.App.Tools.ShapeOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.SpotHealOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.SpotHealOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.SpotHealOptionsViewModel -> Darkfoto.App.Services.SpotHealToolOptions",
        "Darkfoto.App.Tools.SpotHealOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.TextOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.TextOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.TextOptionsViewModel -> Darkfoto.App.Services.TextOptions",
        "Darkfoto.App.Tools.TextOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.ToolOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.ToolOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.TransformOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.TransformOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.WandOptionsViewModel -> Darkfoto.App.Services.DarkfotoSettings",
        "Darkfoto.App.Tools.WandOptionsViewModel -> Darkfoto.App.Services.PreferencesStore",
        "Darkfoto.App.Tools.WandOptionsViewModel -> Darkfoto.App.Services.ToolOptionsSettings",
        "Darkfoto.App.Tools.WandOptionsViewModel -> Darkfoto.App.Services.WandOptions",
    ];

    private static readonly string[] KnownShellUsings =
    [
        "Canvas/RulerControl.cs: Darkfoto.App.Services",
        "Canvas/RulerScale.cs: Darkfoto.App.Services",
        "Editor/DevelopSessionCoordinator.cs: Darkfoto.App.Shell",
        "Editor/PanelLayoutController.cs: Darkfoto.App.Services",
        "Editor/PlaceFileCommand.cs: Darkfoto.App.Shell",
        "Editor/ToolOptionsBarView.cs: Darkfoto.App.Shell",
        "Tools/BucketOptionsViewModel.cs: Darkfoto.App.Services",
        "Tools/CropOptionsViewModel.cs: Darkfoto.App.Services",
        "Tools/GradientOptionsViewModel.cs: Darkfoto.App.Services",
        "Tools/QuickMaskToggle.cs: Darkfoto.App.Services",
        "Tools/ShapeOptionsViewModel.cs: Darkfoto.App.Preferences",
        "Tools/ShapeOptionsViewModel.cs: Darkfoto.App.Services",
        "Tools/TextOptionsViewModel.cs: Darkfoto.App.Services",
        "Tools/ToolOptionsViewModel.cs: Darkfoto.App.Services",
        "Tools/TransformOptionsViewModel.cs: Darkfoto.App.Services",
    ];

    private static readonly string[] KnownWindowKeyHooks = ["Darkfoto.App.Input.ShortcutManager"];

    private const BindingFlags Declared =
        BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    [Fact]
    public void EditorTypes_ReferenceNoShellType()
    {
        var app = typeof(Program).Assembly;
        var edges = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in app.GetTypes().Where(IsEditor))
        {
            foreach (var target in ReferencedTypes(type))
            {
                if (target.Assembly == app && target.Namespace is not null && !IsEditor(target))
                    edges.Add($"{Outermost(type).FullName} -> {Outermost(target).FullName}");
            }
        }

        AssertKnown(nameof(KnownUpwardReferences), KnownUpwardReferences, edges);
    }

    [Fact]
    public void EditorSources_ImportNoShellNamespace()
    {
        string appDir = AppSourceDirectory();
        var files = EditorNamespaces
            .Select(ns => Path.Combine(appDir, ns))
            .Where(Directory.Exists)
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        Assert.NotEmpty(files);
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in files)
        {
            foreach (string line in File.ReadLines(file))
            {
                var match = AppUsing().Match(line);
                if (match.Success && !IsEditorNamespace(match.Groups[1].Value))
                {
                    string relative = Path.GetRelativePath(appDir, file).Replace('\\', '/');
                    found.Add($"{relative}: {match.Groups[1].Value}");
                }
            }
        }

        AssertKnown(nameof(KnownShellUsings), KnownShellUsings, found);
    }

    [Fact]
    public void EditorTypes_NeverHookAWindowsKeyEvents()
    {
        var app = typeof(Program).Assembly;
        var hooks = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in app.GetTypes().Where(IsEditor))
        {
            foreach (var method in MethodsOf(type))
            {
                var body = method.GetMethodBody();
                if (body is null)
                    continue;
                foreach (var member in IlMembers(type, method, body.GetILAsByteArray() ?? []))
                {
                    if (
                        member is MethodBase { Name: "add_PreviewKeyDown" or "add_KeyDown" } called
                        && called.DeclaringType?.FullName == "Darkraise.Win32UI.Controls.Window"
                    )
                    {
                        hooks.Add(Outermost(type).FullName!);
                    }
                }
            }
        }

        AssertKnown(nameof(KnownWindowKeyHooks), KnownWindowKeyHooks, hooks);
    }

    // Prints both differences in full, one quoted entry per line, so a list can be corrected from the
    // failure message alone; xUnit's collection diff truncates long entries.
    private static void AssertKnown(string listName, string[] known, SortedSet<string> actual)
    {
        var expected = new SortedSet<string>(known, StringComparer.Ordinal);
        var added = actual.Where(a => !expected.Contains(a)).ToList();
        var gone = expected.Where(e => !actual.Contains(e)).ToList();
        Assert.True(
            added.Count == 0 && gone.Count == 0,
            $"{listName} is out of date.\nFound but not listed:\n"
                + string.Concat(added.Select(a => $"        \"{a}\",\n"))
                + "Listed but no longer found:\n"
                + string.Concat(gone.Select(g => $"        \"{g}\",\n"))
        );
    }

    private static bool IsEditor(Type type) => IsEditorNamespace(Outermost(type).Namespace ?? "");

    private static bool IsEditorNamespace(string ns) =>
        EditorNamespaces.Any(e => ns == $"{Root}.{e}" || ns.StartsWith($"{Root}.{e}.", StringComparison.Ordinal));

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } declaring)
            type = declaring;
        return type;
    }

    private static string AppSourceDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "darkfoto.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "Darkfoto.App");
    }

    private static IEnumerable<MethodBase> MethodsOf(Type type) =>
        type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));

    private static List<Type> ReferencedTypes(Type type)
    {
        var found = new List<Type>();
        void Add(Type? t)
        {
            if (t is null || t.IsGenericParameter)
                return;
            if (t.HasElementType)
            {
                Add(t.GetElementType());
                return;
            }
            if (t.IsGenericType && !t.IsGenericTypeDefinition)
            {
                Add(t.GetGenericTypeDefinition());
                foreach (var argument in t.GetGenericArguments())
                    Add(argument);
                return;
            }
            found.Add(t);
        }

        Add(type.BaseType);
        foreach (var implemented in type.GetInterfaces())
            Add(implemented);
        foreach (var attribute in type.GetCustomAttributesData())
            Add(attribute.AttributeType);
        foreach (var field in type.GetFields(Declared))
            Add(field.FieldType);
        foreach (var property in type.GetProperties(Declared))
            Add(property.PropertyType);
        foreach (var handler in type.GetEvents(Declared))
            Add(handler.EventHandlerType);
        foreach (var method in MethodsOf(type))
        {
            if (method is MethodInfo info)
                Add(info.ReturnType);
            foreach (var parameter in method.GetParameters())
                Add(parameter.ParameterType);
            var body = method.GetMethodBody();
            if (body is null)
                continue;
            foreach (var local in body.LocalVariables)
                Add(local.LocalType);
            foreach (var clause in body.ExceptionHandlingClauses)
            {
                if (clause.Flags == ExceptionHandlingClauseOptions.Clause)
                    Add(clause.CatchType);
            }
            foreach (var member in IlMembers(type, method, body.GetILAsByteArray() ?? []))
            {
                switch (member)
                {
                    case Type t:
                        Add(t);
                        break;
                    case MethodBase m:
                        Add(m.DeclaringType);
                        if (m is MethodInfo mi)
                            Add(mi.ReturnType);
                        foreach (var p in m.GetParameters())
                            Add(p.ParameterType);
                        break;
                    case FieldInfo f:
                        Add(f.DeclaringType);
                        Add(f.FieldType);
                        break;
                }
            }
        }
        return found;
    }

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
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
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

    [GeneratedRegex(@"^\s*using\s+(Darkfoto\.App(?:\.[\w.]+)?)\s*;")]
    private static partial Regex AppUsing();
}
```

- [ ] **Step 2: Run it**

Run: the darkfoto build, then `Darkfoto.App.Tests.exe --filter-class Darkfoto.App.Tests.Architecture.EditorLayerTests`.
Expected: `total: 3`, `failed: 0`. If a fact fails, its message names every entry found but not listed and every entry listed but not found; an entry found but not listed means a reference this plan did not foresee — stop and report it rather than add it.

- [ ] **Step 3: Prove the test can fail**

Temporarily delete the first entry of `KnownUpwardReferences` and rerun the class.
Expected: `EditorTypes_ReferenceNoShellType` fails and its message lists `"Darkfoto.App.Canvas.RulerControl -> Darkfoto.App.Services.RulerUnit",` under "Found but not listed". Restore the entry and rerun: `failed: 0`.

- [ ] **Step 4: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs
pwsh build/verify-format.ps1
git add tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs
git commit -m "test: list the editor's references to the shell" -- tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs
```

---

### Task 9: Move the editor's settings records into the editor

**Files:**
- Create: `C:/Repositories/Personal/darkfoto/src/Darkfoto.App/Services/EditorSettingsRecords.cs` (then moved by the script to `src/Darkfoto.App/Editor/EditorSettingsRecords.cs`)
- Modify: `src/Darkfoto.App/Services/DarkfotoSettings.cs` (darkfoto)
- Modify: `src/Darkfoto.App/Editor/LenientEnumConverter.cs:16` (darkfoto)
- Modify: `tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs` (darkfoto; delete list entries)
- Modify (script): files that name a moved record gain `using Darkfoto.App.Editor;`

**Interfaces:**
- Consumes: `Move-Types.ps1`, `EditorLayerTests` (Tasks 7, 8); the settings fixtures (Task 6) guard it.
- Produces: the records in `Darkfoto.App.Editor` (Contracts, settings seam).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Cut the editor's records into their own file**

Create `src/Darkfoto.App/Services/EditorSettingsRecords.cs`: the `using` lines named at the end of this step first, then `namespace Darkfoto.App.Services;`, then these declarations, each cut from `src/Darkfoto.App/Services/DarkfotoSettings.cs` together with the comment block directly above it and kept in this order and otherwise unchanged:
`RulerUnit`; `PanelLayoutSettings`; `ViewSettings`; `ExportDefaultsSettings`; `ToolOptionsSettings`; `BrushOptions`; `CloneToolOptions`; `SpotHealToolOptions`; `WandOptions`; `QuickMaskSettings`; `CropOptions`; `MoveOptions`; `TextOptions`; `BucketOptions` (with the orphaned `ShapeOptions` comment above it, unchanged); `GradientOptions`; `GradientColorStopSetting`; `GradientAlphaStopSetting`; `ShapeOptions`.
The `using` lines are those of `DarkfotoSettings.cs` that the declarations need (`System.Collections.Immutable`, `System.Text.Json.Serialization`, `Darkfoto.App.Tools`, `Darkraise.Imaging.Color`, `Darkraise.Imaging.Formats`, `Darkraise.Imaging.Formats.Export`, `Darkraise.Imaging.Ops.Paint`, `Darkraise.Imaging.Text`, `Darkraise.Imaging.Vector`). `DarkfotoSettings.cs` keeps `ThemePreference`, `DarkfotoSettings`, `PerformanceSettings`, `FilesSettings`, `AutosaveSettings`, `InterfaceSettings`, `SessionSettings`, `ColorSettings` and `AiSettings`. Then `git add src/Darkfoto.App/Services/EditorSettingsRecords.cs`.

- [ ] **Step 2: Move the file to the editor namespace**

```bash
pwsh -NoProfile -File build/migration/Move-Types.ps1 -Files src/Darkfoto.App/Services/EditorSettingsRecords.cs -ToDirectory src/Darkfoto.App/Editor -ToNamespace Darkfoto.App.Editor -Roots src,tests
```

Expected: `Moved 1 file(s) to Darkfoto.App.Editor; updated <n> file(s).`, `DarkfotoSettings.cs` among them.

- [ ] **Step 3: Make the converter public**

In `src/Darkfoto.App/Editor/LenientEnumConverter.cs:16`, `internal sealed class LenientEnumConverter<TEnum>` → `public sealed class LenientEnumConverter<TEnum>`. Every `[JsonConverter(typeof(LenientEnumConverter<…>))]` attribute stays where it is.

- [ ] **Step 4: Build and run the settings tests**

Run `csharpier format src tests`, the darkfoto build, then (separately) `--filter-class Darkfoto.App.Tests.Services.SettingsCompatibilityTests` and `--filter-namespace Darkfoto.App.Tests.Services`.
Expected: the build succeeds; both runs `failed: 0`. `SettingsCompatibilityTests` passing is the proof the JSON shape did not move.

- [ ] **Step 5: Shrink the architecture lists**

Run `--filter-class Darkfoto.App.Tests.Architecture.EditorLayerTests`. It fails, listing under "Listed but no longer found" every `KnownUpwardReferences` entry that ends in a moved record (`RulerUnit`, `PanelLayoutSettings`, `ToolOptionsSettings`, `BrushOptions`, `CloneToolOptions`, `SpotHealToolOptions`, `WandOptions`, `QuickMaskSettings`, `CropOptions`, `MoveOptions`, `TextOptions`, `BucketOptions`, `GradientOptions`, `GradientColorStopSetting`, `GradientAlphaStopSetting`, `ShapeOptions`) and the `KnownShellUsings` entries `Canvas/RulerControl.cs`, `Canvas/RulerScale.cs` and `Tools/QuickMaskToggle.cs`, whose files the script left without `using Darkfoto.App.Services;`. Delete exactly the entries it lists. What remains names only `PreferencesStore` and `DarkfotoSettings` (Task 11 removes those) and `DocumentRegistry` (Task 12). If anything appears under "Found but not listed", stop and report it.
Rerun the class.
Expected: `failed: 0`.

- [ ] **Step 6: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
pwsh build/verify-format.ps1
git commit -m "refactor: move the editor's settings into the editor" -- src tests
```

---

### Task 10: Add the editor settings store

**Files:**
- Create: `C:/Repositories/Personal/darkfoto/src/Darkfoto.App/Editor/EditorSettings.cs`
- Create: `src/Darkfoto.App/Services/PreferencesEditorSettingsStore.cs` (darkfoto)
- Modify: `src/Darkfoto.App/Shell/ShellComposition.cs` (darkfoto)
- Test: `tests/Darkfoto.App.Tests/Services/PreferencesEditorSettingsStoreTests.cs` (darkfoto)

**Interfaces:**
- Consumes: the records in `Darkfoto.App.Editor` (Task 9).
- Produces: `EditorSettings`, `IEditorSettingsStore`, `PreferencesEditorSettingsStore`, `ShellComposition.EditorSettings` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkfoto.App.Tests/Services/PreferencesEditorSettingsStoreTests.cs`:

```csharp
using Darkfoto.App.Editor;
using Darkfoto.App.Services;
using Xunit;

namespace Darkfoto.App.Tests.Services;

public sealed class PreferencesEditorSettingsStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("darkfoto-editor-settings-").FullName;
    private readonly PreferencesStore _preferences;

    public PreferencesEditorSettingsStoreTests() => _preferences = PreferencesStore.Load(_dir);

    public void Dispose()
    {
        _preferences.Dispose();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [Fact]
    public void Current_ProjectsTheEditorsMembersOfTheHostsSettings()
    {
        var store = new PreferencesEditorSettingsStore(_preferences);
        var host = _preferences.Current;

        var editor = store.Current;

        Assert.Same(host.ToolOptions, editor.ToolOptions);
        Assert.Same(host.View, editor.View);
        Assert.Same(host.PanelLayout, editor.PanelLayout);
        Assert.Same(host.ExportDefaults, editor.ExportDefaults);
        Assert.Same(host.Shortcuts, editor.Shortcuts);
    }

    [Fact]
    public void Update_WritesTheEditorsMembersBackAndLeavesTheRestAlone()
    {
        var store = new PreferencesEditorSettingsStore(_preferences);
        var before = _preferences.Current;
        int changes = 0;
        _preferences.Changed += (_, _) => changes++;

        store.Update(s => s with { ToolOptions = s.ToolOptions with { Move = new MoveOptions(AutoSelect: true) } });

        var after = _preferences.Current;
        Assert.True(after.ToolOptions.Move.AutoSelect);
        Assert.Same(before.Interface, after.Interface);
        Assert.Same(before.Performance, after.Performance);
        Assert.Equal(before.RecentFiles, after.RecentFiles);
        Assert.Equal(1, changes);
    }
}
```

- [ ] **Step 2: Run the build to verify it fails**

Run the darkfoto build.
Expected: CS0246 for `PreferencesEditorSettingsStore`.

- [ ] **Step 3: Write the record and the interface**

Create `src/Darkfoto.App/Editor/EditorSettings.cs`:

```csharp
using System.Collections.Immutable;

namespace Darkfoto.App.Editor;

/// <summary>
/// The settings the editor reads and writes (editor spec §9.7): a projection of members a host already
/// persists, so a host's settings file gains no object of its own.
/// </summary>
public sealed record EditorSettings(
    ToolOptionsSettings ToolOptions,
    ViewSettings View,
    PanelLayoutSettings PanelLayout,
    ExportDefaultsSettings ExportDefaults,
    ImmutableDictionary<string, string?> Shortcuts
);

/// <summary>Where the editor's settings live. The host owns the file; the editor only projects into it.</summary>
public interface IEditorSettingsStore
{
    EditorSettings Current { get; }

    void Update(Func<EditorSettings, EditorSettings> mutate);
}
```

- [ ] **Step 4: Write darkfoto's store**

Create `src/Darkfoto.App/Services/PreferencesEditorSettingsStore.cs`:

```csharp
using Darkfoto.App.Editor;

namespace Darkfoto.App.Services;

/// <summary>
/// darkfoto's <see cref="IEditorSettingsStore"/>: the editor's members of <see cref="DarkfotoSettings"/>, read
/// and written through <see cref="PreferencesStore"/> so the file, its debounce and its quarantine stay one.
/// </summary>
public sealed class PreferencesEditorSettingsStore(PreferencesStore preferences) : IEditorSettingsStore
{
    public EditorSettings Current => Project(preferences.Current);

    public void Update(Func<EditorSettings, EditorSettings> mutate) =>
        preferences.Update(settings =>
        {
            var edited = mutate(Project(settings));
            return settings with
            {
                ToolOptions = edited.ToolOptions,
                View = edited.View,
                PanelLayout = edited.PanelLayout,
                ExportDefaults = edited.ExportDefaults,
                Shortcuts = edited.Shortcuts,
            };
        });

    private static EditorSettings Project(DarkfotoSettings settings) =>
        new(settings.ToolOptions, settings.View, settings.PanelLayout, settings.ExportDefaults, settings.Shortcuts);
}
```

- [ ] **Step 5: Give the composition one**

In `src/Darkfoto.App/Shell/ShellComposition.cs`:
- add a constructor parameter `IEditorSettingsStore editorSettings` after `PreferencesStore preferences`, assigned to a new property declared after `Preferences`:

```csharp
    /// <summary>The editor's view of <see cref="Preferences"/> (editor spec §9.7).</summary>
    public IEditorSettingsStore EditorSettings { get; }
```

- in `Create`, pass `new PreferencesEditorSettingsStore(preferences)` in the matching position of the `new ShellComposition(…)` call;
- add `using Darkfoto.App.Editor;` if the file lacks it.

- [ ] **Step 6: Run the tests**

Run the darkfoto build, then `--filter-class Darkfoto.App.Tests.Services.PreferencesEditorSettingsStoreTests`, then `--filter-namespace Darkfoto.App.Tests.Shell`.
Expected: `total: 2`, `failed: 0`; the Shell namespace `failed: 0`.

- [ ] **Step 7: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.App/Editor/EditorSettings.cs src/Darkfoto.App/Services/PreferencesEditorSettingsStore.cs src/Darkfoto.App/Shell/ShellComposition.cs tests/Darkfoto.App.Tests/Services/PreferencesEditorSettingsStoreTests.cs
pwsh build/verify-format.ps1
git add src/Darkfoto.App/Editor/EditorSettings.cs src/Darkfoto.App/Services/PreferencesEditorSettingsStore.cs tests/Darkfoto.App.Tests/Services/PreferencesEditorSettingsStoreTests.cs
git commit -m "feat: add the editor settings store" -- src/Darkfoto.App/Editor/EditorSettings.cs src/Darkfoto.App/Services/PreferencesEditorSettingsStore.cs src/Darkfoto.App/Shell/ShellComposition.cs tests/Darkfoto.App.Tests/Services/PreferencesEditorSettingsStoreTests.cs
```

---

### Task 11: Persist tool options and panel layout through the store

**Files:**
- Modify: `C:/Repositories/Personal/darkfoto/src/Darkfoto.App/Tools/ToolOptionsViewModel.cs:15,84,193,222,276,328`, `src/Darkfoto.App/Tools/BucketOptionsViewModel.cs:66`, `CropOptionsViewModel.cs:99`, `GradientOptionsViewModel.cs:113`, `ShapeOptionsViewModel.cs:1,169`, `TextOptionsViewModel.cs:152`, `TransformOptionsViewModel.cs:171` (darkfoto)
- Modify: `src/Darkfoto.App/Editor/PanelLayoutController.cs:20-25,77-84` (darkfoto)
- Modify: `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (the `new PanelLayoutController(` and `Persist(shell.Preferences)` calls) (darkfoto)
- Modify: every test the compiler names (`tests/Darkfoto.App.Tests`: `Tools/ToolOptionsTests.cs`, `Tools/CropOptionsViewModelTests.cs`, `Tools/MoveOptionsViewModelTests.cs`, `Tools/TextOptionsViewModelTests.cs`, `Shell/PanelLayoutControllerTests.cs`, `Shell/ShellTestHost.cs`, and any other)
- Modify: `tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs` (delete list entries)

**Interfaces:**
- Consumes: `IEditorSettingsStore`, `PreferencesEditorSettingsStore`, `ShellComposition.EditorSettings` (Task 10).
- Produces: `ToolOptionsViewModel.Persist(IEditorSettingsStore)` and `PanelLayoutController(IEditorSettingsStore, ImmutableArray<string>)` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Change the `Persist` parameter type**

In `src/Darkfoto.App/Tools/ToolOptionsViewModel.cs:15` change `public abstract void Persist(PreferencesStore prefs);` to `public abstract void Persist(IEditorSettingsStore prefs);`, and in each of the eleven overrides (`ToolOptionsViewModel.cs:84,193,222,276,328`, `BucketOptionsViewModel.cs:66`, `CropOptionsViewModel.cs:99`, `GradientOptionsViewModel.cs:113`, `ShapeOptionsViewModel.cs:169`, `TextOptionsViewModel.cs:152`, `TransformOptionsViewModel.cs:171`) change `PreferencesStore prefs` to `IEditorSettingsStore prefs`. Leave every body as it is: each calls `prefs.Update(s => s with { ToolOptions = … })`, and `EditorSettings` has a `ToolOptions` member of the same type. Add `using Darkfoto.App.Editor;` where a file lacks it, remove `using Darkfoto.App.Services;` from each of these files, and remove the dead `using Darkfoto.App.Preferences;` at `ShapeOptionsViewModel.cs:1`.

- [ ] **Step 2: Change `PanelLayoutController`'s store**

In `src/Darkfoto.App/Editor/PanelLayoutController.cs` the constructor becomes

```csharp
    public PanelLayoutController(IEditorSettingsStore settings, ImmutableArray<string> defaultOrder)
    {
        _settings = settings;
        _defaultOrder = defaultOrder;
        Order = Resolve(settings.Current.PanelLayout.Order);
    }
```

the field `private readonly PreferencesStore _preferences;` becomes `private readonly IEditorSettingsStore _settings;`, every `_preferences.Current.PanelLayout` becomes `_settings.Current.PanelLayout`, and `Mutate` becomes

```csharp
    private void Mutate(Func<PanelLayoutSettings, PanelLayoutSettings> change) =>
        _settings.Update(settings => settings with { PanelLayout = change(settings.PanelLayout) });
```

keeping `Mutate`'s existing comment, with its stale `DarkfotoSettings.cs:14` reference changed to `DarkfotoSettings`. Remove `using Darkfoto.App.Services;` from the file. If `Mutate`'s current signature differs from the one above, keep its signature and change only the store it calls.

- [ ] **Step 3: Pass the store from the window builder**

In `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`, the `new PanelLayoutController(` call spans lines (about 1007-1008): change its first argument, `shell.Preferences,` on the line after the opening parenthesis, to `shell.EditorSettings,`. Then change `.Persist(shell.Preferences)` to `.Persist(shell.EditorSettings)`.

- [ ] **Step 4: Build and follow the compiler through the tests**

Run the darkfoto build. For every CS1503 in `tests/` where a `PreferencesStore` is passed to `Persist(…)` or to `new PanelLayoutController(…)`, wrap the argument: `x.Persist(store)` → `x.Persist(new PreferencesEditorSettingsStore(store))`, `new PanelLayoutController(store, …)` → `new PanelLayoutController(new PreferencesEditorSettingsStore(store), …)`; where the test has a `ShellComposition` in hand, pass its `EditorSettings` instead. Add `using Darkfoto.App.Services;` where needed. Rebuild until clean.
Expected: the build succeeds.

- [ ] **Step 5: Run the tests**

Run, separately: `--filter-namespace Darkfoto.App.Tests.Tools`, `--filter-namespace Darkfoto.App.Tests.Shell`, `--filter-namespace Darkfoto.App.Tests.Services`.
Expected: each `failed: 0`. `ToolOptionsPersistenceTests`, `ToolOptionsTests`, `PanelLayoutControllerTests` and `SettingsCompatibilityTests` are the ones that prove the persisted values did not change.

- [ ] **Step 6: Shrink the architecture lists**

Run `--filter-class Darkfoto.App.Tests.Architecture.EditorLayerTests` and delete every entry it reports under "Listed but no longer found". After this task `KnownUpwardReferences` holds only the four `-> Darkfoto.App.Shell.DocumentRegistry` entries, and `KnownShellUsings` only the three `Editor/…: Darkfoto.App.Shell` entries. If anything appears under "Found but not listed", stop and report it.
Rerun the class.
Expected: `failed: 0`.

- [ ] **Step 7: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git commit -m "refactor: persist editor settings through the store" -- src tests
```

---

### Task 12: Read documents through IEditorDocuments and stop hooking the window

**Files:**
- Create: `C:/Repositories/Personal/darkfoto/src/Darkfoto.App/Editor/IEditorDocuments.cs`
- Modify: `src/Darkfoto.App/Shell/DocumentRegistry.cs:14` (darkfoto)
- Modify: `src/Darkfoto.App/Editor/DevelopSessionCoordinator.cs` (constructor parameter and its doc), `src/Darkfoto.App/Editor/ToolOptionsBarView.cs:32` (`DocumentViewSwitch`), `src/Darkfoto.App/Editor/PlaceFileCommand.cs:68-72` (darkfoto)
- Modify: `src/Darkfoto.App/Input/ShortcutManager.cs:93-95`, `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (the `shortcuts.Attach(window)` and `shortcuts.Detach(window)` calls), `src/Darkfoto.App/Canvas/CanvasControl.cs:427` (comment) (darkfoto)
- Modify: tests that call `ShortcutManager.Attach` or `Detach` (the compiler names them)
- Modify: `tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs` (empty all three lists)

**Interfaces:**
- Consumes: the editor set (Task 7), `EditorLayerTests` (Task 8).
- Produces: `IEditorDocuments` (Contracts); `ShortcutManager` without `Attach` and `Detach`.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the interface**

Create `src/Darkfoto.App/Editor/IEditorDocuments.cs`:

```csharp
using System.Collections.ObjectModel;
using Darkfoto.App.Canvas;

namespace Darkfoto.App.Editor;

/// <summary>
/// The open documents as the editor sees them (editor spec §9.4). The host owns the list, its order and
/// which document is active; the editor only follows them.
/// </summary>
public interface IEditorDocuments
{
    ReadOnlyObservableCollection<DocumentWorkspace> Workspaces { get; }

    DocumentWorkspace? Active { get; }

    event EventHandler? ActiveChanged;
}
```

- [ ] **Step 2: Let the registry implement it and the editor read it**

- `src/Darkfoto.App/Shell/DocumentRegistry.cs:14`: `public sealed class DocumentRegistry` → `public sealed class DocumentRegistry : IEditorDocuments` (add `using Darkfoto.App.Editor;`). Its existing `Workspaces`, `Active` and `ActiveChanged` already match.
- `src/Darkfoto.App/Editor/DevelopSessionCoordinator.cs`: the primary-constructor parameter `DocumentRegistry documents` → `IEditorDocuments documents`. In its doc comment, the sentence that names `<see cref="ShellComposition"/>` changes that cref to "the host". Remove `using Darkfoto.App.Shell;`.
- `src/Darkfoto.App/Editor/ToolOptionsBarView.cs:32`: `public sealed record DocumentViewSwitch(DocumentRegistry Documents, Action<CommandId> Invoke);` → `public sealed record DocumentViewSwitch(IEditorDocuments Documents, Action<CommandId> Invoke);`. Remove `using Darkfoto.App.Shell;`.
- `src/Darkfoto.App/Editor/PlaceFileCommand.cs`: the parameter `DocumentRegistry registry` → `IEditorDocuments registry`. Remove `using Darkfoto.App.Shell;`.

Callers pass a `DocumentRegistry`, which converts implicitly; no call site changes.

- [ ] **Step 3: Stop the shortcut manager hooking the window**

- `src/Darkfoto.App/Input/ShortcutManager.cs`: delete `public void Attach(Window window) => window.PreviewKeyDown += Process;` and `public void Detach(Window window) => window.PreviewKeyDown -= Process;` with their doc comments. Keep `using Darkraise.Win32UI.Controls;`: `KeyChord` lives there.
- `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`: `shortcuts.Attach(window);` → `window.PreviewKeyDown += shortcuts.Process;` and, inside `windowAttachment`, `shortcuts.Detach(window);` → `window.PreviewKeyDown -= shortcuts.Process;`.
- `src/Darkfoto.App/Canvas/CanvasControl.cs:427`: "Keys arrive here because <see cref="ShortcutManager"/> hooks <c>Window.PreviewKeyDown</c>" → "Keys arrive here because the host routes <c>Window.PreviewKeyDown</c> to <see cref="ShortcutManager.Process"/>".
- Build; for each test the compiler reports calling `Attach(window)` or `Detach(window)`, write `window.PreviewKeyDown += manager.Process;` or `-=` in its place.

- [ ] **Step 4: Empty the architecture lists**

Set all three arrays in `EditorLayerTests` to `[]`:

```csharp
    private static readonly string[] KnownUpwardReferences = [];

    private static readonly string[] KnownShellUsings = [];

    private static readonly string[] KnownWindowKeyHooks = [];
```

- [ ] **Step 5: Run the tests**

Run the darkfoto build, then separately: `--filter-class Darkfoto.App.Tests.Architecture.EditorLayerTests` (expected `total: 3`, `failed: 0`), `--filter-namespace Darkfoto.App.Tests.Input`, `--filter-namespace Darkfoto.App.Tests.Shell`, `--filter-namespace Darkfoto.App.Tests.Tools`.
Expected: every run `failed: 0`. If `EditorLayerTests` reports an entry under "Found but not listed", stop and report it.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add src/Darkfoto.App/Editor/IEditorDocuments.cs
git commit -m "refactor: cut the editor's last references to the shell" -m "The editor reads documents through IEditorDocuments, which
DocumentRegistry implements, and the shell routes window keys to the
shortcut manager instead of the manager hooking the window (D-ED5).
EditorLayerTests' lists are empty." -- src tests
```

---

### Task 13: Phase 2a-1 checkpoint

**Files:**
- Modify: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/notes/2026-10-06-imaging-2a1-baseline.md` (append the after-phase measurements)
- Modify: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/registers/2026-10-05-imaging-programme.md` (through `scripts/register` only)

**Interfaces:**
- Consumes: everything above.
- Produces: the phase checkpoint.

**Items:** 17

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 1 = 3

- [ ] **Step 1: darkfoto's suites, counted**

Build darkfoto, then run the App suite namespace by namespace, the Native suite and the Verification suite (Global Constraints), and rerun Task 1 Step 8's count script on each.
Expected: every run `failed: 0`. Each folder's count equals the baseline note's, plus the facts this phase added: App `Diagnostics` +3 (`ApplicationNameTests`), `Services` +4 (`SettingsCompatibilityTests` 2, `PreferencesEditorSettingsStoreTests` 2), `Architecture` +3 (new folder). Any other difference is a finding: report it.

- [ ] **Step 2: The framework's suites**

Run `tools/test-imaging.sh` (every shard, one at a time; timeout per shard default), then `tools/test.sh` (timeout 3600 s, in the background), then the count script on `Darkraise.Imaging.Tests`.
Expected: every shard and `Darkraise.Tests` `failed: 0`; the imaging listing counts equal the baseline's plus `Runtime` +9 (`ApplicationNameTests`: eight facts and one theory, which `--list-tests` lists once) and `Diagnostics` +3 (`TempHygieneTests`).

- [ ] **Step 3: The gates, GuiVerify and AOT**

From the darkfoto root: `pwsh build/verify-format.ps1`, `pwsh build/verify-register.ps1`, `pwsh build/verify-licenses.ps1`, `pwsh build/verify-aot.ps1` (timeout 1800 s), then `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe` with no argument (every check; timeout 1800 s; nothing else running).
Expected: every gate passes; GuiVerify exits 0 with every check passed.

- [ ] **Step 4: The modder**

```bash
dotnet build C:/Repositories/Personal/darkraise-modder/src/DarkraiseModder/DarkraiseModder.csproj -c Release -v q -nologo
cd C:/Repositories/Personal/darkraise-modder && pwsh -NoProfile -File scripts/run-regression.ps1
```

Expected: the build succeeds; the regression reports no FAIL outside register row 8's five suites.

- [ ] **Step 5: Timing against the baseline build, in alternating pairs**

Build the baseline beside the working trees, without touching them:

```bash
S=C:/Users/Darkraise/AppData/Local/Temp/imaging-2a1-baseline
git -C C:/Repositories/Personal/darkraise-framework worktree add --detach $S/framework <framework commit from the baseline note>
git -C C:/Repositories/Personal/darkfoto worktree add --detach $S/darkfoto <BASELINE darkfoto commit from the baseline note>
printf '<Project>\n  <PropertyGroup>\n    <DarkraisePath>%s</DarkraisePath>\n  </PropertyGroup>\n</Project>\n' "$S/framework" > $S/darkfoto/Directory.Build.local.props
dotnet build $S/darkfoto/darkfoto.sln -c Release -v q -nologo
```

(This framework worktree is a read-only build input for timing; nothing builds the modder against it.) Then alternate three times: the baseline's `Darkfoto.GuiVerify.exe tab-switch-timing`, then this branch's; and three times: the baseline's `dfverify.exe bench develop.scrub develop.scrub.detail`, then this branch's.
Expected: for the tab-switch median and for each `develop.scrub` row, this branch's median of three is within 5% of the baseline's median of three, or within the baseline's own spread across its three runs when that is wider (spec §5.1). Append all twelve results and the verdicts to the baseline note. A row outside the allowance is a finding to report, not to tune.
Then remove the worktrees: `git -C C:/Repositories/Personal/darkfoto worktree remove --force $S/darkfoto` and `git -C C:/Repositories/Personal/darkraise-framework worktree remove --force $S/framework`.

- [ ] **Step 6: Clear processes and build servers**

Run `dotnet build-server shutdown`, then `pwsh -NoProfile -Command "Get-Process testhost,Darkraise.Imaging.Tests,Darkfoto.App.Tests,Darkfoto.Engine.Native.Tests,Darkfoto.Verification.Tests,Darkfoto.GuiVerify,dfverify,Darkfoto.App -ErrorAction SilentlyContinue | Select-Object Id,Name"`.
Expected: no process listed (kill only ones this plan started).

- [ ] **Step 7: The register**

Using the dr-superpowers plugin's register script (at the time of writing `C:/Users/Darkraise/.claude/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register`; run it as `bash <that path> …`):

```bash
REG=C:/Users/Darkraise/.claude/plugins/cache/darkraise/dr-superpowers/1.26.0/scripts/register
FILE=C:/Repositories/Personal/darkraise-framework/docs/superpowers/registers/2026-10-05-imaging-programme.md
bash $REG set $FILE 17 done --note "fixed in phase 2a-1 (feat/imaging-editor Task 4)"
bash $REG set $FILE 2 open --note "2a-1 done (docs/superpowers/plans/2026-10-06-imaging-2a1-seams.md); 2a-2 and 2b plans not written yet"
bash $REG check $FILE
```

Expected: `check` reports no errors.

- [ ] **Step 8: Commit the record**

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/notes/2026-10-06-imaging-2a1-baseline.md docs/superpowers/registers/2026-10-05-imaging-programme.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record phase 2a-1"
```

Both branches stay as they are: the owner merges, framework first, then darkfoto.
