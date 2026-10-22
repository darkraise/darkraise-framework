# Embedded image editor — visual redesign

**Execution strategy:** sequential — most editor parts touch the same hubs (`ImageEditorWorkspace`, the
`EditorSettings` records, the "Image Editor: Surfaces" demo page, `CHANGELOG.md`, the surface-consistency tests), so
parallel waves would collide.

**Approach:** shared controls in Win32UI, imaging-specific work in the editor, named engine additions in the portable
core (owner ruling R2, §2).

**Written 2026-10-14** in conversation with the owner, from mockups on a design canvas
(https://claude.ai/artifact/9uAudgBTMqT2XcHtVawGzr; local copy `.superpowers/handoff/editor-canvas/project/`) and a
code map of darkraise-framework at `8555fbcb` (`master`). Every design section was presented in chat and approved.
**Revised the same day** after a Fable review against the code (23 findings; §14 records how each was resolved) and
four further owner rulings (R7 to R10).

**Register.** `docs/superpowers/registers/2026-10-14-editor-redesign.md`, rows 1 to 27; §12 maps each row to the
task that closes it.

## 1. Why

The editor-features and visual-polish specs (2026-10-13, 2026-10-14) made the editor configurable and fixed its
defects. It still reads as a form: text-only panel headers, a wrapping wall of text buttons for adjustments, slider and
box pairs everywhere, 16 px layer thumbnails, a flat checkerboard to the window's edges, no histogram outside Curves
and Levels, and nothing on the canvas that tells the user what a drag is doing. The owner asked for an editor that is
"more graphical and lean to a elegant, professional imaging software", with references to popular editors.

The mockups take their cues from Photoshop, Affinity 3, Lightroom Classic, Capture One, Pixelmator Pro 4, GIMP 3 and
Photopea; the comparison board on the canvas records which trait came from where and where the design still had gaps
(the last four rows of the register close those gaps).

## 2. Owner rulings

| Id | Ruling |
|---|---|
| R1 | One combined spec and plan for all 27 register rows. |
| R2 | Reusable controls go into Win32UI with demo entries; imaging-specific work stays in the editor. Rejected: editor-only (no reuse), and a scoped token override (changes how every control reads tokens). |
| R3 | Sequential execution. |
| R4 | Icon-only buttons are square. |
| R5 | Components are smaller than today's, about 10 to 15 percent, because Win32UI's app zoom scales the whole UI. |
| R6 | No `EditorFeatures` flag is added or removed; each new piece follows the flag of the feature it serves (§9). |
| R7 | Develop section power switches are kept, as their own engine task with a format change that old files never see. |
| R8 | Develop compare offers split and side by side, both from a cached "before" frame; the backslash toggle stays. |
| R9 | Preset thumbnails for both adjustments and Develop; no hover preview on the canvas. |
| R10 | No capture data (ISO, aperture, shutter) and no white balance picker tool in this spec. |

## 3. What exists today

From the code map, confirmed by the review (paths under `src/Darkraise.Win32UI/` = W, `src/Darkraise.Imaging.Editor/`
= E, `src/Darkraise/Imaging/` = I):

| Area | State | Where |
|---|---|---|
| Theme tokens | process-wide, no local override; `ThemeState.Surface` already defaults to `SurfacePalette.Neutral` and the demo sets it | W `Theming/ThemeTokens.cs`, `ThemeState.cs` |
| Slider | 4 px track in `HoverStepFor(HostSurface)`, accent fill, bipolar via `FillOrigin` (`double?`); `IDrawingContext.FillRoundedRectGradient` exists | W `Controls/Slider.cs`, `Graphics/IDrawingContext.cs` |
| Number input | `NumberInput` is a `Panel` hosting a flat `TextBox` and a stepper; members `Value`, `Min`, `Max` (`double?`), `Step1`, `ValueChanged`; no drag | W `Controls/NumberInput.cs`; editor wrapper E `Controls/ValueField.cs`, `ControlRow.cs` |
| Undo for drags | `AdjustmentScrubBinder`, `LayerOpacityScrubBinder` turn a drag into one entry | E `Panels/` |
| Tooltips | `Tooltip` (500 ms, `Popover.Content` takes any control); `HoverCard` is a separate 700 ms card with theme-exempt constants | W `Controls/Tooltip.cs`, `HoverCard.cs`, `Popover.cs` |
| Icons | Lucide `IconKind` (generated); custom glyphs through `CustomIconPainter` | W `Controls/IconKind.cs`, `CustomIconPainter.cs` |
| Icon-only button | `Button` with icon and no text is square at its `ButtonSize` (24/32/40); `IconSize` default 16 | W `Controls/Button.cs`, `ButtonSize.cs` |
| Motion, focus | motion tokens Micro 90, State 150, Open 180 ms, zero under reduced motion; `IsFocusVisible`, `FocusRing.Default` | W `Theming/ThemeTokens.cs`, `MotionSettings.cs`, `Graphics/FocusRing.cs` |
| Tool rail | 40 px, 32 px ghost buttons, variants by right-click `ContextMenu`, active tool `ButtonVariant.Primary`; order from `BuildRail` | E `ToolRailView.cs`, `Tools/ToolManager.cs` |
| Options strip | per-tool builders; slider 72 + field 56, choice 92 | E `ToolOptionsBarView.cs` |
| Panel column | `DockPane` 280 (min 220), `Accordion` of `Collapsible`s; `PanelLayoutSettings.Order` stored, never applied; `Visible` unused; panel ids gated by `EditorFeatureMap.IsPanelEnabled` | E `PanelRegionView.cs`, `PanelLayoutController.cs`, `EditorSettingsRecords.cs`, `EditorFeatureMap.cs` |
| Settings | `EditorSettings` is a five-member positional record built positionally by the modder; `ViewSettings` holds `RulersVisible`, `GridVisible` | E `EditorSettings.cs`, `EditorSettingsRecords.cs` |
| Layers rows | 32 px; 16 px thumbnail and mask squares; `ClipsToBelow`, `MaskLinked` stored, never painted; `ThumbnailMaxSize` private const 32; engine thumbnail cache keyed on `maxSize` | E `Panels/LayersPanelView.cs`, `LayersPanelViewModel.cs`; E `Ports/LayerPorts.cs` |
| Histogram | `HistogramService.ComputeHistogramAsync` runs synchronously over the full composite on the caller's thread; `HistogramData` has R, G, B, luma; drawn as luma in Curves and Levels only | I `Adjustments/HistogramService.cs`; E `Panels/HistogramPainter.cs` |
| Frames | the editor receives preview pixels as an `IFramePayload` lease (`PixelsBgra`, 8-bit) through `ViewportFramePump` and keeps them as one Direct2D retained bitmap | E `Ports/IFramePayload.cs`, `Canvas/ViewportFramePump.cs`, `Canvas/CanvasControl.cs` |
| Adjustments | nine `AdjustmentDefaults.Tier1` text buttons; no preview or thumbnail API on the adjustment ports | E `Panels/AdjustmentsPanelView.cs`, `Ports/AdjustmentPorts.cs` |
| Curves | 200 × 200 plot; `CurvesEditorState.ActiveChannel` exists; Develop already has a channel switcher, Properties does not | E `Panels/CurvesEditorState.cs`, `PropertiesPanelView.cs`, `DevelopPanelViewModel.cs` |
| Develop | presets `ListBox`; sections WhiteBalance, Tone, Presence, ToneCurve, Hsl, Detail, Effects with no per-section enable; compare is `DevelopCompareMode.Off`/`Before` swapping the single composite | E `Panels/DevelopPanelView.cs`, `Ports/IDocumentDevelopPort.cs`; I `Develop/Model/DevelopParameters.cs` |
| `.dfp` develop | `KnownDevelopParameterMembers` held two-way against the record by a drift test; existing files re-save byte for byte | I `Formats/Dfp/DfpDocumentSerializer.cs` |
| Canvas | sealed `Control` (not a container); checkerboard #606060/#4C4C4C over the whole viewport; rulers with literal colours; no surround, pixel grid or readout | E `Canvas/CanvasControl.cs`, `RulerControl.cs` |
| Status | `Message`, `ZoomPercent`, `Document`; modifiers known to `CanvasControl.Modifiers.Current` | E `EditorStatus.cs` |
| Commands | `CommandId`; `IsRegistered`, `CanExecute`; `CommandLabel.For`; `Shortcuts.Effective`; `EditorMenus.Build`; `EditorFeatureMap.IsEnabled` throws on an unmapped id | E `Input/`, `EditorFeatureMap.cs` |
| Shortcuts | bindings keyed by chord alone; scope checked after lookup; two tests forbid a shared chord; `ExactlyTheseChords_AreLiveInDevelop` lists Develop-live chords by hand; `Window.PreviewKeyDown` runs before focus routing | E `Input/ShortcutManager.cs`, `ShortcutResolver.cs`; tests `Input/ShortcutManagerTests.cs`, `ShortcutScopeInventoryTests.cs` |
| Long operations | `OperationTracker.Running` (background); nothing draws it | E `OperationTracker.cs` |
| Clipping | nothing computes clipped masks or percentages | — |

Default chords already taken that the design must not reuse include every tool letter (V M L W C B E S J T G I U Q H Z
X D R), `[`, `]`, `\`, `Ctrl+K` (Preferences), `Ctrl+H`, `Ctrl+;`, `Ctrl+'`. Free and used below: `Ctrl+F`, `Alt+1`
to `Alt+4`, `F`, `O`. Tab is not bound in the table (§5.3).

## 4. Foundation

### 4.1 Win32UI controls

Each ships with a demo entry in `samples/Darkraise.Win32UIDemo/Demos/*Demos.cs` (`ComponentDemos.Section`, code
popover) and tests in `Darkraise.Win32UI.Tests` that create no window.

**`ScrubField`** (new, `W/Controls/ScrubField.cs`, derives from `NumberInput`, with a `ScrubFieldBuilder`). New
members `Label` (string), `Unit` (string), `ScrubPixelsPerStep` (default 4), `FillOrigin` (`double?`); it reuses
`NumberInput`'s `Value`, `Min`, `Max`, `Step1` and `ValueChanged`. Two states:

- **Display** (default): the control paints itself — `Label` on the left in `ForegroundMuted`, the formatted value
  plus `Unit` on the right with tabular figures, and a fill from `Min` (or `FillOrigin`) to the value's position in
  `Primary.Base` at about 14% alpha with a 1 px `Primary.Base` edge at the value end. No fill when `Min` or `Max` is
  null or they are equal. The hosted `TextBox` is hidden with `IsHitTestVisible = false` and the stepper is not
  shown, so presses reach the field itself.
- **Editing**: entered by a press and release without a drag, or by Enter or F2 with keyboard focus. The `TextBox` is
  shown and focused with its text selected; Enter commits, Escape reverts, losing focus commits; then back to
  display.

Pointer in display state: a press and a horizontal move beyond the system drag threshold starts a scrub; the value
changes by `Step1` per `ScrubPixelsPerStep`, Shift ×10, Alt ÷10; cursor `SizeWE` on hover. Keyboard in display state:
arrows step by `Step1` (Shift ×10); wheel while focused, as `NumberInput`. Events: `ScrubStarted`, `ValueChanged`
(each step), `ScrubCompleted(bool committed)`; Escape during a scrub restores the start value and raises
`ScrubCompleted(false)`. States: hover border `BorderHover`; scrubbing border and fill one step stronger; disabled at
the shared dim; `FocusRing.Default` only when `IsFocusVisible`. Height from a new `Size` property of a new enum
`ScrubFieldSize` (`Sm` 22, `Md` 26; `NumberInput` itself has no size ramp and measures `Tokens.ControlHeight`).

**`Slider.TrackStops`** (`IReadOnlyList<GradientStop>?`) and **`Slider.ShowOriginNotch`** (bool): with stops set the
track is painted with `FillRoundedRectGradient` and no accent fill; the notch (1 × 10 px, `BorderHover`) marks
`FillOrigin` when both are set. Setters call `Invalidate()` (paint only).

**`Collapsible.HeaderSummary`** (string), **`HeaderSummaryContent`** (`Control?`) and
**`CollapsibleHeaderStyle.Caps`**: the summary is right-aligned in the header in `ForegroundSubtle`, shown only while
collapsed. `HeaderSummary` invalidates the header; `HeaderSummaryContent` adds or removes the child and calls
`RequestHostLayout()`. `Caps` draws the title at the small type step, upper case, letter-spaced, `ForegroundMuted`.

**`RichTooltip`** (`W/Controls/RichTooltip.cs`): a builder that fills a plain `Tooltip`'s `Popover.Content` with a
title, an optional shortcut chip, one line of description and an optional illustration control; width 264 px. It
keeps `Tooltip`'s 500 ms delay and cursor anchoring. `HoverCard` and its theme-exempt constants are not touched.

### 4.2 Editor-wide rules

**`EditorMetrics`** (new, `E/EditorMetrics.cs`) is the single home of the editor's pixel sizes and of the few colours
that must contrast with the image rather than the theme. Sizes honour R5:

| Metric | Value | Today |
|---|---|---|
| Options strip height | 36 | about 40 |
| Rail width / tool slot | 40 / 30 square | 40 / 32 |
| Icon-only button, strips and panels | 24 square | 24 to 32 |
| Small icon-only button (tabs, eye, power, swap) | 20 square | — |
| Panel column default / minimum width | 280 / 220 | 280 / 220 |
| Panel header height | 30 | about 36 |
| Field and combo height | 22 | about 28 |
| Layer rows small / medium (default) / large | 24 / 30 / 48 | 32 |
| Layer thumbnail small / medium / large | 20 × 15 / 28 × 21 / 56 × 42 | 16 × 16 |
| Develop slider row | 24 | about 30 |
| Ruler thickness | 16 | 18 |
| Status line height | 22 | — |
| Glyph in buttons / small buttons | 16 / 14 | 16 |

Thumbnails grow while rows shrink; that is deliberate, since the thumbnail is the row's content. The 20 and 30 px
buttons are off the `ButtonSize` ramp, so they set `Width`, `Height` and `Button.IconSize` from `EditorMetrics`.
Contrast colours: guide cyan, the ants' black and white, the readout plate.

**Square icon-only buttons** everywhere in the editor (R4).

**Literal-size rule.** `EditorMetricsUsageTests` scans the editor's view sources — files under
`src/Darkraise.Imaging.Editor` named `*View.cs`, `*Control.cs`, `*View.*.cs`, `*Dialog*.cs`, every file under
`Controls/` (where `ControlRow` and `ControlRowGroup` keep label and field widths), plus `EditorMenus.cs`, excluding
`EditorMetrics.cs` — and fails on `Width =`, `Height =`, `MinWidth =`, `MinHeight =` followed by a numeric
literal, `const int <name>Px =`, and `new Margin(`/`new Padding(` with a numeric literal. A line may opt out with a
trailing `// metrics-exempt: <reason>` comment (for geometry that is not a size, such as a curve plot's sampling
grid).

**Token-driven painting.** Rulers, the compare badge and the checkerboard read theme tokens or the view settings of
§7.1; the contrast colours above come from `EditorMetrics`.

**Neutral chrome.** The Neutral surface palette is already the default (`ThemeState.Surface`) and the demo already
uses it. The editor must also read correctly under any other palette a host picks (R2); the final capture pass checks
one non-Neutral palette.

**Imaging glyphs** (`E/EditorGlyphs.cs`, through `CustomIconPainter`): Clone Stamp, Healing, Content-Aware Fill,
Dodge, Burn, Straighten, Quick Mask, and the nine adjustment glyphs (§6.3). 24-unit design grid, 1.5 px stroke at
16 px, coordinates chosen so strokes land on whole device pixels at 100%.

**Focus and motion.** New controls honour `IsFocusVisible`. Durations are the existing tokens: panel collapse State
(150 ms), hover Micro (90 ms), popovers and flyouts Open (180 ms, as `Popover` does), tooltips 500 ms delay; all zero
under reduced motion. The mockup's 120/80/100 ms figures were illustrative.

## 5. Editor chrome

### 5.1 Tool rail (`ToolRailView`, `ToolManager.BuildRail`)

- New order in groups split by 18 px `BorderSubtle` hairlines: Move | Marquee, Lasso, Wand | Crop | Brush, Eraser,
  Gradient | Healing, Clone | Type, Shapes | Eyedropper, Hand, Zoom. Gradient moves up beside the painting tools and
  Shapes up beside Type; chords are unchanged.
- A slot holding variants draws a 5 px corner triangle in `ForegroundSubtle`. A long press (400 ms) or a right-click
  opens a flyout (`Popover` beside the slot) listing each variant with its glyph and chord; picking one makes it the
  slot's tool. Today's variant behaviour and tooltips are kept.
- Active tool: `Tokens.Surface3` fill, `Foreground` icon, a 2 × 14 px accent bar at the rail's left edge. Hover: one
  step above the rail surface (`HoverStepFor`).
- Foot of the rail: foreground and background chips (17 px, overlapping), swap and reset buttons (20 px), then Quick
  Mask. The chips open the Color panel's picker when the `ColorPanel` feature is on; without it they still show the
  colours and swap and reset still work.
- In Develop view the rail shows only Crop (straightening stays in its options), Hand and Zoom (R10).

### 5.2 Options strip (`ToolOptionsBarView`)

- Tool chip kept. Every slider-and-field pair becomes one `ScrubField` (`Sm`), wired to the existing undo binders
  through `ScrubStarted`/`ScrubCompleted`.
- Brush, Pencil, Eraser, Clone and Healing show a 22 px tip preview painted from size and hardness.
- Selection modes become square icon buttons in a segmented group.
- Right end: the layout button (§5.4) and the Edit/Develop switch, which keeps its command ids and behaviour with the
  labels "Edit" and "Develop" and glyphs.
- In Develop view: compare mode (single, split, side by side; §6.5), the clipping overlay toggle (§7.4), Reset and
  Edit in Editor.

### 5.3 Panel column (`PanelRegionView`, `PanelLayoutController`)

- Headers use `CollapsibleHeaderStyle.Caps` and `HeaderSummary`:

  | Panel | Summary when collapsed |
  |---|---|
  | Histogram | the colour under the cursor, else the document size |
  | Layers | "N layers · active name" |
  | History | the last step's name |
  | Color | foreground swatch and hex |
  | Properties | "active name · kind" |
  | Adjustments | "Adds a layer" |

- **Layers and History group:** one accordion entry keyed by `LayersPanelId`, with two tabs in its header.
  `HistoryPanelId` stays for feature gating and `Visible`. With `HistoryPanel` off the entry is Layers alone with no
  tabs; with `LayersPanel` off and `HistoryPanel` on, History is its own entry as today. The active tab is stored in
  `PanelLayoutSettings.ActiveTabs` (group id to tab id). `Collapsed`, `Widths` and `Order` use `LayersPanelId` for the
  pair.
- **Icon strip mode:** the column folds into a 40 px strip of square panel icons; clicking one opens that panel as a
  280 px flyout beside the strip, closed by Escape, a click outside or the icon again. The flyout reparents the panel's
  subtree into a `Popover` and back; the flyout host overrides `OnThemeChanged` (base first, then
  `RefreshThemeTree(hostedRoot)`), per the Win32UI contract for manually attached subtrees.
- **Screen modes:** `F` (`CycleScreenMode`, bound in the `Tool` scope, which is `Canvas | TextEditSuppressed`) cycles
  standard → panels as icons → canvas only (rail, strip and panels hidden). **Tab** (`TogglePanels`) hides and
  restores all panels; it is handled in `CanvasControl`'s own key handling, only while the canvas has keyboard focus,
  and has no shortcut-table row, so Tab keeps moving focus everywhere else and no "unavailable" notice fires. The
  command id still exists for the menu.
- `InputRouter.HandleTabKey` hands Tab to the focused control only when its `WantsTabKey` is true, and then consumes
  Shift+Tab too. Win32UI gains `Control.WantsShiftTabKey` (virtual, default `WantsTabKey`, so every existing control
  behaves as today); `HandleTabKey` consults it for Shift+Tab. The canvas returns true for `WantsTabKey` and false for
  `WantsShiftTabKey`: plain Tab toggles panels, and Shift+Tab still moves focus off the canvas. Win32UI test in task 6.
- `PanelLayoutSettings.Order` is applied in `Build`, and `Visible` hides a panel; both were stored but unused.

### 5.4 Saved layouts

- `EditorSettings` gains `Layouts` (name to `SavedLayout`: a `PanelLayoutSettings` plus `IconStrip`) and
  `ActiveLayout`, as init members (§9).
- Built-ins: Painting, Retouch, Develop, Compact (icon strip). Not deletable; "Reset <name>" restores one.
- The layout button opens a menu: the layouts with a check and chord (`Alt+1` to `Alt+4` for the built-ins, commands
  `ApplyLayout1` to `ApplyLayout4`), then "Save current layout…" (name through `TextPromptDialog`), "Reset <active>",
  "Manage layouts…" (rename and delete user layouts in a small dialog).
- Changing panels while a layout is active updates that layout.

### 5.5 Status line (`EditorStatus`)

- New `Hint` (string) and `Modifiers` (flags). Each tool controller provides `HintFor(modifiers)`; the canvas's
  modifier state updates it live. Hints say what the next drag does with the held keys.
- The editor's own status line (hosts using `CreateView()`) shows the hint with Shift, Ctrl and Alt chips, the held
  ones in the accent's soft fill; mirroring hosts get `Hint` and `Modifiers` as data.

### 5.6 Canvas overlay layer and zoom capsule

- `ImageEditorWorkspace` gains `CanvasHost` (`CanvasHostView`, a panel holding the existing `CanvasControl` and an
  overlay layer above it). The overlay holds the floating chrome: zoom capsule, context bar (§7.6), progress capsule
  (§7.5). `CreateView()` docks `CanvasHost`. `ImageEditorWorkspace.Canvas` stays a `CanvasControl` and keeps its
  identity, so hosts that dock `Canvas` directly (darkfoto's `ShellWindowBuilder`) keep building and working, without
  the floating chrome until they dock `CanvasHost` instead (§9).
- The overlay layer has no background and is not hit-visible itself; `HitTestEngine` already passes through such a
  panel to its hit-visible children and then to lower siblings, so presses on empty overlay area reach the canvas.
- Zoom capsule at the bottom right: zoom out, percentage, zoom in, Fit, 1:1, square buttons, on a translucent
  `SurfaceOverlay` plate. `EditorStatus.ZoomPercent` stays.

## 6. Panels

### 6.1 Frame analysis (editor, fed by the frame pump)

- Analysis runs only while the histogram panel or a clipping display is visible. `FrameAvailable` is raised on the
  render lane inside the render job, once for a preview frame and once for the refine frame; the pool has three
  buffers, so a lease cannot be held longer. The pump therefore analyses in its callback, outside its `_gate`, before
  the lease is handed on: it skips `IsPreviewQuality` frames (except while the Alt clipping map is live), bins the
  frame's `PixelsBgra` into a reusable 4 × 256 bin buffer and, when a clipping display is on, computes the clipping
  mask (§7.4). Results travel with the frame to the UI thread; a frame the mailbox displaces takes its results with
  it.
- Budget: at most 2 ms for a 2-megapixel viewport on the reference machine (single pass, no allocation), held by a
  `Category=Timing` test; if the budget cannot be met, the task moves analysis to a copy of the surviving frame on a
  dedicated worker and says so in its report.
- The panel histogram is therefore **of the visible view at view resolution**: it changes with pan and zoom, as the
  label says ("View"). The 8-bit frame is display-referred; clipping is measured on it.
- No full-composite read happens on the UI thread. `HistogramService` stays as the Curves and Levels source.

### 6.2 Histogram, Navigator, Info (new panel, first in the column)

- `HistogramPainter` gains an RGB mode: three channels as filled areas (screen-blended in dark themes) plus a luma
  line. Curves and Levels backdrops keep luma.
- Info row: size, bit depth, profile, colour under the cursor. Tabs (square icon buttons): Histogram; Navigator
  (document thumbnail with the view rectangle, draggable to pan); Info (colour under the cursor, selection size and
  position).
- The Navigator's thumbnail is the whole document's composite, which no port offers today (layer thumbnails are per
  layer). The engine gains `RenderCompositeThumbnailAsync(int maxSize, CancellationToken)` on the document surface
  port, with a default interface body returning null (the test fakes need no change); it renders off the UI thread,
  refreshes on document revision throttled to 500 ms and only while the Navigator tab is shown. Core tests: size,
  aspect, cancellation.
- New panel id `HistogramPanelId` and command `TogglePanelHistogram` (Window menu row); both follow the `LayersPanel`
  feature (R6), mapped in `EditorFeatureMap.IsEnabled` and `IsPanelEnabled`.

### 6.3 Layers (`LayersPanelView`, `LayersTreeView`, `LayersPanelViewModel`)

- Row sizes and thumbnails from §4.2; `ThumbnailMaxSize` becomes a field driven by `EditorSettings.LayerThumbnailSize`
  (32 for small and medium, 64 for large). Changing it re-renders every thumbnail, since the engine cache keys on
  `maxSize`; that is accepted.
- Mask thumbnail beside the layer thumbnail; a link glyph between them when `MaskLinked`; a clip arrow before the
  thumbnail when `ClipsToBelow`.
- Second line: blend mode and opacity, "hidden" when hidden, "Group · N layers" for groups. Adjustment layers show
  their adjustment's glyph.
- Drag: the dragged row lifts (shadow, `Surface2`), its slot dims to 35%, a 2 px accent line with a ring marks the
  drop gap; dropping into a group outlines the group.
- Above the tree: blend combo and an Opacity `ScrubField`.

### 6.4 Adjustments and Properties

- **Tiles:** the nine `Tier1` kinds as glyph tiles, three columns, 54 px, glyph over label; a click invokes the
  existing command id.
- **Presets (R9):** right-clicking or long-pressing a tile shows a row of preset thumbnails under the grid. A preset
  thumbnail is the active layer's thumbnail bitmap with that preset's adjustment applied on the CPU in the editor,
  through the public `CompiledAdjustment.Compile(AdjustmentParameters, PixelDepth)` and `ProcessRow`. Thumbnail
  bitmaps are straight alpha and engine rows premultiplied, so each row is premultiplied before `ProcessRow` and
  un-premultiplied after. Clicking adds the adjustment layer
  with that preset. No canvas hover preview. Presets: a built-in table of four per adjustment (Default plus three
  looks) in `AdjustmentDefaults`.
- **Properties, Curves:** RGB (the composite curve), Red, Green, Blue buttons, each with a dot in its channel's colour, bound to `CurvesEditorState.ActiveChannel` (the Develop
  switcher's binding is the model); the curve is drawn in the active channel's colour; the plot fills the panel width; luma histogram backdrop; gradient bars on both
  axes; Input and Output `ScrubField`s for the selected point; footer: clip to layer below, visibility, reset, delete.

### 6.5 Develop (`DevelopPanelView`)

- Histogram (RGB, from §6.1) at the top with clipping triangles (§7.4); info row: size and bit depth (R10).
- Presets: a three-column grid of thumbnails with the existing save, rename and delete actions. Thumbnails come from a
  new engine render (§7.3), requested only while the grid is visible.
- Each section header has a power switch (square, 20 px) bound to the section disable of §7.2. Develop has no
  parameter history; its only undo is the one-deep `Adopt`/`RestoreApplied` slot used by presets. A switch goes
  through `Adopt`, so one Ctrl+Z restores the previous state, and it displaces a preset's pending restore, as applying
  another preset does.
- Sliders: `TrackStops` — Temperature blue → neutral → amber; Tint green → neutral → magenta; Vibrance and Saturation
  grey → colour ramp; tone sliders dark → light; `ShowOriginNotch` on bipolar sliders. Values read as plain text and
  turn into a field on click.
- **Compare (R8):** the backslash toggle stays. Split and side by side use a cached "before" frame. Frames carry no
  tag and `SetCompareAsync` returns when the session accepts the mode, not when pixels arrive, so capture is a state
  machine in the canvas: (1) `SetComparing(true)` (`DevelopSessionCoordinator`) withholds slider changes; (2)
  `SetCompareAsync(Before)`; (3) frames are routed to the before bitmap, not presented, until the first frame with
  `!IsPreviewQuality` whose `DirtyRect` covers the viewport; (4) `SetCompareAsync(Off)` and `SetComparing(false)`;
  (5) presenting resumes with the next exact full frame. Any pan, zoom or parameter change during a capture re-arms it
  from step 2. Captures are debounced by 250 ms after the last change; until one completes, the before side shows the
  last valid cache dimmed. Each capture costs one identity composite plus one full develop re-render; that is
  accepted while a compare mode is on and costs nothing otherwise. Split draws the before frame left of a draggable divider
  with Before/After badges. Side by side lays the viewport out as two equal panes; the engine renders the right pane
  and the before frame is captured for the same pane size. The mode lives on `EditorDocument` (per document, not
  persisted).

## 7. Engine additions and canvas

### 7.1 Surround, checkerboard, pixel grid (`CanvasControl`)

- `OnPaintContent` fills the viewport with the surround colour, then the checkerboard inside the document rectangle
  only, then blits the frame.
- `ViewSettings` (which already holds `RulersVisible` and `GridVisible`) gains `Surround` (FollowTheme default, Black,
  DarkGrey, MediumGrey, LightGrey, Custom), `CustomSurround`, `CheckerSize` (Small 4, Medium 8, Large 16 device px)
  and `PixelGrid` (default on).
- Right-click on the surround (outside the document) opens a menu: surround choices with a check, "Custom colour…",
  "Pixel grid", "Rulers".
- Checkerboard follows the theme (dark squares in dark themes, light in light). Rulers read tokens.
- Pixel grid: above 800% zoom, 1-device-pixel lines on pixel boundaries in `OnPaintForeground`, contrast-adaptive.

### 7.2 Develop section disable (core and `.dfp`, R7)

- `DevelopParameters` gains `DisabledSections`, a flags enum over WhiteBalance, Tone, Presence, ToneCurve, Hsl,
  Detail, Effects, default `None`, serialised with `[JsonIgnore(Condition = WhenWritingDefault)]` and registered in
  `KnownDevelopParameterMembers`. Old files have no member and load as `None`; files without a disabled section
  re-save byte for byte.
- `DevelopCompositeProvider.PlanFor` skips a disabled section's stages; `IsIdentity` treats a disabled section as
  identity. Values are kept.
- Tests in `Darkraise.Tests`: an existing-schema `.dfp` re-saves byte for byte; a disabled section survives save and
  load; the plan omits a disabled section; the drift test passes.

### 7.3 Develop preset thumbnails (engine port, R9)

- `IDocumentDevelopPort` gains `RenderThumbnailAsync(DevelopParameters parameters, int maxSize, CancellationToken)`
  returning a small bitmap, with a default interface body returning null (as `SetPreviewAsync` does), so
  `FakeDevelopPort`, `RecordingDevelopPort` and `FaultingDevelopPort` keep compiling; the engine adapter
  (`EngineAdapters`) implements it, and the fakes gain an override only where a test needs thumbnails. The session keeps a downsampled source (built once per source revision); thumbnails are
  cached by (parameters, source revision, maxSize). Rendered off the UI thread, cancelled when the grid hides.
- Tests: core render over a synthetic raw, cache hit on repeat, cancellation.

### 7.4 Clipping (core and editor)

- **Core** (`I/Adjustments/`): `ClippingLimits` (shadow and highlight thresholds, default 0 and 255 on the 8-bit
  frame); `ClippingStats.From(ReadOnlySpan<int> bins…)` returning clipped fractions per channel at both ends;
  `ClippingMask.Compute(ReadOnlySpan<byte> bgra, int stride, int width, int height, ClippingLimits limits,
  Span<byte> flags)` writing one byte per pixel (bits: R, G, B high; R, G, B low). No native code; tests in the core
  suite.
- **Editor:** computed in the pump callback (§6.1). The overlay is a second retained bitmap built from the flags on the
  UI thread (red where any channel clips high, blue where any clips low). The Alt-drag map replaces the frame blit with
  a bitmap that is black except clipped pixels, coloured by their high-clipping channels (white for all three).
- **Display, Develop view only:** `O` (`ToggleClippingOverlay`, scope `Develop | TextEditSuppressed`, so typing an
  "o" in a preset name or a value field does not toggle it; added to
  `ExactlyTheseChords_AreLiveInDevelop`) toggles the overlay. Holding Alt while dragging Whites, Blacks or Exposure
  shows the map. The histogram triangles light when clipping exists, act as overlay switches and show the clipped
  percentage of the view.

### 7.5 Background progress

- The editor draws `OperationTracker.Running` in the overlay layer: a 2 px accent line along the canvas top and a
  capsule naming the operation with its percentage and a Cancel button; the status line shows the same with a 120 px
  bar. `EditorSessionOptions.DrawOperationProgress` (default true) lets a host draw its own.

### 7.6 Context bar

- After a selection is made (marquee, lasso, wand, Select All), a bar in the overlay layer floats centred under the
  selection's bounds, or above when there is no room, inside the viewport.
- Actions: Fill, Content-Aware Fill, Mask, Invert, Deselect, More (remaining Select commands), each an existing command
  id; an action whose feature is off is not built. Hidden during drags and in canvas-only mode;
  `EditorSettings.ShowContextBar` (default true).

### 7.7 Readouts, brush heads-up, brush picker

- **Readouts:** the canvas draws a plate (the `EditorMetrics` contrast colours: dark, 85% opacity, white tabular text)
  from `IToolController.Readout` (new, nullable), beside the cursor, inside the viewport, never under it. Marquee, crop
  and shape drags: W and H in the document's unit. Free transform: angle while rotating, W and H percent while scaling,
  X and Y while moving.
- **Right button with Brush, Pencil, Eraser, Clone, Healing:** a right press with Alt held starts the heads-up — drag
  sideways for size, vertically for hardness; a tinted disc with a hardness ring and a Size/Hardness/Opacity readout;
  release commits both to the tool options (no undo entry). A right press without Alt opens the brush picker on
  release if the pointer did not move past the drag threshold; a plain right drag does nothing.
- **Brush picker:** a popover anchored at the cursor (`Popover.AnchorRect`): stroke preview, Size and Hardness
  `ScrubField`s, six tip presets (hard round, three softness steps, square, speckle).

## 8. Workflow

### 8.1 Command search

- `Ctrl+F` (`CommandSearch`, Global scope, rebindable) opens a popover at the canvas's top centre, 560 px wide.
- Sources: every `CommandId` with `IsRegistered` and `CanExecute`; tools; the adjustment presets of §6.4. Titles from
  `EditorMenus` when the command has a menu row, else `CommandLabel.For`; chords from `Shortcuts.Effective`. Host
  commands appear when the host supplies a title through `EditorSessionOptions.CommandTitles`
  (`Func<CommandId, string?>?`).
- Matching: case-insensitive, word-prefix weighted, matched letters in bold; groups Adjustments, Tools, Commands; the
  last ten run commands rank first (`EditorSettings.RecentCommands`). Arrows move, Enter runs, Escape closes.

### 8.2 Rich tooltips

Rail tools, panel footer buttons, strip toggles and the capsule use `RichTooltip`. Retouch tools (Clone, Healing, Spot
Healing, Content-Aware Fill) add a small illustration. Other buttons keep plain tooltips with the chord appended.

## 9. Public surface and compatibility

- **Win32UI (additive):** `ScrubField` and builder; `Slider.TrackStops`, `ShowOriginNotch`; `Collapsible.HeaderSummary`,
  `HeaderSummaryContent`, `CollapsibleHeaderStyle.Caps`; `RichTooltip`.
- **Win32UI (additive):** also `Control.WantsShiftTabKey` (default `WantsTabKey`; §5.3).
- **Core (additive):** `DevelopParameters.DisabledSections` (omitted at default; old files unchanged on disk);
  `ClippingLimits`, `ClippingStats`, `ClippingMask`; the composite thumbnail render behind the Navigator (§6.2).
- **Editor ports:** `IDocumentDevelopPort.RenderThumbnailAsync` and the surface port's
  `RenderCompositeThumbnailAsync`, both with default bodies, so other implementers keep compiling.
- **Workspace:** `ImageEditorWorkspace.CanvasHost` (§5.6); `Canvas` unchanged.
- **`EditorSettings`:** the positional constructor is unchanged. New members are `{ get; init; }` with defaults —
  `Layouts`, `ActiveLayout`, `LayerThumbnailSize`, `ShowContextBar`, `RecentCommands` — and nested records normalise
  null as `PanelLayoutSettings` does, so source-generated JSON contexts round-trip them. `RecentCommands` is an
  `ImmutableArray<string>` whose init accessor normalises a default (`IsDefault`) array to empty, the hazard the
  settings records already document. `ViewSettings` gains the canvas members of §7.1 the same way, with
  `CustomSurround` stored as separate R, G and B byte members, the file's existing colour convention;
  `PanelLayoutSettings` gains `ActiveTabs`. Old settings files load with defaults (`LenientEnumConverter` for the
  enums).
- **`EditorStatus`:** `Hint`, `Modifiers`. **`EditorSessionOptions`:** `DrawOperationProgress`, `CommandTitles`.
  **`IToolController`:** `Readout` (default null), `HintFor(modifiers)` (default empty).
- **Command ids and scopes:** `CommandSearch` (Global, `Ctrl+F`), `ApplyLayout1`–`4` (Global, `Alt+1`–`4`),
  `CycleScreenMode` (Tool, `F`), `TogglePanels` (no table row; Tab handled by the canvas), `ToggleClippingOverlay`
  (Develop, `O`), `TogglePanelHistogram` (no chord). Each is mapped in `EditorFeatureMap.IsEnabled` (it throws on an
  unmapped id): search, layouts, screen modes, panels toggle → baseline; clipping → `Develop`; histogram toggle →
  `LayersPanel`. The Global ones and `O` are added to `ExactlyTheseChords_AreLiveInDevelop`.
- **Features (R6):** none added or removed. Context bar actions → their own features; adjustment presets →
  `AdjustmentLayers`; clipping, section disable, compare, preset thumbnails → `Develop`.
- **Consumers:** the modder needs no change (positional constructor and its feature subset unchanged). darkfoto, in a
  follow-up on its side: widen its settings section for the new members, show `Hint`, decide on
  `DrawOperationProgress`, and dock `workspace.CanvasHost` instead of `workspace.Canvas` to get the floating chrome
  (its `Canvas` property and the identity test can keep pointing at the `CanvasControl`).

## 10. Testing

- Test-first per task. No test creates a window outside the approved Automation collection.
- **Win32UI:** `ScrubField` display/editing states, drag threshold, step, Shift and Alt factors, click-to-edit, Escape
  revert, event order, fill geometry with `FillOrigin` and with null bounds, hidden TextBox not hit-visible;
  `Slider` gradient with stops and no accent fill, notch position; `Collapsible` summary only while collapsed and
  layout on `HeaderSummaryContent`; `RichTooltip` layout; `WantsShiftTabKey` lets Shift+Tab traverse while Tab goes to the control.
- **Core (portable, three operating systems):** `DisabledSections` byte-for-byte re-save of an existing file,
  round trip, plan omission, drift test; `ClippingStats` and `ClippingMask` at both limits per channel; develop
  thumbnail render, cache and cancellation; composite thumbnail render size, aspect and cancellation.
- **Editor:** rail grouping, corner marks, flyout; panel group rules (feature combinations, `ActiveTabs`), applied
  `Order` and `Visible`; icon strip, flyout reparenting and theme refresh, screen modes, Tab only with canvas focus;
  layouts save, apply, reset, chords; hints per tool and modifier; frame analysis bins and posting; histogram panel
  feature gating and `TogglePanelHistogram`; layer rows at three sizes, clip and link glyphs, thumbnail size changes;
  adjustment preset thumbnails and apply; Curves channel binding; Develop power switch goes through `Adopt` and one Ctrl+Z restores it; compare
  cache capture, invalidation, split divider, side-by-side panes; surround menu and `ViewSettings` round trip; checker
  follows theme; pixel grid threshold; overlay layer passes presses to the canvas; readout text and placement;
  right-button rules (Alt heads-up, click picker, drag ignored); context bar placement and feature filtering; command
  search sources, ranking, feature filtering, host titles; progress drawing on and off; every new command id mapped
  in `EditorFeatureMap`.
- **Surface rules:** square icon-only buttons; `EditorMetricsUsageTests` (§4.2).
- **Updated deliberately, each change citing this spec:** `EditorSurfaceConsistencyTests`, `PanelRegionTests`,
  `PanelRegionInsetTests`, `LayersPanelViewTests`, `DevelopPanelSurfaceTests`, `ValueFieldTests`, `ControlRowTests`,
  `HistogramPainterTests`, `ToolRailViewTests`, `CompareBadgeTests`, `CanvasControlTests`,
  `ShortcutScopeInventoryTests`.

## 11. Demos, captures and order of work

**Demos.** Entries for `ScrubField`, slider track stops and notch, collapsible summary and caps header, rich tooltip.
"Image Editor: Surfaces" gains states: rail flyout, surround menu, readouts (marquee, transform, brush heads-up),
clipping map and overlay, command search, context bar, layouts menu, icon-strip panels, compare split and side by
side, brush picker.

**Captures.** Every task with a visual change: `tools/capture.sh --mode dark,light` of the affected pages and states,
opened and looked at before the task is reported done. The final task captures every state, compares them with the
mockup boards, and captures the editor once under a non-Neutral surface palette.

**Branch.** `feat/editor-redesign` from `master` (spec committed at `37faff7c`).

**Tasks, in order:**

1. Win32UI: `ScrubField`, `Slider.TrackStops`/`ShowOriginNotch`, `Collapsible` summary and caps style, `RichTooltip`;
   demo entries.
2. `EditorMetrics`, square-button and literal-size rules, token-driven painting, `EditorGlyphs`.
3. Tool rail (§5.1).
4. Options strip with scrub fields; status hints (§5.2, §5.5).
5. Panel headers and summaries, Layers/History group, applied order and visibility (§5.3).
6. Icon strip, flyouts and screen modes (§5.3).
7. Saved layouts (§5.4).
8. Canvas overlay layer, zoom capsule, surround, checkerboard, pixel grid (§5.6, §7.1).
9. Core clipping types and frame analysis in the pump (§7.4 core, §6.1).
10. Histogram, Navigator (with the engine composite thumbnail) and Info panel (§6.2).
11. Layer rows, thumbnail sizes, drag feedback (§6.3).
12. Adjustment tiles and Curves in Properties (§6.4).
13. Adjustment presets with thumbnails (§6.4).
14. Develop section disable in core and `.dfp` (§7.2).
15. Develop preset thumbnail render in the engine port (§7.3).
16. Develop visuals: histogram, preset grid, power switches, tracks, values (§6.5).
17. Develop compare: cached before frame, split, side by side (§6.5).
18. Clipping display in Develop (§7.4 editor and display).
19. Readouts, brush heads-up, brush picker (§7.7).
20. Background progress (§7.5).
21. Context bar (§7.6).
22. Command search (§8.1).
23. Rich tooltips across the editor (§8.2).
24. Demo page states, README, CHANGELOG, final capture review.

**Done** when `tools/test.sh --project all` is green, `tools/warnings.sh core` and `win32ui` add nothing, the final
captures were reviewed, and every register row is done or deferred with a reason.

## 12. Register rows

| Row | Closed by | Acceptance |
|---|---|---|
| 1 | Tasks 1 to 24 | the final capture review (§11) finds each board's intent on screen, except what §13 defers |
| 2 | Task 2 | square-button surface test |
| 3 | Task 2 | `EditorMetrics` values (§4.2) and `EditorMetricsUsageTests` |
| 4 | Task 3 | rail tests |
| 5 | Tasks 1, 4 | `ScrubField` tests; the strip uses scrub fields |
| 6 | Tasks 9, 10 | frame analysis and histogram panel tests |
| 7 | Task 11 | layer row tests |
| 8 | Tasks 1, 5 | collapsible summary tests; panel group tests |
| 9 | Task 8 | capsule in the overlay layer, square buttons |
| 10 | Task 12 | tile and Curves channel tests |
| 11 | Tasks 14 to 17 | section disable, thumbnail render, Develop visuals and compare tests |
| 12 | Tasks 8, 24 | surround menu and checker tests; capture under a non-Neutral palette reads correctly |
| 13 | Task 19 | readout tests |
| 14 | Task 4 | hint tests |
| 15 | Tasks 9, 18 | clipping core and display tests |
| 16 | Tasks 1, 23 | `RichTooltip` tests; rich tooltips on rail and footers |
| 17 | Task 6 | icon strip and screen mode tests |
| 18 | Task 20 | progress drawing tests |
| 19 | Tasks 2, 24 | motion tokens used; zero under reduced motion |
| 20 | Task 8 | checker and pixel grid tests |
| 21 | Task 11 | thumbnail size and drag feedback tests |
| 22 | Task 19 | right-button and picker tests |
| 23 | Task 2 | glyphs present; focus ring on new controls |
| 24 | Task 21 | context bar tests |
| 25 | Task 7 | layout tests |
| 26 | Task 13 | preset tests |
| 27 | Task 22 | command search tests |

## 13. Out of scope

- A scoped theme override in Win32UI (R2).
- Capture data in Develop and a white balance picker tool (R10); the mockup's "ISO 200 · 35 mm · ƒ/2.8" row and the
  Develop rail's picker are not built.
- A canvas hover preview of presets (R9).
- Clipping display outside Develop (Levels can reuse `ClippingMask` later).
- New adjustments, tools or editing features beyond those named; preset tables are small built-ins, not a file format.
- darkfoto's adoption changes (§9) and any modder change.

## 14. Review resolution

Fable review of `37faff7c`, 23 findings. Each was resolved in this revision:

| Finding | Resolution |
|---|---|
| 1 `J` cannot share a chord | overlay on `O` (§7.4); inventory test updated |
| 2 power switch is a core and format change | §7.2, own task 14, omitted at default (R7) |
| 3 Tab and F scope | F in `Tool` scope; Tab handled by the canvas, no table row (§5.3) |
| 4 histogram had no view-resolution path | frame analysis in the pump (§6.1) |
| 5 clipping mask undefined | signatures, thread and paint defined (§7.4) |
| 6 capture data missing in engine | dropped (R10) |
| 7 compare needs two pictures | cached before frame, mode on `EditorDocument` (§6.5, R8) |
| 8 preset thumbnails have no seam | CPU-side adjustment thumbnails; engine develop thumbnails (§6.4, §7.3); no hover (R9) |
| 9 `EditorSettings` is positional | init members, nested normalisation, canvas members in `ViewSettings` (§9) |
| 10 `ScrubField` composition and names | two states, real `NumberInput` members (§4.1) |
| 11 Develop rail names missing tools | Crop, Hand, Zoom (§5.1, R10) |
| 12 new ids and feature-map throw sites | scopes, mappings and `TogglePanelHistogram` listed (§9) |
| 13 task 9 depended on task 12 | clipping core moved to task 9 |
| 14 tasks too large | panel work split into tasks 5 to 7; presets 13; progress, context bar, picker separate |
| 15 Layers/History group undefined | keyed by `LayersPanelId`, `ActiveTabs`, feature cases (§5.3) |
| 16 literal-size rule undefined | file set, patterns, opt-out, test name (§4.2) |
| 17 `HoverCard` is not a 500 ms tooltip | `RichTooltip` fills a plain `Tooltip` (§4.1) |
| 18 floating chrome had no host | `CanvasHostView` overlay layer; flyout theme refresh (§5.6, §5.3) |
| 19 sizes grew against R5 | column stays 280; rows 24/30/48 (§4.2) |
| 20 Neutral already default | row 12 acceptance changed to a non-Neutral capture (§12) |
| 21 right-button ambiguity | Alt heads-up, click picker, drag ignored (§7.7) |
| 22 invalidation and off-ramp buttons | `HeaderSummaryContent` layout rule; explicit sizes and `IconSize` (§4.1, §4.2) |
| 23 thumbnail size cost | settings-driven field, re-render accepted, 64 for large (§6.3) |

Round 2 at `84e4aa3a`: the resolutions above were verified against the code; twelve further findings were resolved in
place: `CanvasHost` beside an unchanged `Canvas` (§5.6, §9); `WantsShiftTabKey` (§5.3); frame analysis on the
callback outside the gate, preview frames skipped, 2 ms budget (§6.1); the before-frame capture state machine and its
cost (§6.5); the power switch through the `Adopt` slot (§6.5); `O` with `TextEditSuppressed` (§7.4); the Navigator's
composite thumbnail render (§6.2); default port bodies (§7.3); premultiplication around `ProcessRow` (§6.4);
`ScrubFieldSize` (§4.1); `Controls/` in the literal-size scan (§4.2); `RecentCommands` and `CustomSurround`
representation (§9).

## 15. Errata from the plan (2026-10-15)

The implementation plan (`docs/superpowers/plans/2026-10-15-editor-redesign.md`) deviates from this spec as follows; where they differ, the plan governs.

- §11, §12: the "Task N" numbers here count the plan's original 24 tasks; the plan splits them into 91 (1 → 1-5, 2 → 6-8, 3 → 9-10, 4 → 11-13, 5 → 14-16, 6 → 17-20, 7 → 21-23, 8 → 24-27, 9 → 28-30, 10 → 31-38, 11 → 39-43, 12 → 44-48, 13 → 49-52, 14 → 53-55, 15 → 56-57, 16 → 58-63, 17 → 64-68, 18 → 69-72, 19 → 73-77, 20 → 78-80, 21 → 81-83, 22 → 84-86, 23 → 87-88, 24 → 89-91).
- §4.2: the literal-size scan ignores a lone `0`, and the public `…Px` constants stay as `// metrics-exempt` aliases of their `EditorMetrics` members, because darkfoto reads `ToolRailView.RailWidthPx`.
- §5.2: the options strip gains the undo binders it lacked; the "existing undo binders" did not cover every slider-and-field pair.
- §5.3: `F` (`CycleScreenMode`) is bound in the table's tool scope, `ShortcutScope.Canvas | ShortcutScope.TextEditSuppressed`, the private `ShortcutTable.Tool` constant; there is no `ShortcutScope.Tool` member.
- §5.3: the icon-strip flyout's theme refresh relies on `Popover.OnThemeChanged`, which already refreshes its own `Content`; the editor cannot call `ContainerControl.RefreshThemeTree`, which is internal to Win32UI.
- §5.5: `CreateView()` gains a docked status line, exposed as `ImageEditorWorkspace.StatusLine` (`StatusLine(Panel Root, IDisposable Attachment)`, built by `StatusLineView.Build`), a public addition beyond §9's list.
- §6.1: the frame-analysis timing test (`Category=Timing`) runs in Release only.
- §6.2: the column's Histogram panel is hidden in the Develop view, where the Develop panel shows its own histogram; outside Develop it also gets an icon in icon-strip mode.
- §5.4, §6.2: the Histogram also leads the Retouch and Develop built-in orders, and an order saved before it existed gains it at the top: a saved order's missing panels that lead the default order are prepended, any other missing panel is still appended.
- §6.3: Win32UI `TreeView` gains protected drag hooks (`IsDraggingNodes`, `DraggedNodes`, `PendingDrop`, `PointerPosition`, `RowBounds`, `PaintDropIndicator`) for the Layers drag feedback, additive and beyond §9's Win32UI list.
- §6.4: Invert has a single `Default` preset; every other kind has `Default` plus three looks.
- §6.5, §7.4: the clipping triangles are the Develop histogram's own corner triangles, lit in the overlay's red and blue, and they are the overlay switch; there is no separate triangle row.
- §7.6: `CommandId.ContentAwareFill` is added (feature `ContentAwareFill`, no chord, no menu row); Content-Aware Fill had no command id, only a source inside the Fill dialog.
- §7.7: the X and Y readout while moving is on the Move tool; Free Transform has no drag-to-move. Reversed on 2026-10-16 (register row 31): a drag inside the Free Transform frame, away from every handle, moves it and reads X and Y in the ruler unit, as §7.7 first said.
- §7.7: the brush picker's tips are four round softness steps; the engine has no square or speckle tip (`BrushTypes.cs`).
- §7.1, §7.7: a right press outside the document rectangle opens the surround menu whatever the tool, Alt held or not; inside it, the brush right-button rules apply.
- §8.1: command search is a card in the canvas overlay layer, not a `Popover` window, and popup states (command search, brush picker, flyouts) are reviewed in the running demo, because a capture renders only the window's own tree (`Window.CaptureClient`).
- §9: darkfoto's follow-up also docks the new panel icon strip (`ImageEditorWorkspace.IconStrip`) and updates its tests that pin the strip; its `DevelopUndoTests` and `DevelopHoverLifetimeTests` keep working through `DevelopPanelViewDriver.PresetListForTest`, now a compatibility list over the preset grid, and only its `DevelopPresetCheck` (GuiVerify, which finds the list by name and clicks it with real input) moves to the tiles.
