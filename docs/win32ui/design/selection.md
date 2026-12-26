# Selection - design spec

Selection controls let the user pick one or more values from a known set — from a single yes/no bit (CheckBox) up to a
hierarchical path (CascadeSelect). The category shares four rules on top of the
[design system](../design-system.md). **(1) Binary indicators are 16px and solid-accent when on:** checkbox squares and
radio discs are 16×16px (the §8 icon grid), transparent with a 1px `Border` stroke when off, and solid `Primary` with an
on-color glyph when on — never a hollow accent outline. **(2) Field-family triggers share the input recipe:** ComboBox,
MultiSelect, and CascadeSelect triggers are `Cell`-height boxes with no fill of their own (the host surface shows
through), a 1px `Border` outline, `RadiusMd` corners, `BorderHover` on hover, and `BorderFocus` while focused or open.
**(3) Overlay lists share one panel recipe:** `SurfaceOverlay` fill, 1px `Border`, `RadiusLg`, Raise 2 shadow, opening
with the Pop pattern (180ms) from the trigger's bottom edge, option rows `Cell` tall with `Surface3` hover (the §3.1
overlay-hover rule) and the `SelectionFill` recipe (§3.4 — `Primary.Base` at 14% source-over the host, `Foreground` text) plus a 16px `Primary` check
glyph so selection is never encoded by fill alone. **(4) Selection state changes never move content** — fills, borders,
and glyphs change; geometry changes only through the §7 motion patterns named in each control's Motion section.

## CheckBox

### Purpose & when to use
Use CheckBox for an independent boolean the user submits later (form consent, feature flags in a settings form, row
inclusion). Do NOT use it for a setting that takes effect immediately — that is `ToggleSwitch`. Do NOT use a set of
checkboxes for a mutually exclusive choice — that is `RadioGroup`. The indeterminate state is for aggregate parents
(a select-all header over a partially selected set), never for "unanswered".

### Anatomy
- **Indicator:** 16×16px square, `RadiusSm` corners, vertically centered against the first line of the label.
- **Glyph:** checked = Lucide check drawn at 12px inside the box, 2px stroke, `Primary.Foreground` (on-color).
  Indeterminate = a horizontal 8×2px bar, `Primary.Foreground`, centered.
- **Label:** Body 13 `Foreground`, `SpacingSm` gap to the right of the indicator, left-aligned, top-aligned to the
  indicator's vertical center on line one (multi-line labels wrap under themselves, not under the box).
- **Optional description:** Small 12 `ForegroundMuted`, on its own line below the label, indented to the label's left
  edge (16px + `SpacingSm`), `SpacingXs` above.
- The full row (indicator + label + description) is one hit target, minimum 24px tall; standalone form rows use `Cell`.

### Variants & sizes
One size only — 16px indicators keep checkboxes aligned with 16px in-control icons everywhere (menus, list rows, grid
cells). Density comes from row height (24px inside dense lists, `Cell` in forms), never from shrinking the indicator.
Variant: **plain** (label only) and **described** (label + description line) — nothing else.

### States
| State | Recipe |
|---|---|
| Rest (unchecked) | Indicator fill transparent, 1px `Border` stroke; label `Foreground`. |
| Hover | Indicator stroke `BorderHover`; checked boxes go `Primary.Hover`. 90ms in / 140ms out. |
| Pressed | Stroke `BorderHover` + indicator fill `Surface1`; checked boxes `Primary.Pressed`. Instant in, 90ms out. |
| Focus-visible | 1px `BorderFocus` + 3px accent halo at 25% alpha around the **indicator only**, not the label. |
| Checked / indeterminate | Solid `Primary` fill, no stroke, on-color glyph per Anatomy. |
| Disabled | Whole row at 45% opacity; stroke drops to `BorderSubtle`; cursor default. |
| Invalid | Indicator stroke `Destructive`; a checked box strokes 1px `Destructive` outside its fill, past a 1px gap of the surface, so the stroke meets 3:1 against the background rather than the fill; 12px `Destructive` message with 16px icon below the row; focus halo destructive. |
| Busy | Indicator swaps to a 16px `Spinner`; footprint and label unchanged; input ignored, focus kept. |

Focus ring over a checked indicator: the `Primary` fill is the `BorderFocus` colour, so a flush `BorderFocus` ring
would vanish into it and leave only the 25% halo. On a checked or indeterminate box the ring takes the glyph's
on-colour (`Primary.Foreground`) one pixel inside the edge, framed by the fill on both sides, and the halo stays outside
the indicator; the ring then meets 3:1 against the fill. A selected RadioButton disc and a `Primary` Button fill take the
same on-colour inner ring.

### Motion
State pattern, 150ms: on check the fill cross-fades `transparent → Primary` while the check stroke draws in
tip-to-tail; on uncheck both reverse in 90ms (exit ≈ 60% of entrance). Indeterminate's bar scales horizontally
0.6→1 over 150ms. Hover/press are 90ms fills. Reduced motion: instant swap.

### Content & copy
Labels are sentence case, no terminal period, phrased as the state being true: "Enable crash reports", never
"Crash reports?" or "Enable crash reports.". Keep labels to one clause (≈ 6 words); move caveats to the description
line ("Reports never include file contents"). Never phrase a label negatively ("Don't send reports") — checked must
always mean more, not less.

### Keyboard & accessibility
Tab reaches the checkbox; Space toggles (three-state instances cycle unchecked → checked → indeterminate). Enter does
not toggle (it submits the form). The check glyph carries meaning, so on-color contrast against `Primary` must hold at
≥ 3:1 — the token palette guarantees this; custom accents must re-check. Never rely on the fill color alone: the glyph
is mandatory. Clicking the label or description toggles too.

### Do / Don't
- **Do** group related checkboxes under an Emphasis 14/600 heading with `SpacingSm` between rows. **Don't** bury an
  unrelated checkbox mid-group.
- **Do** use indeterminate only as a computed aggregate. **Don't** let a click land on indeterminate unless the
  control is explicitly three-state.
- **Do** keep the whole row clickable. **Don't** shrink the hit target to the 16px box.
- **Do** use `ToggleSwitch` for instant-effect settings. **Don't** add a "Save" button to a screen of switches or make
  checkboxes apply instantly.

### D2D notes
Pixel-snap the 1px stroke and clamp `RadiusSm` before D2D. Draw the check as one path and animate draw-in by stroking
a growing sub-segment (or clipping the stroke rect) — do not use opacity masks. Register with `FrameScheduler` only
while the 150ms transition runs and deregister when idle. The focus halo renders outside bounds — the row must not
clip it (`ClipChildren` off on the immediate parent).

## RadioButton

### Purpose & when to use
A single option within a mutually exclusive set. RadioButton never ships alone — a lone radio cannot be unselected and
is a design bug; use `CheckBox` for a single boolean. Always compose radios through `RadioGroup` (next section), which
owns keyboard, layout, and validation. This section defines only the atom's visuals.

### Anatomy
- **Indicator:** 16×16px circle. Unselected: transparent fill, 1px `Border` stroke. Selected: solid `Primary` disc
  (no stroke) with a 6px `Primary.Foreground` dot centered — the binary-control recipe of §3.4.
- **Label:** Body 13 `Foreground`, `SpacingSm` right of the indicator, aligned like CheckBox (indicator centers on
  line one; wrap under the label, not the circle).
- **Optional description:** Small 12 `ForegroundMuted` below, indented 16px + `SpacingSm`, `SpacingXs` above.
- Full row is the hit target, ≥ 24px tall.

### Variants & sizes
One size (16px), same reasoning as CheckBox. Variants: plain and described. There is no "card radio" here — a
selectable card composes `Card` + this indicator and is specced with Card.

### States
| State | Recipe |
|---|---|
| Rest | Transparent fill, 1px `Border` stroke; label `Foreground`. |
| Hover | Stroke `BorderHover`; selected discs `Primary.Hover`. 90ms/140ms. |
| Pressed | Stroke `BorderHover` + fill `Surface1`; selected `Primary.Pressed`. Instant in, 90ms out. |
| Focus-visible | 1px `BorderFocus` + 3px accent halo (25% alpha) around the circle only, never the label. |
| Selected | Solid `Primary` disc + 6px on-color dot. |
| Disabled | Row at 45% opacity, stroke `BorderSubtle`, no hover. |
| Invalid | Handled at group level (see RadioGroup); the atom shows a `Destructive` stroke when its group is invalid. |
| Busy | Not applicable — selection is local and instant. If committing is async, busy the surface or the confirm button, never the radio. |

### Motion
Dot scales 0→1 with a 150ms ease-out on select; the disc fill cross-fades in the same 150ms. Deselect reverses in
90ms. Because exactly one sibling selects while another deselects, the two animations overlapping is the "movement"
cue — no extra slide is added.

### Content & copy
Option labels are sentence case noun phrases or short verb phrases: "Every hour", "Manual only". Keep options parallel
in grammar and under ≈ 5 words; details go in the description. Never end with a period.

### Keyboard & accessibility
Keyboard is owned by RadioGroup (roving focus). The atom's obligations: the dot (not just the fill) marks selection so
state survives low-contrast rendering; on-color dot vs `Primary` disc ≥ 3:1; the whole row is clickable.

### Do / Don't
- **Do** keep 2–5 options per group visible. **Don't** use radios for 6+ options — use `ComboBox`.
- **Do** preselect the safest/most common option in settings. **Don't** preselect in consent or destructive flows.
- **Do** phrase options so exactly one can be true. **Don't** mix an "All of the above"-style option with radios —
  that is a checkbox set.
- **Do** disable individual unavailable options with a description saying why. **Don't** hide them.

### D2D notes
Circles are rounded rects at full clamp — clamp radius to `min(w,h)/2` explicitly to avoid D2D's per-axis lopsiding.
The 6px dot scale animation pivots at the disc center: compute the pivot via world-space `TransformPoint` (D2D
post-multiplies transforms). One `FrameScheduler` registration per animating atom, released when settled.

## RadioGroup

### Purpose & when to use
The composite that owns a set of RadioButtons: single value, one label, one validation message, one tab stop. Use it
whenever a choice is exclusive and all options deserve to be visible (2–5 options). NOT for exclusive choices that
switch content instantly and want a compact strip — that is `SegmentedControl`. NOT for 6+ options — `ComboBox`.

### Anatomy
- **Group label (optional):** Emphasis 14/600 `Foreground`, `SpacingSm` above the first option.
- **Options:** vertical stack of RadioButton rows. Gap `SpacingSm` (plain rows) or `SpacingMd` (described rows —
  descriptions need air to not read as the next option's label).
- **Described layout:** each row is indicator + two-line text block per the RadioButton anatomy; all descriptions
  share the same left edge (16px + `SpacingSm` indent) so the group scans as a table.
- **Horizontal layout (plain rows only):** options flow left-to-right with `SpacingLg` gaps; never horizontal with
  descriptions.
- **Validation slot:** 12px message row below the last option, `SpacingXs` gap.

### Variants & sizes
Vertical (default), horizontal (≤ 3 short plain options, e.g. "Yes / No / Ask"), and described. Sizes follow the atom:
one indicator size; row height from content.

### States
Group-level states compose the atom's matrix:
| State | Recipe |
|---|---|
| Rest / hover / pressed / selected | Per RadioButton, per row. |
| Focus-visible | Halo on the focused option's indicator only — never a ring around the whole group. |
| Disabled (group) | Every row at 45% opacity; group label too. |
| Disabled (single option) | Only that row dims; it is skipped by arrow navigation. |
| Invalid | All unselected indicators take a `Destructive` stroke; one 12px `Destructive` message + 16px icon below the group. Clears the moment a selection is made. |
| Busy | Not applicable (see RadioButton). |

### Motion
Only the atoms animate (150ms dot/disc). The group adds nothing — simultaneous select/deselect across two rows is the
motion.

### Content & copy
The group label names the decision, sentence case, no colon: "Update schedule". Options must be scannable without the
label repeated in each ("Every hour", not "Update every hour"). If no option is safe to preselect, the group starts
unselected and the validation message reads like an instruction: "Choose an update schedule".

### Keyboard & accessibility
The group is **one tab stop** with roving focus: Tab enters on the selected option (or the first, if none). Arrow
Down/Right moves to the next enabled option **and selects it** (Windows convention); Arrow Up/Left moves back; Home/End
jump to first/last enabled. Space selects when focus sits on an unselected option (initial entry with no selection).
Wrapping is on. Selection-follows-focus means options must never trigger destructive side effects on select.

### Do / Don't
- **Do** order options by likelihood or by scale (smallest → largest). **Don't** alphabetize a scale.
- **Do** use one described row for a dangerous option ("Delete history on exit — cannot be undone"). **Don't** color
  the radio itself destructive; the accent stays `Primary`.
- **Do** validate on submit and clear on select. **Don't** paint the group invalid while the user is still entering
  the form.
- **Do** keep one group per decision. **Don't** wire two visual groups to one value.

### D2D notes
Nothing beyond the atoms. The group panel must not clip indicator halos (`ClipChildren` off), and the invalid repaint
touches every row — invalidate the group's rect once, not per-atom.

## ComboBox

### Purpose & when to use
Single choice from a medium-to-large flat set (6–200 options) where screen space matters more than option visibility.
The **searchable variant** is mandatory above ~15 options. NOT for ≤ 5 options a user should compare — `RadioGroup` or
`SegmentedControl`. NOT for multiple values — `MultiSelect`. NOT for free text with suggestions — that is a `TextBox`
autocomplete. NOT for hierarchical data — `CascadeSelect`.

### Anatomy
- **Trigger:** `Cell` height (24/32/40 by size), no fill (host surface shows through), 1px `Border`, `RadiusMd`.
  Value text Body 13 `Foreground`, left padding `SpacingMd`, vertically centered, ellipsized. Chevron-down 16px
  `ForegroundMuted`, right inset `SpacingSm`; text right edge stops `SpacingSm` before the chevron.
- **Overlay:** shared panel recipe (intro rule 3). Width = trigger width (wider allowed for long options, never
  narrower); max height 8 × `Cell`, then scrolls. Vertical padding `SpacingXs` so row hover fills don't touch the
  panel border.
- **Option row:** `Cell` height, `RadiusSm` hover/selection fill inset `SpacingXs` from panel edges, text left-padded
  `SpacingSm`, optional 16px leading icon, selected check 16px `Primary` right-aligned with `SpacingSm` inset.
- **Search well (searchable variant):** pinned above the list, `Cell` height, `SurfaceSunken` fill, 1px `BorderSubtle`
  bottom hairline, 16px search icon `ForegroundMuted`, placeholder `ForegroundSubtle`.
- **Group headers (optional):** Small 12/600 `ForegroundMuted`, `SpacingSm` top inset, non-interactive.

### Variants & sizes
**Select** (default, read-only trigger) and **searchable** (adds the search well; the trigger stays read-only — typing
happens in the overlay, which keeps the trigger's ellipsized value stable). Sizes `CellSm`/`Cell`/`CellLg`; `CellSm`
drops horizontal padding to `SpacingSm` and is for toolbars and grid inline editors.

### States
| State | Recipe |
|---|---|
| Rest | 1px `Border`, host-surface fill, value `Foreground` or placeholder `ForegroundSubtle`. |
| Hover | `BorderHover`. 90ms/140ms. |
| Pressed | `BorderHover` + `Surface1` fill flash. Instant in, 90ms out. |
| Focus-visible | 1px `BorderFocus` + 3px accent halo (25%). Open state keeps `BorderFocus` regardless of focus origin. |
| Selected (row) | `SelectionFill` (`Primary` 14%) + `Foreground` text + 16px `Primary` check. Hovered rows `Surface3` (§3.1). |
| Disabled | 45% opacity, `BorderSubtle`, chevron included. |
| Invalid | `Destructive` 1px border + 12px destructive message with icon below; halo destructive while invalid. |
| Busy | Chevron swaps to a 16px `Spinner`; if open, the list shows 3 skeleton rows at `Cell` height. Trigger keeps focus. |

### Motion
Open: Pop, 180ms ease-out from the trigger's facing edge (fade 0→1, scale 0.98→1); close ≈ 110ms accelerate. Chevron
rotates 0°→180° over 150ms in sync. Row hover 90ms. Committing a value closes immediately — the new trigger text is
the confirmation; no extra flourish.

### Content & copy
Placeholder names the decision: "Select a region", sentence case, no ellipsis (nothing further opens). Options are
sentence case, parallel, ≤ 40 characters (they must survive the trigger's ellipsis). Search placeholder: "Search
regions". Filtered-empty state: one Small 12 `ForegroundMuted` centered line — "No matches" — never a giant empty
illustration inside a dropdown. A combo with zero options renders disabled with a description explaining why.

### Keyboard & accessibility
Closed: Alt+Down, F4, Enter, or Space opens; Up/Down changes the value directly (Windows convention); type-ahead jumps
by prefix. Open: Up/Down move the active row (wrap off), Home/End jump, Enter commits, Esc cancels **restoring the
value from before opening**, Tab commits and moves on. Searchable: printable keys go to the search well; Down enters
the filtered list. Focus returns to the trigger on close, always. The check glyph (not fill alone) marks the selected
row; active-row hover fill must be `Surface3` on the overlay surface.

### Do / Don't
- **Do** sort options by expected frequency, then alphabetically. **Don't** dump enum order at the user.
- **Do** match overlay width to trigger width. **Don't** let the overlay open narrower than its trigger.
- **Do** preselect the current value's row and scroll it into view on open. **Don't** open scrolled to the top with
  the selection off-screen.
- **Do** use group headers past ~20 options. **Don't** nest groups — that is `CascadeSelect`.
- **Do** keep the trigger read-only in the searchable variant. **Don't** turn the trigger into a free-text field.

### D2D notes
The overlay is its own HWND: it needs its own D2D render target, theme refresh on `TokensChanged`, and one Raise 2
shadow for the panel — never per-row shadows. Pop's scale pivots at the anchor edge via world-space `TransformPoint`.
Skeleton rows may not loop ambient shimmer — use the static skeleton fill. Clamp `RadiusLg` before D2D.

## MultiSelect

### Purpose & when to use
Multiple values from a medium set, displayed as removable chips in the trigger with a checkbox-list dropdown. Use for
filters, tag-like assignments from a **closed** vocabulary, recipient pickers. NOT for < 6 options — an inline
`CheckBox` group shows everything at once. NOT for open vocabularies where users create values — `TagsInput`. NOT for
long lists the user reviews and edits as a document — a dual `ListBox` or a checklist page.

### Anatomy
- **Trigger:** input recipe, min-height `Cell`, grows vertically as chips wrap (`SpacingXs` row gap), inner padding
  `SpacingXs`; chevron as in ComboBox. Placeholder shows when empty.
- **Chip:** `CellSm` height (24px), `RadiusSm`, `Surface2` fill, 1px `BorderSubtle`, Small 12 `Foreground` label with
  `SpacingSm` left padding, then `SpacingXs` gap and a 16px X glyph (`ForegroundMuted`) with `SpacingXs` right
  padding. `SpacingXs` gap between chips. Chip labels ellipsize at ~20 characters.
- **Overflow chip:** past 2 wrapped rows the trigger stops growing and the tail collapses into a "+4" chip (same
  recipe, `ForegroundMuted` label); hover shows a tooltip listing the hidden values.
- **Overlay:** shared panel recipe; each row = 16px CheckBox indicator (full CheckBox state recipe) + `SpacingSm` +
  label, row `Cell` tall. Optional pinned "Select all" row using indeterminate for partial selection, separated by a
  `BorderSubtle` hairline. Searchable variant adds the ComboBox search well.

### Variants & sizes
Default and searchable (mandatory above ~15 options). One trigger size (`Cell` min-height) — chips at `CellSm` do not
fit `CellSm` triggers, so there is no small variant; use a ComboBox with a count label ("3 filters") in cramped
toolbars.

### States
| State | Recipe |
|---|---|
| Rest / hover / pressed / focus-visible / disabled / invalid | As ComboBox trigger. Disabled dims chips with the rest. |
| Chip hover | X glyph gains a `Surface3` circular fill (16px) and goes `Foreground`. Chip body is not a button. |
| Row states | Full CheckBox matrix on the indicator; row hover `Surface3`; checked rows also take `SelectionFill` (`Primary` 14%). |
| Busy | Chevron → 16px `Spinner`; skeleton rows if open. |

### Motion
Overlay: Pop 180ms as ComboBox — and it **stays open** across toggles; closing after every pick is the cardinal
multiselect sin. Checkbox indicators animate per CheckBox (150ms). Chip add: 150ms fade + scale 0.98→1; chip remove:
90ms fade, then instant reflow (no width tween — layout animation is out of budget here).

### Content & copy
Placeholder: "Select tags". Chips show the option label verbatim. Overflow chip: "+{n}". Select-all row: "Select all".
Filtered-empty: "No matches". Never render a count as the only trigger content while options are chips elsewhere —
chips are the value display.

### Keyboard & accessibility
Closed trigger: open keys as ComboBox; Left/Right move a focus ring (standard halo) across chips, Delete or Backspace
removes the focused chip, Backspace with no chip focused removes the last chip. Open: Up/Down move rows, **Space and
Enter toggle without closing**, Esc closes (keeping all toggles — toggles commit instantly), Tab closes and moves on.
Focus returns to the trigger. Removing a focused chip moves focus to its neighbor (§10: focus is never lost). Checked
rows pair fill with the check glyph; chips pair the X with a tooltip "Remove {label}".

### Do / Don't
- **Do** keep the dropdown open across toggles. **Don't** close on first selection.
- **Do** show selected rows checked at the top group on reopen (selected-first sort). **Don't** reshuffle rows while
  the overlay is open.
- **Do** collapse to "+n" past two chip rows. **Don't** let the trigger grow unbounded and shove the form around.
- **Do** commit each toggle instantly. **Don't** add an "Apply" button inside the dropdown unless toggles are
  genuinely expensive — and then say so.

### D2D notes
Chip X hit areas are sub-control hit rects inside one HWND — hit-testing returns the deepest hit-visible control, so
the chip regions must be tracked as rects, not child controls, and the trigger must suppress its open-click when an X
consumed the press. Trigger height changes on wrap: request host layout, not just invalidate (§ size-affecting props).
One Raise 2 shadow on the overlay; chips get no shadow.

## ListBox

### Purpose & when to use
An always-visible scrollable list for choosing one or more items — pick-lists in wizards, source lists in
master-detail panes, anything where the options ARE the page content. NOT for choice-in-a-form that should collapse —
`ComboBox`. NOT for columnar data — `DataGrid`. NOT for hierarchy — `TreeView`. NOT for navigation — `Sidebar`.

### Anatomy
- **Container:** 1px `Border`, `RadiusLg`, no fill of its own (host surface shows through; place on `SurfaceBase` or
  `SurfaceRaised`), inner padding `SpacingXs` on all sides so row fills never touch the border.
- **Row:** `Cell` height, `RadiusSm` fill rect, text Body 13 `Foreground` left-padded `SpacingSm`, optional 16px
  leading icon with `SpacingSm` gap, optional Small 12 `ForegroundMuted` trailing metadata right-aligned.
- **Checkbox variant rows:** prepend a 16px CheckBox indicator + `SpacingSm`.
- **Row tooltip** (opt-in, `RowTooltipFor`): a row that cuts its text offers it whole, and one column of a row can have
  its own tip. One tip per list; it goes when the pointer leaves the row or that part of it, on a press, and while the
  list scrolls.
- **Scrollbar:** the framework's unified overlay scrollbar inside the padding.

### Variants & sizes
**Single** (default), **multi** (Ctrl/Shift ranges — for keyboard-fluent audiences), and **multi with checkboxes**
(each row carries an indicator — for audiences who won't discover Ctrl+click; toggling never clears other rows).
Row height is `Cell`; a dense 24px row mode exists for utility panes but drops the trailing-metadata slot.

### States
| State | Recipe |
|---|---|
| Rest | Row transparent, text `Foreground`. |
| Hover | Row fill one visible step above the host: `Surface1` on `SurfaceBase`, `Surface2` on `SurfaceRaised`. 90ms/140ms. |
| Pressed | One further step. Instant in, 90ms out. |
| Focus-visible | Container gets the standard `BorderFocus` + halo; the active row inside shows a 1px `BorderFocus` rounded outline (no halo — halos are for control bounds). |
| Selected | `SelectionFill` (`Primary` 14%) + `Foreground` text; checkbox variant also checks the indicator. Selected + hover: `SelectionFill` painted over the hover step. |
| Disabled (control) | 45% opacity, `BorderSubtle` container. Disabled single rows dim and are skipped by arrows. |
| Invalid | Container border `Destructive` + message below (e.g. "Choose at least one item"). |
| Busy | Rows replaced by skeleton rows at `Cell` height; container keeps size; focus preserved. |
| Drag (reorderable lists) | Dragged row 90% opacity + Raise 2 shadow; 2px accent insertion line between rows (§6 drag recipe). |

### Motion
Selection fill fades 90ms. Smooth scrolling via the shared `SmoothScroller`. No entrance animation — the list is page
content, not an overlay. Drag insertion line appears instantly.

### Content & copy
Row text sentence case, one line, ellipsized — never wrapped. Empty state (per §9, an invitation) centers in the
container: one Body 13 `ForegroundMuted` line plus the action that fills it: "No devices found" / "Scan again". Use
`ForegroundMuted` for any empty-state glyph (§10 — `ForegroundSubtle` is below the UI-glyph contrast floor).

### Keyboard & accessibility
Up/Down move focus (single: selection follows focus; multi: focus moves, Space toggles). Shift+Up/Down and
Shift+Click extend a range; Ctrl+Click toggles one; Ctrl+A selects all (multi). Home/End, PageUp/PageDown scroll by
page; type-ahead jumps by prefix where the list opts in (`TypeAhead`, off by default). Deleting a selected row moves
selection to its neighbor. Selected rows must keep ≥ 4.5:1 text contrast over `SelectionFill` — `Foreground` on the
token palette passes; the checkbox variant adds the redundant non-color cue for multi-selection.

### Do / Don't
- **Do** use checkbox rows when the audience won't know Ctrl+click. **Don't** ship plain multi-select to consumers.
- **Do** keep row content to icon + text + one metadata slot. **Don't** grow rows into cards — that is a different
  component.
- **Do** scroll the selected row into view on programmatic selection. **Don't** scroll on hover, ever.
- **Do** show the count somewhere ("3 of 40 selected") for multi. **Don't** make users count highlights.

### D2D notes
Virtualize rows (paint only the visible window); hover/selection fills are per-row rounded rects — clamp `RadiusSm`.
The insertion line is 2px `Primary`, pixel-snapped. Skeleton rows are static fills, not shimmering (ambient loops are
out of bounds). The container clips rows to its rounded rect — clip before scrolling transforms.

## SegmentedControl

### Purpose & when to use
2–5 mutually exclusive options that switch something **immediately and visibly** — view modes (list/grid), time ranges
(day/week/month), filter scopes. It is the compact, instant sibling of RadioGroup. NOT for navigation between pages —
`TabControl` (which carries the §2 current-item marker). NOT for form data submitted later — `RadioGroup`. NOT for 6+ or long-labelled
options — `ComboBox`. NOT for non-exclusive toggles — a toggle-button group.

### Anatomy
- **Track:** the fill is the variant's — `Surface1` for Filled/Elevated, the host surface showing through for
  Outlined — with a 1px `Border` outline at `RadiusMd`; heights `CellSm`/`Cell`/`CellLg`; segment fills inset 1px
  from the border (the Elevated chip floats on a 2px inset).
- **Segments:** equal width by default (hug-content allowed when labels differ wildly); end segments round their
  outer corners at `RadiusMd` minus the inset, interior segments are square; label Small 12/600 for `CellSm`, Body
  13/600 otherwise, optional 16px leading icon with `SpacingXs` gap, horizontal padding `SpacingMd`. A 1px `Border`
  separator sits between unselected neighbors (skipped beside the selection; Elevated has none).
- **Selection chip:** one solid `Primary` rounded rect filling the selected segment's inner rect, rendered under the
  labels; the selected label is on-color (`Primary.Foreground`) in Filled/Elevated and `Primary` in Outlined;
  unselected labels are `Foreground` (`ForegroundMuted` in Elevated).
- Vertical orientation mirrors all of this top-to-bottom.

### Variants & sizes
Three variants (`SegmentedVariant`): **Filled** (default), **Outlined**, and **Elevated**. **Filled** — a `Surface1`
track with the selected segment painted as a solid `Primary` chip filling the cell (`Primary.Foreground` label);
unselected labels `Foreground`, a hovered-unselected segment one visible step above the track (`Surface2` on
page-level hosts, resolved host-relatively per §3.1). **Outlined** — a transparent track (the host
surface shows through) with a 1px `Primary` outline around the selected segment over a `Surface2` inner fill and a
`Primary` label; for placement on already-sunken surfaces where a second well would over-nest. **Elevated** — a
`Surface1` track with the selection rendered as a *floating* inset `Primary` chip (the raised look), `ForegroundMuted`
unselected labels, and no inter-segment separators. Sizes `CellSm` (toolbars), `Cell` (default), `CellLg` (page-level
mode switches). The chip is the segmented counterpart of the §2 current-item marker — no underline or dot variants
exist.

### States
| State | Recipe |
|---|---|
| Rest | Track + labels per Anatomy. |
| Hover (unselected segment) | Segment fill one visible step above the `Surface1` track (`Surface2` on page-level hosts, resolved host-relatively per §3.1/§6); label `Foreground`. 90ms/140ms. |
| Pressed | One further step (`Surface3` on page-level hosts). Instant in, 90ms out. |
| Focus-visible | Halo + 1px `BorderFocus` around the whole control; the active segment is the selected one (selection follows focus). |
| Selected | `Primary` chip + on-color label; the chip stays `Primary.Base` under the pointer — re-clicking the selected segment is a no-op, so it offers no hover shift. |
| Disabled (control) | 45% opacity, `BorderSubtle` track border. Disabled single segments dim and are skipped. |
| Invalid | Not applicable — segmented always has a value. Never render an unselected segmented control. |
| Busy | Not applicable — switching is local. Busy the content region it controls instead. |

### Motion
Selection change is a 90ms micro-fade (§2): the old segment's chip clears and the new segment's chip paints in —
nothing slides between segments. Labels cross-fade between their unselected color and the on-color over the same
90ms. Hover fills 90ms.
Reduced motion: chip swaps instantly.

### Content & copy
Labels sentence case, 1–2 words, parallel ("Day", "Week", "Month"). Icon-only segments are allowed (view switchers)
but every icon-only segment requires a tooltip (§8). Never mix icon-only and text segments in one control.

### Keyboard & accessibility
One tab stop. Left/Right (Up/Down vertical) move selection immediately, wrapping; Home/End jump to first/last enabled.
Because selection follows focus, segments must never trigger destructive or expensive actions. On-color label vs
`Primary` chip ≥ 4.5:1 (token palette passes). The chip plus the label weight/color change gives a non-color-only cue
(position + boldness contrast).

### Do / Don't
- **Do** make the effect of switching visible next to the control. **Don't** use segmented for a value saved later.
- **Do** keep every segment enabled whenever possible. **Don't** disable more than one segment — collapse to fewer
  options instead.
- **Do** default to equal widths. **Don't** let one long label distort the rhythm — shorten the label.
- **Do** use `TabControl` when the options are page sections. **Don't** put a segmented control where the §2
  current-item marker belongs.

### D2D notes
The chip is a solid rounded rect; on selection change the old segment's chip fades out and the new segment's fades in
over 90ms — free under §11, but deregister from the `FrameScheduler` on settle. Chip and track radii need independent
clamping (`RadiusMd` vs inner rect). Pixel-snap the 1px track border; the chip renders under DirectWrite labels, so the
affected segments' labels repaint every frame of the cross-fade — keep the control's invalidation rect tight to its own
bounds.

## CascadeSelect

### Purpose & when to use
Single choice from a hierarchy (region → city → district, category → subcategory) presented as **one trigger with a
drill-in dropdown**: the overlay shows one level at a time and slides deeper as branches are chosen. Use when only the
leaf is a valid value and the tree is 2–4 levels deep. NOT for flat lists — `ComboBox`. NOT for selecting folder-like
branch nodes or deep exploratory trees — a `TreeView` in a popover. NOT for independent dimensions (each level
meaningful on its own) — separate ComboBoxes side by side.

### Anatomy
- **Trigger:** identical to the ComboBox trigger. The committed value renders as the full path, Body 13 `Foreground`,
  levels joined by " / " in `ForegroundMuted`; middle-truncate the path (keep the leaf visible, elide ancestors first).
- **Overlay:** shared panel recipe, fixed width = trigger width, max height 8 × `Cell`.
- **Level header (levels ≥ 2):** `Cell`-height row pinned at top — 16px chevron-left + parent label Small 12/600
  `ForegroundMuted` — separated from rows by a `BorderSubtle` hairline. Clicking it goes back one level; being an
  interactive target, it carries the same hover affordance as a drill-in row — `Surface3` fill + hand cursor.
- **Branch row:** `Cell` height, label `Foreground`, 16px chevron-right `ForegroundMuted` right-aligned (`SpacingSm`
  inset) marking "drills deeper".
- **Leaf row:** as a ComboBox option row (check glyph when it is the current value).

### Variants & sizes
Sizes `Cell`/`CellLg` (no `CellSm` — the path display needs room). One structural variant: **leaf-only** (default,
only leaves commit) and **any-node** (branch rows gain a separate "Select" affordance — discouraged; prefer modeling a
"All of {branch}" leaf instead).

### States
| State | Recipe |
|---|---|
| Trigger states | Identical to ComboBox (rest/hover/pressed/focus/disabled/invalid/busy). |
| Row hover | `Surface3` (overlay surface). Branch and leaf alike. 90ms/140ms. |
| Row pressed | `Surface3` held; instant in. |
| Selected (leaf) | `SelectionFill` (`Primary` 14%) + `Foreground` + 16px `Primary` check. On reopen, the overlay deep-opens to the committed leaf's level with it scrolled into view. |
| On-path branch | When reopened, ancestors of the current value get `SelectionFill` + a 16px `Primary` check (placed left of the row's chevron, both glyphs reserved so neither collides) plus `Primary` colored text, so the trail reads without relying on color alone. |
| Busy (async children) | Drilling into a loading branch shows 3 skeleton rows; header stays interactive so the user can back out. |

### Motion
Overlay opens with Pop (180ms) like ComboBox. Drilling: the level content translates left by ~25% of the panel width
while fading out as the child level slides in from the right, 150ms ease-in-out; going back mirrors it. The header
cross-fades in sync. Panel height eases (Unfold, 150ms) when adjacent levels differ in row count. Reduced motion:
levels swap instantly.

### Content & copy
Node labels sentence case, ≤ 25 characters (three joined levels must survive the trigger). Placeholder: "Select a
location". Path separator is " / " — no chevrons in the trigger text. Empty branch: "No options at this level" plus
the back header. Search is out of scope for CascadeSelect — if users need to search across levels, flatten the leaves
into a searchable ComboBox showing full paths.

### Keyboard & accessibility
Closed: opens like ComboBox. Open: Up/Down move rows; **Right or Enter drills into a branch**; Enter commits a leaf;
**Left or Backspace goes back a level** (at level 1, Left is a no-op — Esc closes); Esc cancels everything, restoring
the pre-open value; Home/End within the level. Focus returns to the trigger on close. The chevron-right is the
non-color cue distinguishing branches from leaves; it uses `ForegroundMuted`, never a `Border*` color (§3.2 contrast
rule).

### Do / Don't
- **Do** keep hierarchies to 2–4 levels. **Don't** drill five levels deep — restructure the data or use TreeView.
- **Do** deep-open to the current value on reopen. **Don't** dump the user back at level 1 to re-drill.
- **Do** middle-truncate the trigger path, preserving the leaf. **Don't** ellipsize the leaf away.
- **Do** model "any in this branch" as an explicit leaf ("All of Europe"). **Don't** make branch rows silently
  selectable.
- **Do** load children lazily with skeleton rows. **Don't** block the whole overlay on a branch fetch.

### D2D notes
The level slide renders both levels for 150ms — clip both to the panel's rounded rect **before** applying the
translate transforms, and drive both from one `FrameScheduler` registration. Height easing during level swaps
re-layouts the popover HWND; coalesce to one layout pass per frame. One Raise 2 shadow on the panel; skeleton rows
static. The overlay HWND needs its own render target and `TokensChanged` refresh like every floating surface — and
because that HWND resizes on nearly every frame of a drill, its render target must resize with it (see Window shell's
D2D notes); a surface left at the opening size scales the whole panel, stretching rows on the way in and compressing
them on the way back.

## FilterChip

_Status: shipped (`FilterChip`, `FilterChipGroup`)._

### Purpose & when to use

A small interactive pill the user toggles or removes to shape a view — filter bars over tables and galleries,
active-filter summaries, quick-facet toggles, and assist actions. Unlike `Badge` (a non-interactive label) and the chips
inside `TagsInput`/`MultiSelect` (which live in an entry well), a FilterChip stands alone in a bar and owns click, toggle,
and dismissal. Use it for a handful of visible, one-tap filters. Do NOT use it as the primary action (that is `Button`),
for a closed single-choice set that should collapse into one field (`ComboBox`/`SegmentedControl`), or to merely display
a status (`Badge`).

### Anatomy

- **Body** — a pill at `Cell` (32px) height — one step up from the in-well `TagsInput` chip (`CellSm`) because a
  FilterChip is a standalone tap target in a bar, not a token inside an input. Fully rounded: `RadiusPill`, a pill
  silhouette. `SpacingSm` horizontal padding. Rest fill is transparent over the
  host with a 1px `Border`; the recessed-well look is deliberately avoided so chips read as tappable, not as inputs.
- **Label** — Body 13px, one or two words, single line, sentence case. Chips do not truncate (they are short by
  contract); a full bar wraps to a new line via the hosting `WrapPanel`.
- **Leading slot (optional)** — a 16px `Icon` facet glyph, an entity `Avatar`/dot, or — for the filter variant — a 16px
  check that appears only when the chip is selected.
- **Trailing slot (optional)** — a 16px × remove glyph (with a `Surface3` circular hover fill) for removable chips; or a
  count segment in `ForegroundMuted` ("Labels 3") (the count shows in Filter and Choice modes); or a chevron for chips that open a value popover.
- **Selected fill** — `Primary` at 14% alpha with a `Primary` border and `Foreground` text (the `SelectionFill` primitive, §3.4),
  so a set chip reads as on without a solid slab.

### Variants & sizes

- **Filter (toggle)** — click flips selected/unselected in place; the group allows several selected at once (independent
  facets).
- **Removable** — carries the trailing × ; the body toggles like a Filter chip; a click on the × raises `RemoveRequested` without toggling, and the app removes the chip, which then fades out and the bar re-flows.
  Canonical for an "active filters" summary row.
- **Assist** — a one-shot action chip (leading icon + label) that runs a command and does not stay pressed ("Add filter",
  "Clear all"); visually the unselected chip with a ghost hover.
- **Choice** — a single-select group (radio semantics) where exactly one chip is selected; prefer `SegmentedControl` for a
  fixed 2–5 options in tight space — Choice chips are for the wrap-many case.
- **Dropdown** — a chip whose trailing chevron opens a `Popover`/`DropdownMenu` to pick the facet value ("Owner: Alice ▾").
- One size (`Cell` 32px). A `CellSm` (24px) `Dense` variant drops the whole leading slot (check, icon and busy spinner)
  for toolbar filter rows, so a selected Dense chip reads from its fill and border alone.
- `FilterChipGroup` hosts the chips in a wrapping bar; with `SingleSelection` it is the Choice group — one tab stop,
  arrows move selection and focus together. `Chips` is read-only: add and remove chips with `AddChip`/`RemoveChip`. The
  group does not act on `RemoveRequested`, so the app wires it, for example `chip.RemoveRequested += () =>
  group.RemoveChip(chip);`. `RemoveChip` takes the chip out of `Chips`, the tab order and hit-testing at once, moves
  focus on at once if the chip had it (to the single-selection tab stop, otherwise to the neighbour), and only then
  fades the chip out; its optional `removed` callback runs when the fade ends, and removing a chip that is still fading
  adds the callback to the pending removal.

### States

| State | Recipe |
|---|---|
| Rest | Transparent fill, 1px `Border`, `Foreground`/`ForegroundMuted` label. |
| Hover | Fill `Surface2` (on base) / `Surface3` (on overlay), border `BorderHover` (90ms in / 140ms out). |
| Pressed | Fill steps one surface darker instantly (0ms in / 90ms out). |
| Focus-visible | 1px `BorderFocus` + 3px 25%-alpha halo around the pill; mouse focus shows nothing. |
| Selected | `Primary` 14% fill + `Primary` border + `Foreground` text; a 16px leading check fades in (150ms) in Filter, Removable and Choice modes, so selection is never colour alone; a Dense chip has no leading slot and shows selection from fill and border. A hovered selected chip paints its neutral hover step (`Surface2`/`Surface3` per host) *beneath* the constant `SelectionFill`; the accent alpha stays 14% and never deepens to 20%. |
| Disabled | 45% opacity, border `BorderSubtle`, no hover/press, cursor default; a disabled selected chip keeps its accent fill at 45%. |
| Invalid | Not applicable — a filter chip cannot be invalid; the surrounding form owns validation. |
| Busy | Optional — an async (server-side) facet swaps the leading slot to a 16px spinner glyph until results land; the chip stays interactive. A Dense chip has no leading slot and shows no spinner. |

### Motion

- Toggle: fill and border crossfade 150ms; the leading check fades in or out over 150ms as selection flips (alpha only,
  no scale) — **reserve the check's width from rest** so toggling never reflows the bar.
- Remove: `RemoveChip` takes the chip out of the tab order and hit-testing and moves focus at once, then the chip fades
  out over 150ms and the bar re-flows instantly (no scale: the framework has no render-scale transform).
- Add: a new chip fades in 90ms in place.
- Reduced motion: when OS animations are off (`MotionSettings.AnimationsEnabled`) every duration above is 0, so fills
  and the check swap instantly and add and remove complete at once; the `removed` callback still runs.

### Content & copy

- Sentence case, ≤ 2 words: "Active", "Needs review", "This week". A value chip pairs facet and value with a colon:
  "Owner: Alice". A count chip shows the facet then a tabular count: "Labels 3".
- The remove tooltip is "Remove filter"; the clear-all assist chip is labeled, never an icon alone.
- An empty filter bar shows the assist "Add filter" chip, never a bare empty row.

### Keyboard & accessibility

- Each chip is a tab stop in the bar; a long bar may use roving focus (one outer tab stop, Left/Right between chips).
  Space/Enter toggles (or activates an assist chip); Delete/Backspace raises `RemoveRequested` on an enabled removable
  chip (a disabled chip ignores the key); `RemoveChip` moves focus to the neighbor at once.
- The **Choice** variant is a single-select group with radio semantics: the group is one tab stop, Left/Right (and
  Up/Down) move the selection *and* focus together so exactly one chip is ever selected, and Space/Enter is redundant
  with arrow movement rather than a toggle. This differs from Filter/Removable chips, where arrows only move focus and
  Space toggles the focused chip independently.
- Selection is not color-only: the selected chip pairs the `Primary` 14% fill with the `Primary` border and the optional
  leading check; the check-free Dense variant has only the fill and border, so an app that needs more may append "✓" to
  the label.
- Dropdown chips open with Alt+Down/Enter and follow the `Popover` focus contract.
- The × is not a separate tab stop by default (Delete requests removal); expose it as one only in a removal-heavy
  summary bar, and give it its own "Remove" name.

### Do / Don't

- **Do** use chips for a handful of visible, toggleable facets. **Don't** stack 30 chips where a `MultiSelect` belongs.
- **Do** double-encode selection with the check. **Don't** rely on the accent fill as the only "on" signal.
- **Do** reserve the check's width from rest. **Don't** let toggling reflow the bar.
- **Do** keep labels to a word or two. **Don't** truncate chip labels — shorten the copy instead.
- **Do** pair facet and value with a colon in value chips. **Don't** ship a value chip with no facet name ("Alice" alone
  is ambiguous).

### D2D notes

- The pill is a fully-rounded rect (no `Radius*` step — a pill cap); clamp the radius to height/2 before D2D so the caps stay symmetric.
- Selected fill is `Primary` at 14% composited over the host surface — composite the token, don't approximate with a
  lightened solid.
- The × hover fill is a `Surface3` circle behind the glyph; keep it inside the pill's right padding so it never clips the
  border.
- Add/remove tweens run on the `FrameScheduler` and unsubscribe at settle; a bar rebuild (filter reset) reflows once, not
  per chip per frame.
