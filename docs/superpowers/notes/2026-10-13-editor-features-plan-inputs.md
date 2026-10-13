# Editor features — inputs for the implementation plan

Written 2026-10-13 at the end of the design session, for the session that writes
`docs/superpowers/plans/2026-10-13-editor-features.md` with dr-superpowers:writing-plans. The spec is
`docs/superpowers/specs/2026-10-13-editor-features-design.md` (owner-approved 2026-10-13, committed `51bebdca` on
`feat/editor-features`). **No plan file exists yet and no code has changed.** Everything below was read from source
at framework `a4b1e1f2`, darkfoto `d2d8b339`, modder `5a0efe91`; re-check a line number before quoting it.

## Header facts for the plan

- Execution: `inline — claude --model sonnet --effort high` (2 of 15 tasks heavy: Tasks 2 and 4, delegated).
  Parallelism: sequential (spec). Precedent: `plans/2026-10-13-win32ui-dialog-key-routing.md` (copy its header form,
  Global Constraints wording and task form).
- `codex off — plugin-not-enabled` (executor gate probe, 2026-10-13): no `**Executor:**` lines.
- Register `docs/superpowers/registers/2026-10-13-editor-consumer-options.md`: rows 2 to 5 are this plan's
  (`register set <id> planned --assigned <plan>`); row 1 done; row 6 (visual polish spec) and row 7 (modder) stay open.
- Branch `feat/editor-features` already exists in the framework. darkfoto needs its own `feat/editor-features` cut from
  `main`, but only **after the owner merges `fix/codec-comment`** (one commit, `d2d8b339`); if it is not merged when
  the darkfoto task starts, stop and report.
- Editor tests need no collection attribute: `ThemeInitializer` is a module initializer. Test project has implicit
  usings; existing files still write `using Xunit;`. Run with `tools/test.sh --project editor <filter>`.
- darkfoto: build `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo`; App suite one namespace per process
  through `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-namespace <ns>` (the
  `app-sequence.sh` loop in `plans/2026-10-08-imaging-4-1-moves.md` lines 36 to 49; known flakes are named there).

## Decisions the plan adds to the spec (owner must accept; list them in the plan's Assumptions)

1. **One choke point for commands.** `CommandDispatcher` gains a third optional constructor parameter
   `Func<CommandId, bool>? isEnabled`; `Register` returns without binding when the filter refuses the id. The workspace
   builds its dispatcher with `id => EditorFeatureMap.IsEnabled(id, features)`, so every registrar, `ToolManager`,
   `AdjustmentCoordinator` and the host itself are filtered with no per-call `if`. Consequence: a host's own
   `Register(CommandId.Preferences, …)` is ignored when the `Preferences` flag is off. `Unregister` already tolerates
   an unbound id (returns false).
2. `PanelRegionView.Build(EditorFeatures features = EditorFeatures.All)` keeps a default (nine test callers and
   darkfoto call `Build()`), plus a new public `PanelRegionView.UpdatePaneVisibility(PanelRegion)`.
3. `EditorMenuSource` parameter order becomes `(Commands, ShortcutText, Features, IsChecked = null, CommandLabel = null)`:
   a required parameter cannot follow optional ones.
4. `FocusLayerContent` and `FocusLayerMask` (in the enum, registered by nothing, no shortcut row) map to `LayerMasks`.
5. New members: `ToolSelection(EditorFeatures)`, `ToolSelection.Groups`, `ToolSelection.IsEnabled(ToolId)`, internal
   `ToolSelection.Features`, internal `ToolManager.GroupsFor(EditorFeatures)`, `MoveOptionsViewModel.AutoSelectFixed`
   (init), internal seams `ImageEditorWorkspace.LayersModelForTest` and `LayersPanelViewModel.RendersThumbnails`.
6. **Capture settle.** `CaptureHarness` waits a fixed 240 ms after navigating; an editor page needs an engine, an
   async open and a first frame. Add env `DRUI_CAPTURE_SETTLE_MS` (default 240) and `tools/capture.sh --settle <ms>`;
   capture the editor pages with `--settle 3000`.
7. **Demo picture.** A 24-bit BMP generated in code (gradient plus a drawn mark) written under
   `%TEMP%/darkraise-win32ui-demo/` and opened through `EngineDocumentOpenPort.OpenAsync`, then one empty layer added
   with `surface.Edit.ExecuteAsync(new AddEmptyLayerCommand("Layer 1"))`. The spec asked for a painted mark on the
   second layer; painting through the paint port from demo code was not worth the API surface.

## Task breakdown (titles, files, scores)

| # | Task | Evaluation | Implementer |
|---|---|---|---|
| 1 | Flags and the feature map | files 1 - spec 0 - coupling 2 - risk 0 = 3 | impl-sonnet-medium |
| 2 | Session options carry Features; ShowDevelop removed | files 1 - spec 0 - coupling 2 - risk 2 = 5 | impl-sonnet-high |
| 3 | Tool selection and tool manager follow the features | files 1 - spec 0 - coupling 1 - risk 2 = 4 | impl-sonnet-medium |
| 4 | Commands gated at the dispatcher; optional parts | files 1 - spec 0 - coupling 2 - risk 2 = 5 | impl-sonnet-high |
| 5 | Panel column | files 1 - spec 0 - coupling 1 - risk 2 = 4 | impl-sonnet-medium |
| 6 | Layers without the panel | files 1 - spec 0 - coupling 1 - risk 1 = 3 | impl-sonnet-medium |
| 7 | Rulers, guides, grid | files 1 - spec 0 - coupling 1 - risk 1 = 3 | impl-sonnet-medium |
| 8 | Menus | files 1 - spec 0 - coupling 1 - risk 2 = 4 | impl-sonnet-medium |
| 9 | Shortcuts | files 1 - spec 0 - coupling 1 - risk 1 = 3 | impl-sonnet-medium |
| 10 | Hosting helpers and the settings store | files 1 - spec 0 - coupling 0 - risk 1 = 2 | impl-sonnet-low |
| 11 | Baseline journey test | files 0 - spec 1 - coupling 1 - risk 0 = 2 | impl-sonnet-low |
| 12 | darkfoto follows | files 1 - spec 0 - coupling 1 - risk 2 = 4 | impl-sonnet-medium |
| 13 | Capture settle option | files 1 - spec 0 - coupling 0 - risk 0 = 1 | impl-sonnet-low |
| 14 | Demo pages and captures | files 1 - spec 1 - coupling 1 - risk 1 = 4 | impl-sonnet-medium |
| 15 | README, register, final gates | files 1 - spec 0 - coupling 1 - risk 0 = 2 | impl-sonnet-low |

Files count shapes, not instances. Every task leaves `tools/test.sh --project editor` green with `All`.

### Task 1 — `EditorFeatures.cs`, `EditorFeatureMap.cs`, tests

- Enum exactly as spec §3.1 (`long`; 33 own bits 0 to 32). Other enums here are `byte`-backed, so CA1028 is not on.
- `EditorFeatureMap` (internal static): `IsEnabled(ToolId, f)`, `IsEnabled(CommandId, f)`, `IsPanelEnabled(string, f)`,
  helpers `AnySelection(f)` (HasFlag of Marquee, Lasso, MagicWand or QuickMask), `AnyPainting(f)`
  (`(f & Painting) != 0`), `NeedsInpaint(f)` (ContentAwareFill or SpotHealing), `AnyBrush(f)`. Switches end in a
  `throw new ArgumentOutOfRangeException` arm so a new enum member fails the entry test.
- Tools: Move, Crop, Hand, Zoom always; MarqueeRect and MarqueeEllipse → Marquee; Lasso and PolygonLasso → Lasso;
  Wand → MagicWand; Brush, Pencil, Eraser, PaintBucket, Gradient, Eyedropper, Shapes → same name; Clone → CloneStamp;
  SpotHeal → SpotHealing; HealingBrush; Type → Text.
- Commands always on (36): ToolMove, ToolCrop, ToolHand, ToolZoom, TemporaryPan, NewDocument, Open, Save, SaveAs,
  ExportAs, CloseDocument, Exit, Undo, Redo, StepBackward, RedoAlt, Cut, Copy, CopyMerged, Paste, ImageSize,
  CanvasSize, RevealAll, the four RotateCanvas ids, the two FlipCanvas ids, ZoomFit, ZoomActual, ZoomIn, ZoomOut,
  ShowShortcutCheatSheet, OpenLogFolder, ShowAbout.
- Rail-group commands: ToolMarquee → Marquee; ToolLasso → Lasso; ToolWand → MagicWand; ToolBrush → Brush or Pencil;
  ToolEraser → Eraser; ToolClone → CloneStamp; ToolSpotHeal → SpotHealing or HealingBrush; ToolType → Text;
  ToolBucketGradient → Gradient or PaintBucket; ToolEyedropper; ToolShapes; ToolQuickMask → QuickMask.
- Shared: SwapColors, ResetColors → AnyPainting; BrushSmaller, BrushLarger → Brush, Pencil, Eraser, CloneStamp,
  HealingBrush or SpotHealing (`CloneOptionsViewModel` and `SpotHealOptionsViewModel` derive from
  `BrushOptionsViewModel`); SelectAll, Deselect, ReselectLast, InvertSelection, ToggleExtras, Crop → AnySelection;
  AddLayerMaskFromSelection → LayerMasks and AnySelection.
- Owned: per spec §3.4 table; TogglePanelProperties and TogglePanelAdjustments → AdjustmentLayers; the six Develop
  ids are EnterDevelop, ExitDevelop, CommitDevelop, ResetDevelop, ToggleDevelopCompare, ToggleDevelopCrop.
- Panels: `PanelRegionView` ids develop, layers, history, color, properties and adjustments (both → AdjustmentLayers).
- Tests: `EditorFeaturesTests` (bit table as `TheoryData<EditorFeatures, int, EditorFeatures>`, `All` is the union,
  each shorthand is its union), `EditorFeatureMapTests`, and a shared helper `FeatureExpectations.cs` (the 33 flags,
  `OwnBit(flag)`, `Without(flag) = All & ~OwnBit(flag)`, `ToolsOf(flag)`, `CommandsOf(flag)`, `PanelsOf(flag)`,
  baseline lists) that Tasks 4, 5 and 8 reuse. `CommandsOf` leaves out the three shared rail commands (ToolBrush,
  ToolBucketGradient, ToolSpotHeal), which the shared-pieces theory covers, and marks Preferences, FocusLayerContent
  and FocusLayerMask as never registered by the workspace.

### Task 2 — options surface

- `EditorHost.cs`: `EditorSessionOptions.Features { get; init; } = EditorFeatures.None`; delete `ShowDevelop`.
- `ImageEditorSession.cs`: `Features` property replaces `ShowDevelop`; `Create` throws `ArgumentException` for
  `(Features & ~All) != 0` and for Develop without presets (message keeps the word `DevelopPresets`; a test asserts it).
- `ImageEditorWorkspace.cs`: `var features = session.Features; bool showDevelop = features.HasFlag(EditorFeatures.Develop);`
  `public EditorFeatures Features => Session.Features;` replaces `ShowsDevelop`; reword `DevelopHidden()`.
- `EditorMenuItem.cs` and `EditorMenus.cs`: source carries `Features` (decision 3); Develop rows read the flag.
- Tests: `EditorTestHost(Action<FakeEditorSettingsStore>? seedSettings = null, EditorFeatures features = EditorFeatures.All)`;
  move `HiddenDevelopTests`, `EditorMenusTests` (its `Source` helper), `ImageEditorSessionTests` to the flag; add
  "default is None" and "unknown bit throws". `PanelRegionView.Build(includeDevelop: showDevelop)` stays until Task 5.

### Task 3 — tools

- `ToolSelection`: constructor chain `() : this(EditorFeatures.All)`; `Groups = ToolManager.GroupsFor(features)`;
  `Select` throws `InvalidOperationException` for a disabled tool; options view-models stay for every tool.
- `ToolManager`: `Rail = _selection.Groups`; skip disabled ids in the controller loop; `OptionsFor` uses `TryGetValue`;
  `Attach` and `Detach` touch BrushLarger and BrushSmaller only when the map enables them; `GroupsFor` rebuilds each
  group with `group with { Primary = variants[0], Variants = variants }` and drops empty groups.
- `ImageEditorSession`: `ToolSelection = new ToolSelection(options.Features);` before `ToolSelection.Load(...)`.
- `ToolRailView` needs no change (it reads `tools.Rail`; the variant menu already needs more than one variant).
- Tests: groups for None are V, C, H, Z; Pencil alone makes B's primary Pencil; a None workspace has four rail slots
  and `TryHandleKey(KeyChord.Parse("B"))` is false.

### Task 4 — dispatcher filter and optional parts (all in the workspace constructor)

- Dispatcher built with the filter (decision 1). Then make these parts conditional, with null-tolerant readers:
  - `AdjustmentCoordinator` (lines 362 to 367): build and `Register` only with AdjustmentLayers.
  - `InpaintRunner` (line 653): `EditorFeatureMap.NeedsInpaint(features) ? new … : null`; Fill's `allowContentAware`
    also needs `features.HasFlag(ContentAwareFill)`; the heal lambda in `ToolContext` returns false when null;
    `_inpaints` becomes nullable and `ReleaseDocumentAsync` returns `Task.CompletedTask` when null.
  - `QuickMaskToggle` (line 773): null without QuickMask; readers are the two registrars' `isQuickMask`,
    `canvas.RefusePointerDown`, `ToolRailView.Build(tools, quickMask)`, `IsChecked`, and the `QuickMask` property,
    which becomes a field-backed accessor that throws `InvalidOperationException`.
  - `FreeTransformController` (line 793): null unless FreeTransform or DistortPerspective; readers are the `Ended`
    subscription, `BeginTransform`, `ReasonUnavailable`, the `ViewChanged` scale feed, `selectionCommands`
    (`() => freeTransform?.CanStartPerspective() ?? false`), `clipboardCommands`, `ShowActiveDocument`, and
    `_freeTransform` (`IsTransformLive`, `EndLiveTransform`). `ToolOptionsBarView.Build` already takes a nullable gesture.
  - `EngineFontCatalogPort` only with Text (the bar's `fonts` parameter is nullable).
- Tests `FeatureGatingTests`: theory over the 33 flags (only that flag: its tools in `workspace.Tools.Rail` and its
  commands registered; `Without(flag)`: absent); shared-pieces theory `(CommandId, on, off)`; `QuickMask` throws when
  off; with None `IsTransformLive` is false, `EndLiveTransform` does nothing, `ReleaseDocumentAsync` completes; a
  dispatcher unit test for the filter.

### Task 5 — panel column

- `PanelRegionView.Build(features)`: a local `Group(panelId, title, host, startOpen)` adds the pane when enabled and
  returns `groups.Children[groups.Children.Count - 1]`, else returns a detached `Collapsible` (HeaderSize Large, Title,
  Content, IsOpen) as Develop's is today; order Develop, Layers, History, Color, Properties, Adjustments;
  `developGroup.Visible = false`; `UpdatePaneVisibility(region)` sets `Pane.Visible = Groups.Children.Any(c => c.Visible)`.
- `PanelLayoutController.ApplyViewMode` ends with `PanelRegionView.UpdatePaneVisibility(region)` (callers:
  `DevelopSessionCoordinator` lines 374, 402, 417, 660). In Develop view History and Color stay; Layers, Properties
  and Adjustments hide.
- Workspace: `Build(features)`; `PanelLayoutController` gets only enabled ids; `AdjustmentsPanelView.Attach` only with
  AdjustmentLayers; `ColorPanelView.Attach` only with ColorPanel (else an inert `Attachment`); in `ShowActiveDocument`
  attach `LayersPanelView` only with LayersPanel, build the History model and view only with HistoryPanel, the
  Properties model and view only with AdjustmentLayers. `LayersPanelViewModel` is always built.
- Tests: region for None (no children, pane invisible), for LayersPanel and HistoryPanel, for Develop alone (visible
  only after `ApplyViewMode(region, DocumentViewMode.Develop)`); per-panel workspace theory on the host panels'
  children (`Post` is synchronous in `EditorTestHost`); update `PanelRegionTests` line 167 to
  `Build(EditorFeatures.All & ~EditorFeatures.Develop)`.

### Task 6 — layers without the panel

- `MoveOptionsViewModel`: `AutoSelectFixed { get; init; }`; `AutoSelect` getter returns true when fixed; `Load` and
  `Persist` do nothing when fixed. `ToolSelection(features)` replaces the Move entry with one whose `AutoSelectFixed`
  is `!features.HasFlag(LayersPanel)`.
- `ToolOptionsBarView.Root.Rebuild`: after `shownOptions` is computed, null it when it is
  `MoveOptionsViewModel { AutoSelectFixed: true }` (no chip, no dangling separator).
- Workspace: pass `thumbnailRenderer: null` without LayersPanel (the constructor documents null as "no queue"); add
  `LayersModelForTest`. `LayersPanelViewModel.RendersThumbnails => _thumbnails is not null`.
- Tests: target is the top layer on open (`workspace.Tools.Context.GetTargetLayer()`); a pasted file
  (`h.ClipboardTransport.Paths = [fixture]`) becomes the target; after `Context.SelectLayer(bottom)` a Move press at
  the canvas centre retargets to the pasted layer with `AutoSelect` saved false, and does not with LayersPanel on;
  the Move strip has no "Auto-Select" `CheckBox` (`ToolOptionsBarViewDriver.ControlsForTest<CheckBox>`).
  Unverified: that the pasted fixture layer is opaque at the canvas centre; the task verifies it and reports if not.

### Task 7 — rulers, guides, grid

- Rulers visible only with Rulers (initial assignment at line 1204 and inside `ApplyRulerVisibility`, which the
  settings listener also calls). `GuideOverlay` built and assigned to `canvas.Guides` only with Guides, and the two
  `GuideDrag` assignments likewise (`OnRulerDrag` returns when the overlay is null). `canvas.Grid` assigned only with
  Grid. `SnapContext` gets `features.HasFlag(Guides) && GuidesVisible` and `features.HasFlag(Grid) && GridVisible`.
  `CanvasControl.Guides` and `.Grid` are nullable already.
- `ViewSettings` defaults: RulersVisible true, GuidesVisible true, GridVisible false, SnapEnabled true, spacing 20.
- Tests: seed all three visible; None hides rulers and leaves `Canvas.Guides` and `Canvas.Grid` null; a later
  settings write with the flag off changes nothing; snap through `workspace.Tools.Context.Snap` is unchanged with
  None. Unverified: the snap tolerance for a "with Grid, the point moves" assertion; the task verifies it.

### Task 8 — menus

- `EditorMenus.Build(EditorMenuSource)`: `Bound` returns null when the map disables the command; `Menu` returns null
  when its tidied rows are empty; a private `Tidy` drops nulls and leading, trailing and doubled separators. Layout
  per spec §5.4. `Future` is deleted. Class summary names Edit, Image, Layer, Select, View and Panels.
- Tests: update `TheEditorBuildsItsSixMenus…` (no Filter); new shape theory over None, each flag and All (every
  non-separator row has a command or children; separator rules; none of the six placeholder texts); None gives Edit,
  Image, View; with All, Distort and Perspective follow Free Transform in Edit and are not under Layer ▸ Transform;
  Preferences only with its flag; From Selection needs LayerMasks plus a selection flag.

### Task 9 — shortcuts

- `ShortcutResolver.Resolve(overrides, Func<CommandId, bool>? isEnabled = null)`: both passes skip a refused command.
  `ShortcutManager` gains a last optional `isEnabled` parameter used by `Reload`; the workspace passes the map.
  Only `ShortcutManager.cs:65` calls `Resolve` in the three repositories.
- Tests: a None workspace's `Shortcuts.Effective` has no ToolBrush, Fill, ToggleRulers or Preferences and still has
  Undo and ToolMove; a saved override for a disabled command stays in the settings and its chord is not handled.

### Task 10 — hosting helpers

- `EditorHost.ForWindow(Window, IEditorSettingsStore)` per spec §6.1: `ThemedDialogs.Error(message)` and `.Warning`
  need lambdas (their optional `title` blocks a method-group conversion); `FileDialogs.SaveFileAsync(window, filter,
  initialDir: null, defaultName: suggestedName, cancellationToken: ct)`; both are in `Darkraise.Win32UI.Dialogs`;
  `Post = MessageLoop.BeginInvoke`; modal test is `window.Children.OfType<ModalDialog>().Any(d => d.IsOpen)`.
- `ClipboardService.Create(EngineRuntime, Func<IntPtr>)`. `InMemoryEditorSettingsStore` in `EditorSettings.cs` with
  the fake's body; delete `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeEditorSettingsStore.cs`; its only users
  are `EditorTestHost.cs` and `ImageEditorSessionTests.cs` (darkfoto and the modder have none).

### Task 11 — baseline journey test (spec §9 test 5)

- None host: four rail slots, pane and rulers invisible, menus Edit, Image, View. Open the fixture
  (`MinimalHostTests.Fixture()`), press C, drag the crop rect's top-left handle through canvas mouse events at
  `workspace.Canvas.Workspace!.View.DocumentToScreen(...)` coordinates, `workspace.Canvas.HandleKeyDown(0x0D)`, await
  `((CropToolController)workspace.Tools.Active).LastOperation`, assert the canvas size shrank, Undo, paste a file
  path, `Surface.Export.FlattenToRgba8Async`. Unverified: that the crop commits headlessly this way; the task
  verifies it and reports instead of weakening the test.

### Task 12 — darkfoto (`C:/Repositories/Personal/darkfoto`)

- `src/Darkfoto.App/Shell/ShellWindowBuilder.cs` (options near line 260): add `Features = EditorFeatures.All`.
- `src/Darkfoto.App/Shell/MenuBarBuilder.cs`: `new EditorMenuSource(dispatcher, context.ShortcutText,
  EditorFeatures.All, context.IsChecked, context.CommandLabel)`; fix its summary (no Filter).
- `tests/Darkfoto.App.Tests/Shell/MenuBarTests.cs`: line 25 list loses "Filter" (rename the test); delete
  `FilterMenu_FirstRow_IsPresentButUnbound` (line 211).
- `tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs` line 1010: rewrite
  `DistortAndPerspective_SitAboveTheRotateRowsInLayerTransform` for Edit, after Free Transform.
- `docs/shortcuts.md` lines 73 to 76: `Layer ▸ Transform ▸ Distort` and `▸ Perspective` become `Edit ▸ …`.

### Tasks 13 and 14 — demo

- `samples/Darkraise.Win32UIDemo/CaptureHarness.cs`: the `ScheduleAfter(240, …)` in `RunCell` reads the env value;
  `tools/capture.sh` gains `--settle` and exports it beside the other `DRUI_CAPTURE_*` variables.
- Demo: project reference to `Darkraise.Imaging.Editor`; `Demos/ImageEditorDemos.cs`; `ComponentDemos.All` gains
  `.. InCategory("Imaging", ImageEditorDemos.Entries())`. `Entry(Name, IconKind, Func<Control> Build, Category)`;
  pages use `Page(title, description, body…)` and `Section(heading, code, items…)`; the window is `Window.MainWindow`.
- A frame control (a `Panel` subclass, disposing its workspace and session in `OnDisposing`) holds a `WrapPanel`
  (`HSpacing`, `VSpacing`) of `CheckBox`es (`Text`, `IsChecked`, `event Action<bool> CheckedChanged`), a `Menu`
  (`menu.Items.Add(EditorMenus.Project(row, workspace.Commands))`, refreshed on `AvailabilityChanged`), and
  `workspace.CreateView()` at a fixed height. Selection is a set of single flags; unchecking a flag also removes
  every flag that carries it; group membership is written out (do not derive it with `HasFlag`: `Selections` carries
  the Brush bit through QuickMask). Shortcut text as the modder's `ImagingHost.ShortcutText` does it
  (`workspace.Shortcuts.Effective`, `KeyChordText.Format`). Hook `window.PreviewKeyDown += workspace.TryHandleKey`
  while the frame lives.
- Engine: `ImagingProcess.Configure("darkraise-win32ui-demo")`, `EngineRuntime.Create(new EngineOptions { Recovery =
  new RecoveryOptions { Enabled = false } }.UseWindowsImaging())`, created once and kept; `new EngineDocumentOpenPort(
  engine, MessageLoop.BeginInvoke)`; `new EditorDocument(opened.Surface, "Sample", post: MessageLoop.BeginInvoke)`;
  `DocumentRegistry.Add` activates; Develop presets at `new DevelopPresetStore(<temp>/Presets/Develop)`.
- Verify: `tools/capture.sh --settle 3000 --mode dark,light "Image Editor: Baseline" "Image Editor: Subset"
  "Image Editor: Everything"`, then open the six PNGs.

### Task 15 — README, register, gates

- README rewritten per spec §6.4 (complete text in the plan). Register rows 2 to 5 to `verify` or `done` per their
  acceptance cells; rows 6 and 7 stay open. Spec §12's seven acceptance items run here.
