# Range & pickers - design spec

Range and picker controls let the user choose a value from a continuum — a number in a range, an angle, a rating, a
color. They share one grammar: the **track is a recessed well** cut into the host surface (`SurfaceSunken` on the dial;
the linear sliders use the host's visible step, see Rail below), the **chosen extent is an accent fill** (`Primary`),
and the **handle is the single solid-accent object** the user grabs. Values always grow left-to-right, bottom-to-top, or
clockwise. Pointer interaction previews continuously and commits on release; keyboard interaction commits every step.
During any drag the control captures the pointer and keeps updating even when the cursor leaves its bounds. All four
controls pair with a text label above or beside them (sentence case, Emphasis 14/600 in forms, Body elsewhere) and
expose `ValueChanged` for live binding — none of them requires a confirm button.

## Slider

### Purpose & when to use

Choose a single numeric value from a bounded, continuous or coarsely stepped range where the *relative* position
matters more than the exact number (volume, zoom, opacity, playback position). Do NOT use a slider when the user knows
the exact value they want or the range is wide with fine precision — use `NumberInput` (optionally beside a slider,
two-way bound). Do NOT use it for a choice between a handful of discrete named options — use `SegmentedControl` (≤5
options) or `ComboBox`.

### Anatomy

- **Hit box** — the whole control row is interactive: `Cell` (32px) tall horizontal, `Cell` wide vertical. Clicking
  anywhere on the row jumps the thumb to that position and starts a drag.
- **Rail** — a 4px (`SpacingXs`) thick pill, centered in the hit box, filled with the host's visible step
  (`HoverStepFor(HostSurface)`, the step an overlay hover fill takes). A `SurfaceSunken` groove vanishes in dark mode.
  Its pill radius is height/2; no border. The rail is inset by half a thumb from each end so the thumb never overhangs
  the control bounds.
- **Fill** — from the minimum end to the thumb center, `Primary.Base`, rounded on the range-start end only; the thumb
  covers the seam at the other end.
- **Stops track (optional)** — `TrackStops` paints the track as one gradient through its stops, in place of the rail
  and the fill, for a scale whose colours carry the meaning (temperature, tint, a tone ramp). The rail needs no border
  because its host-step fill always clears 3:1 against the host; a ramp can end on the host's own colour (white on a
  light surface, a pale neutral stop such as E5E5E5), which loses that guarantee. So a stops track, and only a stops
  track, is ringed by a 1px `BorderSubtle` hairline just outside its edge.
- **Thumb** — a 16px circle, fill `Primary.Base`, 1px `Border` stroke to cut it out from the fill behind it. The thumb
  center maps linearly from `Min..Max` onto the rail span.
- **Ticks (optional)** — 1×4px marks in `Border`, placed `SpacingXs` below the rail (right of the rail when vertical)
  at every tick interval; optional labels under major ticks in Caption 11px `ForegroundSubtle`. Ticks alone grow the
  row to `CellLg` (40px); showing labels too grows it further still, by the label font's actual rendered line height
  (not its point size — DirectWrite's ascent + descent + line gap is taller than the em size, and reserving only the
  point size clipped descenders). When ticks are shown, dragging snaps to them.
- **Value tooltip** — while dragging (and for 800ms after a keyboard change while focused), a standard tooltip surface
  (`SurfaceOverlay`, 1px `Border`, `RadiusMd`, Raise 2 shadow, Small 12px `Foreground` text, `SpacingSm`×`SpacingXs`
  padding) floats `SpacingSm` above the thumb and follows it. Vertical sliders place it `SpacingSm` to the right.
- Minimum lengths: 120px horizontal, 96px vertical. The slider stretches along its axis; the cross axis is fixed.

### Variants & sizes

- **Default (horizontal, `Cell` row)** — forms, settings rows, toolbars with room.
- **Vertical** — mixer/equalizer stacks and tight side panels; identical anatomy rotated 90°, fill grows upward.
- **With ticks (`CellLg` row)** — stepped ranges where the detents are meaningful (font size steps, quality presets).
- **Small (`CellSm` row, 12px thumb, 3px rail)** — dense inspector panes and DataGrid inline editors only; never in
  primary forms (hit target shrinks to the 24px minimum).
- **Thumb shape** (`SliderThumbShape`) — the grab handle is a `Circle` by default; `RoundedRect`, `Square`, `Diamond`,
  and `Line` restyle the handle for specialized tracks (a `Line` handle reads as a fine scrubber, a `Square`/`Diamond`
  as a detented control). Shape is an orthogonal styling axis, independent of orientation and size; the handle fill
  stays `Primary.Base` with the 1px `Border` cut-out in every shape.

### States

| State | Recipe |
|---|---|
| Rest | Rail host step; fill and thumb `Primary.Base`; thumb stroke `Border`. |
| Hover | Thumb fill `Primary.Hover` at once (no fade); rail unchanged. Hover applies whenever the pointer is over the hit box, not just the thumb. |
| Pressed | Thumb fill `Primary.Pressed` instantly (0ms in / 90ms out); value tooltip appears. |
| Focus-visible | 1px `BorderFocus` outline plus the 3px 25%-alpha accent halo drawn around the **thumb circle only**, not the whole row. Mouse focus shows nothing. |
| Selected / checked | Not applicable — the fill extent *is* the selection. |
| Disabled | Fill, thumb, and ticks at 45% opacity; thumb stroke drops to `BorderSubtle`; no hover/press; cursor default. |
| Invalid | Fill and thumb switch to `Destructive.Base`; standard 12px destructive message with icon below the row; focus halo turns destructive. Prefer validating on a paired `NumberInput` — a slider alone can rarely produce an invalid value. |
| Busy | Not applicable — slider changes are synchronous. Never overlay a spinner on a slider. |

### Motion

- Track-click jump: thumb and fill animate to the clicked position over 150ms ease-in-out (state duration), then the
  drag takes over live. Direct drags track the pointer with no easing.
- Value tooltip: appears instantly on grab (it confirms the grab), fades out over 140ms after release.
- Programmatic `Value` changes animate the thumb over 150ms; bound rapid updates (e.g. playback position) set position
  directly with no tween.
- Reduced motion: jumps and programmatic moves apply instantly; the tooltip still shows.

### Content & copy

- Label above or left, sentence case: "Volume", "Playback speed". Keep labels ≤ 3 words.
- Tooltip and tick-label values use the app's `ValueFormat` ("75%", "1.5×", "12 pt") — always include the unit; never
  show raw floats like "0.750000".
- Min/max end labels (optional, Caption `ForegroundSubtle`) name the extremes: "Quiet" / "Loud". No colons after labels.

### Keyboard & accessibility

- Left/Down = −Step, Right/Up = +Step; Shift+arrow = 10×Step; PageUp/PageDown = 10×Step; Home = Min, End = Max. Every
  key commits immediately and raises `ValueChanged`.
- Tab focuses the slider as a single stop; arrows never leave it.
- The 4px rail is exempt from text contrast but the `Primary` fill must remain ≥ 3:1 against the rail (the default
  palette passes; custom accents must be checked). Never encode validity in fill color alone — the invalid state's
  message text is mandatory.
- Pointer capture guarantees the drag survives leaving the window; Esc during a drag cancels and restores the
  pre-drag value.

### Do / Don't

- **Do** pair a slider with a `NumberInput` when exact values matter. **Don't** force pixel-hunting on a 500-step range.
- **Do** snap to ticks when ticks are shown. **Don't** render ticks the thumb can rest between.
- **Do** keep the tooltip while dragging. **Don't** show it on mere hover — hover is preview, not action.
- **Do** use the vertical variant for level meters and mixers. **Don't** rotate labels with it; labels stay horizontal.
- **Do** disable the whole row when the value is not editable. **Don't** ship a read-only slider — show a `ProgressBar`
  instead.

### D2D notes

- Rail and fill are rounded rects; clamp the pill radius to `min(w,h)/2` before D2D (per-axis clamping lopsides the caps).
- Pixel-snap the rail's Y (X when vertical) so the 4px band doesn't straddle half-pixels and blur.
- The tooltip is a real overlay window (Raise 2 + 1px border), repositioned per pointer move — cheap, but it must be
  dismissed on capture loss, not just mouse-up.
- Invalidate only the union of old/new thumb+fill rects during drags; per-frame full-control repaints are wasted work.

## RangeSlider

_Status: shipped (`RangeSlider`, `View.RangeSlider`). Shares the Slider rail, thumb and bubble painting (`SliderPainter`)._

### Purpose & when to use

Choose a bounded sub-range — a low and a high value — on one continuous track: price floors and ceilings, date
windows, min/max numeric filters, audio trim in/out points, brightness clamps. Use it when the user sets *both* ends of
a band and the two ends live on the *same* scale. Do NOT use it for a single value (use `Slider`), for two unrelated
numbers on different scales (use two `NumberInput`s), or when the exact numbers matter more than the span itself (pair
the track with two `NumberInput`s, or use the inputs alone).

### Anatomy

- **Hit box** — the whole row, `Cell` (32px) tall horizontal (`Cell` wide vertical), same as `Slider`. Unlike Slider a
  track click does *not* jump a thumb to the point — it would be ambiguous which end moves; instead pointer-down grabs
  the **nearer** thumb, which eases to the press point over 150ms and then follows the drag.
- **Rail** — a 4px (`SpacingXs`) pill in the host's visible step (`HoverStepFor(HostSurface)`, as `Slider`), inset half
  a thumb from each end so neither thumb overhangs.
- **Range band** — `Primary.Base` fill drawn *only between the two thumb centers*, not from the minimum end. Both ends
  are squared because a thumb covers each seam. Outside the band, the `[Min..low]` and `[high..Max]` rail segments show
  the bare rail and read as empty.
- **Thumbs** — two 16px circles, `Primary.Base`, 1px `Border` stroke. A low thumb and a high thumb that may meet but
  never cross: pushing one into the other clamps at contact (minimum separation is `MinGap`, default 0 so they can
  touch). A 1px stroke between a touching pair keeps them reading as two discs, not one blob.
- **Ticks, value tooltips, end labels** — identical to `Slider`, with two tooltips while dragging (one per thumb). When
  the thumbs come within a tooltip-width of each other the two tooltips **merge into one `low–high` pill** so they never
  overlap.
- Minimum lengths: 140px horizontal (two thumbs need the room), 96px vertical. The track stretches along its axis; the
  cross axis is fixed.

### Variants & sizes

- **Default (horizontal, `Cell` row)** — filters, settings, forms.
- **With ticks (`CellLg` row)** — stepped ranges (price brackets, quality tiers); both thumbs snap to detents.
- **Vertical** — the band grows between the two thumbs with low at the bottom; for level/threshold panes.
- **Small (`CellSm` row, 12px thumbs, 3px rail)** — inspector panes and DataGrid inline range editors only.
- **With paired inputs** — two `NumberInput`s flanking the track, each two-way bound to one end, for exact bounds.

### States

| State | Recipe |
|---|---|
| Rest | Rail host step; band and both thumbs `Primary.Base`; thumb strokes `Border`. |
| Hover | The thumb nearer the pointer goes `Primary.Hover` at once (no fade); the band and the other thumb are unchanged. |
| Pressed | The active thumb goes `Primary.Pressed` instantly; both value tooltips appear (or the merged `low–high` pill). |
| Focus-visible | Per-thumb: 1px `BorderFocus` + 3px 25%-alpha halo around the **focused thumb only**. The low and high thumbs are two tab stops; mouse focus shows nothing. |
| Selected / checked | Not applicable — the band extent *is* the selection. |
| Disabled | The whole control at 45% opacity (the generic disabled layer); cursor default. See Departures for the thumb stroke. |
| Invalid | Not shipped — a paired field owns validation. |
| Busy | Not applicable — range changes are synchronous. |

### Motion

- Track-click eases the nearer thumb to the point over 150ms on the entrance curve, then the drag takes over live;
  direct drags track the pointer with no easing.
- Thumbs never swap identity when they meet: at contact the pushed thumb stops, and the band re-anchors continuously so
  its fill can never invert. Releasing and re-grabbing picks the thumb by proximity.
- The merged/split tooltip crossfades 90ms as the thumbs approach or separate.
- Programmatic changes apply at once.

### Content & copy

- Label above or left, sentence case: "Price", "Date range". The paired readout joins the two ends with an en-dash and
  a unit: "$40 – $120", "14 Mar – 28 Mar". Never show the band without a numeric readout somewhere — a range's whole
  point is the two numbers.
- Optional end labels (Caption `ForegroundSubtle`) name the extremes: "Min" / "Max", "Cheapest" / "Priciest".

### Keyboard & accessibility

- Two tab stops (low thumb, then high thumb). On the focused thumb: Left/Down = −Step, Right/Up = +Step; Shift+arrow and
  PageUp/PageDown = 10×Step; Home/End = that thumb's own limit (low thumb: Home = Min, End = the other thumb; high thumb:
  Home = the other thumb, End = Max). Every key commits and raises `ValueChanged`.
- A thumb cannot cross its neighbor; travel past contact no-ops (or enforces `MinGap`).
- Each thumb announces its role and current bound; the `low–high` readout carries the pair textually for non-visual
  users. The band is exempt from text contrast but `Primary` on the rail must hold ≥ 3:1.
- Pointer capture is per active thumb; Esc during a drag restores *that* thumb's pre-drag value.

### Do / Don't

- **Do** move the nearer thumb on a track click. **Don't** jump both, or move the far thumb.
- **Do** stop a thumb at its neighbor. **Don't** let the thumbs swap low/high identity mid-drag.
- **Do** show the `low–high` readout. **Don't** ship a range with no numbers.
- **Do** pair with two `NumberInput`s when exact bounds matter. **Don't** force pixel-hunting a fine range.
- **Do** merge the two tooltips when they collide. **Don't** let them overlap into unreadable mush.

### D2D notes

- The band is one rounded rect between the thumb centers; both seams are covered by thumbs, so square its ends and let
  the thumbs cap it. Draw order is rail, band, then both thumbs (thumbs always on top), keeping the 1px stroke between a
  touching pair.
- Pixel-snap the rail's axis so the 4px band doesn't straddle half-pixels; invalidate only the union of the moved thumb
  and the changed band segment during a drag, never the whole row.
- The merged tooltip is painted inside the control at the band midpoint, like Slider's value bubble; it hides on capture loss, not just mouse-up.

### Departures from this spec

- Disabled: the 45% opacity comes from the framework's generic disabled layer, not from the control. One difference
  remains: the thumb stroke stays `Border` (it dims with the control) instead of switching to `BorderSubtle`.
- `ShowTicks` draws detent dots only when `Step` is positive and the range holds at most 60 steps.

## AngleSlider

### Purpose & when to use

Pick a rotation or direction in degrees — gradient angle, object rotation, wind direction. The circular dial makes the
*direction* legible in a way no linear control can. Do NOT use it for values that merely happen to span 0–360 without
directional meaning (use `Slider`), and do NOT use it as the only input when exact degrees matter — pair it with a
`NumberInput` two-way bound to `ValueDegrees`.

### Anatomy

- **Dial** — a circle centered in the control box; default box 80×80px, ring radius = half the box minus `SpacingXs`
  breathing room. The dial never stretches: extra layout space becomes margin.
- **Ring track** — a 4px (`SpacingXs`) circular stroke in `SurfaceSunken`, the recessed well of the family.
- **Sweep fill** — an arc in `Primary.Base`, 4px stroke with rounded caps, from 0° to the current value. 0° is at 12
  o'clock and positive angles run clockwise (screen convention; matches rotation handles in design tools).
- **Thumb** — a 12px circle, fill `Primary.Base`, 1px `Border` stroke, centered on the ring at the value angle.
- **Readout** — the current value centered in the dial: Body 13px `Foreground`, formatted "135°". Hidden on the compact
  size.
- **Origin notch** — a 1×4px `Border` tick just outside the ring at 12 o'clock so the zero point is visible even at
  rest.

### Variants & sizes

- **Default (80px)** — property panels and dialogs; readout shown.
- **Compact (48px)** — inspector rows and toolbars; readout hidden, so always pair with a bound `NumberInput` showing
  the degrees.
- **Stepped** — an optional `Step` (commonly 15°) snaps drag and keyboard alike; use for rotation tools where common
  angles dominate. Hold Alt during a drag to bypass the snap.

### States

| State | Recipe |
|---|---|
| Rest | Ring `SurfaceSunken`; sweep and thumb `Primary.Base`; readout `Foreground`. |
| Hover | Thumb `Primary.Hover` (90ms in / 140ms out); readout unchanged. |
| Pressed | Thumb `Primary.Pressed` instantly; while dragging the readout switches to Emphasis 14/600 to confirm liveness. |
| Focus-visible | 1px `BorderFocus` circle plus the 3px 25%-alpha halo drawn just outside the ring track (circular, following the dial — not the bounding square). |
| Selected / checked | Not applicable. |
| Disabled | Sweep, thumb, and readout at 45% opacity; ring stays `SurfaceSunken`; origin notch drops to `BorderSubtle`; cursor default. |
| Invalid | Not applicable in practice — every angle is valid. Range constraints belong on the paired `NumberInput`. |
| Busy | Not applicable. |

### Motion

- Programmatic value changes animate the sweep and thumb along the **shorter arc** over 150ms ease-in-out; drags track
  the pointer directly.
- Crossing 0° during a drag never unwinds a full turn — the sweep re-anchors continuously.
- Reduced motion: programmatic changes apply instantly.

### Content & copy

- Label above the dial, sentence case: "Rotation", "Gradient angle".
- Readout always carries the degree sign, no decimals unless `Step` < 1: "270°". Never show negative degrees —
  normalize to [0, 360).
- No empty state: an AngleSlider always has a value (default 0°).

### Keyboard & accessibility

- Right/Up = +Step (default 1°), Left/Down = −Step; Shift+arrow = 15°; Home = 0°. Values wrap across 0/360.
- Single Tab stop; the dial is one focusable object, not four quadrants.
- The readout is the accessible value surface: `Foreground` on the host surface meets 4.5:1. The 4px sweep is exempt
  from text contrast but `Primary` on `SurfaceSunken` must hold ≥ 3:1.
- Drag captures the pointer; angle is computed from the dial center to the cursor even far outside the control, which
  gives fine precision at distance — document this in the app's tooltip ("drag further out for precision").

### Do / Don't

- **Do** pair with a `NumberInput` for exact degrees. **Don't** rely on 1px-per-degree mouse precision alone.
- **Do** snap to 15° steps for rotation tools. **Don't** snap direction pickers (wind, bearing) where any angle is real.
- **Do** keep 0° at 12 o'clock everywhere in an app. **Don't** mix math convention (0° at 3 o'clock) into some dials.
- **Do** hide the readout at the compact size. **Don't** shrink the readout type below the Caption step to make it fit.

### D2D notes

- The sweep is an arc path geometry with rounded caps — free, but rebuild the geometry only when the angle changes,
  not per frame.
- The circular focus halo is a stroked ellipse at 25% alpha — do not attempt a blurred ring (blur is budget-bound).
- Snap the ring's center to whole pixels; a half-pixel center makes the 4px ring stroke render asymmetrically.
- Per-frame invalidation during drags should cover the dial square only.

## RatingGroup

### Purpose & when to use

Collect or display a 1–5 (configurable `Max`) quality rating with star glyphs, optionally in half steps. Use the
interactive form in review/feedback flows and the readonly form to display aggregate scores in lists and cards. Do NOT
use it for quantities or levels that aren't a quality judgment (use `Slider`), and do NOT use it as a favorite/like
toggle — a single toggle `Button` with a heart icon is that control.

### Anatomy

- **Glyph row** — `Max` icons (default `IconKind.Star`) in a horizontal row, 20px each, `SpacingXs` (4px) gaps.
- **Empty glyph** — stroke-drawn outline, 2px stroke scaled per §8, in `ForegroundSubtle` (the empty-state minimum —
  never `Border*`).
- **Filled glyph** — solid fill in `Primary.Base`. Rating is *the user's current choice*, which is exactly what the
  accent means; the semantic amber is reserved for warnings and never decorates stars.
- **Partial glyph** — the fill clipped to the left fraction of the glyph over the outline; half steps clip at 50%.
- **Value caption (optional)** — Small 12px `ForegroundMuted` text `SpacingSm` after the row: "4.5" or "4.5 · 213
  reviews".
- Hit target per glyph is the full 20px stride plus row height padded to ≥ 24px; with `AllowHalf`, the left half of a
  glyph commits `n − 0.5`, the right half commits `n`.

### Variants & sizes

- **Default (interactive, 20px)** — forms and review dialogs.
- **Readonly (16px)** — table cells, cards, list rows; displays fractional aggregates like 4.3; no cursor change, no
  hover, full-contrast rendering (readonly is display, not disabled).
- **Large (24px)** — a standalone review prompt where the rating is the page's primary action.
- **Half-step** (`AllowHalf`) — only where the data model stores halves; otherwise whole steps keep clicks unambiguous.

### States

| State | Recipe |
|---|---|
| Rest | Committed value filled `Primary.Base`; remainder outlined `ForegroundSubtle`. |
| Hover | Glyphs up to the hovered position preview-fill in `Primary.Hover` (90ms in / 140ms out); leaving the row restores the committed value. |
| Pressed | The pressed glyph's fill goes `Primary.Pressed` instantly; release commits. |
| Focus-visible | 1px `BorderFocus` + 3px 25%-alpha halo around the whole glyph row (`RadiusSm` corners); arrows then move the value, not a sub-focus. |
| Selected / checked | The committed fill *is* the selection; no extra treatment. |
| Disabled | Fills and outlines at 45% opacity; no hover preview; cursor default. Distinct from readonly, which keeps full contrast. |
| Invalid | Required-but-empty in a form: outlines switch to `Destructive.Base` and the standard 12px destructive message with icon appears below ("Select a rating"). |
| Busy | Not applicable — commits are synchronous; if submission is async, the parent form's submit button carries the busy state. |

### Motion

- Committed fills wipe in left-to-right, 150ms ease-out per glyph, slightly cascaded — the wipe confirms the click's
  reach.
- The hovered glyph scales 1.0 → 1.08 about its own center, 90ms micro; it returns over 140ms. This is the one
  geometry flourish in the category; it must never move neighboring glyphs (scale renders over the gap).
- Reduced motion: fills apply instantly; the hover scale is dropped entirely.

### Content & copy

- Label above, sentence case: "Rate your experience". Optional per-value hint text below in Small `ForegroundMuted`,
  one or two words: "Poor" … "Excellent".
- Readonly aggregates show one decimal: "4.3", never "4.30" or "4".
- Empty interactive state is just the outlined row — no placeholder text inside the control; the label carries the ask.
- Empty readonly state (no ratings yet): render the outlined row at rest plus the caption "No ratings yet".

### Keyboard & accessibility

- Single Tab stop. Right/Up = +step, Left/Down = −step (step = 0.5 with `AllowHalf`, else 1); Home = 1 (lowest real
  rating), End = `Max`; Delete/Backspace = 0 (clear). Every key commits and raises `ValueChanged`.
- Filled `Primary` and outlined `ForegroundSubtle` both hold ≥ 3:1 against `SurfaceBase`/`SurfaceRaised`; verify custom
  accent presets.
- Meaning is not color-only: fill *coverage* (shape) encodes the value, so the control survives monochrome rendering.
- Readonly instances are not focusable and take no tab stop; disabled instances also leave the tab order, per
  framework convention.

### Do / Don't

- **Do** use `Primary` for filled stars. **Don't** use `Warning` amber — semantic hues never decorate.
- **Do** preview on hover and commit on click. **Don't** commit on hover.
- **Do** use readonly at 16px in tables. **Don't** put interactive raters in DataGrid rows; open an editor instead.
- **Do** enable `AllowHalf` only when the model stores halves. **Don't** round halves invisibly on save.
- **Do** show "Select a rating" when required and empty. **Don't** preselect 5 stars as a default.

### D2D notes

- Partial fill = draw the outline glyph, then the filled glyph clipped to a rect covering the left fraction — one clip
  push/pop per partial glyph, at most one per control.
- The hover scale pivots about the glyph's world-space center via `TransformPoint` — D2D post-multiplies transforms;
  local-space pivots drift.
- The wipe/scale tweens run on the `FrameScheduler` and must unsubscribe the moment all values settle — no idle ticking.
- All glyphs share one cached path geometry per `IconKind`/size; do not rebuild per glyph per frame.

## ColorPicker

### Purpose & when to use

Pick an opaque color by feel (SV square + hue strip), by exact value (hex field), or by convention (preset swatches).
Use it wherever the user owns a color: theme accents, tags, chart series, drawing tools. Do NOT use it to choose among
a small fixed set of brand-approved colors — a plain preset swatch row (or `SegmentedControl` of swatches) is faster
and prevents off-palette picks. Do NOT use it for alpha or gradient editing — out of scope for this control.

### Anatomy

**Control row** (the always-visible part, `Cell` tall):

- **Swatch button** — 24×24px, `RadiusSm`, shows the current color; 1px `Border` stroke so light colors don't dissolve
  into light surfaces. Clicking it opens the popover.
- **Hex field** — a standard `TextBox` (`Cell` height, `RadiusMd`, 1px `Border`), Cascadia Mono, value displayed
  uppercase without the hash: "3B82F6"; a `ForegroundSubtle` "#" prefix glyph sits inside the field's left padding.
  `SpacingSm` gap from the swatch.
- **Chevron trigger** — a 16px chevron-down icon button, `CellSm` square, at the row's end; opens the popover
  (redundant with the swatch, kept for discoverability).

**Popover panel** (`SurfaceOverlay`, 1px `Border`, `RadiusLg`, Raise 2 shadow, `SpacingMd` padding, 240px wide;
`Embedded` renders the same panel inline on the host surface with a 1px `Border` and `RadiusLg`, no shadow):

- **SV square** — full content width (216px) × 140px, `RadiusSm`, 1px `Border`. Horizontal axis = saturation (white →
  pure hue), vertical = value (top bright → bottom black). Cursor: a 12px ring, 2px white stroke with a 1px black 60%
  outer hairline — the one sanctioned non-token color pair, because no theme token can guarantee contrast over an
  arbitrary user color.
- **Hue strip** — full width × 12px pill, `SpacingSm` below the square; the 6-stop spectrum gradient. Thumb: a 16px
  circle showing the pure hue, same white/black contrast ring as the SV cursor, overhanging the strip vertically.
- **Preset grid** — `SpacingMd` below: 24×24px swatches, `RadiusSm`, `SpacingXs` gaps, wrapping at the panel width; 1px
  `Border` stroke each. The swatch matching the current color shows a 2px `Primary` ring offset 1px outside its bounds.

HSV is the authoritative state: dragging through black or grey must never lose the hue.

### Variants & sizes

- **Default (popover)** — settings and property panels; the row stays compact until the user commits to picking.
- **Embedded** — the panel inline, for dedicated color editors and theme pages where picking is the primary task.
- **Row-only** (`ShowArea`/`ShowPresets` off) — swatch + hex for power-user forms where colors are pasted, not picked.
- **No hex** (`ShowHexInput` off) — casual consumer contexts where hex would intimidate; presets + square only.

### States

| State | Recipe |
|---|---|
| Rest | Row parts per anatomy; hex field per the standard `TextBox` spec. |
| Hover | Swatch/trigger/preset borders go `BorderHover`; SV and hue thumbs are grab surfaces and show the hand cursor, no color shift (90ms in / 140ms out). |
| Pressed | Preset swatches darken via a `Surface3` 45%-alpha overlay instantly; SV/hue thumbs enlarge nothing — the drag itself is the feedback. |
| Focus-visible | Standard 1px `BorderFocus` + 3px halo on whichever part holds keyboard focus: swatch button, hex field, SV square (whole square), hue strip (whole strip), or an individual preset. |
| Selected / checked | The matching preset's 2px `Primary` ring; nothing else is "selected". |
| Disabled | Whole control at 45% opacity, borders `BorderSubtle`, popover cannot open. |
| Invalid | Hex field only: an uncommittable string ("12ZZ") gets the `Destructive` 1px border + 12px message "Enter a hex color like 3B82F6"; Esc or blur reverts to the last valid value and clears the state. |
| Busy | Not applicable — color math is synchronous. |

### Motion

- Popover opens with the standard Pop (fade + 0.98 → 1 scale from the swatch anchor), 180ms ease-out; closes at ~60%
  of that.
- SV cursor and hue thumb track the pointer live with no easing; keyboard nudges move them instantly.
- The row swatch's color updates live during drags — no transition; a color crossfade would misreport the actual value.
- Preset selection ring fades in 90ms.

### Content & copy

- Label above the row, sentence case: "Accent color", "Tag color".
- Hex is always shown uppercase, 6 digits, no hash in the field (the prefix glyph carries it). Accept on input: 3 or 6
  hex digits, with or without "#", any case; normalize on commit.
- Preset swatches get tooltips naming the color in sentence case: "Teal", "Slate grey".
- No empty state: a ColorPicker always holds a color; default it deliberately (the app's accent, not black).

### Keyboard & accessibility

- Tab order: swatch → hex field → trigger; inside the popover: SV square → hue strip → presets; Esc closes the popover
  and returns focus to the swatch.
- SV square focused: arrows move saturation/value by 1%, Shift+arrows by 10%. Hue strip: Left/Right 1°, Shift 10°.
  Presets: arrows navigate the grid; Enter/Space commits and closes.
- Hex field: Enter commits, Esc reverts; commit fires `ValueChanged` once, not per keystroke.
- Color is never the only signal of selection: the preset ring (shape) plus the tooltip name carry it; the hex field
  states the value textually for non-color-perceiving users.
- The white/black cursor ring pair guarantees the SV cursor ≥ 3:1 against every possible underlying color.

### Do / Don't

- **Do** keep HSV authoritative. **Don't** round-trip through RGB per frame — hue dies at black and grey.
- **Do** revert an invalid hex on blur. **Don't** commit a half-typed value or clamp it silently to something else.
- **Do** give presets named tooltips. **Don't** ship the raw hex as the tooltip text.
- **Do** use Embedded when picking is the page's job. **Don't** nest the popover variant inside another popover.
- **Do** stroke every swatch with 1px `Border`. **Don't** let a white swatch float borderless on `SurfaceRaised`.

### D2D notes

- SV square = two overlaid linear gradients (white→hue horizontal, transparent→black vertical) clipped to the rounded
  rect — both free, but the horizontal brush depends on hue: rebuild it only when hue changes and dispose the old
  brush; never rebuild both brushes per paint.
- The hue strip is one cached 6-stop linear gradient brush — build once, reuse forever.
- Clamp the strip's pill radius before D2D; a 12px-tall pill is exactly the lopsided-corner risk case.
- The popover carries Raise 2 + 1px border; no backdrop blur (budget reserved for modal snapshots).
- Cursor rings are two stroked ellipses per thumb — pixel-snap their centers or the 1px black hairline shimmer during
  drags.
