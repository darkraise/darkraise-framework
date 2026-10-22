# Darkraise.Imaging.Editor — the embeddable image editor

**Written 2026-10-06**, from a read of darkfoto at `caf37dde` (its `main`), darkraise-framework at `edadff97` (its
`master`) and darkraise-modder's E6 editor as hosted today. Designed in conversation with the owner, who approved
every section before this draft was written.

**Revised the same day, after an adversarial review** (Fable) that checked every claim against the three
repositories. It found the inventory accurate to the line and D-ED1 to D-ED3 sound, and found eight majors, eleven
minors and five nits, all in the shell/editor sort, the host contract and the test plan. None needed the owner: D-ED9
and D-ED10 are the two choices the review forced. §8 records what changed.

**Programme.** Step 2 of three (`docs/superpowers/specs/2026-10-05-imaging-engine-design.md` §0; register
`docs/superpowers/registers/2026-10-05-imaging-programme.md` row 2). Step 1 moved darkfoto's engine into the framework
as `Darkraise.Imaging`. This step moves darkfoto's editor — canvas, tool rail, tools, options bar, panels and editing
dialogs — into the framework as `Darkraise.Imaging.Editor`, hosted through interfaces, with darkfoto's shell as its
first host. Step 3, the modder replacing its E6 editor with this one, is its own spec.

**Standing constraints,** inherited from step 1: everything builds under Native AOT with zero warnings; darktable is
GPL-3.0 and is not read; `Darkraise` itself stays BCL-only; Windows system DLLs are allowed and third-party native
libraries are not (LibRaw and libwebp stay in darkfoto behind the step-1 seams); after a move the framework grants
internals to no darkfoto assembly (step-1 D-IM13).

## 1. What is there

### 1.1 darkfoto's app layer

`src/Darkfoto.App` is 246 files and about 44,800 lines (`net10.0-windows`, `PublishAot`), referencing
`Darkraise.Imaging`, `Darkfoto.Engine.Native` and `Darkraise.Win32UI`, with `InternalsVisibleTo`
`Darkfoto.App.Tests`. darkfoto pins package versions centrally (`Directory.Packages.props`).

| Folder | Files | Lines | Role |
|---|---|---|---|
| `Shell/` | 53 | 12,010 | window, menu, tabs, welcome, status bar — and much of the editor's wiring (§1.3) |
| `Panels/` | 30 | 9,090 | Layers, History, Properties, Color, Adjustments, Develop panels; curve, histogram, gradient-stop controls |
| `Tools/` | 31 | 6,156 | tool controllers, `ToolManager`, tool option view-models |
| `Dialogs/` | 28 | 5,515 | New, Image Size, Canvas Size, Fill, Rotate, Gradient Editor, Export As, Text prompt; and the shell's Preferences, Recovery, Unsaved Changes and Choice prompts |
| `Canvas/` | 14 | 3,295 | `CanvasControl`, `DocumentWorkspace`, rulers, guides, marching ants, zoom ladder |
| `Ports/` | 37 | 3,224 | port interfaces (`IDocumentSurface` and 16 sub-ports) and their engine adapters |
| `Services/` | 13 | 2,055 | `PreferencesStore`, `DarkfotoSettings`, recents, clipboard, `OperationTracker`, diagnostics |
| `Preferences/` | 13 | 1,073 | the Preferences dialog's page view-models |
| `Input/` | 9 | 754 | `CommandId`, `CommandDispatcher`, `ShortcutTable`, `ShortcutResolver`, `ShortcutManager`, `TextInputFocus` |
| `Diagnostics/`, `Startup/`, `Develop/`, `Controls/`, `Mvvm/` | 16 | 1,541 | crash dumps and logs; single instance and file associations; develop crop; value fields and rows; `ObservableObject` |

### 1.2 One canvas for every document

darkfoto has **one** canvas, tool rail, options bar and panel region for the whole window. `ShellWindowBuilder.Build`
(`Shell/ShellWindowBuilder.cs:196`) creates them once (`new CanvasControl()` `:244`, `PanelRegionView.Build()` `:993`,
`new ToolManager(` `:1455`), and the tab strip is a content-less `TabControl` projected from `TabStripModel`. On each
tab switch `OnActiveDocumentChanged` (`:2404-2622`, subscribed `:2624`) cancels a gesture in progress, points the
canvas at the incoming document (`canvas.Workspace = incoming`, `:2433`), rebuilds the Layers, History and Properties
view-models from the document's ports in deferred closures, refits the view and moves the menu's history
subscription. Tools reach the active document through lazy getters (`() => shell.Documents.Active?.Surface.Paint`,
`:1457-1496`). `DocumentWorkspace` (`Canvas/DocumentWorkspace.cs`) holds per-document state: the `IDocumentSurface`,
view transform, frame source, dirty flag and view mode (`DocumentViewMode`, Layers or Develop, `:146`). `ModeHost` is
constructed and never used outside its own tests.

### 1.3 Where the editor reaches the shell

The editor folders reach no live engine object except through `Ports/`, and no `Darkfoto.Engine.Native`, `Startup`,
`Diagnostics`, `AppServices` or `DarkfotoTheme` type. They do import engine value and command types (Tools 24 of 31
files, Panels 25 of 30, Canvas 11 of 14, Dialogs 16 of 28), which is fine: the engine is in the same repository. The
edges that must be cut are into darkfoto's shell.

**Settings.** `ToolOptionsViewModel.Persist(PreferencesStore)` (`Tools/ToolOptionsViewModel.cs:15`) and its eleven
overrides (`:84,193,222,276,328`, `BucketOptionsViewModel.cs:66`, `CropOptionsViewModel.cs:99`,
`GradientOptionsViewModel.cs:113`, `ShapeOptionsViewModel.cs:169`, `TextOptionsViewModel.cs:152`,
`TransformOptionsViewModel.cs:171`) write tool options straight into `DarkfotoSettings` records (`ToolOptionsSettings`,
`BrushOptions`, `CloneToolOptions`, `SpotHealToolOptions`, `WandOptions`, `MoveOptions`, `BucketOptions`,
`CropOptions`, `GradientOptions` and its stop records, `ShapeOptions`, `TextOptions`, `QuickMaskSettings`;
`Services/DarkfotoSettings.cs:355-698`). `PanelLayoutController` takes `PreferencesStore` and reads
`PanelLayout.Order` in its constructor (`Shell/PanelLayoutController.cs:20-24`). `RulerUnit` reaches
`Canvas/RulerScale.cs` and `Canvas/RulerControl.cs`. Several editor records carry `[JsonConverter]` attributes naming
`LenientEnumConverter<T>`, which is `internal` (`Services/LenientEnumConverter.cs:16`; attributes at
`DarkfotoSettings.cs:289,349,351,543,562,568,619,682`); without it an unknown enum name quarantines the whole
`settings.json` (`:7-14`).

**Commands, menus and keys.** `CommandId` (`Input/CommandId.cs`) is one enum for shell and editor commands alike;
`ToolManager` and `IToolController`'s `ToolGroup` (`Tools/ToolManager.cs:293-328`), `AdjustmentsPanelView` and
`LayersPanelView` consume it. One `CommandDispatcher` holds every id. The menu reads `dispatcher.CanExecute`
(`Shell/MenuBarBuilder.cs:11-20`) and is refreshed by editor-side events: layer selection
(`ShellWindowBuilder.cs:2359`), history (`:2401`), `inpaints.Changed` (`:1405`), `RestoreAvailabilityChanged`
(`:1671`), transform begin and end (`:1556,1567`), panel open and close (`:1256-1298`) and mask operations (`:929`).
Two mask rows change their label from editor state (`:1226-1237`), and `QuickMaskOn` and the panel checkmarks come from
editor state (`:1162-1195`); the `TogglePanel*` commands act on the panel region (`:1060-1110`).
`ShortcutResolver.Resolve` resolves overrides across the whole table, so an override claims a chord before any
default, another command's included (`Input/ShortcutResolver.cs:32-61`); the Shortcuts page builds its conflict map
from that one table (`Preferences/ShortcutsPreferencesViewModel.cs:181-221`) and the cheat sheet reads one `Effective`
list (`ShellWindowBuilder.cs:1721`). `ShortcutManager.Attach` hooks `Window.PreviewKeyDown`
(`Input/ShortcutManager.cs:93`); its text-input predicate combines the focused control with
`tools.ActiveToolConsumesTypedCharacters` (`ShellWindowBuilder.cs:2214-2225`); its active scope is Develop while a
develop session runs (`:2236-2239`); a modal guard (`window.Children.OfType<ModalDialog>()`, `:2242`) gates the
unavailable report (`ShortcutManager.cs:156-163`); GuiVerify waits on its `DispatchCount` (`:82-90,153`). The
Preferences page's chord capture suspends the router through a second `PreviewKeyDown` hook (`:1729-1745`).

**The status line.** Editor code writes `statusModel.Message` throughout: the tool report sink (`:1497`), the inpaint
runner (`:1402`), quick mask (`:1518,1828`), free transform (`:1544`), the selection, clipboard and document
registrars (`:1599,1629,1647`), Fill (`:1436`), and `Unavailable.Message` with a reason read from editor state
(`:1573-1589`).

**The document list.** `DevelopSessionCoordinator` takes `DocumentRegistry` and follows its `CollectionChanged` and
`ActiveChanged` so it can hold a develop session per background document (`Shell/DevelopSessionCoordinator.cs:55,
90-92,334-336,674`). `ToolOptionsBarView`'s `DocumentViewSwitch` takes the registry and subscribes to
`ActiveChanged` (`Shell/ToolOptionsBarView.cs:32,161,252`). `InpaintRunner` is hooked into `Documents.BeforeClose`.

**Other shell types in editor code.** `Canvas/DocumentWorkspace.cs:37` uses `SourceContext` (`Shell/OpenRouter.cs:18`);
`Panels/AdjustmentsPanelView.cs:63` calls `AdjustmentCoordinator.CommandFor`; `OperationTracker` (`Services/`) is
taken by Export As (`Dialogs/ExportAsDialog.cs:38`), `InpaintRunner` (`Shell/InpaintRunner.cs:17`),
`EditInEditorCommand` (`:63`), `PasteFilesCommand` (`:61`) and `StatusBarViewModel` (`:28`);
`Ports/IDocumentCreatePort.cs:27` and `Ports/EngineAdapters.cs:677` use `ClipboardReadResult`
(`Services/ClipboardService.cs:27`); `Ports/RecoveryAdapters.cs:20,39` uses `DocumentRegistry` and
`DocumentAdoptionGuard`. `Controls/CanvasFocus.Return` is a process-wide static set by the builder (`:1869`).
`TextPromptDialog`, the one prompt the editor uses (`Panels/DevelopPanelView.cs:719,737`), finds its window by a
private walk because `Control.FindOwnerWindow` is framework-internal (`:760-766`); every other editor dialog takes a
`ContainerControl host`.

**The `Shell/` classes, sorted.** By the host-owns-lifecycle rule (D-ED4):

| Goes to the editor | Stays in darkfoto | Splits |
|---|---|---|
| `ToolRailView`, `ToolOptionsBarView`, `PanelRegionView`, `PanelLayoutController`, `AdjustmentCoordinator`, `AdjustmentSelectionBinder`, `AddAdjustmentLayerCommand`, `DevelopSessionCoordinator`, `DevelopCommandRegistrar`, `EditInEditorCommand`, `FreeTransformController`, `InpaintRunner`, `SelectionCommandRegistrar`, `ClipboardCommandRegistrar`, `PasteFilesCommand`, `PlaceFileCommand` | `SaveCoordinator` (registers Save, Save As and Export As and records recents, `Shell/SaveCoordinator.cs:60-79`), `DropController` (`:228`, takes `OpenRouter`), `NewFromClipboardCommand` (`:65-66,181`, adds to the registry), `StatusBarViewModel` and `StatusBarView`, and every other `Shell/` class | `DocumentCommandRegistrar` (`Shell/DocumentCommandRegistrar.cs:39-53`): New Document to darkfoto, Canvas Size and the image commands to the editor. `SaveCoordinator`'s write-with-progress flow becomes the session's `SaveAsync`; its commands, pickers and recents stay. |

`ChoicePromptDialog` is darkfoto's alone (`Shell/DarkfotoApplication.cs:134`, `Shell/UnsavedChangesConfirmation.cs:57`).
File pickers are already delegates (`pickFile`, `pickSavePath`, `pickExportPath`) injected into
`ShellWindowBuilder.Build`. Host code uses three editor controls: `StatusBarView` builds its zoom cell from
`ValueField` and `ValueFormat` (`Shell/StatusBarView.cs:39-63`), and the Preferences dialog calls `FormLayout.Apply`
(`Dialogs/PreferencesDialog.View.cs:92`).

### 1.4 The engine's darkfoto strings (D-IM14)

Step 1 moved these unchanged and recorded making them host-supplied as a step-2 item:

| Where (`src/Darkraise.Imaging/`) | String | Controls |
|---|---|---|
| `Recovery/RecoveryManager.cs:429-430` | `DARKFOTO_RECOVERY_ROOT`; `%LOCALAPPDATA%\darkfoto\recovery` | recovery root (darkfoto never sets `RecoveryDirectory`) |
| `Memory/ScratchFile.cs:28`, `Recovery/StorageHygiene.cs:13` | `darkfoto-scratch-` | scratch file names and the hygiene sweep's matcher |
| `Formats/Export/ExportPresetStore.cs:16` | `%APPDATA%\darkfoto\export-presets.json` | export presets (darkfoto uses the default, `ShellWindowBuilder.cs:327`) |
| `Scheduling/WorkerPool.cs:21` | `darkfoto-worker-{i}` | worker thread names |
| `Diagnostics/VerificationHooks.cs:35,66-68` | `DARKFOTO_MARKS`, `DARKFOTO_CRASHPOINT`, `DARKFOTO_FAULT` | test marks, crash and fault injection |

`VerificationHooks` is static and loads its variables in its static constructor (`:18`); darkfoto calls `Mark` before
any engine exists (`Program.cs:38`), and darkfoto's `CrashInjectionRunner` sets `DARKFOTO_CRASHPOINT` for its victim
process (`tests/Darkfoto.Verification.Core/CrashInjectionRunner.cs:170`). darkfoto builds `EngineOptions` in 47 code
files besides `EngineOptionsFactory` (`TabSwitchProbe`, GuiVerify's `RecoveryCrashVictim`, 14 bench rows, 3 Benchmarks
files, about 25 App.Tests files). The framework's testing library hard-codes darkfoto too: `TempHygiene` reads
`DARKFOTO_RECOVERY_ROOT` (`tests/Darkraise.Imaging.Testing/TempHygiene.cs:68`), darkfoto container names (`:76-83`),
an owned-name regex `^(?:darkfoto|df)-` (`:97`) and a `darkfoto-guiverify-` evidence rule (`:111`); its callers are
darkfoto's (`tests/Darkfoto.App.Tests/TempHygieneInitializer.cs:24`, `tests/Darkfoto.GuiVerify/
RecoveryRootInitializer.cs:53`, and `dfverify`). The imaging tests use `darkfoto-` temp prefixes and write
`darkfoto-scratch-*.dat` literals that `StorageHygiene` must match (`Recovery/HygieneTests.cs:30,32,305,308`,
`Recovery/HygieneFixtures.cs:55,90`, and about ten more files). The `.dfp` mime type `application/x-darkfoto`
(`DfpReader.cs:33`, `DfpWriter.cs:15,82`) is format and never changes.

### 1.5 The tests

`tests/Darkfoto.App.Tests` (xUnit v3 under Microsoft Testing Platform, references `Darkfoto.App`,
`Darkfoto.Benchmarks` and `Darkfoto.GuiVerify`) holds about 1,463 facts in the editor folders (Canvas 205, Controls
16, Develop 20, Dialogs 182, Input 56, Panels 497, Ports 97, Tools 389, Mvvm 1) and about 1,061 in the shell folders
(Shell 801, Services 140, Preferences 80, Startup 14, Diagnostics 25, Desktop 1). The folders do not sort cleanly:
about 444 Shell facts test editor behaviour, about 63 Dialogs facts test shell dialogs, and Services holds the
editor-bound `ClipboardServiceTests` (37) and `SettingsNormalizationTests` (36). About 31 test files build the whole
shell (`ShellWindowBuilder.Build`, `ShellFixture`, `ShellTestHost` or `ShellComposition`). Staying full-shell tests
drive editor internals (`Handle*` and `*ForTest` members) 389 times in 47 files, e.g. `Shell/GuideGestureTests.cs`,
`Shell/DevelopSessionTests.cs`, `Shell/ShellQuickMaskTests.cs`; `CanvasControl`'s `Handle*` twins are internal by
design (`Canvas/CanvasControl.cs:280-306`). Every `Fakes/*.cs` is public and implements editor ports
(`Fakes/FakeDocumentSurface.cs:17,209`), used by 39 Shell test files and by the editor-folder tests;
`ThemeInitializer` reads `DarkfotoTheme.Density` (`ThemeInitializer.cs:16-18`). `tests/Darkfoto.GuiVerify` has 58
checks, all inside darkfoto's full window; 31 of their files reference `CommandId` or `ShortcutTable`, and
`Verification/DeadCommandRatchetTests.cs:38-50` and `Input/ShortcutScopeInventoryTests.cs:19-25` enumerate one id
set. `Diagnostics/TabSwitchProbe.cs:19-26` times `Activate()` to first frame with no canvas and never runs
`OnActiveDocumentChanged`. Register row 15 records that the last full app-suite run was killed under memory pressure.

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
  Export As, and the text prompt they use). Develop is managed code over `Darkraise.Imaging`; opening a raw file needs
  a raw decoder, which the host gives the engine through step 1's `EngineOptions.RawDecoder`. A session option lets a
  host hide Develop. Rejected: keeping Develop in darkfoto, which needs a new mode-and-panel extension seam whose only
  consumer is darkfoto; and moving only what the modder needs, which splits the editor along a line the code does not
  mark.
- **D-ED3 — Untangle inside darkfoto, then move (owner's choice).** Phase 2a makes the editor a darkfoto project of
  its own, so the compiler proves it no longer reaches the shell; phase 2b moves that project as renames only. This
  mirrors step 1's D-IM4. Rejected: moving first (the framework cannot reference darkfoto), and writing a fresh editor
  API and porting onto it (two editors coexist and behaviour drifts).
- **D-ED4 — The host owns the document lifecycle.** New, Open, Save, Save As, Export As, Close and Exit are host
  commands, because "Save" means a `.dfp` in darkfoto and a TEX or GI file in the modder. The editor provides the New
  dialog, opening, the `.dfp` write with progress and the Export As dialog as session services those commands call.
  The host decides the order of documents and which is active; the session tracks the documents it created, because
  develop sessions and inpaint lanes live per document (§3.2).
- **D-ED5 — The host routes keys, one resolver decides.** The editor never hooks a window. Shortcut rows from both
  halves are resolved together, once, so override precedence and conflict detection behave as today; the editor then
  matches keys against its own resolved bindings (§3.4).
- **D-ED6 — D-IM14 by an application name with a neutral default.** Every string of §1.4 derives from an application
  name whose default is `"darkraise-imaging"`. darkfoto sets `"darkfoto"`, so its users' files stay where they are.
  A required member was rejected: 285 `new EngineOptions` sites in 162 files would change for no behaviour.
- **D-ED7 — The editor's generic controls stay internal, with three exceptions.** `ControlRow`, `PanelSlider`,
  `ColorSquareControl`, `CurveEditorControl`, `GradientStopStrip` and the histogram painter stay internal to
  `Darkraise.Imaging.Editor`. `ValueField`, `ValueFormat` and `FormLayout` are public, because darkfoto's status bar
  and Preferences dialog use them (§1.3). Promoting any of them into `Darkraise.Win32UI` is a separate change and
  brings that library's demo-entry rule with it.
- **D-ED8 — The editor's quality bar is step 1's.** `Darkraise.Imaging.Editor` and its test projects carry D-IM9's
  settings (`Nullable`, `ImplicitUsings`, `LangVersion latest`, `AllowUnsafeBlocks`, `TreatWarningsAsErrors`,
  `AnalysisLevel latest-recommended`) and `IsAotCompatible`; the library is packable; the tests run on xUnit v3 under
  Microsoft Testing Platform; moved code takes csharpier at 130 in a commit of its own (D-IM10).
- **D-ED9 — darkfoto's tests reach the editor through a public testing library.** The full-shell tests that stay in
  darkfoto drive editor internals today, and after 2b the editor may not grant internals to a darkfoto assembly. So the
  editor grants internals to its own testing library, `Darkraise.Imaging.Editor.Testing` (in 2a,
  `Darkfoto.Editor.Testing`), which exposes public drivers over those seams (inject a pointer or key into a canvas,
  press a panel's buttons, read a tool's state) and holds the shared fakes (§1.5) and a theme initializer. darkfoto's
  app tests and the editor's tests both reference it; the shipping editor exposes no test surface. This mirrors
  `Darkraise.Imaging.Testing`. Rejected: making the `Handle*` and `*ForTest` members public on the shipping types,
  and moving every internals-using full-shell fact into the editor's tests, which would stop testing darkfoto's wiring.
- **D-ED10 — The application name is set once per process, and can be overridden per engine.** A static
  `ImagingProcess.Configure(applicationName)` sets the default for every `EngineOptions` built afterwards and
  reloads `VerificationHooks`; `EngineOptions.ApplicationName` overrides it for one engine. darkfoto calls it at the
  start of each of its processes and in each test assembly's module initializer, which covers its 47 files that build
  options without touching them. Rejected: setting `ApplicationName` at every darkfoto site, which a forgotten site
  would silently send to the neutral recovery root, outside darkfoto's recovery-root protection.

## 3. Design

### 3.1 Assemblies

| Project | Repository | References | Notes |
|---|---|---|---|
| `src/Darkraise.Imaging.Editor` | framework (2b; `src/Darkfoto.Editor` in darkfoto during 2a) | `Darkraise.Imaging`, `Darkraise.Win32UI` (and through it `Darkraise`) | `net10.0-windows`, packable, `[assembly: SupportedOSPlatform("windows")]`, `InternalsVisibleTo` its testing library and its tests only |
| `tests/Darkraise.Imaging.Editor.Testing` | framework (2b; `tests/Darkfoto.Editor.Testing` during 2a) | the editor, `Darkraise.Imaging.Testing` | drivers, fakes, theme initializer (D-ED9); `IsAotCompatible`, since `dfverify` publishes AOT and may reference it |
| `tests/Darkraise.Imaging.Editor.Tests` | framework (2b; `tests/Darkfoto.Editor.Tests` during 2a) | the editor, its testing library | xUnit v3 1.0.0 and MTP 1.9.1: central versions in 2a, pinned in the project file from 2b as the imaging tests are |

A guard test reads the built editor assembly's references and fails on anything but .NET, `Darkraise`,
`Darkraise.Win32UI` and `Darkraise.Imaging`, and fails if the editor grants internals to any assembly but its testing
library and its tests. The darkfoto names (`Darkfoto.Editor.*`) map to `Darkraise.Imaging.Editor.*` in 2b, folder for
folder.

### 3.2 The public surface

Signatures are illustrative; the plan fixes them from today's call sites without changing what the editor does.

```csharp
public sealed record EditorHost
{
    public required IEditorFiles Files { get; init; }             // pick a file to open or place; save and export paths
    public required IEditorSettingsStore Settings { get; init; }  // load and persist EditorSettings (§3.3)
    public required IEditorFeedback Feedback { get; init; }       // errors and warnings
    public Func<IntPtr> ClipboardOwner { get; init; } = () => IntPtr.Zero;
    public Action<Action> Post { get; init; } = MessageLoop.BeginInvoke;
    public Func<Control?>? FocusedControl { get; init; }          // null: the workspace's window's own
    public Func<ContainerControl?>? DialogHost { get; init; }     // null: the workspace's owning window
    public Func<bool>? IsModalOpen { get; init; }                 // null: a ModalDialog child of the dialog host
}

public sealed class ImageEditorSession : IAsyncDisposable
{
    public static ImageEditorSession Create(EngineRuntime engine, EditorHost host, EditorSessionOptions? options = null);
    public EditorCommandTable Commands { get; }
    public OperationTracker Operations { get; }                    // the host's progress cell reads the same instance
    public IReadOnlyList<EditorDocument> Documents { get; }        // created by this session, in creation order
    public event EventHandler<EditorDocument>? DocumentAdded;
    public Task<OpenResult> OpenAsync(string path, CancellationToken ct = default);   // opened, needs develop, failed
    public Task<EditorDocument?> ShowNewDocumentDialogAsync(CancellationToken ct = default);
    public Task<EditorDocument?> NewFromClipboardAsync(CancellationToken ct = default);
    public EditorDocument Adopt(IDocumentSurface surface, SourceContext source);       // recovery and other host paths
    public Task SaveAsync(EditorDocument document, string path, CancellationToken ct = default);   // .dfp, with progress
    public Task ShowExportDialogAsync(EditorDocument document, CancellationToken ct = default);
    public IDisposable SuspendShortcuts();                         // the editor's half; the host suspends its own
}

public sealed class ImageEditorWorkspace : Control
{
    public ImageEditorWorkspace(ImageEditorSession session);
    public EditorDocument? ActiveDocument { get; set; }
    public event EventHandler? ActiveDocumentChanged;
    public bool TryHandleKey(KeyChord chord);
    public bool IsTextInputActive { get; }
    public int DispatchCount { get; }
    public EditorStatus Status { get; }
    public EditorPanels Panels { get; }                            // show, hide and IsShowing per panel
}
```

- **`EditorDocument`** is today's `DocumentWorkspace` with its `IDocumentSurface`: title, path, dirty flag, view
  transform, `ViewMode` (Layers or Develop), and `CloseAsync` with `Closing` and `Closed` events. The session removes
  a document from `Documents` when it closes. `SourceContext` moves to the editor with it.
- **`OpenResult`** carries today's `OpenRouter` outcomes (`Shell/OpenRouter.cs:20-26,52-60`): the document, whether it
  opened for Develop, or the failure. darkfoto's `OpenRouter` keeps its funnel, de-duplication and recents and calls
  `OpenAsync`.
- **`EditorSessionOptions`** carries `ShowDevelop` (default true), the develop presets folder and, optionally, a
  starter-pack folder the session seeds from on first run (darkfoto passes today's `Presets/Develop` under its profile
  and `starter-presets/develop`, and the seeding moves from `ShellComposition.Create`, `Shell/ShellComposition.cs:
  164-173`, unchanged), and the export preset store's path (default derived from the application name, §3.5).
- **Session-held state:** `ToolManager` and the tool option view-models, foreground and background colours, the
  clipboard service over the host's owner window and darkfoto's `ClipboardInterop` transport (the transport moves with
  it; it is Win32 only), the develop and export preset stores, the inpaint runner (its lanes close with their
  document), `DevelopSessionCoordinator` (following `Documents` and each workspace's `ActiveDocumentChanged` instead
  of the registry), `OperationTracker`, and the command table.
- **Workspace-held state:** the canvas and rulers, rail, options bar (its `DocumentViewSwitch` follows
  `ActiveDocumentChanged`), panel region and its layout controller, `CanvasFocus.Return` (today a process-wide static,
  scoped to the workspace in 2a so one workspace per tab cannot steal another's focus), and the per-document
  view-models (Layers, History, Properties) rebuilt when `ActiveDocument` changes — today's `OnActiveDocumentChanged`,
  unchanged in order and behaviour.
- **`EditorStatus`** is observable and carries the zoom, document size, pointer position and the status `Message`.
  Every editor write to `statusModel.Message` (§1.3) goes to it; darkfoto's `StatusBarViewModel` mirrors it and adds
  its own messages.
- **What a workspace does not draw:** the menu bar, the tab strip and the status bar. darkfoto builds its menu from
  `session.Commands` and its own commands (§3.4), and its status bar from `workspace.Status` and `session.Operations`.

### 3.3 Settings

The editor owns an `EditorSettings` family: the tool-option records of §1.3 (`ToolOptionsSettings` and every
sub-record, `CloneToolOptions` and `SpotHealToolOptions` included), `QuickMaskSettings`, `RulerUnit` and the editor's
view settings, `PanelLayoutSettings`, and `ExportDefaultsSettings`. `IEditorSettingsStore` exposes `Current`,
`Update(Func<EditorSettings, EditorSettings>)` and a `Changed` event; the tool option view-models and
`PanelLayoutController` read and persist through it instead of through `PreferencesStore`. `LenientEnumConverter<T>`
moves to the editor and becomes public, and every `[JsonConverter]` attribute on a moved record stays, so an unknown
enum name still falls back rather than quarantining the file. darkfoto's `DarkfotoSettings` keeps every member name,
typed by the editor's records, and adapts `PreferencesStore` to `IEditorSettingsStore`, so `settings.json` keeps its
shape; darkfoto's source-generated JSON context lists the editor's records. Host-only settings stay in darkfoto:
performance, files, autosave, interface theme, session, colour working profile and AI.

### 3.4 Commands and keys

- **Two id sets, one key type.** `CommandId` splits. `EditorCommandId` takes the tool, tool-adjacent, edit, history,
  clipboard, selection, transform, layer, image, view, panel (`TogglePanel*`) and develop members; darkfoto keeps New,
  Open, Save, Save As, Export As, Close, Exit and its window and tab commands. Each keeps its name, label, scope and
  default chord. `CommandDispatcher`, `ShortcutResolver`, `ShortcutBinding`, `KeyChordText` and `CommandLabel` become generic
  over the command key and move to the editor (darkfoto's `ShortcutManager` stays and routes its half); each half owns its own dispatcher instance.
- **The command table.** `EditorCommandTable` exposes `Defaults` (the editor's shortcut rows), `IsRegistered(id)`,
  `CanExecute(id)`, `InvokeAsync(id)`, `Label(id)` (dynamic, for the two mask rows), `IsChecked(id)` (quick mask and
  the panel toggles) and an `AvailabilityChanged` event, raised wherever editor code calls `RefreshMenu` today
  (§1.3). darkfoto's `MenuBarBuilder` and `MenuBarRefresher` read both tables.
- **One resolution.** The host concatenates its own rows with `session.Commands.Defaults`, resolves once with its
  overrides through `ShortcutResolver` — so an override still claims a chord before any default, across both halves —
  and hands the editor its effective rows with `session.Commands.ApplyBindings(...)`. darkfoto's Shortcuts page and
  cheat sheet read the combined list. Overrides stay keyed by command name, so persisted rebindings apply after the
  split.
- **Key handling.** `workspace.TryHandleKey(chord)` matches only the editor's bindings, derives the active scope
  itself (Develop while a develop session runs), applies the text-input predicate it uses today (the focused control
  from `EditorHost.FocusedControl` or the window's, plus the active tool's typed-character claim), applies the modal
  guard through `EditorHost.IsModalOpen`, reports an unavailable command through `EditorStatus.Message`, counts
  dispatches in `DispatchCount`, and returns whether it acted. darkfoto's one `PreviewKeyDown` handler offers each key
  to its own bindings and then to the workspace; since resolution already gave every chord one owner, the order
  cannot change who wins. A modder-shaped host calls `TryHandleKey` only while an image tab is active. `IsTextInputActive`
  lets a host keep its own bare-letter chords out of the type tool's way.
- **Chord capture.** The Preferences page suspends both halves (`session.SuspendShortcuts()` and darkfoto's own).
- Key-up (Space released after a temporary pan) already arrives through `CanvasControl.OnKeyUp` (`Canvas/
  CanvasControl.cs:300`) and needs no host routing.

### 3.5 D-IM14 in the engine and its test support

- **The name.** `ImagingProcess.Configure(string applicationName)` (D-ED10) sets the process default;
  `EngineOptions.ApplicationName` (`string?`, default null = the process default) overrides it per engine. A name
  accepts ASCII letters, digits and hyphens and anything else throws `ArgumentException`, since it becomes a path
  segment and part of variable names. Before any `Configure`, the default is `"darkraise-imaging"`.
- **What derives from it:** the recovery root `%LOCALAPPDATA%\{name}\recovery` and its override variable
  `{NAME}_RECOVERY_ROOT`; the scratch prefix `{name}-scratch-`, which `StorageHygiene` matches; the export preset path
  `%APPDATA%\{name}\export-presets.json`; worker threads `{name}-worker-{i}`; and `VerificationHooks`' variables
  `{NAME}_MARKS`, `{NAME}_CRASHPOINT`, `{NAME}_FAULT` and its fail-fast text. `{NAME}` is the name uppercased with
  hyphens as underscores, so `darkfoto` gives today's strings exactly and the default gives `DARKRAISE_IMAGING_*`.
  `VerificationHooks`' static constructor still runs first and reads the default name's variables; `Configure`
  reloads them.
- **darkfoto's calls.** In `SmokeRunner.Run` after the crash-dump helper branch (`Program.cs:24-29`, which must not
  reach the engine) and before `TabSwitchProbe` and `--verify-smoke`, which both call `Mark`; at the start of
  `dfverify` and its `crashhost`; in GuiVerify's host; and in the module initializers of `Darkfoto.App.Tests`,
  `Darkfoto.Engine.Native.Tests`, `Darkfoto.Verification.Tests` and `Darkfoto.Editor.Tests`. The crash-injection
  runner keeps setting `DARKFOTO_CRASHPOINT`, which the configured victim reads.
- **`TempHygiene`.** `SweepInBackground(TempHygieneOptions)` takes the application name (default
  `"darkraise-imaging"`), extra owned prefixes, container directory names and an optional evidence pattern; darkfoto
  passes `"darkfoto"` with `"df"`, its containers and its `darkfoto-guiverify-` rule, so its sweep is unchanged.
- **The framework's tests.** Every `darkfoto-` and `df-` literal in `Darkraise.Imaging.Tests` and
  `Darkraise.Imaging.Testing` moves to the default name, enumerated by `rg` in the plan; that includes the
  `darkfoto-scratch-*.dat` literals `StorageHygiene` must match, `TestRecoveryRootInitializer` and the
  `ResetForTests` call sites. The same task closes register row 17 by correcting the stale darkfoto wording it lists in
  `TestRecoveryRootInitializer`, `TempHygiene`, `ParallelismCap.cs` and `DcpTestCorpus.cs`.
- `src/Darkraise.Imaging/README.md`'s paragraph on kept darkfoto strings (`:38-41`) is rewritten to describe the
  application name.

### 3.6 Phase 2a — untangle (darkfoto, plus §3.5 in the framework)

1. **§3.5 in the framework,** with its tests, then darkfoto's `Configure` calls and `TempHygieneOptions`.
2. **Settings** (§3.3): the editor-owned records and `LenientEnumConverter` move to an editor namespace inside
   `Darkfoto.App`; `Persist` and `PanelLayoutController` take `IEditorSettingsStore`. The round-trip test of §5.2
   lands first, against a `settings.json` written by the pre-change build, carrying an unknown enum name, and committed
   as a fixture.
3. **Commands and keys** (§3.4): the generic dispatcher and resolver, the id split, the command table with its
   availability, label and checked hooks, `TryHandleKey`, `SuspendShortcuts`, and the override round-trip test. The
   GuiVerify checks and the ratchets that enumerate ids (§1.5) are edited for the two id types, counted in the plan.
4. **Cut the remaining edges** of §1.3 and sort `Shell/` by its table: `SourceContext` and `OperationTracker` move to
   the editor; `AdjustmentCoordinator.CommandFor` moves with the coordinator; `ClipboardReadResult` moves with the
   clipboard service and its transport; `DevelopSessionCoordinator`, `DocumentViewSwitch` and `InpaintRunner` follow
   the session's documents and the workspace's active document instead of the registry; `EngineRecoveryPort`'s
   adoption calls a delegate darkfoto supplies and lands through `session.Adopt`, and the recovery prompt stays in
   darkfoto; `TextPromptDialog` and every editor dialog take the dialog host from `EditorHost.DialogHost`; editor
   status writes go to `EditorStatus`; `CanvasFocus.Return` becomes workspace-scoped; `SaveCoordinator`'s write flow
   becomes `session.SaveAsync` and `DocumentCommandRegistrar` splits.
5. **Split `ShellWindowBuilder.Build`:** the editor half becomes `ImageEditorSession.Create` and the workspace
   constructor; darkfoto's half builds the window, menu, tab strip, welcome, status bar and drop target around them and
   sets `ActiveDocument` from `DocumentRegistry.ActiveChanged`.
6. **Create `src/Darkfoto.Editor`, `tests/Darkfoto.Editor.Testing` and `tests/Darkfoto.Editor.Tests`** (namespaces
   `Darkfoto.Editor.*`). The editor references `Darkraise.Imaging` and `Darkraise.Win32UI`, not `Darkfoto.App` and not
   `Darkfoto.Engine.Native`. The testing library takes the fakes, the theme initializer (with the editor's own density
   constant, not `DarkfotoTheme`'s) and drivers over every internal seam the staying tests use (D-ED9). Tests are
   sorted per fact by what they build: a fact that needs only editor code moves; a fact that builds darkfoto's shell or
   composition stays in `Darkfoto.App.Tests` and reaches the editor through the testing library only. Fixtures the
   moved tests read are sorted the same way, duplicating any both sides read with hashes in `shared-assets.sha256`, as
   step 1 did.
7. **The minimal host** (§5.2) in `Darkfoto.Editor.Tests`.

### 3.7 Phase 2b — move (into the framework)

- `src/Darkfoto.Editor` → `src/Darkraise.Imaging.Editor`, `tests/Darkfoto.Editor.Testing` →
  `tests/Darkraise.Imaging.Editor.Testing`, `tests/Darkfoto.Editor.Tests` → `tests/Darkraise.Imaging.Editor.Tests`,
  namespaces renamed, in a commit of renames and namespace edits only; a second commit applies csharpier at 130. All
  three join `Darkraise Framework.slnx`; the test project pins its package versions.
- darkfoto's projects reference the editor and its testing library through `DarkraisePath`, and the three
  `Darkfoto.Editor*` projects are deleted.
- The framework: `tools/test-imaging.sh` gains `--project editor`, which switches the project path, the executable
  path and the namespace regex together and runs the editor suite shard by shard; CI runs it; `publish.yml` packs the
  editor and runs its tests before packing (register row 19's gap is not repeated for the new assembly);
  `CHANGELOG.md` records the assembly; `CLAUDE.md`'s principle 1a gains the editor's reference rule.
  `src/Darkraise.Imaging.Editor/README.md` maps the namespaces and shows a minimal host.
- GuiVerify stays in darkfoto; its checks exercise the editor inside darkfoto's window.
- The modder references nothing new in step 2.

### 3.8 Plan shape

Two plans, one per phase, as step 1 had one per phase. The 2b plan is written after 2a lands, because its file list
and test sort are 2a's output. Each phase ends at a checkpoint where every check of §5.1 is green and the owner can
merge; 2a touches the framework in its first task only (§3.5), and both phases merge framework first.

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
- **Time.** `develop.scrub` and a tab-switch timing over the real window — a GuiVerify measurement over two open
  pictures from tab click to the new document's first frame, which runs `OnActiveDocumentChanged` — are each measured
  against the pre-phase build in three alternating pairs. Each passes if its median is within 5% of the pre-phase
  median, or within the pre-phase build's own spread across its three runs when that is wider. `TabSwitchProbe` stays
  as the engine-side sanity row it is.

### 5.2 New tests

- **The application name:** with `"darkfoto"` configured, every derived string equals today's literal of §1.4; the
  default derives its own set; a per-engine name overrides the process one; an invalid name throws; after `Configure`,
  `VerificationHooks` reads the named variables and ignores the others; `TempHygiene` sweeps each name's files and
  leaves the other's.
- **Settings:** a `settings.json` written by the pre-change build, carrying an unknown enum name, loads, falls back on
  that name as today, and re-saves to JSON equal to today's re-save when both are parsed and compared.
- **Shortcuts:** persisted overrides for an editor command and a darkfoto command both apply after the split, and an
  override of one half's command that takes a chord defaulted in the other half wins, as today.
- **Keys:** the editor never subscribes to a window's key events (a test builds a workspace in an unrealized window
  and finds no handler), and `TryHandleKey` honours text-input suppression, the Develop scope and the modal guard as
  `ShortcutManager` does today.
- **The minimal host:** a session and workspace built from an `EditorHost` of test doubles, with no darkfoto code and
  no realized window (the framework's test rule), opens a document, runs a brush stroke, undoes it, switches
  `ActiveDocument` between two documents and saves a `.dfp`. It is the proof that the host contract is enough before
  the modder exists.
- **The guards:** the editor's reference and grant guard (§3.1). From 2a the editor grants internals only to its
  testing library and tests, so the compiler already stops darkfoto's app and app tests from reaching an internal;
  they use the public surface and the testing library's drivers.

### 5.3 What is not re-proven

A move cannot be mutation-swept meaningfully; the guard is that every test moves and passes, counted per folder.

## 6. Risks

- **Splitting `ShellWindowBuilder` is the risky step.** Wiring order, deferred panel builds and the teardown of event
  attachments all live in its 2,811 lines. The mitigation is that every full-shell test and every GuiVerify check
  stays in darkfoto and keeps running against the real window, with only the edits §3.6 step 3 counts.
- **Settings and shortcut files.** A type change that altered the JSON shape would silently reset a user's tool
  options or rebindings; the round-trip tests of §5.2 land before the change.
- **The testing library's drivers** are new code over old seams. A driver that does more than forward could change
  what a staying test proves; each driver is a one-line forward to the internal member it replaces.
- **The 2a window.** No darkfoto feature work runs while 2a is open, as in step 1.
- **Memory.** The full app suite has been killed under memory pressure; runs go folder by folder.
- **Merge order.** Framework first, then darkfoto, as in step 1. darkfoto's CI checks the framework out at `master`.
- **The editor's tests under the Win32UI rule.** Framework tests never create a real window handle; darkfoto's app
  tests already build against unrealized windows, and moved tests keep that discipline.

## 7. Definition of done

- Phases 2a and 2b are merged in both repositories (framework first), by the owner.
- Every check of §5.1 is green after 2b, and the counts are recorded.
- The `Darkfoto.Editor*` projects no longer exist; darkfoto's app holds only its shell; `Darkraise.Imaging.Editor`
  references only .NET, `Darkraise`, `Darkraise.Win32UI` and `Darkraise.Imaging`, and grants internals only to its
  testing library and tests.
- No darkfoto-named literal that the engine or its testing library reads or writes (paths, variables, thread and file
  names) remains in the framework, apart from the `.dfp` mime type and the `Dfp*` format names; the imaging README
  describes the application name.
- darkfoto's `CHANGELOG.md` records the move under `Unreleased`; the framework's records the new assembly.
- The programme register's rows 2 and 17 are `done`, and row 3 is `open`.

## 8. What the review corrected, and why it is recorded

1. **Major: the shell/editor sort contradicted D-ED4.** `SaveCoordinator`, `DropController`,
   `NewFromClipboardCommand` and `StatusBarViewModel` are host code and `DocumentCommandRegistrar` splits; §1.3 now
   sorts every `Shell/` class it names.
2. **Major: three editor classes follow the document registry.** The session now tracks the documents it creates
   (D-ED4), and `DevelopSessionCoordinator`, `DocumentViewSwitch` and `InpaintRunner` follow it; `PanelLayoutController`
   and five `OperationTracker` consumers were added, and the tracker moves to the editor.
3. **Major: the status line had no channel.** `EditorStatus.Message` carries every editor status write.
4. **Major: the menu could not be built or kept live.** The command table gained invocation, availability, dynamic
   labels and checkmarks; the dispatcher becomes generic and the panel toggles move to the editor.
5. **Major: two shortcut tables would have changed override precedence** and broken the Shortcuts page and cheat
   sheet. One resolution over both halves (D-ED5); `TryHandleKey` gained scope, modal guard and `DispatchCount`.
6. **Major: staying tests use editor internals, and after 2b no grant can reach them.** D-ED9's testing library.
7. **Major: shared fakes had no home.** They go in the same library.
8. **Major: `TempHygiene` would have stopped sweeping darkfoto's files.** It takes options naming the application.
9. Minors: the eleven `Persist` overrides; two missing tool records and the `internal` enum converter; `ChoicePrompt`
   is darkfoto's and the editor needs a dialog host; three controls host code uses stay public; 47 darkfoto files
   build options, so the name is set per process (D-ED10); GuiVerify and two ratchets enumerate ids; the tab-switch
   timing now measures the code it guards, with a noise rule; `CanvasFocus.Return` is static; the framework tests'
   darkfoto literals; New and the develop open outcome are session calls; the definition of done excludes comments.
10. Nits: `ToolGroup` uses `CommandId`; §1.5's counts are approximate; `Configure`'s place after the crash-dump
    branch; the test runner's three hard-coded names and darkfoto's central package versions; who seeds the starter
    presets.

It is recorded because findings 1, 2 and 4 would each have stopped phase 2a's step 4 or 5, findings 6 to 8 would have
left 2a red at step 6 or blocked 2b, and finding 5 would have shipped a change in which shortcut wins.

## 9. Amendments made while planning phase 2a

Planning read the code at the level a task needs, through four surveys of darkfoto (settings, commands and keys, the
window builder, the test infrastructure), and refined the design in ten places. None changes an owner decision
(D-ED1 to D-ED3); where they differ from the sections above, this section governs.

1. **Three plans, not two** (amends §3.8). Phase 2a splits into **2a-1, seams** — the application name, the settings
   seam, the commands' window hook, the namespace sort, the editor-layer architecture test and every upward edge cut
   — and **2a-2, extraction** — the session and workspace out of `ShellWindowBuilder`, `EditorStatus`, the dialog
   host, the save flow, the projects, the testing library, the test sort, the minimal host and the guards. 2a-2's
   plan is written after 2a-1 lands, because its instructions are line ranges in a `ShellWindowBuilder` that 2a-1
   edits. 2b follows 2a-2 as before. The plans are
   `docs/superpowers/plans/2026-10-06-imaging-2a1-seams.md`, `…-2a2-extract.md` and `…-2b-move.md`.
2. **`CommandId` stays one enum and moves to the editor whole** (amends §3.4 and D-ED5). Its eleven application
   members — `NewDocument`, `Open`, `Save`, `SaveAs`, `ExportAs`, `CloseDocument`, `Exit`, `Preferences`,
   `ShowShortcutCheatSheet`, `OpenLogFolder`, `ShowAbout` — are declared by the editor and registered by the host,
   as WPF's `ApplicationCommands` are. Splitting it would have touched 105 files, 109 `[InlineData]` attributes that
   need compile-time constants, and GuiVerify's mixed dictionaries, for no behaviour. One dispatcher, owned by the
   session from 2a-2, holds both halves' handlers; one `ShortcutTable` and one resolution follow for free, so
   override precedence, the Shortcuts page and the cheat sheet are unchanged. Persisted overrides keep their keys.
   A host that registers no handler for an application id (the modder's Save) sees `TryHandleKey` return false for
   its chord and handles the key itself.
3. **The workspace exposes its parts** (amends §3.2). GuiVerify derives every sample point from the canvas
   control's bounds and requires every control the shell docks to be a direct child of the window
   (`Shell/ShellWindowBuilder.cs:1948-1953`), so a workspace that wrapped the canvas in a container would break
   every on-screen check without failing a build. `ImageEditorWorkspace` is therefore a component, not a control: it
   owns the canvas, the two rulers, the rail, the options bar and the panel pane and exposes them; darkfoto docks
   them exactly as today, and `CreateView()` composes them into one control for a host that wants one (the modder,
   and the minimal host test).
4. **The host supplies the document set** (amends §3.2 and D-ED4's last sentence). `IEditorDocuments` — the open
   documents as a `ReadOnlyObservableCollection<DocumentWorkspace>`, the active one, and `ActiveChanged` — is what
   the editor reads; darkfoto's `DocumentRegistry` implements it. The session keeps no list of its own, and
   `session.Documents`, `DocumentAdded` and `Adopt` are dropped. Recovery adoption stays in darkfoto entirely:
   `IRecoveryPort` and `EngineRecoveryPort` move to the shell with the recovery prompt.
5. **`DevelopSessionCoordinator` is workspace-held** (amends §3.2). It drives one workspace's panels and canvas.
6. **Namespaces during 2a.** The editor folders (`Canvas`, `Controls`, `Develop`, `Dialogs`, `Input`, `Mvvm`,
   `Panels`, `Ports`, `Tools`) keep their `Darkfoto.App.*` namespaces until 2a-2 creates the project. The editor
   classes that live in `Shell/` and `Services/` today move in 2a-1 to `src/Darkfoto.App/Editor/` (namespace
   `Darkfoto.App.Editor`); the shell's dialogs move from `Dialogs/` to `src/Darkfoto.App/Shell/Dialogs/` (namespace
   `Darkfoto.App.Shell.Dialogs`); `IRecoveryPort` and its adapters move to `Shell/`.
7. **`EditorSettings` is a projection** (amends §3.3). It holds `DarkfotoSettings`' existing `ToolOptions`, `View`,
   `PanelLayout`, `ExportDefaults` and `Shortcuts` members, so `settings.json` gains no object. darkfoto's
   `PreferencesEditorSettingsStore` projects it out of `PreferencesStore` and writes it back. `Changed` joins
   `IEditorSettingsStore` in 2a-2, when the workspace first needs it.
8. **`DocumentWorkspace` keeps its name** until 2b's rename commit makes it `EditorDocument`.
9. **The tab-switch timing** (§5.1) is a GuiVerify developer tool, `tab-switch-timing`, run only by name. It opens
   two pictures, activates them alternately twenty times through `DocumentRegistry.SetActive`, and times each switch
   from activation until the canvas shows the incoming picture's pixels; it prints the median, minimum and maximum.
10. **The application name's engine API** (§3.5): `ImagingProcess` holds the process-wide name (`Configure`,
    `ApplicationName`, `DefaultApplicationName`); `ApplicationPaths` derives every path, prefix and variable name
    from a name as pure functions, which darkfoto's pin test calls; `EngineRuntime.ApplicationName` reports the name
    an engine resolved.

## 10. Amendments made while planning phase 2a-2

Planning 2a-2 read darkfoto after 2a-1 (`main` at `b4d588f2`): `ShellWindowBuilder.Build` is one 2,500-line method
whose editor and shell halves are interleaved and share locals through closures. These amendments govern where
they differ from the sections above. None changes an owner decision; the second narrows D-ED1 for step 2 only.

1. **Four plans** (amends §9.1). 2a-2 extracts the session and workspace inside `Darkfoto.App`
   (three plans run in order: `docs/superpowers/plans/2026-10-06-imaging-2a2a-channels.md`, `…-2a2b-workspace.md`, `…-2a2c-host-proof.md`); **2a-3** creates the `Darkfoto.Editor*` projects,
   the testing library and its drivers, sorts the tests and adds the reference and grant guard. 2a-3's driver list
   and test sort are the staying tests' uses of editor internals after 2a-2 changes `ShellWindow`, so its plan is
   written after 2a-2 lands. 2b follows 2a-3.
2. **One workspace per session in step 2** (narrows D-ED1). `ImageEditorWorkspace` holds everything that reads
   the canvas or the per-document panels: the tool manager, quick mask, free transform, inpaint runner, the
   selection, clipboard, develop, layer, mask, adjustment, panel, view and undo commands, and the shortcut manager.
   `ImageEditorSession` holds the dispatcher, operation tracker, `EditorStatus`, tool colours and the Color panel's
   model, the image commands and the Export As dialog. A second workspace on one session throws. With one
   workspace the tool, colours and options are app-wide, as D-ED1 requires; step 3, which brings the second
   workspace, moves the tool manager to the session and lifts the limit.
3. **`EditorHost` carries delegates** (amends §3.2): `Documents` (`IEditorDocuments`), `Settings`
   (`IEditorSettingsStore`), `ReportError`, `ReportWarning`, `PickExportPath`, `DialogHost`, `PerformLayout`,
   `FocusedControl`, `IsModalOpen` and `Post`, all required. `IEditorFiles` and `IEditorFeedback` are dropped: the
   editor picks one path (Export As), and reporting is two delegates darkfoto already passes.
4. **The host supplies the clipboard service and the develop preset store** through `EditorSessionOptions`;
   darkfoto's `ShellComposition` keeps creating and seeding them. `ShowDevelop` and a session `SaveAsync` wait for
   step 3, whose host is their only consumer: darkfoto's `SaveCoordinator` stays and composes
   `session.Operations` and `workspace.EndLiveTransform`.
5. **The host sets `ActiveDocument`** (amends §3.6 step 5 and keeps §9.4's `IEditorDocuments` for the develop
   coordinator). The workspace shows and hides its canvas at the point darkfoto's `ShowDocument`/`ShowWelcome` ran;
   darkfoto hides its welcome view before setting a document and shows it after setting null, so the two Fill
   occupants are never visible together.
6. **The command table is the dispatcher plus four workspace members** (amends §3.4, after §9.2):
   `session.Commands` is the `CommandDispatcher`; `workspace.IsChecked(id)`, `workspace.CommandLabel(id)`, the
   `AvailabilityChanged` event and `RefreshAvailability()` replace `RefreshMenu`'s editor feeders.
7. **`EditorStatus` lives on the session** (amends §3.2) because the image commands report through it, and every
   write raises a change, so a host that mirrors it in order never drops an editor message repeated after one of
   its own.
8. **`CanvasFocus.Register(scope, returnFocus)`** replaces the static `CanvasFocus.Return`; a `ValueField` returns
   focus through the nearest registered ancestor. The workspace registers its options bar and panel pane, and
   darkfoto its status bar.
9. **`DevelopPanelView` keeps its own owner-window walk** for its text prompts: it reaches no shell type and finds
   the window in any host. `TextPromptDialog` is unchanged.
10. **The image commands** (Image Size, Crop, Reveal All, Rotate, Flip, Canvas Size) gather in an
    `ImageCommandRegistrar` the session attaches; `DocumentCommandRegistrar` keeps New Document only.

## 11. Amendments made while planning phase 2a-3

Planning 2a-3 read darkfoto after 2a-2 (`main` at `96dcb0ea`) and rehearsed the whole phase in a throwaway
worktree: the editor folders moved into a project of their own, the tests sorted, the drivers written. The editor
compiled alone; the shell needed one change; all 1,884 moved tests passed in their new assembly, and the staying
suite passed apart from the three `EditorLayerTests` facts the project boundary replaces. These amendments govern
where they differ from the sections above. None changes an owner decision.

1. **Namespaces in 2a-3.** The editor folders keep their names under `src/Darkfoto.Editor/` and their namespaces
   become `Darkfoto.Editor.{Canvas, Controls, Develop, Dialogs, Input, Mvvm, Panels, Ports, Tools}`. The files of
   `src/Darkfoto.App/Editor/` (the session, the workspace and the classes that came out of `Shell/` and
   `Services/`) go to the project root, namespace `Darkfoto.Editor`, so 2b maps them to `Darkraise.Imaging.Editor`.
   Tests follow: `Darkfoto.Editor.Tests.<Folder>`, and the editor tests that lived in `Shell/`, `Services/` and
   `Editor/` go to the test project's root.
2. **The sort is by file, split by fact where a file mixes** (refines §3.6 step 6). A test file moves when it names
   nothing but editor code, the engine, the framework and the shared fakes. It stays when it builds darkfoto's shell
   or composition (`ShellTestHost`, `ShellFixture`, `ShellComposition`, `ShellWindowBuilder`), or uses darkfoto's
   `DocumentRegistry`, `PreferencesStore` or `PreferencesEditorSettingsStore`, a shell type, `Darkfoto.Engine.Native`,
   GuiVerify, Benchmarks or `Darkfoto.Verification`. Eight files mix the two and are split by fact: the facts that
   persist through darkfoto's preferences, build its shell or use its registry stay. Two editor-only files stay
   because they read darkfoto's own content: `StarterPresetTests` (its shipped presets) and `ShortcutDocParser`
   with the fact that reads `docs/shortcuts.md`. The result is 1,884 tests moved and 1,112 staying, before the
   guards.
3. **The drivers** (D-ED9) are twelve static classes in `Darkfoto.Editor.Testing`, one per editor type a staying
   test drives. An internal instance method is forwarded as an extension method of the same name, so its call
   sites read the same in both suites (inside the editor's tests the internal member binds first). A static member,
   a constant or a constructor is forwarded as `<Type>Driver.<Member>` (46 call sites change their type prefix),
   and the two internal properties become extension methods (four call sites gain `()`). The staying tests use 29
   internal members in 15 files.
4. **The editor tests run under the neutral name** (amends §3.5's list of module initializers). Nothing the moved
   tests assert derives from the application name, so `Darkfoto.Editor.Tests` configures none. Its module
   initializer redirects the default name's recovery root into a temporary directory and sweeps with
   `TempHygieneOptions.Default`, as `Darkraise.Imaging.Tests` does. Every engine locks a session directory under its
   recovery root, so without the redirect each test engine would leave one under `%LOCALAPPDATA%`. 2b then moves the
   suite without editing it.
5. **`EditorLayerTests` is replaced by `EditorAssemblyTests`** in the editor's tests. The project boundary now proves
   what its two scans proved, so they go; the guard checks references, grants, native libraries and window key
   hooks. A reference counts as .NET only if it is a file of the shared framework the suite runs on, so register
   row 18's hole (a NuGet package named `System.*`) is not repeated. The key-hook scan looks for
   `Window.PreviewKeyDown` and the static `Window.AppPreviewKeyDown`, and a probe type proves the scan finds a hook.
   This closes register row 23.
6. **`CanvasControl.TakeFocus` becomes public.** darkfoto's status bar hands focus back to the canvas through it,
   as the workspace's own options bar and panel pane do.
7. **D-ED7's narrowing waits.** `PanelSlider`, `ControlRow` and `CurveEditorControl` are public today, and GuiVerify
   reads them in 14 files. GuiVerify has no access to the editor's internals, so making them internal means routing
   GuiVerify through the testing library. That is not needed for the compile boundary, and it is recorded as a
   register row for 2b's planning.
8. **The gates follow the code.** `build/verify-startup-path.ps1` scans `src/Darkfoto.Editor` as well as
   `src/Darkfoto.App`, and darkfoto's CI runs the editor suite.
9. **No fixture moves in 2a-3.** The one fixture a moved test reads (`MinimalHostTests`, through
   `VerificationAssets.Locate()`) exists in both repositories. In the framework it lives under
   `tests/Darkraise.Imaging.Tests/assets`, which a test project beside it does not find by walking up, so 2b's plan
   must decide how the editor tests locate it.
10. **The framework's suites and the modder's regression are not rerun in 2a-3** (narrows §5.1 for this phase).
    The phase changes no framework source or test file, which its checkpoint confirms with `git status` and
    `git log` over the framework's `src` and `tests`; the modder builds only the framework. The 2a-1 checkpoint ran
    both on the same framework source.

## 12. Amendments made while planning phase 2b

Planning 2b read darkfoto after 2a-3 (`main` at `6bb8ee86`) and the framework at `master` (`e853f906`), and
rehearsed the whole phase in throwaway worktrees of both. The editor, its testing library and its tests built in the
framework with no warning once one name clash was resolved (item 5); all 1,890 editor tests passed there, shard by
shard through the new runner option; darkfoto built against the moved editor with no error, its non-desktop app
suite passed (1,096 tests), and GuiVerify passed 57 of 57. These amendments govern where they differ from the
sections above. Item 3 records an owner decision; none changes D-ED1 to D-ED3.

1. **One plan,** `docs/superpowers/plans/2026-10-07-imaging-2b-move.md`. The move commits hold copies, namespace
   edits and project files only (§3.7), so every other change lands first in darkfoto, where its suites prove it
   before anything moves: the `EditorDocument` rename (item 2), D-ED7 (item 3) and register row 42 (item 4).
2. **`DocumentWorkspace` becomes `EditorDocument` in darkfoto, before the move** (amends §9.8). It is a type and
   file rename over 61 files. Members whose names say workspace (`IEditorDocuments.Workspaces`,
   `CanvasControl.Workspace`) keep them: renaming them is API churn §3.2 does not ask for.
3. **D-ED7 holds** (owner's choice, 2026-10-07; closes register row 37). `ControlRow`, `ControlRowGroup`,
   `PanelSlider`, `ColorSquareControl`, `CurveEditorControl`, `GradientStopStrip` and `HistogramPainter` become
   internal, with `LayersPanelView.StripFor`, the one public member that returns one of them. GuiVerify, which has
   no grant, finds them by their public base types (`Slider`, `Control`, `DockPanel`) and two new drivers:
   `EditorControlsDriver` (type checks, a row's label and label width, a row's construction) and
   `LayersPanelViewDriver.StripFor`. GuiVerify references the testing library from then on; the two existing
   drivers that returned `PanelSlider` return `Slider`.
4. **Register row 42, decided item by item.** (1) The four cref groups that name darkfoto's shell are reworded.
   The editor generates no documentation file, as `Darkraise.Imaging` does not, so no unresolved cref breaks a
   build. A documentation build of the editor at `6bb8ee86` lists 23 unresolved crefs, six of them in those four
   groups, and 23 other comment warnings (CS0419, CS1587, CS1734); the other 17 crefs and those 23 warnings go to a
   deferred register row rather than into a move. (2) A guard fact, `DriverForwardTests`, fails when an
   extension driver names no internal member of the type it extends, which is the case that recurses. (3)
   `ClipboardCommandRegistrar.SelectLayerForTest` and its driver replace the reflection read. (4) A fact in
   darkfoto's app tests pins `EditorTestTheme.Density` to `DarkfotoTheme.Density`. (5) Accepted: the reference
   guard reads assembly metadata, so an unused `ProjectReference` passes it; the editor's project file names two,
   both used, and a third would be a reviewed project-file change.
5. **A `Color` alias in 21 files.** Inside `Darkraise.Imaging.Editor.*`, an unqualified `Color` finds the namespace
   `Darkraise.Imaging.Color` before the compilation unit's using directives are consulted (CS0118). Each file that
   means Win32UI's `Color` gains `using Color = Darkraise.Win32UI.Graphics.Color;` directly after its file-scoped
   namespace line, where it binds first. The alias is part of the move commit, as a namespace edit.
6. **The minimal host's fixture** (closes register row 39 and §11.9). The editor test project links the imaging
   tests' `golden/blend-modes/inputs/source.png` into its output as `fixtures/source.png`, and
   `MinimalHostTests.Fixture()` reads it from `AppContext.BaseDirectory`: no copy and no walk.
7. **The editor tests' temporary directory prefix** becomes `darkraise-imaging-editor-host-`, so the framework's
   sweep, which owns names starting with the neutral application name, collects a crashed run's leftovers.
8. **The project files spell out every setting.** The framework has no central analyzer settings, so each new
   project states D-ED8's list itself. The editor is packable with a title, description and tags; it generates no
   documentation file. The testing library is `IsAotCompatible` and not packable. The tests pin xUnit v3 1.0.0,
   Microsoft Testing Platform 1.9.1 and its TRX extension 1.9.1, and suppress CA1707 and CA1861, as
   `Darkraise.Imaging.Tests` does.
9. **The gates follow the code into the framework.** darkfoto's startup-path gate scans the framework's editor
   folder (through `DarkraisePath`, or darkfoto's default sibling path) and fails if that folder is missing.
   darkfoto's CI drops its editor-tests step; the framework's CI and `publish.yml` run the editor suite, the latter
   before packing. Register row 19's gap for the imaging suite stays the owner's.
