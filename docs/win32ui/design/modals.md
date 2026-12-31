# Modals & dialogs - design spec

Modals interrupt: they claim the user's full attention until a decision is made, so every control in this category
must earn that interruption and end it cleanly. Shared rules for the whole family: exactly one in-tree modal layer is
active per window at a time (a `WindowDialog` may stack on top as a separate owned window); every modal surface sits at
elevation **Raise 3** with a 1px `Border` outline and `RadiusXl` corners on its exposed edges — except `WindowDialog`, a
real owned OS window that uses its native themed frame and DWM drop shadow instead of the elevation ramp, and its native
window corners instead of `RadiusXl` (see its spec); the shared **scrim** is
a full-window fill of `ScrimModalBackdrop` (§3.6 — the fixed black wash at 110/255 ≈ 43%, identical in both themes)
over an 8px Gaussian-blurred snapshot of the window content (blur is
the §11 budgeted modal-backdrop exception — captured once at open, opacity-ramped with progress, never re-blurred per
frame; when the snapshot is unavailable, fall back to the flat wash alone). Dismissal follows a strict hierarchy —
Esc, then scrim click, then the close X — and each control below states which of the three it honors. Focus is
trapped inside the open modal and restored to the trigger on close, per §10. All copy is sentence case; confirm
buttons are verb-named per §9.

## ModalDialog

### Purpose & when to use
The default in-tree modal: a centered overlay panel for a focused task that must complete or cancel before the user
returns to the page — short forms, pickers, detail views, and settings that do not deserve a whole page. Do NOT use it
for destructive confirmation (use `AlertDialog`), for non-blocking status (use `Toast` or `Banner`), for long forms or
contextual side work the user may want to compare against the page (use `Drawer`), or when the modal must survive as a
real OS window — movable outside the app, stackable, taskbar-aware (use `WindowDialog`).

### Anatomy
- **Scrim** — the shared recipe above; covers the entire host window including chrome-adjacent regions.
- **Panel** — `SurfaceRaised` fill, 1px `Border`, `RadiusXl`, Raise 3 shadow. Horizontally centered; vertically placed
  so the panel's center sits at 45% of host height (slight upward bias reads as "presented", not "dropped"). Panel
  keeps ≥ `SpacingXl` clearance from every window edge; max height 80% of the host.
- **Header** — `SpacingLg` inset on all sides. Title in Title type (16px / 600, `Foreground`) left-aligned; optional
  20px leading semantic icon (see Variants) with `SpacingSm` gap to the title. Close X at top-right: `CellSm` (24×24) hit
  target, 16px stroke glyph, vertically centered on the title line.
- **Body** — `SpacingLg` horizontal inset, `SpacingMd` gap below the header. Body type (13px, `ForegroundMuted` for
  descriptive text, `Foreground` for content the user acts on). When content exceeds the max height, the body alone
  scrolls; header and footer stay pinned. `BodyInset` (default null) replaces this inset per side, measured from inside
  the card border and between the header and footer hairlines; `Padding.Zero` is for a body that brings its own
  padding, such as a tab control.
- **Footer** — `SpacingLg` inset, buttons right-aligned at `Cell` height with `SpacingSm` gaps; the primary action is
  rightmost. A 1px `BorderSubtle` hairline separates footer from body only while the body is scrollable (it doubles as
  the "more content" cue).

### Variants & sizes
- **Small (360px)** — single-question prompts, short pickers.
- **Medium (480px, default)** — forms up to ~6 fields.
- **Large (640px)** — rich content: previews, two-column forms, embedded lists.
- **Auto** — content-sized, clamped between 360px and 80% of host width; for images and code where the content
  dictates the frame.
- **Semantic variant** (`Default`/`Destructive`/`Warning`/`Success`/`Info`) — expressed solely as the 20px leading
  title icon tinted with the semantic base color. The panel border and title text stay neutral: a tinted border would
  dilute the accent-means-interactive rule and make every warning dialog shout.

### States
| Part | State | Recipe |
|---|---|---|
| Panel | rest | `SurfaceRaised` + `Border` + Raise 3. Not interactive; no hover/pressed. |
| Close X | rest | Glyph `ForegroundMuted`, transparent fill. |
| Close X | hover | Fill `Surface2` (one visible step above `SurfaceRaised`), glyph `Foreground`; 90ms in / 140ms out. |
| Close X | pressed | Fill `Surface3`, instant in / 90ms out. |
| Close X | focus-visible | 1px `BorderFocus` + 3px accent halo at 25% alpha outside the `CellSm` (24px) hit rect; `RadiusSm` corners. |
| Scrim | rest | Shared recipe; cursor stays default over it. |
| ModalDialog | busy | Footer primary button swaps its label for a 16px `Spinner` and keeps its width; all dialog input is ignored; Esc/scrim dismissal suspended; focus preserved. |
| ModalDialog | disabled / selected / invalid | n/a at the container level — fields inside carry their own §6 states. |

### Motion
**Pop at expressive tempo**: enter 240ms ease-out, panel fades 0→1 and scales 0.96→1 about its own center; scrim tint
and blur ramp over the same 240ms on their own curve. Exit is the reverse at 150ms ease-in (≈60% of entrance). Reduced
motion: both apply instantly; the blur snapshot still appears (it is state, not motion).

### Content & copy
Title ≤ 48 characters, sentence case, no trailing period ("Rename project", not "Rename Project."). Body ≤ 3 short
paragraphs; put the decision-relevant fact first. Buttons name the result: "Save changes" / "Cancel" — never "OK" /
"Yes". "Cancel" is always literally "Cancel". Use … in a button only when it opens another dialog needing input.

### Keyboard & accessibility
Tab/Shift+Tab cycle within the dialog only (focus trap). Initial focus: first focusable control in the body, else the
default footer button. The focused control gets Enter first; an Enter it does not claim activates `DefaultButton`
(the visually primary button, set by every preset footer and nominated by hand on a custom one). A text field
passes on an Enter it does not handle; one that wires `Submitted` keeps it unless `SubmitConsumesEnter` is false.
Esc closes when `Dismissible`. Neither key leaves the dialog. Closing returns focus to the trigger. Title
`Foreground` on `SurfaceRaised` and button labels must hold ≥ 4.5:1; the hairline footer separator is decorative and exempt.

### Do / Don't
- **Do** keep one primary action per dialog. **Don't** offer two solid accent buttons side by side.
- **Do** let the body scroll under a pinned footer. **Don't** let the dialog grow past 80% host height.
- **Do** disable scrim dismissal while a form has unsaved edits (`ModalDialog.ScrimCloses`). **Don't** silently discard input on scrim click.
- **Do** open follow-up steps in the same dialog frame. **Don't** chain a second centered dialog on top of the first.

### D2D notes
Blur is the one sanctioned Gaussian: snapshot once at open with clipping suspended, then animate scrim/panel opacity
only — never the blur radius. Clamp `RadiusXl` to `min(w,h)/2` before D2D. The Raise 3 shadow animates via opacity
tied to open progress, not blur size. Pixel-snap the footer hairline. Scale about the panel's world-space center via
`TransformPoint` (D2D post-multiplies).

## AlertDialog

### Purpose & when to use
A `ModalDialog` specialization for confirming a destructive or irreversible action: delete, revoke, overwrite, discard. It
exists to make the user read one sentence and choose between a safe exit and a clearly named dangerous verb. Do NOT
use it for reversible choices ("Switch workspace?" — just do it and offer undo via `Toast`), for information-only
messages (use `WindowDialog.ShowMessageAsync` or `Banner`), or for anything with form fields (use `ModalDialog`).

### Anatomy
- **Panel** — as `ModalDialog`, fixed **Small (360px)** width. No close X: the user must pick a button.
- **Icon badge** — 40×40px circle pinned to the body's top-left corner, `Destructive` at 14% alpha fill, 20px
  `Destructive`-base stroke glyph (`TriangleAlert` for destruction, `CircleAlert` for irreversible-but-not-deleting).
  `SpacingLg` above; whether the `SpacingMd` gap falls to its right or below it depends on `ContentAlignment` (see
  "Content alignment" below). An optional `BadgeContent` control (any `Icon`, `Image`, or `Avatar`) may be hosted
  inside the circle in place of the glyph; the tinted ellipse backdrop is always kept and the content is centred
  within the 40px box (small content is never upscaled).
- **Title** — Title type (16px / 600, `Foreground`), left-aligned **beside** the badge by default: badge and title
  share one row and share its top edge, with the title column starting `SpacingMd` right of the 40px circle
  (centered layouts read as consumer-app, not tool) — see "Content alignment" below for the opt-in centered mode,
  where the title stacks under the badge instead. **The title never wraps** — it is a single line and overflow is
  cut with a DirectWrite ellipsis. Keep it short: the default `Left` row gives it a 282px column (334px minus the
  badge column and its gap), so roughly 40 characters at Title size, where `Center` gives it the full 334px.
- **Consequences copy** — 13px `ForegroundMuted`, `SpacingXs` below the title: exactly what happens and what cannot be
  undone, naming the object ("This permanently deletes **quarterly-report.xlsx** and its 3 revisions."). Unlike the
  title this **does** wrap, so it reflows rather than truncating in the narrower `Left` column.
- **Footer** — "Cancel" (outline/neutral button) then the destructive verb button (solid `Destructive` fill, on-color
  text), right-aligned, `SpacingSm` gap.

### Variants & sizes
- **Destructive (default)** — recipe above.
- **Warning** — same geometry with the `Warning` ColorSet for badge and confirm button; for risky-but-recoverable
  actions ("Restart the service").
- **Type-to-confirm** — adds a single `Cell`-height input spanning the **full** body width below the badge-and-copy
  block, `SpacingMd` under it; the destructive button stays disabled until the typed value matches the named object.
  Reserve for bulk or cascade deletions.
- **Content alignment** — `ContentAlignment` (`Left` default / `Center`) drives the badge, title, and message
  together as one block. `Left` is the ROW anatomy above: the badge takes a 40px column at the body's left edge,
  the title and message share the column `SpacingMd` to its right, their top edge level with the badge's, and the
  block is as tall as the taller of the two columns. `Center` stacks them into one column instead — the badge moves
  to the horizontal middle of the full-width content column, the title starts `SpacingMd` below it, and the
  title/message text centre-aligns to match. A centred badge with the text beside it is not offered: it has no
  sensible reading order, and a centred badge over left-aligned text reads as visually broken.
- No size variants: if the explanation doesn't fit Small, the action needs a full `ModalDialog` with real content.

### States
| Part | State | Recipe |
|---|---|---|
| Confirm button | rest | Solid `Destructive` base, on-color text. |
| Confirm button | hover / pressed | `Destructive.Hover` / `Destructive.Pressed` at §6 timings. |
| Confirm button | focus-visible | 1px `BorderFocus` swapped to `Destructive` base + 3px destructive halo at 25% alpha (the invalid-state halo rule generalizes: danger context turns the halo red). |
| Confirm button | disabled | 45% opacity (type-to-confirm not yet satisfied); no hover response. |
| Confirm button | busy | Label swaps to 16px on-color `Spinner`, width held; both buttons ignore input. |
| Cancel button | all | Standard outline-button matrix from the Buttons spec. |
| Panel / scrim | — | As `ModalDialog`, except scrim click does NOT dismiss (see below). |

### Motion
Identical to `ModalDialog` (pop, 240ms in / 150ms out). No extra emphasis motion — no shake, no pulse; the red verb is the
emphasis.

### Content & copy
Title asks or states the action with the object: "Delete 3 files?" — never a bare "Are you sure?". Copy ≤ 2 sentences,
consequence first, remedy second if one exists. The confirm button restates the verb and count: "Delete 3 files";
never "Yes", "OK", or "Confirm". Cancel is "Cancel". No exclamation marks.

### Keyboard & accessibility
Initial focus lands on **Cancel**, so a reflexive Enter is safe; Tab reaches the destructive button deliberately. A
type-to-confirm field takes the initial focus by intent: the destructive button stays disabled until the typed value
matches, so Enter cannot confirm by reflex. Esc
always cancels. Scrim click does nothing (an irreversible choice must be explicit — this is the one modal where
`Dismissible` defaults off). Space/Enter activate the focused button. The destructive fill must hold ≥ 4.5:1 with its
on-color text; the badge glyph vs its 14% tint must hold ≥ 3:1 (the token palette does).

### Do / Don't
- **Do** name the object and count in title and button. **Don't** write generic "Delete item?" when you know the name.
- **Do** default focus to Cancel. **Don't** make the destructive button the Enter default.
- **Do** use type-to-confirm for cascade deletes. **Don't** add a second "Are you really sure?" dialog.
- **Do** keep the danger color on exactly one element pair (badge + button). **Don't** tint the title or border red.

### D2D notes
Everything from `ModalDialog` applies. The badge circle is a plain filled ellipse — no gradient, no glow. Destructive halo
uses the same 25%-alpha outer stroke as the accent halo; only the color changes, so no new render path.

## Drawer

### Purpose & when to use
An edge-docked modal panel (left or right, right by default) for contextual side work: filters, item detail, quick
edit, multi-step config — anything where the user benefits from seeing the page it relates to behind the scrim. Do
NOT use it for a centered decision (use `ModalDialog`), for destructive confirmation (`AlertDialog`), for bottom-anchored
transient pickers (`Sheet`), or for persistent navigation (that is `Sidebar`, which is not modal).

### Anatomy
- **Scrim** — shared recipe.
- **Panel** — `SurfaceRaised`, 1px `Border` on the inner (exposed) edge, Raise 3 shadow cast toward the page. Full
  host height. `RadiusXl` on the two exposed corners only; the docked edge stays square and borderless (it *is* the
  window edge).
- **Header** — `SpacingLg` inset; Title (16px / 600, `Foreground`) left, close X (`CellSm` 24px hit / 16px glyph) right.
- **Body** — `SpacingLg` horizontal inset; `SpacingMd` gap under the header. Scrolls independently when the consumer
  opts in via `ScrollBody` (see Implementation below); otherwise the body grows/clips like any other container.
- **Footer (optional)** — pinned, `SpacingLg` inset, 1px `BorderSubtle` hairline above, primary action rightmost.
- **Resize handle** — a 5px-wide hit zone straddling the inner edge, full height. Invisible at rest (the 1px `Border`
  is the only line); interactive per States.

> Implementation: `Header` and `Footer` are `Control?` slots (mirroring `ModalDialog`), reserved at fixed band heights
> (56 / 60px) and separated from the body by a `Border` hairline painted inside the slide transform, so all three parts
> ride the slide in lockstep. Both default to null, which keeps the plain single-`Content` sheet byte-identical; a
> populated `Header` is inset to clear the close button. `ScrollBody` (default `false`) auto-wraps `Content` in an
> internal `ScrollViewer` filling the body rect when set true — `Content`'s getter always returns the consumer's own
> control regardless, so the wrapper never changes what the app sees or owns. `Sheet` inherits the same three-part
> anatomy and the same `ScrollBody` flag.

### Variants & sizes
- **Right (default)** — detail and edit panels; width 360px default.
- **Left** — filters and scoping panels that conceptually precede the content.
- Width is user-resizable between 280px and 60% of host width; apps may set a different default `Extent`. Persist the
  user's width per drawer purpose across openings.

### States
| Part | State | Recipe |
|---|---|---|
| Panel | rest | Recipe above; container itself not interactive. |
| Resize handle | hover | Inner edge line thickens to 2px `Lerp(Border, Primary.Base, 0.6)` (accent-tinted hint, matching Resizable/DockPane grips); cursor becomes horizontal-resize; 90ms in / 140ms out. |
| Resize handle | pressed (dragging) | 2px full `Primary.Base` line (the visibly STRONGER step — actively interactive), applied instantly; live width tracking. |
| Resize handle | focus-visible | Handle is not tab-focusable; keyboard resize is out of scope for 1.0 (document in known-limitations). |
| Close X | all | Same matrix as `ModalDialog`'s close X, hover fill `Surface2`. |
| Drawer | busy | Body swaps to skeleton rows (containers use skeleton per §6); footer buttons disabled at 45%. |
| Drawer | disabled / selected / invalid | n/a at container level. |

### Motion
**Slide at expressive tempo**: enter 240ms ease-out translating from the docked edge (panel starts fully offscreen)
while the scrim fades on its own 240ms curve; exit 150ms ease-in back out the same edge. The shadow rides the panel;
its opacity ramps with progress. Resize is direct manipulation — zero animation, the panel tracks the pointer.

### Content & copy
Title names the object or task, not the control: "Filter results", "Edit customer", never "Drawer". Empty body state
(e.g. nothing selected): one 13px `ForegroundMuted` line plus a 20px `ForegroundMuted` glyph, centered — "Select an
item to see its details." Footer verbs per §9 ("Apply filters", not "OK").

### Keyboard & accessibility
Focus trap while open; initial focus to the first focusable body control. Esc closes (when `Dismissible`), scrim click
closes, close X always closes. Focus returns to the trigger. Tab order: header close X last, so the body is reached
first. Resize handle changes are pointer-only in 1.0; ensure the default width never truncates the footer's buttons.

### Do / Don't
- **Do** persist the user's chosen width. **Don't** reset to `Extent` every open.
- **Do** round only the exposed corners. **Don't** apply `RadiusXl` to the docked edge (it leaks background).
- **Do** cast the shadow toward the page. **Don't** draw a shadow off the docked edge into the window frame.
- **Do** use a footer for commit/cancel of drawer edits. **Don't** auto-commit on scrim dismiss when edits exist —
  block dismissal instead.

### D2D notes
Rounded-one-side geometry: build a path with two rounded and two square corners rather than clipping a full rounded
rect (clip would antialias the docked edge). During slide, translate the finished panel layer — do not re-layout per
frame. Handle hover line is a pixel-snapped 2px fill, not a stroked border swap, so the 1px rest border never
"jumps". Blur snapshot rules identical to `ModalDialog`.

## Sheet

### Purpose & when to use
A bottom-docked modal panel for transient, coarse interactions: bulk-action bars on selections, quick pickers,
share/export flows — content the user glances at and dismisses. Prefer a `Sheet` when the trigger lives near the
bottom of the window or when the content is wide and shallow. Do NOT use it for deep forms (use `Drawer` — vertical
space is the scarce axis in a sheet), for centered decisions (`ModalDialog`), or as a status area (that is `StatusBar`).

### Anatomy
- **Scrim** — shared recipe.
- **Panel** — `SurfaceRaised`, full host width, docked to the bottom edge; 1px `Border` along the top edge only;
  `RadiusXl` on the two top corners; Raise 3 shadow cast upward.
- **Grab handle** — a 36×4px pill (radius = half height), horizontally centered, `SpacingSm` from the top edge, fill
  `ForegroundSubtle`. It is the sheet's drag affordance and a visual signature; always shown.
- **Header (optional)** — Title (16px / 600) left, close X right, `SpacingLg` inset, starting `SpacingSm` below the
  handle.
- **Body** — `SpacingLg` inset; scrolls when taller than the panel and the consumer opts in via `ScrollBody`
  (`Drawer`'s flag; see Drawer's Implementation note above).
- Default height 480px; user-draggable via the handle between 240px and 90% of host height.

> Implementation: `ShowDragHandle` (default `true` on `Sheet`, `false` on `Drawer`) paints the pill and enables
> swipe-down-to-dismiss; it is inert unless `Side` is `Bottom`, so the affordance and the gesture only ever appear on a
> bottom-anchored sheet. The pill sits inside the existing content inset and reserves no space, so the flag never moves
> the header, body, or footer — a `Drawer` with it off is byte-identical. Its hit region is the full-width handle row
> (the strip from the top edge down past the pill), derived from the same rect the pill is painted from so the two
> cannot drift. The drag drives the *existing* open-progress scalar rather than a second animation path: the frame tick
> yields entirely while a drag is live, and the easing curve collapses to the identity so the panel tracks the pointer
> one-to-one. That identity mapping is held through the release tween as well, not dropped at the release: swapping
> mappings mid-flight re-reads the same unchanged scalar through the front-loaded entrance curve and teleports the panel
> by most of its travel. It is dropped only once a tween settles, where the two mappings agree exactly. The trade is
> deliberate — **the post-release spring-back and exit travel at constant velocity rather than on the eased curve this
> section specifies above**, in exchange for provable continuity at both seams with no numeric inversion of the bezier.
> The gesture obeys `Dismissible` like `Esc` and the scrim click do (the pill still paints when it is off — it is the
> sheet's signature). A drag whose mouse capture is stolen mid-gesture resolves as an incomplete drag and springs back;
> it never dismisses on the user's behalf. The pill ramps `ForegroundSubtle` (rest) → `ForegroundMuted` (hover) →
> `Foreground` (dragging), with a hand cursor over the handle row (the same band that starts the drag). That is the
> stock `CursorType.Hand` — `CursorType` has no grab value — not a true grab-hand glyph; `CustomCursor` is the escape
> hatch if one is wanted later. Handle-driven height resizing is not implemented yet.

### Variants & sizes
- **Standard (480px, default)** — pickers, action grids.
- **Compact (240px)** — single-row action bars over a selection.
- **Tall (90%)** — near-fullscreen browsing (e.g. an emoji/asset gallery); still visibly a sheet because the top
  corners and handle remain.

### States
| Part | State | Recipe |
|---|---|---|
| Grab handle | rest | `ForegroundSubtle` pill. |
| Grab handle | hover | `ForegroundMuted`, cursor hand; 90ms in / 140ms out. |
| Grab handle | pressed (dragging) | `Foreground`; sheet height tracks the pointer live. |
| Close X | all | Same matrix as `ModalDialog`'s close X. |
| Sheet | busy | Body swaps to skeleton; handle stays interactive so the user can still dismiss. |
| Sheet | disabled / selected / invalid / focus-visible | n/a at container level; handle is pointer-only. |

### Motion
**Slide at large-surface tempo**: enter 320ms ease-out translating up from the bottom edge, scrim fading in parallel;
exit ~190ms ease-in downward. Drag-to-dismiss: releasing after dragging the sheet below 60% of its opened height (or
with downward velocity) dismisses; otherwise it springs back over 150ms — but see the Implementation note in *Anatomy*
above: once a drag has been live, the shipped renderer runs the spring-back and the exit tween at **constant velocity**,
not on the eased curve this section specifies, so the pointer-tracking-to-tween handoff stays numerically continuous.
Reduced motion: instant show/hide but drag still tracks (it is manipulation, not animation).

### Content & copy
Title optional; when the content is self-evident (an action grid), omit the header entirely — handle plus content is
the minimum anatomy. Action labels sentence case, ≤ 24 characters. Empty state as `Drawer`.

### Keyboard & accessibility
Esc closes; scrim click closes; close X (when the header exists) closes. Focus trap and trigger-restore as the rest of
the family. Initial focus: first focusable body control; a header-less action sheet focuses its first action. The
handle is pointer-only — every outcome reachable by drag (dismiss) must also exist as a key (Esc). Contrast: handle at
`ForegroundSubtle` is an affordance, not information, and is exempt from the 4.5:1 text rule but must stay ≥ 3:1
against `SurfaceRaised`.

### Do / Don't
- **Do** keep the handle even with a header. **Don't** treat the handle row as dead space — it drags.
- **Do** use Compact for selection action bars. **Don't** stack a sheet on top of a drawer or dialog.
- **Do** spring back from an incomplete dismiss drag. **Don't** snap heights discretely during drag.
- **Do** cast the shadow upward. **Don't** put critical commit buttons in a sheet the user may flick away — use a
  `ModalDialog` footer instead.

### D2D notes
Top-corners-only rounding via a mixed-corner path (same rule as `Drawer`). Drag tracking must translate the composed
layer per frame through `FrameScheduler` and stop ticking when idle. Spring-back is a 150ms position tween, not a
physics sim. Blur snapshot per the shared rule; do not re-snapshot during drag.

## WindowDialog

### Purpose & when to use
A real owned, modal, top-level window with its own chrome: for system-style messages, flows a user might drag aside to
read the app underneath, dialogs that outlive layout changes of the main window, and dialog stacks (a dialog opened
from a dialog). Modality is native — the owner is input-disabled while it is open. Do NOT use it for quick in-context
tasks that belong visually inside the app (use `ModalDialog` — an extra OS window is heavier in every way), and never for
destructive confirmation without the `AlertDialog` content recipe applied to its body.

### Anatomy
- **Window** — themed frame: `SurfaceRaised` client background, 1px `Border` window outline, native DWM shadow (the
  elevation ramp does not apply to real windows — DWM owns their depth).
- **Title bar** — standard `WindowTitleBar`: 13px title text, close button only (no minimize/maximize — modals are
  decisions, not workspaces). `ShowTitleBar = false` removes the strip for a command palette, whose field starts at the
  top edge; it leaves no close button and no drag area, so keep Escape working.
- **Body** — `SpacingLg` (16px) content inset. Message preset: 24px semantic stroke glyph top-left, message text
  (13px, `Foreground`) beside it with `SpacingMd` gap, wrapping to the dialog width. The window grows to fit the
  wrapped message up to a 480px body cap; past that the message body scrolls (overlay scrollbar) instead of growing.
  Custom content under `MaxHeightFraction` scrolls as a whole; `ScrollsContent = false` leaves the scrolling to content
  that keeps a part of itself in place, such as a tab strip.
- **Footer** — buttons right-aligned at `Cell` height, `SpacingSm` gaps, 80px minimum button width, sat inside a
  full-width footer band that spans the dialog edge to edge — not an inset child `Divider` — whenever a footer
  exists (`ShowFooterDivider`, on by default); a dialog with no footer never draws the band's hairline, and the
  band's own top border is the hairline itself, painted flush against the window's left/right edges rather than
  inset by the body's `SpacingLg` padding. The band carries 12px of air above and below the buttons, matching
  `ModalDialog`'s footer rhythm so all three dialog types (`WindowDialog`, `Dialog`, `AlertDialog`) read
  identically below the body. A custom-content host that already paints its own hairlines (e.g. the file
  dialog) opts out.
- Placement: `CenterOwner` default; `CenterScreen` for pre-window startup errors.

### Variants & sizes
- **Small (360px)** — one-liner messages. **Medium (480px, default)** — most messages and prompts. **Large (640px)**
  — detailed reports, license text. **Auto** — sized to explicit content.
- **Semantic variant** — tints the body glyph with the semantic base color; `TintedCaption` additionally fills the
  title bar with the semantic subtle recipe (14% alpha) — reserve TintedCaption for errors that must be unmissable.
- **Button presets** — OK / OK-Cancel / Yes-No / Yes-No-Cancel exist for system parity, but custom verb-named footers
  are the house style; presets are the fallback, not the default choice.
- **Resizable** — off by default; enable only for Large content the user may want to expand.

### States
| Part | State | Recipe |
|---|---|---|
| Footer buttons | full matrix | Per the Buttons spec: rest/hover/pressed/focus-visible/disabled/busy all apply. |
| Title-bar close | rest / hover / pressed | Glyph `ForegroundMuted`; hover fill `Surface2` + `Foreground`; pressed `Surface3`. |
| Owner window | while open | Input-disabled via `EnableWindow` and dimmed by the `ScrimOwnerDim` wash (§3.6, black at 100/255 ≈ 39%), blurred with the same `FillRoundedRectBackdropBlur` primitive the dialog itself uses (`Window.DisabledBackdropBlur`, default on; skipped while minimized) — matching window-shell.md's Blocked state; the dim is what carries the "blocked" signal across the window boundary, the blur is a cross-window echo of the dialog's own backdrop treatment. |
| Owner window | clicked while blocked | The OS surfaces the click on the disabled owner as a `WM_NCACTIVATE` activation attempt; the owner forwards it to the topmost blocking dialog's `FlashAttention()`, so the click flashes the dialog instead of doing nothing. |
| WindowDialog | attention flash | `FlashAttention()` — a short accent card-ring pulse (`PulseCount` bounces at the §7 expressive tempo, driven by the window's `FrameScheduler`, stops when settled — no idle tick) plus a taskbar/OS `FlashWindowEx`. Fired on a blocked-owner click; reduced motion skips the in-window pulse but keeps the OS flash. Because the caption is client-drawn, `WM_NCACTIVATE` is also routed into the title bar's active state so the OS flash actually repaints it. |
| WindowDialog | busy | Default button swaps to a 16px `Spinner`, close button disabled at 45%. |
| WindowDialog | disabled / selected / invalid | n/a at window level. |

### Motion
None beyond the OS for open/close: the window appears and disappears with stock DWM behavior. The motion budget in
this family is spent on in-tree overlays; a real window animating its own frame reads as broken. Internal content
follows normal control motion. The one sanctioned frame-level motion is the blocked-owner attention flash above — a
brief, one-shot accent card-ring pulse fired only on a blocked interaction, not an ambient animation.

### Content & copy
Title = the subject, ≤ 32 characters ("Update available", not "Information"). Message states fact then next step:
"The file could not be saved. Check that the folder still exists and try again." Verb-named buttons preferred over
presets; when presets are unavoidable, pair Yes/No with a question-form message. Never both a titlebar title and a
repeated bold heading in the body.

### Keyboard & accessibility
The focused control gets Enter and Esc first, so Enter activates the focused button and Esc closes an open dropdown
before it closes the dialog. An Enter nothing claims activates the default (visually primary) button, or a custom
footer's `DefaultButton`; an Esc nothing claims triggers Cancel/No/close (maps to `DialogResult.Cancel`), or clicks a
custom footer's `CancelButton`. Tab cycles the dialog's controls. Initial focus, shown with the focus ring, goes to
the first of: `InitialFocusButton` when it is enabled and visible; the current preset's button for
`InitialFocusResult` when it is enabled and visible; the first enabled, visible, writable text field
(`TextBox` or `Textarea`) in Tab order, so typing straight after opening lands in it; the safest button (Cancel where
present, else the default), so a reflexive Enter cancels an OK/Cancel dialog without a field. Check boxes, combo boxes,
radio groups and lists never take it. A prefilled single-line field opens with all its text selected, so typing
replaces it; a multi-line one opens with the caret at the start and nothing selected. Tool windows follow the same
rule, and a focus call in the `onShown` callback still wins over all of it. Focus
returns to the owner's previously focused control on close. Stacked dialogs: only the topmost accepts input; closing
returns control to the one below. Alt+F4 equals the close button.

A preset's footer buttons are private and rebuilt with the content, so `InitialFocusButton` cannot name one.
`InitialFocusResult` is how a preset dialog nominates its own button by its `DialogResult`: a Push dialog sets
`DialogResult.OK` so it opens on Push even beside a text field, and a Settings dialog sets `DialogResult.Cancel`. It is
looked up in the footer the latest rebuild made, so it survives a `ConfirmText` change, and is skipped when that
footer has no such button (a custom `Footer`, or a preset without it) or the button is disabled or hidden.

### Do / Don't
- **Do** stack a `WindowDialog` above another when a dialog must spawn a dialog. **Don't** stack two in-tree `ModalDialog`s.
- **Do** use `ShowAsync` and await the result. **Don't** spin a nested message loop.
- **Do** reserve `TintedCaption` for unmissable errors. **Don't** tint every informational dialog's caption.
- **Do** keep minimum button width 80px so "Cancel" and "Retry" match. **Don't** let preset buttons shrink to text.

### D2D notes
The dialog owns its render target; theme changes must reach it via the theme-refresh walk (owned windows are not in
the main visual tree). No scrim/blur here at all — the owner keeps rendering untouched. DWM provides the drop shadow;
do not also draw a Raise 3 shadow inside the window bounds.

## ThemedDialogs

### Purpose & when to use
`ThemedDialogs` (`Dialogs/ThemedDialogs.cs`) is the framework's **synchronous, blocking-modal convenience API** over
the everyday dialogs — a message box, a one-line text prompt, and the open/save/folder pickers — all rendered with
Win32UI controls on the current theme and modal to the foreground window. It is a static facade that drops into the
same call sites as the native `MessageBox` / `GetOpenFileName` helpers, so porting code keeps its shape:
`ThemedDialogs.Confirm(…)` returns a `bool`, `ThemedDialogs.Prompt(…)` returns the entered `string?`,
`ThemedDialogs.OpenFile(…)` returns the chosen path. Use it for quick imperative "ask and wait" flows where an `await`
would be awkward (a menu handler, a console-style tool). Do NOT use it when you need the async, presentation-aware
pickers (separate OS window vs in-window overlay) — that is `FileDialogs` — or when the surrounding code is already
async and can `await` a `WindowDialog` / `ModalDialog` result. **Its message methods overlap `WindowDialog`'s message
presets**: both raise a themed, button-preset message box; `ThemedDialogs` is the terse synchronous front door,
`WindowDialog.ShowMessageAsync` the awaitable one — pick by whether the call site can `await`.

### Anatomy
No surface of its own — each call builds a `WindowDialog` (custom title bar) and runs it in a nested message loop,
centered on and modal to `DialogModalHost.ActiveOwnerWindow()`: the foreground window when it is one of the app's own,
otherwise the app's last visible, enabled window, otherwise none:
- **Message** (`Info`, `Warning`, `Error`, `Confirm`) → a themed message box: title, a leading semantic glyph
  (`Information` → Info, `Warning` → Warning, `Error` → Destructive; `Question` and `None` carry none), the message body, and a button preset (`OK`, or `YesNo` for
  `Confirm`) — the same message-preset recipe `WindowDialog` uses.
- **Prompt** → an input dialog: the message as a field label above a single `TextBox` seeded with an optional default,
  `OK` / `Cancel`. Enter in the text box accepts and Esc cancels, through the box's own events.
- **OpenFile / SaveFile / SelectFolder** → the two-pane file browser (File dialogs, below) in the matching mode, with
  an optional filter, initial directory, and default name.

### Variants & sizes
The variant is the method, not an enum:
| Call | Dialog | Returns |
|---|---|---|
| `Info` / `Warning` / `Error` | Message box, `OK` preset | void |
| `Confirm` | Message box, `Yes` / `No`, no glyph | `bool` (true = Yes) |
| `Prompt` | Single-line input | `string?` (null = cancelled) |
| `OpenFile` / `SaveFile` / `SelectFolder` | File browser (Open / Save / Folder) | `string?` path (null = cancelled) |

Sizes are the underlying dialogs': message boxes and the prompt follow `DialogSize` (Medium); the file browser is
the same window host `FileDialogs` uses (1040×660, 680×540 for folders), resizable, never smaller than that.

### States
n/a at the API level — every state (button hover/press/focus, invalid input, busy) belongs to the hosted message /
input / file-browser dialog and follows its own spec. The call blocks until the dialog closes.

### Motion
None of its own — the presented dialog animates per its own spec.

### Content & copy
When the caller passes no title, each method defaults to the semantic word ("Information", "Warning", "Error",
"Confirm", "Input", "Open file", "Save file", "Select folder"); real apps should pass a specific subject and verb per
§9 ("Delete project?", not "Confirm"). `Confirm`'s buttons are the standard Yes / No — for a destructive choice prefer
an `AlertDialog` with a named verb button. `Prompt`'s message is the field's question, sentence case, no trailing colon.

### Keyboard & accessibility
Inherited from the hosted dialog: Enter activates the focused button, else the default one (in the file pickers,
Enter confirms from the list and the file-name box, not from anywhere in the window), Esc cancels, Tab traps
within the modal, focus returns to the owner on close (§10). Because the API is synchronous it must be called on the UI thread; it presents the
modal on the active window and returns the result inline.

### Do / Don't
- **Do** use `ThemedDialogs` for terse imperative prompts in synchronous code. **Don't** reach for it inside an async
  flow that can `await` a `WindowDialog` — the awaitable path never blocks the message loop.
- **Do** use `FileDialogs` when you need the async pickers or to choose the presentation. **Don't** hand-roll that
  around `ThemedDialogs`.
- **Do** pass a real title and message per §9. **Don't** ship the bare "Confirm" / "Are you sure?" defaults.
- **Do** use `AlertDialog` for destructive confirmation. **Don't** gate a delete behind a plain `Confirm` Yes / No.

### D2D notes
None of its own — rendering, scrim/blur, and shadows all belong to the hosted message / input / file-browser dialog and
its host (`WindowDialog` or the in-tree modal overlay). See those specs.

## File dialogs

### Purpose & when to use
The framework's own open / save / folder pickers: a two-pane browser presented in a `WindowDialog` (default) or as an
in-tree modal overlay for kiosk-style apps. Use them whenever the app needs a themed, consistent file pick. Do NOT
build ad-hoc file lists in a generic `ModalDialog`, and do not use the save dialog for naming non-file objects (a plain
`ModalDialog` with one input is lighter).

### Anatomy
Edge-to-edge inside its host (regions carry their own padding):
- **Toolbar row** — `Cell` height + `SpacingSm` vertical inset, on `SurfaceHeader` with a 1px `BorderSubtle` bottom
  hairline. Left: back / forward / up icon buttons (`CellSm` 24px square, 16px glyphs). Center: breadcrumb bar fills
  remaining width — each segment a text button (13px), 16px chevron separators in `ForegroundSubtle`, current segment
  in Emphasis (14px / 600, `Foreground`), overflow collapsing head segments into a "…" menu button. Right: search
  well, 200px, `SurfaceSunken` fill, `RadiusMd`. The "New folder" action does NOT live here — see Footer.
- **Nav rail** — left pane, 200px wide, `SurfaceSidebar`, 1px `BorderSubtle` right hairline. Items are `Cell`-height
  rows: 16px glyph + 13px label, grouped (Quick access, This PC, Drives) with Small (12px / 600, `ForegroundMuted`)
  group headers; drives show a 4px capacity bar in `Primary` on a `SurfaceSunken` track under the label. Active item
  carries the §2 current-item marker.
- **File list** — fills the center on `SurfaceRaised`. Rows `Cell` height, `SpacingMd` horizontal inset: 16px type
  glyph, name (13px `Foreground`, middle-truncated), then right-aligned columns for size and modified date (12px,
  `ForegroundMuted`). Column headers Small (12px / 600, `ForegroundMuted`) with sort chevrons. Folders sort first.
- **New-folder row editor** — creating a folder inserts a placeholder row into the listing and opens a full framework
  `TextBox` on the painted path over that row, filling the row's content rect verbatim and drawing its own themed box
  (`SurfaceSunken` fill, 1px themed border, `RadiusMd`, text vAlign-centred across the full row height) — the host
  paints no chrome of its own, so the rounded corners and vertical centring are the built-in field's, not a
  reimplementation. Presses inside that rect belong to the field, not the list — left places the caret, right opens
  the field's own cut/copy/paste menu — so neither selects or activates a row nor ends the session; a press outside
  it still commits, Explorer-style. Anything that moves the rows (scroll, resize, listing rebuild) dismisses the
  editor, since it is pinned to one rect.
- **Preview pane** — right, 240px, collapsible; image thumbnail fitted within `RadiusLg` bounds plus a metadata stack
  (name, type, size, dates) in 12px `ForegroundMuted`. Hidden automatically below 720px dialog width.
- **Footer** — `SpacingLg` inset, 1px `BorderSubtle` top hairline: "File name" labelled input (fills), type filter
  `ComboBox` (200px), then Cancel and the primary verb button. "New folder" sits at the LEFT of the same action row
  as a labelled Outline button with a leading `FolderPlus` glyph — not an icon button, and not in the toolbar — and
  is enabled whenever a directory is listed, in **every** mode including Open. (It is disabled only at the drives
  view, where there is no directory to create in.)

### Context menus
Right-click reaches one of two menus, both plain `ContextMenu` instances with no icons — text labels only, matching
this dialog's own restraint elsewhere:
- **On a file/folder row** — Rename, Delete, a separator, Cut, Copy, a separator, Copy path, Copy name. Rename is
  disabled across a multi-selection (there is no sensible target). There is deliberately **no Open entry**: double-click
  and Enter are the dialog's only activation paths, and a redundant menu Open would just be a second way to do what a
  right-click itself doesn't do.
- **On the empty area below the rows** — New folder, Refresh, Paste; nothing else. New folder and Paste are disabled
  at the drives view (there is no directory to create in or paste into); Paste is additionally disabled whenever the
  clipboard holds no files.

Every command here is synchronous, on the UI thread, with no progress indicator, no batching, and no undo — Explorer's
shape for a plain desktop file manager, not a copy-engine's. A multi-item operation (Delete, Paste) stops at the first
failure and reports it, leaving whatever already completed on disk rather than rolling it back; a locked or
already-existing target is the common case, surfaced as a themed error dialog naming what went wrong.

### Variants & sizes
- **Open file** — footer input read-only reflecting selection; primary "Open"; double-click a file accepts.
- **Save file** — editable name input (pre-selected sans extension on open); primary "Save";
  picking an existing file fills the name and confirming raises an overwrite `AlertDialog` ("Replace report.pdf?" /
  button "Replace file").
- **Open folder** — list shows folders only; primary "Select folder" acts on the current directory when nothing is
  selected.
- Default dialog size Large (grows to fit); minimum 640×420 with the preview pane auto-hidden.

### States
| Part | State | Recipe |
|---|---|---|
| File row | rest | Transparent on `SurfaceRaised`. |
| File row | hover | `Surface2` fill; 90ms in / 140ms out. |
| File row | pressed | `Surface3`, instant. |
| File row | selected | `SelectionFill` (`Primary.Base` at 14% α=36, composited source-over) + `Foreground` text; multi-select in open mode extends it. |
| File row | focus-visible | Selection recipe + 1px `BorderFocus` inset ring on the row (keyboard navigation must be traceable without hover). |
| File row | disabled | Filtered-out types at 45% opacity, not hidden, in open mode; hidden-attribute files render name and glyph in `ForegroundSubtle`. |
| Nav item | matrix | As Sidebar: hover `Surface1` on `SurfaceSidebar`, active = 1px `Primary` border + `Primary` 14% `SelectionFill`. |
| List | busy | Directory loading swaps rows for skeleton rows; breadcrumb and nav stay interactive. |
| List | empty | Centered 20px `ForegroundMuted` folder glyph + "This folder is empty." |
| Name input | invalid | `Destructive` border + 12px message below ("A file name can't contain \\ / : * ? \" < > |."); primary disabled while invalid. |

### Motion
The dialog itself follows its host (`WindowDialog`: none; overlay: `ModalDialog` pop). Directory changes cross-fade the
list content over 150ms ease-out — no sliding, direction is ambiguous in a tree. Preview pane collapse/expand is an
unfold at 180ms. Sort re-orders instantly. Search debounces the listing refresh 200ms after the last keystroke — the
field's own text updates on every keystroke, only the directory walk waits; Enter and clearing the field (its built-in
clear button) bypass the delay and refresh immediately.

### Content & copy
Primary button is always the mode verb: "Open", "Save", "Select folder" — never "OK". Breadcrumb segments show real
folder names untruncated up to 160px, then middle-truncate. Search placeholder: "Search this folder". Type filter
entries: "PNG images (*.png)". Error copy states the remedy, per §9.

### Keyboard & accessibility
Arrow keys move row focus; Enter opens folders / accepts files; Backspace goes up one level; Ctrl+A selects all
(multi-open); typing performs prefix jump in the list; Ctrl+F focuses search. With the list focused, the row menu's
verbs have their usual keys in every mode: F2 renames the one selected row, Delete deletes the selection (after the
same confirmation), Ctrl+X and Ctrl+C cut and copy it, and Ctrl+V pastes into the listed folder. A key typed in a
text field (search, file name, an inline editor) stays that field's own. Tab order:
toolbar → nav rail → list → preview → footer. Esc cancels the whole dialog. Focus is never lost on navigation: entering
a folder focuses its first row; an emptied selection moves focus to the nearest row. Row text at 13px `Foreground` on
`SelectionFill` must hold ≥ 4.5:1 (the 14% recipe does).

### Do / Don't
- **Do** keep type glyphs monochrome `ForegroundMuted` (folders included) — color belongs to selection and thumbnails.
  **Don't** rainbow-tint file types.
- **Do** middle-truncate long names (extension stays visible). **Don't** end-truncate "…".
- **Do** confirm overwrites with an `AlertDialog`. **Don't** rely on the row highlight as the only overwrite warning.
- **Do** auto-hide the preview pane below 720px and re-run layout. **Don't** just toggle visibility without a layout
  pass (the pane leaves a hole).
- **Do** show filtered-out files at 45% in open mode. **Don't** silently hide them — users doubt the folder contents.

### D2D notes
Thumbnails decode on a background thread and marshal to the UI loop before drawing; draw premultiplied bitmaps, cache
per path+size, and evict on navigation. Virtualize rows — paint only the viewport slice; skeleton rows reuse one
geometry. Capacity bars and hairlines pixel-snap. Sort chevrons and type glyphs come from the shared `IconKind` path
cache; never rebuild path geometry per frame.
