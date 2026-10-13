# Editor Features Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make everything in the embedded image editor beyond view, crop and canvas transforms opt-in through one `EditorFeatures` flag per tool, panel and capability, with chrome that adapts, simpler hosting and a demo page.

**Architecture:** One internal table, `EditorFeatureMap`, says which tool, command and panel each flag owns. What a disabled flag owns is not built: the tool selection filters the rail, the workspace's `CommandDispatcher` refuses a disabled id, and the workspace builds each optional part (panels, Quick Mask, Free Transform, inpaint runner, guides, grid) only when a flag needs it. Menus and shortcuts read the same table.

**Tech Stack:** C# / .NET 10, `Darkraise.Imaging.Editor` over `Darkraise.Win32UI`, xUnit v3 on Microsoft Testing Platform.

**Spec:** docs/superpowers/specs/2026-10-13-editor-features-design.md

**Execution:** inline — `claude --model sonnet --effort high` — 2 of 15 tasks are heavy (Tasks 2 and 4) and are delegated; the rest are self-implemented

**Parallelism:** sequential — nearly every flag's gating passes through the one constructor in `ImageEditorWorkspace.cs` (spec's Execution strategy line)

## Global Constraints

- `FW` is `C:/Repositories/Personal/darkraise-framework`; `DF` is `C:/Repositories/Personal/darkfoto`. Tasks 1 to 11 and 13 to 15 work in `FW`; Task 12 works in `DF`. Never touch `C:/Repositories/Personal/darkraise-modder`.
- Work on the existing branch `feat/editor-features` in `FW`; do not cut it again. Commits are local only; never push and never merge. The working tree is clean before Task 1 starts (`git status --short` prints nothing).
- From the end of Task 2 until Task 12 is done, darkfoto does not compile against this branch, and the modder does not compile until its own session: build neither before Task 12, and never build the modder.
- No test creates a window handle. Editor tests are headless through `EditorTestHost` (`tests/Darkraise.Imaging.Editor.Tests/EditorTestHost.cs`), whose `Post` runs the action synchronously.
- Editor tests need no collection attribute (a module initializer sets the theme). The test project has implicit usings; every test file still writes `using Xunit;`. Test classes are `public sealed`.
- Run editor tests with `tools/test.sh --project editor <filter text>` from `FW`; never raw `dotnet test`. A step that says "the whole editor suite" runs `tools/test.sh --project editor --timeout 1800` as a background task and waits for its completion notification; it must report no failed test.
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
- `FeatureExpectations` — internal static test helper in `tests/Darkraise.Imaging.Editor.Tests/FeatureExpectations.cs`, produced by Task 1: `Flags : EditorFeatures[]` (33, bit order), `OwnBit(flag)`, `Without(flag)`, `WithoutAny(params flags)`, `EveryFlag() : TheoryData<EditorFeatures>`, `ToolsOf(flag) : ToolId[]`, `CommandsOf(flag) : CommandId[]`, `RegisteredCommandsOf(flag) : CommandId[]`, `PanelsOf(flag) : string[]`, `BaselineTools`, `BaselineCommands`, `SharedPieces() : TheoryData<CommandId, EditorFeatures, EditorFeatures>`. Consumed by Tasks 4, 5, 8, 9.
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

## Assumptions (evidence)

Read from source at framework `aabc29cc`, darkfoto `d2d8b339` and modder `5a0efe91` on 2026-10-13 unless marked.

- `codex-gate usable=false reason=plugin-not-enabled review=false lane=false` (executor gate probe, 2026-10-13): `codex off — plugin-not-enabled`, so no task carries an `**Executor:**` line.
- `ImageEditorWorkspace`'s constructor is the only place that builds the dispatcher, the panels, Quick Mask, Free Transform, the inpaint runner, the guide overlay and the grid (`ImageEditorWorkspace.cs`, constructor). Every registrar guards a registration with `dispatcher.IsRegistered(id)` and tolerates an id that never binds (`SelectionCommandRegistrar.Bind`, `ClipboardCommandRegistrar.Bind`, `ImageCommandRegistrar.Bind`, `DevelopCommandRegistrar.Bind`); `CommandDispatcher.Unregister` returns false for an unbound id.
- `ToolManager.Attach` registers one command per rail group plus `BrushLarger` and `BrushSmaller`; `ToolRailView.Build` reads `tools.Rail` and takes a nullable `QuickMaskToggle`; `ToolOptionsBarView.Build` takes a nullable gesture and a nullable font catalogue (their signatures).
- `PanelRegionView.Build()` is called with no argument by nine tests here and by darkfoto's `ShellTestHost` and `PanelLayoutControllerTests`, so the new parameter keeps a default. `PanelLayoutController.ApplyViewMode` is called only by `DevelopSessionCoordinator` (four call sites).
- `ShortcutTable.Defaults` has no chord for `Fill` or `ToggleRulers`, so Task 9 asserts on `ToolBrush`, `ToggleGuides`, `ToggleGrid`, `Preferences` and `NewLayer`. `ShortcutResolver.Resolve` is called by `ShortcutManager.Reload` and by one darkfoto test, which the optional parameter leaves compiling.
- `FakeEditorSettingsStore` is named only in `EditorTestHost.cs` and `ImageEditorSessionTests.cs` today (`grep -rn FakeEditorSettingsStore` over the three repositories); Task 5 adds one use in `PanelRegionTests.cs`, and Task 10 renames all three.
- `ThemedDialogs.Error(string message, string? title = null)` and `.Warning` have an optional parameter, so they need a lambda; `FileDialogs.SaveFileAsync(Window owner, string? filter, string? initialDir, string? defaultName, DialogPresentation, CancellationToken)`; `MessageLoop.BeginInvoke(Action)`; `Window.FocusedControl`, `Window.PerformLayout()`, `Window.MainWindow`, `Window.PreviewKeyDown` (`event Func<KeyChord, bool>?`); `ModalDialog.IsOpen` (their declarations).
- The fixture `tests/assets/verification/golden/blend-modes/inputs/source.png` is a 256 × 256 RGBA PNG (`file`, 2026-10-13); `MinimalHostTests.Fixture()` returns its copied path.
- The demo builds its pages through `ComponentDemos.Page(title, description, body…)` and `Section(heading, code, items…)`; `Entry(Name, Icon, Build, Category)`; a page's controls are disposed when the page is left (`ZoomDemos.ZoomPercentLabel.OnDisposing`). The capture harness waits a fixed 240 ms per page (`CaptureHarness.RunCell`).
- darkfoto: `fix/codec-comment` is one commit ahead of `main` and not merged (`git log --oneline main..fix/codec-comment`, 2026-10-13). Task 12 Step 1 stops if that is still true. `build/verify-format.ps1` and `.csharpierrc.json` exist in darkfoto.
- The modder's `ImageEditorMenus` reads the editor's menus by position (`Items[5]` is View, `Items[6]` is Panels). Removing Filter moves them, so register row 7's note is extended in Task 15; the modder change itself stays that row's.
- unverified — Task 1 verifies it: the `long`-backed `[Flags]` enum compiles with no analyzer warning under `latest-recommended`. Task 1 Step 4 names what to do if it does not.
- unverified — Task 6 verifies it: a file pasted over the fixture becomes the topmost layer and is opaque at document point (128, 128), and canvas mouse coordinates equal `EditorDocument.View.DocumentToScreen` coordinates headless. Task 6 Step 4 reports instead of weakening the test.
- unverified — Task 7 verifies it: with the fixture fitted to an 800 × 600 canvas the snap tolerance (`8 / scale` document pixels) is at least 1, so (101, 101) snaps to the 20-pixel grid at (100, 100).
- unverified — Task 11 verifies it: a crop drawn through the canvas's mouse seam and committed with Enter runs headless. Task 11 Step 2 reports instead of weakening the test.
- unverified — Task 14 verifies it: `Window.CaptureClient` shows the editor's canvas pixels. Task 14 Step 6 names what to report if the canvas is blank.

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
```

Expected: the first command prints `feat/editor-features` and the second prints nothing. If either differs, stop and report it.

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

<!-- DRAFT, 2026-10-13: Tasks 1 and 2 are written in full. Tasks 3 to 15 are not written yet; their design is in
docs/superpowers/notes/2026-10-13-editor-features-plan-inputs.md (the task breakdown plus its Addendum section).
Remove this comment when Task 15 is written. The plan has not been linted, self-reviewed or plan-reviewed, and
register rows 2 to 5 have not been set to planned. -->

