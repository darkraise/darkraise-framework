# Imaging Phase 2a-2 — Phase 2a-2a, the Editor's Channels and Session Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the editor its own status, focus, settings and command channels inside darkfoto's window builder, and an ImageEditorSession over an EditorHost, without changing anything the application does.

**Architecture:** Phase 2a-2 of step 2 (editor spec §3.6, as amended by §9 and §10). Five small tasks first give the editor its own channels inside the builder: a status object the shell mirrors, focus returns scoped to controls, a settings-changed event on the editor's settings store, an image-command registrar, and the session with its host record. Task 7 then reorders `Build` so every editor statement sits in one marked block that names nothing of the shell's, proved by a scan, and Task 8 cuts that block verbatim into the workspace's constructor. `ShellWindow` keeps every member name, forwarding the editor's to the session and workspace, so the app, GuiVerify and the 31 full-shell test files compile unchanged. Task 9 proves the host contract with a host built only from test doubles.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Win32UI, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT, csharpier 1.2.6 (width 100 in darkfoto), PowerShell 7.

**Spec:** `docs/superpowers/specs/2026-10-06-imaging-editor-design.md` (decisions D-ED1 to D-ED10; §9 and §10 govern where they differ from §3). Read §1.2, §1.3, §3.2, §9 and §10 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — Task 6 is heavy (total 5) and is delegated; every other task is self-implemented, the highest self-implemented total being 4.

**Program:** docs/superpowers/specs/2026-10-06-imaging-editor-design.md — sub-project 1 of 3 — next: Imaging 2a-2b, the workspace (docs/superpowers/plans/2026-10-06-imaging-2a2b-workspace.md)

**Plan review:** 2026-10-06 — dr-superpowers:judge-opus — executability 16 / coherence 16 / coverage 18 / assumptions 15 (round 1, reviewed as one plan before the split; its Important and Minor findings applied)

## Global Constraints

- **Repositories.** darkfoto: `C:/Repositories/Personal/darkfoto`, a new branch `build/imaging-2a2` cut from `main` (`b4d588f2` or later). darkfoto builds against the framework working tree through `DarkraisePath` (default `../../Personal/darkraise-framework`); the framework stays on `master` and **no framework source or test file changes in this phase**. The framework changes only under `docs/superpowers/` (this plan, the baseline note, the register), which is git-ignored: a new file there needs `git add -f`, and those commits go on the framework's `master`. Each task's commit block names the repository it runs in (`cd` into it, or `git -C <repository>`).
- **darkfoto's index holds 20 staged deletions under `.claude/agents/`** that predate this plan. Never commit them: stage only the files a task names and commit with `git commit -m "…" -- <paths>`, then confirm with `git -C C:/Repositories/Personal/darkfoto show --stat HEAD` that nothing under `.claude/` is in the commit.
- **Behaviour is unchanged** (spec §4). Nothing paints, opens, saves or responds to a key differently. The one intended difference is that `CanvasFocus` returns focus only through registered controls (spec §10.8), which every control that returned focus before is.
- **Moved code keeps its text and its comments.** A task that moves a statement moves it verbatim apart from the substitutions the task lists. A comment travels with the code it sits above; where a comment block covers code a task splits, the task says how to split it; a sentence a task makes untrue is corrected in that task, in the replacement text the task gives.
- **The editor set** is the namespaces `Darkfoto.App.{Canvas, Controls, Develop, Dialogs, Editor, Input, Mvvm, Panels, Ports, Tools}`; everything else in `Darkfoto.App` is the shell. `tests/Darkfoto.App.Tests/Architecture/EditorLayerTests.cs` fails if a type in the editor set references a shell type or an editor source file imports a shell namespace. Every new type in `src/Darkfoto.App/Editor/` is in the editor set, so it may not name `Darkfoto.App.Shell`, `.Services`, `.Shell.Dialogs`, `.Diagnostics`, `.Startup`, or `Darkfoto.Engine.Native`.
- Native AOT stays warning-free: `pwsh build/verify-aot.ps1` (darkfoto) passes at the checkpoint (NFR-12).
- darktable is GPL-3.0 and is not read.
- darkfoto sets `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended` for every project, tests included; new code builds with zero warnings. Ignore warning lines whose path is under `darkraise-framework`.
- **Formatting:** `csharpier format <paths>` (the standalone CLI, never `dotnet csharpier`; width 100), and `pwsh build/verify-format.ps1` must print `formatting gate PASSED` after every task.
- **darkfoto test commands** (Release, in-process runner; this machine has 8 GB, so one suite at a time):
  - Build: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 1500 s)
  - App suite: `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe`
  - Native suite: `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe`
  - Verification suite: `tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe`
  - One class: add `--filter-class <Namespace.Class>`; one namespace: `--filter-namespace <Namespace>` (exact; sub-namespaces are separate). Several `--filter-class` switches OR together. **Mixing filter kinds in one call ANDs them and can run zero tests with a green summary**: run each kind in its own call and read the `total:` line.
  - The full App suite has been killed under memory pressure (register row 15): run it namespace by namespace (`--filter-namespace Darkfoto.App.Tests.<Folder>` for each folder, plus `--filter-namespace Darkfoto.App.Tests` for the root), checking free memory between runs.
  - GuiVerify: `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe [check-or-tool-name]` (opens a real window; needs the desktop; nothing else running).
  - Benchmarks: `tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench <rows…>`
- **The shell-touching suites.** After any task that edits `ShellWindowBuilder.cs`, run these namespaces, each in its own call: `Darkfoto.App.Tests.Shell`, `Darkfoto.App.Tests.Tools`, `Darkfoto.App.Tests.Panels`, `Darkfoto.App.Tests.Canvas`, `Darkfoto.App.Tests.Input`, `Darkfoto.App.Tests.Dialogs`, `Darkfoto.App.Tests.Architecture`. Expected: every run `failed: 0`.
- Run every build and test command with an explicit timeout. Never use a watch mode. After any build or test session run `dotnet build-server shutdown`, and confirm no `testhost`, `Darkfoto.*.Tests`, `Darkfoto.GuiVerify`, `dfverify` or `Darkfoto.App` process you started is still running (`pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"` for one you started; never a blanket kill).
- Comments: none unless the WHY is non-obvious; never reference a task or this plan in a comment. Decision ids (`D-ED6`) and spec sections may appear.
- Commit after every task with a conventional message, subject ≤ 50 characters, imperative, no period. Nothing is pushed; the owner pushes and merges.

## Contracts

Every path below is under `C:/Repositories/Personal/darkfoto` unless it names the framework.

- **`DocumentStatus` and `EditorStatus`** (`src/Darkfoto.App/Editor/EditorStatus.cs`, namespace `Darkfoto.App.Editor`): `public sealed record DocumentStatus(SizeI Size, ColorDepth Depth, ColorProfileId Profile);` (moved from `Shell/StatusBarViewModel.cs`, unchanged), and `public sealed class EditorStatus : ObservableObject` with `string Message` (default `""`, null reads as `""`), `double ZoomPercent` (default `100`), `DocumentStatus? Document`; every set raises `PropertyChanged` for its property, even when the value is unchanged. Task 2 creates it; from Task 6 the session owns the one instance (`ImageEditorSession.Status`).
- **`CanvasFocus`** (`src/Darkfoto.App/Controls/CanvasFocus.cs`, `public static class`): `public static IDisposable Register(Control scope, Action returnFocus)`; `public static void ReturnFrom(Control control)` walks `control`'s ancestors, returns without acting at a `ModalDialog`, and otherwise invokes the first registered ancestor's action. `CanvasFocus.Return` no longer exists. Task 3.
- **`IEditorSettingsStore.Changed`** (`src/Darkfoto.App/Editor/EditorSettings.cs`): `event EventHandler? Changed;`, raised after every write to the host's settings, the editor's members or not, on the writing thread. `PreferencesEditorSettingsStore` forwards `PreferencesStore.Changed` while it has handlers. Task 4.
- **`ImageCommandRegistrar`** (`src/Darkfoto.App/Editor/ImageCommandRegistrar.cs`, `public sealed class`): constructor `(CommandDispatcher dispatcher, IEditorDocuments documents, Func<ContainerControl> dialogHost, Action<string> reportError, Action<string> report)`; `public static readonly CommandId[] Registered` (ImageSize, Crop, RevealAll, RotateCanvas90Cw, RotateCanvas90Ccw, RotateCanvas180, RotateCanvasArbitrary, FlipCanvasHorizontal, FlipCanvasVertical, CanvasSize); `Attach()` and `Detach()`. `DocumentCommandRegistrar.Registered` becomes `[CommandId.NewDocument]`. Task 5.
- **`EditorHost` and `EditorSessionOptions`** (`src/Darkfoto.App/Editor/EditorHost.cs`, `public sealed record`s with `required init` members): `EditorHost` has `IEditorDocuments Documents`, `IEditorSettingsStore Settings`, `Action<string> ReportError`, `Action<string> ReportWarning`, `Func<string?, string, CancellationToken, Task<string?>> PickExportPath`, `Func<ContainerControl> DialogHost`, `Action PerformLayout`, `Func<Control?> FocusedControl`, `Func<bool> IsModalOpen`, `Action<Action> Post`. `EditorSessionOptions` has `ClipboardService Clipboard`, `DevelopPresetStore DevelopPresets`. Task 6.
- **`ImageEditorSession`** (`src/Darkfoto.App/Editor/ImageEditorSession.cs`, `public sealed class : IDisposable`): `static ImageEditorSession Create(EngineRuntime engine, EditorHost host, EditorSessionOptions options)`; properties `Engine`, `Host`, `Commands` (`CommandDispatcher`), `Operations` (`OperationTracker`), `Status` (`EditorStatus`), `ToolColors` (`ToolColorState`), `ColorModel` (`ColorPanelViewModel`), `Clipboard`, `DevelopPresets`; `internal Action<CommandId>? ReportUnavailable { get; set; }`; `Task ShowExportDialogAsync(CancellationToken ct = default)`; `Dispose()` detaches the image commands and the colour wiring. Task 6 creates it; Task 8 adds `internal ImageEditorWorkspace? Workspace { get; set; }`.
- **The editor block** (Task 7 creates it, Task 8 removes it): in `ShellWindowBuilder.Build`, the lines between `        // <editor-block>` and `        // </editor-block>`. Inside it no code line names `shell`, `window`, `reportError`, `reportWarning`, `focusedControl`, `statusModel`, `menuRefresher`, `dock`, `built`, `RefreshMenu`, `router`, `welcome`, `tabs`, `open.` or `status.`. It names from outside itself only `host`, `session`, `commands`, `operations` and `postToUi`. The locals the host half reads from it (its **exports**) are: `canvas`, `editorStatus`, `colorModel`, `toolColors`, `panels`, `tools`, `quickMask`, `selectionCommands`, `clipboardCommands`, `developCommands`, `developSessions`, `rail`, `toolOptions`, `rulerTop`, `rulerLeft`, `shortcuts`, `inpaints`, `liveTransform`, `shown`, `colorPanelAttachment`, `panelLayoutAttachment`, `toolOptionsAttachment`, `layersPanelAttachment`, `historyPanelAttachment`, `propertiesPanelAttachment`, `adjustmentsPanelAttachment`, `activeToolAttachment`, `editorFocusAttachment`, `zoomFeedAttachment`, `settingsAttachment`, `menuHistoryAttachment`, the `Action? availabilityChanged` variable, and the local functions `RefreshAvailability()`, `ShowActiveDocument(DocumentWorkspace?)`, `IsChecked(CommandId)` and `CommandLabel(CommandId)`. Task 8's constructor also reads two more of its locals, `freeTransform` and `isTextInputFocused`.
- **`ImageEditorWorkspace`** (`src/Darkfoto.App/Editor/ImageEditorWorkspace.cs`, `public sealed class : IDisposable`): constructor `(ImageEditorSession session)`, which throws `InvalidOperationException` if the session already has a workspace; properties `Session`, `Canvas`, `RulerTop`, `RulerLeft`, `Rail` (`ToolRail`), `Options` (`ToolOptionsBar`), `Panels` (`PanelRegion`), `Tools`, `QuickMask`, `SelectionCommands`, `ClipboardCommands`, `DevelopCommands`, `DevelopSessions`, `Shortcuts` (`ShortcutManager`), `ColorPanelAttachment`, `Status` (the session's); `DocumentWorkspace? ActiveDocument { get; set; }`; `event EventHandler? AvailabilityChanged`; `RefreshAvailability()`, `bool IsChecked(CommandId)`, `string? CommandLabel(CommandId)`, `bool TryHandleKey(KeyChord)`, `bool IsTextInputActive`, `int DispatchCount`, `IDisposable SuspendShortcuts()`, `bool IsTransformLive`, `void EndLiveTransform()`, `Task ReleaseDocumentAsync(DocumentWorkspace)`, `Dispose()`. Task 8; Task 9 adds `ContainerControl CreateView()`.
- **`ShellWindow`** after Task 8: positional members `Session`, `Workspace`, `Open`, `Menu`, `Tabs`, `Status`, `StatusModel`, `Welcome`, `WelcomeModel`, `Drop`, `DocumentCommands`, `PreferencesCommands`, `SaveCoordinator`, `TabStripAttachment`, `ActiveDocumentAttachment`, `StatusBarAttachment`, `TitleAttachment`, `WindowAttachment`; forwarding properties `Canvas`, `Commands`, `Shortcuts`, `Panels`, `Tools`, `SelectionCommands`, `ClipboardCommands`, `DevelopCommands`, `DevelopSessions`, `Rail`, `Options`, `ColorModel`, `ToolColors`, `QuickMask`, `ColorPanelAttachment`; `RecoveryPrompt`, `ShowDocument()`, `ShowWelcome()` unchanged.
- **Test doubles** (`tests/Darkfoto.App.Tests/Fakes/`, public, namespace `Darkfoto.App.Tests.Fakes`): `FakeEditorDocuments : IEditorDocuments` (`Add(DocumentWorkspace)` adds and activates, `SetActive(DocumentWorkspace?)`) from Task 5; `FakeEditorSettingsStore : IEditorSettingsStore` (defaults for every member, `Update` raises `Changed`) from Task 6.
- **`EditorTestHost`** (`tests/Darkfoto.App.Tests/Editor/EditorTestHost.cs`, `internal sealed class : IAsyncDisposable`, namespace `Darkfoto.App.Tests.Editor`): a session over test doubles; Task 6 creates it, Task 8 adds `Workspace` and `AddWorkspace()`, Task 9 adds `OpenAsync(string path)` and `TempPath`.
- **The baseline note** (framework, `docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md`): Task 1 writes the counts and timings; Task 10 appends the after-phase ones.

## Assumptions (evidence)

- **Every editor reach into the shell from `Build` is enumerated** by a full read of `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` at `b4d588f2` (2026-10-06): `shell.Documents`, `shell.EditorSettings`, `shell.Preferences` (view, tool options, shortcuts, export defaults, and the changed event), `shell.Engine`, `shell.Clipboard`, `shell.DevelopPresets`, `window` (dialogs, `PerformLayout`, `FocusedControl`, the modal guard), `reportError`, `reportWarning`, `focusedControl`, `statusModel` (eleven message writes, the zoom and the document summary), `RefreshMenu` (nine feeders) and `built` (the welcome swap). Tasks 2 to 7 each route one family; Task 7's scan proves none is left.
- **Tests and GuiVerify read `ShellWindow` only through names it keeps.** `rg` over `tests` (2026-10-06) finds `Commands`, `Canvas`, `Shortcuts`, `Panels`, `Drop`, `Tools`, `StatusModel`, `Open`, `Menu`, `ColorModel`, `Rail`, `DevelopSessions`, `Welcome`, `ToolColors`, `Tabs`, `Status`, `Options`, `ShowWelcome`, `ShowDocument`, `QuickMask`, `ClipboardCommands`, `RecoveryPrompt`, `TitleAttachment`, `ColorPanelAttachment` and `StatusBarAttachment`, and nothing constructs a `ShellWindow` outside the builder. Every one survives Task 8, as a member or a forward.
- **No test or production code implements `IEditorSettingsStore` besides `PreferencesEditorSettingsStore`** (`rg IEditorSettingsStore`, 2026-10-06), so Task 4's new event touches one implementation.
- **`ShellWindow.Dispose` is safe to call twice** (`ShellWindowDisposalTests.DisposingTwiceIsHarmless`) because every handle is idempotent; Task 8 keeps the same calls, so the property holds without a guard.
- **The two Fill occupants are never visible together** today: `ShowDocument` hides the welcome view before showing the canvas. Task 7 keeps that by hiding the welcome view before the editor shows a document (spec §10.5); the extra hide happens earlier in the same synchronous handler, before any paint, and costs no extra layout because `Control.Visible`'s setter returns early on an unchanged value (framework `src/Darkraise.Win32UI/Controls/Control.cs:348-358`).
- **Construction before `window.Add` changes nothing.** Task 7 builds every editor control before the shell adds any of them; the shell then adds them in today's order (menu, tabs, options bar, status bar, panel pane, rail, left ruler, top ruler, welcome, canvas). Setting a control's `Visible` before it has a parent requests no layout, and the adds lay out the same tree. Two more consequences of the reorder are harmless for the same kind of reason: the menu is now built after every editor command is registered, and the editor's early availability refreshes fire before the menu exists; the final refresh at the end of `Build` binds and re-syncs every row (`src/Darkfoto.App/Shell/MenuBarRefresher.cs:51-89`).
- **One handler order changes, harmlessly:** after Task 7 the editor's settings listener subscribes to `PreferencesStore.Changed` (through the store, Task 4) before the Preferences dialog's pages do. The listener only posts work to the UI thread, so in the application the pages' synchronous updates and the posted work do not interact. Tests that build the window with `post: run => run()` run the shortcut reload inline, before the pages update; nothing they assert reads the two in an order.
- **WIC decodes PNG in the engine itself** (`src/Darkraise.Imaging/Formats/Wic/` in the framework), so Task 9's host opens its fixture without `Darkfoto.Engine.Native`.
- **The modder is unaffected:** no framework source changes in this phase, and the modder references only the framework; Task 10 confirms with `git -C C:/Repositories/Personal/darkraise-framework status --short -- src tests` showing nothing.
- **No task carries an `**Items:**` line (plan-lint's warning):** register row 2 spans phases 2a-1 to 2b and stays `open` (Task 10 updates its note), and what this phase leaves to step 3 is register row 31, recorded `deferred` while planning.
- **unverified — Tasks 7 and 8 verify it:** that the reordered `Build` and the moved constructor compile with the listed substitutions only. Task 7's scan and build, then Task 8's build, are the checks; a substitution the scan reveals that this plan does not list is a finding to report.
- **unverified — Task 10 verifies it:** that the tab-switch median and `develop.scrub` stay within spec §5.1's allowance.

## Task index

1. Cut the branch and record the baseline
2. Report editor status through EditorStatus
3. Scope the canvas focus return to its controls
4. Raise Changed from the editor settings store
5. Gather the image commands in a registrar
6. Add the editor host and session

---

### Task 1: Cut the branch and record the baseline

**Files:**
- Create: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md`

**Interfaces:**
- Consumes: nothing.
- Produces: the baseline note (Contracts).

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Cut the branch**

```bash
git -C C:/Repositories/Personal/darkfoto switch -c build/imaging-2a2 main
git -C C:/Repositories/Personal/darkfoto rev-parse --short HEAD
git -C C:/Repositories/Personal/darkraise-framework rev-parse --short HEAD
```

Expected: the switch reports the new branch; keep both commit ids for the note (`BASELINE` is darkfoto's).

- [ ] **Step 2: Build**

Run from `C:/Repositories/Personal/darkfoto`: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 1500 s).
Expected: `0 Error(s)`.

- [ ] **Step 3: Record the test counts per folder**

Run in PowerShell from `C:/Repositories/Personal/darkfoto` once per suite (`Darkfoto.App.Tests`, `Darkfoto.Engine.Native.Tests`, `Darkfoto.Verification.Tests`), with `$exe` the suite's executable from the Global Constraints and `$root` its assembly name:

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

Expected: one `<folder> <count>` line per folder. The App list should equal the 2a-1 checkpoint's (`(root) 19`, `Architecture 3`, `Canvas 225`, `Controls 35`, `Desktop 1`, `Develop 23`, `Diagnostics 30`, `Dialogs 222`, `Input 128`, `Mvvm 1`, `Panels 578`, `Ports 97`, `Preferences 81`, `Services 164`, `Shell 901`, `Spikes 15`, `Startup 14`, `Tools 431`, `Verification 10`); record what it prints either way.

- [ ] **Step 4: Run the tab-switch timing three times**

Run `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe tab-switch-timing` (timeout 300 s) three times, nothing else running.
Expected: each run passes and prints one `tab-switch median … ms` line. Keep the three lines.

- [ ] **Step 5: Run develop.scrub three times**

Run `tests/Darkfoto.Benchmarks/bin/Release/net10.0-windows/dfverify.exe bench develop.scrub develop.scrub.detail` (timeout 900 s) three times.
Expected: each prints a `develop.scrub` and a `develop.scrub.detail` line. Keep them.

- [ ] **Step 6: Write the note and commit it**

Create `C:/Repositories/Personal/darkraise-framework/docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md` holding, under one heading each: `BASELINE (darkfoto): <id>` and `Framework: <id>`; the three tab-switch lines; the three pairs of develop lines; the three per-folder count lists. Plain lists, no commentary. Then:

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record the 2a-2 baselines"
```

Run `dotnet build-server shutdown` and confirm no process this task started is running.

---

### Task 2: Report editor status through EditorStatus

**Files:**
- Create: `src/Darkfoto.App/Editor/EditorStatus.cs`
- Create: `tests/Darkfoto.App.Tests/Editor/EditorStatusTests.cs`
- Modify: `src/Darkfoto.App/Shell/StatusBarViewModel.cs` (remove the `DocumentStatus` record)
- Modify: `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (the status writes listed in Step 4)
- Modify: `tests/Darkfoto.App.Tests/Shell/StatusBarViewTests.cs`, `tests/Darkfoto.App.Tests/Shell/StatusBarViewModelTests.cs` (a `using` each, if the build asks)

**Interfaces:**
- Consumes: nothing.
- Produces: `DocumentStatus` and `EditorStatus` (Contracts); the builder local `editorStatus`.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkfoto.App.Tests/Editor/EditorStatusTests.cs`:

```csharp
using Darkfoto.App.Editor;
using Xunit;

namespace Darkfoto.App.Tests.Editor;

public sealed class EditorStatusTests
{
    [Fact]
    public void EveryWriteRaisesItsProperty_EvenWhenTheValueIsUnchanged()
    {
        var status = new EditorStatus();
        var raised = new List<string?>();
        status.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        status.Message = "Nothing to undo in Develop";
        status.Message = "Nothing to undo in Develop";
        status.ZoomPercent = 100;
        status.Document = null;

        Assert.Equal(
            [
                nameof(EditorStatus.Message),
                nameof(EditorStatus.Message),
                nameof(EditorStatus.ZoomPercent),
                nameof(EditorStatus.Document),
            ],
            raised
        );
    }

    [Fact]
    public void ANullMessageReadsAsEmpty()
    {
        var status = new EditorStatus { Message = "Saved" };

        status.Message = null!;

        Assert.Equal("", status.Message);
    }
}
```

- [ ] **Step 2: Run it to see it fail**

Run the darkfoto build.
Expected: FAIL to compile, `CS0246` naming `EditorStatus`.

- [ ] **Step 3: Write EditorStatus and move DocumentStatus**

Create `src/Darkfoto.App/Editor/EditorStatus.cs`:

```csharp
using Darkfoto.App.Mvvm;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkfoto.App.Editor;

public sealed record DocumentStatus(SizeI Size, ColorDepth Depth, ColorProfileId Profile);

/// <summary>
/// What the editor has to say on a host's status line: its message, the canvas zoom and the active
/// document's summary (editor spec §3.2, §10.7). Every write raises its property, even an unchanged one:
/// a host mirrors these writes in order into a line it also writes itself, so an editor message repeated
/// after one of the host's must still reach that line.
/// </summary>
public sealed class EditorStatus : ObservableObject
{
    private string _message = "";
    private double _zoomPercent = 100;
    private DocumentStatus? _document;

    public string Message
    {
        get => _message;
        set
        {
            _message = value ?? "";
            Raise();
        }
    }

    public double ZoomPercent
    {
        get => _zoomPercent;
        set
        {
            _zoomPercent = value;
            Raise();
        }
    }

    public DocumentStatus? Document
    {
        get => _document;
        set
        {
            _document = value;
            Raise();
        }
    }
}
```

In `src/Darkfoto.App/Shell/StatusBarViewModel.cs` delete the line `public sealed record DocumentStatus(SizeI Size, ColorDepth Depth, ColorProfileId Profile);` and the blank line after it. The file already has `using Darkfoto.App.Editor;`.

- [ ] **Step 4: Route the editor's status writes through it**

All edits are in `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`.

a. Directly after the statement `var statusModel = new StatusBarViewModel(` … `);` (it ends `percent => canvas.ZoomTo(percent / 100.0)` and `);`), insert:

```csharp
        // The editor's status channel, mirrored into the bar in the order it is written. The bar also
        // carries darkfoto's own messages (a drop's outcome), which write statusModel directly.
        var editorStatus = new EditorStatus();
        void OnEditorStatusChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(EditorStatus.Message):
                    statusModel.Message = editorStatus.Message;
                    break;
                case nameof(EditorStatus.ZoomPercent):
                    statusModel.SetZoomFromCanvas(editorStatus.ZoomPercent);
                    break;
                case nameof(EditorStatus.Document):
                    statusModel.Document = editorStatus.Document;
                    break;
            }
        }
        editorStatus.PropertyChanged += OnEditorStatusChanged;
```

b. Replace `statusModel.Message` with `editorStatus.Message` in exactly these ten places, each found by the text around it:
   1. the `InpaintRunner` construction: `message => postToUi(() => statusModel.Message = message)`
   2. inside `ShowFillDialogAsync`: `statusModel.Message = result.Failure?.Message ?? "The fill could not be applied.";`
   3. the `ToolManager` construction's report sink: `message => postToUi(() => statusModel.Message = message),` (the line after `),` that closes `new ToolContext(`)
   4. the `QuickMaskToggle` construction: `message => postToUi(() => statusModel.Message = message),`
   5. the `FreeTransformController` construction: `message => postToUi(() => statusModel.Message = message)`
   6. `reportUnavailable = id =>` … `postToUi(() => statusModel.Message = Unavailable.Message(id, ReasonUnavailable(id)));`
   7. `sayStatus = message => statusModel.Message = message;`
   8. the `SelectionCommandRegistrar` construction: `message => postToUi(() => statusModel.Message = message),`
   9. the `ClipboardCommandRegistrar` construction: `message => postToUi(() => statusModel.Message = message),`
   10. inside `canvas.RefusePointerDown = id =>`: `statusModel.Message = QuickMaskToggle.OtherToolRefused;`

   Leave `statusModel.Message` in the `DocumentCommandRegistrar` construction and in `drop.DropRouted += …`: both are darkfoto's own messages.

c. In `OnCanvasViewChanged`, replace `statusModel.SetZoomFromCanvas(workspace.View.Scale * 100.0);` with `editorStatus.ZoomPercent = workspace.View.Scale * 100.0;`.

d. In `OnActiveDocumentChanged`, replace
```csharp
            statusModel.SetZoomFromCanvas((incoming?.View.Scale ?? 1.0) * 100.0);
            statusModel.Document = incoming is null
```
with
```csharp
            editorStatus.ZoomPercent = (incoming?.View.Scale ?? 1.0) * 100.0;
            editorStatus.Document = incoming is null
```
(the rest of that statement is unchanged).

e. In `var statusBarAttachment = new Attachment(() =>`, add `editorStatus.PropertyChanged -= OnEditorStatusChanged;` as the first statement of the lambda.

f. Correct the two comments this makes untrue. In the comment block that ends directly above `var statusModel = new StatusBarViewModel(`, replace the paragraph that begins `` // `statusModel` itself is built here too `` (three lines, ending `once `status` exists.`) with:
```csharp
        // `editorStatus` is built just below, before it is otherwise needed, so the report sink can close
        // over it; `statusModel` mirrors it, and StatusBarView.Attach stays at its original spot below.
```
   and in the same block replace `` `statusModel` (below) exists early enough for the report sink to close over it. `` with `` `editorStatus` (below) exists early enough for the report sink to close over it. ``

g. Build. For each `CS0246` naming `DocumentStatus` in a test file, add `using Darkfoto.App.Editor;` to that file's usings.

- [ ] **Step 5: Run the tests**

Build, then run `--filter-class Darkfoto.App.Tests.Editor.EditorStatusTests` (expected `total: 2`, `failed: 0`) and the shell-touching suites (Global Constraints).
Expected: every run `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add src/Darkfoto.App/Editor/EditorStatus.cs tests/Darkfoto.App.Tests/Editor/EditorStatusTests.cs
git commit -m "refactor: report editor status through EditorStatus" -m "The editor's status messages, zoom and document summary go to an
EditorStatus the shell mirrors into its status bar (editor spec §10.7).
Every write raises, so a repeated editor message is never swallowed." -- src tests
```

---

### Task 3: Scope the canvas focus return to its controls

**Files:**
- Modify: `src/Darkfoto.App/Controls/CanvasFocus.cs` (whole file)
- Modify: `src/Darkfoto.App/Controls/ValueField.cs` (`ReturnFocus`)
- Modify: `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (the `CanvasFocus.Return` line, the status bar, `windowAttachment`)
- Create: `tests/Darkfoto.App.Tests/Controls/CanvasFocusTests.cs`
- Modify: `tests/Darkfoto.App.Tests/Controls/ValueFieldTests.cs` (two facts)

**Interfaces:**
- Consumes: nothing.
- Produces: `CanvasFocus.Register` and `ReturnFrom` (Contracts); the builder locals `editorFocusAttachment` and `statusFocus`.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkfoto.App.Tests/Controls/CanvasFocusTests.cs`:

```csharp
using Darkfoto.App.Controls;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkfoto.App.Tests.Controls;

public sealed class CanvasFocusTests
{
    [Fact]
    public void AFieldReturnsFocusThroughItsNearestRegisteredAncestor()
    {
        int outer = 0;
        int inner = 0;
        var outerPanel = new Panel();
        var innerPanel = new Panel();
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        outerPanel.Add(innerPanel);
        innerPanel.Add(field);
        using var outerScope = CanvasFocus.Register(outerPanel, () => outer++);
        using var innerScope = CanvasFocus.Register(innerPanel, () => inner++);

        field.SubmitForHostTest();

        Assert.Equal((0, 1), (outer, inner));
    }

    [Fact]
    public void AFieldOutsideEveryRegisteredScopeReturnsFocusNowhere()
    {
        int returned = 0;
        using var elsewhere = CanvasFocus.Register(new Panel(), () => returned++);
        var body = new Panel();
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        body.Add(field);

        field.SubmitForHostTest();

        Assert.Equal(0, returned);
    }

    [Fact]
    public void ADisposedRegistrationStopsReturningFocus()
    {
        int returned = 0;
        var panel = new Panel();
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        panel.Add(field);
        var scope = CanvasFocus.Register(panel, () => returned++);

        scope.Dispose();
        field.SubmitForHostTest();

        Assert.Equal(0, returned);
    }
}
```

In `tests/Darkfoto.App.Tests/Controls/ValueFieldTests.cs` replace the body of `EnterAndEscapeHandFocusBackToTheCanvas` (everything between its braces) with:

```csharp
        int returned = 0;
        var host = new Panel();
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        host.Add(field);
        using var scope = CanvasFocus.Register(host, () => returned++);

        field.SubmitForHostTest();
        field.CancelForHostTest();

        Assert.Equal(2, returned);
```

and the body of `AFieldInADialogKeepsFocusInTheDialog` with:

```csharp
        int returned = 0;
        var field = new ValueField(ValueFormat.Pixels) { Value = 48 };
        var body = new Panel();
        body.Add(field);
        var dialog = new ModalDialog { Content = body };
        // Registered on the dialog itself, so only the modal check can keep the focus where it is.
        using var scope = CanvasFocus.Register(dialog, () => returned++);

        field.SubmitForHostTest();
        field.CancelForHostTest();

        Assert.Equal(0, returned);
```

- [ ] **Step 2: Run them to see them fail**

Run the darkfoto build.
Expected: FAIL to compile, `CS0117` (`CanvasFocus` has no `Register`).

- [ ] **Step 3: Write the scoped focus return**

Replace the whole of `src/Darkfoto.App/Controls/CanvasFocus.cs` with:

```csharp
using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.App.Controls;

/// <summary>
/// Hands keyboard focus back to the canvas after a field commits, so tool letters, [ ] and Space keep
/// reaching it (v0.32, D73). Scoped by control rather than process-wide (editor spec §10.8): a workspace
/// registers the parts it owns and a host the controls it docks beside them, and a field returns focus
/// through its nearest registered ancestor, so two editors in one process never take each other's focus.
/// </summary>
public static class CanvasFocus
{
    private static readonly ConditionalWeakTable<Control, Action> Scopes = new();

    public static IDisposable Register(Control scope, Action returnFocus)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(returnFocus);
        Scopes.AddOrUpdate(scope, returnFocus);
        return new Registration(scope);
    }

    /// <summary>
    /// Inside a dialog the canvas sits behind a modal: focus stays in the dialog, so its Enter and Escape
    /// still reach it and tool letters cannot act on the document behind it.
    /// </summary>
    public static void ReturnFrom(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        for (Control? c = control.Parent; c is not null; c = c.Parent)
        {
            if (c is ModalDialog)
                return;
            if (Scopes.TryGetValue(c, out var returnFocus))
            {
                returnFocus();
                return;
            }
        }
    }

    private sealed class Registration(Control scope) : IDisposable
    {
        private Control? _scope = scope;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _scope, null) is { } registered)
                Scopes.Remove(registered);
        }
    }
}
```

In `src/Darkfoto.App/Controls/ValueField.cs` replace the comment and method

```csharp
    // Inside a dialog the canvas sits behind a modal: focus stays in the dialog, so its Enter and Escape
    // still reach it and tool letters cannot act on the document behind it.
    private void ReturnFocus()
    {
        for (Control? c = Parent; c is not null; c = c.Parent)
            if (c is ModalDialog)
                return;
        CanvasFocus.Return?.Invoke();
    }
```

with

```csharp
    private void ReturnFocus() => CanvasFocus.ReturnFrom(this);
```

- [ ] **Step 4: Register the shell's three scopes**

In `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`:

a. Delete the line `CanvasFocus.Return = canvas.TakeFocus;`.

b. Directly after the statement `var toolOptions = ToolOptionsBarView.Build(` … `);` (it ends with the `new DocumentViewSwitch(…)` argument and `);`), insert:

```csharp
        // The parts a field commits from. The status bar's zoom field registers below, once it exists.
        var toolOptionsFocus = CanvasFocus.Register(toolOptions.Root, canvas.TakeFocus);
        var paneFocus = CanvasFocus.Register(panels.Pane, canvas.TakeFocus);
        var editorFocusAttachment = new Attachment(() =>
        {
            toolOptionsFocus.Dispose();
            paneFocus.Dispose();
        });
```

c. Directly after `var status = new StatusBar();` insert `var statusFocus = CanvasFocus.Register(status, canvas.TakeFocus);`.

d. In `var windowAttachment = new Attachment(() =>`, add as the last two statements of the lambda:

```csharp
            editorFocusAttachment.Dispose();
            statusFocus.Dispose();
```

- [ ] **Step 5: Run the tests**

Build, then run `--filter-class Darkfoto.App.Tests.Controls.CanvasFocusTests` (expected `total: 3`), `--filter-class Darkfoto.App.Tests.Controls.ValueFieldTests`, `--filter-namespace Darkfoto.App.Tests.Controls`, and the shell-touching suites.
Expected: every run `failed: 0`. Then `rg -n "CanvasFocus\.Return" src tests` prints nothing.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add tests/Darkfoto.App.Tests/Controls/CanvasFocusTests.cs
git commit -m "refactor: scope the canvas focus return" -m "A field returns focus through its nearest registered ancestor instead of
a process-wide delegate (editor spec §10.8). The shell registers the
options bar, the panel pane and the status bar." -- src tests
```

---
### Task 4: Raise Changed from the editor settings store

**Files:**
- Modify: `src/Darkfoto.App/Editor/EditorSettings.cs` (`IEditorSettingsStore`)
- Modify: `src/Darkfoto.App/Services/PreferencesEditorSettingsStore.cs`
- Modify: `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (every editor read and write of `shell.Preferences`, and the settings listener)
- Modify: `tests/Darkfoto.App.Tests/Services/PreferencesEditorSettingsStoreTests.cs` (one fact)

**Interfaces:**
- Consumes: nothing.
- Produces: `IEditorSettingsStore.Changed` (Contracts); the builder's settings listener `OnEditorSettingsChanged`.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Append to `PreferencesEditorSettingsStoreTests` (inside the class, after the last fact):

```csharp
    [Fact]
    public void Changed_FollowsEveryWrite_UntilItsLastHandlerIsRemoved()
    {
        var store = new PreferencesEditorSettingsStore(_preferences);
        int changes = 0;
        void OnChanged(object? sender, EventArgs e) => changes++;

        store.Changed += OnChanged;
        // A write the host makes on its own, past the store, still reaches the editor.
        _preferences.Update(s => s with { View = s.View with { GridVisible = !s.View.GridVisible } });
        store.Update(s => s with { View = s.View with { GridVisible = !s.View.GridVisible } });
        store.Changed -= OnChanged;
        store.Update(s => s with { View = s.View with { GridVisible = !s.View.GridVisible } });

        Assert.Equal(2, changes);
    }
```

- [ ] **Step 2: Run it to see it fail**

Run the darkfoto build.
Expected: FAIL to compile, `CS1061` (`PreferencesEditorSettingsStore` has no `Changed`).

- [ ] **Step 3: Add the event**

In `src/Darkfoto.App/Editor/EditorSettings.cs` replace the interface with:

```csharp
/// <summary>Where the editor's settings live. The host owns the file; the editor only projects into it.</summary>
public interface IEditorSettingsStore
{
    EditorSettings Current { get; }

    void Update(Func<EditorSettings, EditorSettings> mutate);

    /// <summary>
    /// Raised after any write to the host's settings, the editor's members or not, on the thread that wrote.
    /// A handler compares what it applied last against <see cref="Current"/> and marshals to the UI thread
    /// itself.
    /// </summary>
    event EventHandler? Changed;
}
```

In `src/Darkfoto.App/Services/PreferencesEditorSettingsStore.cs` add, after the `Update` method:

```csharp
    private EventHandler? _changed;

    /// <summary>
    /// Forwards <see cref="PreferencesStore.Changed"/>, subscribed only while something listens: the store
    /// outlives every window, so a forwarder left on it would keep a closed window's listener reachable.
    /// </summary>
    public event EventHandler? Changed
    {
        add
        {
            if (value is null)
                return;
            if (_changed is null)
                preferences.Changed += OnPreferencesChanged;
            _changed += value;
        }
        remove
        {
            if (value is null || _changed is null)
                return;
            _changed -= value;
            if (_changed is null)
                preferences.Changed -= OnPreferencesChanged;
        }
    }

    private void OnPreferencesChanged(object? sender, SettingsChangedEventArgs e) =>
        _changed?.Invoke(this, EventArgs.Empty);
```

- [ ] **Step 4: Read the editor's settings through the store in Build**

In `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`:

a. Replace every occurrence of `shell.Preferences.Current.` with `shell.EditorSettings.Current.` and every occurrence of `shell.Preferences.Update(` with `shell.EditorSettings.Update(`. (`EditorSettings` has the same `View`, `ToolOptions`, `Shortcuts` and `ExportDefaults` members, so the lambdas need no other change.)

b. Rename the settings listener and change its signature: `void OnPreferencesChanged(object? sender, SettingsChangedEventArgs e)` → `void OnEditorSettingsChanged(object? sender, EventArgs e)`. Its body is already correct after step a.

c. `shell.Preferences.Changed += OnPreferencesChanged;` → `shell.EditorSettings.Changed += OnEditorSettingsChanged;`, and inside `windowAttachment`, `shell.Preferences.Changed -= OnPreferencesChanged;` → `shell.EditorSettings.Changed -= OnEditorSettingsChanged;`.

d. Check: `rg -n "shell\.Preferences" src/Darkfoto.App/Shell/ShellWindowBuilder.cs` prints only the argument `shell.Preferences,` of `new PreferencesCommandRegistrar(` and two comment lines (`seeded from shell.Preferences.Current ONCE` and `resolved shell.Preferences against`).

- [ ] **Step 5: Run the tests**

Build, then run `--filter-class Darkfoto.App.Tests.Services.PreferencesEditorSettingsStoreTests` (expected `total: 3`), `--filter-namespace Darkfoto.App.Tests.Services`, `--filter-namespace Darkfoto.App.Tests.Preferences`, and the shell-touching suites.
Expected: every run `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git commit -m "refactor: read editor settings through the store" -m "IEditorSettingsStore raises Changed, forwarded from PreferencesStore while
something listens, and the window builder reads and writes the view,
tool options, shortcuts and export defaults through the store." -- src tests
```

---

### Task 5: Gather the image commands in a registrar

**Files:**
- Create: `src/Darkfoto.App/Editor/ImageCommandRegistrar.cs`
- Create: `tests/Darkfoto.App.Tests/Fakes/FakeEditorDocuments.cs`
- Create: `tests/Darkfoto.App.Tests/Editor/ImageCommandRegistrarTests.cs`
- Modify: `src/Darkfoto.App/Shell/DocumentCommandRegistrar.cs` (Canvas Size leaves)
- Modify: `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (the Image menu's registrations leave; the registrar is attached)
- Modify: `tests/Darkfoto.App.Tests/Shell/DocumentCommandTests.cs` (the harness attaches the registrar; one comment)

**Interfaces:**
- Consumes: `EditorStatus` (Task 2: the builder local `editorStatus`).
- Produces: `ImageCommandRegistrar` and `FakeEditorDocuments` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the test double and the failing tests**

Create `tests/Darkfoto.App.Tests/Fakes/FakeEditorDocuments.cs`:

```csharp
using System.Collections.ObjectModel;
using Darkfoto.App.Canvas;
using Darkfoto.App.Editor;

namespace Darkfoto.App.Tests.Fakes;

/// <summary>An <see cref="IEditorDocuments"/> a test drives directly: no tab strip, no registry.</summary>
public sealed class FakeEditorDocuments : IEditorDocuments
{
    private readonly ObservableCollection<DocumentWorkspace> _workspaces = [];

    public FakeEditorDocuments() => Workspaces = new(_workspaces);

    public ReadOnlyObservableCollection<DocumentWorkspace> Workspaces { get; }

    public DocumentWorkspace? Active { get; private set; }

    public event EventHandler? ActiveChanged;

    /// <summary>Adds the document and makes it active, as a host's open does.</summary>
    public void Add(DocumentWorkspace workspace)
    {
        _workspaces.Add(workspace);
        SetActive(workspace);
    }

    public void SetActive(DocumentWorkspace? workspace)
    {
        Active = workspace;
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }
}
```

Create `tests/Darkfoto.App.Tests/Editor/ImageCommandRegistrarTests.cs`:

```csharp
using Darkfoto.App.Editor;
using Darkfoto.App.Input;
using Darkfoto.App.Tests.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkfoto.App.Tests.Editor;

public sealed class ImageCommandRegistrarTests
{
    [Fact]
    public void AttachRegistersEveryClaimedId_AndDetachReleasesThem()
    {
        using var window = new Window();
        var dispatcher = new CommandDispatcher();
        var registrar = new ImageCommandRegistrar(
            dispatcher,
            new FakeEditorDocuments(),
            () => window,
            _ => { },
            _ => { }
        );

        registrar.Attach();
        foreach (var id in ImageCommandRegistrar.Registered)
            Assert.True(dispatcher.IsRegistered(id), $"{id} is claimed but nothing holds it");

        registrar.Detach();
        foreach (var id in ImageCommandRegistrar.Registered)
            Assert.False(dispatcher.IsRegistered(id), $"{id} is still held after Detach");
    }

    [Fact]
    public void EveryImageCommandGreysWithNoPictureOpen()
    {
        using var window = new Window();
        var dispatcher = new CommandDispatcher();
        new ImageCommandRegistrar(
            dispatcher,
            new FakeEditorDocuments(),
            () => window,
            _ => { },
            _ => { }
        ).Attach();

        foreach (var id in ImageCommandRegistrar.Registered)
            Assert.False(dispatcher.CanExecute(id), $"{id} is offered with no picture open");
    }
}
```

- [ ] **Step 2: Run them to see them fail**

Run the darkfoto build.
Expected: FAIL to compile, `CS0246` naming `ImageCommandRegistrar`.

- [ ] **Step 3: Write the registrar**

Create `src/Darkfoto.App/Editor/ImageCommandRegistrar.cs`. The bodies are the window builder's and `DocumentCommandRegistrar`'s, moved with their comments; `shell.Documents` became `documents`, `window` became `dialogHost()`, and Canvas Size's `registry` became `documents`.

```csharp
using Darkfoto.App.Dialogs;
using Darkfoto.App.Input;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.App.Editor;

/// <summary>
/// The Image menu's commands: Image Size, Canvas Size, Crop, Reveal All, and the canvas rotations and flips
/// (doc 08). Each acts on the active document's edit port and needs no canvas, which is why the session
/// rather than a workspace owns them (editor spec §10.10).
/// </summary>
/// <param name="reportError">Image Size's failures, which open the Error dialog.</param>
/// <param name="report">Canvas Size's refusals, which go to the status line.</param>
public sealed class ImageCommandRegistrar(
    CommandDispatcher dispatcher,
    IEditorDocuments documents,
    Func<ContainerControl> dialogHost,
    Action<string> reportError,
    Action<string> report
)
{
    /// <summary>
    /// Every id this type brings to life. The test that walks it is what turns "we meant to register
    /// these" into "these are registered".
    /// </summary>
    public static readonly CommandId[] Registered =
    [
        CommandId.ImageSize,
        CommandId.Crop,
        CommandId.RevealAll,
        CommandId.RotateCanvas90Cw,
        CommandId.RotateCanvas90Ccw,
        CommandId.RotateCanvas180,
        CommandId.RotateCanvasArbitrary,
        CommandId.FlipCanvasHorizontal,
        CommandId.FlipCanvasVertical,
        CommandId.CanvasSize,
    ];

    public void Attach()
    {
        Bind(
            CommandId.ImageSize,
            () => ShowImageSizeDialogAsync(CancellationToken.None),
            HasActiveDocument
        );
        Bind(
            CommandId.Crop,
            CropToSelectionAsync,
            () =>
                documents.Active is { } workspace
                && workspace.Surface.Selection.SelectionBounds is not null
        );
        Bind(CommandId.RevealAll, RevealAllAsync, HasActiveDocument);
        Bind(
            CommandId.RotateCanvas90Cw,
            () => RotateCanvasAsync(RotationKind.Cw90),
            HasActiveDocument
        );
        Bind(
            CommandId.RotateCanvas90Ccw,
            () => RotateCanvasAsync(RotationKind.Ccw90),
            HasActiveDocument
        );
        Bind(
            CommandId.RotateCanvas180,
            () => RotateCanvasAsync(RotationKind.Half),
            HasActiveDocument
        );
        Bind(
            CommandId.RotateCanvasArbitrary,
            () => ShowRotateArbitraryDialogAsync(CancellationToken.None),
            HasActiveDocument
        );
        Bind(
            CommandId.FlipCanvasHorizontal,
            () => FlipCanvasAsync(FlipAxis.Horizontal),
            HasActiveDocument
        );
        Bind(
            CommandId.FlipCanvasVertical,
            () => FlipCanvasAsync(FlipAxis.Vertical),
            HasActiveDocument
        );
        // Greyed rather than reported, matching Image ▸ Image Size… directly above it in the same menu.
        // Greying is right for a state the person can already see and reporting is right for one they
        // cannot: "no picture is open" is self-evident from the window, which is why Edit ▸ Paste greys
        // on an empty clipboard while Cut and Copy report — nobody can see what the clipboard holds.
        Bind(CommandId.CanvasSize, ShowCanvasSizeAsync, HasActiveDocument);
    }

    public void Detach()
    {
        foreach (var id in Registered)
            dispatcher.Unregister(id);
    }

    /// <summary>
    /// Guarded the way every registrar guards its registrations: <see cref="CommandDispatcher.Register"/>
    /// throws on a duplicate id, and a half-attached registrar would leave the ids it reached routing here
    /// while the rest stayed dead.
    /// </summary>
    private void Bind(CommandId id, Func<Task> handler, Func<bool> canExecute)
    {
        if (dispatcher.IsRegistered(id))
            return;
        dispatcher.Register(id, handler, canExecute);
    }

    private bool HasActiveDocument() => documents.Active is not null;

    // Image ▸ Image Size… (doc 08 §Image Size & resamplers). Reads the active document's CURRENT
    // pixel size and PPI at the moment the command runs, never at Build time, for the same reason
    // Export As… does — the active document changes across the window's lifetime. On OK,
    // ImageSizeDialog.ApplyAsync executes EVERY command ImageSizeViewModel.BuildCommands() returns,
    // in order: running only the first of a combined pixel-and-PPI edit's two commands would
    // silently discard the resolution change (this task's own review finding).
    private async Task ShowImageSizeDialogAsync(CancellationToken ct)
    {
        if (documents.Active is not { } workspace)
            return;

        var surface = workspace.Surface;
        var vm = new ImageSizeViewModel(
            surface.CanvasSize.Width,
            surface.CanvasSize.Height,
            surface.Ppi
        );
        await ImageSizeDialog
            .ShowAsync(dialogHost(), vm, surface.Edit, reportError, ct)
            .ConfigureAwait(true);
    }

    // Image ▸ Reveal All, Rotate Canvas (90 CW/CCW/180/Arbitrary), Flip Canvas (Horizontal/Vertical)
    // (doc 08 §Rotate & flip; §Crop tool for Reveal All). Six of the seven are one exact engine
    // command against the active document's edit port, no dialog involved — Rotate Canvas Arbitrary…
    // is the one that needs a value from the person, so it alone opens RotateArbitraryDialog first.
    private Task RotateCanvasAsync(RotationKind kind) =>
        documents.Active is { } workspace
            ? workspace.Surface.Edit.ExecuteAsync(new RotateCanvasCommand(kind))
            : Task.CompletedTask;

    private Task FlipCanvasAsync(FlipAxis axis) =>
        documents.Active is { } workspace
            ? workspace.Surface.Edit.ExecuteAsync(new FlipCanvasCommand(axis))
            : Task.CompletedTask;

    private Task RevealAllAsync() =>
        documents.Active is { } workspace
            ? workspace.Surface.Edit.ExecuteAsync(new RevealAllCommand())
            : Task.CompletedTask;

    // A cancelled prompt, or a zero-degree angle, issues no command — the same "no empty history
    // entry" rule ImageSizeDialog's own ApplyAsync follows for a no-op edit.
    private async Task ShowRotateArbitraryDialogAsync(CancellationToken ct)
    {
        if (documents.Active is not { } workspace)
            return;

        double? degrees = await RotateArbitraryDialog.AskAsync(dialogHost(), ct).ConfigureAwait(true);
        if (degrees is not { } value || value == 0)
            return;

        await workspace
            .Surface.Edit.ExecuteAsync(new RotateCanvasCommand(RotationKind.Arbitrary, value), ct)
            .ConfigureAwait(true);
    }

    // Image ▸ Crop (FR-XFRM-01), bound in the menu since v0.4 and registered by nothing until
    // v0.13. Its Photoshop meaning, and its position directly above Reveal All — which is its
    // inverse — fix the semantics: crop the CANVAS to the current selection's bounds. That is also
    // why it needs a selection rather than a document: with nothing selected there is no rectangle
    // to crop to, and cropping to the whole canvas would be a no-op that spends a history entry and
    // reads as a bug.
    //
    // deletePixelsOutside is false, matching FR-XFRM-01's non-destructive clause ("canvas bounds
    // change; pixels outside retained"), so a later Reveal All can put back exactly what this took.
    private Task CropToSelectionAsync() =>
        documents.Active is { } workspace
        && workspace.Surface.Selection.SelectionBounds is { } bounds
            ? workspace.Surface.Edit.ExecuteAsync(
                new CropCommand(
                    new RectD(bounds.X, bounds.Y, bounds.Width, bounds.Height),
                    straightenDegrees: 0,
                    deletePixelsOutside: false,
                    ResampleFilter.Bicubic
                )
            )
            : Task.CompletedTask;

    private async Task ShowCanvasSizeAsync()
    {
        // Silent, not reported: the predicate on the registration is the authority, so a person reaching
        // this with nothing open is not possible through the menu. Mirrors ShowImageSizeDialogAsync above,
        // which keeps the same guard behind the same predicate.
        if (documents.Active is not { } workspace)
            return;

        var surface = workspace.Surface;
        var vm = new CanvasSizeViewModel(surface.CanvasSize.Width, surface.CanvasSize.Height);
        await CanvasSizeDialog
            .ShowAsync(dialogHost(), vm, surface.Edit, report, CancellationToken.None)
            .ConfigureAwait(true);
    }
}
```

If the build reports a missing type, add the `using` that the builder's own list (`src/Darkfoto.App/Shell/ShellWindowBuilder.cs`, lines 3-33) has for it; never add a `Darkfoto.App.Shell`, `.Services` or `.Shell.Dialogs` using.

- [ ] **Step 4: Take the commands out of the builder and Canvas Size out of DocumentCommandRegistrar**

In `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`:

a. Delete, with the comment block directly above each: the local functions `ShowImageSizeDialogAsync`, `RotateCanvasAsync`, `FlipCanvasAsync`, `RevealAllAsync`, `ShowRotateArbitraryDialogAsync` and `CropToSelectionAsync`, and the nine `commands.Register(` statements for `CommandId.ImageSize`, `Crop`, `RevealAll`, `RotateCanvas90Cw`, `RotateCanvas90Ccw`, `RotateCanvas180`, `RotateCanvasArbitrary`, `FlipCanvasHorizontal` and `FlipCanvasVertical` (`ImageSize`'s sits directly after `ShowImageSizeDialogAsync`). Keep the line `bool HasActiveDocument() => shell.Documents.Active is not null;` (Edit ▸ Fill's predicate uses it), and replace the comment block above it (it begins `// Image ▸ Reveal All, Rotate Canvas`) with `        // Edit ▸ Fill's predicate asks this; the Image menu's commands live in ImageCommandRegistrar.`

b. Directly after `documentCommands.Attach();` insert:

```csharp
        // The Image menu's commands act on the active document and need no canvas (editor spec §10.10).
        var imageCommands = new ImageCommandRegistrar(
            commands,
            shell.Documents,
            () => window,
            reportError,
            message => postToUi(() => editorStatus.Message = message)
        );
        imageCommands.Attach();
```

   and in the comment above `var documentCommands = new DocumentCommandRegistrar(` delete the sentence `Task 6 appends CanvasSize to this same registrar.` (the comment's last line ends `it was constructed only in tests until now.`).

In `src/Darkfoto.App/Shell/DocumentCommandRegistrar.cs`:

c. `public static readonly CommandId[] Registered = [CommandId.NewDocument, CommandId.CanvasSize];` → `public static readonly CommandId[] Registered = [CommandId.NewDocument];`

d. In `Attach()`, delete the comment block that begins `// Greyed rather than reported, matching Image ▸ Image Size…` and the statement `Bind(CommandId.CanvasSize, ShowCanvasSizeAsync, () => registry.Active is not null);`.

e. Delete the method `ShowCanvasSizeAsync` with its body.

f. In the class's doc comment, both sentences below wrap across `///` lines; edit them as lines. Replace the two lines

```csharp
/// the shell was built, with nothing behind them: creating a document, and resizing the canvas of one
/// already open.
```

   with `/// the shell was built, with nothing behind them: creating a document.`; replace the two lines

```csharp
/// New… was bound in <c>MenuBarBuilder</c>, and Image ▸ Canvas Size… was bound the same way with nothing
/// behind either, while nothing anywhere called <see cref="CommandDispatcher.Register"/> for them — the
```

   with

```csharp
/// New… was bound in <c>MenuBarBuilder</c> with nothing behind either, while nothing anywhere called
/// <see cref="CommandDispatcher.Register"/> for them — the
```

   (csharpier re-wraps the paragraph afterwards); and delete the whole `<para>` … `</para>` block that begins `<b><see cref="CommandId.CanvasSize"/> shares this type's <see cref="Registered"/> array</b>`.

In `tests/Darkfoto.App.Tests/Shell/DocumentCommandTests.cs`:

g. In `NewRegistrar`, directly after the `new DocumentCommandRegistrar(` … `).Attach();` statement, add:

```csharp
        new ImageCommandRegistrar(dispatcher, registry, () => window, reported.Add, reported.Add).Attach();
```

   and add `using Darkfoto.App.Editor;` to the file if it is not there.

h. Replace the doc comment of `EveryChordBoundToADocumentCommandResolvesToARegisteredId` (the `/// <summary>` block directly above its `[Fact]`) with:

```csharp
    /// <summary>
    /// Walks an explicit list rather than <see cref="DocumentCommandRegistrar.Registered"/>: not every id
    /// a registrar claims carries a chord, so the chord walk names the ones that do.
    /// </summary>
```

- [ ] **Step 5: Run the tests**

Build, then run `--filter-class Darkfoto.App.Tests.Editor.ImageCommandRegistrarTests` (expected `total: 2`), `--filter-class Darkfoto.App.Tests.Shell.DocumentCommandTests`, and the shell-touching suites.
Expected: every run `failed: 0`.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add src/Darkfoto.App/Editor/ImageCommandRegistrar.cs tests/Darkfoto.App.Tests/Fakes/FakeEditorDocuments.cs tests/Darkfoto.App.Tests/Editor/ImageCommandRegistrarTests.cs
git commit -m "refactor: gather the image commands in a registrar" -m "Image Size, Canvas Size, Crop, Reveal All and the canvas rotations and
flips register through ImageCommandRegistrar (editor spec §10.10).
DocumentCommandRegistrar keeps New Document, the shell's own command." -- src tests
```

---

### Task 6: Add the editor host and session

**Files:**
- Create: `src/Darkfoto.App/Editor/EditorHost.cs`
- Create: `src/Darkfoto.App/Editor/ImageEditorSession.cs`
- Create: `tests/Darkfoto.App.Tests/Fakes/FakeEditorSettingsStore.cs`
- Create: `tests/Darkfoto.App.Tests/Editor/EditorTestHost.cs`
- Create: `tests/Darkfoto.App.Tests/Editor/ImageEditorSessionTests.cs`
- Modify: `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (the session takes the dispatcher, tracker, status, colours, image commands and Export As)

**Interfaces:**
- Consumes: `EditorStatus` (Task 2), `IEditorSettingsStore.Changed` (Task 4), `ImageCommandRegistrar` and `FakeEditorDocuments` (Task 5).
- Produces: `EditorHost`, `EditorSessionOptions`, `ImageEditorSession`, `FakeEditorSettingsStore`, `EditorTestHost` (Contracts); the builder locals `host` and `session`.

**Implementer:** dr-superpowers:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the test doubles and the failing tests**

Create `tests/Darkfoto.App.Tests/Fakes/FakeEditorSettingsStore.cs`:

```csharp
using System.Collections.Immutable;
using Darkfoto.App.Editor;

namespace Darkfoto.App.Tests.Fakes;

/// <summary>An <see cref="IEditorSettingsStore"/> held in memory, starting from every default.</summary>
public sealed class FakeEditorSettingsStore : IEditorSettingsStore
{
    public EditorSettings Current { get; private set; } =
        new(
            new ToolOptionsSettings(),
            new ViewSettings(),
            new PanelLayoutSettings(),
            new ExportDefaultsSettings(),
            ImmutableDictionary<string, string?>.Empty
        );

    public event EventHandler? Changed;

    public void Update(Func<EditorSettings, EditorSettings> mutate)
    {
        Current = mutate(Current);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
```

Create `tests/Darkfoto.App.Tests/Editor/EditorTestHost.cs`:

```csharp
using Darkfoto.App.Editor;
using Darkfoto.App.Tests.Fakes;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.App.Tests.Editor;

/// <summary>
/// An editor session over test doubles alone — no shell, no composition, no realized window — the shape a
/// second application's host takes (editor spec §5.2). Nothing here may name a darkfoto shell type.
/// </summary>
internal sealed class EditorTestHost : IAsyncDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("darkfoto-editor-host-");

    public EditorTestHost()
    {
        Engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var host = new EditorHost
        {
            Documents = Documents,
            Settings = Settings,
            ReportError = Errors.Add,
            ReportWarning = Warnings.Add,
            PickExportPath = (_, _, _) => Task.FromResult<string?>(null),
            DialogHost = () => Window,
            PerformLayout = () => { },
            FocusedControl = () => Focused,
            IsModalOpen = () => ModalOpen,
            Post = action => action(),
        };
        Session = ImageEditorSession.Create(
            Engine,
            host,
            new EditorSessionOptions
            {
                Clipboard = new ClipboardService(
                    new FakeClipboardTransport(),
                    new FakeClipboardPort()
                ),
                DevelopPresets = new DevelopPresetStore(
                    Path.Combine(_dir.FullName, "Presets", "Develop")
                ),
            }
        );
    }

    public EngineRuntime Engine { get; }

    public Window Window { get; } = new();

    public FakeEditorDocuments Documents { get; } = new();

    public FakeEditorSettingsStore Settings { get; } = new();

    public List<string> Errors { get; } = [];

    public List<string> Warnings { get; } = [];

    /// <summary>What the host reports as focused; a test sets a TextBox here to type.</summary>
    public Control? Focused { get; set; }

    public bool ModalOpen { get; set; }

    public ImageEditorSession Session { get; }

    public async ValueTask DisposeAsync()
    {
        Session.Dispose();
        await Engine.DisposeAsync();
        Window.Dispose();
        try
        {
            _dir.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
```

Create `tests/Darkfoto.App.Tests/Editor/ImageEditorSessionTests.cs`:

```csharp
using Darkfoto.App.Input;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkfoto.App.Tests.Editor;

public sealed class ImageEditorSessionTests
{
    [Fact]
    public async Task AFaultingCommandIsReportedThroughTheHost()
    {
        await using var h = new EditorTestHost();
        h.Session.Commands.Register(
            CommandId.Exit,
            () => Task.FromException(new InvalidOperationException("boom"))
        );

        await h.Session.Commands.InvokeAsync(CommandId.Exit);

        Assert.Equal(["Couldn't finish Exit: boom"], h.Errors);
    }

    [Fact]
    public async Task DisposingReleasesTheColorWiring()
    {
        await using var h = new EditorTestHost();
        var red = new ColorRgba(200, 10, 10, 255);
        var blue = new ColorRgba(10, 10, 200, 255);

        h.Session.ToolColors.Foreground = red;
        Assert.Equal(red, h.Session.ColorModel.Foreground.Rgba);

        h.Session.Dispose();
        h.Session.ToolColors.Foreground = blue;

        Assert.Equal(red, h.Session.ColorModel.Foreground.Rgba);
    }
}
```

- [ ] **Step 2: Run them to see them fail**

Run the darkfoto build.
Expected: FAIL to compile, `CS0246` naming `EditorHost`.

- [ ] **Step 3: Write the host record**

Create `src/Darkfoto.App/Editor/EditorHost.cs`:

```csharp
using Darkraise.Imaging.Develop;
using Darkraise.Win32UI.Controls;

namespace Darkfoto.App.Editor;

/// <summary>
/// What an application gives the editor (editor spec §3.2, §10.3): its documents, its settings, how to
/// report, where dialogs open, and the window services the editor's keys and layout need. Every member is
/// required, so a host cannot forget one and inherit a silent default.
/// </summary>
public sealed record EditorHost
{
    /// <summary>The open documents and which is active; the host owns both.</summary>
    public required IEditorDocuments Documents { get; init; }

    public required IEditorSettingsStore Settings { get; init; }

    /// <summary>A failure the person must read.</summary>
    public required Action<string> ReportError { get; init; }

    /// <summary>An operation that succeeded with something to say about it (doc 00's warnings-not-errors).</summary>
    public required Action<string> ReportWarning { get; init; }

    /// <summary>
    /// Export As's save picker, given the suggested file name and the chosen format's filter. Null cancels.
    /// </summary>
    public required Func<string?, string, CancellationToken, Task<string?>> PickExportPath { get; init; }

    /// <summary>The container the editor's dialogs open over.</summary>
    public required Func<ContainerControl> DialogHost { get; init; }

    /// <summary>Re-arranges the window the workspace's parts are docked in, after one changed size or visibility.</summary>
    public required Action PerformLayout { get; init; }

    /// <summary>The control with keyboard focus, which decides whether a bare-letter chord is typing.</summary>
    public required Func<Control?> FocusedControl { get; init; }

    /// <summary>Whether a modal dialog is open, so a refused chord pressed over one says nothing (D75).</summary>
    public required Func<bool> IsModalOpen { get; init; }

    /// <summary>The UI-thread marshaller.</summary>
    public required Action<Action> Post { get; init; }
}

/// <summary>Services the host owns and the session uses (editor spec §10.4).</summary>
public sealed record EditorSessionOptions
{
    /// <summary>Cut, Copy and Paste, over the host's clipboard owner window.</summary>
    public required ClipboardService Clipboard { get; init; }

    /// <summary>The develop preset folder, already seeded by the host.</summary>
    public required DevelopPresetStore DevelopPresets { get; init; }
}
```

- [ ] **Step 4: Write the session**

Create `src/Darkfoto.App/Editor/ImageEditorSession.cs`. The comments inside are the window builder's, moved with the code they describe.

```csharp
using System.ComponentModel;
using System.IO;
using Darkfoto.App.Canvas;
using Darkfoto.App.Dialogs;
using Darkfoto.App.Input;
using Darkfoto.App.Panels;
using Darkfoto.App.Tools;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;

namespace Darkfoto.App.Editor;

/// <summary>
/// The editor's application-wide half (editor spec D-ED1, §10.2): the dispatcher every editor and host
/// command registers on, the operation tracker a host's progress cell reads, the status the host mirrors,
/// the tool colours and the Color panel's model, and the commands that act on the active document without
/// a canvas.
/// </summary>
public sealed class ImageEditorSession : IDisposable
{
    private readonly ImageCommandRegistrar _imageCommands;

    private ImageEditorSession(EngineRuntime engine, EditorHost host, EditorSessionOptions options)
    {
        Engine = engine;
        Host = host;
        Clipboard = options.Clipboard;
        DevelopPresets = options.DevelopPresets;

        // Hoisted above every engine call site that reports progress: opening, saving and exporting
        // join pasting and filling in the status bar's one progress cell (v0.32, B1). Each is begun
        // short, so it shows only when it runs past the tracker's reveal delay.
        Operations = new OperationTracker(TimeProvider.System);

        // Without an onError, CommandDispatcher.InvokeAsync catches a faulting handler and DISCARDS it
        // (the shortcut path throws the returned Task away), so a command that fails reports nothing at
        // all: the person presses the key and gets silence, which reads as "it worked". Refusals a
        // handler can predict are still reported by that handler, on the status bar; this is the
        // backstop for the ones it cannot, and it uses the same Error dialog as every other unexpected
        // failure in this window.
        Commands = new CommandDispatcher(
            (id, ex) => host.ReportError($"Couldn't finish {id}: {ex.Message}"),
            id => ReportUnavailable?.Invoke(id)
        );

        _imageCommands = new ImageCommandRegistrar(
            Commands,
            host.Documents,
            host.DialogHost,
            host.ReportError,
            message => host.Post(() => Status.Message = message)
        );
        _imageCommands.Attach();

        // FR-UI-17. The Color panel and the tools it feeds are kept in step in both directions: a
        // colour chosen in the panel is what the brush paints, and an eyedropper sample shows up in
        // the panel. ColorPanelViewModel.SyncFrom is silent by design — it never re-raises
        // ColorsChanged — so the tool-rail-to-panel direction alone cannot loop; the per-property
        // check below only guards against redundant round-trips on the other direction.
        ToolColors.PropertyChanged += OnToolColorsChanged;
        ColorModel.ColorsChanged += OnColorPanelColorsChanged;

        Commands.Register(
            CommandId.SwapColors,
            () =>
            {
                ColorModel.Swap();
                return Task.CompletedTask;
            }
        );
        Commands.Register(
            CommandId.ResetColors,
            () =>
            {
                ColorModel.ResetToDefaults();
                return Task.CompletedTask;
            }
        );
    }

    public static ImageEditorSession Create(
        EngineRuntime engine,
        EditorHost host,
        EditorSessionOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(options);
        return new ImageEditorSession(engine, host, options);
    }

    public EngineRuntime Engine { get; }

    public EditorHost Host { get; }

    /// <summary>One dispatcher for the editor's commands and the host's (editor spec §9.2).</summary>
    public CommandDispatcher Commands { get; }

    public OperationTracker Operations { get; }

    public EditorStatus Status { get; } = new();

    public ToolColorState ToolColors { get; } = new();

    public ColorPanelViewModel ColorModel { get; } = new();

    public ClipboardService Clipboard { get; }

    public DevelopPresetStore DevelopPresets { get; }

    /// <summary>
    /// How a command that cannot run says why (v0.32, D75). Set by the workspace, which knows the reasons;
    /// until then a refusal says nothing.
    /// </summary>
    internal Action<CommandId>? ReportUnavailable { get; set; }

    /// <summary>
    /// File ▸ Export As… over the active document. Builds a fresh ExportAsViewModel at the moment the command
    /// runs, never at construction — the active document can (and normally does) change between the two.
    /// initialColorMode/initialMetadata are seeded from the host's settings ONCE, when the view-model is
    /// built, per ExportAsViewModel's own remarks: seeding on every preference change instead would let an
    /// edit made on the Preferences ▸ Export page rewrite the choice on an export dialog a person already
    /// has open.
    /// </summary>
    public async Task ShowExportDialogAsync(CancellationToken ct = default)
    {
        if (Host.Documents.Active is not { } workspace)
            return;

        var surface = workspace.Surface;
        long canvasPixels = surface.CanvasSize.Width * (long)surface.CanvasSize.Height;
        var exportDefaults = Host.Settings.Current.ExportDefaults;
        var vm = new ExportAsViewModel(
            surface.Export,
            canvasPixels,
            initialColorMode: exportDefaults.ColorMode,
            initialMetadata: exportDefaults.Metadata,
            // A fresh store per dialog open, same as the view-model itself: ExportPresetStore's own
            // remarks say constructing one never touches the filesystem, so this costs nothing when
            // Export As is never opened, and Load()/Save() both go through the one export-presets.json
            // path the application name gives its default constructor argument, which is what makes a
            // saved preset survive an app restart.
            presetStore: new ExportPresetStore()
        );

        // The document's own base name, not ExportAsDialog's placeholder "export" (its own
        // DefaultFileName remarks) — exporting photo.jpg should suggest photo.png, not export.png.
        // The extension and filter both come from vm.SelectedOption at the moment the picker actually
        // opens, which tracks whatever format the person has chosen in the dialog by then, not the
        // format the dialog started with.
        string baseName = ExportBaseName(workspace);
        Task<string?> PickExportPath(string? _, CancellationToken pickCt) =>
            Host.PickExportPath(
                Path.ChangeExtension(baseName, vm.SelectedOption.Extension),
                ExportFilterFor(vm.SelectedOption),
                pickCt
            );

        await ExportAsDialog
            .ShowAsync(Host.DialogHost(), vm, PickExportPath, Host.ReportError, Operations, ct)
            .ConfigureAwait(true);
    }

    /// <summary>Releases the image commands and the colour wiring. Safe to call twice.</summary>
    public void Dispose()
    {
        _imageCommands.Detach();
        ToolColors.PropertyChanged -= OnToolColorsChanged;
        ColorModel.ColorsChanged -= OnColorPanelColorsChanged;
    }

    // Compared PER PROPERTY, not as a joint pair: Foreground and Background below are written
    // as two separate statements, each raising its own PropertyChanged synchronously, so a
    // joint "both must already match" check would see the just-written property paired with
    // the other one still holding its pre-write value — a false mismatch that pushes that
    // stale value into the panel until the second write corrects it a moment later.
    private void OnToolColorsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (
            e.PropertyName == nameof(ToolColorState.Foreground)
            && ColorModel.Foreground.Rgba == ToolColors.Foreground
        )
            return;
        if (
            e.PropertyName == nameof(ToolColorState.Background)
            && ColorModel.Background.Rgba == ToolColors.Background
        )
            return;
        ColorModel.SyncFrom(ToolColors.Foreground, ToolColors.Background);
    }

    private void OnColorPanelColorsChanged(ColorRgba foreground, ColorRgba background)
    {
        if (ToolColors.Foreground != foreground)
            ToolColors.Foreground = foreground;
        if (ToolColors.Background != background)
            ToolColors.Background = background;
    }

    /// <summary>
    /// The name Export As… suggests for <paramref name="workspace"/>, before the chosen format's
    /// extension is appended: the file name it was opened from, or its display title (already
    /// "Untitled-N" for a document with no path) when it has none.
    /// </summary>
    private static string ExportBaseName(DocumentWorkspace workspace) =>
        Path.GetFileNameWithoutExtension(workspace.FilePath ?? workspace.DisplayTitle);

    /// <summary>
    /// The Export As… picker's filter, built from the format the person chose rather than reused from
    /// Save's own .dfp-only <c>SaveFilter</c> — Export reaches the flat formats, and a browser filtered to
    /// <c>*.dfp</c> would hide every one of them from view and mislabel the picker as a project save.
    /// </summary>
    private static string ExportFilterFor(ExportFormatOption option) =>
        $"{option.Label} (*{option.Extension})|*{option.Extension}";
}
```

- [ ] **Step 5: Build the window on the session**

All edits are in `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`, in this order.

a. Move the comment block that begins `// File ▸ Save, Save As… and Export As… — same layer as Open and CloseDocument just above: a`, together with the two declarations that follow it (`Func<string?, CancellationToken, Task<string?>> effectivePickSavePath =` … and `Func<string?, string, CancellationToken, Task<string?>> effectivePickExportPath =` … `pickExportPath ?? ((_, _, _) => Task.FromResult<string?>(null));`), to directly after the statement `var titleAttachment = new Attachment(() =>` … `);`. In the moved comment replace `same layer as Open and CloseDocument just above:` with `same layer as Open and CloseDocument below:`. Then insert directly after the two moved declarations:

```csharp

        // The editor's view of this window (editor spec §10.3).
        var host = new EditorHost
        {
            Documents = shell.Documents,
            Settings = shell.EditorSettings,
            ReportError = reportError,
            ReportWarning = reportWarning ?? reportError,
            PickExportPath = effectivePickExportPath,
            DialogHost = () => window,
            PerformLayout = window.PerformLayout,
            FocusedControl = focusedControl ?? (() => window.FocusedControl),
            // D75: a disabled chord pressed over a dialog says nothing behind it.
            IsModalOpen = () => window.Children.OfType<ModalDialog>().Any(d => d.IsOpen),
            Post = postToUi,
        };
        var session = ImageEditorSession.Create(
            shell.Engine,
            host,
            new EditorSessionOptions
            {
                Clipboard = shell.Clipboard,
                DevelopPresets = shell.DevelopPresets,
            }
        );
        var operations = session.Operations;
        var commands = session.Commands;
```

b. Delete the three comment lines that begin `// Hoisted above every engine call site that reports progress:` and the statement `var operations = new OperationTracker(TimeProvider.System);` (both now in the session).

c. Delete the comment block that begins `// Without an onError, CommandDispatcher.InvokeAsync catches a faulting handler` (seven lines, through `// Assigned once the status bar exists, below; a refusal before then has nowhere to be said.`), the statement `Action<CommandId>? reportUnavailable = null;` and the statement `var commands = new CommandDispatcher(` … `);`.

d. Delete the local function `ShowExportDialogAsync` with the comment block directly above it (it begins `// Export As… builds a fresh ExportAsViewModel from the ACTIVE document`).

e. In `new SaveCoordinator(`, replace `showExportDialog ?? ShowExportDialogAsync,` with `showExportDialog ?? session.ShowExportDialogAsync,`.

f. Delete Task 5's comment `// The Image menu's commands act on the active document and need no canvas (editor spec §10.10).` and its two statements (`var imageCommands = new ImageCommandRegistrar(` … `);` and `imageCommands.Attach();`).

g. Replace `var editorStatus = new EditorStatus();` with `var editorStatus = session.Status;`.

h. Replace the three comment lines that begin `// Hoisted rather than constructed inline: the Color panel wiring just below` and the statement `var toolColors = new ToolColorState();` with:

```csharp
        // The session's, shared by the Color panel and every tool.
        var toolColors = session.ToolColors;
```

i. Replace the two comment lines that begin `` // Declared before `tools` so the settle-point closure above can capture it; `` and the statement `ColorPanelViewModel? colorModel = null;` with `var colorModel = session.ColorModel;`.

j. In the `new ToolManager(` arguments, replace `() => postToUi(() => colorModel!.CommitRecent()),` with `() => postToUi(() => colorModel.CommitRecent()),`, and in the comment directly above it delete the sentence `` `colorModel` is declared below and captured by the closure, which only ever runs after a real stroke. `` (it spans the comment's last two lines; the comment then ends at `exists to prevent.`).

k. Replace `reportUnavailable = id =>` with `session.ReportUnavailable = id =>`, and in the `new ShortcutManager(` arguments replace `id => reportUnavailable?.Invoke(id),` with `id => session.ReportUnavailable?.Invoke(id),`.

l. Delete everything from the comment line `// FR-UI-17. The Color panel and the tools it feeds are kept in step in both directions: a` through the `CommandId.ResetColors` registration's closing `);` (the comment, `colorModel = new ColorPanelViewModel();`, the comment beginning `// Compared PER PROPERTY`, both handlers, both subscriptions and both registrations). Keep the next statement, `var colorPanelAttachment = ColorPanelView.Attach(panels.ColorHost, colorModel);`, and replace the statement after it, `var colorWiringAttachment = new Attachment(() =>` … `});`, with:

```csharp
        // Disposing the session releases the colour wiring and the image commands it holds.
        var colorWiringAttachment = new Attachment(session.Dispose);
```

m. Delete the private static methods `ExportBaseName` and `ExportFilterFor` with their doc comments (now in the session).

n. Build. If a `CS0128` or `CS0136` names `operations` or `commands`, a declaration from steps b or c was left behind: delete it.

- [ ] **Step 6: Run the tests**

Run `--filter-class Darkfoto.App.Tests.Editor.ImageEditorSessionTests` (expected `total: 2`), `--filter-class Darkfoto.App.Tests.Shell.ColorPanelWiringTests`, `--filter-class Darkfoto.App.Tests.Shell.SaveCoordinatorTests`, and the shell-touching suites.
Expected: every run `failed: 0`.

- [ ] **Step 7: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add src/Darkfoto.App/Editor/EditorHost.cs src/Darkfoto.App/Editor/ImageEditorSession.cs tests/Darkfoto.App.Tests/Fakes/FakeEditorSettingsStore.cs tests/Darkfoto.App.Tests/Editor/EditorTestHost.cs tests/Darkfoto.App.Tests/Editor/ImageEditorSessionTests.cs
git commit -m "feat: add the editor host and session" -m "ImageEditorSession owns the dispatcher, the operation tracker, the
editor status, the tool colours and the image and Export As commands;
EditorHost carries what darkfoto's window gives it (editor spec §10)." -- src tests
```

---

