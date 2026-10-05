# Darkraise.Imaging.Editor — the embeddable image editor

**Written 2026-10-06**, from a read of darkfoto at `caf37dde` (its `main`), darkraise-framework at `edadff97` (its
`master`) and darkraise-modder's E6 editor as hosted today. Designed in conversation with the owner, who approved
every section before this draft was written.

**Programme.** Step 2 of three (`docs/superpowers/specs/2026-10-05-imaging-engine-design.md` §0; register
`docs/superpowers/registers/2026-10-05-imaging-programme.md` row 2). Step 1 moved darkfoto's engine into the framework
as `Darkraise.Imaging`. This step moves darkfoto's editor — canvas, tool rail, tools, options bar, panels and editing
dialogs — into the framework as `Darkraise.Imaging.Editor`, hosted through interfaces, with darkfoto's shell as its
first host. Step 3, the modder replacing its E6 editor with this one, is its own spec.

**Standing constraints,** inherited from step 1: everything builds under Native AOT with zero warnings; darktable is
GPL-3.0 and is not read; `Darkraise` itself stays BCL-only; Windows system DLLs are allowed and third-party native
libraries are not (LibRaw and libwebp stay in darkfoto behind the step-1 seams).

## 1. What is there

### 1.1 darkfoto's app layer

`src/Darkfoto.App` is about 45,000 lines (`net10.0-windows`, `PublishAot`), referencing `Darkraise.Imaging`,
`Darkfoto.Engine.Native` and `Darkraise.Win32UI`, with `InternalsVisibleTo` `Darkfoto.App.Tests`.

| Folder | Files | Lines | Role |
|---|---|---|---|
| `Shell/` | 53 | 12,010 | window, menu, tabs, welcome, status bar — and much of the editor's wiring (§1.3) |
| `Panels/` | 30 | 9,090 | Layers, History, Properties, Color, Adjustments, Develop panels; curve, histogram, gradient-stop controls |
| `Tools/` | 31 | 6,156 | tool controllers, `ToolManager`, tool option view-models |
| `Dialogs/` | 28 | 5,515 | New, Image Size, Canvas Size, Fill, Rotate, Gradient Editor, Export As; and the shell's Preferences, Recovery, Unsaved Changes, Choice prompts |
| `Canvas/` | 14 | 3,295 | `CanvasControl`, `DocumentWorkspace`, rulers, guides, marching ants, zoom ladder |
| `Ports/` | 37 | 3,224 | port interfaces (`IDocumentSurface` and 16 sub-ports) and their engine adapters |
| `Services/` | 13 | 2,055 | `PreferencesStore`, `DarkfotoSettings`, recents, clipboard, operation tracker, diagnostics |
| `Preferences/` | 13 | 1,073 | the Preferences dialog's page view-models |
| `Input/` | 9 | 754 | `CommandId`, `CommandDispatcher`, `ShortcutTable`, `ShortcutManager`, `TextInputFocus` |
| `Diagnostics/`, `Startup/`, `Develop/`, `Controls/`, `Mvvm/` | 16 | 1,541 | crash dumps and logs; single instance and file associations; develop crop; value fields and rows; `ObservableObject` |

### 1.2 One canvas for every document

darkfoto has **one** canvas, tool rail, options bar and panel region for the whole window. `ShellWindowBuilder.Build`
(`Shell/ShellWindowBuilder.cs:196`) creates them once (`new CanvasControl()` `:244`, `PanelRegionView.Build()` `:993`,
`new ToolManager(` `:1455`), and the tab strip is a content-less `TabControl` projected from `TabStripModel`. On each
tab switch `OnActiveDocumentChanged` (`:2404-2622`, subscribed `:2624`) cancels a gesture in progress, points the
canvas at the incoming document (`canvas.Workspace = incoming`, `:2433`), rebuilds the Layers, History and Properties
view-models from the document's ports in deferred closures, refits the view and moves the menu's history
subscription. Tools reach the active document through lazy getters (`() => shell.Documents.Active?.Surface.Paint`,
`:1457-1496`). `DocumentWorkspace` (`Canvas/DocumentWorkspace.cs`) holds per-document state only: the
`IDocumentSurface`, view transform, frame source, dirty flag and view mode. `ModeHost` is constructed and never used
outside its own tests.

### 1.3 Where the editor reaches the shell

The editor folders reach no live engine object except through `Ports/`, but they do import engine value and command
types (Tools 24 of 31 files, Panels 25 of 30, Canvas 11 of 14, Dialogs 16 of 28), which is fine: the engine moves to
the same repository. The edges that must be cut are upward, into darkfoto's shell:

- **Settings.** `ToolOptionsViewModel.Persist(PreferencesStore)` (`Tools/ToolOptionsViewModel.cs:15`) and its six
  overrides write tool options straight into `DarkfotoSettings` records (`ToolOptionsSettings`, `BrushOptions`,
  `WandOptions`, `MoveOptions`, `BucketOptions`, `CropOptions`, `GradientOptions` and its stop records,
  `ShapeOptions`, `TextOptions`, `QuickMaskSettings`; `Services/DarkfotoSettings.cs:355-698`). `RulerUnit` reaches
  `Canvas/RulerScale.cs` and `Canvas/RulerControl.cs`.
- **Commands.** `CommandId` (`Input/CommandId.cs`) is one enum for shell and editor commands alike; `ToolManager`,
  `AdjustmentsPanelView` and `LayersPanelView` consume it. `ShortcutManager.Attach` hooks `Window.PreviewKeyDown`
  (`Input/ShortcutManager.cs:93`), and its text-input predicate combines the focused control with
  `tools.ActiveToolConsumesTypedCharacters` (`Shell/ShellWindowBuilder.cs:2214-2225`), so the type tool can type
  letters that are also rail chords. The Preferences page's chord capture suspends the router through a second
  `PreviewKeyDown` hook (`:1729-1745`).
- **Shell types in editor code.** `Canvas/DocumentWorkspace.cs:37` uses `SourceContext` (`Shell/OpenRouter.cs:18`);
  `Panels/AdjustmentsPanelView.cs:63` calls `AdjustmentCoordinator.CommandFor`; `Dialogs/ChoicePromptDialog.cs:40`
  uses `QuitChoice` (`Shell/TabStripModel.cs:16`); `Dialogs/ExportAsDialog.cs:38` takes `OperationTracker`;
  `Ports/IDocumentCreatePort.cs:27` and `Ports/EngineAdapters.cs:677` use `ClipboardReadResult`
  (`Services/ClipboardService.cs:27`); `Ports/RecoveryAdapters.cs:20,39` uses `DocumentRegistry` and
  `DocumentAdoptionGuard`.
- **Editor code in `Shell/`.** `ToolRailView`, `ToolOptionsBarView`, `PanelRegionView`, `PanelLayoutController`,
  `AdjustmentCoordinator`, `AdjustmentSelectionBinder`, `DevelopSessionCoordinator`, `FreeTransformController`,
  `InpaintRunner`, `SaveCoordinator`, `DropController`, `EditInEditorCommand`, `AddAdjustmentLayerCommand`,
  `PlaceFileCommand`, `PasteFilesCommand`, `NewFromClipboardCommand`, the Clipboard, Document, Selection and Develop
  command registrars, and `StatusBarViewModel`.
- **File pickers** are already delegates (`pickFile`, `pickSavePath`, `pickExportPath`) injected into
  `ShellWindowBuilder.Build`, filled from `FileDialogs` in `DarkfotoApplication.OnStarted`.

### 1.4 The engine's darkfoto strings (D-IM14)

Step 1 moved these unchanged and recorded making them host-supplied as a step-2 item:

| Where (`src/Darkraise.Imaging/`) | String | Controls |
|---|---|---|
| `Recovery/RecoveryManager.cs:429-430` | `DARKFOTO_RECOVERY_ROOT`; `%LOCALAPPDATA%\darkfoto\recovery` | recovery root (darkfoto never sets `RecoveryDirectory`) |
| `Memory/ScratchFile.cs:28`, `Recovery/StorageHygiene.cs:13` | `darkfoto-scratch-` | scratch file names and the hygiene sweep's matcher |
| `Formats/Export/ExportPresetStore.cs:16` | `%APPDATA%\darkfoto\export-presets.json` | export presets (darkfoto uses the default, `ShellWindowBuilder.cs:327`) |
| `Scheduling/WorkerPool.cs:21` | `darkfoto-worker-{i}` | worker thread names |
| `Diagnostics/VerificationHooks.cs:35,66-68` | `DARKFOTO_MARKS`, `DARKFOTO_CRASHPOINT`, `DARKFOTO_FAULT` | test marks, crash and fault injection |

`VerificationHooks` is static and loads its variables once, in its static constructor; darkfoto calls `Mark` before
any engine exists (`Program.cs:38`). The `.dfp` mime type `application/x-darkfoto` (`DfpReader.cs:33`,
`DfpWriter.cs:15,82`) is format and never changes.

### 1.5 The tests

`tests/Darkfoto.App.Tests` (xUnit v3 under Microsoft Testing Platform, references `Darkfoto.App`,
`Darkfoto.Benchmarks` and `Darkfoto.GuiVerify`) holds about 1,463 facts in the editor folders (Canvas 205, Controls
16, Develop 20, Dialogs 182, Input 56, Panels 497, Ports 97, Tools 389, Mvvm 1) and 1,061 in the shell folders
(Shell 801, Services 140, Preferences 80, Startup 14, Diagnostics 25, Desktop 1), plus spikes and helpers. About 444 of
the Shell folder's facts test editor behaviour. 27 Shell test files, and `ToolOptionsPersistenceTests`,
`TextInputFocusTests`, `DocumentSurfacePortsTests` and `DocumentDevelopPortCropTests`, build the whole shell through
`ShellWindowBuilder.Build` or `ShellFixture`. `tests/Darkfoto.GuiVerify` has 58 checks, all run inside darkfoto's
full window: about 45 exercise the editor, about 13 the shell. Register row 15 records that the last full app-suite
run was killed under memory pressure.

### 1.6 The modder's E6 editor

E6 (`darkraise-modder/docs/superpowers/specs/2026-09-25-image-editor-design.md`) is single-layer and rules out
layers, text, shapes, the clipboard and configurable editor keys. The modder has no shared tab abstraction: each tab
is a private `OpenDoc` record in `Views/Studio/DocumentHost.cs` (6,904 lines), and `BuildEditableImage`
(`DocumentHost.ImageEditing.cs:18-73`) builds an `ImageEditCanvas` and an `ImageToolStrip` in a `DockLayout` as one
tab's content. `TabItem.Content` is init-only (`Darkraise.Win32UI/Controls/Tabs/TabItem.cs:7-34`). App chords run in
one `Window.PreviewKeyDown` handler (`App.cs:253-283`); editor keys run only while the canvas has focus. Settings go
through the framework's `SettingsStore`; errors through an `onProblem` callback. Each document owns its undo stack. The
modder references `Darkraise` and `Darkraise.Win32UI` only (`DarkraiseModder.csproj:16-17`).

## 2. Decisions taken

- **D-ED1 — Session plus workspaces (owner's choice).** An application creates one `ImageEditorSession`, which holds
  the app-wide editor state and the host's services. It creates `ImageEditorWorkspace` controls bound to that session,
  each showing the document its host makes active. darkfoto has one workspace switching across its tabs (§1.2,
  unchanged); the modder will have one workspace per image tab, its document fixed. The current tool, colours and tool
  options live on the session, so they are app-wide in both hosts, as they are in darkfoto today. Rejected: a
  workspace with no shared session (in the modder each image tab would remember its own tool and colours), and one
  editor per document (it rewrites darkfoto's tab switching inside a move). Rejected for the modder: one shared
  workspace moved between tab panels, since `TabItem.Content` is init-only and reparenting a live control tree is
  fragile.
- **D-ED2 — Every editor feature moves (owner's choice).** Canvas, rail, every tool, options bar, the Layers, History,
  Properties, Color, Adjustments and Develop panels with develop presets and develop crop, free transform,
  content-aware fill, and the editing dialogs (New, Image Size, Canvas Size, Fill, Rotate Arbitrary, Gradient Editor,
  Export As, and the text and choice prompts they use). Develop is managed code over `Darkraise.Imaging`; it needs a
  raw decoder only to open a raw file, which the host supplies through step 1's `IRawDecoder`. A session option lets
  a host hide Develop. Rejected: keeping Develop in darkfoto, which needs a new mode-and-panel extension seam whose only
  consumer is darkfoto; and moving only what the modder needs, which splits the editor along a line the code does not
  mark.
- **D-ED3 — Untangle inside darkfoto, then move (owner's choice).** Phase 2a makes the editor a darkfoto project of
  its own, so the compiler proves it no longer reaches the shell; phase 2b moves that project as renames only. This
  mirrors step 1's D-IM4. Rejected: moving first (the framework cannot reference darkfoto), and writing a fresh editor
  API and porting onto it (two editors coexist and behaviour drifts).
- **D-ED4 — The host owns the document lifecycle.** New, Open, Save, Save As, Close and Exit are host commands,
  because "Save" means a `.dfp` in darkfoto and a TEX or GI file in the modder. The editor provides the `.dfp` save
  flow and Export As as session services that a host's commands call. Opening a file is a session service too; the
  host decides when to call it and keeps the list of open documents.
- **D-ED5 — The host routes keys.** The editor never hooks a window. The host passes keys to the active workspace,
  which applies the editor's own text-input suppression and reports whether it handled the key (§3.4).
- **D-ED6 — D-IM14 by an application name with a neutral default.** `EngineOptions.ApplicationName` defaults to
  `"darkraise-imaging"`; every string of §1.4 derives from it, and darkfoto passes `"darkfoto"`, so its users' files
  stay where they are. A required member was rejected: 285 `new EngineOptions` sites in 162 files would change for no
  behaviour. The static `VerificationHooks` take their name from a process-wide call (§3.5).
- **D-ED7 — The editor's generic controls stay internal.** `ValueField`, `ControlRow`, `PanelSlider`,
  `ColorSquareControl`, `CurveEditorControl`, `GradientStopStrip` and the histogram painter stay inside
  `Darkraise.Imaging.Editor`. Promoting any of them into `Darkraise.Win32UI` is a separate change and brings that
  library's demo-entry rule with it.
- **D-ED8 — The editor's quality bar is step 1's.** `Darkraise.Imaging.Editor` and its test projects carry D-IM9's
  settings (`Nullable`, `ImplicitUsings`, `LangVersion latest`, `AllowUnsafeBlocks`, `TreatWarningsAsErrors`,
  `AnalysisLevel latest-recommended`) and `IsAotCompatible`; the library is packable; the tests run on xUnit v3 under
  Microsoft Testing Platform; moved code takes csharpier at 130 in a commit of its own (D-IM10).

## 3. Design

### 3.1 Assemblies

| Project | Repository | References | Notes |
|---|---|---|---|
| `src/Darkraise.Imaging.Editor` | framework (2b; `src/Darkfoto.Editor` in darkfoto during 2a) | `Darkraise.Imaging`, `Darkraise.Win32UI` (and through it `Darkraise`) | `net10.0-windows`, packable, `[assembly: SupportedOSPlatform("windows")]`, `InternalsVisibleTo` its test project only |
| `tests/Darkraise.Imaging.Editor.Tests` | framework (2b; `tests/Darkfoto.Editor.Tests` during 2a) | the editor, `Darkraise.Imaging.Testing` | xUnit v3 1.0.0, MTP 1.9.1, pinned in the project file as the imaging tests are |

A guard test reads the built editor assembly's references and fails on anything but .NET, `Darkraise`,
`Darkraise.Win32UI` and `Darkraise.Imaging`, and fails if the editor grants internals to any assembly but its own
tests. The darkfoto names (`Darkfoto.Editor.*`) map to `Darkraise.Imaging.Editor.*` in 2b, folder for folder.

### 3.2 The public surface

Signatures are illustrative; the plan fixes them from today's call sites without changing what the editor does.

```csharp
public sealed record EditorHost
{
    public required IEditorFiles Files { get; init; }             // pick open, save and export paths
    public required IEditorSettingsStore Settings { get; init; }  // load and persist EditorSettings
    public required IEditorFeedback Feedback { get; init; }       // errors, warnings, operation progress
    public Func<IntPtr> ClipboardOwner { get; init; } = () => IntPtr.Zero;
    public Action<Action> Post { get; init; } = MessageLoop.BeginInvoke;
    public Func<Control?>? FocusedControl { get; init; }          // null: the workspace's window's own
}

public sealed class ImageEditorSession : IAsyncDisposable
{
    public static ImageEditorSession Create(EngineRuntime engine, EditorHost host, EditorSessionOptions? options = null);
    public EditorCommandTable Commands { get; }                    // ids, labels, default and effective chords
    public Task<EditorDocument> OpenAsync(string path, CancellationToken ct = default);
    public EditorDocument Create(NewDocumentSpec spec);
    public Task<EditorDocument?> PasteAsNewAsync(CancellationToken ct = default);
    public Task SaveAsync(EditorDocument document, string path, CancellationToken ct = default);   // .dfp
    public Task ExportAsync(EditorDocument document, CancellationToken ct = default);             // Export As dialog
    public IDisposable SuspendShortcuts();                         // for a host's chord-capture UI
}

public sealed class ImageEditorWorkspace : Control
{
    public ImageEditorWorkspace(ImageEditorSession session);
    public EditorDocument? ActiveDocument { get; set; }
    public bool TryHandleKey(KeyChord chord);
    public bool IsTextInputActive { get; }
    public EditorStatus Status { get; }                            // zoom, size, pointer, progress, for a host status bar
}
```

- **`EditorDocument`** is today's `DocumentWorkspace` with its `IDocumentSurface`: title, path, dirty flag, view state
  and a `Closing`/`CloseAsync` pair. A host holds the list of open documents; the editor holds none.
- **`EditorSessionOptions`** carries `ShowDevelop` (default true), the develop presets folder and its starter-pack
  source (darkfoto passes today's `Presets/Develop` under its profile and `starter-presets/develop`), and the export
  preset store's path (default derived from `ApplicationName`, §3.5).
- **Session-held state:** `ToolManager` and tool option view-models, foreground and background colours, the clipboard
  service over the host's owner window, the develop and export preset stores, the inpaint runner, and the command
  table.
- **Workspace-held state:** the canvas and rulers, rail, options bar, panel region and its layout controller, and the
  per-document view-models (Layers, History, Properties) rebuilt when `ActiveDocument` changes — today's
  `OnActiveDocumentChanged`, unchanged in order and behaviour.
- **What a workspace does not draw:** the menu bar, the tab strip and the status bar. A host builds its menu from
  `session.Commands` and its own commands, and its status bar from `workspace.Status`.

### 3.3 Settings

The editor owns an `EditorSettings` family: tool options and every sub-record of §1.3, quick mask, the ruler unit and
the editor's view settings, panel layout, and export defaults. `IEditorSettingsStore` exposes `Current`, `Update(Func<
EditorSettings, EditorSettings>)` and a `Changed` event; tool option view-models persist through it instead of through
`PreferencesStore`. darkfoto's `DarkfotoSettings` keeps every member name, typed by the editor's records,
and adapts `PreferencesStore` to `IEditorSettingsStore`, so `settings.json` keeps its shape. darkfoto's JSON context
lists the editor's records, which works across assemblies under source generation. Host-only settings stay in
darkfoto: performance, files, autosave, interface theme, session, colour working profile and AI.

### 3.4 Commands and keys

- `CommandId` splits. `EditorCommandId` takes the tool, tool-adjacent, edit, history, clipboard, selection, transform,
  layer, image, view and develop members; darkfoto keeps New, Open, Save, Save As, Export As, Close, Exit and its
  window and tab commands; its Export As command calls `session.ExportAsync`, and its New calls the editor's New
  dialog through `session.Create`. Each editor command keeps its name, label, scope and default chord.
- Shortcut overrides stay keyed by command name, so darkfoto's persisted rebindings apply after the split. A host
  passes overrides in; darkfoto's Preferences page lists its own commands and the session's together.
- `workspace.TryHandleKey(chord)` runs the editor's resolver with the text-input predicate it uses today (the
  focused control from `EditorHost.FocusedControl`, or the window's, plus the active tool's typed-character claim)
  and returns whether it acted. darkfoto calls it from its one `PreviewKeyDown` handler with its own chords; a
  modder-shaped host calls it only while the image tab is active, after its own app chords. `IsTextInputActive` lets
  a host keep its own bare-letter chords out of the type tool's way.
- `session.SuspendShortcuts()` replaces the Preferences page's direct use of the router during chord capture.
- Key-up (Space released after a temporary pan) already arrives through `CanvasControl.OnKeyUp` (`Canvas/
  CanvasControl.cs:300`) and needs no host routing.

### 3.5 D-IM14 in the engine

- `EngineOptions.ApplicationName` (default `"darkraise-imaging"`) accepts ASCII letters, digits and hyphens and throws
  `ArgumentException` otherwise, since it becomes a path segment and part of variable names.
- From it: the recovery root `%LOCALAPPDATA%\{name}\recovery` and its override variable `{NAME}_RECOVERY_ROOT`; the
  scratch prefix `{name}-scratch-`, which `StorageHygiene` matches; the export preset path `%APPDATA%\{name}\
  export-presets.json`; worker threads `{name}-worker-{i}`. `{NAME}` is the name uppercased with hyphens as
  underscores, so `darkfoto` gives today's `DARKFOTO_RECOVERY_ROOT` and the default gives
  `DARKRAISE_IMAGING_RECOVERY_ROOT`.
- `VerificationHooks.Configure(string applicationName)` is a public static that reloads `{NAME}_MARKS`,
  `{NAME}_CRASHPOINT` and `{NAME}_FAULT` and sets the fail-fast text. Before any call the hooks read the default name's
  variables. darkfoto calls it first thing in `SmokeRunner.Run`, `dfverify` and GuiVerify's host, before any hook can
  fire. `EngineRuntime` does not call it: the hooks are process-wide, one engine's name should not silently change
  another's.
- The framework's imaging tests and test helpers move to the default name's strings. That rewrites
  `TestRecoveryRootInitializer`, `TempHygiene` and the `ResetForTests` call sites. The same task closes register
  row 17 by correcting the stale darkfoto wording it lists in those two helpers and in `ParallelismCap.cs` and
  `DcpTestCorpus.cs`.
- darkfoto's `EngineOptionsFactory`, `dfverify` and GuiVerify pass `"darkfoto"`.

### 3.6 Phase 2a — untangle (darkfoto, plus §3.5 in the framework)

1. **§3.5 in the framework,** with its tests, then darkfoto passes `"darkfoto"` everywhere it builds options or
   configures the hooks.
2. **Settings** (§3.3): the editor-owned records move to an editor namespace inside `Darkfoto.App`; `Persist` takes
   `IEditorSettingsStore`; the round-trip test of §5.2 lands first, against a `settings.json` written by the pre-change
   build and committed as a fixture.
3. **Commands** (§3.4): the split, the override round-trip test, `TryHandleKey` and `SuspendShortcuts`.
4. **Cut the upward edges** of §1.3 and move the editor classes out of `Shell/`: `SourceContext` moves to the editor;
   `AdjustmentCoordinator.CommandFor` moves with the coordinator; `ChoicePromptDialog` takes its own choice enum and
   darkfoto maps `QuitChoice` onto it; Export As takes an `IEditorFeedback` progress sink instead of
   `OperationTracker`; `ClipboardReadResult` moves to the editor with the clipboard service, leaving darkfoto's
   `ClipboardInterop` as the transport; `EngineRecoveryPort`'s adoption reaches darkfoto's registry through a delegate
   darkfoto supplies, and the recovery prompt stays in darkfoto.
5. **Split `ShellWindowBuilder.Build`:** the editor half becomes `ImageEditorSession.Create` and the workspace
   constructor; darkfoto's half builds the window, menu, tab strip, welcome, status bar and drop target around them and
   sets `ActiveDocument` from `DocumentRegistry.ActiveChanged`.
6. **Create `src/Darkfoto.Editor`** (namespace `Darkfoto.Editor.*`, referencing `Darkraise.Imaging` and
   `Darkraise.Win32UI`, not `Darkfoto.App` and not `Darkfoto.Engine.Native`) and `tests/Darkfoto.Editor.Tests`.
   Tests are sorted per fact by what they build: one that needs only editor code moves; one that builds the shell
   (`ShellFixture`, `ShellWindowBuilder.Build`, darkfoto's composition) stays in `Darkfoto.App.Tests`, since it tests
   darkfoto as a host. Fixtures the moved tests read are sorted the same way, duplicating any both sides read, as
   step 1 did with hashes in `shared-assets.sha256`.
7. **The minimal host** (§5.2) in `Darkfoto.Editor.Tests`.

### 3.7 Phase 2b — move (into the framework)

- `src/Darkfoto.Editor` → `src/Darkraise.Imaging.Editor`, `tests/Darkfoto.Editor.Tests` →
  `tests/Darkraise.Imaging.Editor.Tests`, namespaces renamed, in a commit of renames and namespace edits only; a second
  commit applies csharpier at 130. Both join `Darkraise Framework.slnx`.
- darkfoto's projects reference `Darkraise.Imaging.Editor` through `DarkraisePath` and `Darkfoto.Editor` is deleted.
- The framework: `tools/test-imaging.sh` gains a `--project editor` argument that runs the editor suite shard by
  shard the same way, CI runs it, `publish.yml` packs the editor and runs its tests first (register row 19's gap
  is not repeated for the new assembly), `CHANGELOG.md` records the assembly, and `CLAUDE.md`'s principle 1a gains the
  editor's reference rule. `src/Darkraise.Imaging.Editor/README.md` maps the namespaces and shows a host.
- GuiVerify stays in darkfoto; its checks exercise the editor inside darkfoto's window.
- The modder references nothing new in step 2.

### 3.8 Plan shape

Two plans, one per phase, as step 1 had one per phase. The 2b plan is written after 2a lands, because its file list
and test sort are 2a's output. Each phase ends at a checkpoint where every check of §5.1 is green and the owner can
merge; 2a touches the framework only in its first task (§3.5), and both phases merge framework first.

## 4. Out of scope, deliberately

- **Step 3:** the modder adopting the editor, its formats as codec plug-ins, and the codec seam's signature probing,
  encoding and `FileFormat.Plugin` (step-1 spec §9.4).
- **Any change to what the editor does.** Nothing paints, opens, saves or responds to a key differently in darkfoto.
- **Promoting generic controls into `Darkraise.Win32UI`** (D-ED7).
- **Library mode** and the unused `ModeHost`, which stay in darkfoto as they are.
- **Register rows 9 and 10** (deferred in step 1), and darkfoto's open v0.36 register rows, which wait until 2a lands.

## 5. Verification

### 5.1 Equivalence, every phase

- Test counts are recorded per folder before and after; darkfoto's app tests plus the editor tests equal the
  pre-phase total plus the tests the phase adds.
- darkfoto's app suite passes in full, run folder by folder with free memory checked between folders (register
  row 15).
- Every GuiVerify check passes, and `verify-aot.ps1` publishes and runs the app and `dfverify`, smokes included.
- The framework's suite passes through `tools/test.sh`, the imaging suite through `tools/test-imaging.sh` shard by
  shard, and the editor suite through its runner.
- The modder builds and its regression shows no FAIL outside register row 8's five.
- darkfoto's tab-switch probe (`Diagnostics/TabSwitchProbe.cs`) and `develop.scrub` are measured against the
  pre-phase build in three alternating pairs and stay within 5%.

### 5.2 New tests

- **D-IM14:** with `"darkfoto"`, every derived string equals today's literal of §1.4; the default derives its own
  set; an invalid name throws; `VerificationHooks.Configure` reads the named variables and ignores the others.
- **Settings:** a `settings.json` written by the pre-change build loads, and re-saves to JSON equal to the fixture when
  both are parsed and compared.
- **Shortcuts:** persisted overrides for an editor command and a darkfoto command both apply after the split.
- **Keys:** the editor never subscribes to a window's key events (a test builds a workspace in an unrealized window
  and finds no handler), and `TryHandleKey` honours text-input suppression as `ShortcutManager` does today.
- **The minimal host:** a session and workspace built from an `EditorHost` of test doubles, with no darkfoto code,
  opens a document, runs a brush stroke, undoes it, switches `ActiveDocument` between two documents and saves a
  `.dfp`. It is the proof that the host contract is enough before the modder exists.
- **The editor's reference and grant guard** (§3.1).

### 5.3 What is not re-proven

A move cannot be mutation-swept meaningfully; the guard is that every test moves and passes, counted per folder.

## 6. Risks

- **Splitting `ShellWindowBuilder` is the risky step.** Wiring order, deferred panel builds and the teardown of event
  attachments all live in its 2,811 lines. The mitigation is that every full-shell test and every GuiVerify check
  stays in darkfoto and runs unchanged against the real window.
- **Settings and shortcut files.** A type change that altered the JSON shape would silently reset a user's tool
  options or rebindings; the round-trip tests of §5.2 land before the change.
- **The 2a window.** No darkfoto feature work runs while 2a is open, as in step 1.
- **Memory.** The full app suite has been killed under memory pressure; runs go folder by folder.
- **Merge order.** Framework first, then darkfoto, as in step 1. darkfoto's CI checks the framework out at `master`.
- **The editor's tests under the Win32UI rule.** Framework tests never create a real window handle; darkfoto's app
  tests already build against unrealized windows, and moved tests keep that discipline.

## 7. Definition of done

- Phases 2a and 2b are merged in both repositories (framework first), by the owner.
- Every check of §5.1 is green after 2b, and the counts are recorded.
- `Darkfoto.Editor` no longer exists; darkfoto's app holds only its shell; `Darkraise.Imaging.Editor` references only
  .NET, `Darkraise`, `Darkraise.Win32UI` and `Darkraise.Imaging`.
- No darkfoto string remains in `Darkraise.Imaging` outside the `.dfp` mime type and the `Dfp*` format names.
- darkfoto's `CHANGELOG.md` records the move under `Unreleased`; the framework's records the new assembly.
- The programme register's rows 2 and 17 are `done`, and row 3 is `open`.
