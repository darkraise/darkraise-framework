# Status & indicators - design spec

Status controls answer "what is the state of this thing?" at a glance — they annotate content rather than being content.
Everything in this category except `NotificationBell` is **read-only**: no hover feedback, no cursor change, no focus stop.
Shared rules: semantic color is never the only signal (pair it with an icon, arrow, or text per §10); the subtle-fill
recipe is always "semantic base at 14% alpha + semantic base as text" (§3.4); indicators inherit the disabled treatment
(45% opacity, §6) from a disabled ancestor instead of defining their own; and the only looping motion permitted here is
explicit progress (Spinner, Skeleton, indeterminate bars) per §7. All sizing steps in this category align to the cell
ladder (`CellSm` 24 / `Cell` 32 / `CellLg` 40) or the type scale so indicators sit flush inside rows they annotate.

## Badge

### Purpose & when to use
A compact, non-interactive label that classifies or counts something: "beta", "3 unread", "failed". Use it inline after
a title, in a table cell, or in overlay mode pinned to a corner of another control (avatar, button, bell). Do NOT use a
badge for removable selections — that is a chip in `TagsInput`. Do NOT use it as a clickable filter — that is a toggle
`Button` or `SegmentedControl`. Do NOT use it for multi-sentence messaging — that is `Alert` or `Banner`.

### Anatomy
- Container: a pill — rounded rect at `RadiusPill` (§3.6, clamped to half the height), height derived from the type
  step (Sm 16px, Md 20px), horizontal padding `SpacingXs` (Sm) / 6px (Md), vertical padding 0 (text is centered in
  the fixed height).
- Text: `Small` 12px weight 600 (Md), `Caption` 11px weight 600 (Sm), single line, vertically centered.
- Optional icon (`Icon`): size-scaled — Sm 12px / Md 14px / Lg 16px, overridable via `IconSize` — with a 6px gap to
  the text and the label's own color. `IconPosition` places it Leading (default) or Trailing.
- Overlay mode: the badge (or an 8px dot when the `Dot` flag is set) straddles the child's edge at one of 8 anchor
  positions (default top-right), centered on the corner, with a 2px ring painted in the host surface token (default
  `SurfaceRaised`) so it separates cleanly from the child. Overlay count badges use pill radius (clamped) so a single
  digit reads as a circle; min-width equals the badge height. The overlay is paint-only and never hit-testable.

### Variants & sizes
`BadgeVariant` has four base variants plus a fixed-hue palette:
- **Default** (`Primary`): the accent badge — solid `Primary` fill + `Primary.Foreground` text. "current", "new".
- **Secondary**: the neutral classifier — `Surface3` fill + `Foreground` text, no border. "draft", "archived".
  (`Surface3`, not `Surface2`, so the pill stays visible inside popovers/menus, §3.1.)
- **Destructive**: solid `Destructive` fill + on-color text — "failed". The one built-in §3.4 semantic variant.
- **Outline**: transparent fill + 1px `Border` + `Foreground` text — a quiet classifier that adds no fill weight.
- **17 fixed-accent hues** — `Red, Orange, Amber, Yellow, Lime, Green, Emerald, Teal, Cyan, Sky, Blue, Indigo, Violet,
  Purple, Fuchsia, Pink, Rose` — each a solid palette fill that stays constant regardless of the app's active accent (a
  green badge stays green under a Blue accent). Light hues (Amber, Yellow, Lime) take dark on-color text; the rest take
  white. Use these to encode a fixed taxonomy (labels, categories) or a semantic that has no built-in variant —
  `Green`/`Amber`/`Sky` stand in for success/warning/info — never a UI *state* the accent owns.
- Sizes (`BadgeSize`): **Sm** for dense grids and tab labels; **Md** (default) everywhere else; **Lg** for prominent
  standalone tags. Overlay count badges use Sm geometry.

### States
- Rest: **Default** = solid `Primary` fill + `Primary.Foreground` text. **Secondary** = `Surface3` fill + `Foreground`
  text, no border. **Destructive** = solid `Destructive` fill + on-color text. **Outline** = transparent + 1px `Border`
  + `Foreground` text. **Fixed hues** = solid palette fill + white (or dark, for Amber/Yellow/Lime) text, no border.
- Hover / pressed / focus-visible / selected: not applicable — badges are never interactive.
- Disabled: inherited from a disabled ancestor only (whole badge at 45% opacity).
- Busy / invalid: not applicable; a "failed" state is just the Destructive variant.

### Motion
None at rest. When a count badge's number changes, cross-fade the text over 90ms (micro). When an overlay badge appears
or disappears, Pop (fade + scale 0.98→1) over 150ms. No looping effects — the ping animation belongs to
`NotificationBell`, not Badge.

### Content & copy
Sentence case, one or two words max ("new", "sync failed" is already the ceiling). Counts cap at "99+". Never end with
punctuation. Never restate what the adjacent text says ("Error: failed" next to a Destructive badge reading "failed").
Empty overlay state: count 0 hides the badge entirely — never render "0".

### Keyboard & accessibility
Not focusable, not in tab order. Text contrast: each solid fill pairs with its on-color text from the token/palette (the
light hues — Amber, Yellow, Lime — switch to dark on-color text so they clear 4.5:1). Because color is not a signal by
itself, every semantic or hue-coded badge must carry a word or icon — a bare colored pill with no text is only legal as
an overlay `Dot`, and then the host control owns the explanation (tooltip or adjacent text).

### Do / Don't
- Do lead with **Secondary** (neutral) for plain status and reserve the accent, Destructive, and hue fills for badges that carry real meaning; a screen of solid colored badges has no hierarchy left.
- Don't put two badges on one row item; pick the single most important classification.
- Do use the Dot flag for "something changed" and a count for "how many" — they answer different questions.
- Don't badge interactive verbs ("retry") — that is a small Button.
- Do keep overlay badges inside an unclipped ancestor; a clipping parent trims the straddling half (renderer cannot fix this).

### D2D notes
Pill radius must be clamped to `min(w,h)/2` before Direct2D (§5). The overlay ring is a stroked circle/rounded-rect in
the host surface color, not a shadow — shadows are banned on badges (§1.2). Overlay paint happens after the child, in
the renderer's overlay layer: the decoration is hoisted out of the badge's own paint bracket and composited above the
bodies of the siblings it sits among, so a neighbour in a tight row does not cover the overhang (a boolean paint-on-top
flag cannot achieve this — it raises whole subtrees, so the neighbouring badge's own body would still land on the pill).
Two things bound how far that layer reaches, and they bound it differently. It runs **at** the nearest ancestor that
clips, transforms or fades its children. It stops **inside** any ancestor whose subtree holds a **visible** window-level
overlay (`ModalDialog`, `Drawer`, `Sheet`, `Toast`) at any depth, which the overhang must never cross: that ancestor
hoists nothing, so each of its children hosts a layer of its own one level down. While such an overlay is on screen the
layer therefore runs in a smaller scope, and a badge and its neighbour arranged as direct siblings of the overlay's own
parent resolve by document order again — unobservable in practice, because the overlay's scrim covers both. A closed,
parked overlay is inert and changes nothing. The clip rule above is unaffected: the layer runs inside the clipping
ancestor's bracket. The overlay adds no layout footprint, so invalidation must include the straddling region outside the
child's bounds.

## Kbd

### Purpose & when to use
An inline keycap that names a keyboard shortcut: in menus' trailing hints, tooltips, command palettes, settings, and
docs text. Use one `Kbd` per key and compose chords. Do NOT use Kbd as an input for capturing a shortcut — that is
`HotkeyInput`. Do NOT use it to style arbitrary code tokens — that is `CodeDisplay` or inline mono text.

### Anatomy
- Cap: rounded rect, `RadiusSm`, `SurfaceRaised` fill, 1px `Border` outline. A second 1px hairline in `BorderSubtle`
  runs along the inside bottom edge — the key's "depth" comes from this hairline, never a shadow.
- Text: Cascadia Mono (§4), `Caption` 11px (Sm) / `Small` 12px (Md), weight 400, `Foreground`, centered both axes.
  Key faces are the single ALL-CAPS exemption in the system (§4): single letters render uppercase ("K").
- Geometry: cap height 18px (Sm) / 20px (Md); horizontal padding `SpacingXs`; min-width equals cap height so
  single-glyph caps are square.
- Chord: caps separated by a "+" glyph in `ForegroundSubtle` at the same type step, with `SpacingXs` on both sides of
  the separator. Sequences (vim-style) separate caps with a plain space (`SpacingXs`), no glyph.

### Variants & sizes
- **Md** (default): tooltips, settings pages, palette hints.
- **Sm**: menu-item trailing hints and dense table cells, where Md would exceed the row's text height.
- No color variants. Kbd is always neutral — a "destructive shortcut" is still just a key.

### States
- Rest: recipe above. Kbd has exactly one state.
- Hover / pressed / focus-visible / selected / invalid / busy: not applicable — never interactive.
- Disabled: 45% opacity inherited from a disabled ancestor (e.g. a disabled menu item's shortcut hint).
- Inside a selected menu item or list row, the cap keeps its own fill; only the text may lift to `Foreground` if it was
  muted by context.

### Motion
None, ever. Keycaps are typographic.

### Content & copy
Windows key names, not symbols: "Ctrl", "Alt", "Shift", "Win", "Esc", "Enter", "Tab", "Space", "Del". Arrows use the
glyph (↑ ↓ ← →). F-keys as "F1"…"F12". One key per cap — "Ctrl+K" is two caps and a separator, never one cap reading
"Ctrl+K". Max cap text length: 5 characters ("Enter", "Space"); anything longer is being misused as a label.

### Keyboard & accessibility
Not focusable, not in tab order. `Foreground` on `SurfaceRaised` meets 4.5:1. A Kbd is a hint, not the only
affordance: the action it references must also exist as a visible menu item or button.

### Do / Don't
- Do write "Ctrl" not "^", "Win" not "⊞" — this is a Windows framework; match the physical keyboard.
- Don't wrap a whole chord in a single cap; per-key caps are what make chords scannable.
- Do use Sm inside 32px menu rows so the cap does not crowd the row's vertical rhythm.
- Don't attach click behavior to Kbd; if users should click it, the surrounding row is the target.
- Do keep chord order canonical: Ctrl, Alt, Shift, Win, then the key.

### D2D notes
The bottom hairline must be pixel-snapped (§11) and drawn inside the border, not as an inset shadow — inset shadows on
inline elements blur at 100% scale and violate the shadow budget. Measure chord width with a single text-measurement
API (§11): mixing measurement of the mono caps and the UI-font separator is the classic tail-clip bug.

## Spinner

### Purpose & when to use
The smallest possible "working…" cue for **indeterminate** waits under a few seconds: inside a button label, next to a
menu item that is fetching, in a toolbar. Use it when the wait has no measurable progress and the layout must not
change. Do NOT use it for determinate progress or anything with a percentage — that is `ProgressBar` or
`CircularProgressBar`. Do NOT use it as a page-level placeholder while content loads — that is `Skeleton`.

### Anatomy
- A single stroked arc spanning 270° (90° gap) of a circle, rotating about its center. No track ring, no fill, no text.
- Sizes: Sm 12px / stroke 2px, Md 16px / stroke 2.5px, Lg 24px / stroke 3px — Md matches the in-control icon size
  (§8) so a Spinner can substitute 1:1 for a 16px icon slot without relayout.
- Gap to adjacent text: `SpacingSm`, matching the icon-to-label gap in buttons.

### Variants & sizes
- **Default** (`Foreground`): the standard spinner — full-strength on the host surface.
- **Primary** (`Primary.Base`): inside content the accent already owns, e.g. next to an accent link.
- **Muted** (`ForegroundMuted`): a quieter cue next to secondary or muted text.
- Sm rides inside `CellSm` rows and menu items; Md is the default (matches the 16px in-control icon size, §8); Lg is the
  ceiling — anything larger should be a `CircularProgressBar` in indeterminate mode.

### States
- Rest (spinning) is the only visual state; a stopped Spinner is removed, never frozen.
- Hover / pressed / focus-visible / selected / invalid: not applicable — never interactive.
- Disabled: a disabled ancestor pauses the animation and applies 45% opacity (a spinning glyph inside a dead control
  lies about liveness).
- Busy: the Spinner *is* the busy state (§6) — hosts keep their footprint and swap content to it.

### Motion
Continuous rotation, one revolution per 1000ms, linear easing (easing on a loop reads as stutter). This is an explicit
progress indicator, so it is exempt from the reduced-motion zeroing (§7) — but when OS animations are off, drop to a
three-dot opacity cycle at 500ms steps if the host chooses, or keep the rotation; never freeze mid-arc.

### Content & copy
The Spinner itself carries no text. Adjacent copy states what is happening in sentence case ending with an ellipsis
only if the phrasing is an ongoing action: "Saving changes…", "Loading projects…". Never "Please wait".

### Keyboard & accessibility
Not focusable. When a Spinner replaces a control's content (busy state), the control keeps keyboard focus and ignores
activation (§6) — focus must not jump away because content swapped. Contrast: Default variant uses `ForegroundMuted`
(≥ 3:1 as a UI glyph); never render a spinner in `Border*`/`Surface*` colors (§3.2).

### Do / Don't
- Do swap a button's 16px icon for an Md spinner during its own async action; keep the label.
- Don't show two spinners in one view region; one cue per wait.
- Do remove the spinner the moment the wait resolves — success is shown by the result, not by a checkmark spinner.
- Don't center a lone Lg spinner in an empty page for content loads; compose a Skeleton instead.
- Do pause spinners in non-visible tabs/overlays; per-frame effects must stop when idle (§11).

### D2D notes
Registered with `FrameScheduler` as a continuous tickable; it must deregister when unparented or hidden (the "continuous
effects stop when idle" budget, §11). The arc is path geometry with round stroke caps; rotation pivots via world-space
`TransformPoint` (§11) — local-coordinate pivots drift. Non-tree hosts (overlays) must set `OwnerWindow` or ticks stop.

## Skeleton

### Purpose & when to use
A placeholder that holds the layout of content still loading: text lines, thumbnails, avatars, whole cards. Use it when
the real content's shape is known and the wait is long enough to paint (> ~300ms). Do NOT use it for an action's
in-flight state — that is the §6 busy recipe with a `Spinner`. Do NOT use it for "no data exists" — that is an empty
state (§9), which invites action instead of promising content.

### Anatomy
Three primitive shapes, composed by the host layout:
- **Line**: full-width (or explicit-width) bar, 12px tall (stands in for `Body` 13px text), `RadiusSm`.
- **Rect**: explicit width × height block for images, charts, buttons; `RadiusMd` by default so it echoes real controls.
- **Circle**: explicit diameter, full radius — stands in for `Avatar` and icon slots.
- Fill: `Surface2` (one visible step above `SurfaceRaised` card bodies; hosts on `SurfaceOverlay` step up to
  `Surface3` per the §3.1 visibility rule). No border, no shadow.
- Composition gaps mirror the real content's tokens: `SpacingSm` between text lines, `SpacingMd` between blocks. A card
  skeleton = Circle 32 + two Lines (60% / 90% width) + Rect, inside the real `Card` container so the hairline and
  padding are already correct.

### Variants & sizes
Shape (Line / Rect / Circle) is the only variant axis. Sizes are always caller-specified to mirror the content they
stand in for — a Skeleton has no intrinsic size beyond the 12px line default. Vary line widths (55–90%) across a text
block; uniform full-width lines read as a table, not text.

### States
- Rest (pulsing) is the only state.
- Hover / pressed / focus-visible / selected / invalid / busy: not applicable — never interactive, never focusable.
- Disabled: not applicable; if the region is disabled, show the disabled real content, not a skeleton.

### Motion
Opacity pulse 1.0 → 0.6 → 1.0 over 2000ms, ease-in-out, all skeletons in a view phase-locked (same clock) so a card of
placeholders breathes as one object. This qualifies as an explicit progress indicator (§7) so it may loop — but under
reduced motion it freezes at 0.8 opacity. No gradient shimmer sweep: a moving highlight is an ambient effect the motion
rules ban, and it is also the expensive kind of per-frame paint §11 budgets against.

### Content & copy
Skeletons contain no text, ever. If loading fails, replace the skeleton with an error state ("Couldn't load projects" +
a "Retry" button), never leave it pulsing. Cap skeleton time: after ~10s, degrade to that same error/empty state.

### Keyboard & accessibility
Not focusable and must not trap or hold focus; if focus was inside the region being replaced, move it to the region's
container. `Surface2` on `SurfaceRaised` is intentionally low-contrast — a skeleton is the one element exempt from the
"meant to be seen" foreground rule because it represents absence.

### Do / Don't
- Do match the skeleton's geometry to the real content within a line or two; a mismatched skeleton causes layout jump.
- Don't skeleton chrome the user already sees (sidebar, toolbar); only the content region loads.
- Do reuse the real `Card`/`Panel` containers and fill only their interiors with skeleton shapes.
- Don't mix a Spinner and a Skeleton for the same wait; pick by whether layout shape is known.
- Do phase-lock all pulses in a view; out-of-phase pulsing reads as flicker.

### D2D notes
One continuous `FrameScheduler` registration per skeleton, sharing a global phase clock; deregister when hidden (§11).
The pulse animates per-shape opacity — free in D2D — never a blur or gradient. Radius on Circle must be clamped to
`min(w,h)/2` (§5).

## Stat

### Purpose & when to use
A single KPI for dashboards: a label, a big numeral, and an optional delta with a trend arrow. Use it inside a `Card`
in a dashboard grid, or as a row of quick figures atop a detail page. Do NOT use it for tabular many-metric comparisons
— that is `DataGrid`. Do NOT use it for live-updating charts — pair it with `Chart` and keep the Stat as the headline
number.

### Anatomy
Vertical stack, top-aligned, inside the host card's padding (`ContainerPadding` 16 comes from the Card, not the Stat):
- **Label**: `Small` 12px 400, `ForegroundMuted`, sentence case, single line.
- **Value**: `Display` 28px 700, `Foreground`; gap of `SpacingXs` below the label.
- **Delta row** (optional): 12px trend arrow icon + `Small` 12px 600 delta text, then an optional `Caption` 11px
  `ForegroundSubtle` qualifier ("vs last month") separated by `SpacingXs`; the row sits `SpacingSm` below the value.
- **Icon** (optional): 20px (§8 header size), `ForegroundMuted`, top-right corner of the card, aligned with the label's
  baseline row; `SpacingMd` clearance from text.

### Variants & sizes
One size — density comes from the dashboard grid, not from shrinking the type scale (§1.5). Delta variants:
- **Positive sentiment**: `Success` base text + up or down arrow (direction is data, sentiment is judgment — a falling
  cost is a down arrow in Success).
- **Negative sentiment**: `Destructive` base text + arrow.
- **Neutral**: `ForegroundMuted` text, no arrow — for deltas with no good/bad reading.
Direction and sentiment are independent properties; never infer color from arrow direction.

### States
- Rest only. Hover / pressed / focus-visible / selected: not applicable — the Stat itself is never interactive. If a
  whole stat card navigates somewhere, the *Card* takes the interactive states, and the Stat stays inert inside it.
- Disabled: 45% opacity inherited from a disabled ancestor.
- Busy: while the value loads, render the Stat's skeleton — label as real text, value as a Rect skeleton 72×28,
  delta as a Line skeleton 48×12. Never show "0" as a stand-in for "loading".
- Invalid: not applicable; a failed metric renders "—" as the value with a `Caption` `ForegroundSubtle` note below
  ("couldn't load").

### Motion
When a value updates in place, cross-fade old → new over 150ms (state duration). No count-up ticker animations —
scoreboard motion is ambient decoration (§7). The delta arrow does not animate.

### Content & copy
Labels are sentence case and name the metric, not the widget: "Active users", not "Users stat". Values are formatted
before display: thousands separators, one decimal max, unit suffixes ("12.4k", "$8,210", "99.2%"). Delta text carries
an explicit sign ("+12.5%", "−3.1%"). Qualifier text names the comparison window ("vs last week"). Empty value: "—"
(em dash), never "0" or "N/A".

### Keyboard & accessibility
Not focusable. The trend arrow is mandatory whenever the delta is colored — color-only deltas violate §10. `Display`
numerals in `Foreground` and the `Success`/`Destructive` delta text at 12px 600 must each hold ≥ 4.5:1 against
`SurfaceRaised`; the reference palette passes, custom card fills must be re-checked.

### Do / Don't
- Do keep one Stat per card; two numbers competing at Display size cancel each other out.
- Don't color the big value itself; semantics live in the delta row only.
- Do decouple arrow direction from color via sentiment — "costs up 12%" is a red up-arrow.
- Don't animate numbers counting up; show the final value immediately.
- Do right-align Stat grids on shared card widths so numerals form a scannable column.

### D2D notes
Value text uses DirectWrite weight 700 — one of the two sanctioned bold weights (§4); measure it with the same API used
to draw it or the numeral tail clips (§11). The delta arrow is Lucide path geometry at 12px with stroke scaled per §8.
No per-frame work: a Stat is fully static between data updates.

## Avatar

### Purpose & when to use
A circular identity mark for a person, team, or workspace: initials or an icon inside a colored disc, with an optional
status dot and a group-stack composition. Use it in headers, comment threads, assignee cells, and member lists. Do NOT
use it for arbitrary images or logos — that is an `Image`/thumbnail slot. Do NOT use it as a button by itself — wrap it
in an icon `Button` (e.g. the profile menu trigger), which then owns all interactive states.

### Anatomy
- Disc: perfect circle; sizes Sm 24 (`CellSm`), Md 32 (`Cell`), Lg 40 (`CellLg`). 1px `Border` outline on neutral
  fills; colored identity fills need no border.
- Initials: weight 600, centered; `Caption` 11px (Sm), `Small` 12px (Md), `Emphasis` 14px (Lg). Max 2 characters.
- Icon fallback: Lucide `User` glyph at 12/16/20px for Sm/Md/Lg, same color as initials would be.
- Status dot: circle at the bottom-right of the disc, center on the disc's 45° point; diameter 6/8/10px for Sm/Md/Lg,
  with a 2px ring in the host surface token (default `SurfaceRaised`) so it cuts cleanly out of the disc.
- Group stack: horizontal overlap of one-third of the avatar size (Md: 32 − ~11px step); every stacked avatar gets the
  2px host-surface ring; leftmost renders on top so reading order matches z-order. Overflow terminator: a neutral disc
  reading "+N" in `Small` 600 `ForegroundMuted`.

### Variants & sizes
- **Neutral** (default): `Surface3` fill + `Foreground` initials + 1px `Border` — for unknown users and overflow discs.
- **Identity color**: deterministic hash of the identity key into the five `ChartColors`, applied with the subtle
  recipe (14% alpha fill + chart-color initials). Chart hues here encode identity, not UI state, which is the one
  legal reuse of that ramp (§3.5 bans them for *states*). Solid accent discs are banned: `Primary` means interactive
  (§1.3) and an avatar is not.
- Sizes: Sm in dense grids and comment metadata; Md default in rows; Lg in page headers and profile cards.
- Dot colors: `Success` online, `Warning` away, `Destructive` busy/do-not-disturb, `ForegroundSubtle` offline.

### States
- Rest only on the Avatar itself. Hover / pressed / focus-visible: not applicable — interactivity belongs to a wrapping
  Button, which applies its own §6 matrix around the untouched disc.
- Selected: in pickers, the wrapping item shows the §3.4 `SelectionFill` recipe; the disc itself never changes fill.
- Disabled: 45% opacity inherited.
- Busy: while identity loads, render a Circle skeleton of the same diameter.

### Motion
None on the disc. Status-dot color changes fade 150ms. In group stacks, adding or removing a member Pops the disc
(fade + scale 0.98→1, 150ms) while siblings reflow with the layout; no cascade choreography.

### Content & copy
Initials derive as first letters of the first two words of the display name, uppercased ("Ada Lovelace" → "AL";
single word → first two letters). The status dot is color-only at rest, so the composed control (or its row) must expose
the status as text or tooltip: "Online", "Away", "Busy", "Offline" — sentence case. Overflow disc reads "+4"; its
tooltip lists the hidden names, capped at 10 lines then "and 3 more".

### Keyboard & accessibility
Not focusable alone; a wrapped avatar-button is one tab stop with the §6 focus-visible ring drawn around the circle
(halo follows the round silhouette). Contrast: identity-color initials on their own 14% fill follow the §3.4 subtle
recipe and pass; the status dot ring guarantees ≥ 3:1 edge contrast against both the disc and the page. Status meaning
must never be dot-color alone (§10) — pair with text somewhere in the composed row.

### Do / Don't
- Do hash identity → color once per identity key, so a person keeps their hue across every view and session.
- Don't use `Primary` as an avatar fill; accent means interactive, and every teal disc would look clickable.
- Do cap group stacks at 4 visible discs + overflow; longer stacks are a member list, not a stack.
- Don't scale initials type outside the scale (§4) to fit long strings — clamp to 2 characters instead.
- Do keep the dot at bottom-right always; a top-right dot collides with overlay `Badge` placement conventions.

### D2D notes
Circle = rounded rect with radius clamped to `min(w,h)/2` (§5) or true ellipse geometry. The dot ring is a stroked
circle in the host surface color, not a shadow or blend. Group-stack rings require painting order right→left with
leftmost last. When bitmap avatars land, images are clipped to the rounded geometry (free per §11) — no feathered edges.

## ProgressBar

### Purpose & when to use
A horizontal meter for **determinate** progress (a known 0–100 fraction: upload, install, quota usage) or a linear
**indeterminate** wait tied to a region (a panel fetching). Use it in forms, dialogs, task rows, and card footers. Do
NOT use it for tiny inline waits — that is `Spinner`. Do NOT use it for circular/gauge presentations or center-labeled
progress — that is `CircularProgressBar`. Do NOT use it as a slider — `Slider` is the interactive twin.

### Anatomy
- **Track**: full available width, pill radius (clamped); height Sm 4 / Md 6 / Lg 8px; fill `SurfaceSunken` — the track
  is a recessed well like a scroll track (§3.1), so no border.
- **Fill**: same height and radius, anchored left, `Primary` base; minimum visible width equals the track height so
  1% never renders as a square nub.
- **Label row** (optional, above the track, `SpacingXs` gap): left label in `Small` 12px `ForegroundMuted`; right value
  ("62%") in `Small` 12px `Foreground`, weight 600, right-aligned. The row is part of the control so the gap is
  consistent everywhere.
- Indeterminate: no fill; a single sweeping segment 30% of track width, same fill color, traveling left→right.

### Variants & sizes
- **Accent** (default): `Primary` fill — active work in progress.
- **Success**: `Success` base fill — completed-and-kept meters (profile completeness at 100%).
- **Destructive**: `Destructive` base fill — failed transfers frozen at their fraction, and quota meters past their
  limit. Pair with text; color alone is not the failure signal.
- Sizes: Sm as a hairline meter inside table rows and cards; Md default in forms/dialogs; Lg only when the bar is the
  page's main subject (an installer).

### States
- Rest: recipe above; not interactive, so hover / pressed / focus-visible / selected do not apply.
- Disabled: whole control at 45% opacity via ancestor; an actively animating bar inside a disabled region must pause.
- Invalid/failed: switch fill to `Destructive`, stop motion, and show a `Small` `Destructive` message under the track
  (12px, icon per §6 invalid pattern): "Upload failed — check your connection".
- Busy: the bar *is* the busy signal; never overlay a Spinner on a ProgressBar.
- Complete: fill reaches 100% (animated), then either the bar resolves away with its task or flips to the Success
  variant if it persists.

### Motion
Determinate value changes animate fill width over 240ms ease-out (§7 progress pattern) — never snap, and never animate
backward for corrections faster than 90ms. Indeterminate: the 30% segment sweeps edge-to-edge in 1300ms, ease-in-out,
looping; exempt from reduced-motion zeroing but drop to a slow 2000ms sweep when OS animations are off.

### Content & copy
Label names the task in sentence case: "Uploading 3 files". The right value is "62%" or a quantity pair
("48 MB of 120 MB") — pick one format per bar, never both. Indeterminate bars omit the value and may end the label with
an ellipsis ("Preparing…"). On failure the message says what happened and what to do next (§9), no apology.

### Keyboard & accessibility
Not focusable. The value must exist as text (the label row) whenever precision matters — the bar alone is not an
accessible value. `Primary` fill against `SurfaceSunken` exceeds 3:1 for a UI glyph; Sm 4px bars still pass because
contrast, not size, carries the edge — but never render a Sm bar in a custom low-contrast color.

### Do / Don't
- Do show the numeric value when users wait on it; a bare bar makes people guess.
- Do pick one presentation per task: a button's busy Spinner for sub-second work, a ProgressBar for visible durations —
  never chain one into the other mid-task.
- Don't fake progress (creeping to 90% and stalling); switch honestly to indeterminate if the fraction is unknown.
- Do freeze the fraction on failure so users see how far it got.
- Don't stack bars closer than `SpacingSm`; the hairline tracks smear together.
- Do animate width, not a gradient sliding inside the fill — moving textures are out of bounds (§11).

### D2D notes
Fill is clipped to the track's rounded path so partial fills keep round left caps and square right growth without
per-corner math. Radius clamp per §5. Indeterminate registers with `FrameScheduler` and must deregister when hidden.
Both track and fill are solid fills — free per §11; no gradients needed.

## CircularProgressBar

### Purpose & when to use
A ring meter for determinate progress where the number is the hero: dashboard completion rings, quota dials, sync
status in a card. Its center hosts a label. Also serves as the large indeterminate ring when a whole card or panel is
working. Do NOT use it inside table rows or button-adjacent spaces — that is `Spinner` or a Sm `ProgressBar`. Do NOT
use it for interactive value entry — no dial input exists; use `Slider` or `NumberInput`.

### Anatomy
- **Track ring**: full 360° stroked circle, `Surface3` (a ring floats on the card, so it needs the visible step, not the
  sunken well), stroke width = diameter/12 (Sm 3 / Md 4 / Lg 5px), round caps.
- **Progress arc**: same geometry in `Primary` base, starting at 12 o'clock, sweeping clockwise; round caps.
- **Center label**: percent value centered both axes — Md: `Small` 12px 600; Lg: `Title` 16px 600, with an optional
  `Caption` 11px `ForegroundSubtle` word beneath ("synced"), `SpacingXs` gap. Sm has no center label (the inner
  disc is too small); its value sits beside the ring in `Small` 12px, `SpacingSm` away.
- **Gauge variant**: 270° arc with the 90° gap centered at the bottom; label sits in the gap's optical center.
- Sizes: Sm 32 (`Cell`) / Md 48 / Lg 64px outer diameter.

### Variants & sizes
- **Ring accent** (default): general progress and completion.
- **Ring Success / Destructive**: persistent completion or failure meters, same rules as `ProgressBar` variants.
- **Gauge**: readings against a scale (CPU, quota) where the bottom gap gives the label breathing room.
- **Indeterminate**: track ring stays; a 270° arc rotates on top (shared arc renderer with `Spinner`), for card-level
  waits too large for a Spinner.
- Completion checkmark (optional flag): at 100%, the label swaps to a 16/20px `Success` check glyph.

### States
- Rest: recipe above; not interactive — hover / pressed / focus-visible / selected do not apply.
- Disabled: 45% opacity inherited; animation pauses.
- Invalid/failed: arc turns `Destructive`, frozen at its fraction; center label swaps to a Destructive 16px alert glyph
  and the explanation lives in adjacent card text (the ring's center cannot hold a sentence).
- Busy: indeterminate mode is the busy presentation.
- Complete: arc closes the full circle (240ms), then the checkmark (if enabled) crossfades in over 150ms.

### Motion
Value changes tween the arc sweep over 240ms ease-out (§7 progress pattern). Indeterminate rotation: one revolution per
1000ms, linear, looping; the reduced-motion rules match `Spinner`. The checkmark swap uses the 150ms state duration.
Nothing else animates — no ring glow, no pulsing.

### Content & copy
Center value is an integer percent ("72%") — no decimals inside the ring; precise figures belong in adjacent text.
The optional caption is one word, sentence case ("synced", "used"). Failed rings pair with adjacent copy like
"Sync failed — retry from the menu". Never place a task title inside the ring.

### Keyboard & accessibility
Not focusable. The center label is the accessible value — a labeled ring needs no duplicate text, but a Sm ring must
always show its side value. `Primary` arc on `Surface3` track holds ≥ 3:1; the Md center label at 12px 600 on
`SurfaceRaised` passes 4.5:1. Success/failure must also appear as glyph or text (checkmark, alert icon), never hue alone.

### Do / Don't
- Do reserve rings for dashboards and cards; in dense UI a linear bar scans faster.
- Don't put two rings side by side for related metrics; use one ring plus a Stat, or a bar list.
- Do use Gauge when the metric has a natural ceiling the user reasons about (quota, capacity).
- Don't animate hue along the arc (green→red as it fills); pick the semantic variant per state instead.
- Do keep stroke proportional to diameter; a thin arc on a Lg ring reads as decoration, a fat arc on Sm clogs.

### D2D notes
Arcs are path geometry with round caps; the sweep tween re-tessellates per frame during the 240ms window only — do not
run a continuous tick for a static value. Round caps make a 100% arc's start/end overlap: draw the full circle as a
plain stroked ellipse at 100% to avoid the cap seam. Indeterminate shares `SpinnerArc` and the same
`FrameScheduler` registration/deregistration duties (§11). Clamp label text to the inner diameter minus stroke and
`SpacingXs`; never shrink type below the scale to fit (§1.5).

## Steps

### Purpose & when to use
A numbered progress indicator for a linear multi-stage flow (wizards, onboarding, checkout): where the user is, what is
done, and what remains. Use it when stages are sequential and finite (2–7). Do NOT use it for free navigation between
peer pages (use **TabControl**), for task percentage (use **ProgressBar**), or for hierarchical status (use a
**TreeView** or list with badges).

### Anatomy
- **Step disc**: 24px (`CellSm`) circle. Done: solid `Primary.Base` fill, 12px check glyph in `Primary.Foreground`
  (replaces the number). Current: `SurfaceRaised` fill + 1px `Primary` border + number in `Primary.Base`, Small
  (12/600) — the §2 current-item marker. Todo: transparent fill + 1px `Border` + number in `ForegroundMuted`, Small
  (12/400).
- **Connector**: the line between discs, gap `SpacingSm` (8) from each disc edge. Todo segments: 1px `Border` hairline.
  Done segments: 1px `Primary.Base` hairline. No connector is thickened into a bar — the disc, not the line, marks the
  current step.
- **Label**: Body 13 centered under the disc (horizontal) or vertically centered beside it with `SpacingMd` (12) gap
  (vertical). Current: `Foreground` 600. Done: `Foreground` 400. Todo: `ForegroundMuted` 400.
- **Description** (optional): Caption 11 `ForegroundSubtle`, one line, `SpacingXs` (4) below/beside the label.
- Horizontal: discs distributed with equal connector lengths, minimum connector 24px. Vertical: discs in a left
  column, connectors vertical, labels right — the natural fit for tall wizard sidebars.

### Variants & sizes
- **Horizontal** (default): page-top wizards, ≤ 5 steps or labels get cramped.
- **Vertical**: side rails, any count, room for descriptions.
- **Large** (`Cell` 32 discs, Body 13 numerals, Emphasis 14/600 current label): full-page onboarding.
- **Interactive-back**: done steps optionally clickable to revisit (app opt-in); current and todo are never clickable.

### States
Steps is display-first; the pointer matrix applies only to clickable done steps.
| State | Recipe |
|---|---|
| Todo | Transparent disc, 1px `Border`, `ForegroundMuted` number/label. |
| Current | `SurfaceRaised` disc, 1px `Primary` border, `Primary.Base` number, `Foreground` 600 label (the §2 marker). |
| Done | `Primary.Base` disc, check in `Primary.Foreground`, `Foreground` label, `Primary` 1px connector outbound. |
| Hover (clickable done) | Disc border ring `BorderHover` → effectively a 1px `Primary.Hover` disc fill; hand cursor; color shift only. 90ms/140ms. |
| Pressed | `Primary.Pressed` disc fill, instant. |
| Focus-visible | §6 ring around the disc only. |
| Disabled (whole control) | Everything at 45% opacity; no interaction. |
| Error step (optional) | Disc border and number `Destructive.Base` + 12px alert glyph replacing the number; label stays `Foreground`. Pairs color with the glyph (§10). |
| Busy | Not applicable — progress is the content. |

### Motion
Advancing a step fills the newly-done disc `Primary` and swaps its number → check (90ms cross-fade) while the connector
into it recolors to `Primary`; the current-step marker (the 1px `Primary` bordered disc, §2) is per-step state, not a
travelling object, so nothing slides between discs. Never re-animate on repaint — only on an actual step change.
Reduced motion: instant.

### Content & copy
Labels: sentence case, ≤ 18 characters horizontal (≤ 32 vertical), noun phrases naming the stage ("Payment details",
not "Enter your payment details here"). Numbering starts at 1 and is never shown alongside the check. Descriptions
state outcome, not instruction.

### Keyboard & accessibility
Non-interactive Steps is skipped by Tab. With clickable done steps: one tab stop for the control, Left/Right (or
Up/Down vertical) move among *clickable* discs, Enter activates. Done/current/todo are distinguishable by fill + glyph
+ weight, not hue alone. Number contrast: `ForegroundMuted` on the host surface ≥ 3:1 (UI glyph rule).

### Do / Don't
- **Do** keep 2–7 steps. **Don't** render a 10-step horizontal strip — switch to vertical or split the flow.
- **Do** use the check glyph for done. **Don't** keep the number in a filled disc (number + fill reads as "current").
- **Do** mark the current step with the 1px `Primary` bordered disc. **Don't** thicken a done connector into a bar for emphasis — keep connectors 1px.
- **Do** mark a failed stage with the error recipe + glyph. **Don't** color a disc red with no icon.

### D2D notes
Discs are radius-clamped rounded rects (radius = size/2). Pixel-snap the 1px connectors. The number→check swap is two
text/path draws cross-faded by per-shape opacity — no blur.

## NotificationBell

### Purpose & when to use
The header's notification entry point: an icon button with a bell glyph, an unread-count badge, and a one-shot ping when
new items arrive. Clicking opens the notification `Popover`. It is the **only interactive control in this category** and
implements the full §6 matrix. Do NOT use it for app-wide alerts demanding action — that is `Banner` or `ModalDialog`. Do
NOT repurpose it as a generic "icon button with a badge" — compose `Button` + overlay `Badge` for that.

### Anatomy
- **Button**: 32×32px (`Cell`) square hit target, `RadiusMd` — matching every other header icon button; the bell is not
  special enough for a circle.
- **Bell glyph**: Lucide `Bell`, 20px (§8 header size), `Foreground`, centered.
- **Count badge**: solid `Destructive` pill, 16px tall, min-width 16px (single digit = circle), `Caption` 11px 600
  on-color text, centered on the glyph's top-right corner (badge center ≈ icon top-right point), with a 2px ring in the
  host surface (`SurfaceHeader` by default). Cap display at "99+".
- **Dot mode**: when only "something is new" is known, an 8px `Destructive` dot with the same ring replaces the count.
- The badge/dot is paint-only and never affects the 32×32 layout box.

### Variants & sizes
One size, one glyph. The variant axis is badge presentation: count, dot, or none (zero unread). No semantic recolors of
the bell itself — unread urgency is the badge's job, and it is always `Destructive` solid (this is the count-badge
exception where solid is the default, per the Badge spec).

### States
| State | Recipe |
|---|---|
| Rest | Transparent fill, `Foreground` glyph, badge as configured. |
| Hover | Fill `Surface2` — `SurfaceHeader` hosts sit above `SurfaceBase`, so `Surface1` is not a visible step (§3.1 visibility rule applied to headers). 90ms fade in, 140ms out. |
| Pressed | Fill `Surface3`, applied instantly (0ms in, 90ms out). |
| Focus-visible | 1px `BorderFocus` outline + 3px accent halo at 25% alpha outside the bounds (§6); mouse focus shows nothing. |
| Selected/open | While the popover is open, the button holds the pressed `Surface3` fill so the trigger reads as "current source" of the overlay. |
| Disabled | Glyph and badge at 45% opacity, no hover/press, default cursor. |
| Invalid | Not applicable. |
| Busy | Not applicable — fetching notifications is the popover's loading state (Skeleton rows), not the bell's. |

### Motion
- Ping on arrival (count increases): a single stroked circle in `Destructive` at 40% alpha expands from the badge's
  bounds to 2.2× while fading to 0, 320ms ease-out, once per arrival event (coalesce bursts within 1s). Motion-as-
  causality (§1.4): the ping happens because something arrived; it never loops or idles. Skipped under reduced motion.
- Count change: badge text cross-fades 90ms; badge appear/disappear Pops 150ms.
- Popover open: standard Pop from the anchor edge, 180ms (§7); the bell does not animate on open.
- No bell-shake animations, ever.

### Content & copy
The bell has a tooltip (icon-only buttons require one, §8): "Notifications" — or "Notifications (3 unread)" when the
count is nonzero, sentence case. The popover's empty state is an invitation per §9: "You're all caught up" with a
`ForegroundMuted` bell-off glyph. Count text is digits only; "99+" past 99.

### Keyboard & accessibility
One tab stop. Enter/Space open the popover; Esc closes it and returns focus to the bell (§10 focus-is-never-lost);
arrow keys then navigate the notification list inside the popover. The unread count must be present as text (the badge
digits and the tooltip), not as a red dot alone — dot mode is only legal when the tooltip states "new notifications".
Glyph contrast: `Foreground` on `SurfaceHeader` ≥ 4.5:1; on-color badge text per §3.4.

### Do / Don't
- Do clear or decrement the badge the moment items are read; a stale count trains users to ignore it.
- Don't loop the ping or pulse the badge; one ripple per arrival is the entire animation budget.
- Do keep the bell with the other header icon buttons at identical geometry and hover treatment.
- Don't open a `ModalDialog` from the bell; the notification surface is a popover (or a drawer for full history).
- Do coalesce rapid arrivals into one ping and one count update per second at most.

### D2D notes
The ping ripple is a stroked ellipse scaling about its world-space center (`TransformPoint` pivot, §11) with animated
opacity — a finite `FrameScheduler` registration that must self-deregister at completion; it is a one-shot, not a
continuous tickable. The badge ring strokes in `SurfaceHeader`; hosts on other chrome must pass their surface token.
Badge paint happens after the glyph in the foreground pass, and its invalidation rect must include the ripple's 2.2×
overshoot beyond the 32×32 bounds (the parent must not clip, or the ripple and the straddling badge get trimmed).
