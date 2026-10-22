# Embedded image editor — opt-in features, adaptive chrome, simpler hosting

**Execution strategy:** sequential — nearly every flag's gating passes through the one constructor in
`ImageEditorWorkspace.cs`, so the work is one chain of dependent changes; only the demo page and darkfoto's update
touch other files, and both consume the finished options surface.

**Approach:** inline - skip 2: follows `ShowDevelop`'s build-time omission, the pattern the editor already uses to
leave a feature out.

**Written 2026-10-13**, from a read of darkraise-framework at `a4b1e1f2` (`master`, clean; this spec is committed on
`feat/editor-features`, cut from it), darkfoto at `d2d8b339` (`fix/codec-comment`, one commit ahead of `main`) and
darkraise-modder at `5a0efe91` (`master`). Designed in conversation with the owner, who chose the baseline, chose one
flag per tool, panel and capability with groups as shorthand, accepted the three menu changes of §5.4, and approved
all three design sections before this draft was written.

**Register.** `docs/superpowers/registers/2026-10-13-editor-consumer-options.md`, rows 1 to 7.

## 1. Why

`Darkraise.Imaging.Editor` was moved out of darkfoto whole, and it still assumes a host that wants all of it. A host
that needs a cropper, or a texture editor with a brush and layers, gets a fifteen-slot tool rail with a Quick Mask button, five panels
and seven menus.

What the review found (register row 1):

1. **One switch.** `EditorSessionOptions.ShowDevelop` is the only way to leave anything out. `ToolManager` builds a
   controller for every `ToolId` and a rail slot for each of its fifteen groups; `ImageEditorWorkspace` registers every
   command and builds the Layers, History, Color, Properties and Adjustments panels, the rulers, guides, grid, Quick
   Mask, Free Transform and the inpaint runner unconditionally; `EditorMenus.Build` returns Edit, Image, Layer, Select,
   Filter, View and Panels every time.
2. **Dead rows.** `EditorMenus` builds six permanently disabled placeholders (Filter ▸ Blur…, Sharpen…, Noise…,
   Distort…; Select ▸ Save Selection…, Load Selection…), and Edit ▸ Preferences… is present and disabled in any host
   that registers no `CommandId.Preferences`.
3. **Heavy hosting.** `EditorHost` has nine required members, five of which every host derives from its window the
   same way; `EditorSessionOptions.Clipboard` takes three nested constructors
   (`new ClipboardService(new ClipboardInterop(owner), new ClipboardCodecAdapter(engine))`); and the only in-memory
   `IEditorSettingsStore` is `FakeEditorSettingsStore` in the test library, so a host with no settings file writes its
   own.
4. **Nothing here shows it.** No sample references the editor, so `tools/capture.sh` cannot put it on screen and the
   standing rule that a visual change is looked at before it is reported done cannot be met inside this repository.

Two hosts exist. darkfoto wants everything. The modder (`ImagingHost.cs`) sets `ShowDevelop = false`, shows the editor
through `CreateView()`, and by the owner's account needs only a few features, some of them single items out of a
group.

Owner rulings, 2026-10-13:

- **R1.** The always-on baseline is view, crop and transform (§2). Everything else is opt-in and off by default.
- **R2.** Opt-in is one flag per tool, panel or capability; group names are unions of those flags (§3). The
  granularity stops there: nothing reaches inside a tool, panel or capability.
- **R3.** This spec covers the flags, the chrome that adapts to them, simpler hosting and a demo page. A visual polish
  pass over panels, dialogs and option strips is a second spec, written from the demo's captures (register row 6).
- **R4.** The six placeholder rows are removed (§5.4).
- **R5.** Distort and Perspective move from Layer ▸ Transform to Edit, beside Free Transform (§5.4).
- **R6.** Edit ▸ Preferences… is a flag, `Preferences` (§5.4).
- **R7.** `ShowDevelop` is removed, replaced by the `Develop` flag (§3.3).

## 2. The baseline

A session whose `Features` is `EditorFeatures.None` has exactly this, and no flag can remove any of it:

- **Canvas:** the canvas, pan and zoom by gesture, Space for the temporary pan.
- **Tools:** Move, Crop, Hand and Zoom, with their options strips and their rail chords (V, C, H, Z).
- **History:** Undo, Redo, Step Backward and the alternate Redo chord.
- **Clipboard:** Cut, Copy, Copy Merged and Paste, files included.
- **Image:** Image Size…, Canvas Size…, Reveal All, the four canvas rotations and the two canvas flips.
- **View:** Zoom In, Zoom Out, Fit on Screen, Actual Pixels.
- **Export:** `ImageEditorWorkspace.ShowExportDialogAsync`, which a host reaches from its own File menu.
- **Host commands:** every `CommandId` a host registers itself (File, Help and diagnostics ids) stays bindable.

## 3. `EditorFeatures`

### 3.1 The type

A new public enum in `src/Darkraise.Imaging.Editor/EditorFeatures.cs`, namespace `Darkraise.Imaging.Editor`. It is
`long`-backed because it has thirty-three bits of its own.

```csharp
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
    All = Layers | Painting | Selections | Retouching | Text | Shapes | Transform | HistoryPanel | GuidesAndGrid
        | AdjustmentLayers | Develop | Preferences,
}
```

A flag is **on** when every one of its bits is set: `features.HasFlag(flag)`, which is `(features & flag) == flag`.
That is the only test the editor uses, so a flag whose dependency bit was removed is off.

### 3.2 Dependencies carried in the values

| Flag | Carries | Because |
|---|---|---|
| `LayerMasks`, `LayerGroups`, `LayerMerging`, `LayerClipping`, `LayerTransform`, `AdjustmentLayers` | `LayersPanel` | Each acts on rows a person selects in the Layers panel. |
| `QuickMask` | `Brush` | Quick Mask is painted; brush, pencil and eraser are the tools it allows (`QuickMaskToggle.Allows`). |
| `ContentAwareFill` | `Fill` | It is an option of the Fill dialog. |
| `Guides` | `Rulers` | A guide is pulled out of a ruler. |

Asking for a flag therefore turns its dependency on, and no combination a host can write is invalid.
`EditorFeatures.All & ~EditorFeatures.LayersPanel` leaves the six dependent flags off, by the rule in §3.1.

### 3.3 Where it is set and read

- `EditorSessionOptions.Features { get; init; } = EditorFeatures.None`. `EditorSessionOptions.ShowDevelop` is deleted
  (R7).
- `ImageEditorSession.Create` throws `ArgumentException` when `Features.HasFlag(EditorFeatures.Develop)` and
  `DevelopPresets` is null, replacing today's `ShowDevelop` check, and throws `ArgumentException` when `Features` has
  a bit outside `EditorFeatures.All`.
- `ImageEditorSession.Features` and `ImageEditorWorkspace.Features` expose the session's value.
  `ImageEditorSession.ShowDevelop` and `ImageEditorWorkspace.ShowsDevelop` are deleted.
- `EditorMenuSource.ShowDevelop` becomes `EditorFeatures Features`, with no default.
- The value is fixed for the session's lifetime. A host that wants another set disposes the session and creates one.

### 3.4 What each flag owns

Tools are `ToolId` values; a tool brings its controller, its rail slot or variant, its chord and its options strip.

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
| `Marquee` | MarqueeRect, MarqueeEllipse | | |
| `Lasso` | Lasso, PolygonLasso | | |
| `MagicWand` | Wand | | |
| `QuickMask` | | `ToolQuickMask` | the rail's Quick Mask button; the Quick Mask pointer refusal |
| `CloneStamp` | Clone | | |
| `SpotHealing` | SpotHeal | | |
| `HealingBrush` | HealingBrush | | |
| `ContentAwareFill` | | | the Fill dialog's content-aware choice |
| `Text` | Type | | the font catalogue port |
| `Shapes` | Shapes | | |
| `FreeTransform` | | `FreeTransform` | |
| `DistortPerspective` | | `Distort`, `Perspective` | |
| `HistoryPanel` | | `TogglePanelHistory` | History panel |
| `Rulers` | | `ToggleRulers` | both rulers |
| `Guides` | | `ToggleGuides` | the guide overlay, guide drags, snapping to guides |
| `Grid` | | `ToggleGrid` | the grid, snapping to the grid |
| `AdjustmentLayers` | | the nine `NewAdjustment*` ids, `TogglePanelProperties`, `TogglePanelAdjustments` | Adjustments and Properties panels |
| `Develop` | | the six Develop ids | Develop panel, the Layers\|Develop switch, the coordinator |
| `Preferences` | | (the host registers `Preferences`) | Edit ▸ Preferences… and its chord |

Shared pieces follow from the flags and have no flag of their own. **Any selection flag**, here and in §5.4, means
any of `Marquee`, `Lasso`, `MagicWand` and `QuickMask`:

| Piece | Live when |
|---|---|
| `SelectAll`, `Deselect`, `ReselectLast`, `InvertSelection`, `ToggleExtras`, Image ▸ Crop (`Crop`), the Select menu, the selection-mode strip | any selection flag |
| Layer Mask ▸ From Selection (`AddLayerMaskFromSelection`) | `LayerMasks` and any selection flag |
| `SwapColors`, `ResetColors` | any flag of `Painting` |
| `BrushSmaller`, `BrushLarger` | any of `Brush`, `Pencil`, `Eraser`, `CloneStamp`, `HealingBrush`, `SpotHealing` |
| the inpaint runner | `ContentAwareFill` or `SpotHealing` |
| the panel column | any enabled panel (§5.2) |

### 3.5 One table

A new internal static class `EditorFeatureMap` (`src/Darkraise.Imaging.Editor/EditorFeatureMap.cs`) is the single
place §3.4 is written in code. It answers three questions and nothing else decides them:

- `bool IsEnabled(ToolId tool, EditorFeatures features)`
- `bool IsEnabled(CommandId command, EditorFeatures features)`
- `bool IsPanelEnabled(string panelId, EditorFeatures features)`, over the `PanelRegionView` panel ids

Every `ToolId` and every `CommandId` has an entry; baseline tools, baseline commands and the commands a host
registers itself, other than `Preferences`, answer true for any `features`. A test fails when an enum member has no entry, so a tool or command added later cannot be forgotten.

## 4. Gating by omission

The rule is the one Develop follows today: what a disabled flag owns is **not built**. No controller, no command
registration, no view-model, no control.

1. **`ToolSelection`** takes the session's features; its parameterless constructor means `EditorFeatures.All`. Its rail groups are `ToolManager.RailGroups` filtered to enabled
   variants, with a group dropped when it has none and its primary becoming its first enabled variant.
   `LastUsedIn` returns only enabled tools. `Select` of a disabled tool throws `InvalidOperationException` naming the
   tool. It keeps an options view-model for every tool, enabled or not, and loads and persists all of them, so a
   disabled tool's saved options survive untouched.
2. **`ToolManager`** builds controllers for enabled tools only and exposes the filtered groups as `Rail`. `Attach`
   registers a chord command per remaining group, and the two brush-size commands only under §3.4's rule. Its
   optional `selection` parameter keeps its meaning; a manager built without one has every tool.
3. **`ImageEditorWorkspace`** registers a command only when `EditorFeatureMap` says it is enabled, and builds a panel's
   view-model and view, the adjustment coordinator, the Quick Mask toggle, Free Transform, the inpaint runner, the
   guide overlay and the grid only when a flag that needs them is on. Closures that read a part that may now be absent
   treat absence as "not active" (`liveTransform`, `quickMaskToggle` and `developSessions` are already read that way).
4. **`ToolOptionsBarView`** needs no feature parameter: it builds strips from `ToolManager.Rail` and the active tool,
   both already filtered. The selection-mode strip appears only for selection tools, which exist only when enabled.
5. **Shortcuts.** `ShortcutResolver.Resolve` gains an optional `Func<CommandId, bool>` filter; `ShortcutManager` passes
   one built from `EditorFeatureMap`. A chord of a disabled command is absent from the index and from
   `ShortcutManager.Effective`, so `Process` returns false, the key reaches the focused control, and the host may bind
   it. A user override stored for a disabled command stays in the settings untouched. The existing unfiltered overload
   keeps its behaviour for darkfoto's Preferences ▸ Shortcuts page.
6. **Feature-specific accessors.** `ImageEditorWorkspace.QuickMask` throws `InvalidOperationException` naming the flag
   when `QuickMask` is off, as `DevelopCommands` and `DevelopSessions` do for `Develop`.
   `ImageEditorWorkspace.ColorPanelAttachment` is an inert handle when `ColorPanel` is off. With no transform flag
   on, `IsTransformLive` is false and `EndLiveTransform` does nothing; with no inpaint runner,
   `ReleaseDocumentAsync` returns a completed task.

### 4.1 Layers without the Layers panel

A document has layers whether or not the panel is shown, and baseline Paste, `Text` and `Shapes` add more.
`LayersPanelViewModel` is what the tools, the clipboard and the Fill dialog read their target layer from, so it is
built for every active document regardless of flags; only `LayersPanelView.Attach` waits on `LayersPanel`. With
`LayersPanel` off:

- The target is the top layer when a document opens (`SelectTopLayerIfNoneSelected`, as today) and the newest layer
  after one is added (`SelectNextAddedLayers`, as today).
- The Move tool always picks the topmost layer under the press, whatever `MoveOptions.AutoSelect` holds, because
  nothing else can change the target. The Move strip leaves its Auto-Select checkbox out, and the saved option is
  neither read nor written.
- The view-model renders no layer thumbnail.

### 4.2 Settings

Nothing new is persisted. `PanelLayoutController` tracks only the enabled panels' ids. `ViewSettings.RulersVisible`,
`GuidesVisible`, `GridVisible` and `SnapEnabled` keep their saved values, and a disabled flag reads as off: the rulers
are hidden, the guide overlay reports invisible, the grid reports invisible, and `SnapContext` is given false for
guides and for the grid. A guide stored in a document is neither drawn nor snapped to while `Guides` is off, and is
saved back unchanged.

## 5. Adaptive chrome

The structural parts — `Canvas`, `Rail`, `Options`, `Panels`, `RulerTop`, `RulerLeft` — exist for every feature set,
so a host's docking code never branches on features. A part with nothing to show is invisible and takes no layout
space (`DockLayout` and `StackLayout` skip invisible children).

### 5.1 Tool rail

`ToolRailView.Build` already builds from `ToolManager.Rail`, so it shows the enabled groups, never fewer than Move,
Crop, Hand and Zoom, in today's order. A slot whose group kept one variant has no variant menu. The Quick Mask button
is built only when `QuickMask` is on (the builder's `quickMask` argument is already optional).

### 5.2 Panel column

`PanelRegionView.Build` takes the features in place of `includeDevelop`. A disabled panel's group and host are built
detached, as Develop's are today, so `PanelRegion` stays whole; only enabled groups join the accordion, in today's
order.

`Pane.Visible` is false whenever no group in the column is visible. That is the case for a session with no panel flag,
and it also follows the view mode: `PanelLayoutController.ApplyViewMode` recomputes it after switching the groups, so a
session with `Develop` and no other panel shows the column in Develop view only. The saved width and open state are
kept and reapplied when the column shows.

### 5.3 Rulers

`RulerTop` and `RulerLeft` are invisible when `Rulers` is off, whatever `ViewSettings.RulersVisible` holds.

### 5.4 Menus

`EditorMenus.Build` returns only menus that have at least one row, builds only rows `EditorFeatureMap` enables, and
collapses separators: none leads or ends a menu or a submenu, and none follows another. A submenu with no row is
omitted. Rows keep today's order and text.

| Menu | Rows (flag in brackets; none means baseline) |
|---|---|
| Edit | Undo, Redo · Cut, Copy, Copy Merged, Paste · Fill… [`Fill`] · Free Transform [`FreeTransform`], Distort, Perspective [`DistortPerspective`] · Preferences… [`Preferences`] |
| Image | Image Size…, Canvas Size…, Crop [any selection flag], Develop, Edit in Editor [`Develop`], Reveal All · the four rotations · the two flips |
| Layer [`LayersPanel`] | New Layer, New Adjustment Layer ▸ [`AdjustmentLayers`], Duplicate Layer, Delete Layer · Clip to Layer Below [`LayerClipping`] · Transform ▸ rotate and flip layer [`LayerTransform`] · Layer Mask ▸ [`LayerMasks`] · Group Layers, Ungroup Layers [`LayerGroups`], Merge Down, Merge Visible, Flatten Image [`LayerMerging`] · Rasterize Layer [`LayerMerging`] |
| Select [any selection flag] | All, Deselect, Reselect, Inverse · Edit in Quick Mask Mode [`QuickMask`] |
| View | Zoom In, Zoom Out, Fit on Screen, Actual Pixels · Extras [any selection flag], Rulers [`Rulers`], Guides [`Guides`], Grid [`Grid`] |
| Panels | Layers [`LayersPanel`], History [`HistoryPanel`], Color [`ColorPanel`], Properties, Adjustments [`AdjustmentLayers`] |

A baseline session therefore gets Edit, Image and View. Three changes reach every host, darkfoto included:

- **R4.** The Filter menu and Select ▸ Save Selection… and Load Selection… are gone, and with them the `Future` row
  helper. They return when the features exist.
- **R5.** Distort and Perspective sit in Edit after Free Transform, in the same separator block. Layer ▸ Transform
  keeps the five rotate and flip rows.
- **R6.** Edit ▸ Preferences… is built only when `Preferences` is on. It is still enabled only once the host has
  registered the command, and `EditorMenus.Refresh` still binds it on the first refresh that sees it registered.

`EditorMenus.Refresh` is unchanged: both trees come from one deterministic builder over one fixed feature set.

## 6. Simpler hosting

### 6.1 `EditorHost.ForWindow`

```csharp
public static EditorHost ForWindow(Window window, IEditorSettingsStore settings)
```

Fills every member from a Win32UI window:

| Member | Value |
|---|---|
| `Settings` | `settings` |
| `ReportError`, `ReportWarning` | a call to `ThemedDialogs.Error(message)`, `ThemedDialogs.Warning(message)` |
| `PickExportPath` | `FileDialogs.SaveFileAsync(window, filter, initialDir: null, defaultName: suggestedName, cancellationToken: ct)` |
| `DialogHost` | the window |
| `PerformLayout` | `window.PerformLayout` |
| `FocusedControl` | `window.FocusedControl` |
| `IsModalOpen` | whether any `ModalDialog` child of the window is open |
| `Post` | `MessageLoop.BeginInvoke` |

`EditorHost` stays a record whose nine members are all required, so a host that builds one by hand still cannot forget
a member, and a host that starts from `ForWindow` replaces any member with a `with` expression.

### 6.2 `ClipboardService.Create`

```csharp
public static ClipboardService Create(EngineRuntime engine, Func<IntPtr> ownerWindow)
```

Returns `new ClipboardService(new ClipboardInterop(ownerWindow), new ClipboardCodecAdapter(engine))`. The public
constructor stays for a host or test with its own transport.

### 6.3 `InMemoryEditorSettingsStore`

A public sealed class in `src/Darkraise.Imaging.Editor/EditorSettings.cs` with the body
`FakeEditorSettingsStore` has today: every default, `Update` applying the mutation and raising `Changed`.
`FakeEditorSettingsStore` is deleted and its users in this repository's tests take the new name, so one
implementation remains.

### 6.4 The minimal host after this spec

```csharp
ImagingProcess.Configure("myapp");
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
var documents = new DocumentRegistry();
var workspace = new ImageEditorWorkspace(session, documents);
window.Add(workspace.CreateView());
documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;
window.PreviewKeyDown += workspace.TryHandleKey;
```

The README (`src/Darkraise.Imaging.Editor/README.md`) is rewritten to lead with this host, then the baseline, the
flag table of §3.4 and the menu table of §5.4. Its "Hiding Develop" paragraph is replaced. Its sections on several
workspaces, the open documents, a host's own formats, flattened pixels and recovery keep their content.

## 7. The demo page

`samples/Darkraise.Win32UIDemo` gains a project reference to `Darkraise.Imaging.Editor` and a file
`Demos/ImageEditorDemos.cs` whose `Entries()` yields three entries from one page builder, in a sidebar category
`Imaging`:

| Entry | Initial `Features` |
|---|---|
| Image Editor: Baseline | `None` |
| Image Editor: Subset | `LayersPanel \| Brush \| Eraser \| Eyedropper \| ColorPanel \| Marquee \| HistoryPanel` |
| Image Editor: Everything | `All` |

Three entries exist because `tools/capture.sh` walks pages, not states within one.

Each page holds, top to bottom: the code that builds its session (through `ComponentDemos.Section`, so it has the
code popover); a row of checkboxes, one per shorthand group and one per flag, set to the page's initial features; the
editor's menus from `EditorMenus.Build` and `EditorMenus.Project`; and the editor's `CreateView()` in a frame of
fixed height. Changing a checkbox disposes the workspace and session and builds new ones with the chosen features.

The picture is generated in code, because the repository keeps no image assets: a new document with a gradient
background and a second layer carrying a painted mark, so the layers panel, the canvas and Undo all have something to
show. The engine is created on the first visit to any of the three pages, with recovery off and the Windows backends,
under the process name `darkraise-win32ui-demo`, and lives until the demo exits. Leaving a page disposes that page's
workspace and session. `Develop`'s preset store lives in a folder under the system temporary directory.

## 8. Migration

- **darkfoto** (built on this machine, in place, never a worktree): on a branch `feat/editor-features` cut from
  `main`. `ShellWindowBuilder` sets `Features = EditorFeatures.All`; `MenuBarBuilder` and the menu tests follow R4 and
  R5. Its own behaviour is otherwise unchanged. **Before that branch is
  cut, `fix/codec-comment` (one commit, `d2d8b339`, not in `main`) must be merged**: the owner's standing rule is that
  finished work is merged before a new branch starts.
- **The modder** stops compiling against this branch, because `ImagingHost.cs` sets the deleted `ShowDevelop`. It
  replaces that line with its feature list and may take `EditorHost.ForWindow` and `ClipboardService.Create`. That is
  a modder-repository session (register row 7), merged together with this framework branch, since the modder builds
  against the framework's checked-out source.
- **NuGet consumers:** `Darkraise.Imaging.Editor` is packable. The change is breaking for a published host
  (`ShowDevelop` removed, features off by default) and is recorded as such in the README.

## 9. Testing

All in `tests/Darkraise.Imaging.Editor.Tests`, run with `tools/test.sh --project editor`, headless, with no window
handle created.

1. **`EditorFeaturesTests`.** Every flag's own bit is distinct; each dependent flag carries the bit §3.2 names; `All`
   equals the union of every flag; each shorthand equals the union §3.1 lists.
2. **`EditorFeatureMapTests`.** Every `ToolId` and every `CommandId` has an entry. For `None`, the enabled tools and
   commands are exactly §2's. The expectations are written out in the test, not derived from the map.
3. **Per-flag omission**, a theory over every flag: with only that flag on, the tools and commands §3.4 gives it are
   in the rail and registered, and its panel group is in the column; with `All` minus that flag (and minus the flags
   that carry it), they are absent, the chord of each of its commands is not handled by `TryHandleKey`, and no menu
   row binds them.
4. **Shared pieces**, one test per row of §3.4's second table, at the boundary: on with the least that enables it, off
   with everything else on.
5. **Baseline session.** With `None`: the rail has four slots, the panel column and both rulers are invisible, the
   menus are Edit, Image and View, and a document opens, crops with the Crop tool, undoes, pastes and flattens for
   export without an error.
6. **Menus**, a theory over `None`, every single flag and `All`: no menu or submenu is empty, none starts or ends with
   a separator, no two separators are adjacent, and none of the six placeholder texts appears. With `All`, Distort and
   Perspective are children of Edit and not of Layer ▸ Transform.
7. **Layers without the panel** (§4.1): the top layer is the target on open; a pasted layer becomes the target; a Move
   press over a lower layer retargets to it with `AutoSelect` saved as false; no thumbnail is requested.
8. **Panel column visibility** (§5.2): invisible with no panel flag; visible with one; with `Develop` alone, visible
   in Develop view and invisible in Layers view.
9. **Session rules.** `Create` throws for `Develop` without presets and for a bit outside `All`.
   `ToolSelection.Select` throws for a disabled tool. `QuickMask` throws when the flag is off.
10. **Hosting.** `EditorHost.ForWindow` returns a host whose every member is set; `InMemoryEditorSettingsStore` raises
    `Changed` on `Update`.
11. **Existing tests.** `EditorTestHost` takes `EditorFeatures features = EditorFeatures.All` in place of
    `showDevelop`, so the suite's existing tests keep their meaning. `HiddenDevelopTests`, `EditorMenusTests` and
    `ImageEditorSessionTests` move from `showDevelop` to the flag.

Outside the editor suite: darkfoto's App suite, run in darkfoto; and the visual check, which is
`tools/capture.sh --mode dark,light "Image Editor: Baseline" "Image Editor: Subset" "Image Editor: Everything"` with
the six PNGs opened and looked at.

## 10. Out of scope

- The visual polish pass over panels, dialogs and option strips (R3; register row 6).
- Anything finer than a tool, panel or capability: a tool option, an adjustment type, an export format (R2).
- Changing features on a live session, and a different feature set per workspace of one session.
- Tools, panels or menu rows written by a host.
- The modder's own change (register row 7).
- The `CommandId` enum: no member is added, removed or renamed.
- `EditorHost`'s nine required members and `IEditorDocuments`: unchanged.

## 11. Risks

1. **The workspace constructor.** It is about 1,700 lines of ordered wiring with forward-declared closures, and
   omission makes more of its parts optional. A missed null read fails only in a reduced feature set. Mitigation:
   tests 3 and 4 build a workspace per flag and per boundary, and test 5 exercises the smallest one end to end, while
   `All` keeps the existing suite as the regression check for the full editor.
2. **A missed gate leaves a feature reachable.** A command registered outside `EditorFeatureMap` would stay live by
   key. Mitigation: test 3's "All minus one" half asserts absence from the rail, the dispatcher, the menus and the
   key path for every flag.
3. **darkfoto's menu checks.** Its menu tests and its on-screen live-rows check assume today's structure. R4 and R5
   change it, so those checks are edited, not suppressed, and the App suite must pass before the branch is reported
   done.
4. **The demo hosts an engine.** The demo gains worker threads and a canvas that paints from frames that arrive
   asynchronously; a capture taken before the first frame shows an empty canvas. The capture is looked at, and if the
   canvas is empty the page waits for its first frame before it reports ready.
5. **The modder is broken between merges.** Until its session lands, the modder does not build against this branch.
   Mitigation: the two are merged together (§8).

## 12. Acceptance

1. `tools/build.sh` passes for the solution with no new warning under the strict analysis level
   (`tools/warnings.sh` counts none added in the editor).
2. `tools/test.sh --project editor` passes, including §9's tests 1 to 11.
3. `tools/test.sh --project core` and `--project win32ui` pass unchanged.
4. darkfoto builds against the branch and its App suite passes.
5. The three demo pages are captured in dark and light and the PNGs have been opened: the baseline page shows four
   rail slots, no panel column, no rulers and three menus; the subset page shows its tools and its three panels; the
   everything page shows the full editor.
6. `rg "ShowDevelop|ShowsDevelop"` finds nothing in the framework's `src`, `tests` and `samples` or in
   darkfoto. (`ToolOptionsBarView`'s local function `ShowDevelopActions` is a different word and stays.)
7. The README leads with §6.4's host and carries the flag and menu tables.

## 13. Plan shape

One plan, sequential, in this order (the plan's Execution line decides inline or subagent-driven): the enum and the map with their tests; `ToolSelection` and `ToolManager`;
the workspace's command and panel gating with the per-flag theory; the panel column, rulers and settings reads; the
menus; shortcuts; hosting helpers and the settings store rename; darkfoto; the demo page and its captures; the README.
Each step leaves the editor suite green with `All`.
