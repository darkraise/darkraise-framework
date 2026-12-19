# Darkraise Win32UI Design System

This document is the design baseline for every control in `Darkraise.Win32UI`. It defines the visual identity, the token
vocabulary, the interaction-state contract, the motion system, and the Direct2D feasibility rules. Control-level design
specs live in [`design/`](design/) and must comply with everything here. If a control and this document disagree, this
document wins; fix the control or propose a change to this document — never fork the rules silently.

Audience: application developers styling their apps, framework contributors adding or revising controls, and coding
agents doing either. The [extending guide](extending-controls.md) turns this document into a step-by-step checklist.

---

## 1. Core design values

1. **Raised from dark.** The system is designed dark-first: hierarchy is expressed by surfaces stepping toward light
   ("raising"), not by decoration. The light theme is derived from the same surface roles, never designed separately.
2. **Hairlines define structure; shadows define float.** Every container is delimited by a 1px border. Shadows are
   reserved for things that genuinely float above the page (popovers, menus, dialogs, drawers, toasts) and for cards.
   Nothing else casts a shadow.
3. **One accent, four meanings, no leakage.** The accent color means *interactive or current*. The four semantic hues —
   red (destructive), amber (warning), green (success), blue (info) — mean exactly what they say and are never used
   decoratively. The default accent (teal) is deliberately far in hue from all four so a primary action can never be
   mistaken for a destructive or warning one, under any of the user-selectable accent presets.
4. **Motion is causality.** Animation exists to confirm that an action caused a result: things fade/scale in from their
   trigger, slide from their edge, and settle fast. No ambient or looping motion outside explicit progress indicators.
5. **Density with hierarchy.** This is a desktop tool framework: 32px control rows, 13px body text, compact spacing —
   but a strict type and spacing scale keeps dense screens legible. Density never comes from shrinking type below the
   scale or removing padding below the tokens.

## 2. The current-item marker

One rule answers "you are here" everywhere: the single active item on any navigation surface is marked by **the
accent, applied in the surface's own idiom — never by a free-floating bar that slides between siblings**. Exactly one
item is active at a time, and the mark always carries **at least two signals** (fill/border *and* weight) so it never
rides on color alone.

- **Rectangular nav items** (Sidebar items, nav lists, left-docked tab rows, menu/list rows): the §3.4 `SelectionFill`
  (`Primary` at 14%) **plus a 1px `Primary` border**, `Foreground`-600 label, and `Primary` icon.
- **Top tab strips** (TabControl underline / sunken): a static **2px `Primary` underline** on the active tab's bottom
  edge, inset `SpacingXs` from each side, with a `Foreground`-600 label — no fill. It is a border, not a rail: it
  appears on the active tab and cross-fades; it does not travel.
- **Steps**: the current step's disc carries a **1px `Primary` border + `Primary` number** with a `Foreground`-600
  label (done steps are the solid `Primary` disc + check); completed connectors are `Primary`, upcoming ones `Border`.
- **SegmentedControl**: the selected segment is a solid fill chip (see its spec).

The mark is **per-item state, not a travelling object**: when selection changes, the old item's fill/border/underline
clears and the new item's paints in over a 90ms micro-fade — nothing slides between siblings. Controls must not invent
other current-item markers (no accent bars or rails, no dot markers) without a design-system change. The framework's
visual signature rests on the dark-first raise ladder (§1) and one restrained accent, not on a decorative marker.

## 3. Color tokens

Token names below are the `ThemeTokens` property names in code. Values are the reference palette at the default preset
(accent = Raise Teal). Accent presets replace the Primary ramp; neutrals and semantics stay fixed.

### 3.1 Surfaces (the raise ladder)

Dark values are tuned so each step is distinguishable at 100% scale on an sRGB monitor; light values keep identical
role semantics.

| Token            | Role                                                        | Dark      | Light     |
|------------------|-------------------------------------------------------------|-----------|-----------|
| `SurfaceSunken`  | Recessed wells: tab strips, scroll tracks, search wells     | `#0E0F11` | `#EEF0F3` |
| `SurfaceBase`    | Page / window background                                    | `#141518` | `#F7F8FA` |
| `SurfaceSidebar` | Navigation rails                                            | `#101114` | `#F2F3F6` |
| `SurfaceHeader`  | Window chrome strips: toolbar, menubar, statusbar           | `#17181C` | `#FAFBFC` |
| `SurfaceRaised`  | Cards, dialogs, raised popup bodies                         | `#1B1D21` | `#FFFFFF` |
| `SurfaceOverlay` | Floating overlays: menus, dropdowns, popovers, tooltips     | `#212429` | `#FFFFFF` |
| `Surface1`       | Component-internal state step 1 (subtle hover on base)      | `#1F2126` | `#ECEEF2` |
| `Surface2`       | Component-internal state step 2 (hover on raised, stripes)  | `#26282E` | `#E3E6EB` |
| `Surface3`       | Component-internal state step 3 (hover on overlay, pressed) | `#2D3037` | `#D9DDE3` |

**The overlay-hover rule (load-bearing):** a hover fill must be at least one *visible* step above its host surface. On
`SurfaceOverlay` hosts (menus, dropdown lists) that means `Surface3` — `Surface2` is nearly identical to the overlay
surface in dark and reads as no feedback at all.

### 3.2 Foreground

| Token              | Role                                             | Dark      | Light     |
|--------------------|--------------------------------------------------|-----------|-----------|
| `Foreground`       | Primary text, meant-to-be-seen glyphs            | `#E8EAED` | `#1A1D21` |
| `ForegroundMuted`  | Secondary text, descriptions, inactive tab text, standard TextBox placeholders | `#A5ABB5` | `#565F6A` |
| `ForegroundSubtle` | Disabled hints, tertiary metadata, decorative marks | `#6B7280` | `#8B93A0` |

**Contrast rule:** anything meant to be seen uses a `Foreground*` token — never `Border*` or `Surface*` colors, which
are invisible against nearby surfaces. Functional empty-state glyphs (16–20px) and empty-state invitation text use
`ForegroundMuted` — meant to be read, they must clear the UI-glyph / tertiary-text floor (§10). `ForegroundSubtle` is
reserved for disabled hints, decorative marks, and large (32–48px) illustrative empty-state art, whose
reduced salience is intentional.

### 3.3 Borders

| Token           | Role                                                | Dark      | Light     |
|-----------------|-----------------------------------------------------|-----------|-----------|
| `BorderSubtle`  | Barely-there separators: row dividers, chrome lines | `#23252B` | `#E6E9EE` |
| `Border` | Structural outlines: inputs, cards, popovers | `#2E3138` | `#D8DCE2` |
| `BorderHover`   | Outline on hovered inputs / bordered interactives   | `#3D4149` | `#C2C8D1` |
| `BorderFocus`   | Focused outline (accent)                            | Primary   | Primary   |
| `ControlBorder` | An input's own outline at rest                      | `Border`; High `#6B7280` | `Border`; High `#7D8593` |
| `ControlBorderHover` | An input's own outline under the pointer       | `BorderHover`; High `#7F8287` | `BorderHover`; High `#717479` |

**Input outlines have their own two tokens**, because Neutral's `Border` is under 1.5:1 against everything an input
rests on. `ControlBorderContrast` (`ThemeManager.SetControlBorderContrast`), opt-in for a whole app, decides them.
Under `Standard`, the default, they equal `Border` and `BorderHover`. Under `High`, `ControlBorder` is at least
**3:1** and `ControlBorderHover` at least **4:1** against `SurfaceBase`, `Surface1`, `SurfaceSunken`, `SurfaceRaised`
and `SurfaceOverlay` as the active recipe resolves them. Neutral authors the rest value; every other palette and
caller-supplied surface may author either in `SurfaceTokens`, and a value left null is `Border` mixed toward
`Foreground` by the least amount that clears the floor, with `Foreground` as the end stop. A `BorderHover` that
already clears 4:1 is the hover. An authored value under its floor is mixed on the same way.

They are for the outline an input paints around its own field or box: text, number, password, hotkey, scrub, tag and
adorned fields, input groups, date and time fields, combo and multi and cascade selects, and an unchecked `CheckBox` or
`RadioButton`. Where a per-control spec names `Border` or `BorderHover` for that outline, read these tokens. Lines inside a
control (a stepper's separators), popups, cards, switches and the check marks painted inside lists, grids and trees stay
on `Border`. Focus and error keep their own colours.

All structural borders are 1px. The only thicker strokes are the 2px active-tab underline (§2) and the 3px focus halo (see §6).

### 3.4 Accent and semantics

Each accent/semantic is a `ColorSet` with four stored members — **base**, **hover**, **pressed**, and
**foreground-on-color** (the text/glyph color on a solid fill of the base). Hover and pressed are *derived* from the
base, not authored: **hover = base lightened 8% in HSL lightness**, **pressed = base darkened 15%** (each clamped to
`[0,1]`). The on-color foreground follows the fixed `ColorHelper` rule — white wherever it clears WCAG AA's **4.5:1**, otherwise whichever of near-white and near-black contrasts more — so white lands on dark bases,
near-black on mid and bright bases such as dark-theme blue or amber. The **subtle** treatment (below) is a *derived recipe*, not a stored member.

| Token         | Meaning                     | Dark base | Light base | On-color text |
|---------------|-----------------------------|-----------|------------|---------------|
| `Primary`     | Interactive, selected, current (default preset: Raise Teal) | `#14B8A6` | `#0D9488` | `#0A0A0A` both themes |
| `Destructive` | Irreversible / dangerous    | `#F0564A` | `#DC2626`  | `#0A0A0A` dark / `#FAFAFA` light |
| `Warning`     | Caution, at-risk            | `#F5A623` | `#A44C08`  | `#0A0A0A` dark / `#FAFAFA` light |
| `Success`     | Completed, valid            | `#3FB950` | `#15803D`  | `#0A0A0A` dark / `#FAFAFA` light |
| `Info`        | Neutral information         | `#4C9AFF` | `#2563EB`  | `#0A0A0A` dark / `#FAFAFA` light |

The on-color cells are this rule's outputs — the two fixed candidates near-white `#FAFAFA` and near-black `#0A0A0A` —
never authored hues; regenerate them whenever a base changes.

**Reference hexes vs resolved values.** The neutral hexes of §3.1–§3.3 and the four semantic bases above are authored
byte-exact. The `Primary` bases are not authored at all: every accent preset is stored as an HSL ramp and the base
resolves through the HSL→RGB conversion when the theme is built, so a resolved channel may differ from the printed
reference by ±1/255 (the default teal, for example, resolves `#14B8A5` in dark). Treat the `Primary` hexes as the
ramp's nominal output and verify palette work against the resolved token, not the printed hex.

Subtle variants (for badges, alerts, selected rows): base color at 14% alpha over the host surface for fills, and the
base color itself (dark) / a 20% darkened base (light) for text on that fill.

**`SelectionFill` — the one selected / current / open item token.** A **named theme token**, computed once so every accent / mode switch restyles it centrally:
`Primary.Base` composited at **14% alpha (α = 36/255), straight source-over the surface the item rests on** —
never a pre-blended `lerp(surface, accent, 0.14)` constant, or accent presets and light/dark switches miss it — with
`Foreground` text. The 14% figure is fixed for both themes and is the value the `Foreground`-on-fill ≥ 4.5:1 floor
(§10) was verified against; do not raise it per control. **Interactive selected items express hover/press by painting
the host's neutral surface step (`Surface1`/`Surface2`/`Surface3` per host) *beneath* the constant fill; the accent
alpha never deepens.** `SelectionFill` covers every accent-tinted, non-solid "selected / current / active / open"
state: selected list/grid/tree rows, Combo/MultiSelect/Cascade option rows, the current Pagination page, the open
MenuBar item, the highlighted DropdownMenu/ContextMenu row, the active date/time segment, the Calendar range interior,
selectable Cards, and FilterChips. Three things sit deliberately OUTSIDE it: (1) **committed single values** — checkbox,
radio, switch/ToggleSwitch, the icon `Toggle` at toolbar sizes, the SegmentedControl chip, and the Calendar selected
*day* — use the *solid binary recipe* (solid `Primary` + on-color glyph); (2) the **current-item marker** (§2) adds a
1px `Primary` border to nav rows and a 2px `Primary` underline to top tabs (a border paired *with* the fill on nav
rows, or *instead of* it on top tabs) and a 1px `Primary` bordered disc to the current Step (done steps get the solid
`Primary` + check) — never a sliding bar; (3) solid-`Primary`
**CTAs** (actions spec) are the action primitive, not a selection. Also distinct: **disclosure-open**
(Accordion/Collapsible) and a trigger while its own popover/dropdown is open use neutral `Surface3`, not `SelectionFill`.

**Text selection is a separate token.** `SelectionFill` tints an item — a row, a day, a menu entry — and 14% is enough because the shape is large and only has to read as "this one is current". The band behind selected *text* is a few pixels tall and sits behind individual glyphs, where 14% is close to invisible over a dark surface. `TextSelectionFill` carries that job at 60%, still translucent so the glyphs painted over it stay legible. The 60% is a starting weight, not a constant: per accent and mode the alpha rises (to at most 80%) until the band clears 2:1 against `SurfaceSunken`, then falls while `Foreground` on the band would miss 4.5:1 — bright accents (Yellow, Amber, Lime, Green) are the ones it moves. Do not use the item token for text, or the text token for items.

### 3.5 Chart colors

`ChartColors[0..4]`: teal `#14B8A6` (equals `Primary` by design — slot 0 tracks the active accent preset), indigo
`#5B6EF0` (offset off `Info`, ≈18° hue gap), violet `#8B7CF6`, gold `#AB8921` (offset off `Warning` — a muted gold
that clears Warning's saturated amber by both hue and tone), rose `#F06292` — stepped around the ring so series stay
distinguishable under any preset. **No chart slot may equal a semantic hue value** (this is why the former blue and
amber, which were literal copies of `Info` and `Warning`, were replaced — mirroring how `Syntax.Function` is offset off
`Info` in design/code.md). Slots 1-4 are §10-verified at ≥ 3:1 against `SurfaceRaised` in both modes; gold was
darkened from the original `#D2A828`, which cleared only 2.24:1 in light mode. Never use chart colors for UI states.

### 3.6 Derived state and system tokens

Every state treatment a control applies is a token, computed once in the theme — no control hand-rolls the factor.
These sit beside the primitives above and restyle centrally with the accent / mode / palette (rows marked *fixed*
are identical in every theme but still resolve by name — no control writes the literal).

| Token | Definition | Applies to |
|-------|------------|------------|
| `SelectionFill` | `Primary.Base` @ 14%, source-over (see §3.4) | selected / current / open non-solid items |
| `TextSelectionFill` | `Primary.Base` @ 60% (adapted per accent, see §3.4), source-over | the band behind selected **text** (TextBox, CodeDisplay) |
| `SubtleHoverFill` | `Foreground` @ 10% (α ≈ 26), paired with `RadiusSm` | ghost / close-button hover chips |
| `AccentBorder` (code: `AccentBorderFor(ColorSet)`) | `lerp(Border, variant.Base, 0.5)`, taking the variant `ColorSet` | accent-tinted dialog / window borders |
| `OnColorHoverOverlay` | `Foreground` @ 19% (α ≈ 48) | hover wash on on-color surfaces (caption strip, active-tab labels) |
| `OnColorPressedOverlay` | `Foreground` @ 28% (α ≈ 72) — one step past hover | pressed wash on on-color surfaces |
| `HighlightFill` | `Primary.Base` @ 14% (α = 36); the current match steps to 25% + a 1px `Primary` outline | `Highlight`, code editor find-matches |
| `FormLabelGap` | 6px — *fixed* | the gap between a form label and the control it labels |
| `RadiusPill` | 9999 — *fixed*; the full-capsule / full-circle sentinel, clamped to `min(w,h)/2` before D2D (§5) | pill silhouettes: badges, capsule buttons at the Pill axis, dots |
| `ScrimOwnerDim` | black @ 100/255 (≈ 39%) — *fixed*, black in both themes | the dim over a window blocked by its owned modal window |
| `ScrimModalBackdrop` | black @ 110/255 (≈ 43%) — *fixed* | the modal scrim, painted over (or composed with) the blurred backdrop snapshot |
| `ScrimMediaHover` / `ScrimMediaRest` | black @ 120/255 / 70/255 — *fixed* | over-media control plates (carousel arrows) — hover / rest |

The scrims are deliberately black in both themes — a scrim darkens regardless of mode — and each role keeps its own
alpha: the near-identical values are separate treatments, not drift, and are never unified.

**System constants** — fixed in every theme (they do not vary by accent / mode), but still named so no control writes
the literal: `DisabledOpacity` **0.45** (the disabled dim on content, fills, and borders — a dimmed `Border` reads as
`BorderSubtle`, so there is no separate border swap), and the §6 focus halo
`FocusHaloAlpha` **0.25** / `FocusHaloWidth` **3px**. The neutral hover / press treatment is likewise a fixed *rule*,
not a per-control value: **hover = one visible surface step up** from the host surface, **press = one further step**
(the §3.1 overlay-hover rule decides the step on overlay hosts). At the top of the ladder — hover already at
`Surface3` — the further press step is **`BorderHover` used as a fill**, the named top-of-ladder rule. Where a palette
authors `BorderHover` too close to `Surface3` to read as a step (under 1.04:1, as 11 of the 12 built-in light palettes
do), the step is instead `Surface3` moved once more by the `Surface2`→`Surface3` difference. A `Surface3` host hovers to
that first step above the ladder and presses one such difference further, so hover and press never share a fill.

**Which axis a token rides.** The model varies along four axes, and a theme author knows what a switch touches by which
axis a token sits on:

- **Theme / accent / mode / palette** — every colour token: surfaces (§3.1), foreground (§3.2), borders (§3.3), the
  accent + semantic `ColorSet`s (§3.4), and the derived colour tokens above. The two input outlines also ride
  `ControlBorderContrast` (§3.3).
- **Radius axis** — `RadiusSm…Xl`, `RadiusButton`.
- **Density axis** — spacing, control heights (`Cell*`), input / button padding, the type-ramp sizes.
- **Fixed constants** — `DisabledOpacity`, the focus halo, the 14% `SelectionFill` factor, `FormLabelGap`,
  `RadiusPill`, the per-role scrims (`ScrimOwnerDim`, `ScrimModalBackdrop`, `ScrimMediaHover`/`Rest`), and the
  hover / press step rule (identical in every theme, still centrally named — never a per-control literal).

"Universal" means: every rendering aspect of every control resolves from exactly one of these — a token or a named
rule — and nothing is computed control-by-control.

## 4. Typography

Windows-native, zero-dependency: **Segoe UI Variable** (fallback **Segoe UI**) for UI text, **Cascadia Mono** (fallback
**Consolas**) for code and tabular data. These two families are the `FontFamily` and `FontFamilyMono` tokens; every
control resolves the mono face by token — none hardcodes `"Consolas"`.

| Step      | Size | Weight | Usage                                          |
|-----------|------|--------|------------------------------------------------|
| Caption   | 11px | 400    | Timestamps, axis ticks, dense-grid metadata    |
| Small     | 12px | 400    | Secondary UI text, badges, table headers (600) |
| **Body**  | 13px | 400    | Default for all controls and content           |
| Emphasis  | 14px | 600    | Field labels in forms, list titles             |
| Title     | 16px | 600    | Card titles, dialog titles, section headings   |
| Heading   | 20px | 600    | Page titles                                    |
| Display   | 28px | 700    | Stats, empty-state numerals                    |

Each of the seven steps is a size token — `FontSizeCaption` 11 · `FontSizeSmall` 12 · `FontSizeBody` 13 ·
`FontSizeEmphasis` 14 · `FontSizeTitle` 16 · `FontSizeHeading` 20 · `FontSizeDisplay` 28 — so no control reaches for a
raw point size, and there is no sub-Caption step (Badge/Kbd `Sm` conform to Caption 11). Weights: 400 regular, 600 semibold, 700 bold (display only). Never use 500 (renders inconsistently in GDI/DirectWrite
fallback) and never fake bold. Line height ≈ 1.4× for body text, 1.2× for headings. All UI copy is sentence case —
including buttons, tabs, and menu items. ALL-CAPS is banned except `Kbd` key faces.

**Optical vertical centering (load-bearing).** Single-line text inside a fixed-height control must be centered on its
**cap-height/baseline block**, not on the font's line box. The UI font's line box is asymmetric (ascent far exceeds
descent), so naïvely centering the line box leaves text sitting roughly 1–2px high — obvious on compact rows (24–32px)
and filled selected states. When measuring a label to place it, center the cap-height-to-alphabetic-baseline extent
within the control's content box; let descenders hang below that midpoint as normal. This applies everywhere text sits
in a bounded control: buttons, badges, `Kbd`, tabs, list/menu rows, table cells, pagination, calendar days, step
markers, segmented segments. **Scope it to single-line control labels only.** Multi-line and stacked text — a title
over a subtitle in a card, chip, toast, stat, or account row — must lay out on the font's natural line advance. Cap-height
trimming removes the leading on both edges of each line, so applying it to stacked lines collapses the gap between them
and lets descenders collide with the line below. Center the run; do not trim the paragraph. Code editor rows are also
exempt — they align to a fixed line-height synced to the gutter, so they keep line-box metrics.

## 5. Space, size, radius, elevation

Base unit **4px**. Spacing scale: `SpacingXs` 4 · `SpacingSm` 8 · `SpacingMd` 12 · `SpacingLg` 16 · `SpacingXl` 24.
Page/container padding (`ContainerPadding`) 16; default stack gap (`StackGap`) 12.

Control metrics (96 DPI logical):

| Token            | Value | Applies to                                      |
|------------------|-------|--------------------------------------------------|
| `CellSm` | 24px | Compact buttons, toolbar buttons |
| `Cell`   | 32px | Default buttons, inputs, combo boxes, list rows |
| `CellLg` | 40px | Prominent CTAs, touch-friendly forms            |

Specs use the `Cell*` names; `ControlHeightSm`/`ControlHeight`/`ControlHeightLg` are code-level synonyms of
`CellSm`/`Cell`/`CellLg` in `ThemeTokens.cs` and are not used in these guidelines.

Minimum interactive hit target: 24×24px logical, with ≥4px between adjacent targets.

Radii (`Radius.Rounded` axis default): `RadiusSm` 4 (checkboxes, kbd, menu items), `RadiusMd` 6 (buttons,
inputs, segmented), `RadiusLg` 8 (cards, popovers, list containers), `RadiusXl` 12 (dialogs, drawers' exposed corners).
`RadiusButton` follows `RadiusMd` except at the Pill axis, where it takes the `RadiusPill` sentinel (9999, §3.6).
Uniform radius must be clamped to `min(w,h)/2` before reaching Direct2D (D2D clamps per-axis and produces lopsided
corners otherwise).

Elevation ramp (dark relies on surface steps + border, so dark shadows are soft and low-contrast; light shadows carry
more of the depth):

| Level    | Use                          | Dark                            | Light                              |
|----------|------------------------------|---------------------------------|-------------------------------------|
| Raise 1  | Cards                        | `0 1px 2px rgba(0,0,0,.28)`     | `0 1px 2px rgba(16,24,40,.06)`      |
| Raise 2  | Popovers, menus, tooltips    | `0 4px 12px rgba(0,0,0,.35)`    | `0 4px 12px rgba(16,24,40,.10)`     |
| Raise 3  | Dialogs, drawers, toasts     | `0 12px 32px rgba(0,0,0,.45)`   | `0 12px 32px rgba(16,24,40,.16)`    |

Every shadowed element also keeps its 1px border — the border is what defines the edge; the shadow only communicates
altitude.

## 6. The interaction-state contract

Every interactive control implements this matrix. A control that skips a state is a bug.

| State          | Recipe                                                                                          |
|----------------|--------------------------------------------------------------------------------------------------|
| Rest           | Per-control spec.                                                                                  |
| Hover          | Fill controls: one visible surface step up (see overlay-hover rule §3.1). Bordered controls: `BorderHover`, or `ControlBorderHover` on an input (§3.3). Solid-accent controls: `Primary.Hover`. 90ms fade in, 140ms fade out. |
| Pressed        | One further surface step (or `Primary.Pressed`), applied instantly (0ms in, 90ms out).              |
| Focus-visible  | Keyboard focus only: 1px `BorderFocus` outline plus a 3px accent halo at 25% alpha outside the control bounds. Mouse/pointer focus shows no ring. |
| Selected / checked | §3.4 `SelectionFill` for items (with the neutral hover/press step painted beneath it); solid `Primary` fill for binary/committed single values; the §2 current-item marker (1px `Primary` border on nav rows, 2px `Primary` underline on top tabs, 1px `Primary` bordered disc on the current Step) — never a sliding bar. |
| Disabled       | Everything — content, fills, and border — dims at `DisabledOpacity` 0.45; the dimmed `Border` reads as `BorderSubtle` (no separate border swap); no hover/press response; cursor stays default. One exception, opt-in for a whole app: under `DisabledPrimaryLook.Neutral` (`ThemeManager.SetDisabledPrimaryLook`) a Primary button paints `Surface2` with a `BorderHover` outline and a `ForegroundMuted` label at full opacity. A disabled control shows its tooltip only with `Tooltip.ShowWhenDisabled`. |
| Invalid        | `Destructive` 1px border + 12px destructive message below with an icon; focus halo turns destructive while invalid. |
| Busy / loading | Control keeps its footprint; content swaps to a `Spinner` (or skeleton for containers); input is ignored but focus is preserved. |
| Drag (where supported) | Dragged item at 90% opacity with Raise 2 shadow; drop target shows a 2px accent insertion line. |

State fills never move content: hover/press/selection change fill, border, and foreground colors only — geometry
changes are reserved for motion patterns defined in §7.

## 7. Motion

Durations: **90ms** micro (hover fades, glyph color, current-item marker cross-fade) · **150ms** state (check marks, switch thumb) ·
**180ms** open (popovers, menus, tooltips) · **240ms** expressive (dialogs, drawers, toasts) · **320ms** large
surfaces (sheet, page transitions). Easing: `ease-out` (cubic-bezier 0.16, 1, 0.3, 1) for entrances; `ease-in-out`
(0.45, 0, 0.55, 1) for movement; entrances decelerate, exits accelerate and run ~60% of the entrance duration. This 60% law governs the entrance
patterns below (Pop, Slide, Unfold, and expressive large-surface reveals). Hover and press state fades are the
deliberate exception: a hover fades 90ms in / 140ms out (the slower out-fade absorbs transient pointer passes without
flicker) and a press applies at 0ms, releasing over 90ms, per the §6 state matrix.

Patterns (each maps to an existing framework mechanism):

- **Pop** (popover, menu, tooltip, hover card): fade 0→1 + scale 0.98→1 from the anchor edge.
- **Slide** (drawer, sheet, toast, banner): translate from the owning edge + fade; scrim fades separately.
- **Unfold** (accordion, collapsible, tree expand): height eases with content clipped; the chevron rotates in sync with
the height fraction. Row/inline disclosures (tree expand, inline code fold) use the 150ms state tempo; standalone
container disclosures (Accordion, Collapsible, dynamically inserted Alerts and Notification rows, file-dialog preview
panes) open at 180ms and close at ~110ms (the 60% exit — 110/180 ≈ 61%). This one close value is used everywhere; no
container closes at 120ms.
- **Current-item marker** (tabs, sidebar, steps): no travel motion — the marker (1px `Primary` border on nav rows,
  2px `Primary` underline on top tabs, 1px `Primary` bordered disc on the current Step; §2) is per-item state that
  cross-fades at the 90ms micro tempo when selection moves. Nothing slides between siblings.
- **Progress**: determinate bars animate width changes over 240ms; indeterminate uses a single sweeping segment.

Respect reduced motion: when the OS "Show animations" setting is off, durations drop to 0 (state changes apply
instantly) except progress indicators.

## 8. Iconography

Lucide glyph set (`IconKind`, ~1900 icons), stroke-drawn. Sizes: **16px** inside controls (buttons, inputs, menu
items), **20px** in navigation rails and page headers, stroke width 2px at 16px (scale proportionally). Icon color
follows the text color next to it; standalone icons use `Foreground` or `ForegroundMuted`, never `Border*`/`Surface*`.
Icon-only buttons require a tooltip.

## 9. Voice

Sentence case everywhere. Buttons name the action's result: "Save changes", not "Submit"/"OK" (dialogs' confirm button
restates the verb: "Delete 3 files"). An action keeps one name across its whole flow. Errors say what happened and what
to do next, without apology or blame. Empty states are invitations: one line of what belongs here + the action that
puts it there. Ellipsis (…) is used in two cases only: on a control that opens a dialog requiring further input
("Rename…", "Choose folder…"), and on an in-progress status label naming an ongoing action ("Saving changes…",
"Loading projects…"). Everywhere else, no ellipsis.

## 10. Accessibility and keyboard rules

Win32UI 1.0 has no UI Automation tree (see [known-limitations](known-limitations.md)), which makes the visual and
keyboard contract carry all of the accessibility weight:

- `Foreground` and `ForegroundMuted` clear ≥ 4.5:1 against every role surface. Large text and UI glyphs clear ≥ 3:1.
  Standard TextBox placeholders use `ForegroundMuted` on `SurfaceSunken`. `ContrastFloorTests` checks the rendered
  hint against the field fill at 4.5:1 across every built-in surface palette in both modes and presets.
  `ForegroundSubtle` remains available for decorative marks and disabled hints. It falls below 3:1 on some light
  surfaces. Use `ForegroundMuted` for essential tertiary text and empty-state glyphs. Check custom surfaces and
  wrapper-owned fills separately. Recheck contrast after palette or accent changes, including custom accents.
- Never encode meaning in color alone — pair semantic colors with an icon or text.
- Full keyboard operability: Tab order follows visual order; arrows move within composite controls (lists, menus,
  radio groups, grids); Enter/Space activate; Esc dismisses the nearest overlay. Focus-visible ring per §6.
- Focus is never lost: closing an overlay returns focus to its trigger; deleting a focused item moves focus to its
  neighbor.

## 11. Direct2D feasibility rules

The design language is bounded by what the Direct2D renderer does well. Specs and mockups must stay inside this box.

**Free (use anywhere):** solid fills; linear/radial gradients; 1px pixel-snapped hairlines; rounded rectangles (clamp
radius first, §5); arbitrary path geometry (icons, charts, signatures); per-shape opacity; box shadows via the
elevation ramp; DirectWrite text in the two families/weights of §4; clipping to rounded rects; translate/scale/rotate
transforms (pivot via world-space `TransformPoint` — D2D post-multiplies); per-frame animation through the
`FrameScheduler`/`TransitionEngine`.

**Budgeted (justify in the spec):** real Gaussian blur — expensive, reserved for the modal backdrop snapshot; large
animated shadows (animate opacity, not blur radius); continuous per-frame effects (must stop when idle); text
measurement mixing (use one measurement API per control — bold measured with the style flag differs from
weight-threshold measurement and clips tails).

**Out of bounds (do not design with):** CSS-style backdrop-filter on arbitrary elements; blend modes
(multiply/screen/overlay); per-pixel color filters (hue-rotate, saturate); variable-font weight animation;
letter-spacing animation; ambient looping decoration; skeuomorphic textures/noise; 3D perspective transforms.

## 12. Governance

Any new or revised control must: (1) use only tokens from this document — no literal colors, sizes, or durations in
control code; (2) implement the applicable §6 states for its interactivity level (a non-interactive control implements only Rest, Disabled, and Busy where relevant); (3) pick motion from §7's patterns; (4) pass the §11 feasibility
check; (5) ship a demo page and spec update per the [extending guide](extending-controls.md); (6) honor the **§13 layout & render contract** (sizing, overflow, clipping, alignment). Design-system changes
(new token, new pattern, new state) are made here first, then consumed by controls — never the other way around.
Because §3.6 makes the token set **exhaustive of state treatments** (selection, ghost-hover, accent-border, on-color
hover, highlight, disabled, focus, and the hover / press steps), a control has nothing left to compute: every colour,
size, radius, weight, and duration it paints resolves from a token or a §3.6 rule. This is enforced at compile time by
the `DRUI020` analyzer (in `Darkraise.Win32UI.Generators`, scoped to `Controls/**` + `Builder/**`), which flags
integer-literal colours, string font-families, and numeric literals in radius / padding / gap / weight / size /
duration positions, with a `[ThemeExempt("reason")]` escape hatch for the legitimate exceptions (1px hairline, 0.5px
snap, focus geometry, gradient / premultiply math, transparent endpoints). A consumer project opts in to the same
analysis of its own code by setting `DarkraiseThemeLiteralAnalysis=true` and importing
`src/Darkraise.Win32UI.Generators/Darkraise.ThemeLiteralAnalysis.props`; every file of that project is then analyzed,
at warning severity unless its own `.editorconfig` raises `DRUI020`.

## 13. Layout & render contract

The web platform hands every element a box model for free — intrinsic vs. available sizing, overflow clipping, min/max,
and alignment. Win32UI implements all of it from scratch, so the rules must be stated and uniform, or controls overflow
their bounds, clip their own shadows, or collapse at small sizes. This section is that contract. It is grounded in the
framework's single measure-then-arrange pass (`Control.MeasureOverride(available) → Size`, then
`ArrangeOverride(bounds)`) and its layout managers (`StackLayout`, `DockLayout`, `GridLayout`, `FlowLayout` plus the
`LayoutPrimitives` panels). Where the framework does not yet enforce a rule it is marked **[gap]** and belongs in
[known-limitations](known-limitations.md); the rule still stands as the contract.

### 13.1 Sizing — how a control decides its box

Available space flows *down* from the parent; content size flows *up* from children. Treat "unbounded available space"
as a **first-class state**, not a magic number — a control measured at unbounded size reports its content size, one
measured at a definite size may fill it. Per axis a control is sized one of three ways, in priority:

1. **Explicit** — a set `Width`/`Height` (`HasExplicitWidth`/`HasExplicitHeight`) always wins over hug and stretch; the
   control renders at that size and is pinned to its slot's start, never stretched.
2. **Stretch** — with no explicit size, a control fills the space its parent offers on an axis the parent stretches
   (a vertical Stack's cross axis, a Grid `Star` track, a Dock `Fill`).
3. **Hug** — otherwise the control is only as large as its content (measured with unbounded space on the hug axis =
   **`max-content`**).

**Resolved: universal `Min`/`Max`.** `Control.MinWidth`/`MaxWidth`/`MinHeight`/`MaxHeight` (0 = unset) clamp every
measured result through the public `Control.Measure` — max applied first, then min, **min winning over max**, an
ordering test-pinned against an inverted range (min above max). **[gap] Only `max-content`, no `min-content`.** The
hug axis is still measured at `int.MaxValue` (= `max-content`, no wrapping); a control cannot yet report its
`min-content` (smallest unbreakable extent), so a container still cannot shrink it honestly (the still-open enabling
fix for §13.5). One standing exception: a **Stretch**-aligned child's cross-axis size is derived directly from the
container's cross extent (capped by `Max`) and never consults the child's own `Min` — only the `Measure` path clamps
to `Min`, so `StackLayout` can still arrange a Stretch child narrower than its declared `MinWidth`/`MinHeight` in a
tight container.

### 13.2 Overflow & clipping

Default is **visible** — content paints where it is laid out, even past its container's box (the web default too). A
container clips its children only when it opts in.

**The ink-vs-layout rule (load-bearing).** Two kinds of overflow are handled separately:

- **Layout overflow** — a child's *content* extending past the parent's box. A container that clips removes this.
- **Ink overflow** — a control's own **shadow, focus halo, and outline**, which render *outside* its box by design. A
  control's own ink is **never** clipped by its own clip; only an *ancestor's* clip removes a descendant's ink.

This resolves the shadow-versus-clip tension: a container may clip its children to its content box **while its own drop
shadow still renders**, because the shadow is the container's ink, drawn outside the children's clip. Historically
`Panel.ClipsContent` was one protected boolean, subclass-only, that clipped everything or nothing, so containers
defaulted to no-clip to keep child shadows alive (a `Card` inside a `Stack` would otherwise be shorn). **Implemented**:
a public per-container **`Overflow`** property (`Visible` · `Hidden`) now exists on `Panel`, `Box`, and
`ContainerControl` — unset, it reports and preserves each class's existing effective clipping exactly (including a
subclass's own dynamic `ClipsContent`); set explicitly, it wins over any subclass default, clipping children to the
padding box inset by the border (as `VisualTreeRenderer` already does) while the container's own ink still renders
outside it. `Scroll`/`Auto` is deliberately not a value of this enum — it stays `ScrollViewer`'s own axis-based
`Overflow` property (§13.4). Content is never left to bleed past a boundary silently: it either clips or scrolls.

### 13.3 Text overflow

Single-line text **clips at the trailing edge** by default (never bleeds), matching `text-overflow: clip` — except
`Label` (`Controls/Label.cs`), which ellipsizes on truncation by default: any non-wrapping `Label` trims overflowing
text to an ellipsis (`…`) whether its width is explicit or hug-measured and then constrained by a parent, since an
auto-width label only overflows in exactly the constrained case ellipsis exists to catch. Other single-line consumers
clip until individually wired onto the same seam; `WindowTitleBar`'s title and `MenuRendering`'s item text (Menu /
ContextMenu / DropdownMenu) are wired, and known-limitations.md #7 tracks what else still hard-clips. Two opt-ins:

- **Ellipsis** — `IDrawingContext.DrawText(..., trim: true)` (`DWriteTextMeasurer.ApplyEllipsisTrimming`) trims a
  truncated single-line run to `…` instead of a hard cut. `Label` calls it for every non-wrapping instance by default;
  other controls opt in per call site — no further framework plumbing required.
- **Wrap** — `Label.Wrap` (off by default) reflows onto multiple lines on the natural line advance; `Textarea` is the
  multi-line input. Editable single-line `TextBox` horizontally scrolls to keep the caret visible instead of truncating.

### 13.4 Scroll — the only escape valve for legitimate overflow

When content is genuinely larger than its region, a `ScrollViewer` is the sole sanctioned answer: it measures content
at unbounded size, shows a bar when `content > viewport`, reserves the gutter so content lays out beside (not under) the
bar, always clips the viewport, and scrolls through the shared `SmoothScroller`. Its `Overflow` is `Vertical` (default)
/ `Horizontal` / `Both` / `Hidden` (clip, no bars). Overflow is never resolved by "let it paint beyond."

### 13.5 Distribution — how a container splits space among children

Each layout manager has one defined rule for dividing available space and one defined behavior when children don't fit:

| Manager | Main axis | Cross axis | Doesn't fit |
|---|---|---|---|
| `StackLayout` (Stack, Inline) | hug (sum of children); `Justify` distributes *positive* free space | `Align` (Stretch default) | overflows past the edge — **[gap] no shrink** |
| `DockLayout` (DockPanel) | each child hugs its dock edge; last child / `Fill` takes the remainder | stretch to the cross extent | remainder goes negative → overlap |
| `GridLayout` (GridPanel) | `Auto` hugs · `Star` fills leftover (collapses to 0 when none) · `Pixel` fixed | fill the cell | `Star`→0; `Auto`/`Pixel` overflow |
| `FlowLayout` (WrapPanel) | flow then **wrap** to a new line | line height = tallest item | wraps — the one manager that does |
| `UniformGridLayout` (UniformGrid) | equal cells | fill the cell | cells shrink with count |

**[gap] No shrink.** Unlike flexbox (`flex-shrink`, default 1), no manager compresses children when space is tight —
they overflow, which is why §13.2 clipping is the load-bearing backstop. The web's own lesson reinforces this: even a
shrink implementation bottoms out at each child's `min-content`, so **clipping is required regardless**. `Stack.Wrap`
and `Grid.Responsive` are accepted-but-inert stubs; wrapping is `WrapPanel` only.

### 13.6 Content alignment — horizontal and vertical

Alignment runs on the same two axes as distribution, named by role because they swap with orientation: the **main axis**
is the direction the container lays out; the **cross axis** is perpendicular. A vertical Stack's main axis is vertical;
a horizontal Inline's main axis is horizontal.

- **Cross-axis — `Align`:** `Start` · `Center` · `End` · **`Stretch` (default)**. Stretch fills the cross extent unless
  the child has an explicit cross size; the others place the child at its content size.
- **Main-axis — `Justify`:** **`Start` (default)** · `Center` · `End` · `Between` · `Around`. Distributes only
  *positive* free space; on overflow it collapses to `Start`.
- **Per-container defaults:** `Stack` cross = `Stretch` (so inputs share a column width), main = `Start`; `Inline`
  cross = **`Center`** (mixed-height rows align on their centers), main = `Start`; `Center` = both axes `Center`;
  `Grid`/`UniformGrid` cells fill; `Dock` fills the cross axis. Children never re-align on a state change (§6).
- **Text alignment — `Label.HAlign`/`Label.VAlign`:** `HAlign` (`leading` · `center` · `trailing`) places a text run
  within its own box on the inline axis, independent of the container's `Align`/`Justify`; `VAlign` (`top` (default) ·
  `center` · `bottom`) does the same on the block axis. Both are plain DirectWrite paragraph-centering (`SetParagraph
  Alignment`/`SetTextAlignment`), the same mechanism `TextBox`'s own text uses — sharing it is what puts a `Label`
  affix on the same visual line as its sibling `TextBox` text, e.g. `AdornedInput` centers a `Label` prefix/suffix
  because `DockLayout` stretches it to the full shell height. (This is geometric centering, not the cap-height
  scheme described immediately below — see that entry's **[gap]** note: nothing in the framework actually implements
  cap-height centering, `Label` included.)
- **Per-cell alignment (data surfaces):** align by content type — text leading, numbers **trailing in mono** so digit
  columns line up, checkbox / badge / avatar centered (`DataGridColumnAlignment`).

**Vertical centering is OPTICAL, not geometric (load-bearing).** Single-line text inside a fixed-height control is
centered on its **cap-height-to-baseline block**, not the font's line box — the UI/mono line box is top-heavy
(ascent ≫ descent), so geometric centering leaves the text ~1–2px high, obvious on compact rows and filled selected
states. Center the cap-height extent and let descenders hang below the midpoint. **Scope: single-line control labels
only** (buttons, badges, `Kbd`, tabs, list/menu rows, table cells, pagination, calendar days, step markers, segments).
Multi-line and stacked text (a title over a subtitle) lays out on the natural line advance — trimming the leading there
would collapse the gap between lines. (See §4.)

**[gap] Unimplemented.** Verified 2026-07-28 while building `Label.VAlign` (T-3.6): no control in `src/Darkraise.Win32UI`
implements cap-height/optical centering. `Kbd.cs:95` and `Badge.cs:421` both center with plain `vAlign: 1`
(`DWRITE_PARAGRAPH_ALIGNMENT.Center`). `Button.cs:346` computes `Floor((H − th) / 2)` from the *measured* text
height and draws at `vAlign: 0` — on a 32px row with `th ≈ 17.29px` that is `7px`, only `0.35px` off plain
paragraph-centering's `7.354px` (the same geometric convention, just floored to an integer pixel — not a
cap-height/baseline calculation). A `grep -rE "capheight|cap-height|ascent|baselineOffset"` across the project turns
up only an unrelated `MenuItemsView.CapHeight` (a max-height field). This matches a prior, still-open finding —
`reviews/2026-07-10-implementation-polish-review.md` §A-14 ("Single-line labels are geometrically centered, not
optical cap-height centered [P2]") flags the identical gap at `Button.cs`, `Toggle.cs`, and `ToggleSwitch.cs` and was
never fixed. Until this is actually built, treat this paragraph as a design target, not a description of current
behavior — `Label.VAlign` and every existing `vAlign: 1` call site in the framework use plain geometric centering.

**Safe alignment.** When centered or end-aligned content is *larger* than its container (centering would clip it on both
edges), fall back to `Start` so only the trailing edge is lost, never the leading edge of the content. **Enforced**
(CL-8): `StackLayout` clamps `Center`/`End` cross-axis offsets to the `Start` offset, so this is the alignment-under-
overflow rule, not just an aspiration.

### 13.7 Constraints & responsive reflow

- **`Min`/`Max`** clamp a resolved size, **min winning over max** — delivered on `Control.Measure` (§13.1).
- **Responsive reflow is component-local.** A control adapts to *its own* width, rebuilding its layout below a
  threshold (e.g. `ThemeSettings` restacks a labeled row from side-by-side to label-over-control below 380px). This is
  the container-query model, and because Win32 layout is a single top-down pass a control may safely read its own
  `Width` — which CSS forbids, since there it would feed back. **[gap]** No reusable mechanism yet; each control
  hand-rolls the threshold, and `Grid.Responsive` is an inert stub. The contract is a shared width-breakpoint helper so
  reflow is declared, not copy-pasted.

### 13.8 Relayout vs. repaint

Two distinct invalidations; using the wrong one is a bug:

- **`RequestHostLayout()`** — a *size-affecting* change (text, explicit size, border thickness, visibility, a
  layout-primitive property) walks up to the nearest render host and re-measures + arranges that subtree.
- **`Invalidate()`** — an *appearance-only* change (color, fill, state) schedules a `WM_PAINT`; geometry is untouched.
- **`InvalidateBoxStyle()`** — recomputes the cached box style and animates the change over the §7 state tempo.

A size-and-appearance change calls both. **[gap]** There is no `DesiredSize` cache or measure/arrange dirty-flag, so
each pass re-measures the subtree from scratch and `RequestHostLayout` runs synchronously — fine for typical trees, a
candidate for a measure cache under large animated or virtualized surfaces.
