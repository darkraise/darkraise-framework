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
| `ForegroundMuted`  | Secondary text, descriptions, inactive tab text  | `#A5ABB5` | `#5B6470` |
| `ForegroundSubtle` | Placeholders, disabled hints, tertiary metadata  | `#6B7280` | `#8B93A0` |

**Contrast rule:** anything meant to be seen uses a `Foreground*` token — never `Border*` or `Surface*` colors, which
are invisible against nearby surfaces. Functional empty-state glyphs (16–20px) and empty-state invitation text use
`ForegroundMuted` — meant to be read, they must clear the UI-glyph / tertiary-text floor (§10). `ForegroundSubtle` is
reserved for placeholders, disabled hints, decorative marks, and large (32–48px) illustrative empty-state art, whose
reduced salience is intentional.

### 3.3 Borders

| Token           | Role                                                | Dark      | Light     |
|-----------------|-----------------------------------------------------|-----------|-----------|
| `BorderSubtle`  | Barely-there separators: row dividers, chrome lines | `#23252B` | `#E6E9EE` |
| `Border` | Structural outlines: inputs, cards, popovers | `#2E3138` | `#D8DCE2` |
| `BorderHover`   | Outline on hovered inputs / bordered interactives   | `#3D4149` | `#C2C8D1` |
| `BorderFocus`   | Focused outline (accent)                            | Primary   | Primary   |

All structural borders are 1px. The only thicker strokes are the 2px active-tab underline (§2) and the 3px focus halo (see §6).

### 3.4 Accent and semantics

Each accent/semantic is a `ColorSet` with four stored members — **base**, **hover**, **pressed**, and
**foreground-on-color** (the text/glyph color on a solid fill of the base). Hover and pressed are *derived* from the
base, not authored: **hover = base lightened 8% in HSL lightness**, **pressed = base darkened 15%** (each clamped to
`[0,1]`). The on-color foreground is chosen by luminance so it clears contrast on the fill — white on mid/dark bases,
near-black on bright bases such as amber. The **subtle** treatment (below) is a *derived recipe*, not a stored member.

| Token         | Meaning                     | Dark base | Light base | On-color text |
|---------------|-----------------------------|-----------|------------|---------------|
| `Primary`     | Interactive, selected, current (default preset: Raise Teal) | `#14B8A6` | `#0D9488` | `#06211D` dark / `#FFFFFF` light |
| `Destructive` | Irreversible / dangerous    | `#F0564A` | `#DC2626`  | `#FFFFFF` |
| `Warning`     | Caution, at-risk            | `#F5A623` | `#B45309`  | `#231A02` dark / `#FFFFFF` light |
| `Success`     | Completed, valid            | `#3FB950` | `#15803D`  | `#04200B` dark / `#FFFFFF` light |
| `Info`        | Neutral information         | `#4C9AFF` | `#2563EB`  | `#FFFFFF` |

Subtle variants (for badges, alerts, selected rows): base color at 14% alpha over the host surface for fills, and the
base color itself (dark) / a 20% darkened base (light) for text on that fill.

**`SelectionFill` — the one selected / current / open item recipe.** A *derived* fill, not a stored token:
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

### 3.5 Chart colors

`ChartColors[0..4]`: teal `#14B8A6` (equals `Primary` by design — slot 0 tracks the active accent preset), indigo
`#5B6EF0` (offset off `Info`, ≈18° hue gap), violet `#8B7CF6`, gold `#D2A828` (offset off `Warning` — a muted gold
that clears Warning's saturated amber by both hue and tone), rose `#F06292` — stepped around the ring so series stay
distinguishable under any preset. **No chart slot may equal a semantic hue value** (this is why the former blue and
amber, which were literal copies of `Info` and `Warning`, were replaced — mirroring how `Syntax.Function` is offset off
`Info` in design/code.md). The two replacement hexes are PROVISIONAL pending §10 contrast re-verification before
sign-off. Never use chart colors for UI states.

## 4. Typography

Windows-native, zero-dependency: **Segoe UI Variable** (fallback **Segoe UI**) for UI text, **Cascadia Mono** (fallback
**Consolas**) for code and tabular data.

| Step      | Size | Weight | Usage                                          |
|-----------|------|--------|------------------------------------------------|
| Caption   | 11px | 400    | Timestamps, axis ticks, dense-grid metadata    |
| Small     | 12px | 400    | Secondary UI text, badges, table headers (600) |
| **Body**  | 13px | 400    | Default for all controls and content           |
| Emphasis  | 14px | 600    | Field labels in forms, list titles             |
| Title     | 16px | 600    | Card titles, dialog titles, section headings   |
| Heading   | 20px | 600    | Page titles                                    |
| Display   | 28px | 700    | Stats, empty-state numerals                    |

Weights: 400 regular, 600 semibold, 700 bold (display only). Never use 500 (renders inconsistently in GDI/DirectWrite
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
| `CellSm` | 24px | Compact buttons, toolbar buttons, grid inline editors |
| `Cell`   | 32px | Default buttons, inputs, combo boxes, list rows |
| `CellLg` | 40px | Prominent CTAs, touch-friendly forms            |

Specs use the `Cell*` names; `ControlHeightSm`/`ControlHeight`/`ControlHeightLg` are code-level synonyms of
`CellSm`/`Cell`/`CellLg` in `ThemeTokens.cs` and are not used in these guidelines.

Minimum interactive hit target: 24×24px logical, with ≥4px between adjacent targets.

Radii (`Radius.Rounded` axis default): `RadiusSm` 4 (checkboxes, badges, kbd, menu items), `RadiusMd` 6 (buttons,
inputs, segmented), `RadiusLg` 8 (cards, popovers, list containers), `RadiusXl` 12 (dialogs, drawers' exposed corners).
`RadiusButton` follows `RadiusMd` except at the Pill axis (9999). Uniform radius must be clamped to `min(w,h)/2` before
reaching Direct2D (D2D clamps per-axis and produces lopsided corners otherwise).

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
| Hover          | Fill controls: one visible surface step up (see overlay-hover rule §3.1). Bordered controls: `BorderHover`. Solid-accent controls: `Primary.Hover`. 90ms fade in, 140ms fade out. |
| Pressed        | One further surface step (or `Primary.Pressed`), applied instantly (0ms in, 90ms out).              |
| Focus-visible  | Keyboard focus only: 1px `BorderFocus` outline plus a 3px accent halo at 25% alpha outside the control bounds. Mouse/pointer focus shows no ring. |
| Selected / checked | §3.4 `SelectionFill` for items (with the neutral hover/press step painted beneath it); solid `Primary` fill for binary/committed single values; the §2 current-item marker (1px `Primary` border on nav rows, 2px `Primary` underline on top tabs, 1px `Primary` bordered disc on the current Step) — never a sliding bar. |
| Disabled       | Content and fills at 45% opacity; borders drop to `BorderSubtle`; no hover/press response; cursor stays default. |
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

- Text contrast: `Foreground` and `ForegroundMuted` clear ≥ 4.5:1 against every role surface; large text and UI glyphs
  clear ≥ 3:1. `ForegroundSubtle` is a deliberately low-contrast token (≈3.8:1 dark, ≈2.9:1 on a light base) for
  placeholders, disabled hints, and decorative marks — it does **not** meet the 4.5:1 body floor, and on light surfaces
  it is below 3:1, so essential tertiary text and empty-state glyphs use `ForegroundMuted`, not `ForegroundSubtle`. The
  palette is hand-tuned and there is no automated contrast check, so any palette or accent edit — and every custom accent
  — must be re-verified against these floors.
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
check; (5) ship a demo page and spec update per the [extending guide](extending-controls.md). Design-system changes
(new token, new pattern, new state) are made here first, then consumed by controls — never the other way around.
