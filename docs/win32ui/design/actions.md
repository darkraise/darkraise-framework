# Actions - design spec

Actions are the controls that make things happen: buttons commit work, toggles hold a pressed state, switches flip a
setting, swaps flip a face. They are the most-repeated interactive shapes in the system, so they carry the state
contract of [design-system §6](../design-system.md) with zero deviation and share these rules: all action controls sit
flat on their host surface — **no shadows** (§1.2: shadows mean float, and actions do not float); all use
`RadiusButton` geometry (follows `RadiusMd`, ramps to pill at the Pill axis, clamped to `min(w,h)/2` before D2D); all
labels are sentence case, verb-first where they name an action; all reach the full keyboard contract of §10; and all
state changes recolor fill/border/foreground only — geometry never shifts on hover or press. When the OS disables
animations, every duration below drops to 0 except the loading spinner.

## Button

### Purpose & when to use

The single-shot action: click, something happens, the button returns to rest. Use for commands, form submission, and
dialog confirmation. Do NOT use a Button for a persistent on/off state (use `Toggle` or `ToggleSwitch`), for choosing
one of several exclusive options (use `SegmentedControl`), or for navigation that merely changes the visible page
without side effects (use Sidebar/TabControl items).

### Anatomy

1. **Container** — rounded rect, `RadiusButton`, height fixed by size token (never grows with content), width =
   content + horizontal padding, minimum text-button width 2 × `Cell` (64px).
2. **Label** — single line, weight 600, vertically centered, never wraps and never truncates: the layout must grant
   the measured width.
3. **Icon (optional)** — 16px Lucide glyph, stroke 2px, color always equal to the label color, separated from the
   label by `SpacingSm` (8). Leading by default; trailing only for directional cues (chevron-down = opens menu,
   arrow-right = advances a flow).
4. **Focus ring** — 1px `BorderFocus` outline + 3px accent halo at 25% alpha outside the bounds (§6), drawn outside
   the box so geometry never changes.

Icon + label are centered as one group inside the padded content box; icon-only buttons are exact squares (width =
height = the size token) with the glyph centered.

### Variants & sizes

| Variant     | Rest recipe                                                | Use case |
|-------------|------------------------------------------------------------|----------|
| Primary     | Solid `Primary` fill, `Primary.Foreground` label, no border   | The one main action of a view/dialog — at most one per surface region |
| Secondary   | `SurfaceRaised` fill, 1px `Border`, `Foreground` label | The default button; peer actions, dialog "Cancel" |
| Ghost       | No fill, no border; `Foreground` label (`ForegroundMuted` glyph when icon-only) | Low-emphasis actions inside toolbars, cards, rows |
| Destructive | Solid `Destructive` fill, `Destructive.Foreground` label      | Irreversible acts (delete, revoke); pair with a confirm dialog; one per region |
| Outline     | No fill; a 1px `Primary`-tinted border (the §3.6 `AccentBorder` idiom), `Foreground` label | Accented but quiet: signals the accent tone without a solid fill — a step between Secondary and Primary |

Sizes (icon stays 16px at every size per §8):

| Size | Height (token)          | Horizontal padding | Label type step   |
|------|-------------------------|--------------------|-------------------|
| sm   | `CellSm` (24)           | `SpacingSm` (8)    | Small 12px / 600  |
| md   | `Cell` (32) — default   | `SpacingMd` (12)   | Body 13px / 600   |
| lg   | `CellLg` (40)           | `SpacingLg` (16)   | Emphasis 14px / 600 |

### States

| State | Primary | Secondary | Ghost | Destructive | Outline |
|-------|---------|-----------|-------|-------------|--------|
| Rest | `Primary` / on-color | `SurfaceRaised` + `Border` | transparent | `Destructive` / on-color | transparent + 1px `Primary`-tinted border / `Foreground` |
| Hover | `Primary.Hover` | `Surface2` + `BorderHover` | `Surface1` (one visible step above host; `Surface3` on `SurfaceOverlay` hosts per §3.1) | `Destructive.Hover` | `Surface3` wash; border saturates toward `Primary.Base` |
| Pressed | `Primary.Pressed` | `Surface3` + `BorderHover` | `Surface2` (`Surface3`+1 on overlay hosts) | `Destructive.Pressed` | `BorderHover` fill |
| Focus-visible | ring + halo per §6 on top of the current fill state (all variants); a Primary, Destructive or Warning fill, which is its own ring colour, takes a 1 px ring in its on-colour one pixel inside the edge (selection.md) | | | | |
| Disabled | fill + label at 45% opacity; borders drop to `BorderSubtle`; no hover/press; default cursor. Under `DisabledPrimaryLook.Neutral`, Primary: `Surface2` + `BorderHover` / `ForegroundMuted` at full opacity | | | | |
| Invalid | N/A — buttons are never invalid; validation belongs to the input that failed | | | | |
| Busy | width locks to the pre-loading measurement, content swaps to a centered 16px `Spinner` tinted the label color; clicks/Enter/Space ignored; focus preserved (§6) | | | | |

### Motion

Hover fill fades 90ms in / 140ms out; pressed fill applies instantly (0ms) and releases over 90ms (§7 micro). The
loading spinner is the only permitted looping motion. No scale, no translate, ever.

### Content & copy

Labels name the result: "Save changes", "Delete 3 files" — never "OK"/"Submit"/"Yes". Verb-first, 1–3 words, target
≤ 24 characters; if a label needs more, the action needs a better name. Ellipsis (…) only when the button opens a
dialog needing further input ("Rename…"). Icon-only buttons require a tooltip naming the action ("Copy path"). While
busy there is no label — the spinner is the message.

### Keyboard & accessibility

Tab reaches every enabled button in visual order; Space activates on key-up, Enter on key-down; Esc while pressed
cancels the press without firing. Focus ring appears only for keyboard focus, never on click. Contrast: every
label/fill pairing in the table above meets ≥ 4.5:1 from the token palette; the Outline variant keeps its label on
`Foreground` (not the accent) so its text contrast is preset-independent, while its `Primary`-tinted border must still
clear the 3:1 non-text floor against every host surface whenever an accent preset is added.

### Do / Don't

- **Do** keep exactly one Primary button per view region. **Don't** line up two solid-accent buttons and make the user guess.
- **Do** use Secondary as the default variant. **Don't** reach for Ghost just because a screen "feels busy" — Ghost is for
  chrome-adjacent actions, not for demoting real work.
- **Do** pair Destructive with a confirmation dialog whose confirm button restates the verb. **Don't** style a cancel action
  as Destructive — red means data loss, not "closes something".
- **Do** lock the width during loading. **Don't** let a button shrink to spinner-width and shift its row.
- **Do** give icon-only buttons tooltips. **Don't** add decorative icons to every label — an icon must add meaning.

### D2D notes

Buttons cast no shadow — the fill/hairline alone defines the button. Clamp `RadiusButton` to
`min(w,h)/2` before D2D (pill axis). Cache the label measurement per text+size (one measurement API only — weight-600
text must be measured with the same style flag it is drawn with, §11). The focus halo draws outside bounds, so the
parent must not clip the 3px overdraw. Hover/press fades run through `TransitionEngine` and must stop when settled.

## ButtonGroup

### Purpose & when to use

A horizontal row of related, independent buttons fused into one bar: pagination clusters (`◀ 1 2 3 ▶`), compact
toolbars of peer commands. Every segment fires its own command. Do NOT use it for mutually exclusive selection — that
is `SegmentedControl` (which keeps a selected fill); do NOT use it for persistent pressed states — attach `Toggle`s in
a plain Stack instead; and do NOT use it for a default action paired with a menu of alternates — use `SplitButton`
(a default action fused with a `DropdownMenu`), not a hand-mixed group.

### Anatomy

1. **Segments** — 2+ Buttons at the same size token, laid out horizontally with **0 gap**.
2. **Shared dividers** — every interior seam carries exactly one 1px hairline, never two. Bordered variants
   (Secondary, Outline) get theirs for free: adjacent segment borders collapse into a single `Border` divider
   (never 2px of doubled border). The solid-fill variants (Primary, Destructive, Warning) have no border to
   collapse, so the group **paints** the hairline instead — the variant's own on-color foreground at 25% alpha,
   drawn over the fill after the segments. Ghost is the one seamless case: with no fill there is nothing for a
   hairline to sit on, and its hover washes already separate the segments.
3. **Outer silhouette** — one rounded rect: the first segment rounds only its left corners and the last only its right
   corners at `RadiusButton`; inner corners are 0. The group reads as one object with seams.

Group height = the shared size token (`CellSm`/`Cell`/`CellLg`); segment padding follows the Button size table.

### Variants & sizes

All segments share one variant and one size — Secondary is the default and the generally recommended variant.
Ghost groups are allowed inside toolbars on `SurfaceHeader`. The solid-fill variants (Primary, Destructive,
Warning) are permitted and draw painted seams per Anatomy #2, but stay subject to the Button rule of at most one
solid-accent region: use them for a genuinely peer-command bar (Undo/Redo), not to stack emphasis. A
default-action-plus-menu is not a ButtonGroup variant; use `SplitButton` (a default action fused with a `DropdownMenu`) instead.

### States

Each segment runs the full Button state matrix independently; hover and pressed fills stop at the shared divider (the
divider itself never recolors). Focus-visible: the focused segment draws its own ring + halo and must render above its
neighbors (z-order bump) so the halo is not clipped by the adjacent segment. Disabled can apply per-segment (that
segment at 45% opacity) or to the whole group; a disabled segment's dividers dim with it — a collapsed **border**
divider drops to `BorderSubtle`, a **painted** seam carries the same 45% into its own alpha (it is drawn outside the
segment's opacity layer, so it would otherwise stay at full strength beside a dimmed pair). A neutral disabled Primary
(`DisabledPrimaryLook.Neutral`) divides with its own undimmed `BorderHover` outline. Invalid: N/A. Busy: only
the acting segment swaps to a spinner; siblings stay live unless the operation demands the whole group lock.

### Motion

Identical to Button (90ms hover in / 140ms out, instant press). No group-level motion — the group is a layout, not an
animated object.

### Content & copy

Segment labels follow Button voice; inside a group prefer 1 word or icon-only per segment ("Copy", "Cut", "Paste").

### Keyboard & accessibility

Each segment is its own tab stop in visual order (they are independent actions, not one composite widget). Left/Right
arrows additionally move focus between segments as a convenience. Space/Enter activate the focused segment. The 0-gap
layout is exempt from the ≥ 4px target-separation rule because the 1px divider plus distinct hover fills provide the
separation cue; each segment still meets the 24×24px minimum target.

### Do / Don't

- **Do** keep all segments the same size and variant. **Don't** mix Ghost and Secondary in one bar.
- **Do** give every interior seam exactly one hairline — collapsed from the borders where they exist, painted where
  they do not. **Don't** butt two full-bordered buttons and ship a 2px seam, and **don't** paint a seam on top of a
  collapsed border either — that is the same doubling from the other direction.
- **Do** use `SegmentedControl` when exactly one option stays selected. **Don't** fake selection in a ButtonGroup with a
  hand-rolled pressed fill.
- **Do** bump the focused segment's z-order. **Don't** let a neighbor clip the focus halo.

### D2D notes

Per-corner radii are required (outer corners `RadiusButton`, inner 0) — build the segment silhouettes as path
geometry or per-corner rounded rects; a uniform-radius shortcut is not acceptable for this control. Overlap children
by 1px (or suppress leading borders) so bordered dividers are single hairlines, pixel-snapped. For a **collapsed
border** that snap is not the call site's job: the per-corner `DrawRoundedRect` overload insets its own bounds and
radii by half the stroke width, mirroring what the Direct2D backend already does for the uniform rect primitives, so
the segment border lands inside one device pixel column. Do not add an `x + 0.5` there — it would inset twice and put
the hairline back across two columns. Painted seams (the solid-fill variants) run in the group's own foreground pass,
after every segment including the hover/press z-order bump — the 1px overlap means a hovered segment's fill covers
its neighbor's first column, and the seam drawn on top is what caps it. Snap each **painted** seam to the shared
column (stroke centered at `x + 0.5`) so it lands on one pixel instead of straddling two; that one is the call site's
job, because a line has no bounds to inset from and `DrawLine` passes its endpoints through untouched. The focused
segment's halo needs 3px of unclipped overdraw above its siblings.

## SplitButton

_Status: shipped (`SplitButton`, `View.SplitButton`)._

### Purpose & when to use

One default action fused to a menu of related alternates: **Save** with **Save As…** / **Save All** behind a chevron;
**Run** with **Run Without Debugging** / **Profile**. Use it when a command has one obvious primary path plus a small
set of variants that would clutter the surface as separate buttons. NOT a ButtonGroup (whose segments are independent
peers), NOT a plain Button-with-menu where the button only opens the menu (that is a DropdownMenu trigger — a
SplitButton's main segment *acts* on click, it does not open the menu).

### Anatomy

1. **Action segment** — a full Button (label, optional leading icon) that runs the default command on click. Rounds
   only its left corners at `RadiusButton`; right corners 0.
2. **Divider** — a single 1px translucent on-color hairline — `Primary.Foreground` at 25% alpha — so it
   stays visible on the shared accent (`Border` on Secondary).
3. **Chevron segment** — a narrow icon-only segment (chevron-down, 16px, `CellSm`/`Cell`/`CellLg` wide to match height)
   that opens a `DropdownMenu`. Rounds only its right corners; left corners 0.

The two segments read as one fused silhouette with a seam, exactly like a two-segment ButtonGroup, but the roles are
fixed (act / reveal) rather than peer.

### Variants & sizes

- **Primary** (default) — the action segment carries the solid accent fill; the most common form, since a split button
  usually fronts a page's main verb.
- **Secondary** — bordered/tonal, for a split action that is prominent but not the page's primary CTA.
- Sizes `sm` / `md` / `lg` map to `CellSm` / `Cell` / `CellLg`, both segments sharing the token. No Ghost, Subtle, or
  Destructive SplitButton — a destructive default action paired with a menu is a trap; use a plain Button plus a
  separate menu.

### States

The action segment runs the full Button state matrix (rest / hover / pressed / disabled / busy). The chevron segment
runs its own hover and pressed independently, so hovering the chevron does not light the action segment and vice versa;
the divider never recolors. **Open**: while the DropdownMenu is open the chevron segment holds its pressed fill so the
pair reads as active. **Busy**: the action segment swaps its content to a Spinner while the chevron stays live (you can
still pick an alternate mid-run); an operation that must lock the whole control also sets `Enabled = false`.
**Disabled**: always whole-control. `Enabled = false` disables both segments, closes an open menu and releases the
chevron's held pressed fill; a live chevron over a disabled action is not shipped (the action segment has no separate
enabled state). Focus-visible: each segment draws its own ring + halo and bumps z-order so the halo is not clipped by
its neighbor.

### Motion

Segment hover/press identical to Button (90ms in / 140ms out, instant press). The chevron's DropdownMenu uses the
standard menu Pop (180ms in / 110ms out) placed `BottomEnd` of the whole control so the panel's right edge aligns with
the chevron. Reduced motion: instant.

### Content & copy

The action segment names the default action as a plain Button would ("Save", "Run", "Export"). The chevron has no
label; its tooltip names the reveal ("More save options"). Menu rows follow DropdownMenu copy rules — verb phrases,
ellipsis for dialog-openers — and the first row is *not* a duplicate of the default action (the main segment already
is that action).

### Keyboard & accessibility

Two tab stops in reading order: action segment first, then chevron. Space/Enter on the action fires the default;
Space/Enter or Down/Alt+Down on the chevron opens the menu; Down then highlights its first row (DropdownMenu has no keyboard-open highlight); inside, DropdownMenu's key
map applies; Esc closes the menu and returns focus to the chevron. The 0-gap seam is exempt from the ≥ 4px
target-separation rule (1px divider + distinct hover fills carry the cue); each segment still meets the 24×24px
minimum target, so the chevron segment is never narrower than `CellSm`.

### Do / Don't

- **Do** make the main segment *act* on click. **Don't** ship a "split button" whose main segment only opens the menu.
- **Do** keep the default action out of the dropdown. **Don't** repeat "Save" as the first menu row under a "Save" segment.
- **Do** use an on-color hairline (`Primary.Foreground` at 25% alpha) for the divider on a Primary fill. **Don't** let the seam vanish into the accent.
- **Do** reserve SplitButton for one-primary-plus-variants. **Don't** use it for a row of peer commands (that is ButtonGroup).

### D2D notes

Per-corner radii as ButtonGroup (action left-rounded, chevron right-rounded, inner corners 0) — path geometry or
per-corner rounded rects, no uniform-radius shortcut. The divider is a single pixel-snapped hairline drawn once, a
translucent on-color hairline (`Primary.Foreground` at 25% alpha) so it survives on the solid accent. Anchor the DropdownMenu to the whole-control
rect's `BottomEnd`, not the chevron alone, so the panel does not drift left of the action segment. Each segment's
focus halo needs 3px of unclipped overdraw above its neighbor.

## Toggle

### Purpose & when to use

A button that stays pressed: tool and mode state in toolbars (bold/italic, grid snap, filter on), panel visibility
switches. State is the point; the click's effect is visible in the toggle itself. Do NOT use it for a setting in a
form or settings page (use `ToggleSwitch` — its shape says "setting"), nor for one-of-N mode selection (use
`SegmentedControl`), nor for a one-shot command (use Button).

### Anatomy

1. **Container** — rounded rect, `RadiusButton`, square when icon-only (width = height = size token); with text,
   horizontal padding `SpacingMd` (12).
2. **Glyph** — 16px icon, and/or a Body 13px / 600 label with `SpacingSm` (8) icon-text gap.
3. **Focus ring** — standard §6 ring + halo.
4. **Optional hosted content** — a display-only child (e.g. a `Swap`) rendered instead of icon/text; it is not
   hit-testable and not focusable — the Toggle owns input and drives the child's state.

Sizes: **sm** `CellSm` (24) for toolbar rows, **md** `Cell` (32) default. No lg — a prominent stateful control at
40px is a `ToggleSwitch` with a label, not a bigger Toggle.

### States

Checked follows the §3.4 binary rule: **solid `Primary` fill + on-color glyph** — not `SelectionFill`, which is
reserved for list items.

| State | Unchecked | Checked |
|-------|-----------|---------|
| Rest | transparent fill, no border; `ForegroundMuted` glyph (icon-only) / `Foreground` label | `Primary` fill, `Primary.Foreground` glyph+label |
| Hover | `Surface1` fill (`Surface3` on overlay hosts, §3.1); glyph rises to `Foreground` | `Primary.Hover` |
| Pressed | `Surface2` fill | `Primary.Pressed` |
| Focus-visible | §6 ring + halo over the current fill | same |
| Disabled | 45% opacity, no response; a checked disabled toggle keeps its accent fill (state must stay readable) at 45% | same |
| Invalid | N/A | |
| Busy | N/A — toggles flip synchronously; async settings belong to ToggleSwitch | |

### Motion

Hover 90ms in / 140ms out; press instant. The rest↔checked fill crossfades over 150ms (§7 state). When hosting a
`Swap`, the Swap's own 150ms content transition plays in sync with the fill change — one gesture, one beat.

### Content & copy

The label/tooltip names the property, constant across states: "Bold", "Grid snap" — never alternating "Mute"/"Unmute"
(the fill communicates state; a flipping label makes the pressed reading ambiguous). Icon-only toggles require a
tooltip. Labels ≤ 2 words.

### Keyboard & accessibility

Tab focuses; Space and Enter toggle. Because there is no UIA pressed-state exposure, the visual delta must not rely on
hue alone: unchecked = no fill, checked = solid fill — a luminance change readable in grayscale, satisfying §10.
On-color glyph contrast over `Primary` is guaranteed by the palette across accent presets.

### Do / Don't

- **Do** use solid `Primary` for checked. **Don't** use `SelectionFill` — at toolbar sizes the 14% wash reads as hover, not state.
- **Do** keep the tooltip constant. **Don't** flip the tooltip verb with the state.
- **Do** group related toggles with `SpacingXs` (4) gaps in toolbars. **Don't** fuse toggles into a ButtonGroup — fused
  segments imply exclusivity.
- **Do** host a `Swap` for two-faced toggles (sun/moon). **Don't** make the hosted content hit-testable — the Toggle owns
  the click.

### D2D notes

The checked fill crossfade runs through `TransitionEngine` — invalidate box style, don't relayout (size is constant by
design). Hosted content is a visual node outside the hit-test tree; set its `OwnerWindow` so any `IFrameTickable`
inside keeps ticking. Same halo-overdraw and radius-clamp rules as Button.

## ToggleSwitch

### Purpose & when to use

The on/off control for settings that apply immediately: preferences pages, panel option rows, feature flags. Its
slider shape universally reads "setting", so it carries that meaning exclusively. Do NOT use it for choices submitted
later with a form (use `CheckBox` — switch implies instant effect), for tool state in toolbars (use `Toggle`), or for
anything with more than two states.

### Anatomy

1. **Track** — pill (radius = height/2) 44×24px; height aligns to `CellSm` so switch rows sit on the standard grid.
2. **Thumb** — 18px circle inset 3px from the track edge; travel distance 20px (left = off, right = on).
3. **Label (optional)** — Body 13px `Foreground`, trailing, gap `SpacingSm` (8) from the track, vertically centered.
4. **Focus ring** — §6 ring + halo drawn around the **track only**, following the pill radius; never around the label.

The overall control row is `Cell` (32) tall; the track centers vertically. Hit target: track + label are clickable;
stretch space beyond the label's text is not (prevents accidental toggles on full-width rows).

### Variants & sizes

One size, one shape — no sm/lg (a smaller switch fails the 24px target rule; a bigger one is decoration). The only
variant axis is with/without label. Label-less switches inside table rows require a tooltip naming the setting.

### States

| State | Off | On |
|-------|-----|-----|
| Rest | track `SurfaceSunken` + 1px `Border`; thumb `ForegroundMuted` | track solid `Primary`, no border (the accent fill is the edge); thumb `Primary.Foreground` |
| Hover | track `Surface1` + `BorderHover` | track `Primary.Hover` |
| Pressed | track `Surface2` | track `Primary.Pressed` |
| Focus-visible | §6 ring + halo around the track pill | same |
| Disabled | whole control at 45% opacity; border drops to `BorderSubtle`; an "on" disabled switch keeps its accent so state stays legible | same |
| Invalid | N/A — a switch cannot hold an invalid value; requirement errors belong to CheckBox in forms | |
| Busy | for async settings the owning view disables the switch while applying and reverts `IsOn` on failure; the switch itself shows no spinner | |

### Motion

The thumb translates its 20px travel over 150ms ease-in-out (§7 "switch thumb"); the track color crossfades over the
same 150ms so fill and position land together. No thumb squash/stretch. First layout snaps to the current state with
no animation.

### Content & copy

Labels name the thing being switched so that "on" plainly means yes: "Automatic updates", "Sound effects" — never
negated ("Disable telemetry") and never verb-phrased ("Turn on sound"). ≤ 4 words; longer explanations go in a
`ForegroundMuted` description line owned by the settings row, not by the switch.

### Keyboard & accessibility

Tab focuses the switch; Space and Enter toggle. Left arrow sets off, Right arrow sets on (absolute, not relative —
matches the thumb's spatial metaphor). State is encoded by both thumb position and track luminance (sunken-dark vs
solid accent), so it survives grayscale per §10. `Primary.Foreground` on `Primary` and `ForegroundMuted` on
`SurfaceSunken` both clear 3:1 glyph contrast from the palette.

### Do / Don't

- **Do** apply the change the instant the thumb lands. **Don't** put a switch next to a "Save" button — that is a CheckBox.
- **Do** make the label clickable. **Don't** make the entire stretched row clickable past the label.
- **Do** keep one switch size everywhere. **Don't** shrink switches to cram a settings list — use denser rows instead.
- **Do** revert the thumb if an async apply fails, with a toast explaining why. **Don't** leave the switch showing a state
  the system never reached.

### D2D notes

Pill radius = height/2 — clamp before D2D (§5). Thumb animation is per-frame via `FrameScheduler` and must deregister
when settled (§11 budget: continuous effects stop when idle). Pixel-snap the 1px off-state track border; the thumb
circle itself is geometry, not a shadowed layer — no thumb shadow. The focus halo needs 3px unclipped overdraw around
the track.

## Swap

### Purpose & when to use

A two-faced control whose content IS its state: sun/moon theme buttons, play/pause, expand/collapse glyphs. Clicking
flips `IsOn` and transitions `OffContent` ↔ `OnContent`. Use it wherever the two faces are self-explanatory at a
glance. Do NOT use it when state needs the checked-fill treatment (host the Swap inside a `Toggle`, which supplies the
accent chrome), for settings rows (use `ToggleSwitch`), or purely decoratively (motion must confirm a user action, §1.4).

### Anatomy

1. **Container** — square, `Cell` (32) default (`CellSm` 24 in toolbars), `RadiusButton`.
2. **Two faces** — `OffContent` and `OnContent`, typically 16px icons, overlaid at the container center; exactly one
   fully visible at rest.
3. **Chrome (by variant)** — see below.
4. **Focus ring** — standard §6 ring + halo.

Faces are display-only visual nodes: not hit-testable, not focusable; the Swap owns input and focus.

### Variants & sizes

| Variant | Rest chrome | Use case |
|---------|-------------|----------|
| Default | none — bare glyph | inside a `Toggle` host, or in dense chrome where a wash would add noise |
| Outlined | 1px `Border` | standalone in headers/toolbars needing a visible affordance |
| Filled | `Surface3` fill, no border (deepens on hover) | standalone on `SurfaceBase` where it must read as a button |

Face content larger than an icon (short labels like "Follow"/"Following") is allowed; the container then sizes to the
larger face plus Button md padding, and both faces reserve that footprint so the flip never resizes the control.

### States

Swap is the sanctioned exception to the §3.4 checked-fill rule: its state lives in the visible face, so it takes **no
accent fill** in either state — if the design needs the accent, wrap it in a Toggle.

| State | Recipe |
|-------|--------|
| Rest | per-variant chrome; face glyph `ForegroundMuted` (icon) / `Foreground` (text face) |
| Hover | Default/Outlined: one visible surface step up (`Surface1` on base, `Surface3` on overlay hosts, §3.1); Filled: fill deepens one step to `BorderHover`; the Outlined variant keeps its 1px `Border`; glyph rises to `Foreground` |
| Pressed | one further surface step, instant |
| Focus-visible | §6 ring + halo |
| Checked (`IsOn`) | expressed only by which face shows — no fill change |
| Disabled | 45% opacity, no response |
| Invalid / Busy | N/A |

### Motion

Face transition runs 150ms (§7 state), entrance ease-out / exit ease-in, both faces animating simultaneously about the
control center. Modes: **Fade** (default, pure crossfade), **Scale** (outgoing shrinks to 0.9 fading, incoming grows
from 0.9), **Rotate** (outgoing rotates −45° fading, incoming from +45° — ideal for sun/moon), **Flip** (horizontal
squash through 0 width at the midpoint). Pick one mode per app context and keep it; alternating modes reads as broken.

### Content & copy

The two faces must be antonyms readable without labels (play/pause, sun/moon, volume/volume-off). The tooltip names
what the next click does and updates with state: "Switch to dark theme" ↔ "Switch to light theme" (unlike Toggle, the
face already shows current state, so the tooltip is free to name the action). Text faces ≤ 2 words each.

### Keyboard & accessibility

Tab focuses; Space and Enter flip. Because state is content-encoded, both faces must meet glyph contrast (≥ 3:1) at
their rest color; never draw a face in `Border*`/`Surface*` tones (§3.2). The two faces must differ in shape, not just
color, so the flip is legible in grayscale.

### Do / Don't

- **Do** use universally-paired glyphs. **Don't** swap between two abstract icons the user must learn.
- **Do** keep both faces the same footprint. **Don't** let the container resize mid-flip.
- **Do** wrap a Swap in a Toggle when you need checked chrome. **Don't** bolt an accent fill onto the Swap itself.
- **Do** update the tooltip to name the next action. **Don't** leave a stale tooltip contradicting the visible face.

### D2D notes

Two overlaid visual nodes, each with independent opacity + transform — required because a single shared child effect
cannot animate both faces oppositely. Rotate/Scale pivot about the control center in **world space** via
`TransformPoint` (D2D post-multiplies transforms; local-coord pivots drift). The `FrameScheduler` registration must
end when `t` settles at 0 or 1; the first frame after attach snaps without animating. Clip faces to the rounded
container during Flip so squashed content never bleeds past the chrome.
