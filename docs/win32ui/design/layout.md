# Layout - design spec

Layout controls are the invisible skeleton of every Darkraise screen: they own **all** spacing, alignment, and
structure so that leaf controls never carry margins of their own. The category has two painting members only — `Box`
(surface + padding) and `Border` (frame around one child) — plus the text primitive `Label`; every other control in
this spec renders nothing and must stay visually silent (no fills, no borders, no state feedback). Three shared rules
govern the whole category. **(1) The one-axis rule:** the space between siblings always comes from the parent's gap
(`Stack`/`Inline`/`Grid` gap, `WrapPanel` spacing), never from per-child margins; padding always comes from a
container (`Box`, `Card`, `Border`), never from a leaf. **(2) The rhythm ladder:** all gaps and paddings resolve to
the §5 token scale with fixed meanings — `SpacingXs` (4) binds an icon to its text or a control to its caption,
`SpacingSm` (8) separates related siblings (buttons in an action row, chips), `SpacingMd` (12, = `StackGap`) is the
default gap inside a group (form fields, list content), `SpacingLg` (16, = `ContainerPadding`) separates groups and
pads containers, `SpacingXl` (24) separates page sections. Nothing in the layout layer may use a pixel value outside
this ladder. **(3) The picker:** one child centered → `Center`; one child framed → `Border`; a padded/filled region →
`Box`; a vertical run → `Stack`; a horizontal run → `Inline`; a run that must wrap → `WrapPanel`; N equal columns with
content-sized rows → `Grid`; explicit tracks and spans → `GridPanel`; an edge-docked app scaffold → `DockPanel`;
identical cells on both axes → `UniformGrid`; pushing two groups apart → `Justify.Between`, with `Spacer` reserved for
single deliberate exceptions to a parent's rhythm.

---

## Box

### Purpose & when to use

`Box` is the padded region primitive: it gives a rectangle of content a surface role, interior padding, an optional
hairline, and a corner radius — nothing more. Use it to visually group content on the page (a settings block, a
recessed well, a subtle callout). Do NOT use it to fake a card — a real card has a Raise 1 shadow, title slot, and
scroll behavior; use `Card`. Do not use it for floating content (`Popover`/`ModalDialog` own overlay surfaces), and do not
use a `Variant.None` Box purely to add space between siblings — that is the parent's gap or, at worst, a `Spacer`.

### Anatomy

One rounded rectangle drawn behind the children:

- **Fill** — per variant (below); `None` paints nothing.
- **Hairline** — 1px `Border` when `Bordered`; drawn inside the bounds, pixel-snapped.
- **Radius** — per `Rounded` preset; content clips to the rounded inner edge when a fill or border is present.
- **Padding** — uniform, per `Spacing` preset; content area = bounds − 1px border (if any) − padding.

The `Spacing` presets (the `BoxPadding` enum: `None`/`Sm`/`Md`/`Lg`/`Xl`/`Density`) map to the token ladder: `None` 0 ·
`Sm` `SpacingSm` (8) · `Md` `SpacingMd` (12) · `Lg` `SpacingLg` (16) · `Xl` `SpacingXl` (24) · `Density`
`ContainerPadding` (16, the default for page-level regions). Children lay out via the Box's own layout manager
(default: vertical `Stack` behavior with `StackGap`).

### Variants & sizes

The surface `Variant` (the `BoxSurfaceVariant` enum) chooses the fill by role:

| Variant  | Fill                                | Use case                                                         |
|----------|-------------------------------------|------------------------------------------------------------------|
| `None`   | transparent                         | Pure padding/grouping; the default                                |
| `Muted`  | `SurfaceSunken`                     | Recessed wells: preview areas, code/output panes, drop zones      |
| `Card`   | `SurfaceRaised`                     | A raised block **without** card semantics (no shadow, no header)  |
| `Accent` | `Primary` at 14% alpha (§3.4 subtle)| Callouts tied to the current selection or an interactive context  |

`Rounded` presets (the `BoxRounded` enum): `None` 0 · `Sm` `RadiusSm` (4) · `Md` `RadiusMd` (6) · `Lg` `RadiusLg` (8, default for filled
boxes) · `Full` pill (radius clamped to `min(w,h)/2`). Rule of the hairline: **any Box with a fill is bordered** —
`Muted` and `Card` variants default `Bordered` on with `Border`; `Accent` defaults to a `Primary` at 25% alpha
(the §6 halo alpha) hairline so the callout still has a defined edge. A `None` Box is never bordered (use `Border` when you want a frame
without a fill). `BorderVariant` may recolor the hairline with a semantic hue (`Destructive`/`Warning`/`Success`/
`Info`) only when the box hosts a message of that meaning, and the content must then include a matching icon or text
— color alone never carries the meaning (§10).

### States

| State          | Recipe                                                                                       |
|----------------|-----------------------------------------------------------------------------------------------|
| Rest           | Per variant table above.                                                                        |
| Hover          | None. A Box never reacts to the pointer; if a region must be clickable, that region is a control (e.g. a list item), not a Box. |
| Pressed        | n/a — not interactive.                                                                          |
| Focus-visible  | n/a — a Box is never in the tab order and never paints a focus ring.                            |
| Selected       | n/a — selection belongs to items inside (the §3.4 `SelectionFill` recipe).                      |
| Disabled       | When a disabled subtree is hosted, the **children** render at 45% opacity per §6; the Box keeps its fill but drops its border to `BorderSubtle` so the dimmed group reads as one unit. |
| Invalid        | n/a on the Box itself — validation visuals belong to the input controls inside.                 |
| Busy           | Content swaps to `Skeleton` rows sized to the content it replaces; the Box fill, border, and padding stay fixed so the footprint never jumps. |

### Motion

None of its own. A Box never animates fill or size; when hosted inside a `Collapsible`/`Accordion` it participates in
the **Unfold** pattern (height eased by the host, content clipped, 150ms) but contributes no animation itself. Theme
and variant changes apply instantly.

### Content & copy

A Box has no text of its own. When it opens with a heading, the heading is a `Label` at the Emphasis step (14px/600),
sentence case, placed as the first child with `SpacingSm` below it. Empty `Muted` wells show a `Center` +
`ForegroundMuted` invitation line (see Center).

### Keyboard & accessibility

Not focusable, not in the tab order, hit-test transparent for anything its children do not consume. Contrast duty:
content placed on `Muted` or `Accent` fills must still meet 4.5:1 — use `Foreground`/`ForegroundMuted` tokens, which
are pre-checked against every surface; never place `ForegroundSubtle` body text on `SurfaceSunken`.

### Do / Don't

- **Do** default to `Spacing.Density` for page-level blocks so the container-padding token governs the whole app.
- **Don't** nest filled Boxes more than two deep — the raise ladder loses meaning; restructure with `Card` + plain Boxes.
- **Do** pair `BorderVariant.Warning` with a warning icon and message inside; **don't** ship a colored border alone.
- **Don't** dial a `Card`-variant Box into a pseudo-card with manual title rows — use the `Card` control.
- **Do** keep one padding preset per Box — asymmetric interior spacing means the content wants a `Stack`/`GridPanel` inside, not custom padding.

### D2D notes

Single rounded-rect fill + 1px stroke — free. Clamp `Rounded.Full` to `min(w,h)/2` before the D2D call (per-axis
clamping produces lopsided corners). Clip children to the rounded inner edge only when a radius > 0 is set; skip the
clip layer for square boxes to save a layer push. Never attach a shadow — shadows are `Card`/overlay territory.

## Stack

### Purpose & when to use

`Stack` is the default vertical container: children flow top-to-bottom with one token gap between them. It should be
the first container you reach for — most of every screen is a Stack of groups, each group a Stack of rows. Do NOT use
it for horizontal runs (`Inline`), for content that must wrap (`WrapPanel`), for two-dimensional alignment across
columns (`Grid`/`GridPanel`), or to pin a footer to the bottom of a variable-height region (`DockPanel`).

### Anatomy

Invisible. Children are measured top-to-bottom; between each visible pair the parent inserts exactly one gap. The
control paints nothing — no fill, border, or padding (wrap it in a `Box` when the group needs a surface).

- **Gap** — presets on the token ladder: `None` 0 · `Xs` `SpacingXs` (4) · `Sm` `SpacingSm` (8) · `Md` `SpacingMd`
  (12) · `Lg` `SpacingLg` (16) · `Xl` `SpacingXl` (24) · `Density` = `StackGap` (12) — **the default**.
- **Align** (cross-axis): `Start` / `Center` / `End` / `Stretch` — default `Stretch`, so inputs and list rows fill
  the available width without per-child width fiddling.
- **Justify** (main-axis): `Start` (default) / `Center` / `End` / `Between` / `Around` — only meaningful when the
  Stack is taller than its content (explicit height or a filling parent).

### Variants & sizes

No visual variants. Size is content-driven; give a Stack an explicit height only when using `Justify` distribution.
Gap choice is the variant, and it is semantic, not aesthetic: `Xs` caption-to-control, `Sm` related rows, `Density`/
`Md` fields within a form group, `Lg` between groups, `Xl` between page sections. A page body is therefore typically
`Stack(Gap.Xl)` of sections, each `Stack(Gap.Md)` of rows.

### States

Rest: invisible. Hover / pressed / focus-visible / selected / invalid: n/a — never interactive, never focusable,
paints nothing in every state. Disabled: propagates to children (each renders its own 45%-opacity recipe); the Stack
itself changes nothing. Busy: replace the children with `Skeleton` rows matching the expected count and heights at the
same gap, so the loaded layout lands without a jump.

### Motion

None. Reflow after add/remove/visibility changes is instant — the framework does not FLIP-animate layout positions
(continuous per-frame reflow animation is out of the §11 budget). Entering content animates itself (e.g. `Transition`
fade on the child), not the Stack.

### Content & copy

n/a — hosts children only. Order content by priority top-to-bottom: title, description, content, actions. Action rows
at the bottom of a Stack are an `Inline` with `Justify.End`.

### Keyboard & accessibility

Not focusable. Tab order = child declaration order, which must match the visual top-to-bottom order (§10) — never
reorder children visually with `Justify`/margins in a way that diverges from declaration order.

### Do / Don't

- **Do** nest Stacks to build rhythm (`Xl` sections → `Md` rows) instead of hand-tuning per-child margins.
- **Don't** use `Wrap` — it is a compatibility no-op by design; a wrapping run is a `WrapPanel`.
- **Do** keep `Align.Stretch` for form fields so inputs share one width; switch to `Start` for intrinsic-width content like badges.
- **Don't** insert empty Boxes or fixed-height filler children to space siblings — change the gap, or use one `Spacer` for a single documented exception.
- **Don't** give a Stack an explicit height just to center content — that is `Center`.

### D2D notes

Zero draw calls. Layout cost only: gap arithmetic is O(children); avoid re-instantiating the layout manager per frame
(gap/align changes should rebuild once, then `RequestHostLayout`).

## Inline

### Purpose & when to use

`Inline` is the horizontal counterpart of `Stack`: a single row of children with one token gap between them — button
rows, icon + text pairs, toolbar-like clusters, metadata rows. Do NOT use it when content can exceed the row width —
`Inline` never wraps; wrapping runs (tags, chips, filter pills) are a `WrapPanel`. Do not use it for column layouts
that must align across rows (`GridPanel`) or to dock a trailing element to the far edge of a variable-width bar when
the middle must stretch (`DockPanel`).

### Anatomy

Invisible single row. Same prop surface as `Stack` rotated 90°:

- **Gap** — same token presets; **default `Sm` (`SpacingSm`, 8)** — horizontal neighbors sit closer than vertical
  rows, and 8px keeps the ≥4px hit-target separation with room to spare. Use `Xs` (4) only for icon-to-label pairs
  inside one conceptual unit.
- **Align** (cross-axis, vertical): **default `Center`** — a row of mixed-height controls (a 32px `Cell` button next
  to a 13px label) aligns on its visual midline. `Stretch` is opt-in and only for children designed to fill (e.g. a
  full-height divider).
- **Justify**: `Start` default; `End` for dialog/card action rows; `Between` to push a leading group and trailing
  group to opposite edges.

### Variants & sizes

No visual variants. Height is the tallest child; never force Inline rows to `Cell` height — let the 32px controls
inside establish it. Canonical compositions: **action row** = `Inline(Gap.Sm, Justify.End)` with the primary action
last (rightmost); **icon row** = `Inline(Gap.Xs, Align.Center)` with 16px icons; **meta row** = `Inline(Gap.Sm)` of
Small-step labels separated by `ForegroundSubtle` "·" labels.

### States

Rest: invisible. Hover / pressed / focus-visible / selected / invalid: n/a — not interactive. Disabled: children
render their own disabled recipes. Busy: swap children for a single `Skeleton` line of the row's height, or per-child
skeleton blocks when the row's structure should stay legible.

### Motion

None. No reflow animation; children animate themselves.

### Content & copy

n/a — hosts children. In action rows the confirming action sits at the trailing edge and is named for its result
("Save changes"), per §9; destructive actions never sit adjacent to the primary without at least `SpacingSm` between.

### Keyboard & accessibility

Not focusable. Tab order = declaration order = left-to-right visual order. Keep ≥4px between adjacent interactive
children (the `Sm` default guarantees it); with `Gap.None` the children themselves must provide the separation.

### Do / Don't

- **Do** use `Justify.Between` to split a row into leading content and trailing actions instead of a grow-spacer.
- **Don't** rely on `Wrap` — it is a no-op; overflowing rows clip, so wrap-prone content belongs in `WrapPanel`.
- **Do** keep `Align.Center` so text baselines sit on the row midline next to taller controls.
- **Don't** simulate a table with nested Inlines — columns that must align across rows are a `GridPanel`.

### D2D notes

Zero draw calls. Watch overflow: an Inline wider than its parent clips at the parent bounds with no indicator — specs
composing Inline inside constrained widths must budget content or switch to `WrapPanel`.

## Center

### Purpose & when to use

`Center` centers exactly one child on both axes of the space it is given. Use it for empty states, busy spinners
replacing a container's content, placeholder wells, and splash/zero-data panes. Do NOT use it to center text inside
its own line (`Label.HAlign`), to center a row's items (`Inline` with `Justify.Center`), or to center a whole form —
forms are top-aligned Stacks with a max width, not vertically centered.

### Anatomy

Invisible. One child, centered horizontally and vertically. `MinHeight` controls the vertical claim: `None` — the
Center is content-sized (centering only happens if a parent stretches it); `Full`/`Screen` — the Center expands to
its parent's full bounds (both map to "fill parent"; retained mode has no viewport unit). Default for empty states:
`Full`.

### Variants & sizes

One variant. The canonical **empty state** child is a `Stack(Gap.Sm, Align.Center)` of: a 20px icon in
`ForegroundMuted` (outline style, never filled), one Body-step line of what belongs here, and optionally one action
button — total width ≤ 360px so the invitation reads as a unit. The canonical **busy state** child is a `Spinner`
(16px inline contexts, 20px panes) with an optional Body label at `SpacingSm` below.

### States

Rest: invisible. Hover / pressed / focus-visible / selected / invalid: n/a — not interactive. Disabled: child renders
its own recipe. Busy: `Center` **is** the busy-state scaffold for containers — hosts keep their footprint and mount
`Center(Spinner)` per §6.

### Motion

None of its own. Empty-state and spinner children fade in with the **Pop** pattern's fade half only (fade 0→1, 180ms,
ease-out, no scale) when they replace loaded content, so a fast load does not flash a fully-staged empty state.

### Content & copy

Empty states are invitations (§9): one sentence of what belongs here plus the action that puts it there — "No
projects yet" / "Create a project". Sentence case, no terminal period on the short line, no apology, ≤ 60 characters.
The action button restates the verb ("Create project"), never "OK".

### Keyboard & accessibility

Not focusable; the hosted action button participates in the tab order normally. Empty-state glyphs use
`ForegroundMuted` minimum (§3.2) — never `Border*`/`Surface*` tokens, which vanish against the well.

### Do / Don't

- **Do** give every scrollable content region a designed `Center` empty state — a blank well reads as a bug.
- **Don't** center forms or reading content vertically; centering is for states, not for pages.
- **Do** use `MinHeight.Full` inside fill-parent panes so the state lands mid-pane, not hugging the top.
- **Don't** stack two messages in one empty state — one line, one action.

### D2D notes

Zero draw calls. When used as the busy scaffold the hosted `Spinner` is the only per-frame animation; it must stop
ticking the `FrameScheduler` the moment the busy state unmounts (§11 continuous-effect budget).

## Grid

### Purpose & when to use

`Grid` is the equal-column grid: N equal-width columns, rows wrap every N children, each row as tall as its tallest
cell — the tool for card galleries, stat tiles, and settings panes that split into even columns. Do NOT use it for
explicit tracks and spans (`GridPanel`), for flowing content that should fill lines greedily (`WrapPanel`), for
identical square cells (`UniformGrid`), or for a single column (`Stack`).

### Anatomy

Invisible; geometry only. `Cols` preset ∈ {1, 2, 3, 4, 6, 12} — the 12-column mental model: pick the divisor of 12
that matches the content (2 for split panes, 3–4 for card galleries, 6 for tile walls, 12 only as a layout base for
spans once spans exist). `Gap` presets on the token ladder, **default `Md` (`SpacingMd`, 12)**; card galleries use
`Lg` (`SpacingLg`, 16) so the gap matches container padding. One gap value serves both axes. Cells are
`floor((width − gaps) / cols)` wide; children stretch to the cell width unless they carry an explicit width, and keep
their measured height.

### Variants & sizes

`Grid` recipes: **stat row** = `Cols3`/`Cols4` + `Gap.Md` of `Card`s; **gallery** = `Cols3` + `Gap.Lg`; **two-pane
settings** = `Cols2` + `Gap.Xl`. `Responsive` is accepted for API parity but is a no-op today — specs must choose a
column count that survives the app's minimum window width (assume 960px logical minimum unless the shell says
otherwise).

### States

Rest: invisible. Hover / pressed / focus-visible / selected / invalid: n/a — not interactive; selection and focus
belong to hosted cards. Disabled: children own their recipes. Busy: mount `Skeleton` blocks in the same `Cols`
structure as the expected content so the loaded grid lands without reflow.

### Motion

None. Column-count changes reflow instantly; do not animate track sizes (continuous relayout is outside the §11
budget). Newly loaded cells may fade in (90ms micro) individually; no staggered cascades.

### Content & copy

n/a — hosts children.

### Keyboard & accessibility

Not focusable. Tab order = declaration order, row-major (left-to-right, top-to-bottom) so keyboard order matches
reading order. Arrow-key grid navigation belongs to data controls (`DataGrid`), not layout grids.

### Do / Don't

- **Do** keep one `Gap` per `Grid` — mixed gaps inside a gallery break the scan rhythm.
- **Don't** put interactive rows inside a `Grid` to fake a table — tables with selection and sorting are `DataGrid`.
- **Do** pick a column count that survives the minimum window width; `Responsive` parity is a no-op today.

### D2D notes

Zero draw calls. `Grid` cell math must floor consistently so 1px remainders accumulate at the trailing edge rather
than producing uneven inter-cell gaps; hairlines drawn by hosted children must land on pixel boundaries — the grid
should arrange at integer coordinates only.

## GridPanel

### Purpose & when to use

`GridPanel` is the WPF-style track grid: explicit row/column definitions (`Auto`/`Star`/pixel) with cell assignment
and spans — the tool for forms (label column + field column), master-detail splits, and any layout where columns must
align across rows with mixed sizing. Do NOT use it for N equal columns with content-sized rows (`Grid`), for flowing
content that should fill lines greedily (`WrapPanel`), for identical square cells (`UniformGrid`), or for a single
column (`Stack`).

### Anatomy

Invisible; geometry only. Ordered row and column `GridDefinition`s — `Auto` (content-sized), `Star` (weighted share
of the remainder), or fixed pixels (rare; only for icon gutters at token sizes). Children are placed by `Cell(row,
col, rowSpan, colSpan)`. Track gaps are expressed as spacing rows/columns of a token size or via child alignment — the
canonical form layout is `Columns(Auto, Star)` with `SpacingLg` between label and field columns and `SpacingMd`
between rows.

### Variants & sizes

`GridPanel` recipes: **form** = `Columns(Auto, Star)`, labels right-aligned in the Auto column at the Emphasis step,
fields stretching in the Star column, rows `Auto` with `SpacingMd` rhythm; **master-detail** = `Columns(Star(1),
Star(2))` with a 1px `BorderSubtle` divider drawn by the hosted panes, not the grid.

### States

Rest: invisible. Hover / pressed / focus-visible / selected / invalid: n/a — not interactive; selection and focus
belong to hosted fields. Disabled: children own their recipes. Busy: mount `Skeleton` blocks in the same track
structure as the expected content so the loaded grid lands without reflow.

### Motion

None. Track changes reflow instantly; do not animate track sizes (continuous relayout is outside the §11 budget).
Newly loaded cells may fade in (90ms micro) individually; no staggered cascades.

### Content & copy

n/a — hosts children. Form labels in a `GridPanel` label column: sentence case, 1–3 words, no terminal colon.

### Keyboard & accessibility

Not focusable. Tab order = declaration order; declare `GridPanel` children row-major (left-to-right, top-to-bottom)
so keyboard order matches reading order — cell assignment does not reorder focus. Arrow-key grid navigation belongs
to data controls (`DataGrid`), not layout grids.

### Do / Don't

- **Do** pick `GridPanel` the moment two rows must share a column edge — nested Stacks never align across rows.
- **Don't** use pixel tracks for content columns; `Auto` and `Star` absorb font-size and localization changes.
- **Do** right-align form labels in the Auto column and vertically center them against the 32px `Cell` field row.

### D2D notes

Zero draw calls. Arrange at integer coordinates only so hairlines drawn by hosted children land on pixel boundaries;
distribute `Star` track rounding remainders deterministically to the trailing track so column edges stay crisp.

## Spacer

### Purpose & when to use

`Spacer` (the `SpacerControl` class in `Controls/SpacerControl.cs`) is an invisible fixed-size block used to add one
deliberate exception to a parent's gap rhythm — extra air before a dangerous action, a visual pause between a header
and its first group when no `Stack(Gap.Xl)` boundary exists. It is the layout tool of last resort. Do NOT use it as the primary spacing mechanism (that is the parent
gap), do not chain Spacers to build large distances (change the container structure), and do not use it to push
groups apart (`Justify.Between`; in toolbars, `ToolBarSpacer` is the grow element).

### Anatomy

An empty control measuring exactly `size × size` and painting nothing. Allowed sizes are the token steps only:
`SpacingXs` 4 · `SpacingSm` 8 · `SpacingMd` 12 · `SpacingLg` 16 · `SpacingXl` 24. Inside a `Stack` only its height
matters; inside an `Inline` only its width. A size-0 Spacer is meaningless and must not appear.

### Variants & sizes

The five token sizes are the variants. There is no flexible/grow variant by design — flexible distribution is the
container's job (`Justify`), and a grow-Spacer would hide distribution decisions inside the child list.

### States

Rest: invisible, always. All interaction states n/a — never hit-testable, never focusable, no disabled/busy
appearance. It must be `IsHitTestVisible = false` so it can never swallow a click aimed at the gap.

### Motion

None, ever.

### Content & copy

n/a.

### Keyboard & accessibility

Never in the tab order; contributes nothing to the accessibility surface. It must not be used to create the ≥4px
separation between hit targets — that separation comes from the parent gap so it cannot be forgotten.

### Do / Don't

- **Do** use a single `Spacer(SpacingLg)` before a destructive action in an otherwise `Gap.Sm` action row.
- **Don't** stack `Spacer + Spacer` — replace with the correct parent gap or a section boundary.
- **Do** prefer restructuring (splitting one Stack into two with a larger gap) over inserting Spacers.
- **Don't** give Spacer any size not on the token ladder — arbitrary pixels break the rhythm silently.

### D2D notes

Zero draw calls, zero layers. Keep `MeasureOverride` allocation-free — Spacers appear in large lists.

## Label

### Purpose & when to use

`Label` is the single text primitive: every piece of static text in the framework renders through it (or through a
control that embeds it), mapped onto the §4 type ramp. Use it for headings, body copy, field labels, captions,
metadata, and inline status text. Do NOT use it for editable text (`TextBox`/`Textarea`), for code (`CodeDisplay`),
for links or actions (a `Button` in its link variant), or for long scrollable documents (a content control inside a
`ScrollViewer`).

### Anatomy

A text run in a content box:

- **Type step** — one of the seven §4 steps; the step fixes size *and* weight together: Caption 11/400 · Small 12/400
  · Body 13/400 (default) · Emphasis 14/600 · Title 16/600 · Heading 20/600 · Display 28/700. Free-form weight
  overrides are banned (no 500, no fake bold); a step change is the only way to get bold.
- **Color role** — `Default` `Foreground` · `Muted` `ForegroundMuted` · `Subtle` `ForegroundSubtle` · semantic roles
  (`Primary`/`Destructive`/`Warning`/`Success`) for inline status text that is always paired with an icon or explicit
  wording.
- **Wrap** — opt-in. Non-wrapping labels that overflow truncate with an ellipsis (…) at the trailing edge — never a
  hard mid-glyph clip. Wrapping labels use line height ≈ 1.4× (body steps) / 1.2× (Title and up).
- **HAlign** — leading (default) / center / trailing. Trailing is reserved for numeric columns and form labels in an
  `Auto` grid column.
- **VAlign** — top (default) / center / bottom, paint-time only (no effect on measurement). `AdornedInput` sets this
  to center on any `Label` affix, since the affix sits in a `DockLayout` slot stretched to the full shell height and
  would otherwise paint above the inner field's vertically-centered text.
- **Match highlight** (optional) — a list of character ranges within the run, painted with a `Primary`-subtle
  background (the §3.4 subtle recipe) behind the matching glyphs to mark a search query inside a longer string
  (command palette results, filtered list rows, find-in-tree). The run stays one Label — ranges do not split it into
  separate controls, do not change weight or color role, and never alter measurement or wrapping. Empty range list =
  ordinary Label. `Highlight.Ranges` draws several runs for a fuzzy match; the command palette's rows use the same
  painter.

No padding of its own; the parent gap positions it (`SpacingXs` to the control it captions).

### Variants & sizes

The seven steps are the size variants; choose by role, not by taste: Caption — timestamps, axis ticks; Small —
secondary UI text, table headers (600 via the table's own header style); Body — everything by default; Emphasis —
field labels, list item titles; Title — card/dialog titles, section headings; Heading — page title (one per page);
Display — stats and empty-state numerals, always numeric or ≤ 2 words. Muted/Subtle roles apply to Caption–Body steps
only — a muted Heading is a contradiction (demote the step instead).

### States

| State          | Recipe                                                                                    |
|----------------|----------------------------------------------------------------------------------------------|
| Rest           | Step + color role above.                                                                       |
| Hover / Pressed| n/a — Labels are not interactive; interactive text is a link-variant `Button`.                 |
| Focus-visible  | n/a — never focusable.                                                                         |
| Selected       | n/a — Labels are not text-selectable in 1.0; copyable text is a read-only `TextBox`.           |
| Disabled       | When captioning a disabled control: 45% opacity, matching the control it labels.               |
| Invalid        | As a validation message: Small step, `Destructive` role, 16px alert icon at `SpacingXs`, placed `SpacingXs` below the invalid input (this is the §6 invalid message). |
| Busy           | n/a — a loading text region shows a `Skeleton` line of the same step height, not a placeholder label. |

### Motion

None. Text never animates per §11 (no weight or letter-spacing animation). Color-role changes (e.g. a value turning
`Destructive`) snap or ride the 90ms micro fade of the owning control.

### Content & copy

Sentence case everywhere, including headings — ALL-CAPS is banned outside `Kbd`. Field labels 1–3 words, no terminal
colon. Body lines target a 60–75 character measure; enable `Wrap` rather than letting copy run wider. Truncation is a
last resort — if a Title truncates routinely, shorten the copy or widen the region. Numbers in data contexts use
Cascadia Mono via the hosting control, not Label weight tricks.

### Keyboard & accessibility

Not focusable. Contrast duty is Label's core obligation: `Foreground` and `ForegroundMuted` meet 4.5:1 on all
surfaces; `ForegroundSubtle` meets only 3:1 headroom and is therefore restricted to placeholder/metadata roles at
Caption–Body sizes — never for load-bearing instructions. Semantic-colored text always carries a second signal (icon
or wording) per §10.

### Do / Don't

- **Do** pick the step by role; if you want "Body but bold", the role you actually want is Emphasis.
- **Don't** set free-form pixel sizes or weight 500 — steps only.
- **Do** give captions `Muted` and metadata `Subtle`; keep `Default` for content the user came to read.
- **Don't** use a Label as a click target — no cursor change, no focus, no accessibility surface; use a link Button.
- **Do** enable `Wrap` for any description longer than one line at minimum window width.

### D2D notes

One DirectWrite draw per label. Measurement and drawing must use the same weight source — measure with the numeric
weight (≥600 threshold) exactly as drawn, or bold tails clip (§11 text-measurement mixing). Wrapping labels re-measure
on width changes; pin an explicit width on labels bound to fast-changing values so per-frame updates repaint without
relayout. Ellipsis truncation uses DirectWrite trimming, not manual substring fitting. Match-highlight ranges paint as
filled rounded rects *behind* the single text layout (from `HitTestTextRange` metrics), then the one text draw goes on
top — never draw the run in segments, which would double-draw and ghost the glyph edges (§11 text-overlay ghosting).

## DockPanel

### Purpose & when to use

`DockPanel` pins children to the edges of a region in declaration order, with the last child filling the remainder —
the application scaffold: menubar/toolbar top, statusbar bottom, sidebar left, content fill. Also the row-scale tool
for "fixed thing at the edge, stretching thing in the middle" (an input with a trailing button). Do NOT use it for
simple linear runs (`Stack`/`Inline`), for proportional splits (`GridPanel` with `Star` tracks), or for resizable
splits (`Resizable`).

### Anatomy

Invisible. Each child docks `Top`/`Bottom`/`Left`/`Right`, consuming its measured thickness from that edge of the
remaining rectangle; declaration order is priority order (earlier children claim full edge length). `LastChildFill`
defaults on — the final child takes the remaining rectangle. DockPanel has no gap property: docked chrome regions
(toolbars, statusbars, sidebars) touch, separated by their own 1px `BorderSubtle` chrome hairlines; when interior
breathing room is needed the filled center wraps its content in a `Box(Spacing.Density)`.

### Variants & sizes

One variant. Canonical scaffolds — **app shell**: `Top` menubar (`SurfaceHeader`), `Top` toolbar (`SurfaceHeader`),
`Bottom` statusbar (`SurfaceHeader`), `Left` sidebar (`SurfaceSidebar`, 256px expanded / derived collapsed width per
the Sidebar spec), fill = content on `SurfaceBase`. Each docked strip owns its `BorderSubtle` hairline on the edge facing
the content. **Pane scaffold**: `Top` pane header (`Cell` height), `Bottom` action row, fill = scrolling content.

### States

Rest: invisible. Hover / pressed / focus-visible / selected / invalid: n/a — not interactive. Disabled: children own
their recipes. Busy: the fill region hosts the busy scaffold (`Center(Spinner)` or skeletons); docked chrome stays
live.

### Motion

None of its own. Sidebar collapse/expand animates inside the docked child (width ease 240ms, ease-in-out, per the
Sidebar spec); the DockPanel simply relayouts each frame the child's width changes — acceptable because it is bounded
and event-driven, not ambient.

### Content & copy

n/a — hosts children.

### Keyboard & accessibility

Not focusable. Declaration order = tab order, so declare in scan order: top chrome, left rail, content, bottom
chrome. Focus must land in the content fill by default when a window opens; chrome strips are reachable but never the
initial focus.

### Do / Don't

- **Do** build every window's top level as a DockPanel — it is the only container that keeps chrome fixed while content scrolls.
- **Don't** dock two children to the same edge when one of them is conceptually inside the other — nest instead.
- **Do** keep `LastChildFill` on; a DockPanel without a fill child is usually a misused Stack.
- **Don't** use DockPanel for 50/50 or golden-ratio splits — those are `GridPanel` `Star` tracks.
- **Do** let each docked strip draw its own facing hairline (`BorderSubtle`); the DockPanel itself paints nothing.

### D2D notes

Zero draw calls. Edge thicknesses come from children's measure; ensure docked strips measure to whole pixels so the
fill region starts on a pixel boundary and the strips' hairlines stay crisp.

## WrapPanel

### Purpose & when to use

`WrapPanel` flows children along one axis and wraps to a new line/column when space runs out — the container for
tags, chips, filter pills, color swatches, and thumbnail walls where the item count is unknown and items keep their
intrinsic size. It is the **only** wrapping container: `Stack.Wrap`/`Inline.Wrap` are no-ops by design. Do NOT use it
where column edges must align (`Grid`/`UniformGrid`), for single-line rows (`Inline`), or for data collections
needing selection and virtualization (`ListBox`).

### Anatomy

Invisible. `Orientation.Horizontal` (default) fills left-to-right, wrapping top-to-bottom; `Vertical` fills
top-to-bottom, wrapping left-to-right (rare; only for fixed-height galleries). Spacing is two values — main-axis and
cross-axis — both on the token ladder, **default `SpacingSm` (8) × `SpacingSm` (8)**; dense chip fields may drop to
`SpacingXs` (4) cross-axis when chips are ≤ 24px (`CellSm`) tall. Lines are as tall as their tallest item; items are
top-aligned within their line (leading alignment, matching text flow).

### Variants & sizes

One variant; the spacing pair is the knob. Recipes: **tag field** = horizontal, 8×8, `CellSm`-height tags; **swatch
palette** = horizontal, 4×4, fixed-size square swatches (though a strictly-N-per-row palette is a `UniformGrid`);
**thumbnail wall** = horizontal, `SpacingMd` × `SpacingMd`, fixed-size thumbnails.

### States

Rest: invisible. Hover / pressed / focus-visible / selected / invalid: n/a — not interactive; chips and tags carry
their own state recipes. Disabled: children own their recipes. Busy: skeleton chips (3–5 `Skeleton` blocks of typical
chip width) at the same spacing.

### Motion

None. Rewrap on resize is instant; items entering (a tag being added) may fade in at 90ms, and removal is instant —
no slide-to-fill reflow animation (outside the §11 budget).

### Content & copy

n/a — hosts children. An empty wrap field shows the host control's placeholder (e.g. `TagsInput` copy), not an empty
state of its own.

### Keyboard & accessibility

Not focusable. Tab order = declaration order = flow order, which matches reading order by construction. The 8×8
default spacing satisfies the ≥4px hit-target separation; never drop main-axis spacing below `SpacingXs` between
interactive chips.

### Do / Don't

- **Do** reach for WrapPanel the moment an `Inline` could overflow — clipping a row of chips is a defect.
- **Don't** stretch children to line width — wrap items keep intrinsic size; stretching rows belong to `Grid`.
- **Do** keep both spacing values equal unless line height differs visibly from item height.
- **Don't** wrap heterogeneous content (a form field next to chips) — wrapping is for homogeneous collections.

### D2D notes

Zero draw calls. Wrap measurement is O(children) per pass; guarantee integer line advances so hairline-bordered chips
on consecutive lines stay pixel-snapped. Large walls (hundreds of thumbnails) should live in a `ScrollViewer` and
virtualize at the host-control level — WrapPanel itself does not virtualize.

## UniformGrid

### Purpose & when to use

`UniformGrid` divides its bounds into identical cells — same width, same height — filled row-major: keypads, month
grids, swatch matrices, emoji pickers, dashboard tiles of enforced equal footprint. Its guarantee is uniformity: no
cell is ever content-sized. Do NOT use it when rows should size to content (`Grid`), when items keep intrinsic size
and flow (`WrapPanel`), or when tracks differ (`GridPanel`).

### Anatomy

Invisible. `Rows`/`Columns` set the matrix; leaving either at 0 derives a near-square grid from the child count
(ceil(sqrt(n)) columns). `FirstColumn` leaves n leading cells of the first row empty (calendar-style month starts).
Cell size = (bounds − gaps) / count per axis; children stretch to fill their cell. Spacing is a per-axis pair on the
token ladder, **default `SpacingSm` (8) × `SpacingSm` (8)**; touch-dense pickers (swatches) may use `SpacingXs` (4).

### Variants & sizes

One variant; the matrix and spacing are the knobs. Recipes: **calendar month** = 7 columns, `SpacingXs`, square day
cells ≥ 32px (`Cell`); **swatch matrix** = fixed columns, 4×4, square swatches ≥ 24px (`CellSm`) with the picker
handling selection; **tile dashboard** = 2–4 columns, `SpacingLg`, `Card` children absorbing the uniform cell.

### States

Rest: invisible. Hover / pressed / focus-visible / selected / invalid: n/a on the grid — day cells, swatches, and
tiles implement §6 themselves (selected swatch = solid `Primary` ring per the ColorPicker spec; selected day = the
Calendar spec's recipe). Disabled: children own their recipes. Busy: skeleton tiles in the same matrix.

### Motion

None. Matrix changes reflow instantly.

### Content & copy

n/a — hosts children. Cells that can be empty (trailing cells of a derived grid) render nothing — no placeholder
outlines.

### Keyboard & accessibility

Not focusable itself. Hosts that need 2D arrow-key movement (calendars, swatch pickers) implement roving focus in the
host control, using the grid only for geometry; the grid must expose stable row-major child order so arrow math is
index arithmetic. Interactive cells must each meet the 24×24px minimum hit target — with `SpacingXs` the cell content
itself provides it.

### Do / Don't

- **Do** use `FirstColumn` for calendar month offsets instead of injecting invisible placeholder children.
- **Don't** put intrinsically different-sized content in a UniformGrid — the tallest child dictates every cell and short cells look broken.
- **Do** set explicit `Columns` for semantic grids (7 for weeks); leave derivation for ad-hoc palettes only.
- **Don't** nest a UniformGrid to fake spans — mixed spans are `GridPanel`.

### D2D notes

Zero draw calls. Cell division must distribute rounding remainders deterministically (trailing edge) so equal cells
are equal to the pixel; per-cell hairlines drawn by children then align into a clean lattice.

## Border

### Purpose & when to use

`Border` is the explicit frame decorator: a 1px hairline, corner radius, optional interior fill, and padding around
exactly one child — the tool for framed previews, image thumbnails clipped to a radius, keyboard-shortcut key faces,
and ad-hoc outlined groupings where `Box`'s surface variants are wrong. Reach for `Box` first; choose `Border` only
when you need per-edge thickness, a custom border color as the point of the element, a rounded clip on arbitrary
content, or a frame without any surface fill. Do NOT use it for input frames (inputs draw their own §6 border
states), for cards (`Card`), or as a divider (`Divider`).

### Anatomy

- **Frame** — default 1px `Border` on all edges; `BorderThickness` allows per-edge overrides (e.g. a thicker single
  edge — though the §2 current-item marker remains the Sidebar/Tabs signature and must not be imitated decoratively).
- **Radius** — default `RadiusLg` (8), the "framed container" step; override down to `RadiusSm` for small chips/key
  faces. Uniform radius clamps to `min(w,h)/2`.
- **Background** — optional fill inside the frame; default none. When set, use surface tokens (`SurfaceSunken` for
  wells, `SurfaceRaised` for lifted framings) — arbitrary colors only in explicitly custom-branded content.
- **Padding** — **default `SpacingMd` (12)**: a frame touching its content reads as an error. `Padding.None` is the
  explicit opt-out for edge-to-edge clipped content (images, maps, code previews).
- **Clip** — content always clips to the rounded inner edge.

### Variants & sizes

No named variants; three canonical recipes: **framed preview** = 1px `Border`, `RadiusLg`, `SurfaceSunken` fill,
`SpacingMd` padding; **media clip** = 1px `Border`, `RadiusLg`, no fill, zero padding, image child clipped to the
radius; **key face** = 1px `Border`, `RadiusSm`, `SurfaceRaised` fill, `SpacingXs` padding, Caption-step mono label
(the `Kbd` pattern). Semantic border colors follow the same rule as Box: only with a matching icon/text inside.

### States

| State          | Recipe                                                                                     |
|----------------|-----------------------------------------------------------------------------------------------|
| Rest           | Per recipe above.                                                                               |
| Hover          | None by default. When a Border frames a clickable child that fills it (e.g. a media tile), the child drives the state and the frame may step to `BorderHover` in sync — the Border itself never hit-tests. |
| Pressed        | n/a — not interactive.                                                                          |
| Focus-visible  | n/a — never focusable; a focusable framed tile is its own control that draws the §6 ring outside its bounds. |
| Selected       | n/a — selectable framed items (swatches, thumbnails in pickers) implement §3.4 in the host control. |
| Disabled       | Frame drops to `BorderSubtle`; hosted content renders at 45% opacity per §6.                    |
| Invalid        | n/a — validation frames belong to input controls.                                               |
| Busy           | Content swaps to a `Skeleton` block; frame, radius, and padding stay fixed.                     |

### Motion

None. Border color changes ride the owning interaction's 90ms micro fade when synced to a hosted interactive child;
geometry never animates.

### Content & copy

n/a — hosts one child. When framing text (key faces), the text is a Caption-step mono Label and is the one sanctioned
ALL-CAPS-adjacent context (key names as rendered on keyboards: "Ctrl", "Esc" — capitalized as keycaps, not shouted).

### Keyboard & accessibility

Not focusable, hit-test transparent. Contrast: the 1px `Border` hairline is structural and exempt from the 3:1 glyph
rule, but any Border whose color *carries meaning* (semantic recolor) must pair with an icon/text per §10.

### Do / Don't

- **Do** use Border for rounded clipping of media — it is the only sanctioned arbitrary-content clip.
- **Don't** wrap inputs, buttons, or list items in a Border to restyle them — controls own their §6 borders.
- **Do** keep the default `SpacingMd` padding for text/content framings; zero it only for edge-to-edge media.
- **Don't** exceed 1px thickness decoratively — the only thicker strokes are the 2px active-tab underline (§2) and the 3px focus halo.
- **Do** prefer `Box(Bordered)` when the element also needs a surface variant — Border is a frame, not a region.

### D2D notes

Rounded-rect stroke + optional fill + one clip layer — cheap but the clip layer is per-Border; avoid Borders around
hundreds of list rows (let the list draw row hairlines instead). Clamp the radius before the D2D call. Pixel-snap the
1px stroke to half-pixel centers so the hairline does not render 2px soft. Padding participates in the box model —
the inner clip must use the post-border rounded rect (radius − 1px) or content corners peek through the frame.
