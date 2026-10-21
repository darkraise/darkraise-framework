# Editor Features Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make everything in the embedded image editor beyond view, crop and canvas transforms opt-in through one `EditorFeatures` flag per tool, panel and capability, with chrome that adapts, simpler hosting and a demo page.

**Architecture:** One internal table, `EditorFeatureMap`, says which tool, command and panel each flag owns. What a disabled flag owns is not built: the tool selection filters the rail, the workspace's `CommandDispatcher` refuses a disabled id, and the workspace builds each optional part (panels, Quick Mask, Free Transform, inpaint runner, guides, grid) only when a flag needs it. Menus and shortcuts read the same table.

**Tech Stack:** C# / .NET 10, `Darkraise.Imaging.Editor` over `Darkraise.Win32UI`, xUnit v3 on Microsoft Testing Platform.

**Spec:** docs/superpowers/specs/2026-10-13-editor-features-design.md

**Execution:** inline — `claude --model sonnet --effort high` — 2 of 15 tasks are heavy (Tasks 2 and 4) and are delegated; the rest are self-implemented

**Plan review:** 2026-10-14 — dr-superpowers:judge-opus — executability 16 / coherence 18 / coverage 14 / assumptions 13 (round 1)

**Parallelism:** sequential — nearly every flag's gating passes through the one constructor in `ImageEditorWorkspace.cs` (spec's Execution strategy line)

## Global Constraints

- `FW` is `C:/Repositories/Personal/darkraise-framework`; `DF` is `C:/Repositories/Personal/darkfoto`. Tasks 1 to 11 and 13 to 15 work in `FW`; Task 12 works in `DF`. Never touch `C:/Repositories/Personal/darkraise-modder`.
- Work on the existing branch `feat/editor-features` in `FW`; do not cut it again. Commits are local only; never push and never merge. The working tree is clean before Task 1 starts (`git status --short` prints nothing).
- From the end of Task 2 until Task 12 is done, darkfoto does not compile against this branch, and the modder does not compile until its own session: build neither before Task 12, and never build the modder.
- No test creates a window handle. Editor tests are headless through `EditorTestHost` (`tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`), whose `Post` runs the action synchronously.
- Editor tests need no collection attribute (a module initializer sets the theme). The test project has implicit usings; every test file still writes `using Xunit;`. Test classes are `public sealed`.
- Run editor tests with `tools/test.sh --project editor <filter text>` from `FW`; never raw `dotnet test`. A step that says "the whole editor suite" runs `tools/test.sh --project editor --timeout 1800` as a background task and waits for its completion notification; it must report no failed test.
- A step that says "as a background task" starts the command in the background and waits for its completion notification. Never poll with a sleep loop, and never run two builds or suites at once.
- `Darkraise.Imaging.Editor` and its test project have `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: an analyzer warning is a build error. Fix the code; never add a suppression.
- Format every changed C# file with `csharpier format <files>` (the standalone tool, not `dotnet csharpier`) before committing.
- Write no comment beyond the ones a step gives. Commit messages are conventional (`<type>(<scope>): <subject>`, subject 50 characters at most, imperative, no period) with no attribution lines.
- `docs/superpowers/` is git-ignored: stage a file there with `git add -f`.
- A `git commit` can fail once on `.git/index.lock` because another tool briefly runs git here. Confirm the lock file is gone and retry; never delete it.
- If a test outside the task's own files fails after a change, stop and report it. Do not edit it.
- `grep` is the search tool in Git Bash on this machine (`rg` and `fd` are not installed there).
- Kill a running demo before rebuilding it (`tools/app.sh demo stop`); stop only processes this session started.

## Contracts

- `EditorFeatures` — public `[Flags] enum : long` in `src/Darkraise.Imaging.Editor/EditorFeatures.cs`, namespace `Darkraise.Imaging.Editor`, members exactly as Task 1 Step 3 gives them. A flag is on when `features.HasFlag(flag)`. Produced by Task 1, consumed by every later task.
- `EditorFeatureMap` — internal static class, produced by Task 1: `IsEnabled(ToolId, EditorFeatures) : bool`, `IsEnabled(CommandId, EditorFeatures) : bool`, `IsPanelEnabled(string panelId, EditorFeatures) : bool`, `AnySelection(EditorFeatures) : bool`, `AnyPainting(EditorFeatures) : bool`, `AnyBrush(EditorFeatures) : bool`, `AnyTransform(EditorFeatures) : bool`, `NeedsInpaint(EditorFeatures) : bool`. Consumed by Tasks 3, 4, 5, 8, 9.
- `FeatureExpectations` — internal static test helper in `tests/Darkraise.Imaging.Editor.Tests/FeatureExpectations.cs`, produced by Task 1: `Flags : EditorFeatures[]` (33, bit order), `OwnBit(flag)`, `Without(flag)`, `WithoutAny(params flags)`, `EveryFlag() : TheoryData<EditorFeatures>`, `ToolsOf(flag) : ToolId[]`, `CommandsOf(flag) : CommandId[]`, `RegisteredCommandsOf(flag) : CommandId[]`, `PanelsOf(flag) : string[]`, `BaselineTools`, `BaselineCommands`, `SharedPieces() : TheoryData<CommandId, EditorFeatures, EditorFeatures>`. Consumed by Tasks 3, 4, 5, 8, 9.
- The workspace constructor's local `features` (`var features = session.Features;` in `ImageEditorWorkspace.cs`) — produced by Task 2, used by Tasks 4, 5, 6, 7 and 9.
- `LayerActions(Action<CommandId> Invoke, Func<CommandId, bool> CanExecute, Func<CommandId, bool>? IsAvailable = null)` — produced by Task 5.
- `EditorSessionOptions.Features { get; init; } = EditorFeatures.None`, `ImageEditorSession.Features`, `ImageEditorWorkspace.Features` — public, produced by Task 2. `ShowDevelop` and `ShowsDevelop` no longer exist after Task 2.
- `EditorMenuSource(CommandDispatcher Commands, Func<CommandId, string?> ShortcutText, EditorFeatures Features, Func<CommandId, bool>? IsChecked = null, Func<CommandId, string?>? CommandLabel = null)` — produced by Task 2, consumed by Tasks 8 and 12.
- `EditorTestHost(Action<…SettingsStore>? seedSettings = null, EditorFeatures features = EditorFeatures.All)` — produced by Task 2 (the store type is `FakeEditorSettingsStore` until Task 10 renames it to `InMemoryEditorSettingsStore`); a test passes a lambda or a method taking `IEditorSettingsStore`, never the store's type name.
- `ToolSelection(EditorFeatures)`, `ToolSelection.Groups : ImmutableArray<ToolGroup>`, `ToolSelection.IsEnabled(ToolId) : bool` (public), `ToolSelection.Features` and `ToolManager.GroupsFor(EditorFeatures) : ImmutableArray<ToolGroup>` (internal) — produced by Task 3, consumed by Tasks 4 and 6.
- `CommandDispatcher(Action<CommandId, Exception>? onError = null, Action<CommandId>? onUnavailable = null, Func<CommandId, bool>? isEnabled = null)`: `Register` returns without binding an id the filter refuses — produced by Task 4.
- `ImageEditorWorkspace.QuickMask` throws `InvalidOperationException` without `EditorFeatures.QuickMask` — produced by Task 4.
- `PanelRegionView.Build(EditorFeatures features = EditorFeatures.All) : PanelRegion` and `PanelRegionView.UpdatePaneVisibility(PanelRegion) : void` (public) — produced by Task 5.
- `MoveOptionsViewModel.AutoSelectFixed { get; init; }` (public), `ImageEditorWorkspace.LayersModelForTest : LayersPanelViewModel?` and `LayersPanelViewModel.RendersThumbnails : bool` (internal) — produced by Task 6.
- `ShortcutResolver.Resolve(ImmutableDictionary<string, string?>? overrides, Func<CommandId, bool>? isEnabled = null)` and `ShortcutManager(…, Func<bool>? isModalOpen = null, Func<CommandId, bool>? isEnabled = null)` — produced by Task 9.
- `EditorHost.ForWindow(Window, IEditorSettingsStore) : EditorHost`, `ClipboardService.Create(EngineRuntime, Func<IntPtr>) : ClipboardService`, `InMemoryEditorSettingsStore` (public sealed, in `EditorSettings.cs`) — produced by Task 10, consumed by Task 14.
- `tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs` — created by Task 3, extended by Tasks 9 and 11.
- `tests/Darkraise.Imaging.Editor.Tests/FeatureGatingTests.cs` — created by Task 4, extended by Task 5.
- Capture option: environment variable `DRUI_CAPTURE_SETTLE_MS` and `tools/capture.sh --settle <ms>` — produced by Task 13, consumed by Task 14.
- Demo page labels: `Image Editor: Baseline`, `Image Editor: Subset`, `Image Editor: Everything` — produced by Task 14, consumed by Task 15.
- Commit subjects Task 15's gates read back: `feat(editor): add hosting helpers` (Task 10, the last commit that changes a C# file under `src`), `feat(app): follow the editor's feature flags` (Task 12, in darkfoto), `feat(demo): add image editor pages` (Task 14, the last commit under `samples`).

## Assumptions (evidence)

Read from source at framework `aabc29cc`, darkfoto `d2d8b339` and modder `5a0efe91` on 2026-10-13 unless marked.

- `codex-gate usable=false reason=plugin-not-enabled review=false lane=false` (executor gate probe, 2026-10-13): `codex off — plugin-not-enabled`, so no task carries an `**Executor:**` line.
- `ImageEditorWorkspace`'s constructor is the only place that builds the dispatcher, the panels, Quick Mask, Free Transform, the inpaint runner, the guide overlay and the grid (`ImageEditorWorkspace.cs`, constructor). Every registrar guards a registration with `dispatcher.IsRegistered(id)` and tolerates an id that never binds (`SelectionCommandRegistrar.Bind`, `ClipboardCommandRegistrar.Bind`, `ImageCommandRegistrar.Bind`, `DevelopCommandRegistrar.Bind`); `CommandDispatcher.Unregister` returns false for an unbound id.
- `ToolManager.Attach` registers one command per rail group plus `BrushLarger` and `BrushSmaller`; `ToolRailView.Build` reads `tools.Rail` and takes a nullable `QuickMaskToggle`; `ToolOptionsBarView.Build` takes a nullable gesture and a nullable font catalogue (their signatures).
- `PanelRegionView.Build()` is called with no argument by nine tests here and by darkfoto's `ShellTestHost` and `PanelLayoutControllerTests`, so the new parameter keeps a default. `PanelLayoutController.ApplyViewMode` is called only by `DevelopSessionCoordinator` (four call sites).
- `ShortcutTable.Defaults` has no chord for `Fill` or `ToggleRulers`, so Task 9 asserts on `ToolBrush`, `ToggleGuides`, `ToggleGrid`, `Preferences` and `NewLayer`. `ShortcutResolver.Resolve` is called by `ShortcutManager.Reload` and by one darkfoto test, which the optional parameter leaves compiling.
- `FakeEditorSettingsStore` is named only in `EditorTestHost.cs` and `ImageEditorSessionTests.cs` today (`grep -rn FakeEditorSettingsStore` over the three repositories); Task 5 adds two uses in `PanelRegionTests.cs`, and Task 10 renames it in all three files.
- `ThemedDialogs.Error(string message, string? title = null)` and `.Warning` have an optional parameter, so they need a lambda; `FileDialogs.SaveFileAsync(Window owner, string? filter, string? initialDir, string? defaultName, DialogPresentation, CancellationToken)`; `MessageLoop.BeginInvoke(Action)`; `Window.FocusedControl`, `Window.PerformLayout()`, `Window.MainWindow`, `Window.PreviewKeyDown` (`event Func<KeyChord, bool>?`); `ModalDialog.IsOpen` (their declarations).
- The fixture `tests/assets/verification/golden/blend-modes/inputs/source.png` is a 256 × 256 RGBA PNG (`file`, 2026-10-13); `MinimalHostTests.Fixture()` returns its copied path.
- The demo builds its pages through `ComponentDemos.Page(title, description, body…)` and `Section(heading, code, items…)`; `Entry(Name, Icon, Build, Category)`; a page's controls are disposed when the page is left (`ZoomDemos.ZoomPercentLabel.OnDisposing`). The capture harness waits a fixed 240 ms per page (`CaptureHarness.RunCell`).
- darkfoto: `fix/codec-comment` is one commit ahead of `main` and not merged, and darkfoto has no `feat/editor-features` branch (`git log --oneline main..fix/codec-comment` prints `d2d8b339`, 2026-10-14). Task 12 Step 1 stops if that is still true. `build/verify-format.ps1` and `.csharpierrc.json` exist in darkfoto. Its only readers of what this plan changes are `ShellWindowBuilder.cs` (the one `EditorSessionOptions`) and `MenuBarBuilder.cs` (the one `EditorMenuSource`); `MenuBarTests.cs` and `ShellWindowBuilderTests.cs` hold the only menu-structure assertions (`grep -rn` over `src` and `tests`, 2026-10-14). `Darkfoto.App.Tests` has fourteen test namespaces, the ones Task 12's loop names.
- Read 2026-10-14 at framework `b1b5fb35`: `ContainerControl.Remove` disposes the removed control's tree, and `DisposeTree` disposes children before their parent, so a demo page's editor controls are already disposed when the frame's `OnDisposing` runs; `MessageLoop` installs `Win32UISynchronizationContext` on the UI thread (`MessageLoop.cs:77`); the engine's workers are background threads (`WorkerPool.cs:23`); the demo window is 1200 × 800 (`ApplicationConfiguration.WindowWidth`, `WindowHeight`) and reads `DRUI_ZOOM_LEVEL` (`App.cs`); a page's builder runs when the page is navigated to (`ShellViewModel.AddControlPage`), and a page's label is its entry's name; `Window.MainWindow` is the first window created (`Window.cs:52`).
- A foreground shell command is limited to ten minutes, so darkfoto's build and format gate and every whole suite run as background tasks.
- The modder's `ImageEditorMenus` reads the editor's menus by position (`Items[5]` is View, `Items[6]` is Panels). Removing Filter moves them, so register row 7's note is extended in Task 15; the modder change itself stays that row's.
- unverified — Task 1 verifies it: the `long`-backed `[Flags]` enum compiles with no analyzer warning under `latest-recommended`. Task 1 Step 4 names what to do if it does not.
- unverified — Task 6 verifies it: a file pasted over the fixture becomes the topmost layer and is opaque at document point (128, 128), and canvas mouse coordinates equal `EditorDocument.View.DocumentToScreen` coordinates headless. Task 6 Step 4 reports instead of weakening the test.
- unverified — Task 7 verifies it: with the fixture fitted to an 800 × 600 canvas the snap tolerance (`8 / scale` document pixels) is at least 1, so (101, 101) snaps to the 20-pixel grid at (100, 100).
- unverified — Task 11 verifies it: a crop drawn through the canvas's mouse seam and committed with Enter runs headless. Task 11 Step 2 reports instead of weakening the test.
- unverified — Task 14 verifies it: `Window.CaptureClient` shows the editor's canvas pixels. Task 14 Step 6 names what to report if the canvas is blank.
- unverified — Task 14 verifies it: the engine's BMP reader opens the 24-bit picture the demo writes, the page fits the demo window at zoom level −2, and a workspace and session dispose cleanly after their controls were disposed (leaving a page). Task 14 Steps 5 and 6 name what to do for each.

Decisions this plan adds to the approved spec. The owner has not seen them yet and is asked to accept them before execution:

1. **One choke point for commands.** `CommandDispatcher` gains an optional filter and `Register` ignores an id the filter refuses. The workspace builds its dispatcher with `id => EditorFeatureMap.IsEnabled(id, features)`, so every registrar, the tools and the host are gated with no per-call `if`. Consequence: a host's own `Register(CommandId.Preferences, …)` is ignored while the `Preferences` flag is off.
2. `PanelRegionView.Build(EditorFeatures features = EditorFeatures.All)` keeps a default, and `PanelRegionView.UpdatePaneVisibility(PanelRegion)` is a new public method.
3. `EditorMenuSource`'s parameter order becomes `(Commands, ShortcutText, Features, IsChecked = null, CommandLabel = null)`, because a required parameter cannot follow optional ones.
4. `FocusLayerContent` and `FocusLayerMask` (in the enum, registered by nothing) map to `LayerMasks`.
5. New members beyond the spec's list: `ToolSelection(EditorFeatures)`, `ToolSelection.Groups`, `ToolSelection.IsEnabled`, `MoveOptionsViewModel.AutoSelectFixed`, and the internal seams `ToolSelection.Features`, `ToolManager.GroupsFor`, `ImageEditorWorkspace.LayersModelForTest`, `LayersPanelViewModel.RendersThumbnails`.
6. **Capture settle.** The capture harness waits 240 ms after navigating; an editor page needs an engine, an asynchronous open and a first frame. Task 13 adds `DRUI_CAPTURE_SETTLE_MS` (default 240) and `tools/capture.sh --settle <ms>`.
7. **Demo picture.** A 24-bit BMP generated in code (a gradient with a drawn disc) is written under the system temporary directory and opened through `EngineDocumentOpenPort`, then one empty layer is added. The spec asked for a painted mark on the second layer; painting through the paint port from demo code was not worth the API surface.
8. The per-flag "absent" check of spec §9 test 3 is split by layer: rail and dispatcher in Task 4, panel column in Task 5, menus in Task 8, chords in Task 9. The shortcut half runs on a `ShortcutManager` with the map's filter, without an engine, to keep the suite fast.
9. `EditorHost.ForWindow`'s test asserts that every member is set and that `IsModalOpen` is false with no dialog; an open `ModalDialog` needs the framework's internal input router, which the editor's tests cannot reach.
10. **Captures at a reduced zoom.** The three demo pages are captured with `DRUI_ZOOM_LEVEL=-2`, because the checkboxes, the menus and a 560-pixel editor do not fit the demo's 800-pixel window at full size.
11. **The demo's rebuild on a checkbox change has no check.** The capture builds each page once and leaves it; nothing ticks a checkbox. Task 14's report says so.
12. **darkfoto's documents follow the menu move.** Task 12 also corrects the three `Layer ▸ Transform ▸` comments in `DistortPerspectiveCheck.cs`, `docs/shortcuts.md` and `docs/design/08-transforms-geometry.md`.
13. **Register rows 2 to 5 stay `planned` until the branch is finished.** Task 15 only extends row 7's note with the menu-order warning; finishing decides `done` or `verify` from the acceptance cells.
14. **README order.** The README leads with the minimal host, the baseline, the flag tables and the menu table, then an upgrading note, and the namespace table moves below them.
15. **The `ShowDevelop` gate reads C# files only.** Spec §12 item 6 searches all of `src`, but spec §8 asks the README, which is under `src`, to record the removed switch by name. Tasks 2 and 15 search `--include=*.cs`.
16. **The Layers panel follows its sub-flags.** Its footer buttons and right-click rows run the view-model directly, so Task 5 adds `LayerActions.IsAvailable` and leaves out the mask, group, clip and adjustment entries whose flag is off (plan review, 2026-10-14).
17. **darkfoto's merge is checked before Task 1.** Task 1 Step 1 stops the plan while `fix/codec-comment` is unmerged, so execution never halts half-way at Task 12.

Plan review, round 1 (2026-10-14): assumptions scored 13, in the borderline band. Decision: accepted without a second round, because the five Important findings are fixed above and the five remaining unverified assumptions each name the step that verifies them and what to report.

## Task index

1. Flags and the feature map
2. Session options carry Features; ShowDevelop removed
3. Tool selection and tool manager follow the features
4. Commands gated at the dispatcher; optional parts
5. Panel column
6. Layers without the panel
7. Rulers, guides, grid
8. Menus
9. Shortcuts
10. Hosting helpers and the settings store
11. Baseline journey test
12. darkfoto follows
13. Capture settle option
14. Demo pages and captures
15. README, changelog, register, final gates

---

### Task 1: Flags and the feature map

**Files:**
- Create: `src/Darkraise.Imaging.Editor/EditorFeatures.cs`
- Create: `src/Darkraise.Imaging.Editor/EditorFeatureMap.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/FeatureExpectations.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/EditorFeaturesTests.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/EditorFeatureMapTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `EditorFeatures`, `EditorFeatureMap`, `FeatureExpectations` (Contracts).

**Items:** 4, 5

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Check the branch and the tree**

```bash
cd C:/Repositories/Personal/darkraise-framework
git rev-parse --abbrev-ref HEAD
git status --short
git -C C:/Repositories/Personal/darkfoto branch --no-merged main --list fix/codec-comment
```

Expected: the first command prints `feat/editor-features` and the other two print nothing. If either of the first two differs, stop and report it. If the third prints `fix/codec-comment`, darkfoto's finished branch is not merged into its `main` yet, and Task 12 cannot cut its branch: stop before any work and report "darkfoto's fix/codec-comment is not merged into main; the owner merges it before this plan starts". Do not merge it.

- [ ] **Step 2: Write the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/FeatureExpectations.cs`:

```csharp
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// What each feature flag owns, written out from the feature spec's tables rather than read from the map under
/// test.
/// </summary>
internal static class FeatureExpectations
{
    /// <summary>The thirty-three flags in bit order: a flag's own bit is its index here.</summary>
    public static readonly EditorFeatures[] Flags =
    [
        EditorFeatures.LayersPanel,
        EditorFeatures.LayerMasks,
        EditorFeatures.LayerGroups,
        EditorFeatures.LayerMerging,
        EditorFeatures.LayerClipping,
        EditorFeatures.LayerTransform,
        EditorFeatures.Brush,
        EditorFeatures.Pencil,
        EditorFeatures.Eraser,
        EditorFeatures.PaintBucket,
        EditorFeatures.Gradient,
        EditorFeatures.Eyedropper,
        EditorFeatures.Fill,
        EditorFeatures.ColorPanel,
        EditorFeatures.Marquee,
        EditorFeatures.Lasso,
        EditorFeatures.MagicWand,
        EditorFeatures.QuickMask,
        EditorFeatures.CloneStamp,
        EditorFeatures.SpotHealing,
        EditorFeatures.HealingBrush,
        EditorFeatures.ContentAwareFill,
        EditorFeatures.Text,
        EditorFeatures.Shapes,
        EditorFeatures.FreeTransform,
        EditorFeatures.DistortPerspective,
        EditorFeatures.HistoryPanel,
        EditorFeatures.Rulers,
        EditorFeatures.Guides,
        EditorFeatures.Grid,
        EditorFeatures.AdjustmentLayers,
        EditorFeatures.Develop,
        EditorFeatures.Preferences,
    ];

    public static readonly ToolId[] BaselineTools = [ToolId.Move, ToolId.Crop, ToolId.Hand, ToolId.Zoom];

    public static readonly CommandId[] BaselineCommands =
    [
        CommandId.ToolMove,
        CommandId.ToolCrop,
        CommandId.ToolHand,
        CommandId.ToolZoom,
        CommandId.TemporaryPan,
        CommandId.NewDocument,
        CommandId.Open,
        CommandId.Save,
        CommandId.SaveAs,
        CommandId.ExportAs,
        CommandId.CloseDocument,
        CommandId.Exit,
        CommandId.Undo,
        CommandId.Redo,
        CommandId.StepBackward,
        CommandId.RedoAlt,
        CommandId.Cut,
        CommandId.Copy,
        CommandId.CopyMerged,
        CommandId.Paste,
        CommandId.ImageSize,
        CommandId.CanvasSize,
        CommandId.RevealAll,
        CommandId.RotateCanvas90Cw,
        CommandId.RotateCanvas90Ccw,
        CommandId.RotateCanvas180,
        CommandId.RotateCanvasArbitrary,
        CommandId.FlipCanvasHorizontal,
        CommandId.FlipCanvasVertical,
        CommandId.ZoomFit,
        CommandId.ZoomActual,
        CommandId.ZoomIn,
        CommandId.ZoomOut,
        CommandId.ShowShortcutCheatSheet,
        CommandId.OpenLogFolder,
        CommandId.ShowAbout,
    ];

    // In the enum and the map, registered by no workspace: the host registers Preferences, and nothing
    // registers the two focus ids.
    private static readonly CommandId[] NeverRegistered =
    [
        CommandId.Preferences,
        CommandId.FocusLayerContent,
        CommandId.FocusLayerMask,
    ];

    public static EditorFeatures OwnBit(EditorFeatures flag) => (EditorFeatures)(1L << Array.IndexOf(Flags, flag));

    /// <summary>Everything except <paramref name="flag"/>'s own bit, which also turns off each flag that carries it.</summary>
    public static EditorFeatures Without(EditorFeatures flag) => EditorFeatures.All & ~OwnBit(flag);

    public static EditorFeatures WithoutAny(params EditorFeatures[] flags)
    {
        var result = EditorFeatures.All;
        foreach (var flag in flags)
            result &= ~OwnBit(flag);
        return result;
    }

    public static TheoryData<EditorFeatures> EveryFlag()
    {
        var data = new TheoryData<EditorFeatures>();
        foreach (var flag in Flags)
            data.Add(flag);
        return data;
    }

    public static ToolId[] ToolsOf(EditorFeatures flag) =>
        flag switch
        {
            EditorFeatures.Brush => [ToolId.Brush],
            EditorFeatures.Pencil => [ToolId.Pencil],
            EditorFeatures.Eraser => [ToolId.Eraser],
            EditorFeatures.PaintBucket => [ToolId.PaintBucket],
            EditorFeatures.Gradient => [ToolId.Gradient],
            EditorFeatures.Eyedropper => [ToolId.Eyedropper],
            EditorFeatures.Marquee => [ToolId.MarqueeRect, ToolId.MarqueeEllipse],
            EditorFeatures.Lasso => [ToolId.Lasso, ToolId.PolygonLasso],
            EditorFeatures.MagicWand => [ToolId.Wand],
            EditorFeatures.CloneStamp => [ToolId.Clone],
            EditorFeatures.SpotHealing => [ToolId.SpotHeal],
            EditorFeatures.HealingBrush => [ToolId.HealingBrush],
            EditorFeatures.Text => [ToolId.Type],
            EditorFeatures.Shapes => [ToolId.Shapes],
            _ => [],
        };

    /// <summary>
    /// The commands <paramref name="flag"/> alone turns on and its absence turns off. A command two flags share
    /// (the B, G and J rail chords, the selection and colour commands) is in <see cref="SharedPieces"/> instead.
    /// </summary>
    public static CommandId[] CommandsOf(EditorFeatures flag) =>
        flag switch
        {
            EditorFeatures.LayersPanel =>
            [
                CommandId.NewLayer,
                CommandId.DuplicateLayer,
                CommandId.DeleteLayer,
                CommandId.TogglePanelLayers,
            ],
            EditorFeatures.LayerMasks =>
            [
                CommandId.AddLayerMaskRevealAll,
                CommandId.AddLayerMaskHideAll,
                CommandId.DeleteLayerMask,
                CommandId.ApplyLayerMask,
                CommandId.ToggleLayerMaskEnabled,
                CommandId.ToggleLayerMaskLinked,
                CommandId.FocusLayerContent,
                CommandId.FocusLayerMask,
            ],
            EditorFeatures.LayerGroups => [CommandId.GroupLayers, CommandId.UngroupLayers],
            EditorFeatures.LayerMerging =>
            [
                CommandId.MergeDown,
                CommandId.MergeVisible,
                CommandId.Flatten,
                CommandId.Rasterize,
            ],
            EditorFeatures.LayerClipping => [CommandId.ClipToBelow],
            EditorFeatures.LayerTransform =>
            [
                CommandId.RotateLayer90Cw,
                CommandId.RotateLayer90Ccw,
                CommandId.RotateLayer180,
                CommandId.FlipLayerHorizontal,
                CommandId.FlipLayerVertical,
            ],
            EditorFeatures.Eraser => [CommandId.ToolEraser],
            EditorFeatures.Eyedropper => [CommandId.ToolEyedropper],
            EditorFeatures.Fill => [CommandId.Fill],
            EditorFeatures.ColorPanel => [CommandId.TogglePanelColor],
            EditorFeatures.Marquee => [CommandId.ToolMarquee],
            EditorFeatures.Lasso => [CommandId.ToolLasso],
            EditorFeatures.MagicWand => [CommandId.ToolWand],
            EditorFeatures.QuickMask => [CommandId.ToolQuickMask],
            EditorFeatures.CloneStamp => [CommandId.ToolClone],
            EditorFeatures.Text => [CommandId.ToolType],
            EditorFeatures.Shapes => [CommandId.ToolShapes],
            EditorFeatures.FreeTransform => [CommandId.FreeTransform],
            EditorFeatures.DistortPerspective => [CommandId.Distort, CommandId.Perspective],
            EditorFeatures.HistoryPanel => [CommandId.TogglePanelHistory],
            EditorFeatures.Rulers => [CommandId.ToggleRulers],
            EditorFeatures.Guides => [CommandId.ToggleGuides],
            EditorFeatures.Grid => [CommandId.ToggleGrid],
            EditorFeatures.AdjustmentLayers =>
            [
                CommandId.NewAdjustmentCurves,
                CommandId.NewAdjustmentLevels,
                CommandId.NewAdjustmentHueSaturation,
                CommandId.NewAdjustmentBrightnessContrast,
                CommandId.NewAdjustmentExposure,
                CommandId.NewAdjustmentVibrance,
                CommandId.NewAdjustmentColorBalance,
                CommandId.NewAdjustmentBlackAndWhite,
                CommandId.NewAdjustmentInvert,
                CommandId.TogglePanelProperties,
                CommandId.TogglePanelAdjustments,
            ],
            EditorFeatures.Develop =>
            [
                CommandId.EnterDevelop,
                CommandId.ExitDevelop,
                CommandId.CommitDevelop,
                CommandId.ResetDevelop,
                CommandId.ToggleDevelopCompare,
                CommandId.ToggleDevelopCrop,
            ],
            EditorFeatures.Preferences => [CommandId.Preferences],
            _ => [],
        };

    /// <summary><see cref="CommandsOf"/> less the ids no workspace registers.</summary>
    public static CommandId[] RegisteredCommandsOf(EditorFeatures flag) => [.. CommandsOf(flag).Except(NeverRegistered)];

    public static string[] PanelsOf(EditorFeatures flag) =>
        flag switch
        {
            EditorFeatures.LayersPanel => [PanelRegionView.LayersPanelId],
            EditorFeatures.HistoryPanel => [PanelRegionView.HistoryPanelId],
            EditorFeatures.ColorPanel => [PanelRegionView.ColorPanelId],
            EditorFeatures.AdjustmentLayers => [PanelRegionView.PropertiesPanelId, PanelRegionView.AdjustmentsPanelId],
            EditorFeatures.Develop => [PanelRegionView.DevelopPanelId],
            _ => [],
        };

    /// <summary>
    /// The commands several flags share: the command, the least that turns it on, and everything else with the
    /// flags that turn it on removed.
    /// </summary>
    public static TheoryData<CommandId, EditorFeatures, EditorFeatures> SharedPieces()
    {
        var noSelection = WithoutAny(
            EditorFeatures.Marquee,
            EditorFeatures.Lasso,
            EditorFeatures.MagicWand,
            EditorFeatures.QuickMask
        );
        var noPainting = WithoutAny(
            EditorFeatures.Brush,
            EditorFeatures.Pencil,
            EditorFeatures.Eraser,
            EditorFeatures.PaintBucket,
            EditorFeatures.Gradient,
            EditorFeatures.Eyedropper,
            EditorFeatures.Fill,
            EditorFeatures.ColorPanel
        );
        var noBrushTool = WithoutAny(
            EditorFeatures.Brush,
            EditorFeatures.Pencil,
            EditorFeatures.Eraser,
            EditorFeatures.CloneStamp,
            EditorFeatures.HealingBrush,
            EditorFeatures.SpotHealing
        );
        return new TheoryData<CommandId, EditorFeatures, EditorFeatures>
        {
            { CommandId.SwapColors, EditorFeatures.ColorPanel, noPainting },
            { CommandId.ResetColors, EditorFeatures.Eyedropper, noPainting },
            { CommandId.BrushSmaller, EditorFeatures.SpotHealing, noBrushTool },
            { CommandId.BrushLarger, EditorFeatures.Eraser, noBrushTool },
            { CommandId.SelectAll, EditorFeatures.MagicWand, noSelection },
            { CommandId.Deselect, EditorFeatures.Lasso, noSelection },
            { CommandId.ReselectLast, EditorFeatures.Marquee, noSelection },
            { CommandId.InvertSelection, EditorFeatures.QuickMask, noSelection },
            { CommandId.ToggleExtras, EditorFeatures.Marquee, noSelection },
            { CommandId.Crop, EditorFeatures.Lasso, noSelection },
            { CommandId.AddLayerMaskFromSelection, EditorFeatures.LayerMasks | EditorFeatures.Marquee, noSelection },
            {
                CommandId.AddLayerMaskFromSelection,
                EditorFeatures.LayerMasks | EditorFeatures.Lasso,
                Without(EditorFeatures.LayerMasks)
            },
            { CommandId.ToolBrush, EditorFeatures.Pencil, WithoutAny(EditorFeatures.Brush, EditorFeatures.Pencil) },
            {
                CommandId.ToolBucketGradient,
                EditorFeatures.PaintBucket,
                WithoutAny(EditorFeatures.Gradient, EditorFeatures.PaintBucket)
            },
            {
                CommandId.ToolSpotHeal,
                EditorFeatures.HealingBrush,
                WithoutAny(EditorFeatures.SpotHealing, EditorFeatures.HealingBrush)
            },
        };
    }
}
```

Create `tests/Darkraise.Imaging.Editor.Tests/EditorFeaturesTests.cs`:

```csharp
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorFeaturesTests
{
    public static TheoryData<EditorFeatures, int, EditorFeatures> Bits() =>
        new()
        {
            { EditorFeatures.LayersPanel, 0, EditorFeatures.None },
            { EditorFeatures.LayerMasks, 1, EditorFeatures.LayersPanel },
            { EditorFeatures.LayerGroups, 2, EditorFeatures.LayersPanel },
            { EditorFeatures.LayerMerging, 3, EditorFeatures.LayersPanel },
            { EditorFeatures.LayerClipping, 4, EditorFeatures.LayersPanel },
            { EditorFeatures.LayerTransform, 5, EditorFeatures.LayersPanel },
            { EditorFeatures.Brush, 6, EditorFeatures.None },
            { EditorFeatures.Pencil, 7, EditorFeatures.None },
            { EditorFeatures.Eraser, 8, EditorFeatures.None },
            { EditorFeatures.PaintBucket, 9, EditorFeatures.None },
            { EditorFeatures.Gradient, 10, EditorFeatures.None },
            { EditorFeatures.Eyedropper, 11, EditorFeatures.None },
            { EditorFeatures.Fill, 12, EditorFeatures.None },
            { EditorFeatures.ColorPanel, 13, EditorFeatures.None },
            { EditorFeatures.Marquee, 14, EditorFeatures.None },
            { EditorFeatures.Lasso, 15, EditorFeatures.None },
            { EditorFeatures.MagicWand, 16, EditorFeatures.None },
            { EditorFeatures.QuickMask, 17, EditorFeatures.Brush },
            { EditorFeatures.CloneStamp, 18, EditorFeatures.None },
            { EditorFeatures.SpotHealing, 19, EditorFeatures.None },
            { EditorFeatures.HealingBrush, 20, EditorFeatures.None },
            { EditorFeatures.ContentAwareFill, 21, EditorFeatures.Fill },
            { EditorFeatures.Text, 22, EditorFeatures.None },
            { EditorFeatures.Shapes, 23, EditorFeatures.None },
            { EditorFeatures.FreeTransform, 24, EditorFeatures.None },
            { EditorFeatures.DistortPerspective, 25, EditorFeatures.None },
            { EditorFeatures.HistoryPanel, 26, EditorFeatures.None },
            { EditorFeatures.Rulers, 27, EditorFeatures.None },
            { EditorFeatures.Guides, 28, EditorFeatures.Rulers },
            { EditorFeatures.Grid, 29, EditorFeatures.None },
            { EditorFeatures.AdjustmentLayers, 30, EditorFeatures.LayersPanel },
            { EditorFeatures.Develop, 31, EditorFeatures.None },
            { EditorFeatures.Preferences, 32, EditorFeatures.None },
        };

    [Theory]
    [MemberData(nameof(Bits))]
    public void AFlagIsItsOwnBitPlusWhatItCarries(EditorFeatures flag, int bit, EditorFeatures carried)
    {
        Assert.Equal((EditorFeatures)(1L << bit) | carried, flag);
        Assert.Equal((EditorFeatures)(1L << bit), FeatureExpectations.OwnBit(flag));
    }

    [Fact]
    public void AllIsTheUnionOfTheThirtyThreeFlags()
    {
        var union = EditorFeatures.None;
        foreach (var flag in FeatureExpectations.Flags)
            union |= flag;

        Assert.Equal(33, FeatureExpectations.Flags.Length);
        Assert.Equal(union, EditorFeatures.All);
        Assert.Equal(33, long.PopCount((long)EditorFeatures.All));
    }

    [Fact]
    public void EachShorthandIsTheUnionOfItsFlags()
    {
        Assert.Equal(
            EditorFeatures.LayersPanel
                | EditorFeatures.LayerMasks
                | EditorFeatures.LayerGroups
                | EditorFeatures.LayerMerging
                | EditorFeatures.LayerClipping
                | EditorFeatures.LayerTransform,
            EditorFeatures.Layers
        );
        Assert.Equal(
            EditorFeatures.Brush
                | EditorFeatures.Pencil
                | EditorFeatures.Eraser
                | EditorFeatures.PaintBucket
                | EditorFeatures.Gradient
                | EditorFeatures.Eyedropper
                | EditorFeatures.Fill
                | EditorFeatures.ColorPanel,
            EditorFeatures.Painting
        );
        Assert.Equal(
            EditorFeatures.Marquee | EditorFeatures.Lasso | EditorFeatures.MagicWand | EditorFeatures.QuickMask,
            EditorFeatures.Selections
        );
        Assert.Equal(
            EditorFeatures.CloneStamp
                | EditorFeatures.SpotHealing
                | EditorFeatures.HealingBrush
                | EditorFeatures.ContentAwareFill,
            EditorFeatures.Retouching
        );
        Assert.Equal(EditorFeatures.FreeTransform | EditorFeatures.DistortPerspective, EditorFeatures.Transform);
        Assert.Equal(EditorFeatures.Rulers | EditorFeatures.Guides | EditorFeatures.Grid, EditorFeatures.GuidesAndGrid);
    }

    [Fact]
    public void RemovingADependency_TurnsOffTheFlagsThatCarryIt()
    {
        var withoutPanel = EditorFeatures.All & ~EditorFeatures.LayersPanel;

        Assert.False(withoutPanel.HasFlag(EditorFeatures.LayerMasks));
        Assert.False(withoutPanel.HasFlag(EditorFeatures.AdjustmentLayers));
        Assert.True(withoutPanel.HasFlag(EditorFeatures.Brush));
    }
}
```

Create `tests/Darkraise.Imaging.Editor.Tests/EditorFeatureMapTests.cs`:

```csharp
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorFeatureMapTests
{
    public static TheoryData<EditorFeatures> EveryFlag() => FeatureExpectations.EveryFlag();

    public static TheoryData<CommandId, EditorFeatures, EditorFeatures> SharedPieces() => FeatureExpectations.SharedPieces();

    [Fact]
    public void EveryToolAndEveryCommandHasAnEntry()
    {
        foreach (var tool in Enum.GetValues<ToolId>())
            Assert.True(EditorFeatureMap.IsEnabled(tool, EditorFeatures.All), $"{tool} is off with every feature on");
        foreach (var command in Enum.GetValues<CommandId>())
            Assert.True(EditorFeatureMap.IsEnabled(command, EditorFeatures.All), $"{command} is off with every feature on");
    }

    [Fact]
    public void WithNoFeatures_TheToolsAndCommandsAreTheBaseline()
    {
        var tools = Enum.GetValues<ToolId>().Where(t => EditorFeatureMap.IsEnabled(t, EditorFeatures.None));
        var commands = Enum.GetValues<CommandId>().Where(c => EditorFeatureMap.IsEnabled(c, EditorFeatures.None));

        Assert.Equal(FeatureExpectations.BaselineTools, tools);
        Assert.Equal(FeatureExpectations.BaselineCommands.Order(), commands.Order());
    }

    [Theory]
    [MemberData(nameof(EveryFlag))]
    public void AFlagTurnsOnWhatItOwns_AndItsAbsenceTurnsItOff(EditorFeatures flag)
    {
        var without = FeatureExpectations.Without(flag);

        foreach (var tool in FeatureExpectations.ToolsOf(flag))
        {
            Assert.True(EditorFeatureMap.IsEnabled(tool, flag), $"{tool} is off with only {flag}");
            Assert.False(EditorFeatureMap.IsEnabled(tool, without), $"{tool} is on without {flag}");
        }
        foreach (var command in FeatureExpectations.CommandsOf(flag))
        {
            Assert.True(EditorFeatureMap.IsEnabled(command, flag), $"{command} is off with only {flag}");
            Assert.False(EditorFeatureMap.IsEnabled(command, without), $"{command} is on without {flag}");
        }
        foreach (string panel in FeatureExpectations.PanelsOf(flag))
        {
            Assert.True(EditorFeatureMap.IsPanelEnabled(panel, flag), $"{panel} is off with only {flag}");
            Assert.False(EditorFeatureMap.IsPanelEnabled(panel, without), $"{panel} is on without {flag}");
        }
    }

    [Theory]
    [MemberData(nameof(SharedPieces))]
    public void ASharedCommand_IsOnWithTheLeastThatEnablesIt_AndOffWithEverythingElse(
        CommandId command,
        EditorFeatures on,
        EditorFeatures off
    )
    {
        Assert.True(EditorFeatureMap.IsEnabled(command, on));
        Assert.False(EditorFeatureMap.IsEnabled(command, off));
    }

    [Fact]
    public void TheInpaintRunnerIsNeededForContentAwareFillOrSpotHealing()
    {
        Assert.True(EditorFeatureMap.NeedsInpaint(EditorFeatures.ContentAwareFill));
        Assert.True(EditorFeatureMap.NeedsInpaint(EditorFeatures.SpotHealing));
        Assert.False(
            EditorFeatureMap.NeedsInpaint(
                FeatureExpectations.WithoutAny(EditorFeatures.ContentAwareFill, EditorFeatures.SpotHealing)
            )
        );
    }

    [Fact]
    public void AnUnknownPanelIdIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => EditorFeatureMap.IsPanelEnabled("nope", EditorFeatures.All));
    }
}
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `tools/test.sh --project editor EditorFeature`
Expected: a build failure naming `EditorFeatures` (`The type or namespace name 'EditorFeatures' could not be found`).

- [ ] **Step 4: Write the enum and the map**

Create `src/Darkraise.Imaging.Editor/EditorFeatures.cs`:

```csharp
namespace Darkraise.Imaging.Editor;

/// <summary>
/// What an editor session offers beyond its baseline (the canvas, the Move, Crop, Hand and Zoom tools, undo, the
/// clipboard, the Image menu's size, rotate and flip commands, zoom and export): one flag per tool, panel and
/// capability, with group names as unions. A flag is on when every one of its bits is set
/// (<c>features.HasFlag(flag)</c>), so a flag that depends on another carries that flag's bit.
/// </summary>
[Flags]
public enum EditorFeatures : long
{
    None = 0,

    // Layers
    LayersPanel = 1L << 0,
    LayerMasks = 1L << 1 | LayersPanel,
    LayerGroups = 1L << 2 | LayersPanel,
    LayerMerging = 1L << 3 | LayersPanel,
    LayerClipping = 1L << 4 | LayersPanel,
    LayerTransform = 1L << 5 | LayersPanel,

    // Painting
    Brush = 1L << 6,
    Pencil = 1L << 7,
    Eraser = 1L << 8,
    PaintBucket = 1L << 9,
    Gradient = 1L << 10,
    Eyedropper = 1L << 11,
    Fill = 1L << 12,
    ColorPanel = 1L << 13,

    // Selections
    Marquee = 1L << 14,
    Lasso = 1L << 15,
    MagicWand = 1L << 16,
    QuickMask = 1L << 17 | Brush,

    // Retouching
    CloneStamp = 1L << 18,
    SpotHealing = 1L << 19,
    HealingBrush = 1L << 20,
    ContentAwareFill = 1L << 21 | Fill,

    Text = 1L << 22,
    Shapes = 1L << 23,

    // Transform
    FreeTransform = 1L << 24,
    DistortPerspective = 1L << 25,

    HistoryPanel = 1L << 26,

    // Guides
    Rulers = 1L << 27,
    Guides = 1L << 28 | Rulers,
    Grid = 1L << 29,

    AdjustmentLayers = 1L << 30 | LayersPanel,
    Develop = 1L << 31,
    Preferences = 1L << 32,

    // Shorthand unions
    Layers = LayersPanel | LayerMasks | LayerGroups | LayerMerging | LayerClipping | LayerTransform,
    Painting = Brush | Pencil | Eraser | PaintBucket | Gradient | Eyedropper | Fill | ColorPanel,
    Selections = Marquee | Lasso | MagicWand | QuickMask,
    Retouching = CloneStamp | SpotHealing | HealingBrush | ContentAwareFill,
    Transform = FreeTransform | DistortPerspective,
    GuidesAndGrid = Rulers | Guides | Grid,
    All = Layers
        | Painting
        | Selections
        | Retouching
        | Text
        | Shapes
        | Transform
        | HistoryPanel
        | GuidesAndGrid
        | AdjustmentLayers
        | Develop
        | Preferences,
}
```

Create `src/Darkraise.Imaging.Editor/EditorFeatureMap.cs`:

```csharp
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The one table of what each <see cref="EditorFeatures"/> flag owns: which tools, commands and panels it turns
/// on. Every tool and command has an entry, and the baseline's answer true for any feature set. Nothing else in
/// the editor decides whether a tool, command or panel exists.
/// </summary>
internal static class EditorFeatureMap
{
    public static bool AnySelection(EditorFeatures features) =>
        features.HasFlag(EditorFeatures.Marquee)
        || features.HasFlag(EditorFeatures.Lasso)
        || features.HasFlag(EditorFeatures.MagicWand)
        || features.HasFlag(EditorFeatures.QuickMask);

    public static bool AnyPainting(EditorFeatures features) => (features & EditorFeatures.Painting) != EditorFeatures.None;

    /// <summary>Any tool the bracket keys resize.</summary>
    public static bool AnyBrush(EditorFeatures features) =>
        features.HasFlag(EditorFeatures.Brush)
        || features.HasFlag(EditorFeatures.Pencil)
        || features.HasFlag(EditorFeatures.Eraser)
        || features.HasFlag(EditorFeatures.CloneStamp)
        || features.HasFlag(EditorFeatures.HealingBrush)
        || features.HasFlag(EditorFeatures.SpotHealing);

    public static bool AnyTransform(EditorFeatures features) =>
        features.HasFlag(EditorFeatures.FreeTransform) || features.HasFlag(EditorFeatures.DistortPerspective);

    public static bool NeedsInpaint(EditorFeatures features) =>
        features.HasFlag(EditorFeatures.ContentAwareFill) || features.HasFlag(EditorFeatures.SpotHealing);

    public static bool IsEnabled(ToolId tool, EditorFeatures features) =>
        tool switch
        {
            ToolId.Move or ToolId.Crop or ToolId.Hand or ToolId.Zoom => true,
            ToolId.MarqueeRect or ToolId.MarqueeEllipse => features.HasFlag(EditorFeatures.Marquee),
            ToolId.Lasso or ToolId.PolygonLasso => features.HasFlag(EditorFeatures.Lasso),
            ToolId.Wand => features.HasFlag(EditorFeatures.MagicWand),
            ToolId.Brush => features.HasFlag(EditorFeatures.Brush),
            ToolId.Pencil => features.HasFlag(EditorFeatures.Pencil),
            ToolId.Eraser => features.HasFlag(EditorFeatures.Eraser),
            ToolId.Clone => features.HasFlag(EditorFeatures.CloneStamp),
            ToolId.SpotHeal => features.HasFlag(EditorFeatures.SpotHealing),
            ToolId.HealingBrush => features.HasFlag(EditorFeatures.HealingBrush),
            ToolId.Type => features.HasFlag(EditorFeatures.Text),
            ToolId.Gradient => features.HasFlag(EditorFeatures.Gradient),
            ToolId.PaintBucket => features.HasFlag(EditorFeatures.PaintBucket),
            ToolId.Eyedropper => features.HasFlag(EditorFeatures.Eyedropper),
            ToolId.Shapes => features.HasFlag(EditorFeatures.Shapes),
            _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, "This tool has no feature entry."),
        };

    public static bool IsEnabled(CommandId command, EditorFeatures features) =>
        command switch
        {
            CommandId.ToolMove
            or CommandId.ToolCrop
            or CommandId.ToolHand
            or CommandId.ToolZoom
            or CommandId.TemporaryPan
            or CommandId.NewDocument
            or CommandId.Open
            or CommandId.Save
            or CommandId.SaveAs
            or CommandId.ExportAs
            or CommandId.CloseDocument
            or CommandId.Exit
            or CommandId.Undo
            or CommandId.Redo
            or CommandId.StepBackward
            or CommandId.RedoAlt
            or CommandId.Cut
            or CommandId.Copy
            or CommandId.CopyMerged
            or CommandId.Paste
            or CommandId.ImageSize
            or CommandId.CanvasSize
            or CommandId.RevealAll
            or CommandId.RotateCanvas90Cw
            or CommandId.RotateCanvas90Ccw
            or CommandId.RotateCanvas180
            or CommandId.RotateCanvasArbitrary
            or CommandId.FlipCanvasHorizontal
            or CommandId.FlipCanvasVertical
            or CommandId.ZoomFit
            or CommandId.ZoomActual
            or CommandId.ZoomIn
            or CommandId.ZoomOut
            or CommandId.ShowShortcutCheatSheet
            or CommandId.OpenLogFolder
            or CommandId.ShowAbout => true,

            CommandId.ToolMarquee => features.HasFlag(EditorFeatures.Marquee),
            CommandId.ToolLasso => features.HasFlag(EditorFeatures.Lasso),
            CommandId.ToolWand => features.HasFlag(EditorFeatures.MagicWand),
            CommandId.ToolBrush => features.HasFlag(EditorFeatures.Brush) || features.HasFlag(EditorFeatures.Pencil),
            CommandId.ToolEraser => features.HasFlag(EditorFeatures.Eraser),
            CommandId.ToolClone => features.HasFlag(EditorFeatures.CloneStamp),
            CommandId.ToolSpotHeal => features.HasFlag(EditorFeatures.SpotHealing)
                || features.HasFlag(EditorFeatures.HealingBrush),
            CommandId.ToolType => features.HasFlag(EditorFeatures.Text),
            CommandId.ToolBucketGradient => features.HasFlag(EditorFeatures.Gradient)
                || features.HasFlag(EditorFeatures.PaintBucket),
            CommandId.ToolEyedropper => features.HasFlag(EditorFeatures.Eyedropper),
            CommandId.ToolShapes => features.HasFlag(EditorFeatures.Shapes),
            CommandId.ToolQuickMask => features.HasFlag(EditorFeatures.QuickMask),

            CommandId.SwapColors or CommandId.ResetColors => AnyPainting(features),
            CommandId.BrushSmaller or CommandId.BrushLarger => AnyBrush(features),
            CommandId.SelectAll
            or CommandId.Deselect
            or CommandId.ReselectLast
            or CommandId.InvertSelection
            or CommandId.ToggleExtras
            or CommandId.Crop => AnySelection(features),

            CommandId.NewLayer or CommandId.DuplicateLayer or CommandId.DeleteLayer or CommandId.TogglePanelLayers =>
                features.HasFlag(EditorFeatures.LayersPanel),
            CommandId.AddLayerMaskRevealAll
            or CommandId.AddLayerMaskHideAll
            or CommandId.DeleteLayerMask
            or CommandId.ApplyLayerMask
            or CommandId.ToggleLayerMaskEnabled
            or CommandId.ToggleLayerMaskLinked
            or CommandId.FocusLayerContent
            or CommandId.FocusLayerMask => features.HasFlag(EditorFeatures.LayerMasks),
            CommandId.AddLayerMaskFromSelection => features.HasFlag(EditorFeatures.LayerMasks) && AnySelection(features),
            CommandId.GroupLayers or CommandId.UngroupLayers => features.HasFlag(EditorFeatures.LayerGroups),
            CommandId.MergeDown or CommandId.MergeVisible or CommandId.Flatten or CommandId.Rasterize => features.HasFlag(
                EditorFeatures.LayerMerging
            ),
            CommandId.ClipToBelow => features.HasFlag(EditorFeatures.LayerClipping),
            CommandId.RotateLayer90Cw
            or CommandId.RotateLayer90Ccw
            or CommandId.RotateLayer180
            or CommandId.FlipLayerHorizontal
            or CommandId.FlipLayerVertical => features.HasFlag(EditorFeatures.LayerTransform),

            CommandId.Fill => features.HasFlag(EditorFeatures.Fill),
            CommandId.TogglePanelColor => features.HasFlag(EditorFeatures.ColorPanel),
            CommandId.FreeTransform => features.HasFlag(EditorFeatures.FreeTransform),
            CommandId.Distort or CommandId.Perspective => features.HasFlag(EditorFeatures.DistortPerspective),
            CommandId.TogglePanelHistory => features.HasFlag(EditorFeatures.HistoryPanel),
            CommandId.ToggleRulers => features.HasFlag(EditorFeatures.Rulers),
            CommandId.ToggleGuides => features.HasFlag(EditorFeatures.Guides),
            CommandId.ToggleGrid => features.HasFlag(EditorFeatures.Grid),

            CommandId.NewAdjustmentCurves
            or CommandId.NewAdjustmentLevels
            or CommandId.NewAdjustmentHueSaturation
            or CommandId.NewAdjustmentBrightnessContrast
            or CommandId.NewAdjustmentExposure
            or CommandId.NewAdjustmentVibrance
            or CommandId.NewAdjustmentColorBalance
            or CommandId.NewAdjustmentBlackAndWhite
            or CommandId.NewAdjustmentInvert
            or CommandId.TogglePanelProperties
            or CommandId.TogglePanelAdjustments => features.HasFlag(EditorFeatures.AdjustmentLayers),

            CommandId.EnterDevelop
            or CommandId.ExitDevelop
            or CommandId.CommitDevelop
            or CommandId.ResetDevelop
            or CommandId.ToggleDevelopCompare
            or CommandId.ToggleDevelopCrop => features.HasFlag(EditorFeatures.Develop),

            CommandId.Preferences => features.HasFlag(EditorFeatures.Preferences),

            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "This command has no feature entry."),
        };

    /// <summary>Whether the panel with one of <see cref="PanelRegionView"/>'s ids is in the column.</summary>
    public static bool IsPanelEnabled(string panelId, EditorFeatures features) =>
        panelId switch
        {
            PanelRegionView.DevelopPanelId => features.HasFlag(EditorFeatures.Develop),
            PanelRegionView.LayersPanelId => features.HasFlag(EditorFeatures.LayersPanel),
            PanelRegionView.HistoryPanelId => features.HasFlag(EditorFeatures.HistoryPanel),
            PanelRegionView.ColorPanelId => features.HasFlag(EditorFeatures.ColorPanel),
            PanelRegionView.PropertiesPanelId or PanelRegionView.AdjustmentsPanelId => features.HasFlag(
                EditorFeatures.AdjustmentLayers
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(panelId), panelId, "This is not a panel id."),
        };
}
```

If the build reports an analyzer warning on the enum itself (for example CA1028 or CA2217), stop and report the rule id and message; do not suppress it and do not change the enum's values.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/EditorFeatures.cs src/Darkraise.Imaging.Editor/EditorFeatureMap.cs tests/Darkraise.Imaging.Editor.Tests/FeatureExpectations.cs tests/Darkraise.Imaging.Editor.Tests/EditorFeaturesTests.cs tests/Darkraise.Imaging.Editor.Tests/EditorFeatureMapTests.cs`
Run: `tools/test.sh --project editor EditorFeature`
Expected: every `EditorFeaturesTests` and `EditorFeatureMapTests` test passes, none fails.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Imaging.Editor/EditorFeatures.cs src/Darkraise.Imaging.Editor/EditorFeatureMap.cs tests/Darkraise.Imaging.Editor.Tests/FeatureExpectations.cs tests/Darkraise.Imaging.Editor.Tests/EditorFeaturesTests.cs tests/Darkraise.Imaging.Editor.Tests/EditorFeatureMapTests.cs
git commit -m "feat(editor): add EditorFeatures and its map"
```

### Task 2: Session options carry Features; ShowDevelop removed

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/EditorHost.cs`
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorSession.cs`
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Modify: `src/Darkraise.Imaging.Editor/EditorMenuItem.cs`
- Modify: `src/Darkraise.Imaging.Editor/EditorMenus.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/HiddenDevelopTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`

**Interfaces:**
- Consumes: `EditorFeatures` (Contracts).
- Produces: `EditorSessionOptions.Features`, `ImageEditorSession.Features`, `ImageEditorWorkspace.Features`, the new `EditorMenuSource` and `EditorTestHost` signatures (Contracts).

**Items:** 3, 4

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

This task changes only where the Develop switch comes from. Until Task 4, a session with no features still builds every other tool, panel and command.

- [ ] **Step 1: Move the tests to the flag**

In `tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`, replace the constructor's signature line

```csharp
    public EditorTestHost(Action<FakeEditorSettingsStore>? seedSettings = null, bool showDevelop = true)
```

with

```csharp
    public EditorTestHost(Action<FakeEditorSettingsStore>? seedSettings = null, EditorFeatures features = EditorFeatures.All)
```

and replace the two option lines

```csharp
                DevelopPresets = showDevelop ? new DevelopPresetStore(Path.Combine(_dir.FullName, "Presets", "Develop")) : null,
                ShowDevelop = showDevelop,
```

with

```csharp
                DevelopPresets = features.HasFlag(EditorFeatures.Develop)
                    ? new DevelopPresetStore(Path.Combine(_dir.FullName, "Presets", "Develop"))
                    : null,
                Features = features,
```

In `tests/Darkraise.Imaging.Editor.Tests/HiddenDevelopTests.cs`:

- Replace the class summary line with `/// <summary>Spec §3.4: a session without the Develop flag builds no Develop anywhere in its workspaces.</summary>`.
- Add this member directly below the `DevelopCommands` array:

```csharp
    private static EditorFeatures Features(bool showDevelop) =>
        showDevelop ? EditorFeatures.All : EditorFeatures.All & ~EditorFeatures.Develop;
```

- Replace both `new EditorTestHost(showDevelop: false)` with `new EditorTestHost(features: Features(showDevelop: false))`.
- Replace both `new EditorTestHost(showDevelop: showDevelop)` with `new EditorTestHost(features: Features(showDevelop))`.
- Replace `Assert.False(workspace.ShowsDevelop);` with `Assert.False(workspace.Features.HasFlag(EditorFeatures.Develop));`.
- Replace `Assert.True(workspace.ShowsDevelop);` with `Assert.Equal(EditorFeatures.All, workspace.Features);`.

In `tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs`:

- Replace the `Source` helper with

```csharp
    private static EditorMenuSource Source(
        CommandDispatcher? commands = null,
        Func<CommandId, bool>? isChecked = null,
        Func<CommandId, string?>? label = null,
        EditorFeatures features = EditorFeatures.All
    ) => new(commands ?? new CommandDispatcher(), id => id == CommandId.Undo ? "Ctrl+Z" : null, features, isChecked, label);
```

- Replace `Source(showDevelop: false)` with `Source(features: EditorFeatures.All & ~EditorFeatures.Develop)`.
- Replace `new EditorTestHost(showDevelop: false)` with `new EditorTestHost(features: EditorFeatures.All & ~EditorFeatures.Develop)`.

In `tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`, replace the three tests `ShowingDevelop_WithoutAPresetStore_IsRefused`, `HidingDevelop_NeedsNoPresetStore` and `DevelopIsShownByDefault` with:

```csharp
    [Fact]
    public async Task TheDevelopFlag_WithoutAPresetStore_IsRefused()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();

        var ex = Assert.Throws<ArgumentException>(() =>
            ImageEditorSession.Create(
                engine,
                BareHost(window),
                new EditorSessionOptions { Clipboard = FakeClipboard(), Features = EditorFeatures.Develop }
            )
        );
        Assert.Contains("DevelopPresets", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FeaturesAreNoneByDefault_AndNeedNoPresetStore()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();
        var options = new EditorSessionOptions { Clipboard = FakeClipboard() };

        using var session = ImageEditorSession.Create(engine, BareHost(window), options);

        Assert.Equal(EditorFeatures.None, options.Features);
        Assert.Equal(EditorFeatures.None, session.Features);
        Assert.Throws<InvalidOperationException>(() => session.DevelopPresets);
    }

    [Fact]
    public async Task AFeatureBitOutsideAll_IsRefused()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();

        var ex = Assert.Throws<ArgumentException>(() =>
            ImageEditorSession.Create(
                engine,
                BareHost(window),
                new EditorSessionOptions { Clipboard = FakeClipboard(), Features = (EditorFeatures)(1L << 40) }
            )
        );
        Assert.Contains("Features", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSessionAndItsWorkspacesExposeTheFeatures()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Brush | EditorFeatures.LayersPanel);

        Assert.Equal(EditorFeatures.Brush | EditorFeatures.LayersPanel, h.Session.Features);
        Assert.Equal(h.Session.Features, h.AddWorkspace().Features);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor ImageEditorSessionTests`
Expected: a build failure, `'EditorSessionOptions' does not contain a definition for 'Features'`.

- [ ] **Step 3: Replace ShowDevelop with Features in the editor**

In `src/Darkraise.Imaging.Editor/EditorHost.cs`, replace everything from the `DevelopPresets` summary to the end of the `ShowDevelop` property (the last eleven lines inside `EditorSessionOptions`) with:

```csharp
    /// <summary>
    /// The develop preset folder, already seeded by the host. Required when <see cref="Features"/> has
    /// <see cref="EditorFeatures.Develop"/> (spec D-MA12); any other host leaves it null.
    /// </summary>
    public DevelopPresetStore? DevelopPresets { get; init; }

    /// <summary>
    /// What the editor offers beyond its baseline: one flag per tool, panel and capability. Nothing is on unless
    /// the host asks for it, and the value is fixed for the session's lifetime.
    /// </summary>
    public EditorFeatures Features { get; init; } = EditorFeatures.None;
```

In `src/Darkraise.Imaging.Editor/ImageEditorSession.cs`:

- In the constructor, replace `ShowDevelop = options.ShowDevelop;` with `Features = options.Features;`.
- In `Create`, replace the `if (options.ShowDevelop && options.DevelopPresets is null)` statement (five lines) with:

```csharp
        if ((options.Features & ~EditorFeatures.All) != EditorFeatures.None)
            throw new ArgumentException(
                "EditorSessionOptions.Features has a bit outside EditorFeatures.All.",
                nameof(options)
            );
        if (options.Features.HasFlag(EditorFeatures.Develop) && options.DevelopPresets is null)
            throw new ArgumentException(
                "EditorSessionOptions.DevelopPresets is required when Features has EditorFeatures.Develop (spec D-MA12).",
                nameof(options)
            );
```

- Replace the two lines of the `ShowDevelop` property (its summary and `public bool ShowDevelop { get; }`) with:

```csharp
    /// <summary>What this session's workspaces offer beyond the baseline (<see cref="EditorSessionOptions.Features"/>).</summary>
    public EditorFeatures Features { get; }
```

In `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`:

- Replace `bool showDevelop = session.ShowDevelop;` with

```csharp
            var features = session.Features;
            bool showDevelop = features.HasFlag(EditorFeatures.Develop);
```

- Replace the two lines of the `ShowsDevelop` property (its summary and `public bool ShowsDevelop => _developSessions is not null;`) with:

```csharp
    /// <summary>What this workspace offers beyond the baseline: its session's features.</summary>
    public EditorFeatures Features => Session.Features;
```

- Replace the body of `DevelopHidden()` with `new("This workspace does not show Develop (EditorSessionOptions.Features lacks EditorFeatures.Develop).");`.

In `src/Darkraise.Imaging.Editor/EditorMenuItem.cs`, replace the `EditorMenuSource` summary and record with:

```csharp
/// <summary>
/// What <see cref="EditorMenus.Build(EditorMenuSource)"/> reads: availability from <see cref="Commands"/>, the
/// chord text a host shows, the features that decide which rows exist, and checked state and live labels (both
/// optional, so a test can build a menu without a workspace).
/// </summary>
public sealed record EditorMenuSource(
    CommandDispatcher Commands,
    Func<CommandId, string?> ShortcutText,
    EditorFeatures Features,
    Func<CommandId, bool>? IsChecked = null,
    Func<CommandId, string?>? CommandLabel = null
);
```

In `src/Darkraise.Imaging.Editor/EditorMenus.cs`:

- In `Build(ImageEditorWorkspace, …)`, replace the `new EditorMenuSource(…)` expression with `new EditorMenuSource(workspace.Commands, shortcutText, workspace.Features, workspace.IsChecked, workspace.CommandLabel)`.
- Replace `EditorMenuItem[] develop = source.ShowDevelop` with `EditorMenuItem[] develop = source.Features.HasFlag(EditorFeatures.Develop)`.

- [ ] **Step 4: Check nothing still names the old switch**

Run: `grep -rnw "ShowDevelop\|ShowsDevelop" src tests samples --include=*.cs`
Expected: no output. (`ToolOptionsBarView`'s local function `ShowDevelopActions` is a different word and stays; `-w` does not match it.)

- [ ] **Step 5: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/EditorHost.cs src/Darkraise.Imaging.Editor/ImageEditorSession.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs src/Darkraise.Imaging.Editor/EditorMenuItem.cs src/Darkraise.Imaging.Editor/EditorMenus.cs tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs tests/Darkraise.Imaging.Editor.Tests/HiddenDevelopTests.cs tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`
Run: `tools/test.sh --project editor ImageEditorSessionTests`, then `tools/test.sh --project editor HiddenDevelopTests`, then `tools/test.sh --project editor EditorMenusTests`
Expected: each run passes with no failed test.
Then run the whole editor suite (Global Constraints). Expected: no failed test.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Imaging.Editor/EditorHost.cs src/Darkraise.Imaging.Editor/ImageEditorSession.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs src/Darkraise.Imaging.Editor/EditorMenuItem.cs src/Darkraise.Imaging.Editor/EditorMenus.cs tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs tests/Darkraise.Imaging.Editor.Tests/HiddenDevelopTests.cs tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs
git commit -m "feat(editor)!: replace ShowDevelop with Features"
```

### Task 3: Tool selection and tool manager follow the features

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs`
- Modify: `src/Darkraise.Imaging.Editor/Tools/ToolManager.cs`
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorSession.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs`

**Interfaces:**
- Consumes: `EditorFeatures`, `EditorFeatureMap`, `EditorSessionOptions.Features`, the `EditorTestHost` signature, `FeatureExpectations.BaselineTools` (Contracts).
- Produces: `ToolSelection(EditorFeatures)`, `ToolSelection.Groups`, `ToolSelection.IsEnabled`, `ToolSelection.Features`, `ToolManager.GroupsFor`, `BaselineSessionTests.cs` (Contracts).

**Items:** 4, 5

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs`, add these five tests directly above the `DisposedManager` helper (the method marked `[MethodImpl(MethodImplOptions.NoInlining)]` that returns a `WeakReference`):

```csharp
    [Fact]
    public void WithNoFeatures_TheGroupsAreTheBaselineFour()
    {
        var selection = new ToolSelection(EditorFeatures.None);

        Assert.Equal(["V", "C", "H", "Z"], selection.Groups.Select(g => g.Key));
        Assert.All(selection.Groups, g => Assert.Equal(g.Primary, Assert.Single(g.Variants)));
        Assert.True(selection.IsEnabled(ToolId.Crop));
        Assert.False(selection.IsEnabled(ToolId.Brush));
    }

    [Fact]
    public void AGroupsPrimary_IsItsFirstEnabledVariant()
    {
        var selection = new ToolSelection(EditorFeatures.Pencil);

        var brushGroup = selection.Groups.Single(g => g.Key == "B");
        Assert.Equal(ToolId.Pencil, brushGroup.Primary);
        Assert.Equal(ToolId.Pencil, Assert.Single(brushGroup.Variants));
        Assert.Equal(ToolId.Pencil, selection.LastUsedIn("B"));
        Assert.Null(selection.LastUsedIn("E"));
    }

    [Fact]
    public void SelectingADisabledTool_IsRefused_AndItsOptionsAreKept()
    {
        var selection = new ToolSelection(EditorFeatures.None);

        var ex = Assert.Throws<InvalidOperationException>(() => selection.Select(ToolId.Brush));

        Assert.Contains("Brush", ex.Message, StringComparison.Ordinal);
        Assert.Equal(ToolId.Move, selection.Selected);
        Assert.IsType<BrushOptionsViewModel>(selection.OptionsFor(ToolId.Brush));
    }

    [Fact]
    public void AManagerBuildsOnlyTheEnabledTools()
    {
        var dispatcher = new CommandDispatcher();
        var manager = new ToolManager(
            dispatcher,
            ToolContextTests.EmptyContext(),
            selection: new ToolSelection(EditorFeatures.Eraser)
        );
        manager.Attach();

        Assert.Equal(["V", "C", "E", "H", "Z"], manager.Rail.Select(g => g.Key));
        Assert.True(dispatcher.IsRegistered(CommandId.ToolEraser));
        Assert.True(dispatcher.IsRegistered(CommandId.BrushLarger));
        Assert.True(dispatcher.IsRegistered(CommandId.BrushSmaller));
        Assert.False(dispatcher.IsRegistered(CommandId.ToolBrush));
        Assert.Null(manager.OptionsFor(ToolId.Brush));
        Assert.NotNull(manager.OptionsFor(ToolId.Eraser));
        Assert.Throws<InvalidOperationException>(() => manager.Select(ToolId.Brush));

        manager.Dispose();

        Assert.False(dispatcher.IsRegistered(CommandId.BrushLarger));
        Assert.False(dispatcher.IsRegistered(CommandId.ToolEraser));
    }

    [Fact]
    public void AManagerWithNoBrushTool_BindsNoBracketCommand()
    {
        var dispatcher = new CommandDispatcher();
        var manager = new ToolManager(
            dispatcher,
            ToolContextTests.EmptyContext(),
            selection: new ToolSelection(EditorFeatures.None)
        );
        manager.Attach();

        Assert.Equal(4, manager.Rail.Count);
        Assert.True(dispatcher.IsRegistered(CommandId.ToolMove));
        Assert.False(dispatcher.IsRegistered(CommandId.BrushLarger));
        Assert.False(dispatcher.IsRegistered(CommandId.BrushSmaller));
    }
```

Create `tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs`:

```csharp
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §2: what a session with no features has.</summary>
public sealed class BaselineSessionTests
{
    [Fact]
    public async Task WithNoFeatures_TheRailHasTheFourBaselineTools()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();

        Assert.Equal(FeatureExpectations.BaselineTools, workspace.Tools.Rail.SelectMany(g => g.Variants));
        Assert.Equal(4, workspace.Rail.Slots.Count);
        Assert.False(workspace.TryHandleKey(KeyChord.Parse("B")));
        Assert.Equal(ToolId.Move, workspace.Tools.Active.Id);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("C")));
        await workspace.Shortcuts.LastInvocation!;
        Assert.Equal(ToolId.Crop, workspace.Tools.Active.Id);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor ToolSelectionTests`
Expected: a build failure, `'ToolSelection' does not contain a constructor that takes 1 arguments`.

- [ ] **Step 3: Give the selection its feature set**

In `src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs`:

- Add `using System.Collections.Immutable;` as the first line, followed by an empty line, above `namespace Darkraise.Imaging.Editor.Tools;`.
- Replace the parameterless constructor (the five lines from `public ToolSelection()` to its closing brace) with:

```csharp
    /// <summary>A selection with every tool.</summary>
    public ToolSelection()
        : this(EditorFeatures.All) { }

    /// <summary>
    /// A selection over the tools <paramref name="features"/> enables. Every tool keeps its options, enabled or
    /// not, so a disabled tool's saved options are loaded and persisted untouched.
    /// </summary>
    public ToolSelection(EditorFeatures features)
    {
        Features = features;
        Groups = ToolManager.GroupsFor(features);
        foreach (var group in Groups)
            _lastUsedInGroup[group.Key] = group.Primary;
    }

    /// <summary>The rail's groups for this feature set: enabled variants only, and no group without one.</summary>
    public ImmutableArray<ToolGroup> Groups { get; }

    internal EditorFeatures Features { get; }

    /// <summary>Whether this feature set has <paramref name="id"/>.</summary>
    public bool IsEnabled(ToolId id) => EditorFeatureMap.IsEnabled(id, Features);
```

- Replace the summary line above `LastUsedIn` with `/// <summary>The variant the rail group <paramref name="groupKey"/> was last left on, or null for a key with no enabled tool.</summary>`.
- Replace the whole `Select` method with:

```csharp
    public void Select(ToolId id)
    {
        if (!IsEnabled(id))
            throw new InvalidOperationException($"The tool '{id}' is not enabled in this session's EditorFeatures.");
        if (Selected == id)
            return;
        Selected = id;
        foreach (var group in Groups)
            if (group.Variants.Contains(id))
                _lastUsedInGroup[group.Key] = id;
        SelectedChanged?.Invoke(this, EventArgs.Empty);
    }
```

- [ ] **Step 4: Build the manager from the selection's groups**

In `src/Darkraise.Imaging.Editor/Tools/ToolManager.cs`:

- In the constructor, replace `Rail = RailGroups;` with `Rail = _selection.Groups;`.
- In the constructor, replace `foreach (var id in Enum.GetValues<ToolId>())` with `foreach (var id in Enum.GetValues<ToolId>().Where(_selection.IsEnabled))`.
- In `Attach`, replace the line that starts `var commandIds = Rail.Select(g => g.Command).Append(` with:

```csharp
        var commandIds = Rail.Select(g => g.Command);
        if (BindsBrushSize)
            commandIds = commandIds.Append(CommandId.BrushLarger).Append(CommandId.BrushSmaller);
```

- In `Attach`, replace the two lines `_dispatcher.Register(CommandId.BrushLarger, () => StepActiveBrush(+1));` and `_dispatcher.Register(CommandId.BrushSmaller, () => StepActiveBrush(-1));` with:

```csharp
        if (BindsBrushSize)
        {
            _dispatcher.Register(CommandId.BrushLarger, () => StepActiveBrush(+1));
            _dispatcher.Register(CommandId.BrushSmaller, () => StepActiveBrush(-1));
        }
```

- In `Detach`, replace the two lines `_dispatcher.Unregister(CommandId.BrushLarger);` and `_dispatcher.Unregister(CommandId.BrushSmaller);` with:

```csharp
        if (BindsBrushSize)
        {
            _dispatcher.Unregister(CommandId.BrushLarger);
            _dispatcher.Unregister(CommandId.BrushSmaller);
        }
```

- Add this member directly above the `StepActiveBrush` method:

```csharp
    // The bracket keys resize a brush-like tool, so they are bound only when this feature set has one.
    private bool BindsBrushSize => EditorFeatureMap.IsEnabled(CommandId.BrushLarger, _selection.Features);
```

- Replace the `OptionsFor` member (its two-line summary and its one-line body) with:

```csharp
    /// <summary>
    /// The options strip for a tool that need not be active. Null for a tool with no options and for a tool this
    /// manager's features leave out.
    /// </summary>
    public ToolOptionsViewModel? OptionsFor(ToolId id) => _tools.TryGetValue(id, out var tool) ? tool.Options : null;
```

- Add this method directly below the `RailGroups` field (the line `internal static readonly ImmutableArray<ToolGroup> RailGroups = BuildRail();`):

```csharp
    /// <summary>
    /// <see cref="RailGroups"/> with only the variants <paramref name="features"/> enables. A group with none is
    /// dropped, and a group's primary is its first enabled variant.
    /// </summary>
    internal static ImmutableArray<ToolGroup> GroupsFor(EditorFeatures features)
    {
        var groups = ImmutableArray.CreateBuilder<ToolGroup>(RailGroups.Length);
        foreach (var group in RailGroups)
        {
            ImmutableArray<ToolId> variants = [.. group.Variants.Where(id => EditorFeatureMap.IsEnabled(id, features))];
            if (variants.Length > 0)
                groups.Add(group with { Primary = variants[0], Variants = variants });
        }
        return groups.ToImmutable();
    }
```

In `src/Darkraise.Imaging.Editor/ImageEditorSession.cs`:

- Replace `public ToolSelection ToolSelection { get; } = new();` with `public ToolSelection ToolSelection { get; }`.
- In the constructor, add `ToolSelection = new ToolSelection(options.Features);` as a new line directly below `Features = options.Features;`.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs src/Darkraise.Imaging.Editor/Tools/ToolManager.cs src/Darkraise.Imaging.Editor/ImageEditorSession.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs`
Run: `tools/test.sh --project editor ToolSelectionTests`, then `tools/test.sh --project editor BaselineSessionTests`, then `tools/test.sh --project editor ToolManager`
Expected: each run passes with no failed test.
Then run the whole editor suite (Global Constraints). Expected: no failed test.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs src/Darkraise.Imaging.Editor/Tools/ToolManager.cs src/Darkraise.Imaging.Editor/ImageEditorSession.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs
git commit -m "feat(editor): filter the tool rail by features"
```

### Task 4: Commands gated at the dispatcher; optional parts

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Input/CommandDispatcher.cs`
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Input/CommandDispatcherTests.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/FeatureGatingTests.cs`

**Interfaces:**
- Consumes: `EditorFeatureMap`, `FeatureExpectations`, the `EditorTestHost` signature, `ToolManager.Rail` filtered by Task 3 (Contracts).
- Produces: the `CommandDispatcher` filter, `ImageEditorWorkspace.QuickMask` throwing without its flag, `FeatureGatingTests.cs` (Contracts).

**Items:** 4, 5

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

Every edit to `ImageEditorWorkspace.cs` in this task is inside the constructor unless a bullet says otherwise. The constructor has a local `features` (from Task 2). Each bullet names the exact text to replace; keep every comment that stands above the replaced text.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/Input/CommandDispatcherTests.cs`, add this test as the last member of the class:

```csharp
    [Fact]
    public void Register_IgnoresAnIdTheFilterRefuses()
    {
        var d = new CommandDispatcher(isEnabled: id => id != CommandId.Save);

        d.Register(CommandId.Save, () => Task.CompletedTask);
        d.Register(CommandId.Save, () => Task.CompletedTask);
        d.Register(CommandId.Open, () => Task.CompletedTask);

        Assert.False(d.IsRegistered(CommandId.Save));
        Assert.False(d.CanExecute(CommandId.Save));
        Assert.False(d.Unregister(CommandId.Save));
        Assert.True(d.IsRegistered(CommandId.Open));
    }
```

Create `tests/Darkraise.Imaging.Editor.Tests/FeatureGatingTests.cs`:

```csharp
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §4: what a disabled flag owns is not built, per flag and at each shared piece's boundary.</summary>
public sealed class FeatureGatingTests
{
    public static TheoryData<EditorFeatures> EveryFlag() => FeatureExpectations.EveryFlag();

    public static TheoryData<CommandId, EditorFeatures, EditorFeatures> SharedPieces() => FeatureExpectations.SharedPieces();

    private static ToolId[] RailTools(ImageEditorWorkspace workspace) => [.. workspace.Tools.Rail.SelectMany(g => g.Variants)];

    [Theory]
    [MemberData(nameof(EveryFlag))]
    public async Task AFlagBuildsItsToolsAndCommands_AndItsAbsenceLeavesThemOut(EditorFeatures flag)
    {
        await using (var on = new EditorTestHost(features: flag))
        {
            var workspace = on.AddWorkspace();
            var rail = RailTools(workspace);
            foreach (var tool in FeatureExpectations.ToolsOf(flag))
                Assert.Contains(tool, rail);
            foreach (var command in FeatureExpectations.RegisteredCommandsOf(flag))
                Assert.True(workspace.Commands.IsRegistered(command), $"{command} is not registered with only {flag}");
        }

        await using var off = new EditorTestHost(features: FeatureExpectations.Without(flag));
        var without = off.AddWorkspace();
        var railWithout = RailTools(without);
        foreach (var tool in FeatureExpectations.ToolsOf(flag))
            Assert.DoesNotContain(tool, railWithout);
        foreach (var command in FeatureExpectations.CommandsOf(flag))
            Assert.False(without.Commands.IsRegistered(command), $"{command} is registered without {flag}");
    }

    [Theory]
    [MemberData(nameof(SharedPieces))]
    public async Task ASharedCommand_IsRegisteredWithTheLeastThatEnablesIt_AndNotWithEverythingElse(
        CommandId command,
        EditorFeatures on,
        EditorFeatures off
    )
    {
        await using (var enabled = new EditorTestHost(features: on))
            Assert.True(enabled.AddWorkspace().Commands.IsRegistered(command), $"{command} is not registered with {on}");

        await using var disabled = new EditorTestHost(features: off);
        Assert.False(disabled.AddWorkspace().Commands.IsRegistered(command), $"{command} is registered with {off}");
    }

    [Fact]
    public async Task AHostsOwnCommand_BindsUnlessItsFlagIsOff()
    {
        await using var baseline = new EditorTestHost(features: EditorFeatures.None);
        var plain = baseline.AddWorkspace();
        plain.Commands.Register(CommandId.Preferences, () => Task.CompletedTask);
        plain.Commands.Register(CommandId.Save, () => Task.CompletedTask);

        Assert.False(plain.Commands.IsRegistered(CommandId.Preferences));
        Assert.True(plain.Commands.IsRegistered(CommandId.Save));

        await using var withPreferences = new EditorTestHost(features: EditorFeatures.Preferences);
        var workspace = withPreferences.AddWorkspace();
        workspace.Commands.Register(CommandId.Preferences, () => Task.CompletedTask);

        Assert.True(workspace.Commands.IsRegistered(CommandId.Preferences));
    }

    [Fact]
    public async Task WithNoFeatures_TheOptionalPartsAreAbsent_AndTheirAccessorsAreSafe()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());

        var ex = Assert.Throws<InvalidOperationException>(() => workspace.QuickMask);
        Assert.Contains("QuickMask", ex.Message, StringComparison.Ordinal);
        Assert.Null(workspace.Rail.QuickMaskButton);
        Assert.False(workspace.IsChecked(CommandId.ToolQuickMask));
        Assert.False(workspace.IsTransformLive);
        workspace.EndLiveTransform();
        await workspace.ReleaseDocumentAsync(document);
        Assert.Empty(h.Errors);
    }

    [Fact]
    public async Task WithQuickMask_TheToggleAndItsRailButtonExist()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.QuickMask);
        var workspace = h.AddWorkspace();

        Assert.NotNull(workspace.QuickMask);
        Assert.NotNull(workspace.Rail.QuickMaskButton);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor CommandDispatcherTests`
Expected: a build failure naming `isEnabled` (`The best overload for 'CommandDispatcher' does not have a parameter named 'isEnabled'`).

- [ ] **Step 3: Add the filter to the dispatcher**

In `src/Darkraise.Imaging.Editor/Input/CommandDispatcher.cs`, replace the class declaration line

```csharp
public sealed class CommandDispatcher(Action<CommandId, Exception>? onError = null, Action<CommandId>? onUnavailable = null)
```

with

```csharp
/// <param name="onError">Told when a handler faults. Null discards the fault.</param>
/// <param name="onUnavailable">Told when a registered command is invoked while it cannot run. Null ignores it.</param>
/// <param name="isEnabled">
/// Which ids this dispatcher accepts. <see cref="Register"/> ignores an id it refuses, so every registrar and the
/// host are filtered in one place. Null accepts every id.
/// </param>
public sealed class CommandDispatcher(
    Action<CommandId, Exception>? onError = null,
    Action<CommandId>? onUnavailable = null,
    Func<CommandId, bool>? isEnabled = null
)
```

and replace the whole `Register` method with

```csharp
    /// <summary>Binds <paramref name="id"/>. An id the dispatcher's filter refuses is ignored and stays unregistered.</summary>
    public void Register(CommandId id, Func<Task> handler, Func<bool>? canExecute = null)
    {
        if (isEnabled is not null && !isEnabled(id))
            return;
        if (!_commands.TryAdd(id, (handler, canExecute)))
            throw new InvalidOperationException($"Command '{id}' is already registered.");
    }
```

- [ ] **Step 4: Build the workspace's optional parts only when a flag needs them**

In `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`:

**Fields and members (outside the constructor).**

- Replace `private readonly FreeTransformController _freeTransform;` with `private readonly FreeTransformController? _freeTransform;`.
- Replace `private readonly InpaintRunner _inpaints;` with `private readonly InpaintRunner? _inpaints;` and add `private readonly QuickMaskToggle? _quickMask;` on the line below it.
- Replace `public QuickMaskToggle QuickMask { get; }` with:

```csharp
    /// <summary>
    /// FR-SEL-08's toggle. A workspace without <see cref="EditorFeatures.QuickMask"/> has none and refuses the read.
    /// </summary>
    public QuickMaskToggle QuickMask =>
        _quickMask
        ?? throw new InvalidOperationException(
            "This workspace has no Quick Mask (EditorSessionOptions.Features lacks EditorFeatures.QuickMask)."
        );
```

- Replace `public bool IsTransformLive => _freeTransform.IsActive;` with `public bool IsTransformLive => _freeTransform?.IsActive ?? false;`.
- Replace `public void EndLiveTransform() => _freeTransform.Deactivate();` with `public void EndLiveTransform() => _freeTransform?.Deactivate();`.
- In `ReleaseDocumentAsync`, replace `return _inpaints.CancelAndWaitAsync(document.Surface.Id);` with `return _inpaints?.CancelAndWaitAsync(document.Surface.Id) ?? Task.CompletedTask;`.

**The dispatcher.** Replace

```csharp
            var commands = new CommandDispatcher(
                (id, ex) => host.ReportError($"Couldn't finish {id}: {ex.Message}"),
                id => reportUnavailable?.Invoke(id)
            );
```

with

```csharp
            var commands = new CommandDispatcher(
                (id, ex) => host.ReportError($"Couldn't finish {id}: {ex.Message}"),
                id => reportUnavailable?.Invoke(id),
                id => EditorFeatureMap.IsEnabled(id, features)
            );
```

**The adjustment coordinator.** Replace

```csharp
            var adjustmentCoordinator = new AdjustmentCoordinator(
                new ActiveDocumentEditPort(() => documents.Active?.Surface.Edit),
                () => layersModel?.SelectedIds is [var onlySelectedForAdjustment] ? onlySelectedForAdjustment : (LayerId?)null,
                id => layersModel?.Select(id, additive: false)
            );
            adjustmentCoordinator.Register(commands);
```

with

```csharp
            if (features.HasFlag(EditorFeatures.AdjustmentLayers))
            {
                var adjustmentCoordinator = new AdjustmentCoordinator(
                    new ActiveDocumentEditPort(() => documents.Active?.Surface.Edit),
                    () =>
                        layersModel?.SelectedIds is [var onlySelectedForAdjustment] ? onlySelectedForAdjustment : (LayerId?)null,
                    id => layersModel?.Select(id, additive: false)
                );
                adjustmentCoordinator.Register(commands);
            }
```

**The inpaint runner.**

- Replace

```csharp
            var inpaints = new InpaintRunner(operations, message => postToUi(() => editorStatus.Message = message));
            inpaints.Changed += RefreshAvailability;
```

with

```csharp
            InpaintRunner? inpaints = EditorFeatureMap.NeedsInpaint(features)
                ? new InpaintRunner(operations, message => postToUi(() => editorStatus.Message = message))
                : null;
            if (inpaints is not null)
                inpaints.Changed += RefreshAvailability;
```

- Replace `bool allowContentAware = !(developSessions?.IsDeveloping(workspace) ?? false);` with

```csharp
                bool allowContentAware =
                    features.HasFlag(EditorFeatures.ContentAwareFill) && !(developSessions?.IsDeveloping(workspace) ?? false);
```

- Replace `_ = inpaints.StartFillAsync(workspace, choice.BuildContentAwareRequest(target));` with `_ = inpaints?.StartFillAsync(workspace, choice.BuildContentAwareRequest(target));`.
- Replace `&& !(documents.Active is { } active && inpaints.IsRunning(active.Surface.Id))` with `&& !(documents.Active is { } active && (inpaints?.IsRunning(active.Surface.Id) ?? false))`.
- In the `ToolContext` arguments, replace

```csharp
                    request =>
                        documents.Active is { } workspace ? inpaints.HealAsync(workspace, request) : Task.FromResult(false),
```

with

```csharp
                    request =>
                        documents.Active is { } workspace && inpaints is not null
                            ? inpaints.HealAsync(workspace, request)
                            : Task.FromResult(false),
```

**Quick Mask.**

- Replace

```csharp
            var quickMask = new QuickMaskToggle(
                () => documents.Active?.Surface.Selection,
                () => host.Settings.Current.ToolOptions.QuickMask,
                () => tools.AnyStrokeInFlight,
                message => postToUi(() => editorStatus.Message = message),
                () => developSessions?.IsDeveloping(documents.Active) != true && !(liveTransform?.IsActive ?? false)
            );
            quickMaskToggle = quickMask;
            commands.Register(CommandId.ToolQuickMask, quickMask.ToggleAsync, () => quickMask.CanToggle);
```

with

```csharp
            if (features.HasFlag(EditorFeatures.QuickMask))
            {
                var quickMask = new QuickMaskToggle(
                    () => documents.Active?.Surface.Selection,
                    () => host.Settings.Current.ToolOptions.QuickMask,
                    () => tools.AnyStrokeInFlight,
                    message => postToUi(() => editorStatus.Message = message),
                    () => developSessions?.IsDeveloping(documents.Active) != true && !(liveTransform?.IsActive ?? false)
                );
                quickMaskToggle = quickMask;
                commands.Register(CommandId.ToolQuickMask, quickMask.ToggleAsync, () => quickMask.CanToggle);
            }
```

- Replace both occurrences of `isQuickMask: () => quickMask.IsOn` (one in the `SelectionCommandRegistrar` arguments, one in the `ClipboardCommandRegistrar` arguments) with `isQuickMask: () => quickMaskToggle?.IsOn ?? false`.
- Replace `if (!quickMask.IsOn || QuickMaskToggle.Allows(id))` with `if (!(quickMaskToggle?.IsOn ?? false) || QuickMaskToggle.Allows(id))`.
- Replace `var rail = ToolRailView.Build(tools, quickMask);` with `var rail = ToolRailView.Build(tools, quickMaskToggle);`.
- Replace `CommandId.ToolQuickMask => quickMask.IsOn,` with `CommandId.ToolQuickMask => quickMaskToggle?.IsOn ?? false,`.
- Replace `QuickMask = quickMask;` with `_quickMask = quickMaskToggle;`.

**Free Transform.**

- Replace everything from `var freeTransform = new FreeTransformController(` to the closing `};` of the `freeTransform.Ended += () =>` statement with (the comment that stands above the `Ended` subscription moves with it, above the `if`):

```csharp
            FreeTransformController? freeTransform = EditorFeatureMap.AnyTransform(features)
                ? new FreeTransformController(
                    () => documents.Active?.Surface.Transform,
                    () => layersModel?.SelectedIds is [var onlyLayer] ? onlyLayer : (LayerId?)null,
                    () => documents.Active?.Surface.Selection,
                    message => postToUi(() => editorStatus.Message = message)
                )
                : null;

            liveTransform = freeTransform;

            // The menu is refreshed on both edges because Save, Export As and Copy Merged grey while a
            // transform is live, and a row's enabled flag is a snapshot, not a live read.
            if (freeTransform is not null)
                freeTransform.Ended += () =>
                {
                    canvas.ActiveGesture = null;
                    canvas.Invalidate();
                    canvas.RefreshCursor();
                    RefreshAvailability();
                };
```

- In `BeginTransform`, add these two lines as the first statements of the method body:

```csharp
                if (freeTransform is null)
                    return;
```

- In `ReasonUnavailable`, replace `freeTransform.IsActive ? "while transforming"` with `freeTransform is { IsActive: true } ? "while transforming"`.
- Replace `canvas.ViewChanged += (_, _) => freeTransform.SetViewScale(canvas.Workspace?.View.Scale ?? 1.0);` with `canvas.ViewChanged += (_, _) => freeTransform?.SetViewScale(canvas.Workspace?.View.Scale ?? 1.0);`.
- In the `SelectionCommandRegistrar` arguments, replace `freeTransform.CanStartPerspective,` with `() => freeTransform?.CanStartPerspective() ?? false,`.
- In the `ClipboardCommandRegistrar` arguments, replace `() => freeTransform.IsActive,` with `() => freeTransform?.IsActive ?? false,`.
- In `ShowActiveDocument`, replace `if (freeTransform.IsActive)` with `if (freeTransform is { IsActive: true })`.

**The font catalogue.** In the `ToolOptionsBarView.Build` arguments, replace `new EngineFontCatalogPort(session.Engine.Fonts),` with `features.HasFlag(EditorFeatures.Text) ? new EngineFontCatalogPort(session.Engine.Fonts) : null,`.

- [ ] **Step 5: Check no reader was missed**

Run: `tools/build.sh src/Darkraise.Imaging.Editor/Darkraise.Imaging.Editor.csproj`
Expected: no error. A `CS0103` naming `quickMask`, or a `CS8602` on `freeTransform` or `inpaints`, is a reader this step missed: point it at `quickMaskToggle?.IsOn ?? false`, `freeTransform?.…` or `inpaints?.…` as the bullets above do, and build again.

- [ ] **Step 6: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/Input/CommandDispatcher.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Input/CommandDispatcherTests.cs tests/Darkraise.Imaging.Editor.Tests/FeatureGatingTests.cs`
Run: `tools/test.sh --project editor CommandDispatcherTests`, then `tools/test.sh --project editor FeatureGatingTests`
Expected: each run passes with no failed test. If one row of the per-flag theory fails with `… is not registered with only <flag>`, a registrar is not registering that id for that feature set: stop and report the flag and the command; do not change `FeatureExpectations`.
Then run the whole editor suite (Global Constraints). Expected: no failed test.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Imaging.Editor/Input/CommandDispatcher.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Input/CommandDispatcherTests.cs tests/Darkraise.Imaging.Editor.Tests/FeatureGatingTests.cs
git commit -m "feat(editor): gate commands and parts by features"
```

### Task 5: Panel column

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/PanelRegionView.cs`
- Modify: `src/Darkraise.Imaging.Editor/PanelLayoutController.cs`
- Modify: `src/Darkraise.Imaging.Editor/Panels/LayersPanelView.cs`
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/FeatureGatingTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Panels/LayersPanelStripTests.cs`

**Interfaces:**
- Consumes: `EditorFeatureMap.IsPanelEnabled` and `IsEnabled(CommandId, EditorFeatures)`, `FeatureExpectations.PanelsOf` and `Without`, `FeatureGatingTests.cs`, the workspace constructor's local `features` (Contracts).
- Produces: `PanelRegionView.Build(EditorFeatures features = EditorFeatures.All)`, `PanelRegionView.UpdatePaneVisibility(PanelRegion)`, `LayerActions.IsAvailable` (Contracts).

**Items:** 2, 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs`:

- Add `using Darkraise.Imaging.Editor.Canvas;` and `using Darkraise.Imaging.Editor.Testing.Fakes;` below `using Darkraise.Imaging.Editor;`.
- In `WithoutDevelop_TheRegionHoldsNoDevelopGroup`, replace `PanelRegionView.Build(includeDevelop: false)` with `PanelRegionView.Build(EditorFeatures.All & ~EditorFeatures.Develop)`.
- Add these four tests as the last members of the class:

```csharp
    [Fact]
    public void WithNoFeatures_TheColumnIsEmptyAndThePaneIsHidden()
    {
        var region = PanelRegionView.Build(EditorFeatures.None);

        Assert.Empty(region.Groups.Children);
        Assert.False(region.Pane.Visible);
        Assert.Same(region.LayersHost, region.LayersGroup.Content);
        Assert.Same(region.AdjustmentsHost, region.AdjustmentsGroup.Content);
        Assert.True(region.LayersGroup.IsOpen);
        Assert.False(region.AdjustmentsGroup.IsOpen);
    }

    [Fact]
    public void OnlyEnabledPanelsJoinTheColumn_InDisplayOrder()
    {
        var region = PanelRegionView.Build(EditorFeatures.HistoryPanel | EditorFeatures.LayersPanel);

        Assert.Equal(["Layers", "History"], region.Groups.Children.Cast<Collapsible>().Select(g => g.Title));
        Assert.Same(region.LayersGroup, region.Groups.Children[0]);
        Assert.Same(region.HistoryGroup, region.Groups.Children[1]);
        Assert.DoesNotContain(region.Groups.Children, c => ReferenceEquals(c, region.ColorGroup));
        Assert.True(region.Pane.Visible);
    }

    [Fact]
    public void WithDevelopAlone_TheColumnShowsOnlyInTheDevelopView()
    {
        var region = PanelRegionView.Build(EditorFeatures.Develop);
        var layout = new PanelLayoutController(new FakeEditorSettingsStore(), [PanelRegionView.DevelopPanelId]);

        Assert.False(region.Pane.Visible);

        layout.ApplyViewMode(region, DocumentViewMode.Develop);
        Assert.True(region.DevelopGroup.Visible);
        Assert.True(region.Pane.Visible);

        layout.ApplyViewMode(region, DocumentViewMode.Layers);
        Assert.False(region.Pane.Visible);
    }

    [Fact]
    public void InTheDevelopView_HistoryAndColorStay_AndThePaneStaysVisible()
    {
        var region = PanelRegionView.Build(EditorFeatures.HistoryPanel | EditorFeatures.ColorPanel | EditorFeatures.LayersPanel);
        var layout = new PanelLayoutController(
            new FakeEditorSettingsStore(),
            [PanelRegionView.LayersPanelId, PanelRegionView.HistoryPanelId, PanelRegionView.ColorPanelId]
        );

        layout.ApplyViewMode(region, DocumentViewMode.Develop);

        Assert.False(region.LayersGroup.Visible);
        Assert.True(region.HistoryGroup.Visible);
        Assert.True(region.ColorGroup.Visible);
        Assert.True(region.Pane.Visible);
    }
```

In `tests/Darkraise.Imaging.Editor.Tests/FeatureGatingTests.cs`:

- Add `using Darkraise.Win32UI.Controls;` below `using Darkraise.Imaging.Editor.Tools;`.
- Add these members as the last members of the class:

```csharp
    public static TheoryData<EditorFeatures> PanelFlags() =>
        [EditorFeatures.LayersPanel, EditorFeatures.HistoryPanel, EditorFeatures.ColorPanel, EditorFeatures.AdjustmentLayers];

    private static (Collapsible Group, Panel Host) PanelOf(PanelRegion region, string panelId) =>
        panelId switch
        {
            PanelRegionView.LayersPanelId => (region.LayersGroup, region.LayersHost),
            PanelRegionView.HistoryPanelId => (region.HistoryGroup, region.HistoryHost),
            PanelRegionView.ColorPanelId => (region.ColorGroup, region.ColorHost),
            PanelRegionView.PropertiesPanelId => (region.PropertiesGroup, region.PropertiesHost),
            PanelRegionView.AdjustmentsPanelId => (region.AdjustmentsGroup, region.AdjustmentsHost),
            _ => throw new ArgumentOutOfRangeException(nameof(panelId), panelId, "Not a panel this theory covers."),
        };

    [Theory]
    [MemberData(nameof(PanelFlags))]
    public async Task APanelIsBuiltOnlyWithItsFlag(EditorFeatures flag)
    {
        await using (var on = new EditorTestHost(features: flag))
        {
            var workspace = on.AddWorkspace();
            await on.OpenAsync(MinimalHostTests.Fixture());

            Assert.True(workspace.Panels.Pane.Visible);
            foreach (string panel in FeatureExpectations.PanelsOf(flag))
            {
                var (group, host) = PanelOf(workspace.Panels, panel);
                Assert.Contains(workspace.Panels.Groups.Children, c => ReferenceEquals(c, group));
                Assert.NotEmpty(host.Children);
            }
        }

        await using var off = new EditorTestHost(features: FeatureExpectations.Without(flag));
        var without = off.AddWorkspace();
        await off.OpenAsync(MinimalHostTests.Fixture());

        foreach (string panel in FeatureExpectations.PanelsOf(flag))
        {
            var (group, host) = PanelOf(without.Panels, panel);
            Assert.DoesNotContain(without.Panels.Groups.Children, c => ReferenceEquals(c, group));
            Assert.Empty(host.Children);
        }
    }

    [Fact]
    public async Task WithNoPanelFlag_TheColumnIsHidden_AndTheColorHandleIsInert()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Brush);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.False(workspace.Panels.Pane.Visible);
        Assert.Empty(workspace.Panels.Groups.Children);
        Assert.Empty(workspace.Panels.ColorHost.Children);
        workspace.ColorPanelAttachment.Dispose();
        workspace.ColorPanelAttachment.Dispose();
    }
```

In `tests/Darkraise.Imaging.Editor.Tests/Panels/LayersPanelStripTests.cs`, add these members as the last members of the class. They pin the Layers panel's own buttons and right-click rows, which run the view-model directly and so never pass through the dispatcher's filter:

```csharp
    private static string[] ContextRows(Harness h)
    {
        var tree = h.Host.Children.OfType<LayersTreeView>().Single();
        return [.. tree.NodeContextMenu!(tree.Nodes[0])!.Items.Select(i => i.IsSeparator ? "-" : i.Text)];
    }

    [Fact]
    public void WithOnlyTheLayersPanelCommands_TheFooterAndTheContextMenuLeaveTheRestOut()
    {
        var available = new HashSet<CommandId> { CommandId.NewLayer, CommandId.DuplicateLayer, CommandId.DeleteLayer };
        using var h = Build(new LayerActions(_ => { }, _ => true, available.Contains), Row(1u));

        Assert.Equal(2, LayersPanelView.FooterButtonsForTest(h.Host).Count);
        Assert.Equal(["New Layer", "Duplicate Layer", "-", "Rename…", "-", "Delete Layer"], ContextRows(h));
    }

    [Fact]
    public void WithTheMaskCommands_TheirButtonAndRowsJoin_AndTheGroupRowsStayOut()
    {
        var available = new HashSet<CommandId>
        {
            CommandId.NewLayer,
            CommandId.DuplicateLayer,
            CommandId.DeleteLayer,
            CommandId.AddLayerMaskRevealAll,
            CommandId.ToggleLayerMaskEnabled,
            CommandId.DeleteLayerMask,
        };
        using var h = Build(new LayerActions(_ => { }, _ => true, available.Contains), Row(1u));

        Assert.Equal(3, LayersPanelView.FooterButtonsForTest(h.Host).Count);
        Assert.Equal(
            [
                "New Layer",
                "Duplicate Layer",
                "-",
                "Rename…",
                "-",
                "Add Layer Mask",
                "Enable Layer Mask",
                "Delete Layer Mask",
                "-",
                "Delete Layer",
            ],
            ContextRows(h)
        );
    }

    [Fact]
    public void WithTheGroupAndClipCommands_TheirRowsShareOneSeparatorBlock()
    {
        var available = new HashSet<CommandId>
        {
            CommandId.NewLayer,
            CommandId.DuplicateLayer,
            CommandId.DeleteLayer,
            CommandId.GroupLayers,
            CommandId.UngroupLayers,
            CommandId.ClipToBelow,
        };
        using var h = Build(new LayerActions(_ => { }, _ => true, available.Contains), Row(1u));

        Assert.Equal(3, LayersPanelView.FooterButtonsForTest(h.Host).Count);
        Assert.Equal(
            [
                "New Layer",
                "Duplicate Layer",
                "-",
                "Rename…",
                "-",
                "Group Layers",
                "Ungroup Layers",
                "Clip to Layer Below",
                "-",
                "Delete Layer",
            ],
            ContextRows(h)
        );
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor PanelRegionTests`
Expected: a build failure whose errors include `cannot convert from 'Darkraise.Imaging.Editor.EditorFeatures' to 'bool'` and `'LayerActions' does not contain a constructor that takes 3 arguments`.

- [ ] **Step 3: Build the column from the features**

In `src/Darkraise.Imaging.Editor/PanelRegionView.cs`, replace everything from the `/// <param name="includeDevelop">` line to the end of the file with:

```csharp
    /// <param name="features">
    /// Which panels join the column (spec §5.2). A disabled panel's group and host are built too, so the record
    /// stays whole, but the group never joins the column and never shows.
    /// </param>
    public static PanelRegion Build(EditorFeatures features = EditorFeatures.All)
    {
        var developHost = new Panel();
        var layersHost = new Panel();
        var historyHost = new Panel();
        var colorHost = new Panel();
        var propertiesHost = new Panel();
        var adjustmentsHost = new Panel();

        // Doc 12's layout shows Layers and History open at once; single expansion would collapse
        // one whenever the other opened.
        var groups = new Accordion { SingleExpansion = false };

        // AddPane returns the accordion, not the Collapsible it wrapped the host in, and the Window
        // menu's per-group toggles drive those directly, so an enabled group is read back as the child
        // AddPane just appended.
        Collapsible Group(string panelId, string title, Panel host, bool startOpen)
        {
            if (!EditorFeatureMap.IsPanelEnabled(panelId, features))
                return new Collapsible
                {
                    HeaderSize = CollapsibleHeaderSize.Large,
                    Title = title,
                    Content = host,
                    IsOpen = startOpen,
                };
            groups.AddPane(title, host, startOpen: startOpen);
            return (Collapsible)groups.Children[groups.Children.Count - 1];
        }

        // Develop first, so that in Develop view — where it is the only group above History and Colour — it sits
        // where Layers sits in the editor rather than under the panels it replaces.
        var developGroup = Group(DevelopPanelId, "Develop", developHost, startOpen: true);
        var layersGroup = Group(LayersPanelId, "Layers", layersHost, startOpen: true);
        var historyGroup = Group(HistoryPanelId, "History", historyHost, startOpen: true);
        var colorGroup = Group(ColorPanelId, "Color", colorHost, startOpen: true);
        var propertiesGroup = Group(PropertiesPanelId, "Properties", propertiesHost, startOpen: true);
        // Adjustments starts closed: it is a launcher rather than something a person watches, and
        // five open groups in a 280 px pane would leave the Layers panel showing about two rows.
        var adjustmentsGroup = Group(AdjustmentsPanelId, "Adjustments", adjustmentsHost, startOpen: false);

        // Hidden until a Develop view shows it. StackLayout skips invisible children when it measures and
        // arranges, so this genuinely takes the group out of the column rather than leaving an empty header
        // behind. Visible, not IsOpen: collapsing would be persisted as the person's own choice by the
        // shell's OpenChanged handler, and a view mode is not a layout preference.
        developGroup.Visible = false;

        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Content = groups,
            Extent = DefaultExtentPx,
            MinExtent = MinExtentPx,
            ShowResizeGrip = true,
            ContentOverflow = ScrollOverflow.Vertical,
        };

        var region = new PanelRegion(
            pane,
            groups,
            developHost,
            layersHost,
            historyHost,
            colorHost,
            propertiesHost,
            adjustmentsHost,
            developGroup,
            layersGroup,
            historyGroup,
            colorGroup,
            propertiesGroup,
            adjustmentsGroup
        );
        UpdatePaneVisibility(region);
        return region;
    }

    /// <summary>
    /// Shows the pane only while a group in its column is visible, so a column with nothing to show takes no
    /// layout space. Called after anything changes a group's visibility.
    /// </summary>
    public static void UpdatePaneVisibility(PanelRegion region)
    {
        ArgumentNullException.ThrowIfNull(region);
        region.Pane.Visible = region.Groups.Children.Any(c => c.Visible);
    }
}
```

In `src/Darkraise.Imaging.Editor/PanelLayoutController.cs`, in `ApplyViewMode`, add `PanelRegionView.UpdatePaneVisibility(region);` as a new last statement, directly below `region.AdjustmentsGroup.Visible = !develop;`.

- [ ] **Step 4: Leave out the Layers panel's rows for commands the session lacks**

The Layers panel's footer buttons run commands, and its right-click rows call the view-model directly, so neither is stopped by the dispatcher's filter. In `src/Darkraise.Imaging.Editor/Panels/LayersPanelView.cs`:

- Replace the line `public sealed record LayerActions(Action<CommandId> Invoke, Func<CommandId, bool> CanExecute);` with (the summary above it stays):

```csharp
/// <param name="Invoke">Runs a command.</param>
/// <param name="CanExecute">Whether a command can run now, which greys its button.</param>
/// <param name="IsAvailable">
/// Whether the session has a command at all. A footer button or a right-click row whose command it lacks is
/// left out. Null means every command.
/// </param>
public sealed record LayerActions(
    Action<CommandId> Invoke,
    Func<CommandId, bool> CanExecute,
    Func<CommandId, bool>? IsAvailable = null
)
{
    internal bool Has(CommandId command) => IsAvailable?.Invoke(command) ?? true;
}
```

- In the nested class `Attachment`, add the field `private readonly LayerActions? _actions;` directly below `private readonly LayersPanelViewModel _model;`, and in its constructor add `_actions = actions;` directly below `_model = model;`.
- In `BuildFooter`, replace `Run(IconKind.SquareDashed, "Add Layer Mask", CommandId.AddLayerMaskRevealAll);` with:

```csharp
            if (actions.Has(CommandId.AddLayerMaskRevealAll))
                Run(IconKind.SquareDashed, "Add Layer Mask", CommandId.AddLayerMaskRevealAll);
```

- In `BuildFooter`, add the line `if (AdjustmentItems.Any(i => actions.Has(i.Id)))` directly above the line `adjustment = Add(`, so the whole `adjustment = Add(…);` statement becomes its body.
- In `BuildFooter`, replace `Run(IconKind.FolderPlus, "Group Layers", CommandId.GroupLayers);` with:

```csharp
            if (actions.Has(CommandId.GroupLayers))
                Run(IconKind.FolderPlus, "Group Layers", CommandId.GroupLayers);
```

- In `BuildContextMenu`, replace everything from the line that starts `menu.Items.Add(Row("Group Layers",` up to and including the line `menu.Items.Add(MenuItem.Separator());` that stands directly above `var delete = Row(` with:

```csharp
            bool Has(CommandId command) => _actions?.Has(command) ?? true;

            if (Has(CommandId.GroupLayers))
            {
                menu.Items.Add(
                    Row("Group Layers", hasSelection, () => _ = _model.GroupSelectedAsync(CancellationToken.None))
                );
                // Ungroup names ONE group rather than acting on the selection, so it follows the clicked
                // row: enabled only where that row is a group.
                menu.Items.Add(
                    Row(
                        "Ungroup Layers",
                        row?.Info.IsGroup == true,
                        () =>
                        {
                            if (clicked is { } group)
                                _ = _model.UngroupAsync(group, CancellationToken.None);
                        }
                    )
                );
            }
            if (Has(CommandId.ClipToBelow))
                menu.Items.Add(
                    Row("Clip to Layer Below", hasSelection, () => _ = _model.ToggleClipToBelowAsync(CancellationToken.None))
                );
            if (Has(CommandId.GroupLayers) || Has(CommandId.ClipToBelow))
                menu.Items.Add(MenuItem.Separator());
            if (Has(CommandId.AddLayerMaskRevealAll))
            {
                // Deliberately shorter than the Layer menu's mask submenu: Apply, From Selection, Hide All
                // and Link/Unlink stay on the menu bar only, so this stays a shortcut rather than a copy.
                menu.Items.Add(
                    Row(
                        "Add Layer Mask",
                        firstSelectedRow is { Info.HasMask: false },
                        () => _ = _model.AddMaskAsync(new MaskInitialContent.RevealAll(), CancellationToken.None)
                    )
                );
                menu.Items.Add(
                    Row(
                        // Mirrors ShellWindowBuilder.RefreshMaskMenuRows' own ternary exactly, including its
                        // null default: no first-selected row reads the same as MaskEnabled == false, so an
                        // empty selection shows "Enable Layer Mask" rather than flipping to "Disable" on null.
                        firstSelectedRow is { Info.MaskEnabled: true }
                            ? "Disable Layer Mask"
                            : "Enable Layer Mask",
                        firstSelectedRow is { Info.HasMask: true },
                        () => _ = _model.ToggleMaskEnabledAsync(CancellationToken.None)
                    )
                );
                menu.Items.Add(
                    Row(
                        "Delete Layer Mask",
                        firstSelectedRow is { Info.HasMask: true },
                        () => _ = _model.DeleteMaskAsync(CancellationToken.None)
                    )
                );
                menu.Items.Add(MenuItem.Separator());
            }
```

The separator above `Rename…`, the one below it, and the `Delete Layer` row stay as they are.

- [ ] **Step 5: Attach each panel only with its flag**

In `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`, inside the constructor (keep every comment that stands above the replaced text):

- Replace `var panels = PanelRegionView.Build(includeDevelop: showDevelop);` with `var panels = PanelRegionView.Build(features);`.
- Replace

```csharp
            var adjustmentsPanelAttachment = AdjustmentsPanelView.Attach(panels.AdjustmentsHost, commands);
```

with

```csharp
            IDisposable adjustmentsPanelAttachment = features.HasFlag(EditorFeatures.AdjustmentLayers)
                ? AdjustmentsPanelView.Attach(panels.AdjustmentsHost, commands)
                : new Attachment(() => { });
```

- Replace everything from `string[] editorPanels =` to the `);` that closes the `new PanelLayoutController(` call with:

```csharp
            string[] panelIds =
            [
                PanelRegionView.DevelopPanelId,
                PanelRegionView.LayersPanelId,
                PanelRegionView.HistoryPanelId,
                PanelRegionView.ColorPanelId,
                PanelRegionView.PropertiesPanelId,
                PanelRegionView.AdjustmentsPanelId,
            ];
            var panelLayout = new PanelLayoutController(
                host.Settings,
                [.. panelIds.Where(id => EditorFeatureMap.IsPanelEnabled(id, features))]
            );
```

- Replace `var colorPanelAttachment = ColorPanelView.Attach(panels.ColorHost, colorModel);` with:

```csharp
            IDisposable colorPanelAttachment = features.HasFlag(EditorFeatures.ColorPanel)
                ? ColorPanelView.Attach(panels.ColorHost, colorModel)
                : new Attachment(() => { });
```

- In `ShowActiveDocument`, replace

```csharp
                        layersViewAttachment = LayersPanelView.Attach(
                            panels.LayersHost,
                            layersModel,
                            new LayerActions(id => _ = commands.InvokeAsync(id), commands.CanExecute)
                        );
```

with

```csharp
                        if (features.HasFlag(EditorFeatures.LayersPanel))
                            layersViewAttachment = LayersPanelView.Attach(
                                panels.LayersHost,
                                layersModel,
                                new LayerActions(
                                    id => _ = commands.InvokeAsync(id),
                                    commands.CanExecute,
                                    id => EditorFeatureMap.IsEnabled(id, features)
                                )
                            );
```

- Replace `if (incoming is not null && !historyDetached)` with `if (incoming is not null && !historyDetached && features.HasFlag(EditorFeatures.HistoryPanel))`.
- Replace `if (incoming is not null && !propertiesDetached)` with `if (incoming is not null && !propertiesDetached && features.HasFlag(EditorFeatures.AdjustmentLayers))`.

- [ ] **Step 6: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/PanelRegionView.cs src/Darkraise.Imaging.Editor/PanelLayoutController.cs src/Darkraise.Imaging.Editor/Panels/LayersPanelView.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs tests/Darkraise.Imaging.Editor.Tests/FeatureGatingTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/LayersPanelStripTests.cs`
Run: `tools/test.sh --project editor PanelRegionTests`, then `tools/test.sh --project editor FeatureGatingTests`, then `tools/test.sh --project editor HiddenDevelopTests`, then `tools/test.sh --project editor LayersPanel`
Expected: each run passes with no failed test.
Then run the whole editor suite (Global Constraints). Expected: no failed test.

- [ ] **Step 7: Commit**

```bash
git add src/Darkraise.Imaging.Editor/PanelRegionView.cs src/Darkraise.Imaging.Editor/PanelLayoutController.cs src/Darkraise.Imaging.Editor/Panels/LayersPanelView.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs tests/Darkraise.Imaging.Editor.Tests/FeatureGatingTests.cs tests/Darkraise.Imaging.Editor.Tests/Panels/LayersPanelStripTests.cs
git commit -m "feat(editor): build the panel column from features"
```

### Task 6: Layers without the panel

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Tools/ToolOptionsViewModel.cs`
- Modify: `src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs`
- Modify: `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs`
- Modify: `src/Darkraise.Imaging.Editor/Panels/LayersPanelViewModel.cs`
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/LayersWithoutPanelTests.cs`

**Interfaces:**
- Consumes: `ToolSelection(EditorFeatures)`, the `EditorTestHost` signature (Contracts).
- Produces: `MoveOptionsViewModel.AutoSelectFixed`, `ImageEditorWorkspace.LayersModelForTest`, `LayersPanelViewModel.RendersThumbnails` (Contracts).

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs`, add this test directly above the `DisposedManager` helper:

```csharp
    [Fact]
    public void WithoutTheLayersPanel_MoveAutoSelectIsFixedOn_AndIgnoresTheSavedOption()
    {
        var without = Assert.IsType<MoveOptionsViewModel>(new ToolSelection(EditorFeatures.None).OptionsFor(ToolId.Move));
        var with = Assert.IsType<MoveOptionsViewModel>(new ToolSelection(EditorFeatures.LayersPanel).OptionsFor(ToolId.Move));

        without.Load(new ToolOptionsSettings());

        Assert.True(without.AutoSelectFixed);
        Assert.True(without.AutoSelect);
        Assert.False(with.AutoSelectFixed);
        Assert.False(with.AutoSelect);
    }
```

Create `tests/Darkraise.Imaging.Editor.Tests/LayersWithoutPanelTests.cs`:

```csharp
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §4.1: a document has layers whether or not the Layers panel is shown.</summary>
public sealed class LayersWithoutPanelTests
{
    private static async Task<LayerId> PasteFixtureAsync(EditorTestHost h, ImageEditorWorkspace workspace)
    {
        var ct = TestContext.Current.CancellationToken;
        var model = workspace.LayersModelForTest!;
        var before = model.Rows.Select(r => r.Id).ToHashSet();

        h.ClipboardTransport.Paths = [MinimalHostTests.Fixture()];
        await workspace.Commands.InvokeAsync(CommandId.Paste);
        for (int i = 0; i < 200 && model.Rows.Count == before.Count; i++)
            await Task.Delay(25, ct);

        return Assert.Single(model.Rows.Select(r => r.Id), id => !before.Contains(id));
    }

    [Fact]
    public async Task WithoutTheLayersPanel_TheTopLayerIsTheTargetOnOpen_AndNoThumbnailIsRendered()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var model = workspace.LayersModelForTest;

        Assert.NotNull(model);
        Assert.False(model.RendersThumbnails);
        Assert.Equal(model.Rows[0].Id, workspace.Tools.Context.GetTargetLayer());
        Assert.Empty(workspace.Panels.LayersHost.Children);
    }

    [Fact]
    public async Task WithTheLayersPanel_TheViewModelRendersThumbnails()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.LayersPanel);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.True(workspace.LayersModelForTest!.RendersThumbnails);
    }

    [Fact]
    public async Task WithoutTheLayersPanel_APastedLayerBecomesTheTarget()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var pasted = await PasteFixtureAsync(h, workspace);
        for (int i = 0; i < 200 && workspace.Tools.Context.GetTargetLayer() != pasted; i++)
            await Task.Delay(25, ct);

        Assert.Equal(pasted, workspace.Tools.Context.GetTargetLayer());
        Assert.Empty(h.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMovePressRetargetsToTheTopmostLayerUnderIt_OnlyWithoutTheLayersPanel(bool layersPanel)
    {
        await using var h = new EditorTestHost(features: layersPanel ? EditorFeatures.LayersPanel : EditorFeatures.None);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var bottom = workspace.LayersModelForTest!.Rows[0].Id;
        var pasted = await PasteFixtureAsync(h, workspace);
        workspace.Tools.Context.SelectLayer!(bottom);
        Assert.Equal(bottom, workspace.Tools.Context.GetTargetLayer());

        var at = document.View.DocumentToScreen(new PointD(128, 128));
        int x = (int)Math.Round(at.X);
        int y = (int)Math.Round(at.Y);
        workspace.Canvas.HandleMouseDown(MouseButton.Left, x, y);
        workspace.Canvas.HandleMouseUp(MouseButton.Left, x, y);
        await Assert.IsType<MoveToolController>(workspace.Tools.Active).LastOperation;

        Assert.Equal(layersPanel ? bottom : pasted, workspace.Tools.Context.GetTargetLayer());
        h.Session.ToolSelection.Persist(h.Settings);
        Assert.False(h.Settings.Current.ToolOptions.Move.AutoSelect);
        Assert.Empty(h.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheMoveStripOffersAutoSelect_OnlyWithTheLayersPanel(bool layersPanel)
    {
        await using var h = new EditorTestHost(features: layersPanel ? EditorFeatures.LayersPanel : EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var autoSelect = ToolOptionsBarViewDriver.ControlsForTest<CheckBox>(workspace.Options).Where(c => c.Text == "Auto-Select");

        Assert.Equal(layersPanel, autoSelect.Any());
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor LayersWithoutPanelTests`
Expected: a build failure, `'MoveOptionsViewModel' does not contain a definition for 'AutoSelectFixed'`.

- [ ] **Step 3: Fix Auto-Select on when there is no Layers panel**

In `src/Darkraise.Imaging.Editor/Tools/ToolOptionsViewModel.cs`, replace the body of `MoveOptionsViewModel` (everything between its opening and closing braces) with:

```csharp
    private bool _autoSelect;

    /// <summary>
    /// True in a session without the Layers panel, where nothing else can change the target layer: the tool
    /// always picks the topmost layer under the press, and the saved option is neither read nor written.
    /// </summary>
    public bool AutoSelectFixed { get; init; }

    public bool AutoSelect
    {
        get => AutoSelectFixed || _autoSelect;
        set => Set(ref _autoSelect, value);
    }

    public override void Load(ToolOptionsSettings settings)
    {
        if (!AutoSelectFixed)
            AutoSelect = settings.Move.AutoSelect;
    }

    public override void Persist(IEditorSettingsStore prefs)
    {
        if (AutoSelectFixed)
            return;
        prefs.Update(s => s with { ToolOptions = s.ToolOptions with { Move = new MoveOptions(AutoSelect) } });
    }
```

In `src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs`:

- Delete the line `[ToolId.Move] = new MoveOptionsViewModel(),` from the `_options` initializer.
- In `ToolSelection(EditorFeatures features)`, add this line directly below `Features = features;`:

```csharp
        _options[ToolId.Move] = new MoveOptionsViewModel { AutoSelectFixed = !features.HasFlag(EditorFeatures.LayersPanel) };
```

In `src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs`, in `Root.Rebuild`, add these lines directly below `var shownOptions = gestureOptions ?? _tools.Active.Options;`:

```csharp
            // A fixed Auto-Select has nothing to offer, so the Move tool gets no chip and no strip.
            if (shownOptions is MoveOptionsViewModel { AutoSelectFixed: true })
                shownOptions = null;
```

- [ ] **Step 4: Keep the layers view-model without its panel**

In `src/Darkraise.Imaging.Editor/Panels/LayersPanelViewModel.cs`, add this member directly below the line `public int ThumbnailFailureCount => _thumbnails?.FailureCount ?? 0;`:

```csharp

    /// <summary>Whether this view-model renders layer thumbnails: false when it was built without a renderer.</summary>
    internal bool RendersThumbnails => _thumbnails is not null;
```

In `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`:

- Add the field `private readonly Func<LayersPanelViewModel?> _layersModel;` directly below `private readonly Func<EditorDocument?> _activeDocument;`.
- In `ShowActiveDocument`, in the `new LayersPanelViewModel(` arguments, replace `incoming.Surface.Thumbnails,` with `features.HasFlag(EditorFeatures.LayersPanel) ? incoming.Surface.Thumbnails : null,`.
- Near the end of the constructor, add `_layersModel = () => layersModel;` directly below `_activeDocument = () => shown;`.
- Add this member directly below the `ActiveDocument` property:

```csharp

    /// <summary>The active document's layers view-model, which exists with or without the Layers panel.</summary>
    internal LayersPanelViewModel? LayersModelForTest => _layersModel();
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/Tools/ToolOptionsViewModel.cs src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs src/Darkraise.Imaging.Editor/Panels/LayersPanelViewModel.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs tests/Darkraise.Imaging.Editor.Tests/LayersWithoutPanelTests.cs`
Run: `tools/test.sh --project editor LayersWithoutPanelTests`, then `tools/test.sh --project editor ToolSelectionTests`, then `tools/test.sh --project editor MoveToolControllerTests`
Expected: each run passes with no failed test.

This step verifies two assumptions the plan could not check: that the pasted fixture is the topmost layer and opaque at document point (128, 128), and that the canvas's mouse seam takes `View.DocumentToScreen` coordinates headless. If the `false` row of `AMovePressRetargetsToTheTopmostLayerUnderIt_OnlyWithoutTheLayersPanel` fails with the target still `bottom`, stop and report the two layer ids and the press coordinates. Do not change the assertion, the coordinates or the fixture.

Then run the whole editor suite (Global Constraints). Expected: no failed test.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Imaging.Editor/Tools/ToolOptionsViewModel.cs src/Darkraise.Imaging.Editor/Tools/ToolSelection.cs src/Darkraise.Imaging.Editor/ToolOptionsBarView.cs src/Darkraise.Imaging.Editor/Panels/LayersPanelViewModel.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolSelectionTests.cs tests/Darkraise.Imaging.Editor.Tests/LayersWithoutPanelTests.cs
git commit -m "feat(editor): target layers without the Layers panel"
```

### Task 7: Rulers, guides, grid

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/GuidesAndGridFeatureTests.cs`

**Interfaces:**
- Consumes: `EditorFeatures`, the `EditorTestHost` signature (Contracts).
- Produces: nothing another task consumes.

**Items:** 2, 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/GuidesAndGridFeatureTests.cs`:

```csharp
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §4.2 and §5.3: a disabled ruler, guide or grid flag reads as off, whatever the settings hold.</summary>
public sealed class GuidesAndGridFeatureTests
{
    private static void EverythingVisible(IEditorSettingsStore settings) =>
        settings.Update(s =>
            s with
            {
                View = s.View with { RulersVisible = true, GuidesVisible = true, GridVisible = true, SnapEnabled = true },
            }
        );

    [Fact]
    public async Task WithNoFeatures_RulersGuidesAndGridAreAbsent_WhateverTheSettingsHold()
    {
        await using var h = new EditorTestHost(EverythingVisible, EditorFeatures.None);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.False(workspace.RulerTop.Visible);
        Assert.False(workspace.RulerLeft.Visible);
        Assert.Null(workspace.Canvas.Guides);
        Assert.Null(workspace.Canvas.Grid);

        h.Settings.Update(s => s with { View = s.View with { RulersVisible = false } });
        h.Settings.Update(s => s with { View = s.View with { RulersVisible = true } });

        Assert.False(workspace.RulerTop.Visible);
        Assert.False(workspace.RulerLeft.Visible);
        Assert.True(h.Settings.Current.View.GuidesVisible);
        Assert.True(h.Settings.Current.View.GridVisible);
    }

    [Theory]
    [InlineData(EditorFeatures.Rulers, true, false, false)]
    [InlineData(EditorFeatures.Guides, true, true, false)]
    [InlineData(EditorFeatures.Grid, false, false, true)]
    [InlineData(EditorFeatures.GuidesAndGrid, true, true, true)]
    public async Task EachFlagBuildsItsOwnPart(EditorFeatures features, bool rulers, bool guides, bool grid)
    {
        await using var h = new EditorTestHost(EverythingVisible, features);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.Equal(rulers, workspace.RulerTop.Visible);
        Assert.Equal(rulers, workspace.RulerLeft.Visible);
        Assert.Equal(guides, workspace.Canvas.Guides is not null);
        Assert.Equal(grid, workspace.Canvas.Grid is not null);
    }

    [Fact]
    public async Task WithRulers_ASettingsWriteStillHidesAndShowsThem()
    {
        await using var h = new EditorTestHost(EverythingVisible, EditorFeatures.Rulers);
        var workspace = h.AddWorkspace();

        h.Settings.Update(s => s with { View = s.View with { RulersVisible = false } });
        Assert.False(workspace.RulerTop.Visible);

        h.Settings.Update(s => s with { View = s.View with { RulersVisible = true } });
        Assert.True(workspace.RulerTop.Visible);
        Assert.True(workspace.RulerLeft.Visible);
    }

    [Theory]
    [InlineData(EditorFeatures.None, 101, 101)]
    [InlineData(EditorFeatures.Grid, 100, 100)]
    public async Task SnappingToTheGridNeedsTheGridFlag(EditorFeatures features, double x, double y)
    {
        await using var h = new EditorTestHost(EverythingVisible, features);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        var snapped = workspace.Tools.Context.Snap!(new PointD(101, 101));

        Assert.Equal(new PointD(x, y), snapped);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor GuidesAndGridFeatureTests`
Expected: the project builds and tests fail: `WithNoFeatures_RulersGuidesAndGridAreAbsent_WhateverTheSettingsHold` (the rulers are visible), the `Rulers`, `Guides` and `Grid` rows of `EachFlagBuildsItsOwnPart` (every part is still built), and the `None` row of `SnappingToTheGridNeedsTheGridFlag` (the point snaps to (100, 100)).

- [ ] **Step 3: Gate the rulers, the guide overlay, the grid and their snapping**

In `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`, inside the constructor (keep every comment that stands above the replaced text):

- In the `new SnapContext(` arguments, replace `host.Settings.Current.View.GuidesVisible,` with `features.HasFlag(EditorFeatures.Guides) && host.Settings.Current.View.GuidesVisible,` and replace `host.Settings.Current.View.GridVisible` with `features.HasFlag(EditorFeatures.Grid) && host.Settings.Current.View.GridVisible`.
- Replace the line `var guides = new GuideOverlay` with `GuideOverlay? guides = !features.HasFlag(EditorFeatures.Guides) ? null : new GuideOverlay`. The object initializer that follows it, and its closing `};`, stay as they are.
- Replace the line `canvas.Grid = () =>` with these two lines (the lambda body that follows stays as it is):

```csharp
            if (features.HasFlag(EditorFeatures.Grid))
                canvas.Grid = () =>
```

- In `OnRulerDrag`, replace `if (canvas.Workspace is not { } workspace)` with `if (guides is null || canvas.Workspace is not { } workspace)`.
- Replace the two lines

```csharp
            rulerTop.GuideDrag = (phase, at) => OnRulerDrag(RulerOrientation.Horizontal, phase, at);
            rulerLeft.GuideDrag = (phase, at) => OnRulerDrag(RulerOrientation.Vertical, phase, at);
```

with

```csharp
            if (guides is not null)
            {
                rulerTop.GuideDrag = (phase, at) => OnRulerDrag(RulerOrientation.Horizontal, phase, at);
                rulerLeft.GuideDrag = (phase, at) => OnRulerDrag(RulerOrientation.Vertical, phase, at);
            }
```

- Replace the whole `ApplyRulerVisibility` local function with:

```csharp
            bool showsRulers = features.HasFlag(EditorFeatures.Rulers);
            void ApplyRulerVisibility(bool visible)
            {
                rulerTop.Visible = showsRulers && visible;
                rulerLeft.Visible = showsRulers && visible;
                host.PerformLayout();
            }
```

- Replace `rulerTop.Visible = host.Settings.Current.View.RulersVisible;` with `rulerTop.Visible = showsRulers && host.Settings.Current.View.RulersVisible;`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/GuidesAndGridFeatureTests.cs`
Run: `tools/test.sh --project editor GuidesAndGridFeatureTests`
Expected: every test passes, none fails.

This step verifies an assumption the plan could not check: that with the fixture fitted to the 800 × 600 test canvas the snap tolerance reaches from (101, 101) to the grid line at 100. If the `Grid` row of `SnappingToTheGridNeedsTheGridFlag` fails with the point unchanged, stop and report `workspace.Canvas.Workspace!.View.Scale`; do not change the assertion.

Then run the whole editor suite (Global Constraints). Expected: no failed test.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/GuidesAndGridFeatureTests.cs
git commit -m "feat(editor): gate rulers, guides and grid by features"
```

### Task 8: Menus

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/EditorMenus.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs`

**Interfaces:**
- Consumes: `EditorMenuSource` with `Features`, `EditorFeatureMap.IsEnabled(CommandId, EditorFeatures)`, `FeatureExpectations` (Contracts).
- Produces: nothing another task consumes by name; Tasks 11, 12 and 14 rely on `EditorMenus.Build` returning only menus that have a row.

**Items:** 2, 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs`:

- Replace the test `TheEditorBuildsItsSixMenusAndThePanelsGroup_InOrder` with:

```csharp
    [Fact]
    public void TheEditorBuildsItsFiveMenusAndThePanelsGroup_InOrder()
    {
        var menus = EditorMenus.Build(Source());

        Assert.Equal(["Edit", "Image", "Layer", "Select", "View", EditorMenus.PanelsMenuText], menus.Select(m => m.Text));
        Assert.All(menus, m => Assert.NotEmpty(m.Children));
    }
```

- Add these members as the last members of the class:

```csharp
    private static readonly string[] Placeholders =
    [
        "Save Selection…",
        "Load Selection…",
        "Blur…",
        "Sharpen…",
        "Noise…",
        "Distort…",
    ];

    public static TheoryData<EditorFeatures> EveryFlag() => FeatureExpectations.EveryFlag();

    public static TheoryData<EditorFeatures> FeatureSets()
    {
        var data = new TheoryData<EditorFeatures> { EditorFeatures.None, EditorFeatures.All };
        foreach (var flag in FeatureExpectations.Flags)
            data.Add(flag);
        return data;
    }

    private static void AssertTidy(EditorMenuItem menu, string path)
    {
        var rows = menu.Children;
        Assert.False(rows.IsDefaultOrEmpty, $"{path} has no row");
        Assert.False(rows[0].IsSeparator, $"{path} starts with a separator");
        Assert.False(rows[^1].IsSeparator, $"{path} ends with a separator");
        for (int i = 1; i < rows.Length; i++)
            Assert.False(rows[i].IsSeparator && rows[i - 1].IsSeparator, $"{path} has two separators in a row");

        foreach (var row in rows)
        {
            if (row.IsSeparator)
                continue;
            Assert.DoesNotContain(row.Text, Placeholders);
            Assert.True(row.Command is not null || row.HasChildren, $"{path} ▸ {row.Text} has neither a command nor rows");
            if (row.HasChildren)
                AssertTidy(row, $"{path} ▸ {row.Text}");
        }
    }

    private static IEnumerable<CommandId> BoundCommands(ImmutableArray<EditorMenuItem> rows)
    {
        foreach (var row in rows)
        {
            if (row.Command is { } id)
                yield return id;
            if (!row.HasChildren)
                continue;
            foreach (var child in BoundCommands(row.Children))
                yield return child;
        }
    }

    [Theory]
    [MemberData(nameof(FeatureSets))]
    public void EveryMenuIsTidy_ForAnyFeatureSet(EditorFeatures features)
    {
        var menus = EditorMenus.Build(Source(features: features));

        Assert.NotEmpty(menus);
        Assert.All(menus, m => AssertTidy(m, m.Text));
    }

    [Theory]
    [MemberData(nameof(EveryFlag))]
    public void WithoutAFlag_NoRowBindsItsCommands(EditorFeatures flag)
    {
        var bound = BoundCommands(EditorMenus.Build(Source(features: FeatureExpectations.Without(flag)))).ToHashSet();

        foreach (var command in FeatureExpectations.CommandsOf(flag))
            Assert.DoesNotContain(command, bound);
    }

    [Fact]
    public void WithNoFeatures_TheMenusAreEditImageAndView()
    {
        var menus = EditorMenus.Build(Source(features: EditorFeatures.None));

        Assert.Equal(["Edit", "Image", "View"], menus.Select(m => m.Text));
        Assert.Equal(["Undo", "Redo", "", "Cut", "Copy", "Copy Merged", "Paste"], menus[0].Children.Select(c => c.Text));
        Assert.Equal(["Zoom In", "Zoom Out", "Fit on Screen", "Actual Pixels"], menus[2].Children.Select(c => c.Text));
        Assert.All(BoundCommands(menus), id => Assert.Contains(id, FeatureExpectations.BaselineCommands));
    }

    [Fact]
    public void DistortAndPerspective_FollowFreeTransformInEdit_AndLeaveLayerTransform()
    {
        var menus = EditorMenus.Build(Source());
        var edit = menus.Single(m => m.Text == "Edit").Children.Select(c => c.Text).ToList();
        var transform = menus.Single(m => m.Text == "Layer").Children.Single(c => c.Text == "Transform");

        int free = edit.IndexOf("Free Transform");
        Assert.True(free >= 0);
        Assert.Equal("Distort", edit[free + 1]);
        Assert.Equal("Perspective", edit[free + 2]);
        Assert.Equal(
            [
                CommandId.RotateLayer90Cw,
                CommandId.RotateLayer90Ccw,
                CommandId.RotateLayer180,
                CommandId.FlipLayerHorizontal,
                CommandId.FlipLayerVertical,
            ],
            BoundCommands(transform.Children)
        );
    }

    [Fact]
    public void ThePreferencesRow_IsBuiltOnlyWithItsFlag()
    {
        var with = EditorMenus.Build(Source(features: EditorFeatures.Preferences));
        var without = EditorMenus.Build(Source(features: FeatureExpectations.Without(EditorFeatures.Preferences)));

        Assert.Equal(CommandId.Preferences, Find(with, "Edit", "Preferences…").Command);
        Assert.DoesNotContain(CommandId.Preferences, BoundCommands(without));
    }

    [Fact]
    public void FromSelection_NeedsLayerMasksAndASelectionFlag()
    {
        var masksOnly = EditorMenus.Build(Source(features: EditorFeatures.LayerMasks));
        var both = EditorMenus.Build(Source(features: EditorFeatures.LayerMasks | EditorFeatures.Marquee));

        Assert.DoesNotContain(CommandId.AddLayerMaskFromSelection, BoundCommands(masksOnly));
        Assert.Contains(CommandId.AddLayerMaskRevealAll, BoundCommands(masksOnly));
        Assert.Contains(CommandId.AddLayerMaskFromSelection, BoundCommands(both));
        Assert.DoesNotContain(masksOnly, m => m.Text == "Select");
        Assert.Contains(both, m => m.Text == "Select");
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor EditorMenusTests`
Expected: the project builds and tests fail, among them `TheEditorBuildsItsFiveMenusAndThePanelsGroup_InOrder` (the list still holds `Filter`) and `WithNoFeatures_TheMenusAreEditImageAndView`.

- [ ] **Step 3: Build only the rows the features enable**

In `src/Darkraise.Imaging.Editor/EditorMenus.cs`:

- Replace the class summary (the six `///` lines above `public static class EditorMenus`) with:

```csharp
/// <summary>
/// The editor's menus (spec §3.5, D-MA4, D-MA11): Edit, Image, Layer, Select and View, and the Panels group, built
/// from a workspace's commands and its features. A host splices them into its own bar beside its File, Window
/// and Help, and refreshes them through <see cref="Refresh"/> whenever the workspace raises
/// <see cref="ImageEditorWorkspace.AvailabilityChanged"/>.
/// </summary>
```

- Replace the summary line above `PanelsMenuText` with `/// <summary>The text of the Panels group, the last menu <see cref="Build(EditorMenuSource)"/> returns when a panel is enabled.</summary>`.
- Replace the whole `Build(EditorMenuSource source)` method, from its summary to its closing brace, with:

```csharp
    /// <summary>
    /// The menus over <paramref name="source"/>: only the rows its features enable, and only the menus and
    /// submenus that keep a row. No separator leads or ends a menu, and none follows another. A row bound to a
    /// command nothing registered — a host command such as Edit ▸ Preferences… before the host registers it — is
    /// present and disabled.
    /// </summary>
    public static ImmutableArray<EditorMenuItem> Build(EditorMenuSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        EditorMenuItem? Bound(string text, CommandId command) =>
            EditorFeatureMap.IsEnabled(command, source.Features)
                ? new EditorMenuItem(
                    source.CommandLabel?.Invoke(command) ?? text,
                    command,
                    source.ShortcutText(command),
                    source.Commands.CanExecute(command),
                    source.IsChecked?.Invoke(command) ?? false,
                    IsSeparator: false,
                    Children: []
                )
                : null;

        static EditorMenuItem? Menu(string text, params EditorMenuItem?[] rows)
        {
            var children = Tidy(rows);
            return children.IsEmpty ? null : new EditorMenuItem(text, null, null, true, false, false, children);
        }

        var separator = EditorMenuItem.Separator();

        var edit = Menu(
            "Edit",
            Bound("Undo", CommandId.Undo),
            Bound("Redo", CommandId.Redo),
            separator,
            Bound("Cut", CommandId.Cut),
            Bound("Copy", CommandId.Copy),
            Bound("Copy Merged", CommandId.CopyMerged),
            Bound("Paste", CommandId.Paste),
            separator,
            Bound("Fill…", CommandId.Fill),
            separator,
            Bound("Free Transform", CommandId.FreeTransform),
            Bound("Distort", CommandId.Distort),
            Bound("Perspective", CommandId.Perspective),
            separator,
            Bound("Preferences…", CommandId.Preferences)
        );

        var image = Menu(
            "Image",
            Bound("Image Size…", CommandId.ImageSize),
            Bound("Canvas Size…", CommandId.CanvasSize),
            Bound("Crop", CommandId.Crop),
            Bound("Develop", CommandId.EnterDevelop),
            Bound("Edit in Editor", CommandId.CommitDevelop),
            Bound("Reveal All", CommandId.RevealAll),
            separator,
            Bound("Rotate Canvas 90° CW", CommandId.RotateCanvas90Cw),
            Bound("Rotate Canvas 90° CCW", CommandId.RotateCanvas90Ccw),
            Bound("Rotate Canvas 180°", CommandId.RotateCanvas180),
            Bound("Rotate Canvas Arbitrary…", CommandId.RotateCanvasArbitrary),
            separator,
            Bound("Flip Canvas Horizontal", CommandId.FlipCanvasHorizontal),
            Bound("Flip Canvas Vertical", CommandId.FlipCanvasVertical)
        );

        var layer = Menu(
            "Layer",
            Bound("New Layer", CommandId.NewLayer),
            Menu(
                "New Adjustment Layer",
                Bound("Curves", CommandId.NewAdjustmentCurves),
                Bound("Levels", CommandId.NewAdjustmentLevels),
                Bound("Hue/Saturation", CommandId.NewAdjustmentHueSaturation),
                Bound("Brightness/Contrast", CommandId.NewAdjustmentBrightnessContrast),
                Bound("Exposure", CommandId.NewAdjustmentExposure),
                Bound("Vibrance", CommandId.NewAdjustmentVibrance),
                Bound("Color Balance", CommandId.NewAdjustmentColorBalance),
                Bound("Black & White", CommandId.NewAdjustmentBlackAndWhite),
                Bound("Invert", CommandId.NewAdjustmentInvert)
            ),
            Bound("Duplicate Layer", CommandId.DuplicateLayer),
            Bound("Delete Layer", CommandId.DeleteLayer),
            separator,
            Bound("Clip to Layer Below", CommandId.ClipToBelow),
            separator,
            Menu(
                "Transform",
                Bound("Rotate Layer 90° CW", CommandId.RotateLayer90Cw),
                Bound("Rotate Layer 90° CCW", CommandId.RotateLayer90Ccw),
                Bound("Rotate Layer 180°", CommandId.RotateLayer180),
                separator,
                Bound("Flip Layer Horizontal", CommandId.FlipLayerHorizontal),
                Bound("Flip Layer Vertical", CommandId.FlipLayerVertical)
            ),
            separator,
            Menu(
                "Layer Mask",
                Bound("Reveal All", CommandId.AddLayerMaskRevealAll),
                Bound("Hide All", CommandId.AddLayerMaskHideAll),
                Bound("From Selection", CommandId.AddLayerMaskFromSelection),
                separator,
                Bound("Delete", CommandId.DeleteLayerMask),
                Bound("Apply", CommandId.ApplyLayerMask),
                separator,
                // The text given here is the one shown with no masked layer selected; the workspace's
                // CommandLabel replaces it from the first selected row's mask state.
                Bound("Enable Layer Mask", CommandId.ToggleLayerMaskEnabled),
                Bound("Link", CommandId.ToggleLayerMaskLinked)
            ),
            separator,
            Bound("Group Layers", CommandId.GroupLayers),
            Bound("Ungroup Layers", CommandId.UngroupLayers),
            Bound("Merge Down", CommandId.MergeDown),
            Bound("Merge Visible", CommandId.MergeVisible),
            Bound("Flatten Image", CommandId.Flatten),
            separator,
            Bound("Rasterize Layer", CommandId.Rasterize)
        );

        var select = Menu(
            "Select",
            Bound("All", CommandId.SelectAll),
            Bound("Deselect", CommandId.Deselect),
            Bound("Reselect", CommandId.ReselectLast),
            Bound("Inverse", CommandId.InvertSelection),
            separator,
            Bound("Edit in Quick Mask Mode", CommandId.ToolQuickMask)
        );

        var view = Menu(
            "View",
            Bound("Zoom In", CommandId.ZoomIn),
            Bound("Zoom Out", CommandId.ZoomOut),
            Bound("Fit on Screen", CommandId.ZoomFit),
            Bound("Actual Pixels", CommandId.ZoomActual),
            separator,
            Bound("Extras", CommandId.ToggleExtras),
            Bound("Rulers", CommandId.ToggleRulers),
            Bound("Guides", CommandId.ToggleGuides),
            Bound("Grid", CommandId.ToggleGrid)
        );

        // D-MA11: the panel show/hide rows, a group of their own so each host places them where it keeps
        // window rows. A row is checked only while its panel is on screen (the workspace's IsChecked).
        var panels = Menu(
            PanelsMenuText,
            Bound("Layers", CommandId.TogglePanelLayers),
            Bound("History", CommandId.TogglePanelHistory),
            Bound("Color", CommandId.TogglePanelColor),
            Bound("Properties", CommandId.TogglePanelProperties),
            Bound("Adjustments", CommandId.TogglePanelAdjustments)
        );

        return Tidy([edit, image, layer, select, view, panels]);
    }

    /// <summary>Drops the rows a feature set leaves out, then every separator that leads, ends or follows another.</summary>
    private static ImmutableArray<EditorMenuItem> Tidy(EditorMenuItem?[] rows)
    {
        var kept = ImmutableArray.CreateBuilder<EditorMenuItem>(rows.Length);
        foreach (var row in rows)
        {
            if (row is null)
                continue;
            if (row.IsSeparator && (kept.Count == 0 || kept[^1].IsSeparator))
                continue;
            kept.Add(row);
        }
        if (kept.Count > 0 && kept[^1].IsSeparator)
            kept.RemoveAt(kept.Count - 1);
        return kept.ToImmutable();
    }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/EditorMenus.cs tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs`
Run: `grep -n "Future\|\"Filter\"" src/Darkraise.Imaging.Editor/EditorMenus.cs`
Expected: no output.
Run: `tools/test.sh --project editor EditorMenusTests`, then `tools/test.sh --project editor HiddenDevelopTests`
Expected: each run passes with no failed test.
Then run the whole editor suite (Global Constraints). Expected: no failed test.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Imaging.Editor/EditorMenus.cs tests/Darkraise.Imaging.Editor.Tests/EditorMenusTests.cs
git commit -m "feat(editor)!: build menus from features"
```

### Task 9: Shortcuts

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Input/ShortcutResolver.cs`
- Modify: `src/Darkraise.Imaging.Editor/Input/ShortcutManager.cs`
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/Input/ShortcutFeatureTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs`

**Interfaces:**
- Consumes: `EditorFeatureMap.IsEnabled(CommandId, EditorFeatures)`, `FeatureExpectations`, `BaselineSessionTests.cs` (Contracts).
- Produces: `ShortcutResolver.Resolve(overrides, isEnabled)`, `ShortcutManager(…, isEnabled)` (Contracts).

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/Input/ShortcutFeatureTests.cs`:

```csharp
using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

/// <summary>Spec §4 item 5: a disabled command's chord is not in the map, so its key is not handled.</summary>
public sealed class ShortcutFeatureTests
{
    public static TheoryData<EditorFeatures> EveryFlag() => FeatureExpectations.EveryFlag();

    // Every id bound and every scope live, so only the shortcut filter can stop a chord.
    private static ShortcutManager ManagerFor(EditorFeatures features, ImmutableDictionary<string, string?>? overrides = null)
    {
        var dispatcher = new CommandDispatcher();
        foreach (var command in Enum.GetValues<CommandId>())
            dispatcher.Register(command, () => Task.CompletedTask);
        return new ShortcutManager(
            dispatcher,
            () => false,
            overrides,
            activeScope: () => ShortcutScope.Canvas | ShortcutScope.Develop,
            isEnabled: id => EditorFeatureMap.IsEnabled(id, features)
        );
    }

    [Theory]
    [MemberData(nameof(EveryFlag))]
    public void AFlagsChordsAreHandledWithIt_AndNotWithoutIt(EditorFeatures flag)
    {
        var with = ManagerFor(flag);
        var without = ManagerFor(FeatureExpectations.Without(flag));

        foreach (var command in FeatureExpectations.CommandsOf(flag))
        {
            Assert.DoesNotContain(without.Effective, e => e.Binding.Command == command);
            if (ShortcutResolver.DefaultChordFor(command) is not { } chord)
                continue;
            Assert.True(with.Process(chord), $"{command}'s chord is not handled with only {flag}");
            Assert.False(without.Process(chord), $"{command}'s chord is handled without {flag}");
        }
        Assert.Equal(0, without.DispatchCount);
    }

    [Fact]
    public void WithNoFeatures_OnlyBaselineCommandsHaveAChord()
    {
        var manager = ManagerFor(EditorFeatures.None);
        var bound = manager.Effective.Select(e => e.Binding.Command).ToArray();

        Assert.All(bound, id => Assert.Contains(id, FeatureExpectations.BaselineCommands));
        Assert.Contains(CommandId.Undo, bound);
        Assert.Contains(CommandId.ToolMove, bound);
        Assert.False(manager.Process(KeyChord.Parse("B")));
        Assert.True(manager.Process(KeyChord.Parse("Ctrl+Z")));
    }

    [Fact]
    public void AnOverrideForADisabledCommand_ClaimsNoChord()
    {
        var overrides = ImmutableDictionary<string, string?>.Empty.Add(nameof(CommandId.ToolBrush), "Ctrl+Z");

        var unfiltered = ShortcutResolver.Resolve(overrides);
        var filtered = ShortcutResolver.Resolve(overrides, id => id != CommandId.ToolBrush);

        Assert.DoesNotContain(unfiltered, e => e.Binding.Command == CommandId.Undo);
        Assert.DoesNotContain(filtered, e => e.Binding.Command == CommandId.ToolBrush);
        Assert.Equal(KeyChord.Parse("Ctrl+Z"), filtered.Single(e => e.Binding.Command == CommandId.Undo).Binding.Chord);
    }

    [Fact]
    public void AReload_KeepsTheFilter()
    {
        var manager = ManagerFor(EditorFeatures.None);

        manager.Reload(ImmutableDictionary<string, string?>.Empty.Add(nameof(CommandId.ToolBrush), "Ctrl+Shift+B"));

        Assert.DoesNotContain(manager.Effective, e => e.Binding.Command == CommandId.ToolBrush);
        Assert.False(manager.Process(KeyChord.Parse("Ctrl+Shift+B")));
    }
}
```

In `tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs`:

- Add `using Darkraise.Imaging.Editor.Input;` as the first `using` line.
- Add these members as the last members of the class:

```csharp
    private static void BindTheBrushToCtrlShiftB(IEditorSettingsStore settings) =>
        settings.Update(s => s with { Shortcuts = s.Shortcuts.SetItem(nameof(CommandId.ToolBrush), "Ctrl+Shift+B") });

    [Fact]
    public async Task WithNoFeatures_TheShortcutMapHoldsOnlyBaselineCommands()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();
        var bound = workspace.Shortcuts.Effective.Select(e => e.Binding.Command).ToArray();

        CommandId[] disabled =
        [
            CommandId.ToolBrush,
            CommandId.ToggleGuides,
            CommandId.ToggleGrid,
            CommandId.Preferences,
            CommandId.NewLayer,
            CommandId.FreeTransform,
            CommandId.SelectAll,
        ];
        foreach (var command in disabled)
            Assert.DoesNotContain(command, bound);
        Assert.Contains(CommandId.Undo, bound);
        Assert.Contains(CommandId.ToolMove, bound);
        Assert.All(bound, id => Assert.Contains(id, FeatureExpectations.BaselineCommands));
    }

    [Fact]
    public async Task ASavedOverrideForADisabledCommand_StaysInTheSettings_AndItsChordIsNotHandled()
    {
        await using var h = new EditorTestHost(BindTheBrushToCtrlShiftB, EditorFeatures.None);
        var workspace = h.AddWorkspace();

        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Ctrl+Shift+B")));
        Assert.DoesNotContain(workspace.Shortcuts.Effective, e => e.Binding.Command == CommandId.ToolBrush);

        h.Session.Dispose();

        Assert.Equal("Ctrl+Shift+B", h.Settings.Current.Shortcuts[nameof(CommandId.ToolBrush)]);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor ShortcutFeatureTests`
Expected: a build failure naming `isEnabled` (`The best overload for 'ShortcutManager' does not have a parameter named 'isEnabled'`).

- [ ] **Step 3: Filter the resolver and the manager**

In `src/Darkraise.Imaging.Editor/Input/ShortcutResolver.cs`:

- Add these lines to the documentation of `Resolve`, directly below the closing `/// </param>` of `overrides`:

```csharp
    /// <param name="isEnabled">
    /// Which commands may hold a chord. A refused command gets no entry and claims no chord, by default or by
    /// override, so its key stays free. Null means every command.
    /// </param>
```

- Replace the signature line `public static ImmutableArray<EffectiveShortcut> Resolve(ImmutableDictionary<string, string?>? overrides)` with:

```csharp
    public static ImmutableArray<EffectiveShortcut> Resolve(
        ImmutableDictionary<string, string?>? overrides,
        Func<CommandId, bool>? isEnabled = null
    )
```

- In each of the two `foreach (var b in ShortcutTable.Defaults)` loops of `Resolve`, add these two lines as the first statements of the loop body:

```csharp
            if (isEnabled is not null && !isEnabled(b.Command))
                continue;
```

In `src/Darkraise.Imaging.Editor/Input/ShortcutManager.cs`:

- Add the field `private readonly Func<CommandId, bool>? _isEnabled;` directly below `private readonly Func<bool> _isModalOpen;`.
- Add this line to the constructor's documentation, directly below the `isModalOpen` line: `/// <param name="isEnabled">Which commands may hold a chord (<see cref="ShortcutResolver.Resolve"/>). Null means every command.</param>`.
- In the constructor's parameter list, replace `Func<bool>? isModalOpen = null` with:

```csharp
        Func<bool>? isModalOpen = null,
        Func<CommandId, bool>? isEnabled = null
```

- In the constructor body, add `_isEnabled = isEnabled;` directly above `Reload(overrides);`.
- In `Reload`, replace `ShortcutResolver.Resolve(overrides)` with `ShortcutResolver.Resolve(overrides, _isEnabled)`.

In `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs`, in the `new ShortcutManager(` arguments, replace the last argument `host.IsModalOpen` with:

```csharp
                host.IsModalOpen,
                id => EditorFeatureMap.IsEnabled(id, features)
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/Input/ShortcutResolver.cs src/Darkraise.Imaging.Editor/Input/ShortcutManager.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Input/ShortcutFeatureTests.cs tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs`
Run: `tools/test.sh --project editor ShortcutFeatureTests`, then `tools/test.sh --project editor BaselineSessionTests`, then `tools/test.sh --project editor Shortcut`
Expected: each run passes with no failed test.
Then run the whole editor suite (Global Constraints). Expected: no failed test.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Imaging.Editor/Input/ShortcutResolver.cs src/Darkraise.Imaging.Editor/Input/ShortcutManager.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Input/ShortcutFeatureTests.cs tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs
git commit -m "feat(editor): leave disabled commands unbound"
```

### Task 10: Hosting helpers and the settings store

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/EditorHost.cs`
- Modify: `src/Darkraise.Imaging.Editor/ClipboardService.cs`
- Modify: `src/Darkraise.Imaging.Editor/EditorSettings.cs`
- Delete: `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeEditorSettingsStore.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/HostingHelpersTests.cs`

**Interfaces:**
- Consumes: the `EditorTestHost` signature (Contracts).
- Produces: `EditorHost.ForWindow`, `ClipboardService.Create`, `InMemoryEditorSettingsStore` (Contracts).

**Items:** 3

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Imaging.Editor.Tests/HostingHelpersTests.cs`. The tests never call `ReportError`, `ReportWarning`, `PickExportPath`, `Post` or `PerformLayout` on the host `ForWindow` returns: each opens a dialog or needs a window handle.

```csharp
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §6: the helpers a host builds its session with.</summary>
public sealed class HostingHelpersTests
{
    [Fact]
    public void ForWindow_FillsEveryMemberFromTheWindow()
    {
        using var window = new Window();
        var settings = new InMemoryEditorSettingsStore();

        var host = EditorHost.ForWindow(window, settings);

        Assert.Same(settings, host.Settings);
        Assert.Same(window, host.DialogHost());
        Assert.NotNull(host.ReportError);
        Assert.NotNull(host.ReportWarning);
        Assert.NotNull(host.PickExportPath);
        Assert.Same(window, host.PerformLayout.Target);
        Assert.Equal(nameof(Window.PerformLayout), host.PerformLayout.Method.Name);
        Assert.Equal(typeof(MessageLoop), host.Post.Method.DeclaringType);
        Assert.Equal(nameof(MessageLoop.BeginInvoke), host.Post.Method.Name);
        Assert.Null(host.FocusedControl());
        Assert.False(host.IsModalOpen());
    }

    [Fact]
    public void ForWindow_LeavesEveryMemberReplaceable()
    {
        using var window = new Window();
        var settings = new InMemoryEditorSettingsStore();
        var errors = new List<string>();

        var host = EditorHost.ForWindow(window, settings) with { ReportError = errors.Add };
        host.ReportError("no disk");

        Assert.Equal(["no disk"], errors);
        Assert.Same(settings, host.Settings);
    }

    [Fact]
    public void ForWindow_RefusesANullArgument()
    {
        using var window = new Window();

        Assert.Throws<ArgumentNullException>(() => EditorHost.ForWindow(null!, new InMemoryEditorSettingsStore()));
        Assert.Throws<ArgumentNullException>(() => EditorHost.ForWindow(window, null!));
    }

    [Fact]
    public void TheInMemoryStore_StartsFromEveryDefault_AndRaisesChangedOncePerUpdate()
    {
        var store = new InMemoryEditorSettingsStore();
        int changed = 0;
        store.Changed += (_, _) => changed++;

        Assert.True(store.Current.View.RulersVisible);
        Assert.False(store.Current.View.GridVisible);
        Assert.Empty(store.Current.Shortcuts);
        Assert.Equal(0, changed);

        store.Update(s => s with { View = s.View with { GridVisible = true } });

        Assert.True(store.Current.View.GridVisible);
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task ClipboardCreate_BuildsAServiceOverTheEngine_AndRefusesANullArgument()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );

        Assert.NotNull(ClipboardService.Create(engine, () => IntPtr.Zero));
        Assert.Throws<ArgumentNullException>(() => ClipboardService.Create(null!, () => IntPtr.Zero));
        Assert.Throws<ArgumentNullException>(() => ClipboardService.Create(engine, null!));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project editor HostingHelpersTests`
Expected: a build failure naming `InMemoryEditorSettingsStore` (`The type or namespace name 'InMemoryEditorSettingsStore' could not be found`).

- [ ] **Step 3: Write the three helpers**

In `src/Darkraise.Imaging.Editor/EditorHost.cs`:

- Add these two lines directly below `using Darkraise.Win32UI.Controls;`:

```csharp
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
```

- In the `EditorHost` record, add this member as the last member, directly below `public required Action<Action> Post { get; init; }`:

```csharp

    /// <summary>
    /// A host over a Win32UI window: errors and warnings open themed dialogs, Export As asks through the
    /// framework's save dialog, and layout, focus, the modal test and the marshaller are the window's own. A
    /// host that wants one member to differ replaces it with a <c>with</c> expression.
    /// </summary>
    public static EditorHost ForWindow(Window window, IEditorSettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(settings);
        return new EditorHost
        {
            Settings = settings,
            ReportError = message => ThemedDialogs.Error(message),
            ReportWarning = message => ThemedDialogs.Warning(message),
            PickExportPath = (suggestedName, filter, ct) =>
                FileDialogs.SaveFileAsync(window, filter, initialDir: null, defaultName: suggestedName, cancellationToken: ct),
            DialogHost = () => window,
            PerformLayout = window.PerformLayout,
            FocusedControl = () => window.FocusedControl,
            IsModalOpen = () => window.Children.OfType<ModalDialog>().Any(d => d.IsOpen),
            Post = MessageLoop.BeginInvoke,
        };
    }
```

In `src/Darkraise.Imaging.Editor/ClipboardService.cs`, add this member directly below the closing brace of the constructor (above the line `/// <summary>Whether the clipboard holds pixels this application can decode.</summary>`), with one empty line above and below it:

```csharp
    /// <summary>
    /// A service over the Windows clipboard and <paramref name="engine"/>'s codecs. <paramref name="ownerWindow"/>
    /// is read each time the clipboard is opened, so a host passes its window's handle as a lambda.
    /// </summary>
    public static ClipboardService Create(EngineRuntime engine, Func<IntPtr> ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(ownerWindow);
        return new ClipboardService(new ClipboardInterop(ownerWindow), new ClipboardCodecAdapter(engine));
    }
```

In `src/Darkraise.Imaging.Editor/EditorSettings.cs`, add this class at the end of the file, one empty line below the closing brace of `IEditorSettingsStore`:

```csharp
/// <summary>
/// An <see cref="IEditorSettingsStore"/> held in memory, starting from every default: for a host with no
/// settings file of its own, and for tests.
/// </summary>
public sealed class InMemoryEditorSettingsStore : IEditorSettingsStore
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
        ArgumentNullException.ThrowIfNull(mutate);
        Current = mutate(Current);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
```

- [ ] **Step 4: Move the tests to the one store and delete the fake**

Run: `git rm tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeEditorSettingsStore.cs`

Then:

- In `tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`, replace both occurrences of `FakeEditorSettingsStore` (the constructor's `seedSettings` parameter type and the `Settings` property type) with `InMemoryEditorSettingsStore`. The line `using Darkraise.Imaging.Editor.Testing.Fakes;` stays: the other fakes still come from it.
- In `tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs`, in `BareHost`, replace `Settings = new FakeEditorSettingsStore(),` with `Settings = new InMemoryEditorSettingsStore(),`. Its `using Darkraise.Imaging.Editor.Testing.Fakes;` stays.
- In `tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs`, replace both occurrences of `new FakeEditorSettingsStore()` with `new InMemoryEditorSettingsStore()`, and delete the line `using Darkraise.Imaging.Editor.Testing.Fakes;`.

Run: `grep -rn "FakeEditorSettingsStore" src tests samples`
Expected: no output.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `csharpier format src/Darkraise.Imaging.Editor/EditorHost.cs src/Darkraise.Imaging.Editor/ClipboardService.cs src/Darkraise.Imaging.Editor/EditorSettings.cs tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs tests/Darkraise.Imaging.Editor.Tests/HostingHelpersTests.cs`
Run: `tools/test.sh --project editor HostingHelpersTests`, then `tools/test.sh --project editor PanelRegionTests`, then `tools/test.sh --project editor ImageEditorSessionTests`
Expected: each run passes with no failed test.
Then run the whole editor suite (Global Constraints). Expected: no failed test.

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise.Imaging.Editor/EditorHost.cs src/Darkraise.Imaging.Editor/ClipboardService.cs src/Darkraise.Imaging.Editor/EditorSettings.cs tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs tests/Darkraise.Imaging.Editor.Tests/ImageEditorSessionTests.cs tests/Darkraise.Imaging.Editor.Tests/PanelRegionTests.cs tests/Darkraise.Imaging.Editor.Tests/HostingHelpersTests.cs
git commit -m "feat(editor): add hosting helpers"
```

`git rm` in Step 4 already staged the deleted file.

### Task 11: Baseline journey test

**Files:**
- Modify: `tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs`

**Interfaces:**
- Consumes: `BaselineSessionTests.cs`, the `EditorTestHost` signature, `ImageEditorWorkspace.LayersModelForTest` (Contracts); `EditorMenus.Build` returning only menus that have a row (Task 8).
- Produces: nothing another task consumes.

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

This task adds one test and changes no editor code: Tasks 1 to 10 built everything it exercises, so it passes on its first run. There is no failing-test step.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs`:

- Add `using Darkraise.Imaging.Primitives;` directly below `using Darkraise.Imaging.Editor.Tools;`.
- Add this test as the last member of the class:

```csharp
    [Fact]
    public async Task WithNoFeatures_ADocumentOpensCropsUndoesPastesAndFlattens()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();

        Assert.Equal(4, workspace.Rail.Slots.Count);
        Assert.False(workspace.Panels.Pane.Visible);
        Assert.False(workspace.RulerTop.Visible);
        Assert.False(workspace.RulerLeft.Visible);
        Assert.Equal(["Edit", "Image", "View"], EditorMenus.Build(workspace, _ => null).Select(m => m.Text));

        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var original = new SizeI(256, 256);
        Assert.Equal(original, document.Surface.CanvasSize);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("C")));
        await workspace.Shortcuts.LastInvocation!;
        var crop = Assert.IsType<CropToolController>(workspace.Tools.Active);
        var from = document.View.DocumentToScreen(new PointD(64, 64));
        var to = document.View.DocumentToScreen(new PointD(192, 160));
        int toX = (int)Math.Round(to.X);
        int toY = (int)Math.Round(to.Y);
        workspace.Canvas.HandleMouseDown(MouseButton.Left, (int)Math.Round(from.X), (int)Math.Round(from.Y));
        workspace.Canvas.HandleMouseMove(toX, toY);
        workspace.Canvas.HandleMouseUp(MouseButton.Left, toX, toY);
        Assert.True(workspace.Canvas.HandleKeyDown(0x0D));
        await crop.LastOperation;
        for (int i = 0; i < 200 && document.Surface.CanvasSize == original; i++)
            await Task.Delay(25, ct);
        var cropped = document.Surface.CanvasSize;
        Assert.True(
            cropped.Width < original.Width && cropped.Height < original.Height,
            $"the crop left the canvas at {cropped.Width} x {cropped.Height}"
        );

        await workspace.Commands.InvokeAsync(CommandId.Undo);
        for (int i = 0; i < 200 && document.Surface.CanvasSize != original; i++)
            await Task.Delay(25, ct);
        Assert.Equal(original, document.Surface.CanvasSize);

        h.ClipboardTransport.Paths = [MinimalHostTests.Fixture()];
        await workspace.Commands.InvokeAsync(CommandId.Paste);
        for (int i = 0; i < 200 && workspace.LayersModelForTest!.Rows.Count < 2; i++)
            await Task.Delay(25, ct);
        Assert.Equal(2, workspace.LayersModelForTest!.Rows.Count);

        var flattened = await document.Surface.Export.FlattenToRgba8Async(ct);
        Assert.Equal(original, flattened.Size);
        Assert.Equal(256 * 256 * 4, flattened.Rgba.Length);
        Assert.Empty(h.Errors);
    }
```

- [ ] **Step 2: Run the test to verify it passes**

Run: `csharpier format tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs`
Run: `tools/test.sh --project editor BaselineSessionTests`
Expected: every `BaselineSessionTests` test passes, none fails.

This step verifies an assumption the plan could not check: that a crop drawn through the canvas's mouse seam and committed with Enter (key code `0x0D`) runs headless. If the test fails at `Assert.True(workspace.Canvas.HandleKeyDown(0x0D))`, or with `the crop left the canvas at 256 x 256`, stop and report the failing line, the two screen points `from` and `to`, and `document.View.Scale`. Do not change the assertions, the coordinates or the fixture, and do not change editor code in this task.

- [ ] **Step 3: Commit**

```bash
git add tests/Darkraise.Imaging.Editor.Tests/BaselineSessionTests.cs
git commit -m "test(editor): walk the baseline session end to end"
```

### Task 12: darkfoto follows

**Files:**
- Modify: `C:/Repositories/Personal/darkfoto/src/Darkfoto.App/Shell/ShellWindowBuilder.cs`
- Modify: `C:/Repositories/Personal/darkfoto/src/Darkfoto.App/Shell/MenuBarBuilder.cs`
- Modify: `C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/Shell/MenuBarTests.cs`
- Modify: `C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs`
- Modify: `C:/Repositories/Personal/darkfoto/tests/Darkfoto.GuiVerify/Checks/DistortPerspectiveCheck.cs`
- Modify: `C:/Repositories/Personal/darkfoto/docs/shortcuts.md`
- Modify: `C:/Repositories/Personal/darkfoto/docs/design/08-transforms-geometry.md`

**Interfaces:**
- Consumes: `EditorFeatures`, `EditorSessionOptions.Features`, the `EditorMenuSource` signature (Contracts); the menus Task 8 builds (no Filter menu; Distort and Perspective in Edit).
- Produces: nothing another task consumes.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

Every path and command in this task is relative to `DF` (`C:/Repositories/Personal/darkfoto`) unless it starts with a drive letter. darkfoto builds the framework from the checked-out source of `FW`, so `FW` must stay on `feat/editor-features` throughout. The framework already changed the menus and the options; this task is the consumer following it, so there is no failing-test step: the build in Step 5 is the first check.

- [ ] **Step 1: Check both repositories and cut the branch**

```bash
git -C C:/Repositories/Personal/darkraise-framework rev-parse --abbrev-ref HEAD
cd C:/Repositories/Personal/darkfoto
git status --short
git branch --no-merged main --list fix/codec-comment
git branch --list feat/editor-features
```

Expected: the first command prints `feat/editor-features`, and the other three print nothing.

If `git branch --no-merged main --list fix/codec-comment` prints `fix/codec-comment`, that branch is not merged into `main` yet. Stop and report "darkfoto's fix/codec-comment is not merged into main; the owner merges it before this task runs". Do not merge it, and do not cut the new branch from it. If any other line differs, stop and report it.

Then:

```bash
git checkout main
git checkout -b feat/editor-features
```

- [ ] **Step 2: Move the menu tests to the new structure**

In `tests/Darkfoto.App.Tests/Shell/MenuBarTests.cs`:

- Rename the test `TopLevelMenus_AreTheNineDocTwelveNames_InOrder` to `TopLevelMenus_AreTheEightNames_InOrder`, and in its body replace `["File", "Edit", "Image", "Layer", "Select", "Filter", "View", "Window", "Help"],` with `["File", "Edit", "Image", "Layer", "Select", "View", "Window", "Help"],`.
- Delete the whole test `FilterMenu_FirstRow_IsPresentButUnbound` (its `[Fact]` line, the six lines of the method, and the empty line below it).

In `tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs`, replace the whole test `DistortAndPerspective_SitAboveTheRotateRowsInLayerTransform` (from its `[Fact]` line to its closing brace) with:

```csharp
    [Fact]
    public async Task DistortAndPerspective_FollowFreeTransformInEdit()
    {
        using var window = new Window();
        await using var shell = ShellComposition.Create();
        var built = BuildShellWithOneRow(
            window,
            shell,
            MaskTestRow(hasMask: false, isRaster: true)
        );

        var edit = built.Menu.Items.Single(i => i.Text == "Edit");
        var texts = edit.Children.Select(c => c.Text).ToList();
        int free = texts.IndexOf("Free Transform");
        Assert.True(free >= 0);
        Assert.Equal("Distort", texts[free + 1]);
        Assert.Equal("Perspective", texts[free + 2]);
        Assert.True(edit.Children.Single(c => c.Text == "Distort").IsEnabled);

        var transform = built
            .Menu.Items.Single(i => i.Text == "Layer")
            .Children.Single(c => c.Text == "Transform");
        Assert.DoesNotContain(transform.Children, c => c.Text is "Distort" or "Perspective");
    }
```

- [ ] **Step 3: Ask for every feature and pass the features to the menus**

In `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`, replace

```csharp
            new EditorSessionOptions
            {
                Clipboard = shell.Clipboard,
                DevelopPresets = shell.DevelopPresets,
            }
```

with

```csharp
            new EditorSessionOptions
            {
                Clipboard = shell.Clipboard,
                DevelopPresets = shell.DevelopPresets,
                Features = EditorFeatures.All,
            }
```

In `src/Darkfoto.App/Shell/MenuBarBuilder.cs`:

- In the class summary, replace `Edit, Image, Layer, Select, Filter and View are` with `Edit, Image, Layer, Select and View are`.
- Replace

```csharp
            new EditorMenuSource(
                dispatcher,
                context.ShortcutText,
                context.IsChecked,
                context.CommandLabel
            )
```

with

```csharp
            new EditorMenuSource(
                dispatcher,
                context.ShortcutText,
                EditorFeatures.All,
                context.IsChecked,
                context.CommandLabel
            )
```

- [ ] **Step 4: Say where Distort and Perspective are now**

- In `tests/Darkfoto.GuiVerify/Checks/DistortPerspectiveCheck.cs`, replace each of the three occurrences of `Layer ▸ Transform ▸ ` (two in the class summary, one in a comment inside the check) with `Edit ▸ `. The check invokes the commands by id, so nothing else in it changes.
- In `docs/shortcuts.md`, replace ``**`Layer ▸ Transform ▸ Distort`**`` with ``**`Edit ▸ Distort`**`` and ``**`Layer ▸ Transform ▸ Perspective`**`` with ``**`Edit ▸ Perspective`**``.
- In `docs/design/08-transforms-geometry.md`, replace `` `Layer ▸ Transform ▸ Distort`/`Perspective` `` with `` `Edit ▸ Distort`/`Perspective` ``.

Run: `grep -rn "Layer ▸ Transform ▸ Distort\|Layer ▸ Transform ▸ Perspective" src tests docs/shortcuts.md docs/design`
Expected: no output.

- [ ] **Step 5: Format and build**

Run: `csharpier format src/Darkfoto.App/Shell/ShellWindowBuilder.cs src/Darkfoto.App/Shell/MenuBarBuilder.cs tests/Darkfoto.App.Tests/Shell/MenuBarTests.cs tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs tests/Darkfoto.GuiVerify/Checks/DistortPerspectiveCheck.cs` (from `DF`, so darkfoto's own `.csharpierrc.json` applies).

Run this as a background task (the build can outlast a foreground command's ten-minute limit) and wait for its completion notification:

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'
echo "build filter done"
dotnet build-server shutdown
```

Expected: no error line is printed above the line `build filter done` (the pipeline shows errors only; darkfoto's existing warnings are not this task's). An error that names a member this plan removed or changed (`ShowDevelop`, `ShowsDevelop`, `EditorMenuSource`, `FakeEditorSettingsStore`, `includeDevelop`) in a darkfoto file this task does not list is a reader the plan missed: stop and report the file, the line and the error; do not guess at a fix.

- [ ] **Step 6: Run the App suite, one namespace per process**

Save this file as `C:/Users/Darkraise/AppData/Local/Temp/editor-features/app-sequence.sh` with your file-writing tool (not a shell heredoc). It is a scratch file and is never committed.

```bash
#!/usr/bin/env bash
# The App suite one namespace per process, free memory checked first.
cd C:/Repositories/Personal/darkfoto
EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
  free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
  if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
  echo "== $ns (free $free GB)"
  timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
done
```

Run `bash C:/Users/Darkraise/AppData/Local/Temp/editor-features/app-sequence.sh` as a background task and wait for its completion notification; never a sleep loop.

Expected: `failed: 0` for every one of the fourteen namespaces, and no `STOP:` line. Two flakes are known and are not caused by this plan: `Darkfoto.App.Tests.Desktop` inside the sequence when Windows refuses the foreground, and `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load. Rerun either alone (`"$EXE" --filter-namespace Darkfoto.App.Tests.Desktop`, or `--filter-class` with the class's full name); only a failure that repeats alone is a finding. Any other failed test: stop and report its name and message.

Then confirm nothing this task started is still running:

```bash
pwsh -NoProfile -Command "Get-Process Darkfoto.App.Tests -ErrorAction SilentlyContinue | Select-Object Id, StartTime"
```

Expected: no output.

- [ ] **Step 7: Run darkfoto's format gate**

Run as a background task, and wait for its completion notification: `cd C:/Repositories/Personal/darkfoto && timeout 1800 pwsh -NoProfile -File build/verify-format.ps1; echo "verify-format exit $?"`
Expected: the last line is `verify-format exit 0`.

- [ ] **Step 8: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
git add src/Darkfoto.App/Shell/ShellWindowBuilder.cs src/Darkfoto.App/Shell/MenuBarBuilder.cs tests/Darkfoto.App.Tests/Shell/MenuBarTests.cs tests/Darkfoto.App.Tests/Shell/ShellWindowBuilderTests.cs tests/Darkfoto.GuiVerify/Checks/DistortPerspectiveCheck.cs docs/shortcuts.md docs/design/08-transforms-geometry.md
git commit -m "feat(app): follow the editor's feature flags"
git status --short
```

Expected: `git status --short` prints nothing. The branch stays local: no push and no merge.

### Task 13: Capture settle option

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/CaptureHarness.cs`
- Modify: `tools/capture.sh`

**Interfaces:**
- Consumes: nothing.
- Produces: the environment variable `DRUI_CAPTURE_SETTLE_MS` and `tools/capture.sh --settle <ms>` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

The capture harness has no test project; this task is checked by running the script. From here on the plan works in `FW` again.

- [ ] **Step 1: Read the settle time from the environment**

In `samples/Darkraise.Win32UIDemo/CaptureHarness.cs`:

- Add this field directly below `private readonly Radius? _radius;`:

```csharp

    // How long a page gets between navigation and its capture. A page that starts an engine and opens a
    // document needs more than the default, which only covers the 150 ms page transition.
    private readonly int _settleMs;
```

- In the constructor, add this statement as the last statement, directly below the line that assigns `_radius`:

```csharp
        _settleMs =
            int.TryParse(Environment.GetEnvironmentVariable("DRUI_CAPTURE_SETTLE_MS"), out int settle) && settle > 0
                ? settle
                : 240;
```

- In `RunCell`, replace

```csharp
        ScheduleAfter(
            240,
```

with

```csharp
        ScheduleAfter(
            _settleMs,
```

- [ ] **Step 2: Give the script the option**

In `tools/capture.sh`:

- Replace line 10

```bash
# Options: --preset default|glass|scifi[,..]  --mode dark|light[,..]  --radius <Radius>  --out DIR
```

with (still one line, so `-h`, which prints lines 2 to 11, keeps showing it)

```bash
# Options: --preset default|glass|scifi[,..]  --mode dark|light[,..]  --radius <Radius>  --out DIR  --settle <ms>
```

- Replace `PRESETS="default"; MODES="dark"; RADIUS=""; OUT=""; NOBUILD=""; PAGES=(); ALL=""` with `PRESETS="default"; MODES="dark"; RADIUS=""; OUT=""; NOBUILD=""; PAGES=(); ALL=""; SETTLE=""`.
- Add this line to the `case`, directly below the `--out) OUT="$2"; shift 2 ;;` line:

```bash
    --settle) SETTLE="$2"; shift 2 ;;
```

- Replace `DRUI_CAPTURE_PAGES="$PAGE_CSV" DRUI_RADIUS="$RADIUS" \` with `DRUI_CAPTURE_PAGES="$PAGE_CSV" DRUI_RADIUS="$RADIUS" DRUI_CAPTURE_SETTLE_MS="$SETTLE" \`.

- [ ] **Step 3: Check the option reaches the harness**

Run, with a tool timeout of 600,000 ms (the first capture builds the demo):

```bash
tools/app.sh demo stop
csharpier format samples/Darkraise.Win32UIDemo/CaptureHarness.cs
tools/capture.sh -h
tools/capture.sh Zoom
s=$SECONDS; tools/capture.sh --no-build Zoom >/dev/null; a=$((SECONDS - s))
s=$SECONDS; tools/capture.sh --no-build --settle 5000 Zoom >/dev/null; b=$((SECONDS - s))
echo "default ${a}s, settle ${b}s"
```

Expected: `tools/capture.sh -h` prints the script's header comment, whose `# Options:` line ends in `--settle <ms>`; `tools/capture.sh Zoom` prints `captured 1 page(s):` and one PNG path; and the last line shows the second time at least 4 seconds above the first (the default settle is 240 ms). If `tools/capture.sh Zoom` prints `demo build failed`, the lines the script printed above it are the end of the build log: fix the edit in Step 1 that they name, and run the block again.

- [ ] **Step 4: Commit**

```bash
git add samples/Darkraise.Win32UIDemo/CaptureHarness.cs tools/capture.sh
git commit -m "feat(demo): add a capture settle option"
```

### Task 14: Demo pages and captures

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`
- Modify: `samples/Darkraise.Win32UIDemo/ComponentDemos.cs`
- Create: `samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs`

**Interfaces:**
- Consumes: `EditorFeatures`, `EditorSessionOptions.Features`, `EditorHost.ForWindow`, `ClipboardService.Create`, `InMemoryEditorSettingsStore`, `tools/capture.sh --settle <ms>` (Contracts); `EditorMenus.Build` returning only menus that have a row (Task 8).
- Produces: the demo page labels `Image Editor: Baseline`, `Image Editor: Subset`, `Image Editor: Everything` (Contracts).

**Items:** 2

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

The demo has no test project. This task is checked by building the demo, capturing the three pages in dark and light, and opening the six pictures (Steps 5 and 6). The demo sees only the editor's public surface.

- [ ] **Step 1: Reference the editor and register the pages**

In `samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`, add this line directly below `<ProjectReference Include="..\..\src\Darkraise.Win32UI\Darkraise.Win32UI.csproj" />`:

```xml
    <ProjectReference Include="..\..\src\Darkraise.Imaging.Editor\Darkraise.Imaging.Editor.csproj" />
```

In `samples/Darkraise.Win32UIDemo/ComponentDemos.cs`, in the `All` list, add this line directly below `.. ZoomDemos.Entries(),`:

```csharp
        .. InCategory("Imaging", ImageEditorDemos.Entries()),
```

- [ ] **Step 2: Write the pages**

Create `samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs`:

```csharp
namespace Darkraise.Win32UIDemo.Demos;

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// The embedded image editor at three feature sets. Each page builds a real session over one shared engine, so
/// the rail, the panel column, the rulers and the menus on screen are the ones a host with those flags gets.
/// </summary>
internal static class ImageEditorDemos
{
    private const string ProcessName = "darkraise-win32ui-demo";

    private static readonly string[] GroupNames =
    [
        "Layers",
        "Painting",
        "Selections",
        "Retouching",
        "Transform",
        "GuidesAndGrid",
    ];

    // Group membership and what a flag carries are written out. Neither can be read back with HasFlag: the
    // Selections union holds the Brush bit, which QuickMask carries, and Brush is not a selection flag.
    private static readonly FlagRow[] Rows =
    [
        new("LayersPanel", EditorFeatures.LayersPanel, "Layers"),
        new("LayerMasks", EditorFeatures.LayerMasks, "Layers", EditorFeatures.LayersPanel),
        new("LayerGroups", EditorFeatures.LayerGroups, "Layers", EditorFeatures.LayersPanel),
        new("LayerMerging", EditorFeatures.LayerMerging, "Layers", EditorFeatures.LayersPanel),
        new("LayerClipping", EditorFeatures.LayerClipping, "Layers", EditorFeatures.LayersPanel),
        new("LayerTransform", EditorFeatures.LayerTransform, "Layers", EditorFeatures.LayersPanel),
        new("Brush", EditorFeatures.Brush, "Painting"),
        new("Pencil", EditorFeatures.Pencil, "Painting"),
        new("Eraser", EditorFeatures.Eraser, "Painting"),
        new("PaintBucket", EditorFeatures.PaintBucket, "Painting"),
        new("Gradient", EditorFeatures.Gradient, "Painting"),
        new("Eyedropper", EditorFeatures.Eyedropper, "Painting"),
        new("Fill", EditorFeatures.Fill, "Painting"),
        new("ColorPanel", EditorFeatures.ColorPanel, "Painting"),
        new("Marquee", EditorFeatures.Marquee, "Selections"),
        new("Lasso", EditorFeatures.Lasso, "Selections"),
        new("MagicWand", EditorFeatures.MagicWand, "Selections"),
        new("QuickMask", EditorFeatures.QuickMask, "Selections", EditorFeatures.Brush),
        new("CloneStamp", EditorFeatures.CloneStamp, "Retouching"),
        new("SpotHealing", EditorFeatures.SpotHealing, "Retouching"),
        new("HealingBrush", EditorFeatures.HealingBrush, "Retouching"),
        new("ContentAwareFill", EditorFeatures.ContentAwareFill, "Retouching", EditorFeatures.Fill),
        new("Text", EditorFeatures.Text),
        new("Shapes", EditorFeatures.Shapes),
        new("FreeTransform", EditorFeatures.FreeTransform, "Transform"),
        new("DistortPerspective", EditorFeatures.DistortPerspective, "Transform"),
        new("HistoryPanel", EditorFeatures.HistoryPanel),
        new("Rulers", EditorFeatures.Rulers, "GuidesAndGrid"),
        new("Guides", EditorFeatures.Guides, "GuidesAndGrid", EditorFeatures.Rulers),
        new("Grid", EditorFeatures.Grid, "GuidesAndGrid"),
        new("AdjustmentLayers", EditorFeatures.AdjustmentLayers, null, EditorFeatures.LayersPanel),
        new("Develop", EditorFeatures.Develop),
        new("Preferences", EditorFeatures.Preferences),
    ];

    private static EngineRuntime? _engine;
    private static EngineDocumentOpenPort? _openPort;
    private static string? _samplePath;

    public static IEnumerable<Entry> Entries()
    {
        yield return Editor(
            "Image Editor: Baseline",
            "EditorFeatures.None: the canvas with the Move, Crop, Hand and Zoom tools, undo, the clipboard, the Image "
                + "menu's size, rotate and flip commands, and zoom. Tick a flag to rebuild the session with it.",
            EditorFeatures.None,
            "EditorFeatures.None"
        );
        yield return Editor(
            "Image Editor: Subset",
            "A host that asks for a few single flags: layers, three painting tools with the Color panel, the marquee "
                + "and the History panel. The rail, the panel column and the menus hold only what those flags own.",
            EditorFeatures.LayersPanel
                | EditorFeatures.Brush
                | EditorFeatures.Eraser
                | EditorFeatures.Eyedropper
                | EditorFeatures.ColorPanel
                | EditorFeatures.Marquee
                | EditorFeatures.HistoryPanel,
            "EditorFeatures.LayersPanel | EditorFeatures.Brush\n"
                + "            | EditorFeatures.Eraser | EditorFeatures.Eyedropper\n"
                + "            | EditorFeatures.ColorPanel | EditorFeatures.Marquee\n"
                + "            | EditorFeatures.HistoryPanel"
        );
        yield return Editor(
            "Image Editor: Everything",
            "EditorFeatures.All: every tool, panel and capability, which is what a full image editor asks for.",
            EditorFeatures.All,
            "EditorFeatures.All"
        );
    }

    private static Entry Editor(string name, string description, EditorFeatures initial, string featuresCode) =>
        new(
            name,
            IconKind.Brush,
            () =>
                Page(
                    name,
                    description,
                    Section(
                        "Session",
                        HostCode(featuresCode, initial.HasFlag(EditorFeatures.Develop)),
                        new EditorFrame(initial)
                    )
                )
        );

    private static string HostCode(string features, bool develop) =>
        "ImagingProcess.Configure(\"myapp\");\n"
        + "var engine = EngineRuntime.Create(new EngineOptions().UseWindowsImaging());\n"
        + "var session = ImageEditorSession.Create(\n"
        + "    engine,\n"
        + "    EditorHost.ForWindow(window, new InMemoryEditorSettingsStore()),\n"
        + "    new EditorSessionOptions\n"
        + "    {\n"
        + "        Clipboard = ClipboardService.Create(engine, () => window.Handle),\n"
        + (develop ? "        DevelopPresets = new DevelopPresetStore(presetFolder),\n" : "")
        + "        Features = "
        + features
        + ",\n"
        + "    }\n"
        + ");\n"
        + "var documents = new DocumentRegistry();\n"
        + "var workspace = new ImageEditorWorkspace(session, documents);\n"
        + "window.Add(workspace.CreateView());\n"
        + "documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;\n"
        + "window.PreviewKeyDown += workspace.TryHandleKey;";

    // Created on the first visit to an editor page and kept until the demo exits: its workers are background
    // threads and, with recovery off, it has nothing to flush.
    private static EngineRuntime Engine()
    {
        if (_engine is not null)
            return _engine;
        ImagingProcess.Configure(ProcessName);
        _engine = EngineRuntime.Create(
            new EngineOptions { Recovery = new RecoveryOptions { Enabled = false } }.UseWindowsImaging()
        );
        return _engine;
    }

    private static EngineDocumentOpenPort OpenPort() =>
        _openPort ??= new EngineDocumentOpenPort(Engine(), MessageLoop.BeginInvoke);

    private static string ScratchFolder() => Path.Combine(Path.GetTempPath(), ProcessName);

    // The repository keeps no image assets, so the sample picture is written once per run: a 24-bit bottom-up
    // BMP, a gradient with a disc on it.
    private static string SamplePath()
    {
        if (_samplePath is not null)
            return _samplePath;

        const int Width = 640;
        const int Height = 420;
        const int Header = 54;
        int stride = (Width * 3 + 3) / 4 * 4;
        byte[] file = new byte[Header + stride * Height];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), Header);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), Width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(22), Height);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(34), stride * Height);
        for (int y = 0; y < Height; y++)
        {
            int row = Header + (Height - 1 - y) * stride;
            for (int x = 0; x < Width; x++)
            {
                int dx = x - 440;
                int dy = y - 150;
                bool disc = dx * dx + dy * dy < 90 * 90;
                int p = row + x * 3;
                file[p] = (byte)(disc ? 60 : 96 + 128 * y / Height);
                file[p + 1] = (byte)(disc ? 200 : 64 + 128 * x / Width);
                file[p + 2] = (byte)(disc ? 250 : 200 - 120 * x / Width);
            }
        }

        Directory.CreateDirectory(ScratchFolder());
        string path = Path.Combine(ScratchFolder(), "sample.bmp");
        File.WriteAllBytes(path, file);
        _samplePath = path;
        return path;
    }

    private sealed record FlagRow(
        string Name,
        EditorFeatures Value,
        string? Group = null,
        EditorFeatures Carries = EditorFeatures.None
    );

    /// <summary>
    /// One page's editor: the flag checkboxes, the editor's menus and its view. Changing a checkbox disposes the
    /// workspace and session and builds new ones with the chosen flags; leaving the page disposes them.
    /// </summary>
    private sealed class EditorFrame : LPC.StackPanel
    {
        private const int ViewHeight = 560;

        private readonly InMemoryEditorSettingsStore _settings = new();
        private readonly HashSet<EditorFeatures> _selected = [];
        private readonly List<(CheckBox Box, Func<bool> IsOn)> _boxes = [];
        private Running? _running;
        private int _generation;
        private bool _syncing;

        public EditorFrame(EditorFeatures initial)
        {
            Gap = LPC.StackGap.Sm;
            foreach (var row in Rows)
                if (initial.HasFlag(row.Value))
                    _selected.Add(row.Value);

            var groups = new LPC.WrapPanel { HSpacing = 16, VSpacing = 4 };
            foreach (string group in GroupNames)
                groups.Add(
                    Box(
                        group + " (group)",
                        () => Rows.Where(r => r.Group == group).All(r => _selected.Contains(r.Value)),
                        on =>
                        {
                            foreach (var row in Rows.Where(r => r.Group == group))
                                Set(row, on);
                        }
                    )
                );
            var flags = new LPC.WrapPanel { HSpacing = 16, VSpacing = 4 };
            foreach (var row in Rows)
                flags.Add(Box(row.Name, () => _selected.Contains(row.Value), on => Set(row, on)));

            Add(groups);
            Add(flags);
            SyncBoxes();
            Start();
        }

        private CheckBox Box(string text, Func<bool> isOn, Action<bool> set)
        {
            var box = new CheckBox { Text = text };
            box.CheckedChanged += on =>
            {
                if (_syncing)
                    return;
                set(on);
                SyncBoxes();
                Restart();
            };
            _boxes.Add((box, isOn));
            return box;
        }

        // Turning a flag on turns on what it carries; turning one off turns off every flag that carries it,
        // because their values hold its bit and would bring it straight back.
        private void Set(FlagRow row, bool on)
        {
            if (on)
            {
                _selected.Add(row.Value);
                if (row.Carries != EditorFeatures.None)
                    _selected.Add(row.Carries);
                return;
            }

            _selected.Remove(row.Value);
            foreach (var other in Rows)
                if (other.Carries == row.Value)
                    _selected.Remove(other.Value);
        }

        private void SyncBoxes()
        {
            _syncing = true;
            foreach (var (box, isOn) in _boxes)
                box.IsChecked = isOn();
            _syncing = false;
        }

        private void Start()
        {
            var window = Window.MainWindow ?? throw new InvalidOperationException("The demo has no main window.");
            var features = _selected.Aggregate(EditorFeatures.None, (all, flag) => all | flag);
            var engine = Engine();
            var session = ImageEditorSession.Create(
                engine,
                EditorHost.ForWindow(window, _settings),
                new EditorSessionOptions
                {
                    Clipboard = ClipboardService.Create(engine, () => window.Handle),
                    DevelopPresets = features.HasFlag(EditorFeatures.Develop)
                        ? new DevelopPresetStore(Path.Combine(ScratchFolder(), "Presets", "Develop"))
                        : null,
                    Features = features,
                }
            );
            var documents = new DocumentRegistry();
            var workspace = new ImageEditorWorkspace(session, documents);

            string? ShortcutText(CommandId command)
            {
                foreach (var shortcut in workspace.Shortcuts.Effective)
                    if (shortcut.Binding.Command == command)
                        return KeyChordText.Format(shortcut.Binding.Chord);
                return null;
            }

            // Menu.Items raises no change notice, so each session gets a menu of its own, refreshed in place.
            var menu = new Menu();
            foreach (var row in EditorMenus.Build(workspace, ShortcutText))
                menu.Items.Add(EditorMenus.Project(row, workspace.Commands));
            var view = workspace.CreateView();
            view.Height = ViewHeight;
            Add(menu);
            Add(view);

            EventHandler activeChanged = (_, _) => workspace.ActiveDocument = documents.Active;
            EventHandler availabilityChanged = (_, _) =>
            {
                EditorMenus.Refresh(EditorMenus.Build(workspace, ShortcutText), menu.Items, workspace.Commands);
                menu.Invalidate();
            };
            Func<KeyChord, bool> keyHook = workspace.TryHandleKey;
            documents.ActiveChanged += activeChanged;
            workspace.AvailabilityChanged += availabilityChanged;
            window.PreviewKeyDown += keyHook;
            _running = new Running(
                window,
                session,
                documents,
                workspace,
                menu,
                view,
                keyHook,
                activeChanged,
                availabilityChanged
            );
            _ = OpenSampleAsync(++_generation, documents);
        }

        // The documents are closed last, with this frame's ActiveChanged handler already gone, so closing them
        // cannot hand a document to the disposed workspace.
        private void Stop()
        {
            _generation++;
            if (_running is not { } running)
                return;
            _running = null;
            running.Window.PreviewKeyDown -= running.KeyHook;
            running.Workspace.AvailabilityChanged -= running.AvailabilityChanged;
            running.Documents.ActiveChanged -= running.ActiveChanged;
            running.Workspace.Dispose();
            running.Session.Dispose();
            _ = CloseAllAsync(running.Documents);
        }

        private void Restart()
        {
            var previous = _running;
            Stop();
            if (previous is not null)
            {
                Remove(previous.Menu);
                Remove(previous.View);
            }
            Start();
        }

        // Started on the UI thread, whose synchronization context brings each continuation back to it. A session
        // replaced while the picture was opening is recognised by its generation and gets no document.
        private async Task OpenSampleAsync(int generation, DocumentRegistry documents)
        {
            try
            {
                var opened = await OpenPort().OpenAsync(SamplePath(), null, CancellationToken.None);
                if (generation != _generation)
                {
                    await opened.Surface.CloseAsync();
                    return;
                }
                documents.Add(new EditorDocument(opened.Surface, "Sample", post: MessageLoop.BeginInvoke));
                await opened.Surface.Edit.ExecuteAsync(new AddEmptyLayerCommand("Layer 1"));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (generation == _generation)
                    Add(
                        new Label
                        {
                            Text = $"The sample picture did not open: {ex.Message}",
                            TextColor = ThemeColor.Muted,
                            Wrap = true,
                        }
                    );
            }
        }

        private static async Task CloseAllAsync(DocumentRegistry documents)
        {
            foreach (var document in documents.Workspaces.ToArray())
                await documents.CloseAsync(document);
        }

        protected override void OnDisposing()
        {
            Stop();
            base.OnDisposing();
        }

        private sealed record Running(
            Window Window,
            ImageEditorSession Session,
            DocumentRegistry Documents,
            ImageEditorWorkspace Workspace,
            Menu Menu,
            Control View,
            Func<KeyChord, bool> KeyHook,
            EventHandler ActiveChanged,
            EventHandler AvailabilityChanged
        );
    }
}
```

- [ ] **Step 3: Build the demo**

Run, with a tool timeout of 600,000 ms:

```bash
tools/app.sh demo stop
csharpier format samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs samples/Darkraise.Win32UIDemo/ComponentDemos.cs
tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj
```

Expected: the build reports no error. If it reports `CS0104` (an ambiguous reference) for one name, qualify that one name with the namespace the message lists for the type this file means, and build again; change nothing else. Any other error: fix it only if it names a typo against the code above; otherwise stop and report the error text.

- [ ] **Step 4: Check the pages are registered**

Run: `grep -c "Image Editor: " samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs`
Expected: `3`.

- [ ] **Step 5: Capture the three pages in dark and light**

Run, with a tool timeout of 400,000 ms:

```bash
DRUI_ZOOM_LEVEL=-2 tools/capture.sh --no-build --settle 3000 --mode dark,light "Image Editor: Baseline" "Image Editor: Subset" "Image Editor: Everything"
```

`DRUI_ZOOM_LEVEL=-2` shrinks the page so the whole editor fits the demo's 1200 × 800 window; it is a level for this one run and is not saved.

Expected: `captured 6 page(s):` and six PNG paths, with no `capture errors:` line.

If it prints `no manifest written`, the demo ended before the walk finished, and the lines the script printed below that are the end of the run log. This run is also what checks the page's teardown on leaving it (each page is left for the next one). Stop and report the exception and its stack; do not wrap the teardown in a catch.

- [ ] **Step 6: Open the six pictures and check them**

Open each of the six PNGs with the file-reading tool and check it against this list. Dark and light must both pass.

- **Baseline:** no checkbox is ticked; the menu row reads Edit, Image, View; the tool rail has exactly four slots (Move, Crop, Hand, Zoom) and no Quick Mask button; there is no panel column on the right and no ruler; the canvas shows the gradient with the disc.
- **Subset:** seven flag checkboxes are ticked (LayersPanel, Brush, Eraser, Eyedropper, ColorPanel, Marquee, HistoryPanel) and no group checkbox; the menu row reads Edit, Image, Layer, Select, View, Panels; the rail has eight slots (the baseline four plus Marquee, Brush, Eraser and Eyedropper) and no Quick Mask button; the panel column shows Layers, History and Color, and Layers lists two layers; there is no ruler; the canvas shows the picture.
- **Everything:** every checkbox is ticked; the menu row reads Edit, Image, Layer, Select, View, Panels; the rail has fifteen slots and the Quick Mask button; the panel column shows Layers, History, Color, Properties and Adjustments; both rulers are drawn; the canvas shows the picture.

What to do when a picture differs:

- The bottom of the editor is cut off: run Step 5 again with `DRUI_ZOOM_LEVEL=-3` and check those pictures instead.
- The chrome is right and the canvas is empty: run Step 5 again with `--settle 6000`. If the canvas is still empty, stop and report it as a limit of `Window.CaptureClient` (the offscreen render does not show the canvas's frames), with the six paths. Do not change the list above.
- Anything else differs (a slot, a panel, a menu, a ruler): stop and report which page, which mode, and what is on the picture.

The capture builds each page once and leaves it; it does not tick a checkbox. Say in the task report that the rebuild on a checkbox change was not exercised.

- [ ] **Step 7: Commit**

```bash
git add samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj samples/Darkraise.Win32UIDemo/ComponentDemos.cs samples/Darkraise.Win32UIDemo/Demos/ImageEditorDemos.cs
git commit -m "feat(demo): add image editor pages"
```

### Task 15: README, changelog, register, final gates

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/README.md`
- Modify: `CHANGELOG.md`
- Modify: `docs/superpowers/registers/2026-10-13-editor-consumer-options.md`

**Interfaces:**
- Consumes: every name in Contracts, as documentation; the demo page labels (Contracts).
- Produces: nothing another task consumes.

**Items:** 2, 3

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Rewrite the top of the README**

In `src/Darkraise.Imaging.Editor/README.md`, replace everything above the line `## The open documents` (the title, the introduction, `## Namespaces`, `## A minimal host` and `## Several workspaces, Develop and menus`) with the text below. The line `## The open documents` and everything after it stay exactly as they are.

````markdown
# Darkraise.Imaging.Editor

An embeddable image editor over `Darkraise.Imaging`. A host creates an `ImageEditorSession`, shows an
`ImageEditorWorkspace` and asks for the features it wants: the canvas with the Move, Crop, Hand and Zoom tools is
always there, and every other tool, panel and capability is one `EditorFeatures` flag, off unless the host turns it
on. The package references only .NET, `Darkraise` and `Darkraise.Win32UI`, and grants internals only to
`Darkraise.Imaging.Editor.Testing` and its own tests. A host's tests reach the editor's internal seams through the
testing library's drivers.

## A minimal host

```csharp
ImagingProcess.Configure("myapp"); // recovery root, scratch files and test hooks follow this name
var engine = EngineRuntime.Create(new EngineOptions().UseWindowsImaging());
var session = ImageEditorSession.Create(
    engine,
    EditorHost.ForWindow(window, new InMemoryEditorSettingsStore()),
    new EditorSessionOptions
    {
        Clipboard = ClipboardService.Create(engine, () => window.Handle),
        Features = EditorFeatures.LayersPanel | EditorFeatures.Brush | EditorFeatures.Eraser | EditorFeatures.ColorPanel,
    }
);
var documents = new DocumentRegistry(); // this workspace's documents and the active one
var workspace = new ImageEditorWorkspace(session, documents);
window.Add(workspace.CreateView());
documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;
window.PreviewKeyDown += workspace.TryHandleKey; // the editor never hooks a window itself
```

The host owns the window, the document list and the document lifecycle (New, Open, Save, Close); the editor owns
the canvas, tools, panels and their commands. A session holds any number of workspaces; each takes its own
document list.

- **`EditorHost.ForWindow(window, settings)`** fills all nine members of `EditorHost` from a Win32UI window: errors
  and warnings open themed dialogs, Export As asks through the framework's save dialog, and layout, focus, the
  modal test and the UI-thread marshaller are the window's own. Replace any member with a `with` expression. A
  host that builds the record by hand must set every member: all nine are required.
- **`InMemoryEditorSettingsStore`** keeps the editor's settings for the life of the process. A host with a
  settings file implements `IEditorSettingsStore` over it.
- **`ClipboardService.Create(engine, ownerWindow)`** is Cut, Copy and Paste over the Windows clipboard. The public
  constructor takes a host's own transport.
- **`Features`** is fixed for the session's lifetime. A host that wants another set disposes the session and
  creates one.
- **`EngineOptions`** also takes the host's own codecs and the recovery switch (both below).

darkfoto's `ShellWindowBuilder` is the full host: it asks for `EditorFeatures.All`, docks the workspace's parts
individually instead of `CreateView()`, builds its menu from `EditorMenus.Build(workspace, shortcutText)`, registers
its own commands on `workspace.Commands`, and mirrors `workspace.Status` in its status bar. The Win32UI Demo's
three `Image Editor` pages show the baseline, a subset and everything, with a checkbox per flag.

## The baseline

A session whose `Features` is `EditorFeatures.None` has exactly this, and no flag removes any of it:

- **Canvas:** the canvas, pan and zoom by gesture, Space for the temporary pan.
- **Tools:** Move, Crop, Hand and Zoom, with their options strips and their rail chords (V, C, H, Z).
- **History:** Undo, Redo, Step Backward and the alternate Redo chord.
- **Clipboard:** Cut, Copy, Copy Merged and Paste, files included.
- **Image:** Image Size…, Canvas Size…, Reveal All, the four canvas rotations and the two canvas flips.
- **View:** Zoom In, Zoom Out, Fit on Screen, Actual Pixels.
- **Export:** `ImageEditorWorkspace.ShowExportDialogAsync`, which a host reaches from its own File menu.
- **Host commands:** every `CommandId` a host registers itself (File, Help and diagnostics ids) stays bindable.

## Features

`EditorSessionOptions.Features` is an `EditorFeatures` value: one flag per tool, panel and capability, and a flag
is on when `features.HasFlag(flag)`. What a disabled flag owns is not built: no tool controller, no command, no
panel, no menu row and no shortcut, so its key reaches the focused control and the host may bind it.

| Flag | Tools | Commands | Panel and other chrome |
|---|---|---|---|
| `LayersPanel` | | `NewLayer`, `DuplicateLayer`, `DeleteLayer`, `TogglePanelLayers` | Layers panel; the Layer menu |
| `LayerMasks` | | the seven `*LayerMask*` ids | Layer ▸ Layer Mask |
| `LayerGroups` | | `GroupLayers`, `UngroupLayers` | |
| `LayerMerging` | | `MergeDown`, `MergeVisible`, `Flatten`, `Rasterize` | |
| `LayerClipping` | | `ClipToBelow` | |
| `LayerTransform` | | the three `RotateLayer*` and two `FlipLayer*` ids | Layer ▸ Transform |
| `Brush`, `Pencil`, `Eraser` | the tool of that name | | |
| `PaintBucket`, `Gradient` | the tool of that name | | Gradient brings the gradient editor dialog |
| `Eyedropper` | Eyedropper | | |
| `Fill` | | `Fill` | the Fill dialog |
| `ColorPanel` | | `TogglePanelColor` | Color panel |
| `Marquee` | rectangular and elliptical marquee | | |
| `Lasso` | lasso and polygonal lasso | | |
| `MagicWand` | magic wand | | |
| `QuickMask` | | `ToolQuickMask` | the rail's Quick Mask button |
| `CloneStamp` | clone stamp | | |
| `SpotHealing` | spot healing brush | | |
| `HealingBrush` | healing brush | | |
| `ContentAwareFill` | | | the Fill dialog's content-aware choice |
| `Text` | type | | the font catalogue |
| `Shapes` | shapes | | |
| `FreeTransform` | | `FreeTransform` | |
| `DistortPerspective` | | `Distort`, `Perspective` | |
| `HistoryPanel` | | `TogglePanelHistory` | History panel |
| `Rulers` | | `ToggleRulers` | both rulers |
| `Guides` | | `ToggleGuides` | the guide overlay, guide drags, snapping to guides |
| `Grid` | | `ToggleGrid` | the grid, snapping to the grid |
| `AdjustmentLayers` | | the nine `NewAdjustment*` ids, `TogglePanelProperties`, `TogglePanelAdjustments` | Adjustments and Properties panels |
| `Develop` | | the six Develop ids | Develop panel, the Layers and Develop view switch |
| `Preferences` | | (the host registers `Preferences`) | Edit ▸ Preferences… and its chord |

A flag that needs another carries its bit, so asking for it turns the other on and no combination is invalid:

| Flag | Carries | Because |
|---|---|---|
| `LayerMasks`, `LayerGroups`, `LayerMerging`, `LayerClipping`, `LayerTransform`, `AdjustmentLayers` | `LayersPanel` | Each acts on rows a person selects in the Layers panel. |
| `QuickMask` | `Brush` | Quick Mask is painted. |
| `ContentAwareFill` | `Fill` | It is an option of the Fill dialog. |
| `Guides` | `Rulers` | A guide is pulled out of a ruler. |

Removing a flag another one carries turns that one off too: `EditorFeatures.All & ~EditorFeatures.LayersPanel`
leaves the six flags that carry it off.

Some pieces belong to several flags and have none of their own. "Any selection flag" means any of `Marquee`,
`Lasso`, `MagicWand` and `QuickMask`:

| Piece | Present with |
|---|---|
| `SelectAll`, `Deselect`, `ReselectLast`, `InvertSelection`, `ToggleExtras`, Image ▸ Crop, the Select menu | any selection flag |
| Layer Mask ▸ From Selection | `LayerMasks` and any selection flag |
| `SwapColors`, `ResetColors` | any flag of `Painting` |
| `BrushSmaller`, `BrushLarger` | any of `Brush`, `Pencil`, `Eraser`, `CloneStamp`, `HealingBrush`, `SpotHealing` |
| the panel column | any enabled panel |

The group names are unions: `Layers`, `Painting`, `Selections`, `Retouching`, `Transform`, `GuidesAndGrid` and
`All`.

- **Develop** needs `EditorSessionOptions.DevelopPresets`; `ImageEditorSession.Create` refuses the flag without
  it. Without the flag, a camera raw file pasted onto the canvas reports
  `ImageEditorWorkspace.DevelopHiddenRawMessage`, and a host's own Open still meets `NeedsDevelopException` for a
  raw file and reports it.
- **Layers without the Layers panel.** A document has layers whether or not the panel is shown. Without
  `LayersPanel` the target is the top layer on open and the newest layer after a paste, and the Move tool always
  picks the topmost layer under the press.
- **Chrome.** `Canvas`, `Rail`, `Options`, `Panels`, `RulerTop` and `RulerLeft` exist for every feature set, so
  docking code never branches on features; a part with nothing to show is invisible and takes no space.
  `workspace.QuickMask` throws without `EditorFeatures.QuickMask`.
- **Settings.** Nothing new is saved. A disabled ruler, guide or grid flag reads as off whatever the settings
  hold, and a saved shortcut for a disabled command stays in the settings untouched.

## Menus

`EditorMenus.Build(workspace, shortcutText)` returns the menus as `EditorMenuItem` trees: only the rows the
features enable, and only the menus and submenus that keep a row. `EditorMenus.Project` makes the `Menu` controls
and `EditorMenus.Refresh` re-reads enabled state, checks and the Layer Mask labels on every `AvailabilityChanged`.

| Menu | Rows (flag in brackets; none means baseline) |
|---|---|
| Edit | Undo, Redo · Cut, Copy, Copy Merged, Paste · Fill… [`Fill`] · Free Transform [`FreeTransform`], Distort, Perspective [`DistortPerspective`] · Preferences… [`Preferences`] |
| Image | Image Size…, Canvas Size…, Crop [any selection flag], Develop, Edit in Editor [`Develop`], Reveal All · the four rotations · the two flips |
| Layer [`LayersPanel`] | New Layer, New Adjustment Layer ▸ [`AdjustmentLayers`], Duplicate Layer, Delete Layer · Clip to Layer Below [`LayerClipping`] · Transform ▸ [`LayerTransform`] · Layer Mask ▸ [`LayerMasks`] · Group Layers, Ungroup Layers [`LayerGroups`], Merge Down, Merge Visible, Flatten Image, Rasterize Layer [`LayerMerging`] |
| Select [any selection flag] | All, Deselect, Reselect, Inverse · Edit in Quick Mask Mode [`QuickMask`] |
| View | Zoom In, Zoom Out, Fit on Screen, Actual Pixels · Extras [any selection flag], Rulers [`Rulers`], Guides [`Guides`], Grid [`Grid`] |
| Panels (`EditorMenus.PanelsMenuText`) | Layers [`LayersPanel`], History [`HistoryPanel`], Color [`ColorPanel`], Properties, Adjustments [`AdjustmentLayers`] |

A baseline session gets Edit, Image and View. Edit ▸ Preferences… is built with the `Preferences` flag and is
enabled once the host registers `CommandId.Preferences` on the workspace; without the flag that registration is
ignored. A host finds a menu by its text, not by its position: a menu with no row is not returned.

## Upgrading a host that used ShowDevelop

Features are opt-in, which breaks a host written against the earlier options:

- `EditorSessionOptions.ShowDevelop`, `ImageEditorSession.ShowDevelop` and `ImageEditorWorkspace.ShowsDevelop` are
  gone. A host that showed everything sets `Features = EditorFeatures.All`; a host that set `ShowDevelop = false`
  lists the flags it wants, or uses `EditorFeatures.All & ~EditorFeatures.Develop` to keep what it had.
- `EditorMenuSource` takes the features as its third argument.
- The menus no longer hold Filter, Select ▸ Save Selection… or Select ▸ Load Selection…, and Distort and
  Perspective are in Edit after Free Transform, not in Layer ▸ Transform.
- `FakeEditorSettingsStore` (testing library) is `InMemoryEditorSettingsStore` (editor).

## Namespaces

| Namespace | Was | Holds |
|---|---|---|
| `Darkraise.Imaging.Editor` | `Darkfoto.Editor` | `ImageEditorSession`, `ImageEditorWorkspace`, `EditorHost`, `EditorSessionOptions`, `EditorFeatures`, `IEditorDocuments`, `IEditorSettingsStore` and `EditorSettings`, `EditorStatus`, `OperationTracker`, `ClipboardService`, the command registrars, free transform, inpainting, the rail, options bar and panel region |
| `Darkraise.Imaging.Editor.Canvas` | `Darkfoto.Editor.Canvas` | `EditorDocument` (was `DocumentWorkspace`), `CanvasControl`, rulers, guides, the zoom ladder |
| `Darkraise.Imaging.Editor.Controls` | `Darkfoto.Editor.Controls` | `ValueField`, `ValueFormat`, `CanvasFocus` |
| `Darkraise.Imaging.Editor.Develop` | `Darkfoto.Editor.Develop` | develop crop |
| `Darkraise.Imaging.Editor.Dialogs` | `Darkfoto.Editor.Dialogs` | the editing dialogs and `FormLayout` |
| `Darkraise.Imaging.Editor.Input` | `Darkfoto.Editor.Input` | `CommandId`, `CommandDispatcher`, `ShortcutTable`, `ShortcutResolver`, `ShortcutManager`, `KeyChordText` |
| `Darkraise.Imaging.Editor.Mvvm` | `Darkfoto.Editor.Mvvm` | `ObservableObject` |
| `Darkraise.Imaging.Editor.Panels` | `Darkfoto.Editor.Panels` | the panels and their view-models |
| `Darkraise.Imaging.Editor.Ports` | `Darkfoto.Editor.Ports` | `IDocumentSurface`, its sub-ports and their engine adapters |
| `Darkraise.Imaging.Editor.Tools` | `Darkfoto.Editor.Tools` | tool controllers, `ToolManager`, tool option view-models |

## Several workspaces

`new ImageEditorWorkspace(session, documents)` takes the documents that workspace shows; a tab-per-document host
passes a one-document list per tab. Each workspace owns its dispatcher (`workspace.Commands`), shortcuts, status
(`workspace.Status`), unavailable-command report and Export As (`workspace.ShowExportDialogAsync`); the host routes
keys and menus to the active tab's workspace. The session keeps what is application-wide: the features, the
selected tool, the tool options and selection mode (`session.ToolSelection`, loaded once when the session is
created and saved when it is disposed), the colours, the clipboard and the operation tracker.

````

The replacement ends with one empty line above `## The open documents`.

- [ ] **Step 2: Record the change in the changelog**

In `CHANGELOG.md`, in the `## [Unreleased]` section:

- Under `### Added`, replace the bullet

```markdown
- `Darkraise.Imaging.Editor`: `EditorSessionOptions.ShowDevelop` (default true) with optional `DevelopPresets`,
  and `ImageEditorWorkspace.ShowsDevelop`.
```

with

```markdown
- `Darkraise.Imaging.Editor`: `EditorFeatures`, one flag per tool, panel and capability with group unions, set
  through `EditorSessionOptions.Features` (default `None`) and read back from `ImageEditorSession.Features` and
  `ImageEditorWorkspace.Features`. A session with no flag has the canvas, the Move, Crop, Hand and Zoom tools, undo,
  the clipboard, the Image menu's size, rotate and flip commands, zoom and export. What a disabled flag owns is not
  built, and the tool rail, panel column, rulers, menus and shortcuts follow. `DevelopPresets` is required only
  with `EditorFeatures.Develop`.
- `Darkraise.Imaging.Editor`: `EditorHost.ForWindow`, `ClipboardService.Create` and `InMemoryEditorSettingsStore`,
  which together make a minimal host a dozen lines.
- Win32UI Demo: three `Image Editor` pages (baseline, a subset, everything) with a checkbox per flag, and
  `tools/capture.sh --settle <ms>` for a page that needs longer than 240 ms before it is captured.
```

- Under `### Changed`, add this bullet as the first bullet, directly above the bullet that starts `- Dialog Enter and Escape routing.`:

```markdown
- **Breaking:** `Darkraise.Imaging.Editor` features are opt-in. `EditorSessionOptions.ShowDevelop`,
  `ImageEditorSession.ShowDevelop` and `ImageEditorWorkspace.ShowsDevelop` are gone: a host that showed everything
  sets `Features = EditorFeatures.All`, and one that set `ShowDevelop = false` lists the flags it wants.
  `EditorMenuSource` takes the features as its third argument. `EditorMenus.Build` returns only the menus and rows
  the features enable, no Filter menu and no Save Selection… or Load Selection… row, and lists Distort and
  Perspective in Edit after Free Transform. `PanelRegionView.Build` takes the features.
  `ImageEditorWorkspace.QuickMask` throws without `EditorFeatures.QuickMask`. A workspace's `CommandDispatcher`
  ignores a registration its features disable, so a host's `CommandId.Preferences` needs
  `EditorFeatures.Preferences`. `FakeEditorSettingsStore` is `InMemoryEditorSettingsStore`, in the editor.
```

- [ ] **Step 3: Check the README's shape**

Run: `grep -n "^## " src/Darkraise.Imaging.Editor/README.md`
Expected, in this order: `## A minimal host`, `## The baseline`, `## Features`, `## Menus`, `## Upgrading a host that used ShowDevelop`, `## Namespaces`, `## Several workspaces`, `## The open documents`, `## A host's own file formats`, `## Flattened pixels, and a save that writes a flattened copy`, `## Recovery off`.

Run: `grep -c "ShowDevelop = false\|Filter" src/Darkraise.Imaging.Editor/README.md`
Expected: `2` (both in the upgrading section: one line names `ShowDevelop = false`, one names Filter).

- [ ] **Step 4: Commit the documentation**

```bash
git add src/Darkraise.Imaging.Editor/README.md CHANGELOG.md
git commit -m "docs(editor): describe opt-in features"
```

- [ ] **Step 5: Run the final gates**

Run each gate in order. On the first one that does not meet its expectation, stop and report the gate, the command and its output; change nothing to make it pass.

1. **Build.** Run `tools/build.sh` (the whole solution). Expected: no error. Then run `git diff --stat master...HEAD -- src/Darkraise src/Darkraise.Win32UI`. Expected: no output, which means the plan changed no file `tools/warnings.sh` counts; the editor and its tests treat every warning as an error, so the clean build is their warning check.
2. **Editor suite.** Run the whole editor suite (Global Constraints). Expected: no failed test.
3. **Core and Win32UI suites.** Run `tools/test.sh --project core --timeout 1800` as a background task and wait for its completion notification, then `tools/test.sh --project win32ui --timeout 3600` the same way; never both at once. Expected: no failed test in either. If core fails only in classes that read the Git LFS corpus because `tests/assets/verification/corpus` is not checked out here, run it again with `--exclude-trait Category=Corpus` and say so in the report.
4. **darkfoto.** Run `git log -1 --format=%s -- "src/*.cs"`. Expected: `feat(editor): add hosting helpers`, Task 10's commit, which means no editor source changed after Task 12 built darkfoto and ran its App suite. Then run `git -C C:/Repositories/Personal/darkfoto log -1 --format=%s` and `git -C C:/Repositories/Personal/darkfoto status --short`. Expected: `feat(app): follow the editor's feature flags`, and nothing.
5. **Captures.** Run `git log -1 --format=%s -- samples`. Expected: `feat(demo): add image editor pages`, which means the six pictures Task 14 opened are of the final demo.
6. **The old switch is gone.** Run `grep -rnw "ShowDevelop\|ShowsDevelop" src tests samples --include=*.cs`, then `grep -rnw "ShowDevelop\|ShowsDevelop" C:/Repositories/Personal/darkfoto/src C:/Repositories/Personal/darkfoto/tests --include=*.cs`. Expected: no output from either.
7. **README.** Step 3 above passed.

Then confirm nothing this session started is still running:

```bash
dotnet build-server shutdown
pwsh -NoProfile -File tools/orphans.ps1
```

Expected: `tools/orphans.ps1` lists no process this session started. Stop one that it does list with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`, using the id it printed, and only if this session started it.

- [ ] **Step 6: Warn the modder's session about the menu order**

In `docs/superpowers/registers/2026-10-13-editor-consumer-options.md`, the row that starts `| 7 | Modder:` ends with `| open | - |`. Replace that ending with:

```markdown
| open | The modder's `ImageEditorMenus` reads the editor's menus by position (`Items[5]` is View, `Items[6]` is Panels, `Skip(1).Take(4)`). The Filter menu is gone and a menu with no row is not returned, so it must find each menu by its text. `EditorMenuSource` takes the features as its third argument, and a host's `CommandId.Preferences` binds only with `EditorFeatures.Preferences`. |
```

Leave rows 2 to 5 as they are: finishing the branch decides their state from their acceptance cells.

```bash
git add -f docs/superpowers/registers/2026-10-13-editor-consumer-options.md
git commit -m "docs(register): note the modder's menu lookup"
git status --short
```

Expected: `git status --short` prints nothing.

