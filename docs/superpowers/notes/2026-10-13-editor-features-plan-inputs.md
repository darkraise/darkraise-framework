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

## Addendum, 2026-10-13 second session (plan draft: header and Tasks 1 and 2 written)

The plan file `docs/superpowers/plans/2026-10-13-editor-features.md` holds the full header (Global Constraints,
Contracts, Assumptions with nine added decisions, Task index) and Tasks 1 and 2 complete. Tasks 3 to 15 are still to
write, in the same form. Everything below was settled while reading source; it corrects or sharpens the sections above.

### Corrections to this note

- `rg` and `fd` are not installed in Git Bash here: plan commands use
  `grep -rnw "ShowDevelop\|ShowsDevelop" src tests samples --include=*.cs` (`-w` skips `ShowDevelopActions`).
- `ShortcutTable.Defaults` has no chord for `Fill` or `ToggleRulers`. Task 9 asserts on ToolBrush, ToggleGuides,
  ToggleGrid, Preferences, NewLayer, FreeTransform and SelectAll.
- `ShortcutResolver.Resolve` is also called by darkfoto's `SettingsCompatibilityTests`; the optional parameter keeps
  it compiling.
- Task 5's new `PanelRegionTests` fact needs a settings store, so Task 10 renames `FakeEditorSettingsStore` in three
  files: `EditorTestHost.cs`, `ImageEditorSessionTests.cs`, `PanelRegionTests.cs`. New tests pass a lambda or a method
  taking `IEditorSettingsStore` (method-group contravariance), never the store's type name.
- The test project is `TreatWarningsAsErrors` with `latest-recommended` too: no parameterless `.Any()` on a
  collection (CA1860), `StringComparison.Ordinal` on string asserts, `TestContext.Current.CancellationToken` for
  delays, static helpers, sealed classes.
- The demo cannot reach editor internals (only the testing library and the tests are granted).
- The modder's `ImageEditorMenus` reads the editor's menus by position (`Items[5]` View, `Items[6]` Panels,
  `Skip(1).Take(4)`). Removing Filter breaks it silently; Task 15 extends register row 7's note to say so.
- darkfoto is still on `fix/codec-comment`, one commit ahead of `main` (checked 2026-10-13). darkfoto formats with
  its own `.csharpierrc.json`; `build/verify-format.ps1` exists.
- `EditorDocument.View` is a `CanvasViewState` with `DocumentToScreen(PointD)`; rows expose `LayerRowModel.Id`;
  `SizeI` is a record struct; the fixture is 256 x 256 RGBA.
- Task 14 scores `files 1 - spec 0 - coupling 1 - risk 1 = 3` once its code is complete; Task 11
  `files 0 - spec 1 - coupling 1 - risk 0 = 2`.
- Register: rows 2 (Tasks 5, 7, 8, 14, 15), 3 (Tasks 2, 10, 15), 4 (Tasks 1 to 9, 11) and 5 (Tasks 1, 3, 4) get
  `**Items:**` lines; run `register set <id> planned --assigned <plan>` for rows 2 to 5 when the plan is complete.
- Changelog: Task 15 replaces the Unreleased bullet about `EditorSessionOptions.ShowDevelop` (CHANGELOG.md lines 70
  to 71) and adds Added and Changed entries; `### Changed` is at line 107.
- The codex gate printed `usable=false reason=plugin-not-enabled` again (2026-10-13): no Executor lines.

### Per-task design settled this session

- **Task 3.** `ToolSelection() : this(EditorFeatures.All)`; `ToolSelection(features)` sets `Features`,
  `Groups = ToolManager.GroupsFor(features)` (`ImmutableArray<ToolGroup>`) and fills `_lastUsedInGroup` from
  `Groups`; `Select` throws `InvalidOperationException` naming the tool before its early return, and its group loop
  walks `Groups`. `ToolManager`: `Rail = _selection.Groups`; the controller loop becomes
  `foreach (var id in Enum.GetValues<ToolId>().Where(_selection.IsEnabled))`; `OptionsFor` uses `TryGetValue`;
  `Attach` and `Detach` touch the two bracket commands only when
  `EditorFeatureMap.IsEnabled(CommandId.BrushLarger, _selection.Features)`. Session:
  `ToolSelection = new ToolSelection(options.Features);` in the constructor before `Load`. Tests in
  `ToolSelectionTests` (None gives V, C, H, Z; Pencil alone is B's primary and `LastUsedIn("B")`; a disabled Select
  throws; a disabled tool keeps its options; a manager over `Eraser` has rail V, C, E, H, Z, binds ToolEraser and
  the brackets, not ToolBrush; None binds no bracket) and a new `BaselineSessionTests.cs` (None workspace: four rail
  slots, `TryHandleKey("B")` false).
- **Task 4.** Dispatcher: `if (isEnabled is not null && !isEnabled(id)) return;` first in `Register`. Workspace:
  keep the forward-declared `quickMaskToggle`, build the toggle inside `if (features.HasFlag(EditorFeatures.QuickMask))`
  and point every later reader at `quickMaskToggle?.IsOn ?? false`, `ToolRailView.Build(tools, quickMaskToggle)` and a
  nullable field `_quickMask`. `inpaints` is nullable (readers: `Changed`, the Fill dialog's
  `inpaints?.StartFillAsync`, the Fill predicate, `HealSpot`, `_inpaints`), and `allowContentAware` also needs the
  ContentAwareFill flag. `freeTransform` is null when `!EditorFeatureMap.AnyTransform(features)` (nine readers, listed
  above; `BeginTransform` returns when null). The adjustment coordinator and the font port are conditional. Tests:
  `FeatureGatingTests` (per-flag theory with two hosts per flag using `ToolsOf`, `RegisteredCommandsOf` and
  `CommandsOf`; shared-pieces theory; a host's Preferences registration ignored without the flag and Save bindable
  with None; None with a document open: `QuickMask` throws, `Rail.QuickMaskButton` is null, `IsTransformLive` false,
  `EndLiveTransform` and `ReleaseDocumentAsync` complete) and one dispatcher fact.
- **Task 5.** As above; `Build` ends with `UpdatePaneVisibility(region)`; the workspace passes
  `[.. panelIds.Where(id => EditorFeatureMap.IsPanelEnabled(id, features))]` with Develop first; inert attachments
  are `new Attachment(() => { })`. A workspace theory over LayersPanel, HistoryPanel, ColorPanel and AdjustmentLayers
  checks group membership and that the host panel has or has no children after a document opens.
- **Task 6.** The `AutoSelect` getter is `AutoSelectFixed || _autoSelect`; `ToolSelection(features)` replaces
  `_options[ToolId.Move]`; the bar nulls `shownOptions` for a fixed Move strip; the workspace passes
  `features.HasFlag(LayersPanel) ? incoming.Surface.Thumbnails : null`. Tests read rows through
  `workspace.LayersModelForTest!.Rows`, press at `document.View.DocumentToScreen(new PointD(128, 128))` and await
  `((MoveToolController)workspace.Tools.Active).LastOperation`.
- **Task 7.** `bool showsRulers = features.HasFlag(Rulers)` gates both ruler assignments; `GuideOverlay? guides`;
  `OnRulerDrag` starts `if (guides is null || canvas.Workspace is not { } workspace) return;`. Snap test: seed all
  three visible; `workspace.Tools.Context.Snap!(new PointD(101, 101))` is (100, 100) with `Grid` and unchanged with
  None.
- **Task 8.** `Bound` returns `EditorMenuItem?`; `Menu(text, params EditorMenuItem?[])` returns null when `Tidy`
  leaves no row; the result is `[edit, image, layer, select, view, panels]` without nulls. Tests: a tidy theory over
  None, All and each flag; None gives Edit, Image, View; Distort and Perspective sit at Free Transform +1 and +2 in
  Edit; Preferences only with its flag; From Selection needs LayerMasks and a selection flag; `Without(flag)` binds
  none of `CommandsOf(flag)`.
- **Task 9.** The filter line comes first in both `Resolve` loops; `ShortcutManager` stores `_isEnabled` before
  `Reload`. Tests run on `new ShortcutManager(new CommandDispatcher(), () => false, overrides, isEnabled: …)` without
  an engine, plus one workspace fact (a seeded override `"ToolBrush": "Ctrl+Shift+B"` stays in the settings and its
  chord is not handled).
- **Task 10.** As above; the `ForWindow` test asserts members and `IsModalOpen()` false only (an open `ModalDialog`
  needs the framework's internal input router).
- **Task 11.** Draw a new crop rect instead of dragging a handle: press C, mouse down at
  `View.DocumentToScreen((64, 64))`, move and up at `((192, 160))`, `Canvas.HandleKeyDown(0x0D)`, await
  `CropToolController.LastOperation`, poll `Surface.CanvasSize`, Undo, paste a path, `FlattenToRgba8Async`.
- **Task 12.** Step 1 stops unless `git log --oneline main..fix/codec-comment` is empty; then cut
  `feat/editor-features` from `main`. The rewritten test is `DistortAndPerspective_FollowFreeTransformInEdit`. Verify
  with the build filter and the `app-sequence.sh` loop from `plans/2026-10-08-imaging-4-1-moves.md`, then
  `pwsh build/verify-format.ps1`.
- **Task 13.** `_settleMs` from `DRUI_CAPTURE_SETTLE_MS` (default 240) replaces the literal in `RunCell`;
  `--settle` goes on capture.sh's existing Options comment line so `-h` still prints lines 2 to 11. Verify with
  `tools/capture.sh --settle 500 Zoom`.
- **Task 14.** `ImageEditorDemos.Entries()` yields three `Entry` values (icon `IconKind.Brush`) whose page is
  `Page(name, description, Section("Session", HostCode, new EditorFrame(initial)))`. `EditorFrame`, a
  `LayoutPrimitives.StackPanel`, holds a `WrapPanel` of `CheckBox`es (six shorthand groups plus 33 flags, membership
  and "carries" written out, a `_syncing` guard), a `Menu` refreshed on `AvailabilityChanged`, and
  `workspace.CreateView()` with `Height = 560`; a generation counter drops a stale asynchronous open; teardown
  unhooks `PreviewKeyDown`, sets `workspace.ActiveDocument = null`, disposes the workspace and session, then closes
  the registry's documents. The engine is a static created once. If the capture's canvas is blank at
  `--settle 6000` while the chrome is drawn, report it as a `Window.CaptureClient` limit; do not weaken the check.
- **Task 15.** README: new intro, `## A minimal host` (spec section 6.4), `## The baseline`, `## Features` (spec 3.4
  tables), `## Menus` (spec 5.4 table), a breaking-change note, then the existing Namespaces table and the unchanged
  later sections. Final gates are spec section 12's seven items; the core and Win32UI suites run in the background.

## Addendum 2, 2026-10-13 third session (plan draft: Tasks 1 to 9 written)

Tasks 3 to 9 are now in the plan in full. Tasks 10 to 15 remain. Every fact below was read from source this
session (framework `bce9c675`, darkfoto `d2d8b339`, modder `5a0efe91`); write the tasks from it and do not re-read
the files. The plan ends with a DRAFT comment: replace it with Tasks 10 to 15.

### Small things Tasks 3 to 9 settled (check them in the self-review)

- `ToolManager.OptionsFor` returns null for a tool the features leave out. The `[ToolId.Move]` line leaves the
  `_options` initializer in Task 6 and is set in `ToolSelection(features)`.
- Task 5 uses `new FakeEditorSettingsStore()` twice in `PanelRegionTests.cs` (the Assumptions bullet says "one use":
  reword it to "uses"). Task 10 renames them.
- Task 4 Step 5 is a build-only check for missed readers; Task 7 Step 2 fails at run time, not at build time.
- Codex gate, 2026-10-13: `usable=false reason=plugin-not-enabled source=probe`. No Executor lines.
- Tasks 3 to 9 were written from a full read of `ImageEditorWorkspace.cs`; their replaced snippets are quoted
  from it, but none of their code has been compiled. The plan review should check the snippets against the file.

### Task 10 (hosting helpers), verified

- `EditorHost.cs` usings today: `Darkraise.Imaging.Develop`, `Darkraise.Win32UI.Controls`. `ForWindow` adds
  `Darkraise.Win32UI.Core` (`MessageLoop.BeginInvoke(Action)`) and `Darkraise.Win32UI.Dialogs` (`ThemedDialogs`,
  `FileDialogs`). Body: `Settings = settings`, `ReportError = message => ThemedDialogs.Error(message)`,
  `ReportWarning = message => ThemedDialogs.Warning(message)`, `PickExportPath = (suggestedName, filter, ct) =>
  FileDialogs.SaveFileAsync(window, filter, initialDir: null, defaultName: suggestedName, cancellationToken: ct)`,
  `DialogHost = () => window`, `PerformLayout = window.PerformLayout`, `FocusedControl = () => window.FocusedControl`,
  `IsModalOpen = () => window.Children.OfType<ModalDialog>().Any(d => d.IsOpen)`, `Post = MessageLoop.BeginInvoke`;
  both arguments null-checked.
- `ClipboardService.cs` already has `using Darkraise.Imaging;` and `using Darkraise.Imaging.Editor.Ports;`.
  `ClipboardInterop(Func<IntPtr> ownerWindow)` and `ClipboardCodecAdapter(EngineRuntime engine)` are primary
  constructors that touch nothing, so `Create(engine, () => IntPtr.Zero)` is safe in a test.
- `FakeEditorSettingsStore` (25 lines, `Testing/Fakes`) is the body to move. Users to rename: `EditorTestHost.cs`
  (constructor parameter type and the `Settings` property), `ImageEditorSessionTests.cs` (`BareHost`),
  `PanelRegionTests.cs` (two, from Task 5). `EditorTestHost` keeps `using …Testing.Fakes` for its other fakes.
- Tests (`HostingHelpersTests.cs`): `using var window = new Window();` creates no handle; assert `Settings`,
  `DialogHost()` same, the delegates not null, `FocusedControl()` null, `IsModalOpen()` false. Never call
  `ReportError`, `ReportWarning`, `PickExportPath`, `Post` or `PerformLayout` (a dialog or a handle). Store test:
  defaults, `Update`, one `Changed`. `ClipboardService.Create` test over `TestEngines.Create(new EngineOptions {
  WorkerThreads = 2, Gpu = GpuMode.Off })`, plus the two null arguments.

### Task 11 (baseline journey), verified

- `CropToolController.PointerDown`: with no handle hit and `HasGesture` false it sets `DrawNew`; `LastOperation` is
  a property set by the commit Enter starts; `CanvasControl.HandleKeyDown(int)` is internal and returns bool (0x0D).
  `FlattenedImage(SizeI Size, byte[] Rgba)` is in `Darkraise.Imaging.Formats.Export`; `IExportPort
  .FlattenToRgba8Async(CancellationToken ct = default)`.
- Test, added to `BaselineSessionTests.cs`: None host; `Rail.Slots.Count` 4, `Panels.Pane.Visible` false, both
  rulers invisible, `EditorMenus.Build(workspace, _ => null)` texts Edit, Image, View; open the fixture (canvas
  256 x 256); `TryHandleKey("C")`, await `Shortcuts.LastInvocation`; mouse down at `View.DocumentToScreen((64,
  64))`, move and up at `((192, 160))` (round to int); `Assert.True(Canvas.HandleKeyDown(0x0D))`; await
  `LastOperation`; poll until `Surface.CanvasSize != new SizeI(256, 256)`, assert both sides smaller; Undo, poll
  back to 256 x 256; set `ClipboardTransport.Paths`, Paste, poll `LayersModelForTest.Rows.Count == 2`;
  `FlattenToRgba8Async(ct)` size 256 x 256 and `Rgba.Length == 256 * 256 * 4`; `Assert.Empty(h.Errors)`. It is a
  test-only task: it passes on first run or the implementer reports.

### Task 12 (darkfoto), verified

- darkfoto is on `fix/codec-comment`, clean, `git log --oneline main..fix/codec-comment` prints `d2d8b339`; there
  is no `feat/editor-features` branch there. Solution `darkfoto.sln`; `.csharpierrc.json` and
  `build/verify-format.ps1` exist.
- `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`: `new EditorSessionOptions { Clipboard = shell.Clipboard,
  DevelopPresets = shell.DevelopPresets, }` (the only construction site in darkfoto): add `Features =
  EditorFeatures.All,`. It exposes `QuickMask => Workspace.QuickMask` and `ColorPanelAttachment`, both fine with All.
- `src/Darkfoto.App/Shell/MenuBarBuilder.cs`: `new EditorMenuSource(dispatcher, context.ShortcutText,
  context.IsChecked, context.CommandLabel)` becomes `(dispatcher, context.ShortcutText, EditorFeatures.All,
  context.IsChecked, context.CommandLabel)`; its class summary says "Edit, Image, Layer, Select, Filter and View".
- `tests/Darkfoto.App.Tests/Shell/MenuBarTests.cs`: `TopLevelMenus_AreTheNineDocTwelveNames_InOrder` lists
  File, Edit, Image, Layer, Select, Filter, View, Window, Help (rename to Eight, drop Filter); delete
  `FilterMenu_FirstRow_IsPresentButUnbound`. `Menu_FirstRow_BindsTheExpectedCommand` and the Quick Mask test stay.
- `tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs`: `DistortAndPerspective_SitAboveTheRotateRowsInLayerTransform`
  uses `BuildShellWithOneRow(window, shell, MaskTestRow(hasMask: false, isRaster: true))` and
  `built.Menu.Items.Single(i => i.Text == "Layer").Children.Single(c => c.Text == "Transform")`. Rewrite as
  `DistortAndPerspective_FollowFreeTransformInEdit`: in Edit's children texts, Distort is at Free Transform + 1 and
  Perspective at + 2, Distort is enabled, and Layer ▸ Transform holds neither. `Build_NoEnabledMenuRow_…` and
  `Build_EveryRowTheLateRegistrarsOwn_…` need no change.
- `docs/shortcuts.md`: the two bullets `Layer ▸ Transform ▸ Distort` and `Layer ▸ Transform ▸ Perspective`.
- Build and suite commands: `plans/2026-10-08-imaging-4-1-moves.md` line 31 (build filter) and lines 36 to 49 (the
  `app-sequence.sh` loop and its two known flakes). Copy them into the task.

### Task 13 (capture settle), verified

- `CaptureHarness.RunCell` has `ScheduleAfter(240, () => {…})` (the only 240); the constructor reads its other
  `DRUI_CAPTURE_*` variables. `tools/capture.sh`: variables on the line `PRESETS="default"; MODES="dark"; …`, the
  `case`, the Options comment on line 10, and the environment prefix `DRUI_CAPTURE_PAGES="$PAGE_CSV"
  DRUI_RADIUS="$RADIUS" \`. Page labels are joined with commas, so a label must hold none.

### Task 14 (demo), verified

- `samples/Darkraise.Win32UIDemo/ComponentDemos.cs` is in the sample's root (not `Demos/`): `Entry(Name, Icon,
  Build, Category = "Components")`, private `InCategory`, `Page`, both `Section` overloads. Add
  `.. InCategory("Imaging", ImageEditorDemos.Entries()),`. Demo files use `using static
  Darkraise.Win32UIDemo.ComponentDemos;` and `using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;`.
- The demo project has `PublishAot` and `AllowUnsafeBlocks`; the editor is `IsAotCompatible`. Add
  `<ProjectReference Include="..\..\src\Darkraise.Imaging.Editor\Darkraise.Imaging.Editor.csproj" />`.
- APIs: `LPC.WrapPanel` (`HSpacing`, `VSpacing`), `LPC.StackPanel` (`Gap`), `CheckBox` (`Text`, `IsChecked`,
  `event Action<bool> CheckedChanged`), `Menu.Items` is a `List<MenuItem>` with no change notice (build a new
  `Menu` per session, `Invalidate()` after `EditorMenus.Refresh`), `Window.MainWindow` (static),
  `event Func<KeyChord, bool>? PreviewKeyDown`, `Control.Handle`, `Control.Dispose()`, `protected virtual void
  OnDisposing()`.
- Engine: `ImagingProcess.Configure(name)` is idempotent; `EngineRuntime.Create(new EngineOptions { Recovery = new
  RecoveryOptions { Enabled = false } }.UseWindowsImaging())` (`Darkraise.Win32UI.Imaging`);
  `new EngineDocumentOpenPort(engine, MessageLoop.BeginInvoke)`; `OpenAsync(path, null, ct)` returns
  `OpenedDocument(Surface, Warnings)`; `new EditorDocument(surface, "Sample", post: MessageLoop.BeginInvoke)`;
  `DocumentRegistry.Add` activates, `CloseAsync(doc)` disposes it; `new AddEmptyLayerCommand("Layer 1")`
  (`Darkraise.Imaging.Documents.Commands`); `new DevelopPresetStore(root)` over a folder that need not exist.
- `EditorFrame : LPC.StackPanel`: a `FlagRow(Name, Value, Group, Carries)` table of the 33 flags written out (groups
  Layers, Painting, Selections, Retouching, Transform, GuidesAndGrid; carries: the five layer flags and
  AdjustmentLayers carry LayersPanel, QuickMask carries Brush, ContentAwareFill carries Fill, Guides carries
  Rulers); `_selected` is a set of single flags, initial set is every row with `initial.HasFlag(row.Value)`;
  checking adds the row and what it carries, unchecking removes it and every row that carries it; a group box is
  checked when all its rows are; `_syncing` guards programmatic `IsChecked`. One `InMemoryEditorSettingsStore` per
  frame. `Start()` builds the session (`EditorHost.ForWindow`, `ClipboardService.Create(engine, () =>
  window.Handle)`, presets only with Develop), registry, workspace, menu and `CreateView()` with `Height = 560`,
  hooks `ActiveChanged`, `AvailabilityChanged` and `PreviewKeyDown`, then `_ = OpenSampleAsync(generation)` (no
  async void; a stale generation disposes the document). `Stop()` in the order the first Addendum gives;
  `OnDisposing` calls it.
- Sample picture: a 640 x 420 24-bit bottom-up BMP (14-byte file header, 40-byte info header, rows padded to four
  bytes, BGR), gradient with a disc, written to `%TEMP%/darkraise-win32ui-demo/sample.bmp`.
- Verify: `tools/app.sh demo stop`, `tools/build.sh` for the demo, then the `--settle 3000` capture of the three
  labels in dark and light, and open the six PNGs against spec section 12 item 5.

### Task 15 (README, changelog, register), verified

- README today: intro, `## Namespaces` table, `## A minimal host`, `## Several workspaces, Develop and menus` (its
  "Hiding Develop" and "Menus" bullets are the ones to replace; the menus bullet names Filter), `## The open
  documents`, `## A host's own file formats`, `## Flattened pixels…`, `## Recovery off`.
- CHANGELOG Unreleased: the bullet "`EditorSessionOptions.ShowDevelop` (default true) with optional
  `DevelopPresets`, and `ImageEditorWorkspace.ShowsDevelop`." and the `EditorMenus` bullet under Added;
  `### Changed` follows.
- Register tool: `register set FILE ID STATE [--note TEXT] [--assigned TEXT] [--acceptance TEXT]`. Rows 2 to 5 have
  acceptance cells already; row 7's note gains the `ImageEditorMenus` reads-by-position warning.

### Still to do after Task 15 is written

Remove the DRAFT comment; `plan-lint` to 0 errors; self-review (one round); set register rows 2 to 5 to planned;
codex gate, then the plan review (`judge-opus`, since codex is off); record the Plan review line; ask the owner to
accept the nine added decisions; handoff.
