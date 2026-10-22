# Imaging Phase 2a-2 — Phase 2a-2b, the Workspace Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Gather the editor's half of ShellWindowBuilder.Build into one block and move it verbatim into ImageEditorWorkspace, with ShellWindow forwarding every member it had, without changing anything the application does.

**Architecture:** Phase 2a-2 of step 2 (editor spec §3.6, as amended by §9 and §10). Five small tasks first give the editor its own channels inside the builder: a status object the shell mirrors, focus returns scoped to controls, a settings-changed event on the editor's settings store, an image-command registrar, and the session with its host record. Task 7 then reorders `Build` so every editor statement sits in one marked block that names nothing of the shell's, proved by a scan, and Task 8 cuts that block verbatim into the workspace's constructor. `ShellWindow` keeps every member name, forwarding the editor's to the session and workspace, so the app, GuiVerify and the 31 full-shell test files compile unchanged. Task 9 proves the host contract with a host built only from test doubles.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Win32UI, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT, csharpier 1.2.6 (width 100 in darkfoto), PowerShell 7.

**Spec:** `docs/superpowers/specs/2026-10-06-imaging-editor-design.md` (decisions D-ED1 to D-ED10; §9 and §10 govern where they differ from §3). Read §1.2, §1.3, §3.2, §9 and §10 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — Task 2 is heavy (total 5) and is delegated; Task 1 is self-implemented (total 4).

**Program:** docs/superpowers/specs/2026-10-06-imaging-editor-design.md — sub-project 2 of 3 — next: Imaging 2a-2c, the host proof and checkpoint (docs/superpowers/plans/2026-10-06-imaging-2a2c-host-proof.md)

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

> Task numbers in the Global Constraints, Contracts and Assumptions are phase 2a-2's original numbering: Tasks 1-6 are 2a-2a's, Tasks 7-8 are 2a-2b's Tasks 1-2, and Tasks 9-10 are 2a-2c's Tasks 1-2. In the task bodies, a task of another plan is named with its plan, e.g. "2a-2a Task 6".

## Task index

1. Gather the editor's half of Build into one block
2. Move the editor block into ImageEditorWorkspace

---

### Task 1: Gather the editor's half of Build into one block

**Files:**
- Modify: `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (`Build` only)

**Interfaces:**
- Consumes: `EditorStatus` (2a-2a Task 2), `CanvasFocus` (2a-2a Task 3), `IEditorSettingsStore.Changed` (2a-2a Task 4), `EditorHost` and `ImageEditorSession` (2a-2a Task 6).
- Produces: the editor block and its exports (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 2 = 4

This task only moves statements inside `Build` and rewrites the few lines listed. Statements are identified by their first line, quoted exactly as the file has it after 2a-2a Tasks 2 to 6; "through" includes the named last line. Build after the task, not between moves: the method does not compile until the order is complete. `git diff --color-moved=dimmed-zebra` shows moved lines dimmed, which is how to review the result.

- [ ] **Step 1: Record the starting text**

```bash
cd C:/Repositories/Personal/darkfoto
git show HEAD:src/Darkfoto.App/Shell/ShellWindowBuilder.cs | sed 's/^[[:space:]]*//' | sort > "$TEMP/2a2-build-before.txt"
```

- [ ] **Step 2: Lay out the method in the new order**

`Build`'s body, top to bottom, becomes the following. Everything not named in a rewrite stays byte for byte.

**Before the block** (unchanged, already first): the `postToUi` statement and its comment; the title mirror through `var titleAttachment = new Attachment(() =>` … `);`; the Save/Export picker comment and its two declarations; `var host = new EditorHost` … `};`; `var session = ImageEditorSession.Create(` … `);`; `var operations = session.Operations;`; `var commands = session.Commands;`.

Then a line holding `        // <editor-block>`, then the editor block in this order:

E1. `var canvas = new CanvasControl();`, followed by the line `var editorStatus = session.Status;` (moved from below `statusModel`'s construction; delete it there).

E2. The two comment lines beginning `// Assigned once the Free Transform controller exists further down;` and `FreeTransformController? liveTransform = null;`.

E3. The four zoom registrations: `commands.Register(` for `CommandId.ZoomFit` through the `CommandId.ZoomOut` registration's `);`.

E4. From `// Forward-declared for the same reason layersModel below is, and assigned at the one point the` through `commands.Register(CommandId.RedoAlt, RedoAsync, CanRedo);`, with the comment line `// Assigned once the status bar exists, below, for Undo's message inside Develop.` replaced by `// Assigned below with the other status writers, for Undo's message inside Develop.`

E5. From `// The Layer menu and its chords (FR-UI-05).` through `LayersPanelViewModel? layersModel = null;`.

E6. The two comment lines beginning `// FR-SEL-08's toggle, forward-declared for the same reason:` and `QuickMaskToggle? quickMaskToggle = null;`. In that comment replace `RefreshMenu reads it, and RefreshMenu is` with `RefreshAvailability reads it, and RefreshAvailability is`. Directly after the declaration add:

```csharp

        // Raised wherever a command's availability, a menu label or a checkmark may have moved; the host
        // re-reads them through the dispatcher, CommandLabel and IsChecked.
        Action? availabilityChanged = null;
        void RefreshAvailability()
        {
            availabilityChanged?.Invoke();
            quickMaskToggle?.NotifyChanged();
        }
```

E7. From `bool HasLayerSelection() => layersModel is { } m && m.SelectedIds.Count > 0;` through the `CommandId.ToggleLayerMaskLinked` registration's `);` (layer commands, layer transforms, the adjustment coordinator, the mask commands).

E8. From `// Space is previewed at the window because key-down runs before focus routing,` through the `CommandId.TemporaryPan` registration's `);`.

E9. From `// Constructed here, ahead of the menu, because the Window menu's panel toggles read this region's` through the `CommandId.TogglePanelAdjustments` registration's `);`.

E10. From `// Persisting the width is PULL, not push:` through `var panelLayoutAttachment = new Attachment(() =>` … `});`.

E11. The comment line `// Edit ▸ Fill's predicate asks this; the Image menu's commands live in ImageCommandRegistrar.` and `bool HasActiveDocument() => shell.Documents.Active is not null;`.

E12. From `// The session's, shared by the Color panel and every tool.` through `bool lastSampleAllLayers = false;`, without the statement `shell.Documents.BeforeClose = w => inpaints.CancelAndWaitAsync(w.Surface.Id);` (it goes to H17).

E13. From `// Edit ▸ Fill… (FR-SEL-01).` through the `CommandId.Fill` registration's `);`.

E14. `var colorModel = session.ColorModel;`, then two paragraphs moved out of the comment block above `var statusModel = new StatusBarViewModel(`: the paragraph beginning `` // `layersModel` is read through the closure rather than captured `` and the paragraph beginning `// The report sink is POSTED rather than written inline.`, joined by a `//` line, then `var tools = new ToolManager(` through `tools.Attach();`.

E15. From `// FR-SEL-08's Q (v0.34 D95):` through `clipboardCommands.Attach();` (quick mask, free transform, `BeginTransform`, `ReasonUnavailable`, the selection and clipboard registrars).

E16. From `// What turns a Develop view switch into a develop SESSION (spec §3.4).` through `developCommands.Attach();`.

E17. `var colorPanelAttachment = ColorPanelView.Attach(panels.ColorHost, colorModel);`

E18. From `// FR-UI-04. Hydrated before the options bar below binds to it,` through `var activeToolAttachment = new Attachment(() => tools.ActiveChanged -= OnActiveToolChanged);`.

E19. From `// The font catalogue is built lazily by the port itself,` through the statement `var toolOptions = ToolOptionsBarView.Build(` … `);`, then from `// The parts a field commits from.` through `var editorFocusAttachment = new Attachment(() =>` … `});`, then the comment beginning `// The write half of FR-UI-04, mirroring panelLayoutAttachment below:` and `var toolOptionsAttachment = new Attachment(() =>` … `});`. The two statements `dock.SetDockPosition(toolOptions.Root, DockPosition.Top);` and `window.Add(toolOptions.Root);` go to H9.

E20. The comment beginning `// First feeder: a gesture — pan, zoom, fit — on the canvas.`, `void OnCanvasViewChanged(object? sender, EventArgs e)` with its body, and `canvas.ViewChanged += OnCanvasViewChanged;`, followed by the new line:

```csharp
        var zoomFeedAttachment = new Attachment(() => canvas.ViewChanged -= OnCanvasViewChanged);
```

E21. `var rail = ToolRailView.Build(tools, quickMask);` and `rail.Root.Width = ToolRailView.RailWidthPx;`. Their comment block (it begins `// The tool rail (FR-TOOL-01).`) goes to H14 with the dock and add.

E22. From `// The rulers (FR-UI-09), docked as SIBLINGS of the canvas rather than as a container around it.` through `rulerLeft.Visible = rulerTop.Visible;`, without these, which go to the host half: `dock.SetDockPosition(rulerTop, DockPosition.Top);` and `dock.SetDockPosition(rulerLeft, DockPosition.Left);` (to H15); the eight comment lines from `// Both Fill occupants are added once, here;` through `// and the catch-all safety net for whatever OpenRouter does not convert to an outcome value.` (to H16; the comment lines that follow them, from `// What each ruler measures, resolved PER PAINT`, stay); the two paragraphs of the rulers' opening comment that describe docking order, from the `//` line before `// Siblings give the right geometry anyway,` through `// third control to fill a gap neither claimed.` (to H15); and the three comment lines beginning `// Added here, before the Fill occupants below,` with `window.Add(rulerLeft);` and `window.Add(rulerTop);` (to H15).

E23. `canvas.Visible = false;` (moved from after `window.Add(canvas);`).

E24. The four comment lines beginning ``// Until v0.12 this was `() => false`,`` and the shortcut manager, rewritten so the text-input predicate is a named local:

```csharp
        var isTextInputFocused = TextInputFocus.PredicateFor(
            host.FocusedControl,
            // The canvas half. Eighteen of the twenty-six letters are rail chords, so
            // without this the type tool could not type most of the alphabet: the chord
            // would fire AND the character would be swallowed with it.
            () => tools.ActiveToolConsumesTypedCharacters
        );
        var shortcuts = new ShortcutManager(
            commands,
            isTextInputFocused,
```

followed by the remaining arguments as they are (the `// FR-UI-11's read site.` comment and its argument, the `// Spec §4.4's read site,` comment and its argument, `id => session.ReportUnavailable?.Invoke(id),`), with the last argument and its comment replaced by `host.IsModalOpen` and `);`. Delete `window.PreviewKeyDown += shortcuts.Process;` (it goes to H22) and `router = shortcuts;`.

E25. From `// A rebind takes effect NOW rather than at the next launch.` through `shell.EditorSettings.Changed += OnEditorSettingsChanged;`, followed by the new line:

```csharp
        var settingsAttachment = new Attachment(() => host.Settings.Changed -= OnEditorSettingsChanged);
```

E26. From `// Doc 12: changing the active document is a workspace lifecycle operation, not a view swap.` through the closing brace of `void OnHistoryChangedForMenu(HistorySnapshot snapshot)`. In the first comment block delete the paragraph from `` // `built` is captured rather than passed `` through `Declared far above (alongside OnSavedAsync, Task 14), not here.`, and the `//` line before it.

E27. `void OnActiveDocumentChanged(object? sender, EventArgs e)` with its body, rewritten as:
   - its first two lines `void OnActiveDocumentChanged(object? sender, EventArgs e)`, `{` and `var incoming = shell.Documents.Active;` become `void ShowActiveDocument(DocumentWorkspace? incoming)` and `{`;
   - the four lines `if (incoming is null)` / `built!.ShowWelcome();` / `else` / `built!.ShowDocument();` become `canvas.Visible = incoming is not null;`;
   - everything else in the body is unchanged apart from the substitutions of Step 3.

   Then the new statement:

```csharp
        var menuHistoryAttachment = new Attachment(() =>
        {
            if (menuHistory is not null)
                menuHistory.Changed -= OnHistoryChangedForMenu;
        });
```

E28. From `// Reads layersViewAttachment/layersModel through the closure rather than a value captured now:` through `var propertiesPanelAttachment = new Attachment(() =>` … `});`.

E29. The new local functions:

```csharp

        // What the host's menu shows beside a row, read when it builds and on every refresh: a panel row is
        // checked only while its panel is on screen, and Quick Mask while it is on.
        bool IsChecked(CommandId id) =>
            id switch
            {
                CommandId.TogglePanelLayers => IsPanelShowing(panels.LayersGroup),
                CommandId.TogglePanelHistory => IsPanelShowing(panels.HistoryGroup),
                CommandId.TogglePanelColor => IsPanelShowing(panels.ColorGroup),
                CommandId.TogglePanelProperties => IsPanelShowing(panels.PropertiesGroup),
                CommandId.TogglePanelAdjustments => IsPanelShowing(panels.AdjustmentsGroup),
                CommandId.ToolQuickMask => quickMask.IsOn,
                _ => false,
            };

        // The two Layer ▸ Layer Mask rows whose label follows the first selected layer's mask; null for
        // every row whose label never changes.
        string? CommandLabel(CommandId id) =>
            id switch
            {
                CommandId.ToggleLayerMaskEnabled => FirstSelectedMaskRow() is { MaskEnabled: true }
                    ? "Disable Layer Mask"
                    : "Enable Layer Mask",
                CommandId.ToggleLayerMaskLinked => FirstSelectedMaskRow() is { MaskLinked: true }
                    ? "Unlink"
                    : "Link",
                _ => null,
            };
```

Then a line holding `        // </editor-block>`, then the host half in this order:

H1. `var open = new OpenCoordinator(shell.OpenRouter, pickFile, reportError, operations);`, then from `commands.Register(` for `CommandId.Open` through the `CommandId.CloseDocument` registration's `);` (with the comment between them).

H2. From `// Task 14: the holder this window hands back is what lets a save reach the recovery` through `Task OnSavedAsync(DocumentId documentId, CancellationToken ct) =>` … `: Task.CompletedTask;`.

H3. `var saveCoordinator = new SaveCoordinator(` through `saveCoordinator.Attach();`.

H4. From `// Every way out of the application asks about every dirty picture BEFORE the window goes,` through the `CommandId.Exit` registration's `);`.

H5. From `// ShortcutBinding is a value type, so the miss has to be modelled explicitly:` through the `CommandId.OpenLogFolder` registration's `);`.

H6. The comment beginning `// Sampled on every call rather than captured once:` and `MenuContext CurrentMenuContext() =>`, rewritten to read the editor:

```csharp
        MenuContext CurrentMenuContext() =>
            new(
                PanelToggles:
                [
                    new PanelToggle(
                        "Layers",
                        CommandId.TogglePanelLayers,
                        IsChecked(CommandId.TogglePanelLayers)
                    ),
                    new PanelToggle(
                        "History",
                        CommandId.TogglePanelHistory,
                        IsChecked(CommandId.TogglePanelHistory)
                    ),
                    new PanelToggle(
                        "Color",
                        CommandId.TogglePanelColor,
                        IsChecked(CommandId.TogglePanelColor)
                    ),
                    new PanelToggle(
                        "Properties",
                        CommandId.TogglePanelProperties,
                        IsChecked(CommandId.TogglePanelProperties)
                    ),
                    new PanelToggle(
                        "Adjustments",
                        CommandId.TogglePanelAdjustments,
                        IsChecked(CommandId.TogglePanelAdjustments)
                    ),
                ],
                ShortcutText: ShortcutTextFor,
                LogFolderPath: logFolderPath,
                QuickMaskOn: IsChecked(CommandId.ToolQuickMask)
            );
```

H7. The three declarations `MenuBarRefresher? menuRefresher = null;`, `MenuItem? toggleMaskEnabledItem = null;` and `MenuItem? toggleMaskLinkedItem = null;` (moved from E5's neighbourhood), with their six-line comment (it begins `// Forward-declared for the same reason layersModel is: RunMaskOpAsync below`) replaced by:

```csharp
        // Declared ahead of the menu because RefreshMenu and RefreshMaskMenuRows, below, read them; each
        // is assigned once its control exists.
```

   Then from `var menu = MenuBarView.Build(` through the closing brace of `void RefreshMenu()`, with these rewrites: in `RefreshMaskMenuRows` delete `var row = FirstSelectedMaskRow();` and write the two `Text` assignments as `toggleMaskEnabledItem.Text = CommandLabel(CommandId.ToggleLayerMaskEnabled)!;` and `toggleMaskLinkedItem.Text = CommandLabel(CommandId.ToggleLayerMaskLinked)!;`; in `RefreshMenu` delete `quickMaskToggle?.NotifyChanged();`; and append to the comment above `RefreshMenu` the sentence `` The editor reaches it through `availabilityChanged`, set just below. `` Then the new statement `availabilityChanged = RefreshMenu;`.

H8. From `// The dock position is registered before each control is added:` through `var tabStripAttachment = TabStripView.Attach(tabs, shell.Shell.TabStrip, reportError);`.

H9. The first paragraph of the comment block above `var statusModel = new StatusBarViewModel(` (it begins `// FR-TOOL-01/FR-UI-04, and the options bar with it (Task 11).`), without its last sentence (from `` `tools` needs nothing that is not already in scope: `` to the paragraph's end) and with ``So `tools` and the options bar are built and added here,`` replaced by `So the options bar is added here,`, then `dock.SetDockPosition(toolOptions.Root, DockPosition.Top);` and `window.Add(toolOptions.Root);`.

H10. `var statusModel = new StatusBarViewModel(` … `);` (the rest of its old comment block is deleted: the paragraph beginning `` // `editorStatus` is built just below `` and the paragraph beginning `// Hoisted into a local rather than constructed inline,`), then the two comment lines beginning `// The editor's status channel, mirrored into the bar` with `void OnEditorStatusChanged(` … `}` and `editorStatus.PropertyChanged += OnEditorStatusChanged;`.

H11. `var status = new StatusBar();`, `var statusFocus = CanvasFocus.Register(status, canvas.TakeFocus);`, `dock.SetDockPosition(status, DockPosition.Bottom);`, `window.Add(status);`.

H12. The comment beginning `// Added before the two Fill children so Right takes its extent off the sides` with `dock.SetDockPosition(panels.Pane, DockPosition.Right);` and `window.Add(panels.Pane);`.

H13. `var cellAttachment = StatusBarView.Attach(status, statusModel);` with its comment replaced by:

```csharp
        // The bar's cells follow statusModel; the editor feeds its zoom and document summary through
        // editorStatus, which statusModel mirrors.
```

   then the comment beginning `// Bundles the cell mirror above with this subscription:` and `var statusBarAttachment = new Attachment(() =>` with its body rewritten as:

```csharp
        var statusBarAttachment = new Attachment(() =>
        {
            editorStatus.PropertyChanged -= OnEditorStatusChanged;
            zoomFeedAttachment.Dispose();
            cellAttachment.Dispose();
        });
```

H14. The rail's comment block (from E21) with `dock.SetDockPosition(rail.Root, DockPosition.Left);` and `window.Add(rail.Root);`.

H15. The two docking paragraphs moved from E22, with their leading `//` line replaced by `// The rulers are docked as siblings of the canvas (see their construction in the editor).`, then `dock.SetDockPosition(rulerTop, DockPosition.Top);`, `dock.SetDockPosition(rulerLeft, DockPosition.Left);`, then the three comment lines beginning `// Added here, before the Fill occupants below,` with `window.Add(rulerLeft);` and `window.Add(rulerTop);`.

H16. The eight comment lines beginning `// Both Fill occupants are added once, here;` (from E22), then `var welcomeModel = new WelcomeViewModel(shell.Recents, commands, open.ExecutePathAsync);` through `window.Add(canvas);`.

H17. The new lines:

```csharp
        // A close waits for the document's running content-aware fill or spot heal to release its pinned
        // revision.
        shell.Documents.BeforeClose = w => inpaints.CancelAndWaitAsync(w.Surface.Id);
```

H18. From `// File ▸ New… and Ctrl+N (FR-UI-10),` through `documentCommands.Attach();`.

H19. From `// Edit ▸ Preferences… and Ctrl+K (FR-UI-12).` through `preferencesCommands.Attach();`, with these rewrites: delete the five comment lines beginning `// Assigned further down, where the router is built,` and the statement `ShortcutManager? router = null;`; `effectiveShortcuts: () => router?.Effective ?? (IReadOnlyList<EffectiveShortcut>)[],` becomes `effectiveShortcuts: () => shortcuts.Effective,`; `var suspension = router?.SuspendForCapture();` becomes `var suspension = shortcuts.SuspendForCapture();`; `suspension?.Dispose();` becomes `suspension.Dispose();`.

H20. The comment `// Disposing the session releases the colour wiring and the image commands it holds.` and `var colorWiringAttachment = new Attachment(session.Dispose);`.

H21. From `// FR-INT-04 / D42. The state machine is the only entry point a real drop takes:` through `window.EnableFileDrop(drop.StateMachine);`.

H22. `window.PreviewKeyDown += shortcuts.Process;`

H23. From `// ALL THREE of the shell's registrations on the framework window, undone together.` through `var windowAttachment = new Attachment(() =>` … `});`, with `shell.EditorSettings.Changed -= OnEditorSettingsChanged;` replaced by `settingsAttachment.Dispose();`.

H24. The new handler, subscription and handle (replacing the old `shell.Documents.ActiveChanged += OnActiveDocumentChanged;` and `var activeDocumentAttachment` statements, which are deleted):

```csharp

        // darkfoto's half of a document switch (editor spec §10.5). The welcome view and the canvas share
        // the Fill slot, so the welcome view goes before the editor shows a document and comes back after
        // it shows none: the two are never visible together.
        void OnActiveDocumentChanged(object? sender, EventArgs e)
        {
            var incoming = shell.Documents.Active;
            if (ReferenceEquals(shown, incoming))
                return;
            if (incoming is not null)
                welcome.Visible = false;
            ShowActiveDocument(incoming);
            if (incoming is null)
                welcome.Visible = true;
        }

        shell.Documents.ActiveChanged += OnActiveDocumentChanged;
        var activeDocumentAttachment = new Attachment(() =>
        {
            shell.Documents.ActiveChanged -= OnActiveDocumentChanged;
            menuHistoryAttachment.Dispose();
        });
```

H25. `built = new ShellWindow(` … `);` unchanged, its two comment-led statements after it unchanged, except the last `RefreshMenu();` becomes `RefreshAvailability();`, then `return built;`.

- [ ] **Step 3: Apply the substitutions inside the editor block**

Inside the editor block only, on code lines (not comments):

| Replace | With |
|---|---|
| `shell.Documents` | `host.Documents` |
| `shell.EditorSettings` | `host.Settings` |
| `shell.Engine` | `session.Engine` |
| `shell.Clipboard` | `session.Clipboard` |
| `shell.DevelopPresets` | `session.DevelopPresets` |
| `reportWarning ?? reportError` | `host.ReportWarning` |
| `reportError` (what remains) | `host.ReportError` |
| `window.PerformLayout()` | `host.PerformLayout()` |
| `FillDialog.AskAsync(window,` and `GradientEditorDialog.EditAsync(window,` (the first argument) | `host.DialogHost()` as that argument |
| `RefreshMenu()` and `+= RefreshMenu` | `RefreshAvailability()` and `+= RefreshAvailability` |

- [ ] **Step 4: Scan the block**

```bash
cd C:/Repositories/Personal/darkfoto
awk '/\/\/ <editor-block>/{f=1;next} /\/\/ <\/editor-block>/{f=0} f' src/Darkfoto.App/Shell/ShellWindowBuilder.cs \
  | grep -v '^[[:space:]]*//' \
  | grep -nE '\bshell\.|\bwindow\b|\breportError\b|\breportWarning\b|\bfocusedControl\b|\bstatusModel\b|\bmenuRefresher\b|\bdock\.|\bbuilt\b|\bRefreshMenu\b|\brouter\b|\bwelcome\b|\btabs\b|\bopen\.|\bstatus\.'
```

Expected: no output. A hit on a trailing `// …` comment is acceptable only if the comment is true; a hit on code is a missed substitution: fix it and rerun.

- [ ] **Step 5: Build, format and compare**

Build (expected `0 Error(s)`), then:

```bash
csharpier format src/Darkfoto.App/Shell/ShellWindowBuilder.cs
sed 's/^[[:space:]]*//' src/Darkfoto.App/Shell/ShellWindowBuilder.cs | sort > "$TEMP/2a2-build-after.txt"
diff "$TEMP/2a2-build-before.txt" "$TEMP/2a2-build-after.txt"
```

Expected: every `<` line is one Steps 2 and 3 delete or rewrite, and every `>` line one they add or rewrite; a moved line appears on neither side. Any other line is a mistake to correct. Then rebuild.

- [ ] **Step 6: Run the tests**

Run the shell-touching suites (Global Constraints) and `--filter-namespace Darkfoto.App.Tests.Editor`.
Expected: every run `failed: 0`. A failure here means a statement moved out of order: compare its position against Step 2 before changing anything else.

- [ ] **Step 7: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
pwsh build/verify-format.ps1
git commit -m "refactor: gather the editor half of the builder" -m "Build constructs every editor part in one block that reaches the shell
through EditorHost only, then docks those parts and wires darkfoto's
menu, tabs, status bar, welcome view and keys around them." -- src
```

---

### Task 2: Move the editor block into ImageEditorWorkspace

**Files:**
- Create: `src/Darkfoto.App/Editor/ImageEditorWorkspace.cs`
- Modify: `src/Darkfoto.App/Editor/ImageEditorSession.cs` (the `Workspace` slot)
- Modify: `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (`ShellWindow`, `Build`, the private `ActiveDocumentEditPort`)
- Modify: `tests/Darkfoto.App.Tests/Editor/EditorTestHost.cs` (`AddWorkspace`)
- Create: `tests/Darkfoto.App.Tests/Editor/ImageEditorWorkspaceTests.cs`

**Interfaces:**
- Consumes: the editor block and its exports (Task 1), `ImageEditorSession` and `EditorTestHost` (2a-2a Task 6).
- Produces: `ImageEditorWorkspace` and the new `ShellWindow` (Contracts).

**Implementer:** dr-superpowers:impl-opus-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

In `tests/Darkfoto.App.Tests/Editor/EditorTestHost.cs` add, after the `Session` property:

```csharp
    public ImageEditorWorkspace? Workspace { get; private set; }

    /// <summary>
    /// Adds the session's workspace and follows the documents' active one into it, as a host does: the
    /// host decides which document is active and the workspace shows it (editor spec §10.5).
    /// </summary>
    public ImageEditorWorkspace AddWorkspace()
    {
        var workspace = new ImageEditorWorkspace(Session);
        workspace.Canvas.Width = 800;
        workspace.Canvas.Height = 600;
        Documents.ActiveChanged += (_, _) => workspace.ActiveDocument = Documents.Active;
        Workspace = workspace;
        return workspace;
    }
```

and make the first two statements of `DisposeAsync` `Documents.SetActive(null);` and `Workspace?.Dispose();` (the canvas lets go of the active document's frame pump before anything is disposed, as `DocumentRegistry.CloseAsync` arranges for a real close).

Create `tests/Darkfoto.App.Tests/Editor/ImageEditorWorkspaceTests.cs`:

```csharp
using Darkfoto.App.Editor;
using Xunit;

namespace Darkfoto.App.Tests.Editor;

public sealed class ImageEditorWorkspaceTests
{
    [Fact]
    public async Task ASessionHoldsOneWorkspace()
    {
        await using var h = new EditorTestHost();
        h.AddWorkspace();

        Assert.Throws<InvalidOperationException>(() => new ImageEditorWorkspace(h.Session));
    }
}
```

- [ ] **Step 2: Run it to see it fail**

Run the darkfoto build.
Expected: FAIL to compile, `CS0246` naming `ImageEditorWorkspace`.

- [ ] **Step 3: Give the session its workspace slot**

In `src/Darkfoto.App/Editor/ImageEditorSession.cs` add, after the `ReportUnavailable` property:

```csharp
    /// <summary>
    /// The session's one workspace (editor spec §10.2), set by the workspace's constructor and never cleared:
    /// the workspace registers its commands on <see cref="Commands"/> for the session's lifetime, so a second
    /// workspace on the same session is refused even after the first is disposed.
    /// </summary>
    internal ImageEditorWorkspace? Workspace { get; set; }
```

- [ ] **Step 4: Write the workspace around the cut block**

Create `src/Darkfoto.App/Editor/ImageEditorWorkspace.cs` with this content, then cut every line strictly between `        // <editor-block>` and `        // </editor-block>` out of `ShellWindowBuilder.Build` and paste it in place of the line `        // EDITOR BLOCK`:

```csharp
using System.ComponentModel;
using Darkfoto.App.Canvas;
using Darkfoto.App.Controls;
using Darkfoto.App.Dialogs;
using Darkfoto.App.Input;
using Darkfoto.App.Panels;
using Darkfoto.App.Ports;
using Darkfoto.App.Tools;
using Darkraise.Imaging;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkfoto.App.Editor;

/// <summary>
/// The editor's view half (editor spec D-ED1, §9.3, §10.2): the canvas and rulers, the tool rail and options
/// bar, the panel pane, the tools and gestures, and the commands that read them. It is a component, not a
/// control: a host docks <see cref="Canvas"/>, the rulers, <see cref="Rail"/>, <see cref="Options"/> and
/// <see cref="Panels"/> itself, because GuiVerify samples the canvas through its bounds as a direct child of
/// the window. The host decides which document is active and sets <see cref="ActiveDocument"/>.
/// </summary>
public sealed class ImageEditorWorkspace : IDisposable
{
    private readonly Func<DocumentWorkspace?> _activeDocument;
    private readonly Action<DocumentWorkspace?> _showActiveDocument;
    private readonly Action _refreshAvailability;
    private readonly Func<CommandId, bool> _isChecked;
    private readonly Func<CommandId, string?> _commandLabel;
    private readonly Func<bool> _isTextInputActive;
    private readonly FreeTransformController _freeTransform;
    private readonly InpaintRunner _inpaints;
    private readonly Action _teardown;

    public ImageEditorWorkspace(ImageEditorSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Workspace is not null)
            throw new InvalidOperationException(
                "This session already has a workspace; a session holds one (editor spec §10.2)."
            );
        Session = session;
        session.Workspace = this;
        var host = session.Host;
        var commands = session.Commands;
        var operations = session.Operations;
        var postToUi = host.Post;

        // EDITOR BLOCK

        Canvas = canvas;
        RulerTop = rulerTop;
        RulerLeft = rulerLeft;
        Rail = rail;
        Options = toolOptions;
        Panels = panels;
        Tools = tools;
        QuickMask = quickMask;
        SelectionCommands = selectionCommands;
        ClipboardCommands = clipboardCommands;
        DevelopCommands = developCommands;
        DevelopSessions = developSessions;
        Shortcuts = shortcuts;
        ColorPanelAttachment = colorPanelAttachment;
        _freeTransform = freeTransform;
        _inpaints = inpaints;
        _activeDocument = () => shown;
        _showActiveDocument = ShowActiveDocument;
        _refreshAvailability = RefreshAvailability;
        _isChecked = IsChecked;
        _commandLabel = CommandLabel;
        _isTextInputActive = isTextInputFocused;

        // PanelLayoutAttachment and ToolOptionsAttachment go FIRST because they are the ones that WRITE:
        // PanelLayoutAttachment samples the pane's extent into the panel-layout settings, so it has to run
        // while everything it reads is still whole; ToolOptionsAttachment has nothing to sample but writes
        // for the same reason it belongs at the same point. Every handle is a one-shot Attachment, so the
        // whole teardown is safe to run twice.
        _teardown = () =>
        {
            panelLayoutAttachment.Dispose();
            toolOptionsAttachment.Dispose();
            rail.Subscription.Dispose();
            toolOptions.Attachment.Dispose();
            // Before Detach, and abandon rather than deactivate: a live text session holds a pinned
            // document revision, and the window closing is not a reason to commit words onto a picture
            // nobody is going to see saved. Every other controller's abandon IS its deactivate.
            tools.AbandonActiveGesture();
            tools.Detach();
            selectionCommands.Detach();
            clipboardCommands.Detach();
            developCommands.Detach();
            // After the ids, never before: releasing them first means no further view switch can reach the
            // coordinator while it is letting its open sessions go.
            developSessions.Dispose();
            settingsAttachment.Dispose();
            editorFocusAttachment.Dispose();
            menuHistoryAttachment.Dispose();
            zoomFeedAttachment.Dispose();
            layersPanelAttachment.Dispose();
            historyPanelAttachment.Dispose();
            propertiesPanelAttachment.Dispose();
            colorPanelAttachment.Dispose();
            adjustmentsPanelAttachment.Dispose();
            activeToolAttachment.Dispose();
        };
    }

    public ImageEditorSession Session { get; }

    public CanvasControl Canvas { get; }

    public RulerControl RulerTop { get; }

    public RulerControl RulerLeft { get; }

    public ToolRail Rail { get; }

    public ToolOptionsBar Options { get; }

    public PanelRegion Panels { get; }

    public ToolManager Tools { get; }

    public QuickMaskToggle QuickMask { get; }

    public SelectionCommandRegistrar SelectionCommands { get; }

    public ClipboardCommandRegistrar ClipboardCommands { get; }

    public DevelopCommandRegistrar DevelopCommands { get; }

    public DevelopSessionCoordinator DevelopSessions { get; }

    public ShortcutManager Shortcuts { get; }

    public IDisposable ColorPanelAttachment { get; }

    public EditorStatus Status => Session.Status;

    /// <summary>
    /// The document on the canvas. The host sets it whenever its own active document changes; setting the
    /// document already shown does nothing.
    /// </summary>
    public DocumentWorkspace? ActiveDocument
    {
        get => _activeDocument();
        set => _showActiveDocument(value);
    }

    /// <summary>
    /// Raised wherever a command's availability, a mask row's label or a checkmark may have moved; a host
    /// re-reads its menu through <see cref="ImageEditorSession.Commands"/>, <see cref="CommandLabel"/> and
    /// <see cref="IsChecked"/>.
    /// </summary>
    public event EventHandler? AvailabilityChanged;

    /// <summary>Raises <see cref="AvailabilityChanged"/> and refreshes the rail's Quick Mask button.</summary>
    public void RefreshAvailability() => _refreshAvailability();

    public bool IsChecked(CommandId id) => _isChecked(id);

    public string? CommandLabel(CommandId id) => _commandLabel(id);

    /// <summary>
    /// Offers a key to the editor (editor spec D-ED5, §9.2): true when a binding ran. The host routes every
    /// window key here; the editor never hooks a window itself.
    /// </summary>
    public bool TryHandleKey(KeyChord chord) => Shortcuts.Process(chord);

    /// <summary>Whether the focused control or the active tool is taking typed characters right now.</summary>
    public bool IsTextInputActive => _isTextInputActive();

    public int DispatchCount => Shortcuts.DispatchCount;

    /// <summary>Stops the editor dispatching chords until the handle is disposed, so one can be captured.</summary>
    public IDisposable SuspendShortcuts() => Shortcuts.SuspendForCapture();

    public bool IsTransformLive => _freeTransform.IsActive;

    /// <summary>Cancels a live Free Transform, restoring the committed revision.</summary>
    public void EndLiveTransform() => _freeTransform.Deactivate();

    /// <summary>
    /// What a host awaits before closing a document: a running content-aware fill or spot heal releases its
    /// pinned revision.
    /// </summary>
    public Task ReleaseDocumentAsync(DocumentWorkspace document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return _inpaints.CancelAndWaitAsync(document.Surface.Id);
    }

    public void Dispose() => _teardown();

    /// <summary>
    /// Undoes one subscription. Every handle in this type is one of these, so disposing twice is harmless.
    /// </summary>
    private sealed class Attachment(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose() => Interlocked.Exchange(ref _detach, null)?.Invoke();
    }
}
```

Then, in the pasted block:

a. Delete the line `Action? availabilityChanged = null;` (keep the comment above `void RefreshAvailability()`), and inside `RefreshAvailability` replace `availabilityChanged?.Invoke();` with `AvailabilityChanged?.Invoke(this, EventArgs.Empty);`.

b. Replace the three comment lines that begin `// Constructed here, ahead of the menu, because the Window menu's panel toggles read this region's` with:

```csharp
        // The host's menu reads this region's live state through IsChecked; the host docks and adds the
        // pane, in the layout order its builder explains.
```

c. Cut the private nested class `ActiveDocumentEditPort` (with its doc comment) out of `ShellWindowBuilder` and paste it into `ImageEditorWorkspace`, after the `Attachment` class. In its doc comment replace `SaveCoordinator's own` with `the host's SaveCoordinator's`.

- [ ] **Step 5: Build the window on the workspace**

In `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`:

a. Replace the two marker lines (now adjacent) with:

```csharp
        var workspace = new ImageEditorWorkspace(session);
        var canvas = workspace.Canvas;
        var panels = workspace.Panels;
        var rail = workspace.Rail;
        var toolOptions = workspace.Options;
        var rulerTop = workspace.RulerTop;
        var rulerLeft = workspace.RulerLeft;
        var shortcuts = workspace.Shortcuts;
        var editorStatus = session.Status;
```

b. In the host half:
   - `new SaveCoordinator(`: `isTransformLive: () => liveTransform?.IsActive ?? false,` → `isTransformLive: () => workspace.IsTransformLive,` and `endLiveTransform: () => liveTransform?.Deactivate(),` → `endLiveTransform: workspace.EndLiveTransform,`.
   - `CurrentMenuContext` and `RefreshMaskMenuRows`: `IsChecked(` → `workspace.IsChecked(` and `CommandLabel(` → `workspace.CommandLabel(`.
   - `availabilityChanged = RefreshMenu;` → `workspace.AvailabilityChanged += (_, _) => RefreshMenu();`, and in the comment above `void RefreshMenu()` replace `` The editor reaches it through `availabilityChanged`, set just below. `` with `` The editor reaches it through `AvailabilityChanged`, subscribed just below. ``
   - `statusBarAttachment`: delete `zoomFeedAttachment.Dispose();`.
   - `shell.Documents.BeforeClose = w => inpaints.CancelAndWaitAsync(w.Surface.Id);` → `shell.Documents.BeforeClose = workspace.ReleaseDocumentAsync;`.
   - Delete the comment `// Disposing the session releases the colour wiring and the image commands it holds.` and `var colorWiringAttachment = new Attachment(session.Dispose);` (`ShellWindow.Dispose` disposes the session).
   - `windowAttachment`: delete `settingsAttachment.Dispose();` and `editorFocusAttachment.Dispose();`.
   - `OnActiveDocumentChanged`: `if (ReferenceEquals(shown, incoming))` → `if (ReferenceEquals(workspace.ActiveDocument, incoming))` and `ShowActiveDocument(incoming);` → `workspace.ActiveDocument = incoming;`.
   - `activeDocumentAttachment`: delete `menuHistoryAttachment.Dispose();`.
   - Replace the whole `built = new ShellWindow(` … `);` statement with:

```csharp
        built = new ShellWindow(
            session,
            workspace,
            open,
            menu,
            tabs,
            status,
            statusModel,
            welcome,
            welcomeModel,
            drop,
            documentCommands,
            preferencesCommands,
            saveCoordinator,
            tabStripAttachment,
            activeDocumentAttachment,
            statusBarAttachment,
            titleAttachment,
            windowAttachment
        );
```

   - The last `RefreshAvailability();` → `workspace.RefreshAvailability();`.

c. Replace the `ShellWindow` record's declaration, its doc comment and its `Dispose` method (everything from the `/// <summary>` above `public sealed record ShellWindow(` through the closing brace of `Dispose()`) with the following; `RecoveryPrompt`, `ShowDocument` and `ShowWelcome` and their comments stay as they are:

```csharp
/// <summary>
/// What <see cref="ShellWindowBuilder.Build"/> hands back to its caller: darkfoto's window around the
/// editor's session and workspace (editor spec §10). The editor's members are forwarded under the names
/// they had when the builder held them, so the application, GuiVerify and the tests read one surface.
///
/// <para>The workspace is disposed before anything that writes or releases settings: its teardown writes
/// the panel layout and the tool options into the settings, and disposing the composition afterwards
/// disposes the preferences store, which is what writes the file. <see cref="Dispose"/> is the whole teardown, so a caller that disposes this record
/// before the composition satisfies the ordering without knowing about either write.</para>
/// </summary>
public sealed record ShellWindow(
    ImageEditorSession Session,
    ImageEditorWorkspace Workspace,
    OpenCoordinator Open,
    Menu Menu,
    TabControl Tabs,
    StatusBar Status,
    StatusBarViewModel StatusModel,
    Control Welcome,
    WelcomeViewModel WelcomeModel,
    DropController Drop,
    DocumentCommandRegistrar DocumentCommands,
    PreferencesCommandRegistrar PreferencesCommands,
    SaveCoordinator SaveCoordinator,
    IDisposable TabStripAttachment,
    IDisposable ActiveDocumentAttachment,
    IDisposable StatusBarAttachment,
    IDisposable TitleAttachment,
    IDisposable WindowAttachment
) : IDisposable
{
    public CanvasControl Canvas => Workspace.Canvas;

    public CommandDispatcher Commands => Session.Commands;

    public ShortcutManager Shortcuts => Workspace.Shortcuts;

    public PanelRegion Panels => Workspace.Panels;

    public ToolManager Tools => Workspace.Tools;

    public SelectionCommandRegistrar SelectionCommands => Workspace.SelectionCommands;

    public ClipboardCommandRegistrar ClipboardCommands => Workspace.ClipboardCommands;

    public DevelopCommandRegistrar DevelopCommands => Workspace.DevelopCommands;

    public DevelopSessionCoordinator DevelopSessions => Workspace.DevelopSessions;

    public ToolRail Rail => Workspace.Rail;

    public ToolOptionsBar Options => Workspace.Options;

    public ColorPanelViewModel ColorModel => Session.ColorModel;

    public ToolColorState ToolColors => Session.ToolColors;

    public QuickMaskToggle QuickMask => Workspace.QuickMask;

    public IDisposable ColorPanelAttachment => Workspace.ColorPanelAttachment;

    /// <summary>
    /// Releases every subscription the editor and the builder made to something that outlives this window —
    /// the shell model, the document registry, the settings, the recents store and the framework window
    /// itself — plus the view-models the window alone owns.
    ///
    /// <para>Safe to call twice: every handle here is a one-shot <c>Attachment</c>, which clears its detach
    /// action with an <see cref="Interlocked.Exchange{T}(ref T, T)"/> before running it, and every registrar
    /// detaches idempotently.</para>
    /// </summary>
    public void Dispose()
    {
        // The document-switch forwarder goes before the workspace, so no switch can reach a workspace
        // mid-teardown; it writes nothing, so the workspace's settings writes still precede the composition.
        ActiveDocumentAttachment.Dispose();
        Workspace.Dispose();
        DocumentCommands.Detach();
        // Detach releases the ids; Dispose releases the one PreferencesViewModel the registrar holds,
        // and with it the eleven pages' subscriptions to PreferencesStore.Changed. The store OUTLIVES
        // this window, so a page left subscribed is a live route from a settings write into a disposed
        // shell — the same hazard the three window registrations are detached for.
        PreferencesCommands.Detach();
        PreferencesCommands.Dispose();
        SaveCoordinator.Detach();
        WindowAttachment.Dispose();
        TabStripAttachment.Dispose();
        StatusBarAttachment.Dispose();
        TitleAttachment.Dispose();
        Session.Dispose();
        WelcomeModel.Dispose();
    }
```

d. Build. The compiler names any host-half reference to an editor-block local this step missed (`CS0103`): replace it with the `workspace` member the Contracts give it. Never reintroduce an editor local into `Build`. If the build reports a type missing in `ImageEditorWorkspace.cs`, add the `using` that `ShellWindowBuilder.cs`'s own list has for it; never a `Darkfoto.App.Shell`, `.Services`, `.Shell.Dialogs`, `.Diagnostics` or `Darkfoto.Engine.Native` using.

- [ ] **Step 6: Run the tests**

Run `--filter-class Darkfoto.App.Tests.Editor.ImageEditorWorkspaceTests` (expected `total: 1`), `--filter-namespace Darkfoto.App.Tests.Editor`, the shell-touching suites, then `--filter-class Darkfoto.App.Tests.Shell.ShellWindowDisposalTests` on its own.
Expected: every run `failed: 0`. `EditorLayerTests` (in `Architecture`) passing is the proof that the workspace names no shell type.

- [ ] **Step 7: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add src/Darkfoto.App/Editor/ImageEditorWorkspace.cs tests/Darkfoto.App.Tests/Editor/ImageEditorWorkspaceTests.cs
git commit -m "refactor: move the editor into ImageEditorWorkspace" -m "The editor block becomes the workspace's constructor, unchanged, and
ShellWindow holds the session and workspace while forwarding every
editor member it had (editor spec §10.2, §10.6)." -- src tests
```

---

