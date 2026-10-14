# Embedded image editor — visual redesign

**Execution strategy:** sequential — most editor parts touch the same hubs (`ImageEditorWorkspace`, the
`EditorSettings` records, the "Image Editor: Surfaces" demo page, `CHANGELOG.md`, the surface-consistency tests), so
parallel waves would collide.

**Approach:** shared controls in Win32UI, imaging-specific work in the editor (owner ruling R2, §2).

**Written 2026-10-14** in conversation with the owner, from mockups on a design canvas
(https://claude.ai/artifact/9uAudgBTMqT2XcHtVawGzr; local copy `.superpowers/handoff/editor-canvas/project/`) and a
code map of darkraise-framework at `8555fbcb` (`master`). Every design section (§4 to §9) was presented in chat and
approved by the owner.

**Register.** `docs/superpowers/registers/2026-10-14-editor-redesign.md`, rows 1 to 27; §12 maps each row to the
section and task that close it.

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
| R1 | One combined spec and plan for all 27 register rows (asked: foundation first, panels first, canvas first, or one spec). |
| R2 | Reusable controls go into Win32UI with demo entries; imaging-specific work stays in the editor; neutral chrome comes from the existing Neutral surface palette chosen by the host. Rejected: editor-only (no reuse), and a scoped token override (changes how every control reads tokens). |
| R3 | Sequential execution. |
| R4 | Icon-only buttons are square. |
| R5 | Components are smaller than today's, about 10 to 15 percent, because Win32UI's app zoom scales the whole UI. |
| R6 | No `EditorFeatures` flag is added or removed; each new piece follows the flag of the feature it serves (§9). |

## 3. What exists today

From the code map (paths under `src/Darkraise.Win32UI/` = W, `src/Darkraise.Imaging.Editor/` = E):

| Area | State | Where |
|---|---|---|
| Theme tokens | process-wide, no local override; `SurfacePalette.Neutral` exists | W `Theming/ThemeTokens.cs`, `ThemeManager.cs`, `SurfacePalette.cs` |
| Slider | 4 px track in `HoverStepFor(HostSurface)`, accent fill, bipolar via `FillOrigin`; no gradient | W `Controls/Slider.cs` (`PaintTrackAndThumbHorizontal`) |
| Number fields | `NumberInput` steps by key, wheel, chevrons; no drag-to-scrub; editor `ValueField` wraps it | W `Controls/NumberInput.cs`, E `Controls/ValueField.cs`, `ControlRow.cs` |
| Undo for drags | `AdjustmentScrubBinder`, `LayerOpacityScrubBinder` collapse a drag to one entry | E `Panels/` |
| Rich tooltip | `HoverCard` takes any content; `Tooltip.OpenDelay` 500 ms | W `Controls/Tooltip.cs`, `HoverCard.cs`, `Popover.cs` |
| Icons | Lucide `IconKind` (generated, do not hand-edit); custom glyphs through `CustomIconPainter` | W `Controls/IconKind.cs`, `CustomIconPainter.cs` |
| Icon-only button | `Button` with icon and no text measures square at its height (Sm 24, Md 32) | W `Controls/Button.cs`, `ButtonSize.cs` |
| Density | global axis; the editor uses literal sizes instead | W `Theming/DensityMetrics.cs` |
| App zoom | levels −8..+8, factor 1.2^level, re-layout and re-rasterise | W `Core/AppZoom.cs`, `UiZoom.cs` |
| Motion | `MotionSettings` mirrors the OS setting; durations zero under reduced motion | W `Theming/MotionSettings.cs` |
| Focus | `Control.IsFocusVisible` (keyboard only), `FocusRing.Default` | W `Controls/Control.cs`, `Graphics/FocusRing.cs` |
| Point popovers | `Popover.AnchorRect`, `ContextMenu.Show(x, y)` | W `Controls/Popover.cs`, `ContextMenu.cs` |
| Tool rail | 40 px `StackPanel`, 32 px ghost buttons, variants by right-click `ContextMenu`, active tool `ButtonVariant.Primary` | E `ToolRailView.cs`, `Tools/ToolManager.cs` (`BuildRail`) |
| Options strip | per-tool builders; slider 72 + field 56, choice 92 | E `ToolOptionsBarView.cs` |
| Panel column | `DockPane` 280 (min 220) with an `Accordion` of `Collapsible`s; order fixed in `Build`; `PanelLayoutSettings.Order` stored but never applied; `Visible` unused | E `PanelRegionView.cs`, `PanelLayoutController.cs`, `EditorSettingsRecords.cs` |
| Layers rows | 32 px (`ControlHeight`), 16 px thumbnail and mask squares; `ClipsToBelow` and `MaskLinked` in `LayerRowInfo` but never painted | E `Panels/LayersPanelView.cs` (`PaintLayerRow`), `LayersPanelViewModel.cs` (`ThumbnailMaxSize = 32`) |
| Histogram | luma bars only, in Curves and Levels backdrops; `HistogramData` carries R, G, B | E `Panels/HistogramPainter.cs`; `src/Darkraise/Imaging/Adjustments/HistogramService.cs` |
| Adjustments | `WrapPanel` of nine text buttons (`AdjustmentDefaults.Tier1`) | E `Panels/AdjustmentsPanelView.cs` |
| Properties Curves | 200 × 200 plot; `CurvesEditorState` has Composite, R, G, B but no channel switcher | E `Panels/PropertiesPanelView.cs`, `CurveEditorControl.cs`, `CurvesEditorState.cs` |
| Develop | presets `ListBox`, collapsible sections, sliders with `FillOrigin = Neutral`; no histogram; before/after is a toggle (`ToggleDevelopCompare`, backslash) and a badge | E `Panels/DevelopPanelView.cs`, `DevelopCommandRegistrar.cs` |
| Canvas | checkerboard (#606060/#4C4C4C, 8 px) across the whole viewport; rulers #333333/#9A9A9A/#C8C8C8; ants, grid, guides, tool overlay, compare badge; no surround, no pixel grid, no readout | E `Canvas/CanvasControl.cs`, `RulerControl.cs`; `src/Darkraise/Imaging/Viewports/RenderDirector.cs` |
| Status | `Message`, `ZoomPercent`, `Document`; no per-tool hints; modifiers known to `CanvasControl.Modifiers.Current` | E `EditorStatus.cs` |
| Commands | `CommandId` enum, `IsRegistered`/`CanExecute`, `CommandLabel.For`, `Shortcuts.Effective`, `EditorMenus.Build` | E `Input/` |
| Long operations | `OperationTracker.Running` (name, fraction, phase, cancel), background; nothing in the editor draws it | E `OperationTracker.cs`, `InpaintRunner.cs` |
| Clipping | nothing computes clipped masks or percentages | — |

Default chords taken today that the design must avoid: `Ctrl+K` (Preferences), `J` (Spot Healing, tool scope),
`\` (Develop compare), `R` (Develop crop), `Ctrl+H` (extras), `Ctrl+;`, `Ctrl+'`. Free and used below: `Ctrl+F`,
`Alt+1` to `Alt+4`, `F`, `Tab`, `J` in Develop scope.

## 4. Foundation

### 4.1 Win32UI controls

Each ships with a demo entry in `samples/Darkraise.Win32UIDemo/Demos/*Demos.cs` (`ComponentDemos.Section`, code
popover) and tests in `Darkraise.Win32UI.Tests` that create no window.

**`ScrubField`** (new, `W/Controls/ScrubField.cs`, derives from `NumberInput`, with a `ScrubFieldBuilder`):

- Paints `Label` inside on the left in `ForegroundMuted` and the formatted value on the right with tabular figures;
  `Unit` is appended to the value text (`48 px`).
- A fill from the range's left edge, or from `FillOrigin` when set, to the value's position: `Primary.Base` at about
  14% alpha with a 1 px `Primary.Base` edge at the value end. No fill when `Minimum == Maximum`.
- Pointer: a press and a horizontal move beyond the system drag threshold starts a scrub; the value changes by
  `Step` per `ScrubPixelsPerStep` (default 4 px), Shift multiplies by 10, Alt divides by 10; the cursor is
  `SizeWE` while hovered. A press and release without a drag enters text editing with the text selected; Enter
  commits, Escape reverts and leaves editing.
- Keyboard: arrows step by `Step` (Shift ×10) while focused; wheel steps while focused, as `NumberInput` does.
- Events: `ScrubStarted`, `ValueChanged` (each step), `ScrubCompleted(committed)`; Escape during a scrub restores the
  start value and raises `ScrubCompleted(false)`.
- States: hover border `BorderHover`; scrubbing border and fill one step stronger; editing shows no fill;
  disabled at the shared disabled dim; keyboard focus draws `FocusRing.Default` only when `IsFocusVisible`.
- Sizes: `Sm` 22 px, `Md` 26 px; width is set by the caller or stretches.

**`Slider.TrackStops`** (`IReadOnlyList<GradientStop>?`, default null) and **`Slider.ShowOriginNotch`** (bool):

- With `TrackStops` set, the track is painted with `FillRoundedRectGradient` from the stops and no accent fill is
  drawn; the thumb keeps its colour. With `ShowOriginNotch` and `FillOrigin` set, a 1 × 10 px notch in `BorderHover`
  marks the origin.
- Setters invalidate (paint only: `Invalidate()`).

**`Collapsible.HeaderSummary`** (`string?` and `Control? HeaderSummaryContent`) and **`CollapsibleHeaderStyle.Caps`**:

- The summary is right-aligned in the header in `ForegroundSubtle`, shown only while collapsed.
- `Caps` draws the title at the small type step, upper case, letter-spaced, `ForegroundMuted`.

**Rich tooltip layout** (`W/Controls/RichTooltip.cs`, a content builder for `HoverCard`): title (semibold), an
optional shortcut chip (monospace, bordered), one line of description in `ForegroundMuted`, and an optional
illustration `Control`. Width 264 px.

### 4.2 Editor-wide rules

**`EditorMetrics`** (new, `E/EditorMetrics.cs`): the single home of the editor's pixel sizes; every view reads from
it, and a test fails on a literal size in an editor view outside it (§10).

| Metric | Value |
|---|---|
| Options strip height | 36 |
| Rail width / tool slot | 40 / 30 (square) |
| Icon-only button in strips and panels | 24 (square) |
| Small icon-only button (tabs, eye, power) | 20 (square) |
| Panel column default / minimum width | 288 / 220 |
| Panel header height | 30 |
| Field and combo height | 22 |
| Layer row (small / medium / large) | 26 / 34 / 52 |
| Layer thumbnail (medium) | 32 × 24 |
| Develop slider row | 24 |
| Ruler thickness | 16 |
| Status line height | 22 |
| Glyph size in buttons | 16 (14 in small buttons) |

Global density and the font ramp stay the host's; app zoom scales all of these.

**Square icon-only buttons** everywhere in the editor (R4); a surface test asserts width equals height for every
icon-only button in the rail, strips, panels, popovers and capsule.

**Token-driven painting.** Rulers, guides, the compare badge, readouts and the checkerboard read theme tokens or the
canvas settings of §7, never literal colours. The exceptions are colours that must contrast with any image rather
than with the theme: guide cyan, the ants' black and white, and the readout plate (§7.3); they become named constants
in `EditorMetrics`.

**Neutral chrome.** The demo's editor pages and darkfoto select `SurfacePalette.Neutral`; the README recommends it
for imaging hosts. The editor never forces a palette.

**Imaging glyphs** (`E/EditorGlyphs.cs`, through `CustomIconPainter`): Clone Stamp, Healing, Content-Aware Fill,
Dodge, Burn, Straighten, Quick Mask, and the nine adjustment glyphs of §6.3. 24-unit design grid, 1.5 px stroke at
16 px, coordinates chosen so strokes land on whole device pixels at 100%.

**Focus and motion.** New controls honour `IsFocusVisible`. Durations are the existing motion tokens, not new
numbers: panel collapse and hover use the State and Micro durations (150 and 90 ms), popovers and flyouts the Open
duration (180 ms) as `Popover` already does, tooltips keep the 500 ms delay; all are zero under reduced motion
(`MotionSettings`). The mockup's 120/80/100 ms figures were illustrative.

## 5. Editor chrome

### 5.1 Tool rail (`ToolRailView`, `ToolManager.BuildRail`)

- New order, grouped by hairline separators (18 px, `BorderSubtle`): Move | Marquee, Lasso, Wand | Crop | Brush,
  Eraser, Gradient | Healing, Clone | Type, Shapes | Eyedropper, Hand, Zoom. This moves Gradient up beside the
  painting tools and Shapes up beside Type (today `BuildRail` places Gradient after Type and Shapes after
  Eyedropper); shortcuts are unchanged.
- A slot holding variants draws a 5 px corner triangle in `ForegroundSubtle`. Long press (400 ms) or right-click
  opens a flyout (`Popover` beside the slot) listing each variant with its glyph and shortcut; picking one makes it
  the slot's tool. The existing variant behaviour and tooltips are kept.
- Active tool: `Tokens.Surface3` fill, `Foreground` icon, a 2 × 14 px accent bar at the rail's left edge. Hover:
  one step above the rail surface (`HoverStepFor`).
- Foot of the rail: foreground and background chips (17 px, overlapping), swap and reset buttons (16 px), then Quick
  Mask. The chips open the existing colour picking of the Color panel when the `ColorPanel` feature is on; without it
  they still show the colours and swap and reset still work.
- In Develop view the rail shows only Crop, Straighten, White balance picker, Hand and Zoom.

### 5.2 Options strip (`ToolOptionsBarView`)

- Tool chip kept. Every slider-and-field pair becomes one `ScrubField` (`Sm`), wired to the existing undo binders
  through `ScrubStarted`/`ScrubCompleted`.
- Brush, Eraser, Clone and Healing show a 22 px tip preview painted from size and hardness.
- Selection modes become square icon buttons in a segmented group.
- Right end: the panel-layout button (§5.4) and the Edit/Develop switch. The switch keeps its command ids and
  behaviour; its labels become "Edit" and "Develop" with glyphs.
- In Develop view the strip shows view mode (single, split, side by side; §6.4), the clipping toggle (§7.5), Reset and
  Edit in Editor.

### 5.3 Panel column (`PanelRegionView`)

- Default width 288. Headers use `CollapsibleHeaderStyle.Caps` and `HeaderSummary`:

  | Panel | Summary when collapsed |
  |---|---|
  | Histogram | "R G B" under the cursor, else the document size |
  | Layers | "N layers · active name" |
  | History | the last step's name |
  | Color | foreground swatch and hex |
  | Properties | "active name · kind" |
  | Adjustments | "Adds a layer" |

- Layers and History share one tab group (two tabs in one header). The other panels stay collapsibles.
- **Icon strip mode:** the column folds into a 40 px strip of square panel icons; clicking one opens that panel as a
  280 px flyout beside the strip, closed by Escape, a click outside or the icon again. An expand button returns to
  the column.
- **Screen modes:** `F` cycles standard → panels as icons → canvas only (rail, strip and panels hidden). `Tab` hides
  and restores all panels while the canvas has keyboard focus; elsewhere Tab keeps moving focus. Both are new command
  ids with default chords in the canvas scope.
- `PanelLayoutSettings.Order` is applied in `Build`, and `Visible` hides a panel; both were stored but unused.

### 5.4 Saved layouts

- `EditorSettings` gains `Layouts` (name → `PanelLayoutSettings` plus the icon-strip flag) and `ActiveLayout`.
- Built-ins: Painting, Retouch, Develop, Compact (icon strip). They cannot be deleted; "Reset <name>" restores one.
- The layout button opens a menu: the layouts with check and chord (`Alt+1` to `Alt+4` for the built-ins), then
  "Save current layout…" (a name prompt through the existing `TextPromptDialog`), "Reset <active>", "Manage layouts…"
  (rename and delete user layouts).
- Changing panels while a layout is active updates that layout (Photoshop's behaviour).

### 5.5 Status line (`EditorStatus`)

- New `Hint` (string) and `Modifiers` (flags). Each tool controller provides `HintFor(modifiers)`; the canvas's
  existing modifier state updates it live. Hints describe what the next drag does with the held keys (board Hud).
- The editor's own status line (when the host uses `CreateView()`) shows the hint with Shift, Ctrl and Alt chips, the
  held ones in the accent's soft fill; hosts that mirror the status get `Hint` and `Modifiers` as data.

### 5.6 Zoom capsule

A capsule at the canvas's bottom right: zoom out, percentage, zoom in, Fit, 1:1, all square buttons, on a
translucent `SurfaceOverlay` plate. `EditorStatus.ZoomPercent` stays for hosts.

## 6. Panels

### 6.1 Histogram, Navigator, Info (new panel, first in the column)

- `HistogramPainter` gains an RGB mode: three channels as filled areas (screen-blended in dark themes) plus a luma
  line. Curves and Levels backdrops keep luma.
- The panel computes the composite histogram at view resolution, throttled to the frame pump, at preview quality
  while a drag is live. Info row: size, bit depth, profile, and the colour under the cursor.
- Tabs (square icon buttons): Histogram; Navigator (document thumbnail with the view rectangle, draggable to pan);
  Info (colour under the cursor, selection size and position).
- Follows the `LayersPanel` feature (R6).

### 6.2 Layers (`LayersPanelView`, `LayersTreeView`, `LayersPanelViewModel`)

- Medium rows 34 px with 32 × 24 thumbnails; `ThumbnailMaxSize` follows the largest size in use.
- Mask thumbnail beside the layer thumbnail; a link glyph between them when `MaskLinked`; a clip arrow before the
  thumbnail when `ClipsToBelow`.
- Second line: blend mode and opacity, "hidden" when hidden, "Group · N layers" for groups. Adjustment layers show
  their adjustment glyph instead of pixels.
- Thumbnail size small, medium, large (`EditorSettings.LayerThumbnailSize`), from the panel menu.
- Drag: the dragged row lifts (shadow, `Surface2`), its slot dims to 35%, a 2 px accent line with a ring marks the
  drop gap; dropping into a group outlines the group.
- The opacity row above the tree becomes a blend combo and an Opacity `ScrubField`.

### 6.3 Adjustments and Properties

- Adjustments: the nine `Tier1` kinds as glyph tiles (three columns, 54 px, glyph over label). Each tile still invokes
  its command id.
- Right-clicking a tile, or a long press on it, shows a row of preset thumbnails under the grid, rendered
  from the active layer at thumbnail size; hovering a thumbnail previews it on the canvas; clicking adds the
  adjustment layer with that preset. Presets: a built-in table of about four per adjustment in
  `AdjustmentDefaults` (Default plus three looks).
- Properties, Curves: channel buttons Composite, Red, Green, Blue bound to `CurvesEditorState.ActiveChannel`; the plot
  fills the panel width; luma histogram backdrop; gradient bars on both axes; Input and Output `ScrubField`s for the
  selected point; footer: clip to layer below, visibility, reset, delete.

### 6.4 Develop (`DevelopPanelView`)

- Histogram (RGB) at the top with clipping triangles (§7.5) and capture data (ISO, focal length, aperture, shutter,
  exposure compensation) when the raw metadata has them; otherwise the size and bit depth.
- Presets: a three-column grid of thumbnails rendered from the raw preview, with the existing save, rename and delete
  actions on its context menu.
- Each section header has a power switch (square, 20 px) that disables the section's settings for preview and export
  without losing them; switching is one undo step. The task's first step checks whether the develop settings record
  already carries a per-section enable. If it does not, the task adds one to the record with "enabled" as the default
  and as the value assumed when a saved file has none. Because that touches the persisted develop settings, the task
  includes a round-trip test of an older `.dfp` file.
- Sliders: `TrackStops` — Temperature blue → neutral → amber; Tint green → neutral → magenta; Vibrance and Saturation
  grey → colour ramp; tone sliders dark → light; `ShowOriginNotch` on bipolar sliders. Values read as plain text and
  turn into a field on click.
- Before and after: the backslash toggle stays; a split mode adds a draggable vertical divider and Before/After
  badges; side-by-side shows both at half width. The view mode is per document.

## 7. Canvas and engine

### 7.1 Surround and checkerboard (`CanvasControl`)

- `OnPaintContent` fills the viewport with the surround colour, then paints the checkerboard inside the document
  rectangle only, then blits the frame.
- `EditorSettings.Canvas.Surround`: FollowTheme (default; the theme's sunken surface), Black, DarkGrey, MediumGrey,
  LightGrey, Custom (colour).
- Right-clicking the surround (outside the document) opens a menu: the surround choices with a check, "Custom
  colour…", then "Pixel grid" and "Rulers" toggles.
- Checkerboard follows the theme (dark squares in dark themes, light in light) with `CheckerSize` small, medium,
  large (4, 8, 16 device px).
- Rulers read tokens.

### 7.2 Pixel grid

Above 800% zoom, 1-device-pixel lines on pixel boundaries in `OnPaintForeground`, contrast-adaptive (dark over light
pixels and light over dark), toggled by `EditorSettings.Canvas.PixelGrid` (default on).

### 7.3 Readouts

- A readout plate (dark, 85% opacity, white tabular text, theme-independent so it reads on any image) is drawn by the
  canvas from data the active tool controller returns (`IToolController.Readout`), placed beside the cursor and kept
  inside the viewport, never under the cursor.
- Marquee, crop and shape drags: W and H in the document's unit. Free transform: angle while rotating, W and H percent
  while scaling, X and Y offset while moving.
- Brush heads-up: Alt + right-drag with Brush, Eraser, Clone or Healing changes size horizontally and hardness
  vertically; the tip previews as a tinted disc with a hardness ring and a Size/Hardness/Opacity readout; releasing
  commits both to the tool options (one change each, no undo entry).

### 7.4 Background progress

- The editor draws `OperationTracker.Running`: a 2 px accent line along the canvas top and a capsule naming the
  operation with its percentage and a Cancel button; the status line shows the same with a 120 px bar.
- `EditorSessionOptions.DrawOperationProgress` (default true) lets a host that draws its own turn this off.

### 7.5 Clipping

- **Engine (portable core, `src/Darkraise/Imaging/Adjustments/`):** `ClippingStats.From(HistogramData)` returns the
  shadow and highlight clipped fraction per channel from the end bins. `ClippingMask.Compute(buffer, limits)` returns
  per-pixel flags (R, G, B above the highlight limit; R, G, B below the shadow limit) for a preview buffer. No native
  code (`CorePortabilityTests`); tested in the core suite.
- **Display, Develop view only in this spec:**
  - `J` in the Develop shortcut scope toggles an overlay: red where highlights clip, blue where shadows clip. The scope
    shadows the tool chord `J` only while Develop view is active; the plan's first step for this task confirms that
    scope precedence works this way and stops if it does not.
  - Holding Alt while dragging Whites, Blacks or Exposure shows the clipping map: black, with clipped pixels lit in
    the colour of the clipping channels (white for all three).
  - The histogram's triangles light when clipping exists, act as the overlay's switches, and show the clipped
    percentage beside them.
- The mask is computed at preview resolution off the UI thread and repainted with the preview.

### 7.6 Context bar

- After a selection is made (marquee, lasso, wand, Select All), a bar floats centred under the selection's bounds, or
  above when there is no room, inside the viewport.
- Actions: Fill (Fill feature), Content-Aware Fill (ContentAwareFill feature), Mask (LayerMasks feature), Invert,
  Deselect, More (a menu of the remaining Select commands). Each action is a command id that already exists; an
  action whose feature is off is not built.
- Hidden during any drag and in canvas-only mode; `EditorSettings.ShowContextBar` (default true).

### 7.7 Brush picker

Right-click on the canvas with Brush, Pencil, Eraser, Clone or Healing opens a popover anchored at the cursor
(`Popover.AnchorRect`): a stroke preview, Size and Hardness `ScrubField`s, and six tip presets (hard round, three
softness steps, square, speckle). Other tools keep right-click free.

## 8. Workflow

### 8.1 Command search

- `Ctrl+F` (new `CommandId.CommandSearch`, rebindable) opens a popover at the canvas's top centre, 560 px wide.
- Sources: every `CommandId` with `IsRegistered` and `CanExecute`; tools; the adjustment presets of §6.3. Titles from
  `EditorMenus` when the command has a menu row, else `CommandLabel.For`; chords from `Shortcuts.Effective`.
- Host commands appear when the host supplies a title through `EditorSessionOptions.CommandTitles`
  (`Func<CommandId, string?>?`, optional).
- Matching: case-insensitive, word-prefix weighted, matched letters in bold; groups Adjustments, Tools, Commands;
  the last ten run commands rank first (`EditorSettings.RecentCommands`).
- Arrows move, Enter runs, Escape closes; the footer shows these keys.

### 8.2 Tooltips

- Rail tools, panel footer buttons, strip toggles and the capsule use the rich layout (§4.1). Retouch tools (Clone,
  Healing, Spot Healing, Content-Aware Fill) add a small illustration.
- Other buttons keep plain tooltips with the chord appended.

## 9. Public surface and compatibility

All changes are additive.

- **Win32UI:** `ScrubField` (+ builder), `Slider.TrackStops`, `Slider.ShowOriginNotch`, `Collapsible.HeaderSummary`,
  `HeaderSummaryContent`, `CollapsibleHeaderStyle.Caps`, `RichTooltip`.
- **`EditorSettings`:** `Layouts`, `ActiveLayout`, `Canvas.Surround`, `Canvas.CustomSurround`, `Canvas.CheckerSize`,
  `Canvas.PixelGrid`, `LayerThumbnailSize`, `ShowContextBar`, `RecentCommands`. Old settings files keep loading
  through `LenientEnumConverter` and default values.
- **`EditorStatus`:** `Hint`, `Modifiers`.
- **`EditorSessionOptions`:** `DrawOperationProgress` (default true), `CommandTitles`.
- **Command ids:** `CommandSearch`, `CycleScreenMode`, `TogglePanels`, `ApplyLayout1` to `ApplyLayout4`,
  `ToggleClippingOverlay`. Existing ids unchanged.
- **Features (R6):** no flag added or removed. Histogram panel → `LayersPanel`; context bar actions → their own
  features; adjustment presets → `AdjustmentLayers`; clipping → `Develop`; layouts, search, readouts, surround → the
  baseline.
- **Consumers:** darkfoto switches to the Neutral palette, shows `Hint`, and removes any own progress drawing, in a
  follow-up on its side. The modder needs no change.

## 10. Testing

- Test-first per task.
- Win32UI (`tests/Darkraise.Win32UI.Tests`, no window): `ScrubField` drag maths (threshold, step, Shift, Alt),
  click-to-edit, Escape revert, events order, fill geometry including `FillOrigin`; `Slider` paints a gradient with
  stops and no accent fill, notch position; `Collapsible` summary only while collapsed; `RichTooltip` layout.
- Engine (`tests/Darkraise.Tests`, portable): `ClippingStats` from synthetic histograms; `ClippingMask` from known
  buffers at both limits and per channel.
- Editor (`tests/Darkraise.Imaging.Editor.Tests`): rail grouping, corner marks and flyout selection; layouts save,
  apply, reset, Alt chords, and the applied `Order`/`Visible`; screen modes and Tab scope; hints per tool and
  modifier; histogram panel feature gating; layer row geometry for the three sizes, clip and link glyphs; adjustment
  presets apply one layer; Curves channel binding; Develop power switch is one undo step and preserves values;
  split view divider; surround menu and setting round trip; checker follows theme; pixel grid threshold; readout
  text and placement inside the viewport; brush heads-up commits options; context bar placement and feature
  filtering; command search sources, ranking, feature filtering and host titles; progress drawing on and off.
- New surface rules: every icon-only button in the editor is square; no literal pixel size in an editor view outside
  `EditorMetrics` (a source scan, like the existing spelling sweep).
- Tests that pin today's sizes are updated deliberately, each change citing this spec: `EditorSurfaceConsistencyTests`,
  `PanelRegionTests`, `PanelRegionInsetTests`, `LayersPanelViewTests`, `DevelopPanelSurfaceTests`, `ValueFieldTests`,
  `ControlRowTests`, `HistogramPainterTests`, `ToolRailViewTests`, `CompareBadgeTests`, `CanvasControlTests`.
- No test creates a window outside the approved Automation collection.

## 11. Demos, captures and order of work

**Demos.** Entries for `ScrubField`, slider track stops and notch, collapsible summary and caps header, rich tooltip.
"Image Editor: Surfaces" gains states: rail flyout, surround menu, readouts (marquee, transform, brush heads-up),
clipping map and overlay, command search, context bar, layouts menu, icon-strip panels, split before/after, brush
picker; its pages select the Neutral palette.

**Captures.** Every task with a visual change: `tools/capture.sh --mode dark,light` of the affected pages and states,
opened and looked at before the task is reported done. The final task captures every state and compares it with the
mockup boards.

**Branch.** `feat/editor-redesign` from `master` (clean at `8555fbcb`).

**Tasks, in order:**

1. Win32UI: `ScrubField`, `Slider.TrackStops`/`ShowOriginNotch`, `Collapsible` summary and caps style, `RichTooltip`;
   demo entries.
2. `EditorMetrics`, square-button and literal-size rules, token-driven painting of rulers, guides and badge,
   `EditorGlyphs`.
3. Tool rail (§5.1).
4. Options strip with scrub fields and the status hint (§5.2, §5.5).
5. Panel column: headers and summaries, Layers/History tabs, icon strip, screen modes, applied order and visibility,
   saved layouts (§5.3, §5.4).
6. Histogram, Navigator and Info panel (§6.1).
7. Layers rows, thumbnail sizes, drag feedback (§6.2).
8. Adjustment tiles and presets; Curves in Properties (§6.3).
9. Develop visuals and split before/after (§6.4).
10. Surround, checkerboard, pixel grid, zoom capsule (§7.1, §7.2, §5.6).
11. Readouts and the brush heads-up (§7.3).
12. Clipping in the engine and its display (§7.5).
13. Background progress, context bar, brush picker (§7.4, §7.6, §7.7).
14. Command search and rich tooltips (§8).
15. Demo page states, README, CHANGELOG, final capture review against the mockups.

**Done** when `tools/test.sh --project all` is green, `tools/warnings.sh core` and `win32ui` add nothing, the final
captures were reviewed, and every register row is done or deferred with a reason.

## 12. Register rows

| Row | Closed by | Acceptance |
|---|---|---|
| 1 | Tasks 1 to 15 | the final capture review (§11) finds each board's intent on screen |
| 2 | Task 2 | square-button surface test |
| 3 | Task 2 | `EditorMetrics` values (§4.2) and the literal-size rule |
| 4 | Task 3 | rail tests (§10) |
| 5 | Tasks 1, 4 | `ScrubField` tests; strip uses scrub fields |
| 6 | Task 6 | histogram panel tests |
| 7 | Task 7 | layer row tests |
| 8 | Tasks 1, 5 | collapsible summary tests; panel column tests |
| 9 | Task 10 | capsule present, square buttons |
| 10 | Task 8 | adjustment tile and Curves channel tests |
| 11 | Task 9 | Develop tests (power switch, split view, track stops) |
| 12 | Tasks 2, 10 | Neutral palette on demo pages; surround tests |
| 13 | Task 11 | readout tests |
| 14 | Task 4 | hint tests |
| 15 | Task 12 | clipping engine and display tests |
| 16 | Tasks 1, 14 | `RichTooltip` tests; tooltips on rail and footers |
| 17 | Task 5 | icon strip and screen mode tests |
| 18 | Task 13 | progress drawing tests |
| 19 | Tasks 2, 15 | motion tokens used; reduced motion zeroes them |
| 20 | Task 10 | checker and pixel grid tests |
| 21 | Task 7 | thumbnail size and drag feedback tests |
| 22 | Task 13 | brush picker test |
| 23 | Task 2 | glyphs present; focus ring on new controls |
| 24 | Task 13 | context bar tests |
| 25 | Task 5 | layout tests |
| 26 | Task 8 | preset tests |
| 27 | Task 14 | command search tests |

## 13. Out of scope

- A scoped theme override in Win32UI (rejected, R2).
- Clipping display outside Develop (Levels can reuse `ClippingMask` later).
- New adjustments, tools or editing features beyond those named; the preset tables are small built-ins, not a preset
  file format.
- darkfoto's adoption changes (its own follow-up) and any modder change.
