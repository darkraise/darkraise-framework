# Imaging Phase 2a-2 — Phase 2a-2c, the Host Proof and Checkpoint Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Prove the editor's host contract with a host built only from test doubles, then check phase 2a-2 against its baseline.

**Architecture:** Phase 2a-2 of step 2 (editor spec §3.6, as amended by §9 and §10). Five small tasks first give the editor its own channels inside the builder: a status object the shell mirrors, focus returns scoped to controls, a settings-changed event on the editor's settings store, an image-command registrar, and the session with its host record. Task 7 then reorders `Build` so every editor statement sits in one marked block that names nothing of the shell's, proved by a scan, and Task 8 cuts that block verbatim into the workspace's constructor. `ShellWindow` keeps every member name, forwarding the editor's to the session and workspace, so the app, GuiVerify and the 31 full-shell test files compile unchanged. Task 9 proves the host contract with a host built only from test doubles.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Win32UI, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT, csharpier 1.2.6 (width 100 in darkfoto), PowerShell 7.

**Spec:** `docs/superpowers/specs/2026-10-06-imaging-editor-design.md` (decisions D-ED1 to D-ED10; §9 and §10 govern where they differ from §3). Read §1.2, §1.3, §3.2, §9 and §10 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — no task is heavy; the highest self-implemented total is 3.

**Program:** docs/superpowers/specs/2026-10-06-imaging-editor-design.md — sub-project 3 of 3 — next: Imaging 2a-3, the editor projects, testing library and test sort (plan written after 2a-2 lands, spec §10.1)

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

1. Prove the host contract with a minimal host
2. Phase 2a-2 checkpoint

---

### Task 1: Prove the host contract with a minimal host

**Files:**
- Modify: `src/Darkfoto.App/Editor/ImageEditorWorkspace.cs` (`CreateView`)
- Modify: `tests/Darkfoto.App.Tests/Editor/EditorTestHost.cs` (`OpenAsync`, `TempPath`)
- Modify: `tests/Darkfoto.App.Tests/Editor/ImageEditorWorkspaceTests.cs` (one fact)
- Create: `tests/Darkfoto.App.Tests/Editor/MinimalHostTests.cs`
- Create: `tests/Darkfoto.App.Tests/Editor/WorkspaceKeyTests.cs`

**Interfaces:**
- Consumes: `ImageEditorWorkspace`, `EditorTestHost` (2a-2a Task 6 and 2a-2b Task 2).
- Produces: `ImageEditorWorkspace.CreateView()` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

The tests in this task build the editor from `EditorTestHost` alone. None of their files may import `Darkfoto.App.Shell`, `Darkfoto.App.Services` or any other shell namespace (editor spec §5.2: the host contract is enough without darkfoto's shell).

- [ ] **Step 1: Let the test host open a picture**

In `tests/Darkfoto.App.Tests/Editor/EditorTestHost.cs` add `using Darkfoto.App.Canvas;`, `using Darkfoto.App.Ports;`, `using Darkraise.Imaging.Formats.Dcp;` and `using Xunit;`, then add after the `Workspace` property:

```csharp
    private readonly List<DocumentWorkspace> _opened = [];

    public string TempPath => _dir.FullName;

    /// <summary>
    /// Opens <paramref name="path"/> through the engine's own open port and makes it the active document.
    /// The camera-profile scan is the empty one, as a host with no raw files would have.
    /// </summary>
    public async Task<DocumentWorkspace> OpenAsync(string path)
    {
        var port = new EngineDocumentOpenPort(
            Engine,
            action => action(),
            () => Task.FromResult(new CameraProfileStore([]))
        );
        var opened = await port.OpenAsync(path, null, TestContext.Current.CancellationToken);
        var document = new DocumentWorkspace(
            opened.Surface,
            Path.GetFileName(path),
            path,
            source: null,
            post: action => action()
        );
        _opened.Add(document);
        Documents.Add(document);
        return document;
    }
```

and in `DisposeAsync`, directly after `Session.Dispose();`, add:

```csharp
        foreach (var document in _opened)
            await document.DisposeAsync();
```

- [ ] **Step 2: Write the failing tests**

Create `tests/Darkfoto.App.Tests/Editor/MinimalHostTests.cs`:

```csharp
using Darkfoto.App.Input;
using Darkfoto.Verification;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Xunit;

namespace Darkfoto.App.Tests.Editor;

/// <summary>
/// Editor spec §5.2's minimal host: a session and workspace built from test doubles, with no darkfoto shell
/// code and no realized window, open a picture, paint on it, undo, switch documents and save a .dfp. It is
/// the proof that EditorHost is enough before a second application exists.
/// </summary>
public sealed class MinimalHostTests
{
    internal static string Fixture() =>
        Path.Combine(VerificationAssets.Locate().Root, "golden", "blend-modes", "inputs", "source.png");

    [Fact]
    public async Task AHostOfTestDoublesOpensPaintsUndoesSwitchesAndSaves()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var a = await h.OpenAsync(Fixture());
        Assert.Same(a, workspace.ActiveDocument);
        Assert.Same(a, workspace.Canvas.Workspace);
        Assert.True(workspace.Canvas.Visible);

        // Opening selects the top layer, which is what lets B-then-drag paint with nothing clicked.
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("B")));
        await workspace.Shortcuts.LastInvocation!;
        workspace.Canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        workspace.Canvas.HandleMouseMove(150, 120);
        workspace.Canvas.HandleMouseUp(MouseButton.Left, 150, 120);
        var history = a.Surface.History;
        for (int i = 0; i < 200 && !history.CanUndo; i++)
            await Task.Delay(25, ct);
        Assert.True(history.CanUndo, "the drag left no committed step in the history log");

        await h.Session.Commands.InvokeAsync(CommandId.Undo);
        for (int i = 0; i < 200 && history.CanUndo; i++)
            await Task.Delay(25, ct);
        Assert.False(history.CanUndo);
        Assert.True(history.CanRedo);

        var b = await h.OpenAsync(Fixture());
        Assert.Same(b, workspace.Canvas.Workspace);
        h.Documents.SetActive(a);
        Assert.Same(a, workspace.ActiveDocument);
        Assert.Same(a, workspace.Canvas.Workspace);

        string dfp = Path.Combine(h.TempPath, "minimal-host.dfp");
        var outcome = await a.Surface.Save.SaveAsync(dfp, null, ct);
        Assert.False(outcome.WasCancelled);
        Assert.Null(outcome.RefusalReason);
        Assert.True(File.Exists(dfp));
        Assert.Empty(h.Errors);
    }
}
```

Create `tests/Darkfoto.App.Tests/Editor/WorkspaceKeyTests.cs`:

```csharp
using System.Reflection;
using Darkfoto.App.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkfoto.App.Tests.Editor;

/// <summary>
/// Editor spec §5.2's key facts: the workspace never hooks a window, and <c>TryHandleKey</c> keeps the
/// three guards the shortcut manager always had — typing, the Develop scope and the modal dialog.
/// </summary>
public sealed class WorkspaceKeyTests
{
    [Fact]
    public async Task TheWorkspaceNeverHooksTheWindowsKeys()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        // In the window, so a hook made through any parent of the parts would show; EditorLayerTests' IL
        // scan is the static half of the same guard.
        h.Window.Add(workspace.CreateView());

        // Read through the event's backing field: a Window offers no public way to ask what listens.
        var field =
            typeof(Window).GetField(
                "PreviewKeyDown",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
            ) ?? throw new InvalidOperationException("Window has no field-like PreviewKeyDown.");
        Assert.Null(field.GetValue(h.Window));
    }

    [Fact]
    public async Task ABareLetterTypedIntoATextBoxIsNotAToolChord()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        h.Focused = new TextBox();
        Assert.True(workspace.IsTextInputActive);
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("B")));

        h.Focused = null;
        Assert.False(workspace.IsTextInputActive);
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("B")));
    }

    [Fact]
    public async Task ARefusedChordOverAModalDialogSaysNothing()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        h.ModalOpen = true;
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Ctrl+Z")));
        Assert.Equal("", h.Session.Status.Message);

        h.ModalOpen = false;
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Ctrl+Z")));
        Assert.Equal(
            Unavailable.Message(CommandId.Undo, "with no picture open"),
            h.Session.Status.Message
        );
    }

    [Fact]
    public async Task ToolChordsGoQuietInDevelop()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var a = await h.OpenAsync(MinimalHostTests.Fixture());
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("B")));

        await h.Session.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.True(workspace.DevelopSessions.IsDeveloping(a));
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("B")));
    }
}
```

Append to `ImageEditorWorkspaceTests` (inside the class), adding `using Darkraise.Win32UI.Controls;` to the file:

```csharp
    [Fact]
    public async Task CreateViewComposesThePartsInDockOrder_Once()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var view = workspace.CreateView();

        Control[] expected =
        [
            workspace.Options.Root,
            workspace.Panels.Pane,
            workspace.Rail.Root,
            workspace.RulerLeft,
            workspace.RulerTop,
            workspace.Canvas,
        ];
        Assert.Equal(expected, view.Children);
        Assert.Same(view, workspace.CreateView());
    }
```

- [ ] **Step 3: Run them to see them fail**

Run the darkfoto build.
Expected: FAIL to compile, `CS1061` (`ImageEditorWorkspace` has no `CreateView`).

- [ ] **Step 4: Write CreateView**

In `src/Darkfoto.App/Editor/ImageEditorWorkspace.cs` add the field `private ContainerControl? _view;` after the `_teardown` field, and this method after `ReleaseDocumentAsync`:

```csharp
    /// <summary>
    /// The workspace's parts composed into one control, for a host that docks nothing itself (editor spec
    /// §9.3). Built once. A host that docks the parts beside its own chrome, as darkfoto does, never calls it.
    /// </summary>
    public ContainerControl CreateView()
    {
        if (_view is not null)
            return _view;

        var dock = new DockLayout();
        var view = new Panel { Layout = dock };

        // Each dock position is registered before its add, in darkfoto's order: DockLayout arranges in
        // child order, and a control docked after the Fill child has joined never narrows it.
        void Dock(Control part, DockPosition position)
        {
            dock.SetDockPosition(part, position);
            view.Add(part);
        }

        Dock(Options.Root, DockPosition.Top);
        Dock(Panels.Pane, DockPosition.Right);
        Dock(Rail.Root, DockPosition.Left);
        Dock(RulerLeft, DockPosition.Left);
        Dock(RulerTop, DockPosition.Top);
        Dock(Canvas, DockPosition.Fill);
        _view = view;
        return view;
    }
```

- [ ] **Step 5: Run the tests**

Build, then run `--filter-namespace Darkfoto.App.Tests.Editor` (expected `total: 13`: EditorStatus 2, ImageCommandRegistrar 2, ImageEditorSession 2, ImageEditorWorkspace 2, MinimalHost 1, WorkspaceKey 4) and `--filter-class Darkfoto.App.Tests.Architecture.EditorLayerTests`.
Expected: every run `failed: 0`. Then `rg -n "using Darkfoto\.App\.(Shell|Services|Diagnostics|Startup)" tests/Darkfoto.App.Tests/Editor` prints nothing.

- [ ] **Step 6: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add tests/Darkfoto.App.Tests/Editor/MinimalHostTests.cs tests/Darkfoto.App.Tests/Editor/WorkspaceKeyTests.cs
git commit -m "test: prove the editor host contract" -m "A session and workspace built from test doubles open, paint, undo,
switch and save with no darkfoto shell code, and TryHandleKey keeps
the typing, Develop and modal guards (editor spec §5.2)." -- src tests
```

---

### Task 2: Phase 2a-2 checkpoint

**Files:**
- Modify: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md` (append the after-phase measurements)
- Modify: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/registers/2026-10-05-imaging-programme.md` (through `scripts/register` only)

**Interfaces:**
- Consumes: everything above.
- Produces: the phase checkpoint.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 1 = 3

- [ ] **Step 1: darkfoto's suites, counted**

Build darkfoto, then run the App suite namespace by namespace (including the new `Darkfoto.App.Tests.Editor`), the Native suite and the Verification suite (Global Constraints), and rerun 2a-2a Task 1 Step 3's count script on each.
Expected: every run `failed: 0`. Each folder's count equals the baseline note's, plus the facts this phase added: App `Editor` 13 (new folder), `Controls` +3 (`CanvasFocusTests`), `Services` +1 (`PreferencesEditorSettingsStoreTests`). Any other difference is a finding: report it.

- [ ] **Step 2: The gates, GuiVerify and AOT**

From the darkfoto root: `pwsh build/verify-format.ps1`, `pwsh build/verify-register.ps1`, `pwsh build/verify-licenses.ps1`, `pwsh build/verify-aot.ps1` (timeout 1800 s), then `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe` with no argument (every check; timeout 1800 s; nothing else running).
Expected: every gate passes; GuiVerify exits 0 with every check passed.

- [ ] **Step 3: The framework did not change**

```bash
git -C C:/Repositories/Personal/darkraise-framework status --short -- src tests
git -C C:/Repositories/Personal/darkraise-framework diff --stat <Framework id from the baseline note> HEAD -- src tests
```

Expected: both print nothing. That is why this phase reruns neither the framework's suites nor the modder's regression: nothing they build changed (spec §5.1's checks for them are met by the 2a-1 checkpoint on the same framework source).

- [ ] **Step 4: Timing against the baseline build, in alternating pairs**

Build the baseline beside the working tree, without touching it:

```bash
S=C:/Users/Darkraise/AppData/Local/Temp/imaging-2a2-baseline
git -C C:/Repositories/Personal/darkfoto worktree add --detach $S/darkfoto <BASELINE darkfoto id from the baseline note>
printf '<Project>\n  <PropertyGroup>\n    <DarkraisePath>%s</DarkraisePath>\n  </PropertyGroup>\n</Project>\n' "C:/Repositories/Personal/darkraise-framework" > $S/darkfoto/Directory.Build.local.props
dotnet build $S/darkfoto/darkfoto.sln -c Release -v q -nologo
```

(The framework is shared because Step 3 showed it unchanged.) Then alternate three times: the baseline's `Darkfoto.GuiVerify.exe tab-switch-timing`, then this branch's; and three times: the baseline's `dfverify.exe bench develop.scrub develop.scrub.detail`, then this branch's.
Expected: for the tab-switch median and for each `develop.scrub` row, this branch's median of three is within 5% of the baseline's median of three, or within the baseline's own spread across its three runs when that is wider (spec §5.1). Append all twelve results and the verdicts to the baseline note. A row outside the allowance is a finding to report, not to tune.
Then remove the worktree: `git -C C:/Repositories/Personal/darkfoto worktree remove --force $S/darkfoto`.

- [ ] **Step 5: Clear processes and build servers**

Run `dotnet build-server shutdown`, then `pwsh -NoProfile -Command "Get-Process testhost,Darkfoto.App.Tests,Darkfoto.Engine.Native.Tests,Darkfoto.Verification.Tests,Darkfoto.GuiVerify,dfverify,Darkfoto.App -ErrorAction SilentlyContinue | Select-Object Id,Name"`.
Expected: no process listed (kill only ones this plan started).

- [ ] **Step 6: The register**

Using the dr-superpowers plugin's register script (at the time of writing `C:/Users/Darkraise/.claude-alt/plugins/cache/darkraise/dr-superpowers/1.23.0/scripts/register`; run it as `bash <that path> …`):

```bash
REG=C:/Users/Darkraise/.claude-alt/plugins/cache/darkraise/dr-superpowers/1.23.0/scripts/register
FILE=C:/Repositories/Personal/darkraise-framework/docs/superpowers/registers/2026-10-05-imaging-programme.md
bash $REG set $FILE 2 open --note "2a-1 and 2a-2 done (docs/superpowers/plans/2026-10-06-imaging-2a2c-host-proof.md); 2a-3 and 2b plans not written yet"
bash $REG check $FILE
```

Expected: `check` reports no errors.

- [ ] **Step 7: Commit the record**

Append to the baseline note a `## After phase 2a-2` section with the darkfoto branch head, the per-folder counts and the results of Steps 1 to 4. Then:

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/notes/2026-10-06-imaging-2a2-baseline.md docs/superpowers/registers/2026-10-05-imaging-programme.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record phase 2a-2"
```

The darkfoto branch `build/imaging-2a2` stays as it is: the owner merges it.
