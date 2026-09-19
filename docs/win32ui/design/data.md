# Data - design spec

Data controls turn large, structured sets — rows, hierarchies, series — into scannable surfaces. They share four rules
on top of the [design system](../design-system.md): (1) the outer frame is always a 1px `Border` container at
`RadiusLg` with content clipped to it, while every line *inside* the frame is a `BorderSubtle` hairline; (2) numeric
values render in Cascadia Mono, right-aligned, so magnitudes align digit-for-digit; (3) dense metadata (headers, ticks,
counts) uses the Caption/Small steps and never drops below them; (4) selection follows the `SelectionFill` primitive —
`Primary.Base` at 14% (α=36) composited source-over the host, plus `Foreground` text — and no data control invents its
own current-item marker. All three controls must virtualize: paint only what intersects the viewport.

## DataGrid

### Purpose & when to use
The DataGrid displays homogeneous records as sortable, selectable, optionally editable rows. Use it whenever users
compare fields across many items or edit values in place. Do NOT use it for a handful of heterogeneous entries (use a
`ListBox` or stacked `Card`s), for key–value detail of a single record (use a form layout), or for navigation (use
`Sidebar`/`TreeView` — a grid row is a record, never a destination).

### Anatomy
- **Frame:** 1px `Border`, `RadiusLg`, children clipped to the rounded rect. Host surface shows through row gaps.
- **Header row:** `SurfaceHeader` fill, same height as the body row size. Label = Small (12px) weight 600
  `ForegroundMuted`, aligned to its column's cell alignment. Sort chevron: 12px Lucide `ChevronUp`/`ChevronDown`,
  `SpacingXs` after the label. Bottom edge: 1px `BorderSubtle` hairline, promoting to `Border` once rows scroll
  beneath (sticky header, no shadow — hairlines define structure).
- **Rows:** height `Cell` (32px) default. Cell padding `SpacingMd` horizontal; text Body (13px) `Foreground`,
  vertically centered, single line, ellipsis truncation. Row separators: 1px `BorderSubtle` hairlines (toggleable).
- **Column alignment:** text left, numbers right (Cascadia Mono), checkbox/badge/avatar center. Header follows its
  column's alignment.
- **Checkbox column:** fixed 32px (`Cell`) width; 16px checkbox at `RadiusSm`, centered. Header checkbox is
  tri-state (all / some / none).
- **Custom cells:** badge = Small text on the semantic subtle fill (base at 14% alpha), `RadiusSm`, `SpacingSm`
  horizontal padding, centered in the cell; progress = 4px track (`SurfaceSunken`) with `Primary` fill, radius
  clamped to 2px, full cell width minus padding, optional mono percent right of it; avatar = 20px circle (24px in
  comfortable rows) with 2-letter initials at Caption size, `SpacingSm` gap before the name.
- **Inline editors:** a full framework `TextBox`/`NumberInput` hosted on the painted path, filling the cell rect
  verbatim (cell padding is ignored so the editor gets full height) and drawing its own themed rounded box
  (`RadiusMd`, themed fill, focus border) — the host paints no chrome of its own. Kinds: text, number (shows the
  `NumberInput` stepper, so the cell reads unmistakably as a number field — Up/Down arrow keys step as well),
  checkbox (toggles directly, no editor), combo and date (open their overlay anchored to the cell rect).
- **Footer:** `CellLg` (40px) bar on `SurfaceHeader`, 1px `BorderSubtle` hairline above. Left: range summary in Small
  `ForegroundMuted` ("Showing 1–25 of 312"). Right: the `Pagination` control — its current page uses the
  `SelectionFill` recipe (`Primary` 14% fill + `Foreground` 600, not a solid accent block), not a bespoke footer treatment.
- **Empty state:** centered in the body zone; 20px icon `ForegroundMuted`, one Body line `ForegroundMuted`, optional
  action button below at `SpacingMd` gap.

### Variants & sizes
- **Default (`Cell` 32px rows):** the standard for admin lists and result tables.
- **Compact (`CellSm` 24px rows):** monitoring and log-style grids where row count beats comfort; header matches.
- **Comfortable (`CellLg` 40px rows):** rows carrying avatars or badge clusters.
- **Striped:** alternate rows fill `Surface2`; use only when hairline separators are turned off — never both.
- **Borderless body:** hairline separators off for short grids inside cards; the outer frame always remains.

### States
| State | Recipe |
|---|---|
| Header rest | `SurfaceHeader` fill, `ForegroundMuted` label, no chevron when unsorted |
| Header hover (sortable) | Fill steps to `Surface1`, label → `Foreground`, ghost chevron in `ForegroundSubtle` |
| Header pressed | `Surface2` fill, instant |
| Header sorted | Label `Foreground`, chevron `Foreground`; only one column shows a chevron at a time |
| Row rest | Transparent over host surface |
| Row hover | One visible step above host: `Surface1` on `SurfaceBase` hosts, `Surface2` inside cards; 90ms in / 140ms out |
| Row pressed | Next surface step, instant in / 90ms out |
| Row selected | `SelectionFill` (`Primary` 14%, §3.4) full-row fill + `Foreground` text; hover paints its neutral surface step beneath the constant selection fill |
| Checkbox checked | Solid `Primary` fill, `Primary.Foreground` check glyph (binary-control recipe) |
| Focus-visible | Grid gets the §6 ring (1px `BorderFocus` + 3px halo); the current row additionally gets a 1px `BorderFocus` inset outline |
| Disabled | Grid content at 45% opacity, frame drops to `BorderSubtle`, no hover response |
| Invalid (editor) | Editor border → `Destructive`, 12px destructive message with icon floated below the cell; commit blocked until fixed or cancelled |
| Busy | Header stays; body swaps to skeleton rows (per-column bars at `Surface2`, pulse), footprint preserved |

### Motion
Hover fades 90ms in / 140ms out. Sort chevron: cross-fades and flips direction over 150ms (state). Inline editor
appears instantly (no pop — it replaces content in place); its invalid message uses Pop, 180ms. Progress cells animate
width changes over 240ms. Skeleton pulse is the only ambient motion and stops when data arrives. Reduced motion: all
drop to 0 except skeleton/progress.

### Content & copy
Headers are sentence case, one or two words ("Created", "Last active"); truncate with ellipsis at the column edge and
show the full label in a tooltip. Numbers get thousands separators; dates use the app's short format. Empty states are
invitations: unfiltered — "No members yet" + button "Invite member"; filtered — "No results match your filters" +
button "Clear filters". Never write "No data found.". The footer summary reads "Showing 1–25 of 312".

### Keyboard & accessibility
Tab focuses the grid as one stop. Up/Down move the current row; Left/Right move the current cell; PageUp/PageDown jump
a viewport; Home/End go to first/last row. Space toggles the checkbox column on the current row; Ctrl+A selects all;
Shift+arrows extend a range; Ctrl+Click toggles. Enter or F2 opens the current cell's editor (double-click with the
mouse for Text/Number/Date; a Combo cell's dropdown opens on a single click instead, matching the checkbox column's
single-click toggle); Enter commits and moves down, Tab commits and moves right, Esc cancels. Ctrl+Up moves focus
into the header row where Left/Right pick a column and Enter/Space cycle sort ascending → descending → none; Down
returns to rows.
Deleting the current row moves focus to its neighbor. Cell text keeps ≥ 4.5:1 contrast; badge text on subtle fills
must be re-checked when custom semantic colors are used; sort state is shown by chevron + header color, never color
alone.

### Do / Don't
- **Do** right-align every numeric column in mono. **Don't** center numbers — magnitudes become unscannable.
- **Do** keep one sorted column with a single chevron. **Don't** show persistent chevrons on unsorted columns.
- **Do** use the checkbox column for multi-row actions. **Don't** hijack row selection to mean "checked".
- **Do** open combo/date editors anchored to the exact cell rect. **Don't** center them over the grid.
- **Do** promote the header hairline to `Border` when scrolled. **Don't** add a drop shadow under the sticky header.

### D2D notes
Virtualize: measure/paint only rows intersecting the viewport, and never realize hosted cell controls outside it.
Clip all content to the frame's `RadiusLg` rounded rect (corner rows otherwise bleed past the curve). Pixel-snap every
hairline. Use one text-measurement API for the whole grid — mixing the bold style flag with weight-threshold
measurement clips header tails. Clamp the progress-cell radius to half its 4px height. No per-cell shadows; the
elevation budget inside a grid is zero.

## TreeView

### Purpose & when to use
The TreeView presents hierarchy — files, org structures, nested categories — with expand/collapse, selection, inline
rename, and drag-drop reordering. Use it when parent/child relationships are the point. Do NOT use it for flat lists
(use `ListBox`), for app navigation with a fixed small set of destinations (use `Sidebar` — it owns app navigation), or for
two-level pick lists (use `CascadeSelect`).

### Anatomy
- **Frame:** optional 1px `Border` at `RadiusLg` when standalone; frameless when embedded in a pane that already has
  a border.
- **Rows:** height `Cell` (32px) default. The interactive fill is an inset pill: `SpacingXs` (4px) in from both
  container edges, `RadiusSm` corners.
- **Row layout, left to right:** indent (depth × `SpacingLg` 16px) → 16px chevron slot → `SpacingXs` gap → 16px node
  icon → `SpacingSm` gap → Body (13px) label → optional Caption count in `ForegroundSubtle` right-aligned.
- **Chevron:** 16px Lucide `ChevronRight`, `ForegroundMuted`, rotating to 90° when expanded. Leaf nodes keep the slot
  empty so labels of siblings align.
- **Indent guides:** optional 1px `BorderSubtle` vertical hairlines centered under each ancestor's chevron slot.
- **Lazy-load spinner:** a 12px spinner replaces the chevron glyph inside the same 16px slot, stroke
  `ForegroundMuted`, while children load.
- **Rename editor:** a full framework `TextBox` hosted on the painted path over the label zone, filling the label
  rect verbatim and drawing its own themed rounded box (`RadiusMd`, themed fill, focus border) — the host paints no
  chrome of its own; the whole label is preselected on open, so typing replaces it. The label rect stops at the
  scrollbar strip on an overflowing tree, exactly like the label paint and a hosted-content cell: the editor renders
  in the foreground pass, above the strip the content pass already drew. Presses inside that rect belong to the
  field, not the tree — left places the caret, right opens the field's own cut/copy/paste menu — so neither selects a
  node, opens the node menu, arms a drag, nor ends the session.
- **Drop insertion line:** 2px `Primary` line spanning from the target depth's indent to the right edge, with a 6px
  `Primary` ring at its left end marking the nesting level. Drop-into-folder highlights the folder row with the
  selection fill instead.

### Variants & sizes
- **Default (`Cell` 32px):** standard explorer density.
- **Compact (`CellSm` 24px):** deep code/symbol trees; icons stay 16px, guides recommended.
- **Checkbox tree:** 16px checkbox at `RadiusSm` between chevron and icon; parents tri-state.
- **Multi-select tree:** Ctrl/Shift range selection for bulk move/delete; single-select remains the default.

### States
| State | Recipe |
|---|---|
| Rest | Transparent row, `Foreground` label, `ForegroundMuted` icon and chevron |
| Hover | Inset pill fills one visible step above host (`Surface1` on base, `Surface2` on raised); 90ms in / 140ms out |
| Pressed | Next surface step, instant |
| Selected | Pill = `SelectionFill` (`Primary` 14%, §3.4) + `Foreground` label; icon stays `ForegroundMuted`; multi-select paints every member |
| Focus-visible | Tree gets the §6 ring; the current node's pill gets a 1px `BorderFocus` inset outline (current ≠ selected in multi-select) |
| Disabled node | Row content at 45% opacity, no hover, chevron inert |
| Invalid (rename) | Editor border `Destructive` + 12px destructive message below ("Name can't contain /") |
| Busy (lazy load) | Spinner in the chevron slot; row stays interactive except re-expand |
| Drag | Dragged row ghost at 90% opacity with Raise 2 shadow following the pointer; source row dims to 45%; target shows the insertion line or folder highlight |

`TreeView.SelectionStyle` opts a tree out of the Focus-visible row's `BorderFocus` outline: `Filled` drops it entirely
(the pill alone reads as current); `LeftIndicator` replaces it with a `Primary.Base` bar at the pill's left edge.
Both remain single-node cues — the constant selection fill still paints every selected row in multi-select.
`Outlined` (default) keeps the outline above as-is.

### Motion
Expand/collapse uses Unfold: children's height eases over `MotionOpenMs` (180ms) on expand and 0.6× that on collapse, with content clipped, chevron rotates 0→90° in sync.
Hover 90/140ms. The insertion line snaps between candidate positions instantly (drag feedback must not lag); the drag
ghost follows the pointer per-frame. Spinner rotation is continuous while loading and stops the frame loading ends.
Reduced motion: unfold and chevron become instant; spinner keeps spinning (progress exemption).

### Content & copy
Node labels are sentence case unless they are user data (file names render verbatim). One line, ellipsis truncation,
full name in a tooltip on hover after truncation. Counts are bare numerals ("12"), no parentheses. Empty state inside
the frame: "No items yet" + the creating action ("New folder"). Rename errors state the rule: "A file with this name
already exists".

### Keyboard & accessibility
Up/Down move the current node through visible rows. Right expands (or moves to first child if already expanded); Left
collapses (or moves to the parent). Enter activates the node; F2 starts rename (Enter commits, Esc cancels); Space
toggles the checkbox where shown. Ctrl+arrows move focus without selecting; Ctrl+Space toggles selection;
Shift+Up/Down extends a range. Home/End jump to first/last visible node; typing letters jumps to the next matching
label. Esc cancels an active drag and returns the ghost. Deleting the current node moves focus to the next sibling
(or parent when last). Chevron + indent encode depth visually; selection uses fill + label color, never color alone;
icons are `ForegroundMuted` minimum — never `Border*`.

### Do / Don't
- **Do** keep the chevron slot reserved on leaf nodes. **Don't** let leaves shift left and break sibling alignment.
- **Do** show the insertion ring at the target depth. **Don't** draw a full-width line at depth 0 for a nested drop.
- **Do** preselect the whole label on rename. **Don't** open rename on single click. (This reverses the earlier
  "preselect the base name, not the extension" rule: base-name/extension splitting is file-explorer policy, and
  `TreeNode.Text` is arbitrary — "v1.2 release" would lose everything after "v1". The generic control selects all;
  the control exposes no open-time hook to narrow it, and none is added until a file browser asks for one.)
- **Do** load lazily with the in-slot spinner. **Don't** block the whole tree with an overlay while one node loads.
- **Do** use `Sidebar` for app navigation. **Don't** give TreeView rows a nav-style current-item marker — the §2 current-item marker belongs to navigation.

### D2D notes
Virtualize the flattened visible list; only rows in the viewport paint. The spinner is a continuous per-frame effect —
it must unregister from the `FrameScheduler` when no visible node is loading. Clip unfolding children to the animated
height rect. The drag ghost is the one element in this control with a shadow (Raise 2); never paint more than one.
Pixel-snap indent guides or they shimmer during scroll. Rotate chevrons around their world-space center via
`TransformPoint` — D2D post-multiplies transforms.

## Chart

### Purpose & when to use
The Chart visualizes series data across the six `ChartKind` values — line, bar, area, scatter, pie, and donut. Bars
additionally take two boolean modifiers (`Stacked`, `Horizontal`); those are flags on the bar kind, not kinds of their
own, and there is no sparkline kind. Use it when the shape of the data — trend, distribution, share — matters more than
exact values. Do NOT use it for a single number (use a stat
`Card` with a Display numeral), for task completion (use `ProgressBar`/`CircularProgressBar`), or for values users
must read precisely (use a `DataGrid` with mono numerals — or pair the two).

### Anatomy
- **Plot area:** inset `SpacingLg` (16px) from the control edges; axis tick labels sit `SpacingSm` outside the plot.
- **Axes:** tick labels at Caption (11px) `ForegroundMuted`; the baseline (x-axis) is a 1px `Border` hairline;
  horizontal gridlines at each y tick are 1px `BorderSubtle`. No vertical gridlines except scatter, which gets both.
- **Series:** colors from `ChartColors[0..4]` in order; more than 5 series is a design smell — split the chart.
  Lines: 2px stroke, optional monotone smoothing; points hidden at rest. Areas: the line plus a vertical gradient
  fill from the series color at 14% alpha to transparent at the baseline. Bars: `RadiusSm` on the outer corners only,
  clamped to half the bar width; category gap ≥ `SpacingXs`; stacked segments share one bar, only the top segment
  rounded, 1px gap between segments in the host surface color. Pie/donut: slices separated by a 2px gap in the host
  surface; donut hole 62% of the radius, center shows the visible total at Display (28px, 700) over a Caption label
  in `ForegroundMuted` (e.g. "Total"). Scatter: 3px-radius filled points.
- **Legend:** horizontal row above the plot, right-aligned; items = 8px swatch (`RadiusSm`, clamped) + `SpacingXs` +
  Small (12px) label `ForegroundMuted`, `SpacingMd` between items. Legend appears at ≥ 2 series (always for
  pie/donut). Items toggle series visibility.
- **Tooltip:** `SurfaceOverlay` body, 1px `Border`, `RadiusMd`, Raise 2 shadow, `SpacingSm` padding. Header = the
  category label at Small 600; one row per visible series: 8px swatch, name in `ForegroundMuted`, value right-aligned
  in Cascadia Mono `Foreground`. Positioned beside the crosshair, flipping to stay inside the control.
- **Crosshair:** a 1px `Border` vertical hairline through the hovered category (cartesian kinds); each intersected
  series shows a 5px-radius point in its series color with a 2px ring in the host surface color.

### Variants & sizes
The kind is the `Kind` property (`ChartKind`: `Line`, `Bar`, `Area`, `Scatter`, `Pie`, `Donut`); `Stacked` and
`Horizontal` are boolean modifiers on `Bar`.
- **Line / area** (`Line` / `Area`): trends over ordered categories or time; area only when the
  magnitude-under-the-curve reading helps.
- **Bar** (`Bar`): category comparison. `Stacked` makes it part-of-whole across categories; `Horizontal` turns it on
  its side when category labels are long — both are flags on the bar kind, not separate kinds.
- **Pie / donut** (`Pie` / `Donut`): single part-of-whole snapshot, ≤ 6 slices; prefer donut (the center total adds
  information).
- **Scatter** (`Scatter`): correlation between two numeric axes.

### States
| State | Recipe |
|---|---|
| Rest | Series at full opacity, no points (line/area), no crosshair |
| Hover (plot) | Crosshair + points + tooltip on the nearest category; bars: hovered category gets a full-height `Surface1` band behind the bars; pie/donut: hovered slice translates 4px (`SpacingXs`) outward along its bisector; scatter: hovered point grows 3→5px radius |
| Hover (legend) | Label → `Foreground`; other series dim to 30% opacity while hovering an item |
| Pressed (legend) | Item background `Surface3` on its `RadiusSm` bounds, instant |
| Focus-visible | Chart gets the §6 ring; the keyboard crosshair renders identically to hover |
| Series hidden (checked-off) | Legend label `ForegroundSubtle` + hollow swatch (1px series-color outline); series removed from plot and scales recompute |
| Disabled | Whole chart at 45% opacity, no hover/tooltip |
| Busy | Skeleton: gridlines plus `Surface2` pulse blocks where the plot would be; legend hidden |
| Empty | Gridlines at 45% + centered "No data yet" in `ForegroundMuted` with a Caption hint below |

### Motion
Entrance build (240ms, ease-out, once per data assignment): bars grow from the baseline, lines/areas reveal
left-to-right via a clip sweep, pie/donut sweeps the angle from 12 o'clock, scatter points fade+scale in. Crosshair and
tooltip fade 90ms in / 140ms out; the crosshair position snaps between categories (no easing — tracking must feel
instant). Slice hover offset and scatter point growth: 150ms. Scale changes after a legend toggle re-interpolate axes
and series over 240ms. Reduced motion: entrance and re-scale become instant; hover fades drop to 0.

### Content & copy
Charts carry no internal title — the hosting card's Title owns it. Legend labels: sentence case, ≤ 16 characters
("Desktop", "Returning users"). Axis tick labels are abbreviated hard: "1.2k", "Mar", "Q3" — never rotated text; thin
out ticks before shrinking or rotating. Tooltip values show full precision with thousands separators. Empty state:
"No data yet" + a hint naming the source ("Data appears after the first sync").

### Keyboard & accessibility
Tab focuses the chart as one stop. Left/Right move the keyboard crosshair across categories (or scatter points in x
order); Home/End jump to the ends; the tooltip follows. Ctrl+Left/Right cycle legend items and Space toggles the
current one; Esc hides the tooltip and clears legend focus. Series identity must never rest on color alone — the
legend and tooltip name every series, and hidden series keep their outlined swatch. Tick labels in `ForegroundMuted`
meet 4.5:1; gridlines are structure, not content, and may stay at `BorderSubtle`. `ChartColors` are for series only —
never repurpose them for UI states, and never recolor a series with a semantic hue unless the data itself is that
semantic (e.g. an error-count series may use `Destructive`).

### Do / Don't
- **Do** start bar and stacked scales at zero. **Don't** truncate bar axes — length is the encoding.
- **Do** use horizontal gridlines only. **Don't** draw a full grid mesh behind line charts.
- **Do** dim other series to 30% when a legend item is hovered. **Don't** hide them entirely on hover.
- **Do** cap pies at 6 slices and group the tail into "Other". **Don't** render 12-slice pies.
- **Do** use the `Surface1` category band for bar hover. **Don't** brighten the bar fill itself — lightened series
  colors collide with `ChartColors[3..4]`.

### D2D notes
All marks are path geometry, gradients, and solid fills — every one free under §11. The entrance build and hover
tweens run through the `FrameScheduler` and must unregister at settle; a chart at rest schedules zero frames.
Invalidate only the plot rect on crosshair moves, not the whole control. No glow/blur on hover points — the 2px
host-color ring provides the pop within budget. Clamp bar corner radii to half the bar width before D2D (per-axis
clamping produces lopsided bars). Measure all axis labels with a single measurement API, and pre-measure the widest y
label to reserve the plot's left inset before layout.
