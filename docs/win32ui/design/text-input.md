# Text input - design spec

Text-entry controls are the *wells* of the raise ladder: while buttons raise from the surface, anything you type into
recedes into it. Every control in this category fills with `SurfaceSunken`, is delimited by a 1px `Border` hairline at
`RadiusMd`, and stands `Cell` (32px) tall by default. Three category-wide rules apply on top of the
[design-system](../design-system.md) contract. **(1) Edit mode is always announced:** the 1px `BorderFocus` border
appears on *any* focus, mouse or keyboard — an editing surface must say it is live — while the 3px accent halo remains
keyboard-only per §6. **(2) Text-driven geometry never animates:** auto-grow, counters, and chip wrapping apply
instantly at typing cadence; only state colors and overlay affordances use §7 motion. **(3) Labels live in `Field`:**
no floating labels, no placeholder-as-label; every standalone input in a form is wrapped in a `Field`, and error text
renders there, not inside the box. Value text is Body 13px `Foreground`; placeholders are `ForegroundSubtle`; inline
text selection uses `SelectionFill` (`Primary.Base` at 14% alpha, straight source-over the well, text stays `Foreground`).

## TextBox

### Purpose & when to use
The default single-line text entry: names, emails, URLs, search queries, filter terms. Do NOT use it for multi-line
prose (use `Textarea`), numbers with a step (use `NumberInput`), secrets (use `PasswordInput`), multiple discrete
values (use `TagsInput`), or picking from a known set (use `ComboBox`/`Select`).

### Anatomy
- **Box**: `SurfaceSunken` fill, 1px `Border`, `RadiusMd`, height `Cell`. Text inset `SpacingMd` (12px) left and right.
- **Prefix icon** (optional): 16px Lucide glyph, `ForegroundMuted`, placed `SpacingMd` from the left edge with a
  `SpacingSm` (8px) gap to the text start. Purely decorative — `IsHitTestVisible = false`.
- **Suffix slot** (optional): one 16px glyph or the clear button, right-inset `SpacingSm`. At most one suffix
  affordance is visible at a time; the clear button wins over a decorative suffix icon.
- **Clear button**: 16px `X` glyph centered in a 24×24 hit target, shown only when the box has text AND is hovered or
  focused. Its own hover paints a `Surface2` circle behind the glyph (a fill control inside a well steps up one).
- **Caret**: 1px `Foreground` bar, standard Win32 blink cadence; vertically centered with `Cell` line box.

### Variants & sizes
- **Default** — the everyday bordered well described above.
- **Flat** — no border, no fill of its own; inherits the host surface. Exists only for composition inside another
  bordered surface (`InputGroup`, `NumberInput`). Never place a Flat TextBox directly on a page. Inline cell/rename
  editors are NOT Flat: the hosted TextBox draws its own themed rounded box (data.md inline-editor recipe).
- **Search** — preset: prefix `search` icon + clearable + placeholder "Search". Same geometry, no new tokens.
- Sizes: `CellSm` (24, dense toolbars, text inset drops to `SpacingSm`), `Cell` (32, default), `CellLg`
  (40, prominent forms; text inset stays `SpacingMd`). Type stays Body 13px at every size — density never shrinks type.
  These sizes do NOT apply to an inline cell/rename editor: a hosted editor takes the host's cell rect verbatim, so
  its height is the row's height (data.md inline-editor recipe). Sizing one from `CellSm` reinstates a 24px field
  floating inside a taller row — the defect the full-height recipe exists to prevent.

### States

| State | Recipe |
|---|---|
| Rest | `SurfaceSunken` fill, `Border`, `Foreground` text, `ForegroundSubtle` placeholder. |
| Hover | Border → `BorderHover`; fill unchanged (bordered control per §6). 90ms in, 140ms out. |
| Pressed | N/A for the box (a press places the caret); applies to the clear button — `Surface3` circle, 0ms in / 90ms out. |
| Focus | Any focus (mouse or keyboard): border → `BorderFocus`, caret visible. Focus-visible (keyboard only) adds the 3px accent halo at 25% alpha outside the bounds. |
| Selected | Inline selection fill `Primary` 14% alpha behind the selected run; text stays `Foreground`. |
| Disabled | Fill and content at 45% opacity, border → `BorderSubtle`, no hover response, default cursor. |
| Invalid | Border → `Destructive` base; focus halo turns destructive while invalid; the message renders in the wrapping `Field`, never inside the box. |
| Busy (async validation) | A 16px `Spinner` occupies the suffix slot; typing stays enabled, the clear button hides. |

### Motion
- Border color transitions: 90ms micro fade in, 140ms out (§7).
- Clear button and busy spinner appear/disappear with a 90ms opacity fade — no scale, no slide.
- Caret blink is the only steady-state motion; it pauses while text is being typed.

### Content & copy
- Placeholders are format examples, sentence case, no terminal period and no ellipsis (§9 — a placeholder is neither
  of the two sanctioned cases): "name@example.com", "Search projects".
  Never use the placeholder to carry the label or an instruction.
- `MaxLength` silently stops input at the limit; if the limit matters to the user, surface it via `Textarea`'s counter
  or `Field` hint ("Up to 40 characters") instead of letting text vanish.

### Keyboard & accessibility
- Tab focuses; typing edits; `Home`/`End`, `Shift`+arrows, `Ctrl+A/C/V/X/Z` behave natively. `Enter` fires `Submitted`
  when `SubmitOnEnter` is set; `Esc` first clears an in-progress selection, then (if clearable) clears the text.
- The clear button is not a tab stop — `Esc` is its keyboard path; keeping it out of the tab order keeps forms fast.
- Placeholder contrast (`ForegroundSubtle` on `SurfaceSunken`) meets 3:1; real content is `Foreground` at ≥4.5:1.
  Never communicate validity by border color alone — pair with the `Field` message and icon.

### Do / Don't
- **Do** pair every form TextBox with a `Field` label. **Don't** rely on the placeholder as the label.
- **Do** use the Search variant for filtering. **Don't** hand-roll a magnifier icon inside a plain box.
- **Do** show the clear button only when it can act. **Don't** render a permanently visible disabled `X`.
- **Do** keep prefix icons decorative. **Don't** make a prefix icon clickable — actionable glyphs belong in the suffix slot.

### D2D notes
- Pixel-snap the 1px border and the caret; clamp `RadiusMd` to `min(w,h)/2` before D2D.
- Clip text to the inner content rect (rounded-rect clip) so long values never bleed under the suffix slot.
- One text-measurement API for value + placeholder — mixing weight-threshold and style-flag measurement clips tails (§11).
- The selection fill is drawn as run rectangles *behind* the text in one pass — never redraw recolored substrings on top
  (offset double-draw ghosts).

## AdornedInput

### Purpose & when to use
A single-line field with inner **prefix** and **suffix** slots that hold arbitrary controls — a search icon, a clear
button, a unit label, a small action button, a nested picker — laid out inside one bordered, focus-within surface. It
is the general "input with adornments" primitive: a Flat `TextBox` fills the middle while the prefix docks left and the
suffix docks right, and the wrapper owns the border, fill, and focus ring. It generalizes `NumberInput` (whose stepper
column is simply a suffix). Use it whenever an affordance must sit *inside* the well beside the text. Do NOT use it for
a plain single-line value with no adornment (use `TextBox` — its own decorative prefix/clear slots cover the light
cases), for footer actions below a multi-line composer (use `InputGroup`), or for multiple discrete values (use
`TagsInput`).

### Anatomy
- **Shell**: the standard `TextBox` well recipe — 1px `Border`, `RadiusMd`, `Cell` height — but the *wrapper* owns the
  border, background, and focus ring; the inner field is Flat so nothing paints a second edge inside.
- **Inner field**: a Flat `TextBox` docked `Fill`, carrying the value text (Body 13px `Foreground`), placeholder
  (`ForegroundSubtle`), caret, and selection — all per the `TextBox` spec.
- **Prefix slot** (optional): a control docked left, inset from the rounded border by the field's own inner text
  padding so the affix sits exactly where the text does. The `LeadingIcon` helper drops a 16px `ForegroundMuted` glyph
  here (the search-box affordance). When the slot's DIRECT child is a bare `Label` (a protocol, unit, or currency
  string), it is auto-centered vertically (`Label.VAlign = 1`) — `DockLayout` stretches the slot to the full shell
  height, and a top-aligned Label would otherwise sit above the inner field's own vertically-centered text. Any other
  direct child type paints itself already centered within whatever height it is given (`Icon`, `Button`, ...) and is
  left untouched. A `Label` nested *inside* a wrapping container affix (a `Panel`/`Stack` holding a `Label`, for a
  compound prefix) is NOT reached — `AdornedInput` checks only the slot's immediate child type, so the caller centers
  a nested Label itself.
- **Suffix slot** (optional): a control docked right, inset the same way. Unlike a `TextBox`'s decorative suffix, this
  slot holds *interactive* controls — a clear button, a unit `Select`, a reveal toggle — each keeping its own hit test.
  Text-affix centering applies here too (same direct-child-only scope).
- Only the side that actually carries an affix is padded, so a prefix-only field never double-insets the trailing edge.

### Variants & sizes
- **Adorned** (default) — prefix and/or suffix present; either slot may be empty.
- The affix content is the variant axis, not a fixed enum: an icon, a button, a label, or a nested control all compose
  visually and functionally (docking, inset, hit-testing); only vertical text-centring is scoped to a direct `Label`
  child (see Anatomy above) — a `Label` wrapped in a nested container does not get it automatically.
- Sizes follow `TextBox` (`CellSm`/`Cell`/`CellLg`); the inner Flat field tracks the shell height, and the affix inset
  re-derives on a theme/density switch so it stays on the text.

### Builder / fluent affix
The ergonomic path lives on `TextBox` itself: `View.TextBox().Prefix(control)`, `.Suffix(control)`,
`.LeadingIcon(kind)`, or `.TrailingIcon(kind)` each **upgrade the TextBox into an `AdornedInput` in place** — the
builder swaps in the wrapper and re-hosts the flat field, so callers never construct the composite by hand.
`LeadingIcon`/`TrailingIcon` drop a 16px `ForegroundMuted` `Icon` into the prefix/suffix slot, making
`View.TextBox().LeadingIcon(IconKind.Search)` the one-line search field. Starting from the wrapper, `AdornedInput`'s
own builder exposes the same `Prefix`/`Suffix`/`LeadingIcon`/`TrailingIcon` chain.

### States
Border and focus follow the input recipe on the *wrapper* — the inner field's focus drives the shell (focus-within):

| State | Recipe |
|---|---|
| Rest | Shell `Border`; inner field and affixes transparent over the well fill. |
| Hover | Shell border → `BorderHover` (90ms in / 140ms out); fill unchanged (bordered control per §6). |
| Focus-within | Shell border → `BorderFocus` whenever the inner field holds focus (any focus, mouse or keyboard); the keyboard-only 3px accent halo draws around the **shell**, not the inner field. Clicking anywhere on the shell focuses the field. |
| Selected | Inline text selection per the category recipe — `SelectionFill` behind the run, text stays `Foreground`. |
| Disabled | Whole control at 45% opacity; shell border `BorderSubtle`; affixes disabled with it. |
| Invalid | `HasError` turns the shell border `Destructive`; the message renders in the wrapping `Field`, never inside the box. |
| Busy | An affix control may swap to a 16px `Spinner`; the field stays editable. |

### Motion
- Shell border transitions 90ms in / 140ms out (§7 micro); the focus-within border change rides the same 90ms fade.
- Affixes appearing/disappearing (e.g. a clear button shown only when there is text) fade 90ms — no slide, no layout
  jump beyond the affix's own width.

### Content & copy
- Placeholder is a format example, sentence case, no terminal period — as `TextBox`.
- A prefix icon is decorative and names nothing; if the adornment carries meaning (a unit, a currency), make it a suffix
  label the user reads, not a prefix glyph they must decode.
- Interactive affixes name their action via tooltip when icon-only (§8).

### Keyboard & accessibility
- Tab focuses the field; interactive affixes are their own tab stops in visual order (prefix → field → suffix), matching
  `InputGroup`'s focus-within model. A purely decorative prefix icon is not a tab stop.
- The wrapper carries the focus-within border and halo, so the "you are editing here" signal is the shell, not the inner
  field.
- Contrast follows `TextBox`: value `Foreground` ≥ 4.5:1, placeholder `ForegroundSubtle` ≥ 3:1; never signal validity by
  border color alone — pair with the `Field` message.

### Do / Don't
- **Do** let the shell own the only border and keep the inner field Flat. **Don't** give the inner `TextBox` its own
  border or fill — the double edge is the tell of a mis-composed adorned input.
- **Do** put actionable affixes (clear, reveal, unit picker) in the suffix. **Don't** make a prefix glyph clickable —
  leading adornments orient, trailing adornments act.
- **Do** reach for `NumberInput` when the suffix is a stepper. **Don't** hand-roll a stepper suffix when the specialized
  control exists.
- **Do** keep affix insets in step with density. **Don't** hardcode a gap — the inset derives from the field's inner
  text padding so the affix lands on the text.

### D2D notes
- The shell clips its children to the rounded rect (`RadiusMd`, clamped to `min(w,h)/2`) so affix corners follow the
  border radius; pixel-snap the 1px shell border.
- The keyboard halo draws outside the shell bounds — the host must not clip the group's 3px overflow.
- Affix controls render on the shell's surface; their hover fills step one visible surface above the well, exactly as
  `InputGroup` footer controls do.

## Textarea

### Purpose & when to use
Multi-line free text: descriptions, comments, messages, notes. Do NOT use it for single-line values (use `TextBox`),
for code (use `CodeDisplay`), or when the text needs footer actions like Send (wrap it in `InputGroup`).

### Anatomy
- **Box**: same well recipe — `SurfaceSunken`, 1px `Border`, `RadiusMd`. Insets: `SpacingMd` horizontal, `SpacingSm`
  (8px) vertical; text is top-aligned and word-wrapped at Body 13px, ~1.4 line height.
- **Default height**: 3 rows (`Rows`); minimum sensible height is 2 rows. Explicit `Height` wins over rows.
- **Scrollbar**: shared `ScrollbarPainter` vertical thumb, right-inset inside the border, appears only on overflow.
- **Counter** (optional): Caption 11px `ForegroundSubtle`, anchored bottom-right inside the box with `SpacingSm`
  insets; format `128` or `128 / 500` when `MaxLength` is set. The last text line keeps a reserved strip above it so
  the counter never overlaps content.
- **Resize grip** (optional): diagonal-lines glyph in the bottom-right corner, `ForegroundSubtle`, drag-to-resize
  vertically; mutually exclusive with the counter corner — when both are on, the counter shifts left by `SpacingLg`.

### Variants & sizes
- **Fixed** — default; rows set the height, overflow scrolls.
- **Auto-grow** — height tracks content between `MinRows` (2) and `MaxRows` (10); past `MaxRows` it scrolls. Use for
  chat/comment composition where the reply grows with intent.
- **Flat** — border/fill-less, composition-only (this is what `InputGroup` hosts).
- No size ramp: a multi-line control has no `Cell` height; density comes from `Rows`, not from shrinking insets.

### States
Same recipe as TextBox for rest / hover / focus / focus-visible / selected / disabled / invalid; specifics:

| State | Recipe |
|---|---|
| Pressed | N/A (press places the caret / starts drag-selection). |
| Invalid | `Destructive` border; the counter also turns `Destructive` when over `MaxLength`. |
| Busy | N/A — a Textarea is never itself busy; busy belongs to the surrounding `InputGroup` or form. |

Counter thresholds: `ForegroundSubtle` normally, `Warning` base at ≥90% of `MaxLength`, `Destructive` at the limit.

### Motion
- Border fades per §7 micro (90ms in / 140ms out).
- **Auto-grow is instant** — height changes ride the typing cadence; animating them makes typing feel laggy.
- Scrollbar thumb hover-expand follows the framework-wide scrollbar behavior; wheel scrolling uses the shared smooth scroller.
- Counter color changes fade 90ms.

### Content & copy
- Placeholder is a one-line invitation: "Describe the issue". Sentence case, no ellipsis (§9).
- Show the counter only when `MaxLength` exists or length genuinely matters — a counter on unlimited text is noise.
- Hints about formatting ("Markdown supported") belong in the `Field` hint, not inside the box.

### Keyboard & accessibility
- `Enter` inserts a newline; **`Ctrl+Enter` submits** — the inverse mapping breaks prose entry and is banned.
- `Tab` moves focus out (no literal tab insertion at 1.0); arrows/`Home`/`End`/`PageUp`/`PageDown` navigate; `Ctrl+A` selects all.
- Wheel scrolls content when overflowed; when not overflowed the wheel event passes to the page scroller.
- The counter is informational; it must never be the only overflow signal — pair the limit with an invalid state or a `Field` message.

### Do / Don't
- **Do** use auto-grow for composers. **Don't** auto-grow unbounded — always set `MaxRows`.
- **Do** keep vertical inset at `SpacingSm`. **Don't** center a single line vertically — multi-line text is top-aligned from keystroke one.
- **Do** reserve the counter strip. **Don't** let the counter float over the last line of text.
- **Do** submit with `Ctrl+Enter`. **Don't** make plain `Enter` submit a multi-line control.

### D2D notes
- The offscreen native EDIT owns wrap/caret/selection; D2D paints visible lines only — query layout via `EM_*`, never
  re-implement wrapping.
- Selection rectangles per visual line, behind the glyph run (no substring redraw).
- Clip to the inner rect before painting lines; the scrollbar and grip paint after the clip is released.
- Auto-grow height changes must call up to the render host and `PerformLayout` — `Invalidate` alone repaints stale bounds.

## InputGroup

### Purpose & when to use
A composite editing surface: one bordered well containing a Flat `Textarea` above a footer of real, interactive
controls (send button, attach icon, counter, model picker) — the chat-composer / comment-box pattern. Do NOT use it
for a lone input with a label (use `Field` + `TextBox`) or for static prefix/suffix decoration (use `TextBox` icons).

### Anatomy
- **Shell**: `SurfaceSunken` fill, 1px `Border`, `RadiusMd`; the shell owns the entire border — inner parts are all Flat.
- **Input region**: Flat `Textarea` (auto-grow recommended, `MinRows` 1–2), insets `SpacingMd` horizontal / `SpacingSm` vertical.
- **Footer divider**: 1px `BorderSubtle` hairline, full inner width (on by default; off for a single icon row).
- **Footer**: `SpacingSm` padding all around; hosts `CellSm` (24px) compact controls with ≥`SpacingXs` (4px) between
  targets. Primary action (Send) docks right; utilities (attach, emoji, counter) dock left.
- Total minimum height ≈ one text row + divider + footer row; the shell grows with the Textarea.

### Variants & sizes
- **Composer** (default) — Textarea + footer with a right-docked primary action.
- **Footerless** — shell + Flat input only; use when actions live outside but the well framing is still wanted.
- Footer controls stay `CellSm` regardless of context — the group reads as one dense surface, not a form row.

### States

| State | Recipe |
|---|---|
| Rest | Shell `Border`; all inner surfaces transparent over `SurfaceSunken`. |
| Hover | Anywhere on the shell: shell border → `BorderHover`, 90ms/140ms. Footer buttons additionally run their own §6 states. |
| Pressed | N/A for the shell; footer buttons handle their own pressed step (`Surface3`, 0ms in). |
| Focus-within | Shell border → `BorderFocus` whenever the inner Textarea (or any footer control) holds focus — the *group* is the focused thing. Keyboard halo (3px, 25% alpha) draws around the **shell**, not the inner control. |
| Selected | Inline text selection per the category recipe. |
| Disabled | Whole group at 45% opacity, shell border `BorderSubtle`; footer controls individually disabled. |
| Invalid | Shell border `Destructive`; message in the wrapping `Field`. |
| Busy (send in flight) | The primary footer action swaps its label for a 16px `Spinner` keeping its footprint; the Textarea becomes read-only but keeps focus and content. |

### Motion
- Shell border transitions 90ms/140ms; focus-within border change 90ms.
- Footer swap (e.g. Send bar ↔ Recording bar) cross-fades 150ms; the shell height change is instant.
- Busy spinner fades in 90ms.

### Content & copy
- Primary action names the result: "Send", "Post comment" — never "Submit" or "OK".
- Placeholder invites the composition: "Write a reply".
- A counter in the footer follows Textarea counter rules (Caption 11px, threshold colors).

### Keyboard & accessibility
- `Tab` order: input → footer controls left-to-right → out. `Ctrl+Enter` submits from inside the input (proxied `Submitted`).
- Focus is never lost on footer swap: if the focused footer control is detached, focus returns to the input.
- Clicking anywhere in the shell's empty space focuses the input — the whole well is the click target for typing.
- The focus-within border is the primary "you are editing here" signal; footer buttons still need their own focus-visible rings when tabbed to.

### Do / Don't
- **Do** give the shell the only border. **Don't** let the inner Textarea paint its own border or fill (always Flat).
- **Do** dock the primary action bottom-right. **Don't** scatter equal-weight actions across the footer.
- **Do** keep footer controls `CellSm`. **Don't** put a full `Cell` button in the footer — it inflates the composer.
- **Do** disable Send while the input is empty. **Don't** hide it — footprint stability beats minimalism.

### D2D notes
- One rounded-rect clip at the shell; the divider hairline is pixel-snapped and inset by the border width.
- The keyboard halo draws outside the shell bounds — the host must not clip the group's overflow.
- Footer child controls render on the shell's surface; their hover fills step from `SurfaceSunken` (so `Surface2` is the visible step here).

## NumberInput

### Purpose & when to use
Numeric entry with a step affordance: quantities, ports, retry counts, sizes. Do NOT use it for free-form numerals
like phone numbers or IDs (use `TextBox` — stepping a phone number is meaningless), for bounded coarse choice
(use `Slider`), or for dates (use `DatePicker`).

### Anatomy
- **Box**: standard well — `SurfaceSunken`, 1px `Border`, `RadiusMd`, height `Cell`. Value text left-aligned, inset `SpacingMd`.
- **Stepper column**: docked right, `CellSm` (24px) wide, full control height, separated from the text region by a 1px
  `BorderSubtle` hairline. Split into two equal halves: chevron-up above, chevron-down below, with a 1px `BorderSubtle`
  hairline between them.
- **Chevrons**: 16px Lucide `chevron-up` / `chevron-down`, `ForegroundMuted`, centered per half (the glyph's intrinsic
  inset keeps it clear of the hairlines).
- The inner text host is a Flat `TextBox` — the outer control owns the border and all state colors.

### Variants & sizes
- **Default** — stepper visible.
- **Plain** — stepper hidden (wheel + arrows only); for dense grids where 24px of chevrons per cell is noise.
- Sizes `Cell` and `CellLg`; **no `CellSm` variant with a stepper** (12px halves are untargetable) — at `CellSm`, use Plain.
- These sizes do NOT apply to an inline cell editor: a DataGrid Number cell hosts the full control on the painted path,
  taking the host's cell rect verbatim, so its height is the row's height regardless of `Cell`/`CellLg`/`CellSm` (data.md
  inline-editor recipe). The cell shows the stepper (Default variant) at that full height — arrow keys still step too —
  rather than shrinking to a 24px `CellSm` well floating inside a taller row; that is the defect the full-height recipe
  exists to prevent.

### States
Rest / Hover / Focus / Focus-visible / Disabled: identical to TextBox recipes on the outer border; specifics:

| State | Recipe |
|---|---|
| Stepper hover | Hovered half fills `Surface2`, chevron → `Foreground`, 90ms/140ms. |
| Stepper pressed | `Surface3` instantly (0ms in / 90ms out); press-and-hold auto-repeats (initial delay ~400ms, then per-150ms steps). |
| At bound | The unusable chevron renders at 45% opacity and ignores input; the other stays live. Never disable both. |
| Selected | Inline selection recipe. |
| Invalid | Out-of-range or non-numeric committed text → `Destructive` border + `Field` message; while typing, input is permissive and the value clamps/validates on commit (blur or `Enter`). |
| Busy | N/A. |

### Motion
- Border and chevron color fades per §7 micro.
- Value changes from stepping are instant — no digit animation, no roll effect.

### Content & copy
- Placeholder shows the format, not the range: "0". Ranges belong in the `Field` hint: "1–65535".
- Units go in the `Field` label ("Timeout (seconds)") or as a decorative suffix glyph — never appended to the editable value.

### Keyboard & accessibility
- `Up`/`Down` step by `Step`; `PageUp`/`PageDown` by 10×; `Ctrl+Up`/`Ctrl+Down` jump to max/min. Mouse wheel steps while hovered *and focused* (focus-gate prevents scroll hijack).
- Typing is free-form; commit clamps to `[Min, Max]` and re-formats. `Esc` restores the pre-edit value.
- **Hit-target exception (sanctioned)**: stepper halves are 24×16 at `Cell` height, below the 24×24 minimum. This is the
  category's one carve-out — acceptable because chevrons are the *tertiary* input path behind typing, arrows, and wheel,
  and auto-repeat means one landing services many steps. Do not cite this exception elsewhere.
- Announce bounds via the `Field` hint since color/opacity alone must not carry the at-bound meaning.

### Do / Don't
- **Do** clamp on commit. **Don't** block keystrokes mid-edit (users type "1" on the way to "100").
- **Do** gate wheel-stepping on focus. **Don't** change values under a scrolling pointer.
- **Do** use Plain in `CellSm` grid editors. **Don't** ship 12px chevron targets.
- **Do** dim only the exhausted chevron at a bound. **Don't** hide the stepper when a bound is reached.

### D2D notes
- Three pixel-snapped hairlines meet at the stepper (outer border, column divider, half divider) — snap all to the same
  half-pixel grid or the corner reads smudged.
- The stepper's rounded outer corners come from clipping to the shell's rounded rect; never round the column itself.
- Auto-repeat runs on the frame scheduler and must stop the tick when the press ends or the pointer leaves the half.

## PasswordInput

### Purpose & when to use
Secret entry: passwords, API keys, tokens. Do NOT use it for codes the user must read back and re-verify (use
`InputOTP` for one-time codes) or for values that are secret-ish but must stay reviewable (masked display fields are
a read-only pattern, not an input).

### Anatomy
- **Box**: standard well recipe, height `Cell`; masked glyphs render as `●` at Body size with normal letter spacing.
- **Reveal toggle**: suffix slot; 16px `eye` (hidden state) / `eye-off` (revealed state) glyph in a 24×24 hit target,
  `ForegroundMuted`, right-inset `SpacingSm`. Always visible when the box has text; hidden when empty.
- **Caps-lock notice**: when focused with Caps Lock on, a 16px `arrow-big-up` glyph in `Warning` base appears left of
  the reveal toggle with a tooltip "Caps lock is on".
- **Strength meter** (optional): 4 equal segments, 3px tall with rounded ends (capsule geometry), `SpacingXs` gaps,
  full input width, `SpacingSm` below the box; unfilled segments `BorderSubtle`. Segment fills by score:
  1 = `Destructive`, 2 = `Warning`, 3 = `Warning`, 4 = `Success`. A Small 12px `ForegroundMuted` word sits right-aligned
  above the meter: "Weak" / "Fair" / "Good" / "Strong".

### Variants & sizes
- **Default** — reveal toggle only.
- **With strength meter** — for *create/change* password flows only; never on sign-in (judging an existing password is noise).
- Sizes `Cell` and `CellLg`. No `CellSm` — secrets deserve full-size targets.

### States
Box states identical to TextBox (rest/hover/focus/focus-visible/selected/disabled/invalid/busy-suffix-spinner); specifics:

| State | Recipe |
|---|---|
| Reveal toggle | Hover `Surface2` circle, pressed `Surface3` (0ms in / 90ms out), checked = revealed — the glyph swap *is* the checked signal (no accent fill; an accent-filled eye would read as a primary action). |
| Revealed | Plain text replaces mask glyphs; the toggle shows `eye-off`. Reveal auto-resets to masked on focus loss. |
| Disabled | Standard 45% recipe; the reveal toggle disappears entirely (no interacting with a disabled secret). |

### Motion
- Mask ↔ plain swap is an instant glyph replacement — no crossfade (a half-revealed secret frame is worse than a pop).
- Strength segments fill with a 150ms width ease per segment as the score rises; color changes fade 90ms.
- Toggle hover/press per §7 micro.

### Content & copy
- Label: "Password", "New password", "Confirm password" — sentence case.
- Never placeholder a fake password; leave the placeholder empty or use "Enter your password" only when the label is absent (which it should not be).
- Strength words are single sentence-case words; requirements ("At least 8 characters") go in the `Field` hint, and the
  meter never blocks submission by itself — server rules decide.

### Keyboard & accessibility
- Standard TextBox keys. The reveal toggle IS a tab stop (unlike TextBox's clear button — revealing must be reachable
  without a mouse); `Space`/`Enter` toggles it.
- Strength is conveyed by segment count + word, never color alone.
- Copy (`Ctrl+C`) is disabled while masked; cut is always disabled. Paste is always allowed — blocking paste punishes password managers.

### Do / Don't
- **Do** allow paste. **Don't** block password managers.
- **Do** auto-mask on blur after reveal. **Don't** leave a secret revealed in a backgrounded window.
- **Do** show the meter only on creation flows. **Don't** grade a sign-in password.
- **Do** keep the toggle a neutral icon button. **Don't** give the revealed state an accent fill.

### D2D notes
- Measure mask glyphs and plain text with the same measurement API; the reveal swap must not change the box's layout.
- Meter segments are four rounded rects — clamp the 1.5px end radius; animate width, not blur or shadow.
- The revealed plain text must never be captured into any cached/snapshot surface (modal backdrop snapshots excluded by clip-suspension rules).

## TagsInput

### Purpose & when to use
Entering a *set* of short discrete values — labels, recipients, keywords — shown as removable chips inside one well.
Do NOT use it for choosing from a fixed known list (use `MultiSelect`), for one value (use `TextBox`), or for long
phrases (chips beyond ~24 characters should be reconsidered as a list editor).

### Anatomy
- **Box**: standard well recipe; minimum height `Cell`, grows by whole chip rows when chips wrap.
- **Chips**: height `CellSm` (24px), `RadiusSm`, fill `Surface2`, label Small 12px `Foreground`, horizontal padding
  `SpacingSm`; remove affordance = 16px `X` glyph, `ForegroundMuted`, `SpacingXs` gap after the label.
- **Chip spacing**: `SpacingXs` (4px) between chips and between wrapped rows; box inner padding `SpacingXs` vertical /
  `SpacingSm` horizontal (chips at 24px inside a 32px min-height leave symmetric 4px).
- **Ghost input**: a Flat text region after the last chip, minimum width ~8 characters, carrying the placeholder when
  the set is empty.

### Variants & sizes
- **Default** — wrap-and-grow.
- **Single-row** — fixed `Cell` height, chips scroll horizontally; for toolbars/filters where vertical growth would push content.
- One chip size only (`CellSm`); tag text does not participate in the size ramp.

### States
**Box**: rest/hover/focus-within/focus-visible/disabled/invalid follow the category recipes; focus-within = the
`BorderFocus` border while the ghost input or any chip has keyboard selection. Chip states:

| State | Recipe |
|---|---|
| Chip rest | `Surface2` fill. |
| Chip hover | `Surface3` fill, 90ms/140ms; the `X` brightens to `Foreground`. |
| Chip pressed (on `X`) | `Surface3` held, 0ms in. |
| Chip selected (keyboard navigation) | `SelectionFill` (`Primary` at 14%) + 1px `BorderFocus` outline (§3.4). |
| Invalid chip (rejected value kept visible) | `Destructive` 14% alpha fill + `Destructive` 1px border + a 16px `circle-alert` glyph replacing the leading padding; the box border also turns `Destructive`. |
| Disabled | Standard 45% recipe; chips lose their `X`. |
| Busy | N/A. |

### Motion
- Chip creation: Pop — fade 0→1, 150ms (`MotionStateMs`, Entrance easing); neighbors reflow instantly (text-driven
  geometry rule). The scale half of the Pop (0.98→1) is dropped in the shipped chip: the renderer has no per-leaf
  self-transform hook (`IVisualEffect` scales a container's *children* only), and hand-painting chip chrome to fake it
  would forfeit the centralized box-style pipeline. Restore the scale if a per-leaf transform hook lands (Phase-8
  candidate).
- Chip removal: 90ms fade-out (exits run ~60% of entrances), then instant reflow.
- Chip hover per §7 micro.

### Content & copy
- Commit keys: `Enter` and comma; pasting "a, b, c" splits on commas and creates three chips.
- Duplicates are rejected silently with a 150ms `BorderHover` pulse on the existing chip — no error message for a dupe.
- Empty-state placeholder is an invitation: "Add a tag". Chip labels render verbatim (no casing transform).

### Keyboard & accessibility
- Typing edits the ghost input; `Enter`/comma commit; `Backspace` on an empty ghost input selects the last chip, a
  second `Backspace` deletes it. `Left`/`Right` move selection across chips; `Delete` removes the selected chip.
- Deleting a chip moves selection to its neighbor (focus is never lost, §10).
- The chip `X` is a pointer affordance only (16px target, inside the composite); `Backspace`/`Delete` is the keyboard
  path — this is the sanctioned reason the `X` may be under 24px.
- Selected-chip state must include the outline, not just the tinted fill (color-alone rule).

### Do / Don't
- **Do** split pasted comma lists into chips. **Don't** paste them as one mega-chip.
- **Do** keep the rejected value visible as an invalid chip. **Don't** silently drop what the user typed.
- **Do** pulse the existing chip on duplicate entry. **Don't** raise an error dialog for a dupe.
- **Do** use MultiSelect when the vocabulary is closed. **Don't** bolt a dropdown onto TagsInput.

### D2D notes
- Chips are rounded rects with clamped `RadiusSm`; draw fill, then 1px outline (selected/invalid), then label, then glyph.
- Wrap layout must run through the real flow-layout pass (Stack "Wrap" is a no-op in this framework — use the wrap/flow layout).
- Row growth calls `PerformLayout` on the host — the box is a size-affecting control.
- Cap chip label width (~24ch) with a middle-free end ellipsis via DirectWrite trimming; measure with the same API used to draw.

## InputOTP

### Purpose & when to use
One-time verification codes: segmented boxes, one character each, auto-advancing. Do NOT use it for PIN creation or
passwords (use `PasswordInput` — OTP slots are deliberately readable), or for serial keys longer than ~8 characters
(use a `TextBox` with format hinting).

### Anatomy
- **Slots**: one focusable control rendering N slots (default 6). Each slot: width `CellLg` (40px), height `CellLg` +
  `SpacingSm` (48px), fill `SurfaceSunken`, 1px `Border`, `RadiusMd`. Gap `SpacingSm` (8px) between slots.
- **Grouping** (optional, e.g. 3+3): group gap `SpacingLg` (16px) with a `SpacingSm`-wide `ForegroundSubtle` dash
  centered in the gap.
- **Digits**: Heading 20px / 600 in **Cascadia Mono** (tabular widths keep every slot's glyph optically centered),
  `Foreground`, centered both axes.
- **Caret**: standard blinking caret centered in the active empty slot; when the code is full, the last slot shows a
  full-cell selection tint instead (`Primary` 14% alpha).

### Variants & sizes
- **Default 6-slot**, **grouped 3+3** for readability of 6-digit codes, **4-slot** for short PIN-style codes.
- **Masked** — slots render `●` instead of digits for codes that double as PINs; reveal rules follow PasswordInput.
- One size only. OTP entry is a full-attention moment; there is no dense context that justifies shrinking it.

### States

| State | Recipe |
|---|---|
| Rest | All slots `Border` on `SurfaceSunken`. |
| Hover | All slot borders → `BorderHover` together (the control is one target), 90ms/140ms. |
| Pressed | N/A (a click focuses; it cannot land focus on an arbitrary slot — the active slot is always the first empty one, or the last when full). |
| Focus | Active slot border → `BorderFocus`; other slots stay at `Border`. Focus-visible (keyboard) wraps only the active slot in the 3px accent halo. |
| Filled slot | Keeps `Border` — the glyph itself is the filled signal; accent borders on filled slots would read as six focused inputs. |
| Selected | Full-code selection (`Ctrl+A`) tints all filled slots `Primary` 14% alpha. |
| Disabled | Standard 45% recipe across all slots. |
| Invalid (rejected code) | All slot borders → `Destructive` + `Field` message ("That code didn't match. Try again."); the value clears and focus returns to slot 1. |
| Busy (verifying) | Slots at rest with input ignored; a 16px `Spinner` + "Verifying…" Small text renders below the slots; focus is preserved. |

### Motion
- On auto-advance the `BorderFocus` treatment does not travel between slots: the previous active slot's border clears
  and the next slot's paints in over a 90ms micro cross-fade — a per-slot state change, nothing sliding between slots.
- Digit entry: glyph fades/scales in (Pop, 90ms). Backspace clears instantly.
- Invalid shake is banned (§7 has no shake pattern); the destructive border + message carries the failure.

### Content & copy
- `Field` label: "Verification code". Hint: "Enter the 6-digit code we sent to name@example.com".
- Error copy says what to do next: "That code didn't match. Try again." A resend action is a separate link-button below: "Resend code".
- Never placeholder digits inside slots — empty slots are empty.

### Keyboard & accessibility
- Typing fills the active slot and auto-advances; `Backspace` clears the last filled slot and steps back; `Left`/`Right`
  are not needed (frontier model) and are ignored; `Ctrl+V` distributes a pasted code across slots from slot 1,
  stripping whitespace/dashes.
- `Completed` fires when the last slot fills — auto-submit is allowed here (the code's length is the submit intent),
  but a failed auto-submit must clear and refocus, never trap.
- One tab stop for the whole control. Digits at Heading size on `SurfaceSunken` far exceed 4.5:1.

### Do / Don't
- **Do** distribute pasted codes across slots. **Don't** dump the paste into slot 1.
- **Do** auto-submit on completion. **Don't** make the user find a button after typing the last digit.
- **Do** clear and refocus on rejection. **Don't** leave a wrong code sitting in the slots.
- **Do** keep slots readable (unmasked) by default. **Don't** mask a code the user just read off another screen.

### D2D notes
- Six rounded rects per frame is cheap; the focus border is a 90ms `TransitionEngine` cross-fade of border color on the
  two affected slots (old clears, new paints) — stop the tick when settled.
- The keyboard halo on the active slot draws outside slot bounds; the control's own bounds must include halo overflow
  or suspend clipping for it.
- Center digits via DirectWrite metrics per glyph (mono font makes horizontal centering trivial; vertical centering
  uses the font's cap-height, not the line box).

## HotkeyInput

_Status: shipped (`HotkeyInput`, `View.HotkeyInput`)._

While it listens, the window hands it every key before its own shortcuts and Alt menu handling, so an app shortcut such
as Ctrl+Shift+P is recorded instead of run (`Control.YieldsPreviewChords`).

### Purpose & when to use

Capture a keyboard shortcut from the user — record the chord they press and store it — for keybinding settings pages,
"assign a shortcut" rows, and macro triggers. The field shows the current binding as `Kbd` caps and, while armed, listens
for the next chord. Use it wherever a shortcut is user-assignable. Do NOT use it to *display* a fixed, non-editable
shortcut (that is inline `Kbd`), and do NOT use it for free text that merely mentions keys.

### Anatomy

- **Well** — a `Cell`-height box, `SurfaceSunken` fill, 1px `Border`, `RadiusMd` — the input recipe, because a binding is
  data you edit. Min width 160px.
- **Binding display** — the captured chord rendered as `Kbd` caps in reading order (`Ctrl` + `Shift` + `P`), `SpacingXs`
  between caps and the "+" separator glyph, vertically centered on the cap-height block. The empty state shows the
  placeholder "Press a shortcut" in `ForegroundSubtle`.
- **Record affordance** — the whole well is the record target; a trailing 16px slot shows a keyboard glyph
  (`ForegroundSubtle`) at rest, swaps to a pulsing record dot while listening, and to a clear (×, `ForegroundMuted`) when
  a binding exists and the well is hovered or keyboard-focused.
- **Recording indicator** — while armed the border is `BorderFocus` and the display shows the live modifier chord as it
  is held (or "Listening…" in `ForegroundMuted` before anything is pressed). The next non-modifier key commits the
  chord; pressing only modifiers and releasing cancels.

### Variants & sizes

- **Default** — records a full chord (modifiers + key).
- **Chord-required** — rejects a chord that holds neither Ctrl nor Alt (global shortcuts that must not collide with
  typing), keeps listening, turns the border `Destructive` and exposes "Add Ctrl or Alt to this shortcut." as
  `RejectionMessage` for the hosting `Field`.
- **Sequence** — captures a two-chord sequence (`Ctrl`+`K` `Ctrl`+`S`), for editors that support them. The two chords
  are drawn as caps separated by a gap; the first commits alone if no second chord arrives within
  `SecondStrokeTimeout` (1.5s by default).
- Sizes: `Cell` (default, `HotkeyInputSize.Md`) and `CellLg` (`HotkeyInputSize.Lg`). No `CellSm` — `Kbd` caps need the
  height.

### States

| State | Recipe |
|---|---|
| Rest | Well per the input recipe; binding as `Kbd` caps or the placeholder; trailing keyboard glyph `ForegroundSubtle`. |
| Hover | Border `BorderHover`; the clear (×) appears if a binding exists. |
| Pressed | No separate pressed fill. A press on the well arms recording at once, on mouse-down. A press that lands on the trailing clear (×) clears the binding on mouse-down instead and does not arm. |
| Focus | The keyboard-only focus ring (`FocusRing.Default`); the border does not change for focus alone (`BorderFocus` is the Recording border). Enter/Space arms recording. |
| Recording | `BorderFocus` border, record dot pulsing, live chord or "Listening…"; captures the next chord; Esc cancels and restores the prior binding. |
| Selected / checked | Not applicable. |
| Disabled | 45% opacity from the framework's generic disabled layer; cannot arm. |
| Invalid | `Destructive` border when the captured chord collides with an existing binding or violates chord-required; the offending caps tint `Destructive`. The message ("Ctrl+S is already used by Save.", "Add Ctrl or Alt to this shortcut.") is exposed as `ConflictMessage` / `RejectionMessage` for a hosting `Field` to show. |

### Motion

- The record dot pulses (opacity 1 → 0.4 → 1, 1200ms) *only* while listening. It is the one sanctioned loop here because
  it signals a live capture (causality), and it stops the instant a chord commits or recording cancels.
- Committing a chord and clearing the binding both apply at once; the caps and the placeholder swap with no animation.
- Reduced motion: the dot holds static at full opacity.

### Content & copy

- Placeholder: "Press a shortcut" (empty), "Listening…" (armed, nothing held yet).
- Use Windows key names and the §8 arrow glyphs: `Ctrl`, `Alt`, `Shift`, `Enter`, `Esc`, `F1`–`F12`, ↑ ↓ ← →.
  Single letters render uppercase. The Win key is not recorded: the Windows shell intercepts most Win chords before an
  app sees them.
- The conflict message names the owner: "Ctrl+Shift+P is already used by Command palette." The control exposes the text
  as `ConflictMessage` and paints the Invalid border and tinted caps; the hosting `Field` shows the message.

### Keyboard & accessibility

- Tab focuses the well as one stop. Enter/Space arms recording; the next chord commits; Esc cancels recording (while
  idle it is left to the window as for any control); Delete/Backspace removes the binding.
- A host's own "Record" button may call `StartRecording()`; the control moves keyboard focus to itself first, because only
  the focused control receives the keys.
- While recording, the control swallows all key input — including Tab and Enter, which are legal chord parts — until a
  non-modifier commits or Esc cancels; document that Tab will not move focus mid-record.
- The conflict state pairs the `Destructive` border with the `ConflictMessage` for the hosting `Field` (never color
  alone).
- Caps meet contrast as normal `Kbd`; the record dot is paired with the "Listening…" text so the state is not
  motion-only.

### Do / Don't

- **Do** render captured keys as `Kbd` caps. **Don't** show raw scan codes or "17+16+80".
- **Do** require a modifier for global shortcuts. **Don't** let a bare letter become an app-wide binding.
- **Do** surface conflicts with the owner's name. **Don't** silently overwrite an existing binding.
- **Do** swallow input while recording. **Don't** let Tab escape mid-capture and strand a half-chord.
- **Do** offer a clear affordance. **Don't** force the user to record a "None" to unbind.

### D2D notes

- Reuse the `Kbd` cap renderer (`SurfaceRaised` rounded rect, 1px `Border`, inside-bottom depth hairline) for each cap,
  and measure the chord width before painting so the well never reflows mid-commit.
- The record dot is a filled circle on the `FrameScheduler` only while listening — unsubscribe on commit or cancel; a
  leaked pulsing dot reads as a hung capture.
- Pixel-snap each cap so the "+" separators and caps share one baseline.
- Raw key capture is a message-loop concern (`WM_KEYDOWN`/`WM_SYSKEYDOWN` with modifier state), not a paint concern; the
  control only renders the resolved chord.

### Departures from this spec

- No Busy state and no spinner: the control has no async validation hook.
- No "Remove shortcut" tooltip on the clear (×).
- No `Primary` capture hairline while recording; the `BorderFocus` border and the pulsing dot signal capture.
- No Pressed fill, and no arm-on-release: a click arms recording on mouse-down, and a press on the × clears on
  mouse-down.
- The border is `BorderFocus` only while recording, not for focus alone; keyboard focus shows the focus ring.
- The keyboard glyph at rest is `ForegroundSubtle`, not `ForegroundMuted`.
- No Pop on commit and no 90ms caps fade on clear: both apply at once.
- A disabled input keeps the `Border` colour and dims with the generic 45% layer; it does not switch to `BorderSubtle`.
- Esc while idle is not handled by the control, so it does not clear focus.
- The binding is not announced as text: the framework has no accessibility provider, so a screen reader does not read
  "Current shortcut: …".

## Field

### Purpose & when to use
The form scaffold: label + control + hint/error in one vertical unit. Every text-input control in a form lives inside
a Field. Do NOT use it around controls that carry their own label (Checkbox, ToggleSwitch with trailing text) or for
freestanding toolbar inputs (a toolbar search box needs no label strip).

### Anatomy
- **Label**: Emphasis 14px / 600 `Foreground`, sentence case. Required marker: a `Destructive` `*` with a hairline
  `SpacingXs` gap after the label text (glyph + color, so meaning is not color-alone).
- **Label → control gap**: `SpacingSm` (8px).
- **Control**: any control from this category (or Select/DatePicker et al.).
- **Footer strip**: Small 12px, reserved-height row below the control with a `SpacingXs` (4px) gap. Carries the
  **hint** (`ForegroundMuted`) or the **error** (`Destructive` text + 16px `circle-alert` glyph, `SpacingXs` gap,
  glyph top-aligned to the first text line). **Error replaces hint** in the same reserved strip — validation never
  moves the layout below it.
- **Field → field gap** in a form stack: `SpacingLg` (16px).

### Variants & sizes
- **Orientation** — `Vertical` (default) stacks the label above the input. `Horizontal` moves the label into a
  fixed or auto-measured left column beside the input (`LabelWidth`); `LabelAlign` (`Start`/`Center`) sets the
  label's vertical placement within that column, defaulting to `Center` in `Horizontal` mode and `Start` in
  `Vertical` mode — set it explicitly to pin a choice across an orientation change. `Center` is measured against
  the input's own arranged height, not Field's padded content box, so a Field stretched taller by its parent
  still centres the label on the input it labels rather than on the taller box. `Start` remains available and is
  the right choice for a multi-line input (a Textarea), where centring would look wrong. `LabelTextAlign`
  (`Left`/`Center`/`Right`, default `Left`) sets the label's horizontal alignment within the label strip in
  either orientation, independently of `LabelAlign`.
- **Optional marker** — for forms where most fields are required, flip the convention: mark optional ones with a
  `ForegroundSubtle` Small "(optional)" suffix instead of starring everything.
- The footer strip is always reserved once a hint or the possibility of an error exists; fields with neither may omit it.

### States
Field itself is not interactive; it *reflects* its control's states:

| State | Recipe |
|---|---|
| Rest | Label `Foreground`, hint `ForegroundMuted`. |
| Hover / Pressed / Selected / Busy | N/A on the wrapper — states belong to the inner control. |
| Focus-visible | No ring on the Field; the inner control shows its own. The label does not change color on focus (accent labels on focus create a page full of teal while tabbing). |
| Disabled | Label and hint join the control at 45% opacity. |
| Invalid | Error text + icon in the footer strip; the inner control simultaneously shows its `Destructive` border. The two must always toggle together — a red border with no message is a bug, and vice versa. |

### Motion
- Hint → error swap: 90ms cross-fade in the reserved strip; no height animation because there is no height change.
- No motion on the label, ever.

### Content & copy
- Labels are nouns or noun phrases, sentence case, no terminal colon, no period: "Email address", "Timeout (seconds)".
- Hints are one sentence of format/constraint guidance: "Up to 40 characters." Hints end with a period; labels never do.
- Errors say what happened and what to do next, no apology, no blame: "Enter a valid email address", not
  "Invalid input!" — and they never restate the label.
- Validate on blur or submit, not per keystroke (except relaxing an existing error the moment it is fixed).

### Keyboard & accessibility
- Clicking the label focuses the control (label-as-target, matching platform expectations); the label itself is not a tab stop.
- The error's icon + text pairing satisfies the never-color-alone rule; error text at Small 12px `Destructive` on the
  page surface meets the 4.5:1 obligation in both themes.
- Tab order flows field-by-field in visual order; the footer strip contains no focusable content (a "Forgot password?"
  link is a sibling of the Field, not its hint).

### Do / Don't
- **Do** reserve the footer strip. **Don't** let an appearing error shove the rest of the form down.
- **Do** relax errors as soon as the fix lands. **Don't** wait for the next blur to remove a resolved error.
- **Do** use "(optional)" in mostly-required forms. **Don't** star 12 of 13 fields.
- **Do** put constraints in the hint. **Don't** hide format rules inside the placeholder.

### D2D notes
- Label, hint, and error are painted strips (no child text controls); use one measurement API per strip and the reserved
  heights derived from the type scale (14px and 12px lines at ~1.4) so strips never resize.
- The error icon shares the text's `Destructive` brush — one brush, two draw calls.
- Nothing in Field animates per-frame; the hint/error cross-fade is a one-shot transition and must not leave a ticking effect registered.
