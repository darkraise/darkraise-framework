# Showcase spec — Darkfoto photo editor workspace

**Track:** Win32UI showcase apps · **Mockup:** `#showcase-photo` fragment · **Date:** 2026-07-17
**Project home:** `samples/Darkraise.Win32UIShowcase/PhotoEditor/` (namespace `Darkraise.Win32UIShowcase.PhotoEditor`)
**Entry:** the launcher home window lists "Darkfoto" as a card; launching calls
`PhotoEditorWindow.Open()` which creates a top-level `Window` (not a `WindowDialog`) and `Show()`s it.
`Window.ShutdownMode` stays `OnLastWindowClose` so closing Darkfoto never exits the launcher.

## 1. Purpose

Darkfoto is a fictional raw-photo editor demonstrating a dense, multi-panel desktop workspace built
entirely from Win32UI controls: custom window chrome with a real menu bar and document tabs, an
icon tool rail with tooltips, a checkerboard canvas with a live crop overlay, slider stacks that
actually drive the image, a functional color picker, a layers list with working visibility toggles,
and a status bar. The user sees a plausible photo editor with one seeded document ("harbor-sunset.arw",
a procedurally painted sunset seascape), the Crop tool active, and every panel populated. It is the
"heavy chrome + custom canvas" showcase: where the dashboard proves data-driven MVVM, Darkfoto proves
view-first composition, custom painting through `IDrawingContext`, and window-chrome integration.

## 2. Anatomy

Window: 1280×800 default (mockup min 1020×600 — set `MinimumSize` accordingly). Root layout is a
vertical dock (`View.Dock` / `DockLayout`): five rows top-to-bottom, middle fills.

| Region | Size | Primitive |
|---|---|---|
| Title bar | chrome height (~36) | `WindowTitleBar` (Icon + app name + `Menu` in `Content` slot + system buttons) |
| Document tab strip | 36 | `TabControl` (Underline, Top), strip-only — dock Top |
| Tool options bar | 44 | `Panel` `SurfaceLevel.Header`, bottom `BorderSubtle` 1px, `Inline` children, 10px gap, 12px h-padding |
| Main split | fill (min 560) | `DockPanel`: rail dock Left (44), right panel dock Right (300), canvas fills |
| Status bar | 32 | `Panel` `SurfaceLevel.Header`, top `BorderSubtle` 1px, `Inline`, 12px gap, 11px caption text |

Main split details:

- **Tool rail** — 44 wide, `SurfaceLevel.Sidebar` background, right `BorderSubtle` border. A
  **collapsed `Sidebar`** (`IsCollapsed = true`, `CollapsedWidth = 44`, `ShowCollapseToggle = false`)
  of icon-only `SidebarItem`s: collapsed mode already renders the square item + the §2 current-item
  marker (1px Primary border + `SelectionFill`) and right-side tooltips — exactly the mockup's
  `.ph-tool.is-selected` treatment. Two thin separators split the 10 tools into 4 / 4 / 2 groups;
  a foreground/background swatch pair sits at the bottom (`Margin` pushes it down / dock Bottom).
- **Canvas** — one consumer-side custom control `PhotoCanvas : Control` (see §8 gap 1) that paints
  checkerboard, the synthetic photo, and the crop overlay, and handles crop-handle dragging. It
  fills the center; the photo rect is centered with 40px padding, 3:2 aspect, max width 680 logical
  (scaled by the zoom mode).
- **Right panel** — 300 wide, `SurfaceLevel.Sidebar`, left `BorderSubtle` border, 10px padding/gap;
  a `ScrollViewer` wrapping a `VStack` of five `Card`s (12px padding, 10px internal gap).

## 3. Control inventory

| Mockup element (CSS class) | Win32UI control | Variant / notable props |
|---|---|---|
| Title bar (`titlebar`) | `WindowTitleBar` via `Window.TitleBar` | `Icon` = 20×20 `Panel` (Primary fill, RadiusSm) holding a bold 10px "Df" `Label`; `Title` = "Darkfoto" (`TitleVisible` true); system buttons default |
| Menu strip (`ph-menus`) | `Menu` (`View.Menu(...)`) in `TitleBar.Content` | Items: File, Edit, Image, Layer, Select, Filter, View, Help — the `Content` slot is documented for exactly this ("menu strip") |
| Document tabs (`ph-tabs`) | `TabControl` | `Variant = Underline`, `Position = Top`, `CanAddTabs = true` (the "+" button), `CanReorderTabs = false`; 3 `TabItem`s with `Icon = IconKind.Image`, tab 1 `Badge = "RAW"`; strip sits on `SurfaceSunken` (framework-owned strip styling) |
| Unsaved dot on tab 1 (`ph-tab .dot`) | `TabItem.HeaderTemplate` | custom header appending a 6px `ForegroundMuted` disc; see §8 gap 4 |
| Tool-options label (`ph-opts .lbl`) | `Label` | "Crop", 600 weight, FontSizeSmall |
| Aspect combo (`ph-combo`) | `ComboBox` | width 88, `CellSm` height; items: "3 : 2", "1 : 1", "4 : 3", "16 : 9", "Free"; `SelectedIndex = 0` |
| Swap / rotate buttons | `Button` | `Ghost`, icon-only, `Sm` (24px); `IconKind.ArrowUpDown` (rotated) / `IconKind.RotateCcw`; `View.Tooltip` on each |
| "Show thirds grid" (`switch-row`) | `ToggleSwitch` | on; label right |
| "Delete cropped pixels" (`checkbox`) | `CheckBox` | unchecked |
| "Reset crop" / "Apply crop" | `Button` | Ghost `Sm` / Primary `Sm`, right-aligned via flex spacer |
| Vertical separators (`ph-vsep`) | fixed `Panel` (1×16, `BorderSubtle`) | per feedback: vertical `Divider` is unbounded in auto rows — use a fixed separator panel |
| Tool rail items (`ph-tool`) | `SidebarItem` (collapsed) | `IconKind`: Move, BoxSelect/dashed-rect, Crop (selected), Pipette, Brush, Stamp, Eraser, Type, Hand, ZoomIn; label doubles as collapsed tooltip |
| Tool tooltip w/ shortcut (`ph-tool-tip`) | `Tooltip` (via `View.Tooltip`) | text "Clone stamp — S"; a `Kbd` chip inside the tooltip needs custom Popover content (§8 gap 7) |
| Swatch pair (`ph-swatch-pair`) | consumer custom mini-control | two overlapping 15px rounded squares, `Border` outline; front = current picker color, back = `ChartColors[2]` |
| Canvas + photo + crop (`ph-canvas`, `ph-photo`, `ph-crop`) | `PhotoCanvas` (custom, §8 gap 1) | checkerboard `Surface2`/`SurfaceSunken` 10px squares; photo = gradients of `ChartColors`; crop = Primary 1px rect, thirds grid at `Primary` @ FocusHaloAlpha, 8 handles 9px (`SurfaceRaised` fill, Primary border), outside dim `ScrimOwnerDim`; dims chip bottom-right (SurfaceOverlay + Border + Raise1, mono 11px) |
| Card headers (`ph-cardhead`) | `Inline`: `Icon` 14px Muted + `Label` 600/Small + trailing slot | manual header row; NOT `Collapsible` (§8 gap 3) |
| "Auto adjust" | `Button` | Subtle (secondary) `Sm` |
| Histogram (`ph-hist`) | `Chart` | `Kind = Area`, `ShowAxes/ShowGrid/ShowLegend = false`, series `Color` overridden to neutral (`Surface3` fill / `ForegroundSubtle` stroke via `ChartSeries.Color`); height 52, inside a `SurfaceSunken` + `BorderSubtle` + RadiusSm well (`Panel`); fallback = custom paint (§8 gap 6) |
| Adjustment rows (`ph-adj`) | `GridPanel` 74 / * / 42 | `Label` Muted Small · `Slider` · mono value `Label` (§8 gap 2) |
| Sliders (`ph-slider`) | `Slider` | `Min/Max = −100..100` (Exposure −5..+5, step 0.05), `ThumbShape = Circle`; compact height via explicit `Height` |
| Curves card (`ph-curvewell`, `ph-seg-sm`) | header `SegmentedControl` (Filled, `FontSize.Sm`, RGB·R·G·B) + custom-painted curve well | curve = Primary 2px path, diagonal `Border` dashed reference, 2 control points (SurfaceRaised fill, Primary 2px ring); §8 gap 5 |
| "Color grading" collapsed card | Card + manual header (chevron-right `Icon`, title, `t-caption` "Midtones +4") | clicking toggles body visibility (empty body OK) |
| Color card (`ph-sv`, `ph-hue`, `ph-hexrow`, `ph-presets`) | `ColorPicker` | `Embedded = true`, `ShowArea/ShowHexInput/ShowPresets = true`, `ShowTrigger = false`; `Presets` = ChartColors[0..4] + Destructive + Success + Info; initial `Value = #F5A623`; header pipette = Ghost icon `Sm` button |
| Layers opacity row (`ph-opacity`) | `GridPanel` 48 / * / 40 | same recipe as adjustment rows |
| Layer rows (`ph-layer`) | `ListBox`? No — **custom row `Panel`s in a `VStack`** | rows are 40px with eye button, 34×24 thumb, two-line meta, mono trailing; selection = `SelectionFill`, hover = `Surface2`; `ListBox` is string-oriented, so compose rows manually and manage selection in state |
| Eye toggles (`vis`) | `Button` Ghost icon-only 22px | `IconKind.Eye` / `EyeOff`; hidden layer dims name to `ForegroundSubtle`, thumb at 45% opacity |
| Layer header buttons | `Button` Ghost icon-only `Sm` ×3 | Plus, Copy, Trash2 + tooltips |
| Status groups (`ph-status .grp`) | `Icon` 13px + mono `Label`s | X/Y readout, dims, color chip (10px swatch panel) + hex, "sRGB · 16-bit" |
| Export progress | `ProgressBar` | width 110, height 4, `Value = 64` |
| Zoom segmented (`segmented`) | `SegmentedControl` | Filled, `FontSize.Sm`, segments Fit · 100% · 200%, index 0 |
| Zoom % (`mono`) | `Label` mono | "62%" — computed from actual fit scale |

## 4. Data model + seed data

All literals fixed — no RNG needed; captures are reproducible by construction.

```csharp
sealed class PhotoDocument {
    string FileName;        // "harbor-sunset.arw", "louise-portrait.tif", "berlin-street-04.dng"
    string? FormatBadge;    // "RAW" on doc 0 only
    bool IsDirty;           // true on doc 0
    Size PixelSize;         // 3648×2432 (all three)
    SceneKind Scene;        // Sunset / Portrait / Street — picks the procedural painting
    AdjustmentSet Adjustments;
    List<Layer> Layers;
    CropState Crop;
}
record AdjustmentSet { double Exposure, Contrast, Highlights, Shadows, Saturation; }
sealed class Layer { string Name; string Kind; double Opacity; bool Visible; LayerRole Role; }
sealed class CropState { RectF Fraction; int AspectIndex; bool ShowThirds; }
```

Seed (document 0, the selected tab):
- Adjustments: Exposure **+0.35**, Contrast **+18**, Highlights **−45**, Shadows **+30**, Saturation **+6**.
- Layers (top→bottom): "Color grade" (Curves · RGB, 100%, visible, **selected**), "Dodge and burn"
  (Paint, 34%, **hidden**), "Sky glow" (Gradient, 71%, visible), "harbor-sunset.arw" (Background,
  locked — trailing `IconKind.Lock`).
- Crop: fraction rect (0.08, 0.07, 0.84, 0.80) of the photo → dims readout "3648 × 2432 · 3 : 2"
  recomputed live from the fraction; aspect 3:2; thirds grid on.
- Color picker: `#F5A623` (RGB 245·166·35 → mockup caption "255 · 166 · 35" is dressing; render the
  true components of the current value).
- Status: X 1482 · Y 906 (live from mouse over canvas, seeded values before first move); export at 64%.
- Documents 1–2 exist only as tabs; switching swaps the canvas scene + status dims (same 3648×2432,
  distinct procedural palettes so switching is visibly real).

Scene painting (deterministic geometry, all from `Tokens.ChartColors`): sky gradient chart-3→5→4
(top 62%), sea gradient chart-4→5→3 (bottom 38%), 64px sun disc chart-4 with an explicit soft radial
glow (chart-4 @ 14% alpha — drawn, not a Raise shadow), reflection column, 3 rounded cloud bars
chart-5 @ 55%, two clip-path hills chart-3 @ 85%.

## 5. Interactions — works vs. dressing

**Must actually work**
1. Tool rail: clicking any tool selects it (marker moves); tooltips on hover. Selecting a non-crop
   tool hides the crop overlay + swaps the tool-options bar content to a simple "<Tool> — options
   coming soon" label row; re-selecting Crop restores the crop options (proves options bar is live).
2. Adjustment sliders: dragging updates the mono value label (formatted `+0.35` / `−45` style) and
   re-tints the canvas. Exposure = brightness multiply, Contrast = lerp around mid-gray, Saturation
   = lerp to luma — applied to the scene's base colors when building brushes; Highlights/Shadows
   feed the same transform with light/dark weighting (approximate is fine; visible change is the bar).
   "Auto adjust" resets all five to the seed values.
3. Crop overlay: all 8 handles draggable (corner + edge semantics), rect clamped to the photo;
   aspect combo constrains dragging when not "Free"; dims chip recomputes crop pixels live.
   "Show thirds grid" toggles the grid lines. "Reset crop" restores the seeded rect. "Apply crop"
   commits: photo rect adopts the crop, overlay resets to full, status dims update, canvas re-fits.
4. Zoom: segmented Fit/100%/200% rescales the photo rect; the trailing zoom label shows the real
   effective percentage (Fit computes from available space; seeds at ~62%).
5. Layers: row click selects (SelectionFill + bold name + Primary thumb border); eye buttons toggle
   visibility, and roles map to painted elements — "Sky glow" toggles the glow/reflection, "Color
   grade" toggles the adjustment tint, background eye is disabled (locked). Opacity slider binds to
   the selected layer (value label live; glow layer opacity visibly changes the canvas).
6. Color picker: fully functional (existing control) — SV area, hue strip, hex field, presets. The
   current value drives the rail swatch-pair front chip and the status-bar chip + hex readout.
7. Document tabs: clicking a tab switches the active document (canvas scene, status dims); the "+"
   add button creates "untitled-N" with the default scene; tab close is disabled (`IsClosable`
   false) to keep state simple.
8. Menu bar: menus open with realistic item lists (File: New/Open/Save/Export/Close window;
   View: Toggle theme, Zoom Fit/100%/200%; others 2–3 inert items). **File → Close window** closes
   the window; **View → Toggle theme** flips `ThemeManager` (both-theme captures); View zoom items
   drive the same zoom state as the segmented.
9. Window chrome: minimize/maximize/close, drag on titlebar, DWM snap — all come free from
   `WindowTitleBar`.
10. Status X/Y: tracks mouse position over the photo in image pixels.

**Static dressing (explicitly not wired)**
- Export progress: fixed 64% with the fixed caption (determinism for capture); no timer.
- Tool-options swap/rotate buttons, "Delete cropped pixels" checkbox state (toggles but affects
  nothing), layer add/duplicate/delete header buttons, pipette buttons, all menu items not listed
  above, curves card (points not draggable in v1), "Color grading" body (empty), tab reorder,
  swatch-pair back chip.
- The unsaved dot never changes (no real save pipeline).

## 6. MVVM shape

View-first (per track architecture): no `DarkraiseScreen` here. One `PhotoEditorWindow` factory
class builds the window; state lives in a plain `PhotoEditorState` (documents, active doc, selected
tool/layer, picker color, zoom) with C# events; controls are wired by direct event subscription
(`ValueChanged`, `Click`, `ActiveTabChanged`) — the same idiom the demo uses. Files:
`PhotoEditor/PhotoEditorWindow.cs` (shell + bars), `PhotoEditor/PhotoCanvas.cs`,
`PhotoEditor/RightPanel.cs` (cards), `PhotoEditor/PhotoEditorState.cs` + `SeedData.cs`.
No bindings/ViewLocator required; nothing reflection-based → AOT-safe.

## 7. Theming

- Everything resolves from `Tokens`; the window must survive live theme flips (View → Toggle theme).
  `PhotoCanvas` reads tokens per paint (no cached brushes across theme changes) — checkerboard =
  `Surface2` ground + `SurfaceSunken` 10px squares; scene colors from `ChartColors` (theme-aware by
  design); crop dim = `ScrimOwnerDim` (fixed black, both themes); thirds grid = `Primary` at
  `FocusHaloAlpha`; handles = `SurfaceRaised` + `Primary` border.
- The sun's glow is decorative photo content (chart-4 @ 14% alpha radial), never a `Raise` shadow;
  the photo rect itself carries Raise 2.
- Mono readouts use `Tokens.FontFamilyMono` (pending §8 gap 2).
- No custom theme axes, presets, or token additions.

## 8. GAPS — checked against the control set

1. **Photo canvas / crop overlay — no framework control.** Searched `Controls/` — `ImageView`
   displays bitmaps only; nothing paints procedural content or crop handles. **Proposal:**
   consumer-side `PhotoCanvas : Control` overriding `OnPaintContent(IDrawingContext, …)` (the
   documented custom-paint seam; `protected internal` overridable cross-assembly) + mouse overrides
   for handle dragging. No framework change requested — this showcases the extensibility seam.
2. **`Label` has no mono-font option.** `Label.cs` always uses `Tokens.FontFamily` (line ~121);
   only `Kbd` reaches `FontFamilyMono`. The mockup needs mono for slider values, crop dims, status
   readouts, layer percentages. **Proposal (minimal framework change):** `Label.Mono` bool switching
   the face to `Tokens.FontFamilyMono` + `LabelBuilder.Mono()`. Fallback: consumer `MonoLabel`.
3. **`Collapsible` has no header-trailing-content slot.** Its header is a painted title strip
   (`Collapsible.cs` reserves it via top padding); the mockup puts a SegmentedControl (Curves),
   a caption (Color grading), and buttons (Adjustments/Layers) in card headers. **Proposal:** build
   all five section headers manually (Inline row + body `Visible` toggle) — consistent and zero
   framework change. Optional future: `Collapsible.HeaderContent` slot.
4. **`TabItem` has no dirty-indicator affordance.** It has `Icon`/`Badge`/`IsClosable` but no dot.
   **Proposal:** use the existing `HeaderTemplate` (`Func<TabItem, Control>`) to append a 6px disc;
   no framework change. Also note: document tabs here are strip-only (`Content = null`) —
   `TabControl.ResolveActiveContent` already tolerates null content; dock the control Top at strip
   height. If null-content measuring reserves a content band, give it an explicit `Height`.
5. **Curves editor — no control.** Nothing in `Controls/` renders an editable spline. **Proposal:**
   custom-painted well (static path per §5 dressing); dragging control points is out of scope v1.
6. **Histogram styling.** `Chart` supports `Area` with `ShowAxes/ShowGrid/ShowLegend = false` and
   per-series `Color` override (`ChartSeries.Color`), which should approximate the neutral
   Surface3-fill/ForegroundSubtle-stroke look; if the Area fill alpha can't read neutral enough,
   fall back to custom paint inside the same well (10 fixed data points, seeded).
7. **Tooltip with embedded `Kbd` chip.** `View.Tooltip(target, text, placement)` is text-only.
   `Tooltip : Popover`, so rich content is possible but unergonomic. **Proposal:** plain text
   "Clone stamp — S" for all tools (accepted visual deviation), or hand-build one `Tooltip` with
   `Inline(Label, Kbd)` content for the rail to match the mockup exactly. Not a framework change.
8. **Status bar / options bar** — no dedicated controls; intentional composition from `Panel`
   (SurfaceLevel.Header) + `Inline`. Not a gap, recorded so nobody hunts for a `StatusBar` control.

## 9. Acceptance checklist

- [ ] `dotnet build "Darkraise Framework.slnx"` clean; showcase project builds with the demo's AOT
      settings (`IsAotCompatible`); `csharpier check` clean.
- [ ] Launcher card opens Darkfoto in its own window; closing it returns to the launcher (app does
      not exit); reopening works.
- [ ] Title bar: drag, snap, min/max/close; menu bar opens popups; File → Close window works.
- [ ] Tab strip: 3 documents + add button; switching visibly changes canvas + status dims; tab 1
      shows RAW badge + dirty dot.
- [ ] Tool rail: selection marker (1px Primary border + subtle fill) moves; tooltips appear on the
      right; selecting Crop vs another tool swaps the options bar and shows/hides the crop overlay.
- [ ] Sliders: each drag updates its mono value and visibly changes the canvas; Auto adjust resets.
- [ ] Crop: all 8 handles drag with aspect constraint; thirds toggle; dims chip updates; Reset and
      Apply behave per §5.3.
- [ ] Zoom segmented + View menu zoom agree; zoom % label shows the real scale.
- [ ] Layers: selection, eye toggles (Sky glow visibly disappears), opacity slider bound to
      selection; background eye disabled.
- [ ] Color picker drives rail swatch + status chip/hex.
- [ ] Theme flip via View menu: every region re-themes live (canvas checkerboard, scene, chrome);
      capture the full window in dark AND light (CaptureHarness pattern from the demo).
- [ ] No orphaned processes after run (`dotnet build-server shutdown`; kill launched app host).
