# Date & time - design spec

Date and time controls capture a point (or range) in time with the least possible friction, and they are
**typing-first**: every picker in this category is a real text field whose masked segments can be edited directly, with
the popover grid acting only as an accelerator for people who prefer the mouse. Shared rules: all fields are `Cell`
height with `RadiusMd` corners and a 1px `Border` outline, exactly like TextBox; all floating surfaces (time columns,
calendar popover) sit on `SurfaceOverlay` with a 1px `Border`, `RadiusLg` corners and a Raise 2 shadow; all numerals
render with tabular (fixed-width) figures so segment editing and grid alignment never cause horizontal shimmer; and
`Calendar` is the single source of truth for the date grid — `DatePicker` hosts the same control in a popover rather
than re-implementing it. Segment order and separators always follow the active culture (dd/mm/yyyy is the reference
example, not a hardcoded order), and the placeholder is always the format pattern itself.

## DateInput

### Purpose & when to use

Inline, keyboard-driven entry of a single known date — birthdays, document dates, filter bounds — where the user
already knows the value and typing beats browsing. Do NOT use it when the user needs to *discover* a date (relative to
today, around other events): use `DatePicker`. Do not use it for time-of-day (use `TimePicker`) or for free-form text
that merely contains a date (use `TextBox`).

### Anatomy

- **Field box**: `Cell` height (Sm/Lg variants below), 1px `Border`, `RadiusMd`, fill `SurfaceBase` (or `SurfaceRaised`
  when placed on a raised card — the field is always one hairline, never a fill contrast).
- **Content row**: horizontal padding `SpacingMd`; content vertically centered.
- **Segments**: one editable run per date part (`dd`, `mm`, `yyyy` in culture order). Each segment is a rounded
  `RadiusSm` region hugging its glyphs with `SpacingXs` horizontal inset; segments are separated by the culture's
  literal separator (`/`, `.`, `-`) drawn in `ForegroundSubtle` with `SpacingXs` on each side.
- **Text**: Body (13px/400), `Foreground` when filled; unfilled segments show their pattern letters (`dd`) in
  `ForegroundSubtle`. Tabular figures mandatory.
- **Optional leading icon**: none by default. DateInput is deliberately icon-free so it scans as "type here"; the
  calendar glyph is reserved for `DatePicker`.

### Variants & sizes

- **Default** (`Cell`, 32px): forms, filter bars.
- **Small** (`CellSm`, 24px): DataGrid inline cell editors and dense toolbars; padding drops to `SpacingSm`.
- **Large** (`CellLg`, 40px): prominent, touch-friendly forms; text stays Body — height adds breathing room, not type size.
- No filled/ghost variants: a date field is always a bordered field.

### States

| State | Recipe |
|---|---|
| Rest | Fill host surface, 1px `Border`, filled segments `Foreground`, empty segments `ForegroundSubtle`. |
| Hover | Border → `BorderHover` (90ms in / 140ms out); fill unchanged. |
| Pressed | No press fill — a text field responds by placing the caret/segment focus instantly. |
| Focus-visible | 1px `BorderFocus` + 3px accent halo at 25% alpha outside bounds (keyboard focus only). The **active segment** additionally gets `SelectionFill` (`Primary` at 14% alpha, source-over the host) on its `RadiusSm` region + `Foreground` text. Mouse focus shows the segment highlight but no ring/halo. |
| Selected | Not applicable at control level; the active-segment highlight above is the selection expression. |
| Disabled | Content and fill at 45% opacity, border drops to `BorderSubtle`, no hover, default cursor. |
| Invalid | 1px `Destructive` border; the offending segment's numerals render in `Destructive` base; 12px `Destructive` message with a 16px icon below at `SpacingXs` gap; focus halo turns destructive while invalid. |
| Busy | Not applicable — parsing is synchronous. If a form validates remotely, the form owns the busy state, not the field. |

### Motion

- Border/hover color fades: 90ms micro.
- Active-segment highlight change is a 90ms micro-fade: the old segment's `RadiusSm` `SelectionFill` clears and the
  new segment's paints in — nothing slides between segments.
- Invalid border color change: 90ms. No shake, no bounce.

### Content & copy

- Field label (external, above): Emphasis 14px/600, sentence case — "Start date", never "Start Date" or "START DATE".
- Placeholder = the culture pattern in lowercase: `dd/mm/yyyy`. Never "Enter date here…".
- Error copy states the fact and the fix: "Enter a valid date" · "Date must be on or after 01/03/2026". One line, no apology.
- Max visible content is fixed by the mask; the field never scrolls or ellipsizes.

### Keyboard & accessibility

- Tab enters the field and focuses the **first empty segment** (or the first segment when complete); Tab again leaves
  the whole control — segments are one tab stop.
- Left/Right move between segments; typing digits fills the active segment and auto-advances when it is unambiguously
  complete (e.g. "4" + "/" or two digits for `dd`); Up/Down increment/decrement the active segment with clamping to
  `MinDate`/`MaxDate` and wrap within the segment's natural range; Home/End jump to first/last segment;
  Backspace clears the active segment, then moves left; Delete clears in place.
- The segment highlight is the visual focus indicator inside the field and must keep `Foreground`-on-subtle-fill
  contrast ≥ 4.5:1 (the token recipe satisfies this).
- Invalid state pairs color with the icon + message — never border color alone.

### Do / Don't

- **Do** auto-advance after a complete segment; **don't** force the user to type separators.
- **Do** clamp Up/Down at `MinDate`/`MaxDate`; **don't** silently coerce a typed out-of-range date — mark invalid and say the bound.
- **Do** keep segments one tab stop; **don't** make each segment its own tab stop (three tabs per date wrecks form flow).
- **Do** show the pattern as placeholder; **don't** prefill today's date as a fake value the user must overwrite.
- **Do** use `DatePicker` when browsing matters; **don't** bolt a calendar icon onto DateInput.

### D2D notes

- Pixel-snap the 1px border; the focus halo draws **outside** control bounds — the parent must not clip it
  (`ClipChildren` awareness) or the ring will be amputated.
- Segment highlight animation runs through `TransitionEngine` and must stop scheduling frames once settled.
- Use one text-measurement API for the whole field (segments + separators); mixing weight-threshold and style-flag
  measurement clips the year tail.
- Clamp `RadiusSm` on very short Sm-variant segments to `min(w,h)/2` before D2D.

## TimePicker

### Purpose & when to use

Entry of a time of day — meeting start, reminder, schedule bound — as typed `HH:mm` text with a dropdown of scrollable
hour/minute columns as the pointer path. Do NOT use it for durations or elapsed time (use `NumberInput` with a unit
suffix), for dates (use `DateInput`/`DatePicker`), or for coarse presets like "Morning/Afternoon" (use `ComboBox`).

### Anatomy

- **Field box**: identical to DateInput (`Cell` height, 1px `Border`, `RadiusMd`, `SpacingMd` horizontal padding), with
  two time segments (`hh`, `mm`; a third `ss` segment and an AM/PM segment appear per format) separated by `:` in
  `ForegroundSubtle`.
- **Trigger zone**: right-aligned 16px clock icon (`IconKind.Clock`) inset `SpacingSm` from the right edge; the
  clickable strip spans the icon plus `SpacingSm` on each side and is the only part that opens the dropdown — clicking
  the text places segment focus instead.
- **Dropdown**: `SurfaceOverlay` panel, 1px `Border`, `RadiusLg`, Raise 2 shadow, opening below the field at
  `SpacingXs` gap (flips above when space runs out). Interior padding `SpacingXs`.
- **Columns**: hour and minute lists side by side, each column `Cell + SpacingXl` wide; rows are `Cell` height,
  `RadiusSm`, numerals Body with tabular figures, centered. A 1px `BorderSubtle` hairline separates columns. Column
  height shows 7 rows; content scrolls with the unified scrollbar. AM/PM (12-hour cultures) is a third, two-row column.

### Variants & sizes

- **Default / Small / Large**: same `Cell`/`CellSm`/`CellLg` ladder as DateInput; the dropdown row height stays `Cell`
  regardless of field size (list rows never shrink below the hit-target minimum).
- **MinuteStep**: 1 (default), 5, 15, 30 — a data option, not a visual variant; the minute column simply has fewer rows.
- **Seconds / 12-hour**: driven by the format string, not separate control variants.

### States

Field states are identical to DateInput (rest/hover/pressed/focus-visible/disabled/invalid — same recipes, including
the active-segment highlight). Additional states:

| State | Recipe |
|---|---|
| Trigger icon rest | `ForegroundMuted`. |
| Trigger icon hover / open | `Foreground`, hand cursor; 90ms color fade. |
| Open (field) | Border stays `BorderFocus` while the dropdown is open — the field and dropdown read as one composite. |
| Column row hover | `Surface3` fill (overlay-hover rule — `Surface2` is invisible on `SurfaceOverlay`). |
| Column row pressed | `Surface3` fill + numeral `Foreground`, applied instantly. |
| Column row selected | `SelectionFill` (`Primary` at 14% alpha, source-over) + `Foreground` numeral; the selected row auto-scrolls to the vertical center on open. |
| Row disabled (outside Min/Max time) | Numeral at 45% opacity, no hover. |
| Busy | Not applicable. |

### Motion

- Dropdown: **Pop** — fade 0→1 + scale 0.98→1 from the field's bottom edge, 180ms ease-out; exit ~110ms ease-in.
- Selected-row centering on open: instant (no scroll animation on open); subsequent selection scrolls smoothly over 150ms.
- Icon color: 90ms micro fade.

### Content & copy

- Label: sentence case, Emphasis — "Start time".
- Placeholder = pattern: `hh:mm` (or `hh:mm:ss`). AM/PM segment shows `--` when empty.
- Error copy: "Enter a valid time" · "Time must be between 09:00 and 17:30".
- Column rows show zero-padded two-digit values only — no unit suffixes inside the columns.

### Keyboard & accessibility

- All DateInput segment keys apply (Left/Right, Up/Down wrap 23→00 and 59→00, digits auto-advance).
- Alt+Down or F4 opens the dropdown; while open, Up/Down move within the focused column, Left/Right (or Tab) switch
  columns, Enter commits the highlighted pair and closes, Esc closes without committing and returns focus to the field.
- Typing while the dropdown is open keeps editing the field segments and live-scrolls the columns to match.
- Closing the dropdown always restores focus to the field (focus is never lost, §10).
- Selected-row fill + numeral must hold ≥ 4.5:1; the icon at `ForegroundMuted` meets the 3:1 glyph floor.

### Do / Don't

- **Do** open only from the clock trigger; **don't** open the dropdown on field click (it steals caret placement from typists).
- **Do** center the current value in the columns on open; **don't** always start columns at 00.
- **Do** wrap Up/Down within a segment; **don't** carry between segments (09:59 + minute-up = 09:00, not 10:00).
- **Do** use `MinuteStep` for coarse scheduling; **don't** disable typing of off-step minutes — typed values win.
- **Do** keep both columns visible at once; **don't** design a two-page hour-then-minute flow.

### D2D notes

- One Raise 2 shadow per open dropdown — the shadow budget for this control is a single overlay.
- Column scrolling uses the shared `ScrollbarPainter`/`SmoothScroller`; no custom per-frame scroll effects.
- Overlay content lives in a separate popover window: it needs its own render target and theme refresh
  (`RefreshThemeTree`) and its children must have `OwnerWindow` set or tickables freeze.
- Pixel-snap the inter-column hairline; clamp row `RadiusSm` in the Sm ladder.

## DatePicker

### Purpose & when to use

The default way to pick a date when browsing context matters — deadlines, bookings, anything chosen relative to
"today" or a weekend. It is a DateInput-grade masked field plus a calendar trigger that opens the full `Calendar` in a
popover. Do NOT use it when the value is always known and typed (use `DateInput` — no trigger noise), when the date is
always visible-in-page (embed `Calendar` directly), or for time (use `TimePicker`).

### Anatomy

- **Field box**: exactly DateInput's anatomy (segments, separators, sizes) plus a right-aligned trigger.
- **Trigger zone**: 16px `IconKind.Calendar` icon inset `SpacingSm` from the right edge; clickable strip = icon +
  `SpacingSm` each side. Text area and trigger are distinct hit zones, same as TimePicker.
- **Popover**: `SurfaceOverlay`, 1px `Border`, `RadiusLg`, Raise 2 shadow, `SpacingXs` gap below the field, auto-flip
  above when the workspace edge is near; interior padding `SpacingMd`. It contains a stock `Calendar` (spec below) —
  no forked mini-calendar.
- **Clear affordance**: when `AllowClear` is set and a value exists, a 16px `IconKind.X` replaces the calendar icon on
  field hover; clicking clears to empty. Optional, off by default.

### Variants & sizes

- **Default / Small / Large**: `Cell` ladder as DateInput.
- **Single date** (default) and **range**: the range variant shows two segment groups joined by an en-dash in
  `ForegroundSubtle` ("01/03/2026 – 14/03/2026") and opens the Calendar in range mode. Use range only for true
  intervals (reports, bookings); two related-but-independent dates get two DatePickers.

### States

Field states are DateInput's, verbatim. Additional:

| State | Recipe |
|---|---|
| Trigger rest | `ForegroundMuted`; hover/open → `Foreground`, hand cursor, 90ms fade. |
| Open | Field border holds `BorderFocus`; trigger icon `Foreground`. |
| Invalid | DateInput recipe; picking any date from the popover always clears the invalid state (a picked date is by construction parseable — out-of-range days are disabled in the grid, so unpickable). |
| Busy | Only when dates load asynchronously (e.g. availability): the popover calendar shows its grid as a skeleton (§6 container rule) while the field stays editable. |

### Motion

- Popover: **Pop**, 180ms ease-out in / ~110ms ease-in out, anchored to the field's bottom edge.
- Everything inside the popover follows the Calendar spec's motion.
- Value commit from the grid: the field's segments update instantly — no typewriter effects.

### Content & copy

- Label sentence case: "Due date", "Travel dates" (range).
- Placeholder = pattern; range placeholder = "dd/mm/yyyy – dd/mm/yyyy".
- Empty-state inside an availability-driven popover (no selectable days in view): one line, invitation voice —
  "No available dates this month" + the month-nav arrows remain enabled.
- Error copy mirrors DateInput.

### Keyboard & accessibility

- All DateInput segment keys in the field. Alt+Down or F4 opens the popover and moves focus **into the grid** on the
  selected date (or today when empty); Esc closes and returns focus to the field; Enter in the grid commits and closes.
- Tab order: the popover is a focus trap while open — Tab cycles header controls → grid → footer, never escapes to the
  page behind.
- Typing in the field while the popover is open updates the grid's displayed month live.
- Trigger is icon-only and therefore carries a tooltip: "Open calendar" (§8).

### Do / Don't

- **Do** let typing and picking coexist — a half-typed date must not be wiped by opening the popover.
- **Don't** open the popover on field focus; open only via trigger, Alt+Down, or F4.
- **Do** disable out-of-range days in the grid; **don't** hide them (layout must not reflow).
- **Do** use one shared Calendar instance/spec inside the popover; **don't** ship a divergent compact grid.
- **Do** return focus to the field on close; **don't** drop focus to the window.

### D2D notes

- Anchoring: content-size the field or anchor to the trigger rect — anchoring an overlay to a Stretch-width trigger
  opens it centered on the whole row.
- The popover needs `FocusChild` routing on click so grid cells receive input, and cursor mapping for its children.
- One Raise 2 shadow; the Calendar inside must not add its own shadow (it is flat inside the overlay).
- Skeleton busy-state uses static fills only — no shimmer (ambient motion is out of bounds).

## Calendar

### Purpose & when to use

The month grid itself: in-page date browsing, dashboards, sidebars, and the body of `DatePicker`'s popover. Supports
month/year/decade zoom, single and range selection, and a today marker. Do NOT use it as a schedule/agenda surface
(that is a future Scheduler control — Calendar cells never contain event content), and do not embed it merely to
display one known date (render the date as text).

### Anatomy

- **Container**: fill `SurfaceRaised` with 1px `Border` and `RadiusLg` when standalone; **flat** (no border, no fill —
  inherits the overlay) when hosted inside DatePicker's popover. Interior padding `SpacingMd`.
- **Header** (`Cell` height): previous/next chevron buttons (`CellSm` square icon buttons, 16px `IconKind.ChevronLeft`
  / `ChevronRight`, `RadiusSm`) docked to the left and right edges; the **title button** ("March 2026") centered,
  Emphasis 14px/600, a text button whose click zooms out one level.
- **Weekday row** (below header, `SpacingXs` gap): 7 labels, Small 12px/400 `ForegroundMuted`, two-character
  culture-derived names ("Su Mo …"), centered per column.
- **Day grid**: 7 columns × 6 rows, fixed. Grid pitch per cell = `Cell + SpacingXs` (a `Cell`-square day face centered
  in its pitch, leaving a `SpacingXs` gutter); numerals Body, tabular figures, centered; day face corners `RadiusMd`.
  Out-of-month days render in `ForegroundSubtle` (hidden entirely when `ShowOutOfMonthDays` is off — the cells stay
  empty, the grid never reflows).
- **Today marker**: today's numeral at weight 600 plus a `SpacingXs`-diameter `Primary` dot centered `SpacingXs` below
  the numeral inside the day face. When today is selected, the dot switches to the on-color foreground.
- **Footer** (`Cell` height, separated by a 1px `BorderSubtle` hairline): "Today" text button, Small 12px, left-aligned
  — jumps display and focus to today without selecting it.
- **Year / decade zoom**: same container; the grid becomes 4 × 3 cells (months "Jan…Dec", or 12 years with the
  out-of-decade first/last in `ForegroundSubtle`); cell faces are `CellLg`-tall rounded `RadiusMd` tiles spanning the
  column width.

### Variants & sizes

- **Standalone** (bordered, on `SurfaceRaised`) and **hosted** (flat, inside an overlay) — same metrics, different container dressing.
- **Selection modes**: single (default), range, none (display/browse only, e.g. read-only dashboards).
- One size only. A calendar that must be smaller than 7 × (`Cell + SpacingXs`) wide does not belong on that surface — use a DatePicker.

### States

| State | Recipe |
|---|---|
| Day rest | No fill; numeral `Foreground` (out-of-month `ForegroundSubtle`). |
| Day hover | `Surface2` fill on the day face when standalone; `Surface3` when hosted on `SurfaceOverlay` (overlay-hover rule); 90ms in / 140ms out. |
| Day pressed | One further step (`Surface3` standalone), instant. |
| Focus-visible | 1px `BorderFocus` outline + 3px accent halo at 25% alpha around the **day face** (keyboard only); exactly one cell holds grid focus at a time. |
| Selected (single) | Solid `Primary` fill, on-color numeral (`Primary.Foreground`) — the calendar's selected day is a committed value, so it uses the solid binary recipe, not the subtle item recipe. |
| Range endpoints | Solid `Primary` fill + on-color numeral, `RadiusMd` on the outer corners only. |
| Range interior | `SelectionFill` (`Primary` 14%) band + `Foreground` numerals; the band runs edge-to-edge through the gutters as one strip per row, with `RadiusMd` caps only where a row's run starts/ends. |
| Range preview (start picked, hovering end) | Same `SelectionFill` band from start to hovered day; hovered day face gets a 1px `BorderFocus` outline. |
| Disabled day (outside Min/Max) | Numeral at 45% opacity, no hover, default cursor. |
| Header buttons | Icon-button states: rest `ForegroundMuted`; hover `Surface2`/`Surface3` fill (per host) + `Foreground`; pressed one step further; disabled 45% when nav would pass Min/Max. |
| Busy | Grid swaps to a static skeleton (rows of `Surface2` `RadiusSm` blocks); header stays interactive. |
| Invalid | Not applicable — invalidity lives on the field consuming the date. |

### Motion

- Month page (prev/next): the day grid slides horizontally one grid-width in the travel direction with a fade, 150ms
  ease-in-out; header title cross-fades in sync. Clipped to the grid rect.
- Zoom out (month → year → decade): outgoing grid scales 1→0.98 + fades, incoming scales 0.98→1 + fades — **Pop**
  grammar at 180ms; zoom in reverses it. The two grids never animate simultaneously as separate stacks longer than the
  180ms window.
- Selection fill: 90ms micro fade; range-band growth while previewing follows the pointer instantly (no lag animation).
- Today-dot: static. No pulsing (ambient motion ban).

### Content & copy

- Title: "March 2026" (month name sentence-cased per culture), "2026", "2020–2029" per zoom level.
- Weekday headers: two characters, culture-derived — never single letters (ambiguous "S S") and never ALL-CAPS
  styling beyond what the culture string provides.
- Footer button: "Today" — one word, sentence case.
- Availability empty state (all days disabled in view): "No available dates this month" centered in the grid area,
  Body `ForegroundMuted`.

### Keyboard & accessibility

- Grid focus: arrows move by day (Left/Right ±1, Up/Down ±7), crossing month boundaries pages the view automatically;
  Home/End go to the week's first/last day; PageUp/PageDown ±1 month; Shift+PageUp/PageDown ±1 year.
- Enter/Space select the focused day (range mode: first press sets start, second sets end; Esc during pending range
  cancels back to the start-only state before closing anything).
- Ctrl+Up zooms out a level; Enter on a month/year tile zooms in with focus preserved on the chosen period.
- The Today button and chevrons are in Tab order: chevrons → title → grid → footer.
- Focus is never lost: paging or zooming keeps focus on the equivalent cell (same day-of-month, clamped).
- On-color numerals on solid `Primary` and `Foreground` on 14% bands both satisfy 4.5:1 via the token palette; the
  today marker pairs the dot with the 600-weight numeral so "today" is never color-alone.

### Do / Don't

- **Do** keep 6 rows always — **don't** let February collapse to 5 rows and reflow everything below.
- **Do** render the range band as one strip per row; **don't** paint `SelectionFill` per-cell (gutter gaps + overdraw seams).
- **Do** disable, never hide, out-of-range days.
- **Do** move the header title through zoom levels as the single "where am I" label; **don't** add breadcrumbs.
- **Do** keep event data out of cells; **don't** add badges/dots for content — the only dot means "today".

### D2D notes

- Pixel-snap all hairlines (footer separator) and the day-face outlines; sub-pixel drift makes the 6×7 grid look woven.
- Range band: build one rounded-rect path per row-run (clamp `RadiusMd` to run height/2) and fill once — 14% alpha
  fills stack visibly if cells overlap.
- Zoom scale pivots at the grid's world-space center via `TransformPoint` (D2D post-multiplies transforms; local-space
  pivots drift).
- Page-slide animates translation of a pre-rendered grid pair, clipped to the grid rect; stop `FrameScheduler`
  scheduling the moment it settles.
- Skeleton busy fills are static solids — no shimmer gradient animation.
- Focus halo draws outside the day face but inside the container padding (`SpacingMd` ≥ halo's 3px), so no clipping
  exemption is needed.
