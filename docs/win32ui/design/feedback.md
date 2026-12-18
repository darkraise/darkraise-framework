# Feedback - design spec

Feedback controls tell the user what the system just did, what it is doing, or what needs attention — without stealing
the pointer or the keyboard. They form an escalation ladder; always pick the lowest rung that does the job: `Alert`
(persistent, section-local) → `Banner` (persistent, page-global) → `Toast` (transient, floating) → `NotificationBanner`
(a row in a notification inbox) → `Highlight` (a one-shot spatial pointer) → `Marquee` (a continuous low-priority
stream). Shared rules for the whole category: semantic meaning is always carried by hue **plus** an icon (never color
alone, §10); tinted fills use the variant `SubtleBackground` recipe from §3.4 while title and body text stay on the
neutral `Foreground`/`ForegroundMuted` ramp so contrast is guaranteed by the token palette; only `Toast` floats and
casts a shadow (Raise 3) — everything else sits in the layout and keeps the 1px hairline discipline; feedback never
takes focus on arrival — focus moves only when the user acts on it. One additional state rule this category needs: on a
variant-tinted surface, the §6 "one surface step up" for hover is expressed as **one extra layer of the variant's
`SubtleBackground` composited over the host fill** (and pressed adds a further layer) — neutral `Surface2`/`Surface3`
steps are invisible against a tinted fill.

---

## Alert

### Purpose & when to use

An inline, persistent status box that sits in the content flow next to the thing it describes: "this form section has a
problem", "this feature is in preview", "import finished with 2 warnings". It stays until the condition resolves or the
user dismisses it. Do NOT use it for transient confirmations (use `Toast`), for app- or page-wide conditions (use
`Banner`), or for a single field's validation error (use the input's §6 invalid state — an Alert per field is noise).

### Anatomy

- Container: fills the parent column width, auto height. `RadiusLg` corners, 1px border, padding `SpacingLg` horizontal
  and `SpacingMd` vertical.
- Leading icon: 16px (§8), top-aligned with the title's first line, `SpacingMd` gap to the text column. The icon is the
  variant's fixed glyph (see variants); `Default` may omit it or supply a custom `IconKind`.
- Text column: title (Body 13px / 600, single line preferred) above body (Body 13px / 400, wraps, line height 1.4),
  `SpacingXs` between them. Body may be omitted for a one-line alert; the container then centers the single line.
- Optional action row: below the body with `SpacingSm` above it — one or two `CellSm` (24px) ghost or outline buttons,
  left-aligned with the text column.
- Optional dismiss button: 24×24 (`CellSm`) icon button, top-right, inset `SpacingSm` from both edges, 16px `X` glyph.

### Variants & sizes

One size. Six variants from the shared `SemanticVariant` set; the hue lives in the icon, the border, and the subtle
fill — the title and body always stay neutral so text contrast never depends on the semantic color:

| Variant     | Fill                        | Border              | Icon (fixed glyph)                    | Use case |
|-------------|-----------------------------|---------------------|----------------------------------------|----------|
| Default     | `Surface1`                  | `Border`            | optional, `ForegroundMuted`            | Neutral note, tips |
| Accent      | `Primary.SubtleBackground`  | `Primary.Base`      | optional, `Primary.SubtleForeground`   | Product/feature callouts |
| Info        | `Info.SubtleBackground`     | `Info.Base`         | `Info` glyph, `Info.SubtleForeground`  | Contextual information |
| Success     | `Success.SubtleBackground`  | `Success.Base`      | check-circle, `Success.SubtleForeground` | Completed with context worth keeping |
| Warning     | `Warning.SubtleBackground`  | `Warning.Base`      | triangle-alert, `Warning.SubtleForeground` | At-risk, needs review |
| Destructive | `Destructive.SubtleBackground` | `Destructive.Base` | circle-x, `Destructive.SubtleForeground` | Failed, data at risk |

Title is always `Foreground`; body is always `ForegroundMuted`.

### States

The container itself is not interactive: no hover, pressed, selected, or focus state on the box. The full §6 matrix
applies to the embedded controls:

- Dismiss button — rest: transparent fill, `ForegroundMuted` glyph. Hover: one layer of the variant's
  `SubtleBackground` over the host fill (on `Default`, `Surface2`), glyph `Foreground`, 90ms in / 140ms out. Pressed:
  one further tint layer, instant. Focus-visible: 1px `BorderFocus` + 3px accent halo at 25% alpha per §6.
- Action buttons — follow the Button spec's ghost/outline recipes unchanged.
- Disabled: an Alert is never disabled; hide it instead.
- Busy: when the alert reports an in-flight condition ("Reconnecting…"), the leading icon swaps to a 16px `Spinner`;
  footprint unchanged.
- Invalid: not applicable — the Alert *is* the message.

### Motion

Static at rest. When inserted or removed dynamically, use **Unfold** (§7): height eases from 0 with content clipped,
plus fade, 180ms ease-out in; removal runs the reverse at ~110ms (60%) ease-in. Never pulse, glow, or shake.

### Content & copy

Sentence case throughout. Title ≤ 60 characters, states the situation plainly, no trailing period, no "Error:" prefix
("Import finished with 2 warnings", not "Warning! Import issues detected"). Body 1–3 lines: what happened and what to
do next, without apology or blame. Action buttons name their result ("Retry import", "View log"), never "OK". If a
Destructive alert has a fix, the fix is the first action.

### Keyboard & accessibility

The container is not a tab stop. Embedded actions and the dismiss button join the tab order in visual order
(actions first, dismiss last). Esc does not dismiss an Alert — it is not an overlay. Contrast: `Foreground` on the 14%
subtle fills passes 4.5:1 by construction; the semantic icon is mandatory on Info/Success/Warning/Destructive so the
variant survives color-blindness.

### Do / Don't

- **Do** place the alert directly above the content it describes. **Don't** collect all alerts at the top of the page —
  that is `Banner`'s job, and only for page-scope conditions.
- **Do** keep one alert per condition. **Don't** stack three alerts for one failed operation; merge into one with a body.
- **Do** make Destructive alerts persistent until resolved. **Don't** add a dismiss button to an alert about ongoing data
  loss.
- **Do** let the body wrap and the box grow. **Don't** truncate alert text with ellipsis — if it must truncate, it is too
  long.

### D2D notes

Clamp `RadiusLg` to `min(w,h)/2` before D2D (§5). The subtle fill is a single alpha color composited over the host
surface — draw it once; do not re-tint per frame. No shadow. Measure the wrapping body with the same text API used to
draw it (§11 measurement-mixing rule), and reserve the true wrapped height in measure, not one line.

---

## Banner

### Purpose & when to use

A full-width strip docked to the top of the page (or app shell) announcing one page- or app-scope condition: offline,
license expiring, maintenance window, unsaved shared draft. It persists while the condition holds. Do NOT use it for
section-local messages (use `Alert`), for transient confirmations (use `Toast`), or for a rotating feed of items (use
`Marquee` or a notification inbox).

### Anatomy

- Strip: spans the full content width, min height `CellLg` (40px); padding `SpacingLg` horizontal, `SpacingSm`
  vertical. Corner radius follows the theme radius axis (`Lg` by default), a uniform 1px border in the variant's
  `Base` color (Default: `Border`) on all four edges — this is the common in-flow banner, sitting inside page content
  like any other card. `Rounded="None"` opts into the docked variant: square corners and a single 1px **bottom**
  hairline only, no top/side borders, for a banner that is truly pinned above the page content and meets the window
  chrome on the other three edges.
- Content group, horizontally centered as a unit: 16px variant icon, `SpacingSm` gap, single-line message text (Body
  13px / 400), `SpacingMd` gap, optional inline action.
- `Arrangement="Spread"` (opt-in, for a message with several actions) splits the group: icon and message at the left
  content edge, the action at the right one or left of the dismiss button, at least `SpacingMd` between them. The action
  keeps its width; a message too long for the rest ends with an ellipsis and shows whole in a tooltip.
- Inline action: either a link-style button (underlined on hover) or a `CellSm` outline button; exactly one. Only a
  `Spread` banner holds more: one `Inline` of `CellSm` buttons, `SpacingMd` apart.
- Dismiss button: 24×24 (`CellSm`) icon button pinned to the right edge, inset `SpacingSm`, shown only when
  `Dismissible`.
- The banner **pushes** the page content down; it never overlays it.

### Variants & sizes

One height; text never wraps (if the message needs two lines, it belongs in an `Alert`). Semantic set × two emphases:

- **Subtle** (default): fill = variant `SubtleBackground` over `SurfaceBase`; message text `Foreground`; icon
  variant `SubtleForeground`; bottom hairline variant `Base`. `Default` uses `Surface1` fill, `Border` hairline,
  `ForegroundMuted` icon.
- **Solid** (critical only — outage, data loss in progress): fill = variant `Base`; message, icon, and close glyph in
  the variant's `Foreground`; inline action is an underlined `Foreground` link; no hairline needed (the fill is the edge).
  Reserve Solid for Destructive and Warning; a solid Success banner is shouting.

### States

The strip is static; the §6 matrix applies to its children:

- Inline action (subtle emphasis) — link style: rest `Foreground`, underlined on hover only; hover/pressed/focus per
  the Button spec's link recipe. Outline style follows the Button outline recipe.
- Inline action (solid emphasis) — rest: `Foreground` text, underline always on (affordance on a colored field). Hover:
  one tint layer of `Foreground` at the §6 surface-step equivalent (use the variant's `Hover` member as the fill behind
  the label). Focus-visible ring per §6 with the halo rendered in `Foreground` at 25% alpha (an accent halo would vanish
  on an accent-adjacent fill).
- Dismiss button — same recipe as Alert's dismiss; on Solid emphasis the glyph is `Foreground`.
- Disabled/selected/invalid/busy: not applicable to the strip. A banner reporting an in-flight fix ("Reconnecting…")
  may swap its icon for a 16px `Spinner`.

### Motion

**Slide** (§7) from the owning (top) edge: enter over 240ms ease-out — the strip translates from fully above its slot
while its layout height animates 0 → full in sync, so content below eases down rather than jumping. Dismiss runs the
reverse in ~150ms ease-in. No attention animation while resting; if the condition escalates, replace the banner (one
slide-out, one slide-in), do not flash it.

### Content & copy

One sentence, ≤ 90 characters, sentence case, present tense: state + implication ("You're offline — changes will sync
when the connection returns"). One action maximum, named by result ("Reconnect", "Renew license"). No terminal period
on a fragment; a full sentence keeps its period. Never use the banner for praise or marketing.

### Keyboard & accessibility

The strip is not a tab stop; the action and the dismiss button are, in that order, and — being at the top of the page —
they come first in the page's tab order, which is acceptable because a page-scope condition outranks page content. Esc
does not dismiss. Contrast: Subtle emphasis inherits the guaranteed `Foreground`-on-subtle-fill pairing; Solid emphasis
uses only `Foreground` on `Base`, which the palette guarantees at ≥ 4.5:1. Icon is mandatory on semantic variants.

### Do / Don't

- **Do** show at most one banner at a time; the most severe condition wins and the rest queue. **Don't** stack banners.
- **Do** dock it above the content and push the layout. **Don't** float it over content or attach shadows — it is
  structure, not an overlay.
- **Do** remove it automatically the moment the condition clears. **Don't** leave a stale "you're offline" banner after
  reconnecting.
- **Do** use Solid emphasis only for Destructive/Warning criticals. **Don't** use Solid + Success as a celebration strip.

### D2D notes

Rounded default: clamp the radius to `min(w,h)/2` before D2D (§5), same as any other rounded box. `Rounded="None"`
needs no radius clamp — square corners. The enter/leave height animation is layout-affecting — drive it through the
host's layout pass per frame and stop the frame tick the moment the strip settles (§11 continuous-effect budget). No
shadow, no blur. Single-line text uses ellipsis trimming from DirectWrite; measure and draw with the same API.

---

## Toast

### Purpose & when to use

A transient, floating confirmation card anchored to the bottom-right of the owner window: "changes saved", "export
finished", "message sent — undo?". It appears, informs, and leaves without requiring interaction. Do NOT use it for
errors that block progress or need a decision (use `AlertDialog`), for persistent conditions (use `Alert`/`Banner`), or
when the triggering control can show the result itself (a button's busy → success state beats a toast for a local
action).

### Anatomy

- Card: width `NotificationCard.DefaultWidth` (360px logical — 90 × the 4px base unit fits desktop density), narrowed
  to fit a window too small for it; auto height, minimum ≈ 56px. Fill `SurfaceRaised`, 1px `Border`, `RadiusLg`,
  **Raise 1** shadow — the card's own recipe, since the toast hosts a `NotificationCard` rather than painting a
  surface of its own.
- Placement: inset `SpacingLg` (16px) from the window's bottom and right client edges; stacked toasts sit `SpacingSm`
  (8px) apart, newest at the bottom (closest to the corner).
- Row layout inside `SpacingMd` padding: 18px variant icon top-left, aligned with the title's first line; `SpacingMd`
  gap to the text column; title (Body 13px / 600, `Foreground`) over message (Small 12px / 400, `ForegroundMuted`),
  `SpacingXs` between.
- Optional action: one `CellSm` outline button, bottom-right of the card with `SpacingSm` above the text block.
- Close button: 24×24 (`CellSm`) icon button, top-right, inset `CloseInset` (8px, a fixed constant — unlike a spacing
  token it does not scale with density). Always present when the toast is persistent (no auto-dismiss); optional
  otherwise.
- The three bullets above describe the card body `Toast` hosts, which is a `NotificationCard` — `Toast` itself renders
  no icon, text, or close button of its own. See the **NotificationCard** section below for that shared render body;
  the two sections must agree.
- **No left accent stripe.** The accent bar is reserved for the §2 current-item marker ("you are here") and never
  appears on a toast; semantics on a toast are carried by the icon (and, for Destructive only, an optional
  variant-colored 1px border).

### Variants & sizes

One width, auto height. Semantic variants Default / Info / Success / Warning / Destructive set the icon glyph and its
color (`SubtleForeground` of the variant; Default uses a caller-supplied icon or none). The card body stays neutral
`SurfaceOverlay` in every variant — a fully tinted floating card reads as an alarm, not a confirmation. A **progress
toast** swaps the icon for a 16px `Spinner` and suppresses auto-dismiss until resolved, then morphs in place to
Success/Destructive. Stack behavior: maximum 3 visible per corner; further toasts queue FIFO and enter as slots free.

### States

- Rest: recipe above.
- Hover (anywhere on the card): border steps to `BorderHover`, and **all** toast timers pause (hover means reading).
  90ms in / 140ms out.
- Pressed: only on the embedded action/close controls, per their own recipes; the card body is not clickable.
- Focus-visible: the card itself is not focusable; its action and close buttons show the standard §6 ring. While any
  child has keyboard focus, timers pause.
- Selected / disabled / invalid: not applicable.
- Busy: the progress-toast form above; footprint constant, content swaps only.

### Motion

**Slide** (§7): enter by translating from the right edge (the anchored horizontal edge) with fade, 240ms ease-out; exit
by fade + slide toward the same edge, ~150ms ease-in. Stack reflow (survivors closing the gap) moves over 150ms
ease-in-out. Dwell: 5s default; 8s when the toast carries an action (reading + deciding takes longer); Destructive
toasts and progress toasts persist until dismissed or resolved. Hover or child focus pauses the dwell clock; the clock
resumes on leave/blur. Reduced motion: durations drop to 0 (snap in/out), dwell times unchanged.

**Opt-in collapsed stack** (`Toast.StackBehavior = ToastStackBehavior.Stack`; the default `Expand` keeps the run
above): each (window, corner) group collapses into a Sonner-style deck — newest card in front at the corner, each
deeper card peeking 14px further out at 0.95^depth scale, fully faded past depth 3. Hovering any card expands the deck
to the normal run and pauses every member's dwell clock; leaving collapses it after a 300ms grace (the HoverCard
close-grace precedent) so crossing the `SpacingSm` gaps between expanded cards never flickers the deck. The grace is
re-confirmed against true pointer containment on every expiry rather than spent once, because the two departures that
produce no card leave at all — sliding onto embedded rich content, and having the hovered card removed from under the
pointer — would otherwise strand the deck expanded with every dwell clock frozen. While collapsed, only the front
card's close button is hittable — the peeking cards are visual-only. The collapse⇄expand tween runs at
`MotionStateMs` (150ms) on a scalar independent of each toast's enter/exit slide, and both the group object and its
members release their frame ticks once settled: an idle deck ticks nothing. The single exception is an unresolved
leave — while containment keeps re-confirming the grace, the group object holds one tick, and because the scheduler
invalidates the whole client area once per frame for as long as anything is registered, that costs a full-window
repaint at the frame interval for as long as the pointer rests inside the deck. The exit does raise the child's own
`MouseExited`; the deck simply does not observe it, listening only to its member cards' hover changes. Subscribing to
the hovered control's `MouseExited` on grace expiry would bound the cost to the transition instead, and is the
intended replacement.

### Content & copy

Sentence case. Title ≤ 40 characters and states the result ("Changes saved", "Export failed"), no period. Message
optional, ≤ 2 lines, adds only what the title cannot ("3 rows skipped — duplicate ids"). One action maximum, named by
result ("Undo", "View file"); an undo action must remain valid for the whole dwell time. Never fire two toasts for one
event, and never toast what the UI already shows in place.

### Keyboard & accessibility

Toasts never take focus on arrival. F6 cycles focus into the newest toast's first focusable child (action, then close);
Tab moves within the toast; Esc dismisses the focused toast and returns focus to where it was before F6. Deleting the
focused toast moves focus per §10 (to the next toast, else back to the app). With no UIA tree in 1.0, the visual
contract carries: icon + text pairing is mandatory, and `Foreground`/`ForegroundMuted` on `SurfaceOverlay` meet 4.5:1
by the token palette.

### Do / Don't

- **Do** confirm completed background work. **Don't** toast the result of a click the user is looking at.
- **Do** make error toasts persistent with a recovery action. **Don't** auto-dismiss "Export failed" after 5 seconds.
- **Do** cap the stack at 3 and queue the rest. **Don't** wallpaper the corner with 8 cards.
- **Do** keep one action per toast. **Don't** put "Retry", "Details", and "Dismiss" side by side — pick the primary.
- **Do** pause every timer on hover. **Don't** yank a toast out from under a moving pointer.

### D2D notes

Raise 3 shadows × up to 3 stacked cards is the category's whole shadow budget — do not add per-child shadows inside the
card. Animate opacity, never blur radius (§11). The slide is a translate on the toast's effect node
(`IVisualEffect.ApplyEffectTransform`); the shadow needs an overflow-visible host layer or it clips. Unregister the
continuous frame tick as soon as the enter animation settles and re-register only for exit — the dwell countdown alone
must not keep a per-frame tick alive. Clamp `RadiusLg` before D2D.

---

## NotificationCard

_Not a separately marketed control — the **shared render body** for floating notifications. `Toast` (window-scoped) and
`NotificationBanner` (screen-scoped) each host one so the two read identically. It is documented here so the pair stays
in lockstep; application code reaches for `Toast` / `NotificationBanner`, never `NotificationCard` directly._

### Purpose & when to use

A rounded raised card that carries a leading variant icon, a title/message body (or arbitrary rich content), and an
optional close button. It owns the notification *look*; the two host controls own placement, entrance/exit motion, dwell,
and lifecycle. Because it is the single source of the look, a change here restyles both hosts at once. Never drop a bare
`NotificationCard` into a layout — it has no dwell timer, no slide, and no light-dismiss of its own.

### Anatomy

- **Card**: `SurfaceRaised` fill, 1px `Border`, `RadiusLg`, a card shadow (`Raise1`). Default width 360px
  (`DefaultWidth`), min height 56px, compact vertical padding.
- **Leading variant icon**: an 18px stroke glyph in the variant accent. It shares one header row with the close button:
  centred on the title's first line when a title is present, centred on the message's first line for a message-only
  card, or top-aligned at the vertical padding beside rich `Content`.
- **Body**: a built-in **title** (Body 13px / 600, `Foreground`) over a **message** (Small 12px, `ForegroundMuted`); or
  arbitrary rich **`Content`** that replaces the built-in body entirely.
- **Close button** (`ShowClose`, on by default): a 24×24 hit target with an 11px `X` glyph, `ForegroundMuted` rising to
  `Foreground` on hover, its hover chip painting `SubtleHoverFill` (§3.6 — `Foreground` @ 10%). It sits on the shared
  header row (see the leading icon) and is inset `CloseInset` from the right edge; the rectangle it paints the `X` into
  is exactly the rectangle it hit-tests, so a click always lands where the glyph is drawn. Raises `CloseRequested` so the
  host can begin its leave animation.
- **Border seams (host-driven)**: `VariantBorder` (opt-in per message) repaints the outer border in the variant accent
  instead of the neutral `Border`; a host that supplies its own window edge (the `NotificationBanner`'s DWM frame)
  suppresses the card's own border so it is not drawn twice.

### Variants & sizes

The variant axis is the shared `SemanticVariant` set — **Default, Accent, Destructive, Warning, Success, Info** — which
selects the leading icon glyph and its accent color (and, with `VariantBorder`, the border color). One width band (360px
default); height grows with the body. There is no size ramp — the hosts, not the card, decide scale.

### States

The card body is inert (no hover / pressed / selected / focus on the card itself); only the close button runs an
interaction state (hover `SubtleHoverFill` + `Foreground` glyph). Disabled / invalid / busy live on the host, never the
card. Motion — entrance, exit, dwell, stacking — is entirely the host's (`Toast` Slide, `NotificationBanner` Unfold); the
card paints a static frame.

### Set rationalization — forward direction

The shared body still paints a 4px left accent stripe in the variant color, predating the §2 spine removal. The design
direction retires that stripe in favor of the leading variant icon plus the opt-in `VariantBorder` — which is why the
`Toast` spec above already declares "no left accent stripe." Treat the icon (and, when needed, the accent border) as the
semantic carrier; the stripe is on its way out, not a pattern to reproduce on new surfaces.

### D2D notes

One card shadow only (the host's stack budget governs how many cards float at once — see `Toast`); no per-child shadows.
Clamp `RadiusLg` before D2D. The left stripe (while it remains) is clipped to the card's rounded inner shape so its
top/bottom follow the corner radius. The close-button hover chip is a `SubtleHoverFill` rounded rect behind the glyph.

---

## NotificationBanner

### Purpose & when to use

One notification row inside an in-app inbox — the list a `NotificationBell` popover or a notifications panel shows.
Each row represents a persistent, addressable event with an actor: "Minh commented on your report", "Deploy #214
failed". Rows persist until read or dismissed. Do NOT use it for transient confirmations (use `Toast`), for page-scope
conditions (use `Banner`), or as a general list row (use the List/DataGrid row recipes).

### Anatomy

- Row: full width of the hosting list, min height `2 × Cell` (64px); padding `SpacingLg` horizontal, `SpacingMd`
  vertical. Transparent fill over the host surface (`SurfaceOverlay` in a popover, `SurfaceRaised` in a panel). Rows
  are separated by 1px `BorderSubtle` hairlines; the row itself has no border or radius.
- Unread dot: 6px filled circle in `Primary.Base`, vertically centered in a fixed `SpacingMd`-wide left gutter, so
  read rows keep identical text alignment (the dot hides; the gutter stays).
- Avatar: 32px (`Cell`) circle after the gutter; falls back to a 32px `Surface2` circle holding a 16px semantic icon
  (colored per the variant's `SubtleForeground`) when the event has no actor. Gap to text `SpacingMd`.
- Text column: title (Body 13px, `Foreground`; weight 600 while unread, 400 once read) over a preview (Body 13px /
  400, `ForegroundMuted`, max 2 lines, ellipsis), `SpacingXs` apart.
- Meta slot, top-right: relative timestamp (Caption 11px, `ForegroundSubtle`). On hover/focus the timestamp cross-fades
  out and a 24×24 (`CellSm`) dismiss icon button (plus an optional overflow "…" button) cross-fades in, occupying the
  same slot — zero layout shift.
- Optional inline actions: up to two `CellSm` buttons (one primary, one outline — "Accept" / "Decline") below the
  preview, `SpacingSm` above them, left-aligned with the text column.

### Variants & sizes

Read / unread (data state, not an interaction state). With avatar / with semantic icon fallback. With / without inline
actions. A **compact** variant for dense feeds: single line (title only, `Cell` 32px row height), same gutter and meta
slot. Semantic variants color only the fallback icon; the row surface never tints.

### States

| State | Recipe |
|-------|--------|
| Rest | Transparent fill. |
| Hover | On a `SurfaceRaised` host, `Surface2` fill; on a `SurfaceOverlay` host, `Surface3` (overlay-hover rule, §3.1). 90ms in / 140ms out. Hover also swaps the meta slot (see anatomy). |
| Pressed | One further step (`Surface3`); on overlay hosts the ladder tops out at `Surface3`, so pressed holds it — the 0ms application still reads as press feedback. |
| Focus-visible | 1px `BorderFocus` outline + 3px accent halo at 25% alpha per §6; the halo may overlap neighbor rows — only one row is ever focused. |
| Selected (multi-select inboxes) | `Primary` 14% `SelectionFill` (`Primary.Base` at α=36, composited source-over the host) + `Foreground` text. |
| Disabled | Whole row at 45% opacity, no hover/press; rare — prefer removing the row. |
| Invalid | Not applicable. |
| Busy | After an inline action is clicked, that button shows the Button spec's busy spinner; the row stays interactive otherwise. |
| Unread (data state) | 6px `Primary.Base` dot + title at weight 600. Read: dot hidden, title at weight 400. |

### Motion

New rows arriving live enter with **Unfold** (§7): height 0 → full with clipped content + fade, 180ms ease-out.
Dismissal collapses the row with the reverse Unfold at ~110ms, and focus moves to the neighbor (§10). Mark-as-read
fades the dot and relaxes the title weight over 150ms. The meta-slot cross-fade runs at 90ms. No entrance animation on
initial list population — only on live arrivals.

### Content & copy

Sentence case. Title = actor + verb + object ("Minh commented on your report"), ≤ 80 characters. Preview quotes or
summarizes, ≤ 2 lines. Timestamps are relative under 7 days ("2 min ago", "3 days ago") and absolute after ("28 Jun").
Inline actions name results ("Accept invite", "Dismiss"). The hosting list's empty state is an invitation per §9:
"No notifications yet — activity from your team shows up here."

### Keyboard & accessibility

Up/Down arrows move focus between rows; Enter opens the notification's target (and marks it read); Delete dismisses the
focused row and focus lands on the next row (else the previous). Tab from a focused row steps into its inline actions,
then the meta buttons; Esc returns focus from the actions to the row. Unread must never be encoded by the dot alone —
the weight change is the required second signal. Timestamp `ForegroundSubtle` is metadata and exempt from the 4.5:1
body requirement but must hold ≥ 3:1.

### Do / Don't

- **Do** keep the unread gutter width constant. **Don't** let read rows shift text left when the dot disappears.
- **Do** cross-fade timestamp and actions in one slot. **Don't** append hover actions and make the row reflow.
- **Do** mark rows read on open, not on hover. **Don't** treat a pointer pass-over as "seen".
- **Do** collapse dismissed rows smoothly and move focus to the neighbor. **Don't** leave focus in a void after Delete.
- **Do** cap inline actions at two. **Don't** build a toolbar inside a notification row.

### D2D notes

Avatar bitmaps: decode once and cache; clip to a circle by clamping the rounded-rect clip radius to half the avatar
size (§5 clamp rule — D2D produces lopsided corners otherwise). The meta cross-fade is two children painted with
per-shape opacity for 90ms — stop ticking when it settles. Hover fills are solid token colors, no per-frame cost.
Hairline separators must be pixel-snapped 1px lines.

---

## Highlight

### Purpose & when to use

A one-shot attention flash on a region: after "show me where" navigation (jump to a setting, reveal a search result's
row, scroll to a validation failure), Highlight pulses the target so the eye lands on it. It is a spatial pointer, not
a message. Do NOT use it for persistent selection (use the §2 `SelectionFill` recipe), for hover affordances (§6 hover),
or for emphasizing matched substrings in text (that is a text-run treatment owned by the displaying control, e.g. a
list row's match emphasis). If the attention need persists, use an `Alert` next to the target instead.

### Anatomy

- An overlay rectangle covering the target control's bounds expanded by `SpacingXs` (4px) on all sides, corner radius =
  the target's effective radius + `SpacingXs`, clamped per §5.
- Fill: the variant's `SubtleBackground` (14% alpha) composited **over** the target's rendered content — the slight
  tint on content is the point.
- Ring: 1px in the variant's `Base` color. No halo, no glow — a 3px halo is the focus ring's signature and must not be
  imitated (§6).
- The overlay is hit-test transparent, takes no layout space, and paints in the foreground layer above the target's
  subtree.

### Variants & sizes

Sized by its target; no size variants. Color variants: **Accent** (`Primary`, default — "look here"), `Destructive`
(jump-to-invalid from a validation summary), `Warning`, `Success` ("your change landed here"). Pulse count: single
(default) or double for stronger calls — never more, never looping (§1.4 bans ambient motion).

### States

Not interactive: no hover, pressed, focus, selected, disabled, invalid, or busy states. Its only state is the timeline
position of the flash (below). If the trigger was keyboard navigation, real focus moves to the target control and shows
the standard §6 focus ring; the Highlight plays *in addition*, and the two must remain visually distinct (fill + 1px
ring vs. ring + halo).

### Motion

A fixed, self-terminating timeline (this is a distinct pattern; it composes §7's fade primitives):

1. Ramp in: 150ms ease-out, opacity 0 → 1 of the full recipe.
2. Hold: 600ms at full.
3. Fade out: 600ms ease-in to 0, then the overlay unregisters and disposes.

Total 1350ms. The double-pulse form inserts a 150ms dip to 30% opacity and a 150ms return between hold and fade-out
(total 1650ms). Reduced motion: the overlay appears instantly, holds statically for 1500ms, and disappears instantly —
dropping durations to zero entirely would make the pointer invisible, which defeats its purpose.

### Content & copy

Highlight renders no text and must never carry meaning alone: it always accompanies the message that caused it (the
validation summary entry, the toast, the search result list). If nothing textual explains the flash, the flash is
decoration and should not fire.

### Keyboard & accessibility

Steals nothing: no focus change, no hit-testing, no tab stop. When triggered from keyboard navigation, move real focus
to the target first, then flash. Because it is transient and supplementary, it carries no contrast obligation of its
own — but for exactly that reason it may never be the only indicator of location or state.

### Do / Don't

- **Do** flash once (or twice) and stop. **Don't** loop "until noticed" — that is ambient motion and it is banned.
- **Do** scroll the target into view *before* flashing. **Don't** flash something off-screen.
- **Do** move keyboard focus to the target when the user asked to go there. **Don't** substitute the flash for focus.
- **Do** debounce: one flash per target per trigger. **Don't** re-flash on every keystroke of a validation summary.

### D2D notes

Registers with the `FrameScheduler` only for the ramp/dip/fade segments and must unregister at timeline end — a leaked
continuous tick here is a §11 budget violation. The tint is per-shape opacity on a solid fill (free); no Gaussian glow,
no blend modes. Clamp the expanded radius. Because it paints over the target's subtree, invalidate only the expanded
rect, not the window.

---

## Marquee

### Purpose & when to use

A restrained, single-line scrolling ticker for genuinely continuous, low-priority data streams: build/status feeds,
market or telemetry tickers, "now playing" strips. It is the *only* sanctioned continuous motion in the system besides
progress indicators, and it earns that exception by being ambient data, not decoration. Do NOT use it for
announcements (use `Banner`), for labels that don't fit (truncate with ellipsis + tooltip), or to make static content
feel "alive" — that is exactly the ambient decoration §1.4 bans.

### Anatomy

- Strip: height `Cell` (32px), fill `SurfaceSunken` (a recessed well — ambient content sits below the page, not on
  it), 1px `BorderSubtle`, `RadiusMd`. An edge-docked form (e.g. above a status bar) uses radius 0 and a single top
  hairline.
- Optional pinned label zone at the left: non-scrolling, padding `SpacingMd` horizontal, Small 12px / 600
  `ForegroundMuted` text or a 16px icon, separated from the scroll zone by a 1px `BorderSubtle` divider.
- Scroll zone: items in Body 13px / 400 `ForegroundMuted` — deliberately muted; a ticker must never compete with
  `Foreground` content. Numeric values inside items may use `Foreground`; semantic deltas use `Success.Base` /
  `Destructive.Base` paired with ▲/▼ glyphs (never color alone).
- Item separator: a "·" glyph in `ForegroundSubtle` with `SpacingXl` (24px) on each side; the seamless wrap gap between
  the last and first item is `2 × SpacingXl`.
- Edge fades: at both ends of the scroll zone, a `SpacingXl`-wide linear gradient from the strip's own fill color to
  transparent, painted over the text so items dissolve at the edges instead of clipping hard.

### Variants & sizes

One height. Speed: **slow** (default, proposed token `MarqueeSpeedSlow` = 30 px/s — comfortably readable) and **fast**
(`MarqueeSpeedFast` = 60 px/s, for dense numeric tickers users sample rather than read). Direction follows reading
order: right-to-left in LTR locales, mirrored for RTL. Items may be plain text or interactive links.

### States

- Rest: constant scroll at the configured speed.
- Hover: the scroll decelerates to a stop over 150ms ease-out (an instant freeze is jarring); with interactive items,
  the hovered item underlines and its text steps to `Foreground` (90ms). Scrolling resumes on leave, accelerating back
  over 150ms.
- Pressed / focus-visible (interactive items only): links follow the Button spec's link recipe; the focused item gets
  the §6 focus ring and the ticker stays paused while focus is inside.
- Selected / invalid: not applicable.
- Disabled: static text, no scroll, whole strip at 45% opacity.
- Busy: not applicable — the marquee itself signals liveness; pair with a pinned "Live" label, not a spinner.

### Motion

Continuous translation via a `FrameScheduler` continuous registration — constant speed, never easing while running
(speed changes only for the pause/resume ramps above). Hard requirements: the tick **stops** when the control is
hidden, its window is minimized, or the stream has no items; it pauses on hover and while focus is inside. Reduced
motion: no scrolling at all — the strip shows as many items as fit, statically, with ellipsis, and exposes the full
content via tooltip or an adjacent "Show all" affordance.

### Content & copy

Fragments, not sentences; ≤ 80 characters per item; sentence case; no exclamation marks, no marketing. Prefix
timestamps in Caption 11px style where relevant ("14:02 build #214 passed"). Empty stream: hide the strip entirely, or
show the pinned label with "No activity" in `ForegroundSubtle` — never scroll placeholder text.

### Keyboard & accessibility

A text-only marquee is skipped by the tab order. With interactive items: Tab focuses the strip (pausing it), Left/Right
move between items — the focused item scrolls into view — Enter activates, and Tab/blur leaves and resumes the scroll.
`ForegroundMuted` on `SurfaceSunken` must hold ≥ 4.5:1 (it does in the reference palette); the muted treatment is a
priority signal, not permission to go faint. Motion never conveys unique information — everything scrolling must be
reachable statically (pause, tooltip, or a full-log view).

### Do / Don't

- **Do** reserve it for real streams. **Don't** scroll a static welcome message — ever.
- **Do** pause on hover and focus. **Don't** make users chase moving links.
- **Do** fade items out at the edges. **Don't** hard-clip glyphs mid-character.
- **Do** stop ticking when hidden or empty. **Don't** burn frames scrolling behind another tab.
- **Do** keep speed constant and slow. **Don't** speed up to "catch up" after a pause.

### D2D notes

The heaviest per-frame citizen in the category: invalidate only the scroll zone's rect each tick, never the window.
Measure the item run once per content change and cache it (and use the same measurement API that draws — §11).
Sub-pixel X translation is required for smooth slow scroll, but sub-pixel Y must stay snapped or DirectWrite AA
shimmers. The edge fades are plain linear-gradient fills of the surface color over the text (alpha compositing — no
blend modes, which are out of bounds). Unregister the continuous tick on hide/minimize/dispose; a marquee that ticks
while invisible fails the §11 budget.

## EmptyState

_Status: shipped (`EmptyState`, `View.EmptyState`)._

### Purpose & when to use

The invitation shown when a list, grid, tree or pane has no items, or a search has no matches: one line of what
belongs here, and the action that puts it there. Use it inside the surface that is empty, never as a dialog. Don't use
it for an error (that is `Alert`) or for loading (that is `Skeleton`; a skeleton degrades to the empty state after about
10s, status.md).

### Anatomy

- A centred vertical stack at `SpacingSm`, at most 360px wide, centred in the space its parent gives it.
- **Icon** (optional) — Functional: a 20px outline icon in `ForegroundMuted`. Illustrative: 48px in `ForegroundSubtle`,
  never `Primary`.
- **Line** — Body, `ForegroundMuted`, wrapping, centred. An empty `Text` hides the line and it takes no stack slot.
- **Hint** (optional) — Small 12, `ForegroundSubtle`.
- **Action** (optional) — a Secondary `Button`, `SpacingMd` below the text.

### Variants & sizes

- **Functional** (default) — panes, lists, grids, search results.
- **Illustrative** — a whole page or a large first-run surface.
- One size; the stack fills its host and centres.

### States

Static. The action button runs the Button state matrix. The icon and the text are not hit-test visible.

### Motion

Fades in over 180ms (the open duration, opacity only on the entrance curve; the control has no scale) the first time it
is arranged inside a window; arranging it while detached does not use the fade up. It does not re-fade when hidden and
shown again; it has no hook to detect a later hide and show. Reduced motion: instant.

### Content & copy

One line of what belongs here, at most 60 characters, no period: "No files in this folder", not "There are no files.".
The action restates the verb: "Add file". Show separate copy for an unfiltered empty view and a filtered one ("No
matching files" with a "Clear filters" action). Don't stack two messages.

### Keyboard & accessibility

Only the action takes focus. The line is read as the surface's content.

### Do / Don't

- **Do** name what belongs here. **Don't** apologise or explain the system.
- **Do** offer the action that fills the surface. **Don't** offer an action that does something else.
- **Do** use the Illustrative kind only for whole pages.

### D2D notes

Composed of `Icon`, two `Label`s and a `Button` in a vertical `StackLayout`; the fade drives `Control.Opacity`.
