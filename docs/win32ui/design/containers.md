# Containers - design spec

Containers give a page its structure: they group, separate, disclose, and partition content without competing with it.
Everything in this category obeys the hairline discipline of the [design system](../design-system.md): every visible
container is delimited by a 1px `Border` (or `BorderSubtle` for in-flow separators), and **only Card casts a shadow**
(Raise 1) — Panel, Accordion, Resizable, and the rest express hierarchy purely through the surface raise ladder.
Freestanding containers round at `RadiusLg`; in-flow structural boxes stay square unless the spec below says otherwise.
Default interior padding is `ContainerPadding` (16) and the default content gap is `StackGap` (12). Disclosure motion is
always the §7 **Unfold** pattern; "current position" is always expressed with the accent (the §2 current-item marker or
accent pill), never with a bespoke marker. Containers themselves are mostly non-interactive; where a part is
interactive (a disclosure header, a drag handle, a carousel arrow) that part implements the full §6 state matrix — the
surrounding box does not.

---

## Card

### Purpose & when to use
Card is the unit of grouped, elevated content: a self-contained chunk of information or a summarized entity (a stat, a
setting group, a preview) that reads as one object lifted off `SurfaceBase`. Use it when the group benefits from a
visual boundary *and* altitude. Do NOT use Card for purely structural regions (use **Panel** — no shadow, role
surfaces), for list rows (use list/DataGrid row selection styling), or for floating content (use **Popover** /
**ModalDialog**, which own the higher elevation ramp).

### Anatomy
- **Container**: `SurfaceRaised` fill, 1px `Border`, `RadiusLg` corners, Raise 1 shadow. Padding `ContainerPadding`
  (16) on all sides; vertical stack gap `StackGap` (12).
- **Header** (optional): title in Title (16/600) `Foreground`; optional description directly below in Small (12)
  `ForegroundMuted`, gap `SpacingXs` (4). Optional trailing action (icon button `CellSm` 24, or a menu trigger)
  top-aligned with the title, right edge flush with the padding box.
- **Body**: free content. First child sits `StackGap` below the header block.
- **Footer** (optional): separated from the body by a full-bleed 1px `BorderSubtle` hairline (runs edge to edge,
  ignoring horizontal padding). Footer interior padding: `SpacingMd` (12) top/bottom, `ContainerPadding` sides. Actions
  right-aligned, gap `SpacingSm` (8); primary action rightmost.
- **Media slot** (media card): an image or chart bleeding to the card edges — zero padding on its sides, clipped to the
  card's top corners at `RadiusLg`. Text content below resumes normal padding.

### Variants & sizes
- **Static card** (default): informational grouping; no pointer states.
- **Interactive card**: the whole card is one click target (opens a detail view). Requires a visible affordance: hand
  cursor plus the hover-raise recipe below. Never mix an interactive card with more than one embedded action.
- **Selectable card**: used in pickers/galleries; carries the `SelectionFill` selection recipe (§3.4).
- **Media card**: media slot on top (or left at ≥ 2:1 aspect layouts, media column width 40% max).
- **Semantic border**: `BorderVariant` recolors the 1px border with a semantic base color (`Destructive`, `Warning`,
  `Success`, `Info`) for status-bearing cards — always paired with an icon or text stating the status.
- Sizes: no size axis; a card is content-sized. Minimum width 200px so the header never wraps mid-word.

### States
| State | Recipe |
|---|---|
| Rest | `SurfaceRaised` + 1px `Border` + Raise 1 shadow. |
| Hover (interactive/selectable only) | Border → `BorderHover`; shadow opacity ramps Raise 1 → Raise 2 values (animate opacity only). 90ms in / 140ms out. |
| Pressed | Fill → `Surface2`; shadow back to Raise 1. Instant in / 90ms out. |
| Focus-visible | 1px `BorderFocus` + 3px accent halo at 25% alpha outside the bounds (§6). |
| Selected | `SelectionFill` (`Primary.Base` at 14% α, composited source-over the fill) + 1px `Primary` border; content colors unchanged (`Foreground`). |
| Disabled | Content at 45% opacity; border → `BorderSubtle`; shadow removed; no cursor change. |
| Busy | Footprint kept; body content swaps to `Skeleton` rows; header stays live. |
| Invalid | Not applicable — validation belongs to the fields inside, not the card. |

### Motion
Hover-raise: shadow opacity + border color, 90ms ease-out in, 140ms out (§7 micro). Selection wash: 150ms. No entrance
animation when a card appears in normal layout; cards inside a Transition/Swap inherit that container's motion.

### Content & copy
Title is sentence case, one line, truncate with ellipsis at container width (no wrapping titles). Description max two
lines, then truncate. Footer buttons name results ("Save changes", "View report"). Empty card body: one
`ForegroundMuted` line stating what belongs here plus the action that adds it ("No alerts yet. Create your first
rule.").

### Keyboard & accessibility
Static cards are not in the tab order. Interactive/selectable cards are focusable: Enter/Space activates, focus ring
per §6. Embedded actions (footer buttons, header menu) tab in visual order after the card itself. Title contrast is
`Foreground` on `SurfaceRaised` (≥ 4.5:1 by token). Never signal selection by border color alone — the 14% wash plus
border together carry it.

### Do / Don't
- **Do** keep one primary action per card. **Don't** stack three buttons of equal weight in a footer.
- **Do** bleed media to the edges and clip to the top corners. **Don't** inset an image inside the padding box with its own border.
- **Do** use Panel for plain structural regions. **Don't** nest a Card inside a Card — flatten or use a hairline-separated section.
- **Do** pair a semantic border with an icon/text. **Don't** let a red border be the only invalid signal.
- **Do** keep the 1px border under the shadow. **Don't** remove the border "because the shadow shows the edge" — dark theme shadows are too soft to define one.

### D2D notes
Clamp `RadiusLg` to `min(w,h)/2` before D2D. Hover-raise must animate shadow *opacity* between the Raise 1 and Raise 2
values, never blur radius (per-frame blur is out of budget). Media clip is a rounded-rect clip on the top corners only
(path clip, radius-clamped). Shadow layers must not be clipped by a parent Panel — hosts need overflow visible around
cards.

---

## Collapsible

### Purpose & when to use
A single disclosure: one header that shows/hides one region of secondary content (advanced options, long descriptions,
raw output). Use it when content is useful but not needed at first glance. Do NOT use it for groups of related sections
(use **Accordion**), for switching between peer views (use **TabControl**), or for content that must float over the
page (use **Popover**/**Drawer**).

### Anatomy
- **Header row**: height `Cell` (32), full available width, transparent at rest (it belongs to the host surface).
  Label in Emphasis (14/600) `Foreground`, left-aligned, vertically centered, leading padding `SpacingSm` (8).
- **Chevron**: 16px `ChevronRight` glyph, `ForegroundMuted`, trailing-aligned with `SpacingSm` right padding by
  default (`ChevronPlacement` can lead instead; see Variants). Points
  right when closed, rotates to point down (90°) when open.
- **Content region**: starts flush under the header, no extra top gap (the content brings its own padding). Indent
  content by `SpacingSm` only when the collapsible sits inside a form; otherwise flush left with the label.
- No border of its own; when a boundary is needed the Collapsible sits inside a Panel or Card that provides it.

### Variants & sizes
- **Default** (32px header): settings panes, tool options.
- **Compact** (`CellSm` 24 header, Body 13/600 label): dense inspector sidebars.
- **Leading chevron**: `ChevronPlacement` puts the chevron at the leading inset (`SpacingSm`) with the title
  `SpacingXs` after it; header actions stay trailing. Default `Trailing`.

### States
Applies to the header row only; content region has no states.
| State | Recipe |
|---|---|
| Rest | Transparent header, `Foreground` label, `ForegroundMuted` chevron. |
| Hover | Fill one visible step above host: `Surface1` on `SurfaceBase`, `Surface2` on `SurfaceRaised`, `Surface3` on `SurfaceOverlay`. Chevron → `Foreground`. 90ms in / 140ms out. Hand cursor. |
| Pressed | One further surface step, instant in / 90ms out. |
| Focus-visible | §6 ring around the header row only (never around the open content). |
| Selected/checked | Not applicable — open is a spatial state, not a selection; no accent fill when open. |
| Disabled | Header at 45% opacity, no hover/press, default cursor; a disabled-open pane stays open. |
| Busy / Invalid | Not applicable at the container level. |

### Motion
§7 **Unfold**: content height eases from 0 to natural height with the content clipped to the animating bounds; open
180ms ease-out, close 108ms ease-in (60% rule). Chevron rotation runs in lock-step with the height fraction. Reduced
motion: snap, chevron included. Content must not fade — height only.

### Content & copy
Header label: sentence case, ≤ 40 characters, no ellipsis in the header verb ("Advanced options", not "More…"). Never
put actions inside the header — the whole row is the toggle. Optional count badge after the label ("Filters · 3") in
Small 12 `ForegroundMuted`.

### Keyboard & accessibility
Header is a single tab stop. Enter/Space toggles. Focus stays on the header after toggling; closing a pane containing
the focused control returns focus to the header. Chevron + label move color together on hover so state is not carried
by rotation alone. Label contrast: `Foreground` on any host surface.

### Do / Don't
- **Do** collapse secondary content by default. **Don't** hide the page's primary content behind a collapsible.
- **Do** keep the whole header row clickable. **Don't** make only the chevron the hit target.
- **Do** let the host layout reflow during the tween. **Don't** overlay the expanding content over siblings.
- **Do** use Accordion for 2+ sibling sections. **Don't** hand-wire exclusive behavior between loose Collapsibles.

### D2D notes
Enable the child clip only while animating (rounded-rect clip if hosted in a rounded container) and release it at
settle so child shadows can escape at rest. Re-measure content once at tween start; reflow the host only when the
rounded integer height changes. Unregister from the `FrameScheduler` the moment the tween settles — no idle ticking.

---

## Accordion

### Purpose & when to use
A stack of labelled disclosure panes with coordinated behavior — exclusive (one open) or multi (any number open). Use
it for FAQ-style content, settings categories, or inspector sections that share one column. Do NOT use it for peer
views the user switches between constantly (use **TabControl**), for navigation (use **Sidebar**), or for a single
section (use **Collapsible**).

### Anatomy
- **Container**: two presentations (see variants). Panes are flush — pane gap 0; separation is a 1px `BorderSubtle`
  hairline between panes, full width.
- **Pane header**: height `CellLg` (40) for the default reading-oriented accordion; Emphasis (14/600) `Foreground`
  label, horizontal padding `SpacingMd` (12); 16px trailing chevron `ForegroundMuted` (same grammar as Collapsible).
- **Pane content**: padding `SpacingMd` (12) horizontal, `SpacingSm` (8) top, `SpacingMd` (12) bottom; Body 13
  `Foreground` or `ForegroundMuted` for explanatory text.

### Variants & sizes
- **Contained** (default): the group sits in a 1px `Border` box, `RadiusLg`, on the host surface (no fill of its own,
  no shadow). Use on `SurfaceBase` pages.
- **Plain**: no outer border — hairline separators only, plus one hairline above the first and below the last pane.
  Use inside Cards or Panels that already provide the boundary.
- **Exclusive** (`SingleExpansion`, default): opening a pane closes the open sibling in the same gesture.
- **Multi**: independent panes; use when users compare sections.
- **Compact**: `Cell` (32) headers, Body 13/600 labels — inspector rails.
- **Filling pane**: a filling pane's height follows its open fraction. The leftover pool is shared as
  `pool × w_i / max(Σw, 1)` on top of each filler's header, so a closed filler is its header alone and a closing one
  slides; its content keeps its fully-open height under the clip for the whole slide.

### States
Per pane header; identical to Collapsible's matrix with these group rules:
| State | Recipe |
|---|---|
| Rest | Transparent header, `Foreground` label. |
| Hover | One visible surface step above the host (`Surface1` on base, `Surface2` in a card); 90ms/140ms. |
| Pressed | One further step, instant. |
| Focus-visible | §6 ring on the header row; ring is clipped to the container's `RadiusLg` on first/last panes. |
| Open (spatial) | No accent, no fill — the rotated chevron and revealed content are the state. |
| Disabled (pane) | That header at 45% opacity, skipped by pointer but still reachable by keyboard (announced by its dimmed style). |
| Disabled (group) | All headers at 45%; open panes remain open. |

### Motion
**Unfold** per pane (open 180ms ease-out, close 108ms ease-in, chevron in sync). In exclusive mode the closing and
opening panes animate concurrently — one shared reflow per frame, so the total group height morphs smoothly instead of
double-jumping. Reduced motion: both snap.

### Content & copy
Pane labels: sentence case, ≤ 48 characters, unique within the group. Order panes by likelihood of use, not
alphabetically. Empty group (data-driven): render a single `ForegroundMuted` line "No sections yet" plus the creating
action — never an empty bordered box.

### Keyboard & accessibility
Each header is a tab stop; additionally Up/Down arrows move between headers (wrapping), Home/End jump to first/last.
Enter/Space toggles the focused pane; in exclusive mode this also closes the sibling. Focus never jumps to the opened
content — users tab into it. Deleting/removing a focused pane moves focus to the next header (§10).

### Do / Don't
- **Do** default to exclusive for long content. **Don't** force exclusive on short peer sections users compare.
- **Do** keep hairlines between panes. **Don't** add gaps + per-pane borders (that is a card stack, not an accordion).
- **Do** start with the most relevant pane open. **Don't** start all panes closed on a page whose purpose is the content.
- **Do** use the trailing chevron only. **Don't** add plus/minus glyphs or leading arrows.

### D2D notes
The container renders one rounded-rect border; pane hover fills on the first/last pane must be clipped to the
container's `RadiusLg` corners (rounded clip), otherwise square fill corners poke past the border. Concurrent unfolds
share the host reflow — coalesce `RequestHostLayout` calls per frame. Hairlines are pixel-snapped 1px fills.

---

## Resizable

### Purpose & when to use
Split panes with user-draggable dividers — master/detail layouts, editor + preview, console panels. Use it whenever
the user should control the space trade-off between two or more regions. Do NOT use it for fixed structural layout
(use **DockPanel**/**GridPanel**), for collapsible side rails (use **Sidebar** with its collapse affordance), or for
floating tool windows (use **Drawer**).

### Anatomy
- **Panels**: plain content slots; the Resizable box itself has no fill, border, or padding — panels bring their own
  surfaces (typically Panel or Card).
- **Handle band**: `SpacingSm` (8) wide hit band between adjacent panels, transparent at rest.
- **Hairline**: 1px `Border` line centered in the band, full length — this is the visible divider.
- **Grip** (optional, default on): three 3px dots spaced 4px along the band's long axis, `ForegroundMuted`, centered.
  The grip is the "this is draggable" affordance; hide it only when the cursor affordance is enough (dense IDE-style
  layouts).
- Sizes are percentages that always sum to 100; each panel declares min/max percent. Dragging redistributes between
  the two adjacent panels only.

### Variants & sizes
- **Horizontal split** (columns, `SizeWE` cursor) and **vertical split** (rows, `SizeNS` cursor).
- **Two-pane** (the common case, `LeftFraction` convenience) and **n-pane** (a band between each pair).
- Band width is fixed at `SpacingSm` (8); do not widen it for touch — the hit band already exceeds the 1px visual.
- **Gap style**: `HandleStyle = Gap` paints only the three grip dots at rest, a rounded `Primary.Base` band at 22% on hover
  and the same accent at 45% while dragging, radius `min(RadiusSm, thickness / 2)`. The dots paint over the band in the
  Line style's colours and follow `ShowGrip`; with it off the gap is bare at rest. Hover was `SelectionFill` (the same
  accent at 14%), which reads too faintly on a band this narrow.

### States
Applies to each handle; panels have no states of their own.
| State | Recipe |
|---|---|
| Rest | Transparent band, 1px `Border` hairline, `ForegroundMuted` grip. |
| Hover | Hairline → `Lerp(Border, Primary.Base, 0.6)` (accent-tinted hint, not the full color); grip → the same dimmed `Lerp(ForegroundMuted, Primary.Base, 0.6)`; resize cursor. 90ms in / 140ms out. No band fill (a filled 8px bar reads as a scrollbar). |
| Pressed / dragging | Hairline → full `Primary.Base` (the visibly STRONGER step — actively interactive); grip → full `Primary.Base`. Instant in / 90ms out. |
| Focus-visible | §6 ring around the full band rect. While focused (no hover), the hairline shows `BorderHover` so the target of arrow keys is evident. |
| Selected | Not applicable. |
| Disabled | Grip hidden, hairline `BorderSubtle`, default cursor, band not focusable. |
| Invalid / busy | Not applicable. |
| At-limit feedback | When a drag hits a panel's min/max, the hairline holds `Primary.Base` but stops following the pointer — no rubber-banding, no shake. |

### Motion
Dragging tracks the pointer 1:1 with zero smoothing (latency is the enemy of a drag). Hover/press color changes use
the 90/140ms micro fades. Keyboard nudges apply instantly; the layout reflow is the feedback. Double-click reset (see
keyboard) animates the split to its initial value over 150ms ease-in-out.

### Content & copy
No text. If a panel can become useless below a size, set its min percent rather than showing a warning. Empty panels
follow their own control's empty-state rules.

### Keyboard & accessibility
Each handle is a tab stop. Arrow keys along the split axis nudge 1% per press; Shift+arrow nudges 10%; Home/End snap
to the panel pair's min/max; Enter or double-click resets to the initial split. Mouse capture holds the drag when the
pointer leaves the band. The grip uses `ForegroundMuted` (≥ 3:1) — never `Border`-tinted dots that vanish against the
adjacent surfaces.

### Do / Don't
- **Do** set sensible min sizes (a 15% code pane is useless). **Don't** allow panels to reach 0% by drag.
- **Do** keep the hairline visible at rest. **Don't** render an invisible divider users must discover by hovering.
- **Do** use the accent only while dragging/pressed. **Don't** paint the hairline `Primary` at rest — accent means interactive-now, and a permanent accent line reads as a §2 current-item marker.
- **Do** persist the user's split per surface (app concern). **Don't** reset splits on every navigation.

### D2D notes
Pixel-snap the 1px hairline (offset 0.5 on the perpendicular axis). Grip dots are three tiny ellipses — cheap, no
path caching needed. Drag reflows the two adjacent panels only; do not re-measure unrelated siblings per pointer move.
No shadows, no per-frame effects; the handle repaints only on state change and drag.

---

## Carousel

### Purpose & when to use
A single-pane slideshow: one slide visible at rest, arrows and dots to navigate — media previews, image galleries,
feature tours. Use it when slides are peers and glanceable one at a time. Do NOT use it for content users must compare
(use a grid of **Cards**), for sequential mandatory steps (use **Steps** + wizard pages), or for text-heavy sections
(use **TabControl** — hidden text in a carousel is unread text).

### Anatomy
- **Viewport**: clips slides; `RadiusLg` corners by default; 1px `Border` when slides are on a raised surface, no
  border when the slide media provides its own edge. No shadow (a carousel is in-flow, not floating).
- **Slides**: children fill the viewport (media letterboxed on `SurfaceSunken`).
- **Arrows**: two 28px circular icon buttons overlaid inside the viewport, vertically centered, an 8px inset from
  each edge. Fill `SurfaceOverlay`, 1px `Border`, 16px chevron glyph `Foreground`. They float above arbitrary media,
  so they use solid overlay chrome — never ghost/transparent buttons.
- **Dots**: centered `SpacingMd` (12) below the viewport by default (`DotPlacement.Below`, outside the media); the
  opt-in `DotPlacement.Overlay` instead paints the row inside the viewport over the media behind a scrim (see Variants).
  Inactive: 6px circles, `ForegroundSubtle`. Active: a 16×6 `Primary.Base` pill with full radius marking the current slide; it grows in
  place as the active slide changes — the circle widens into the pill (and the outgoing pill narrows back to a
  circle) over the same 90ms as the colour cross-fade — rather than travelling between dots (nothing slides between
  siblings, §2: the row's total width is conserved and each dot stays anchored in its own slot throughout). Dot gap
  `SpacingSm` (8).

### Variants & sizes
The navigation animation is the `Transition` axis (`CarouselTransition` enum), and the viewport corner is the `Rounded`
axis (`CarouselRounded` enum); `Loop` and `ShowArrows` are booleans.
- **Slide transition** (`CarouselTransition.Slide`, default): horizontal translate, direction follows navigation.
- **Fade transition** (`CarouselTransition.Fade`): cross-fade for unrelated slides (dashboard rotators).
- **Instant** (`CarouselTransition.None`): the new slide appears with no animation.
- **Rounded** (`CarouselRounded`: `None`/`Sm`/`Md`/`Lg`/`Full`, default `Lg`): viewport corner radius, resolved from
  the theme radius axis so the global radius reshapes every carousel.
- **Dot placement** (`DotPlacement`: `Below` default / `Overlay`): `Below` reserves a band beneath the viewport and
  paints the dots on the control's background. `Overlay` lets the slides fill the whole content box and paints the dot
  row inside the viewport over the media, behind the arrows' shared media scrim — the dots reuse the arrows' on-scrim
  glyph tints (fixed white active, dimmed-white inactive) so contrast is owned identically, not left to the media.
- **No-loop** (`Loop` off): ends clamp; the arrow at an end shows the disabled recipe.
- **Chromeless** (`ShowArrows` off): dots only, for small in-card carousels; requires the keyboard/swipe path intact.
- Viewport size is app-defined; keep ≥ 200×120 so arrows do not overlap the whole slide. **No autoplay variant** —
  ambient looping motion is banned by identity (§1); rotation happens only on user input.

### States
Arrows and dots are the interactive parts.
| State | Recipe |
|---|---|
| Arrow rest | `SurfaceOverlay` fill, 1px `Border`, `Foreground` glyph. |
| Arrow hover | Fill → `Surface3` (overlay-hover rule §3.1). 90ms/140ms. |
| Arrow pressed | Fill stays `Surface3`, glyph → `Primary.Base`, instant. |
| Arrow focus-visible | §6 ring around the circular button. |
| Arrow disabled (end, no loop) | Button at 45% opacity, no hover. |
| Dot rest (inactive) | 6px `ForegroundSubtle` circle. |
| Dot hover | → `ForegroundMuted`, 90ms. Hand cursor. |
| Dot active | 16×6 `Primary.Base` pill (see Motion). |
| Dot focus-visible | §6 ring around the dot row's focused dot. |
| Carousel busy (slide loading) | Slide area shows `Skeleton`; chrome stays live. |
| Selected / invalid | Not applicable. |

### Motion
Slide: 240ms ease-in-out translate (§7 expressive, movement easing), outgoing and incoming move together; direction
matches travel (next = content moves left). Fade: cross-fade sharing the same `TransitionDuration` (§7 expressive,
240ms default) rather than a separate faster timing. The active-dot pill grows in place — the old dot narrows back
to a circle while the target dot widens into the pill, both driven by the same 90ms micro clock as the colour
cross-fade (§2), never travelling between dots. Arrows use micro fades. Reduced motion: instant slide swap; the
pill jumps straight to its full width at the active dot.

### Content & copy
Slide captions (if any) sit below the viewport, Body 13 `ForegroundMuted`, one line. Never bake critical text into
images. Empty carousel: `SurfaceSunken` viewport with a `ForegroundMuted` 20px image glyph and one line "No images
yet" — hide arrows and dots entirely.

### Keyboard & accessibility
The carousel is one tab stop (the viewport); Left/Right navigate slides, Home/End jump to first/last; Tab then moves
to arrows/dots for pointer parity. Focus ring on the viewport per §6. The current position is conveyed by pill
position *and* the arrows' disabled state at ends — plus an optional "2 of 5" Caption 11 `ForegroundSubtle` counter
for chromeless variants. Arrow buttons are icon-only → tooltips "Previous slide" / "Next slide".

### Do / Don't
- **Do** put dots below the viewport by default. If you overlay them on media, use `DotPlacement.Overlay`, which owns
  contrast with the arrows' shared media scrim — **don't** float bare, unscrimmed dots over media (that contrast is unownable).
- **Do** clamp arrows at ends when looping is off. **Don't** hide an arrow entirely (layout jump).
- **Do** use Fade only for unrelated slides. **Don't** fade a sequence the user perceives as spatial.
- **Do** keep every slide reachable in ≤ 1 gesture per step. **Don't** add autoplay, ever.

### D2D notes
Viewport clip is a radius-clamped rounded rect; the clip must be active during slide translation so outgoing slides
never paint over siblings. Only the two participating slides paint during a transition (per-frame translate via
`FrameScheduler`); unregister at settle. The active dot's pill width tweens off the same 90ms fade progress that
drives its fill colour (rest tint → `Primary.Base`): the incoming slot's width and the outgoing slot's width are
computed as a single lerp each, and by construction their sum is invariant (`DotSize + ActiveDotWidth`), so the
row's total width — and therefore hit-testing, which always reads the settled (fade=1) geometry rather than the
live tween — never has to re-derive a centred start x mid-fade. No path rebuild per frame, just a rounded-rect fill
per dot.

---

## Divider

### Purpose & when to use
A hairline separator marking a boundary between in-flow content groups — sections of a form, items in a menu region,
tool clusters. Use it when whitespace alone fails to separate. Do NOT use it between every pair of elements (rhythm
comes from `StackGap` spacing first), around containers (**Panel**/**Card** borders do that), or as a resize affordance
(use **Resizable**).

### Anatomy
- **Line**: 1px `BorderSubtle`, full available length along its orientation, pixel-snapped, centered in its box.
- **Own box**: horizontal dividers carry `SpacingMd` (12) block margin top/bottom by default; vertical dividers carry
  `SpacingSm` (8) inline margin and require a bounded height from their host (explicit or row-given — an unbounded
  vertical divider must fall back to a small finite length, never stretch to a scroll extent).
- **Label** (labeled variant): Small (12) `ForegroundMuted` text with `SpacingSm` (8) gaps to the hairline on each
  side. Alignment: center (default) or leading (label starts at the left edge, hairline continues after it).
- **Labeled with icon**: optional 16px glyph `ForegroundMuted` before the text, gap `SpacingXs` (4).

### Variants & sizes
- **Plain horizontal** (default): section boundaries in vertical stacks.
- **Plain vertical**: toolbars, inline metadata rows ("Author · Date"-style separations use text dots instead — a
  vertical divider is for control clusters).
- **Labeled**: section headings that are boundaries first, headings second ("Or continue with", "Archived"). If the
  heading matters more than the boundary, use a Title/Emphasis heading instead.
- **Strong**: 1px `Border` (one step up) for separating major page regions; use sparingly — at most one strength step,
  never a 2px line.

### States
Divider is static: no hover, pressed, focus, or selection states. Disabled context: a divider inside a disabled group
inherits the 45% opacity of its container (it does not manage its own disabled state). Invalid/busy: not applicable.

### Motion
None. Dividers appear and disappear with their host's layout or transition; they never animate independently.

### Content & copy
Labels: sentence case, ≤ 24 characters, nouns or short phrases ("Recent files", "Or"). Never end a label with a colon
or period. No interactive content in a label — a divider is not a header row (use Collapsible if it must toggle).

### Keyboard & accessibility
Not focusable, not in the tab order. `BorderSubtle` is intentionally below the 3:1 glyph threshold — that is
acceptable because a divider is decoration, not information; any divider whose *label* carries meaning uses
`ForegroundMuted` (≥ 3:1) for the text. Never rely on a divider as the only grouping cue for semantics — pair with
headings or spacing.

### Do / Don't
- **Do** prefer spacing; add a divider only when groups still blur. **Don't** divide every list row (row hover/zebra handles that).
- **Do** use `BorderSubtle`. **Don't** promote dividers to `BorderHover` or accent colors — an accent line reads as a §2 current-item marker, and accent means "current".
- **Do** give vertical dividers a bounded height. **Don't** drop one into an unbounded auto-height scroll region.
- **Do** use the labeled variant for boundary-first headings. **Don't** use it as a section title system.

### D2D notes
Pixel-snap: draw the 1px line as a fill at an integer device pixel (offset the center by 0.5 logical px where needed)
or it grays out into 2px of blur. Labeled variant is two line segments + one text run — measure the text with the same
API used to draw it (§11 text-measurement mixing). Zero per-frame cost; never registers with the scheduler.

---

## Panel

### Purpose & when to use
The generic surface box — the structural primitive every region is built from: page sections, toolbars, wells, form
groups, sidebars' inner regions. Use it whenever content needs a background role, an optional hairline boundary, or
just a padded layout box. Do NOT use it where the content is a lifted, self-contained unit (use **Card** — Panel never
casts a shadow), where content scrolls (wrap in **ScrollViewer**), or as a floating surface (**Popover**/**ModalDialog**).

### Anatomy
- **Box**: fill from a surface role, optional 1px border, optional corner radius, padding + a layout (stack by
  default).
- Defaults: transparent (`SurfaceLevel.None`), no border, square corners, padding 0. Every visual property is opt-in —
  an undecorated Panel is purely a layout node.
- When decorated as a visible region: role surface + 1px `Border` + `RadiusLg` + `ContainerPadding` (16). Inline
  sub-groups inside another container use `SpacingMd` (12) padding and `RadiusMd`.

### Variants & sizes
Variants are surface roles (§3.1), chosen by role — never by picking a hex that "looks right":
- **Base**: page background regions.
- **Raised**: card-like grouping *without* elevation (prefer Card when the group should float).
- **Sunken**: wells — recessed areas that hold other content: tab strips, search wells, preview letterboxes.
- **Sidebar / Header**: navigation rails and chrome strips, used by shell layouts.
- **Surface1/2/3**: component-internal states only (hover fills, zebra stripes) — never page structure.
- Semantic tinted panels are not a Panel variant — use **Alert**/**Banner** for status surfaces.

### States
Panel is non-interactive; it has no pointer states of its own.
| State | Recipe |
|---|---|
| Rest | Role surface + optional 1px `Border`. |
| Hover/pressed/focus/selected | Not applicable — if a region must be clickable, put a control in it or use an interactive Card. |
| Disabled (group) | When a form group is disabled, the Panel dims its children (45% content opacity) and drops its border to `BorderSubtle`; the fill does not change. |
| Busy | Keep the footprint; replace content with `Skeleton` blocks matching the eventual layout (§6 container rule). |
| Invalid | Not applicable at the box level — fields carry their own invalid state. |

### Motion
None of its own. Panels participate in host transitions (Swap, Transition, page slides) as passive content. Surface
role changes on theme switch snap with the global theme change (no per-panel tween).

### Content & copy
Panels have no text of their own. A titled region is a Title/Emphasis label *above* the panel (gap `SpacingSm`), not
text baked into the box. Empty structural panels should collapse (height 0) rather than render an empty bordered
rectangle — an intentionally empty region shows an empty-state line per §9.

### Keyboard & accessibility
Never focusable; never a tab stop. Ensure content contrast against the chosen role surface — `Foreground*` tokens are
guaranteed on all roles; custom child colors must be re-checked when the host role changes (text that passed on
`SurfaceBase` may fail on `SurfaceSunken` in light theme).

### Do / Don't
- **Do** pick surfaces by role (Sunken for wells, Header for chrome). **Don't** use Surface1/2/3 as page backgrounds.
- **Do** use Panel + border for structure. **Don't** fake a Card with Panel + manual shadow — Card owns elevation.
- **Do** let undecorated Panels be free layout nodes. **Don't** wrap every stack in a bordered box; hairline overuse flattens hierarchy.
- **Do** step surfaces one level per nesting (Base → Raised → well Sunken inside). **Don't** jump two raise steps between parent and child.

### D2D notes
A decorated Panel is one rounded-rect fill + one 1px rounded-rect stroke — clamp the radius before D2D. Panels default
to clipping children; a Panel that hosts Card children must disable clipping (or pad by the shadow extent) so Raise 1
shadows are not sheared off. No shadows, no scheduler registration, ever.

---

## DockPane

### Purpose & when to use
`DockPane` is an inline, edge-docked panel that takes real layout space and **pushes its siblings aside** rather than
floating over them — a right-hand inspector, a bottom console/output pane, a left properties rail. Reach for it when the
side content is a persistent part of the workspace the user works *alongside* the main content, not a transient overlay.
Do NOT use it for modal side tasks that should dim the page (use **Drawer**), for bottom-anchored transient pickers (use
**Sheet**), for the primary destination switcher (use **Sidebar**), or for a user-draggable split between two peer
regions (use **Resizable**). The defining contrast: `Drawer`/`Sheet` overlay the page under a scrim and trap focus;
`DockPane` is non-modal, claims layout, and leaves the rest of the page fully live.

### Anatomy
- **Pane**: `SurfaceSidebar` fill (it is chrome around the content, like a rail), no outer border; a single 1px
  `Border` divider on the **inner edge** — the one facing the content (left for a right pane, top for a bottom pane).
- **Content**: one hosted control, wrapped in an internal `ScrollViewer` (`ContentOverflow`, default vertical) so it
  clips and scrolls within the pane. In content-sized mode the content's measured extent drives the pane size.
- **Resize grip (optional)**: a drag band straddling the inner edge, shown only with `ShowResizeGrip` on and a fixed
  `Extent` set. Unlike Resizable's handle, the grip paints dots only (no hairline of its own — the inner-edge
  divider is the Pane's own static `Border` line, below); the dots follow Resizable's dot recipe (hover →
  `Lerp(ForegroundMuted, Primary.Base, 0.6)` dimmed accent, drag → full `Primary.Base`, resize cursor) and the grip
  clamps the new extent to `[MinExtent, MaxExtent]`.
- **Collapsed tab (peek)**: when `CollapsedExtent` > 0, a closed pane shrinks to that strip instead of vanishing,
  showing a persistent rail with the pane's `Icon` and `Title`; clicking it reopens. `CollapsedExtent` 0 (default)
  hides the pane entirely when closed.

### Variants & sizes
- **Edge** (`DockEdge`, default `Right`): `Right` docks a vertical pane whose `Extent` is its width; `Bottom` docks a
  horizontal pane whose `Extent` is its height. (An `AppShell` sets its `RightPanel`/`BottomPanel` edges automatically.)
- **Content-sized** (default, `Extent` 0): the pane hugs its content's measured extent.
- **Fixed** (`Extent` > 0): a pinned px size, clamped to `[MinExtent, MaxExtent]`; only fixed panes show the resize grip.
- **Peek** (`CollapsedExtent` > 0): keeps a labelled tab visible when closed; otherwise the pane fully hides.
- No surface/size enum beyond these; the pane spans the region it docks into on its cross axis.

### States
The pane is a container; interactivity lives in its grip and collapsed tab.
| State | Recipe |
|---|---|
| Rest | `SurfaceSidebar` + inner-edge 1px `Border` divider; content live. |
| Open ↔ closed | `IsOpen` toggles; the docked extent animates 0 ↔ target and the host reflows (see Motion). `OpenChanged` fires on the logical change, not when the slide settles. |
| Resize grip hover / drag | Fixed-extent mode only: the grip's dot glyph shows `Lerp(ForegroundMuted, Primary.Base, 0.6)` dimmed accent on hover, then full `Primary.Base` on drag (the visibly STRONGER step) — mirrors Resizable's dot recipe. The inner-edge divider itself stays static `Border` throughout (it does not react to hover/drag). Resize cursor; live extent clamped to Min/Max. |
| Collapsed tab | Persistent rail with `Icon` + `Title`; hover/press per §6 on the tab; click reopens. |
| Disabled | Hosted content at 45% per §6; the pane keeps its fill, divider drops to `BorderSubtle`. |
| Busy | Content swaps to `Skeleton`; the pane footprint holds. |
| Focus-visible / selected / invalid | n/a at the container; the grip and tab carry their own §6 treatment. |

### Motion
Open/close is an edge **Slide** expressed as a *layout* animation: the docked extent eases 0 ↔ target over
`TransitionDuration` (default 200ms, ease-out) and the host relayouts each frame, so siblings are pushed/pulled with the
pane instead of being overlaid. This is bounded and event-driven (not ambient), so it stays within the §11 budget; the
frame tick unregisters the moment the slide settles. The pane clips its content only while sliding, keeping
`overflow: visible` at rest. Resize tracks the pointer 1:1 with no smoothing. Reduced motion / zero duration: snap.

### Content & copy
No text of its own beyond the collapsed tab's `Title` (a noun naming the pane — "Inspector", "Output" — sentence case,
per §9) and `Icon`. The hosted content owns its own copy and empty state.

### Keyboard & accessibility
Not a focus stop itself; the hosted content, the resize grip, and the collapsed tab are the tab stops, in declaration
order. Because the pane is non-modal it never traps focus — Tab flows through the pane and back into the page. A pane
the user can collapse must expose a keyboard toggle at the app level (there is no built-in hotkey). Icon-only collapsed
tabs need a tooltip; the `Title` supplies it. The divider `Border` is structure and exempt from the glyph floor.

### Do / Don't
- **Do** use `DockPane` for a persistent inspector/console the user works beside the page. **Don't** use it for a modal
  side task — that dims and traps, which is a `Drawer`.
- **Do** place it in the shell's `DockLayout` (or an `AppShell` `RightPanel`/`BottomPanel`) so it survives page
  navigation. **Don't** rebuild it per page.
- **Do** set `CollapsedExtent` when the user should still see the pane exists when closed. **Don't** fully hide a pane
  the user then has to rediscover.
- **Do** give fixed panes sensible `MinExtent`/`MaxExtent`. **Don't** let a drag collapse the content to unusable width.

### D2D notes
The inner-edge divider is a single pixel-snapped 1px `Border` line (left edge for a right pane, top for a bottom pane)
— no shadow (the pane is in-flow, not floating). The slide reflows the host each frame; a redundant relayout at the
same extent must no-op so a resize drag doesn't stutter, and a synchronous repaint keeps the pane tracking the cursor
under the `WM_MOUSEMOVE` flood. Enable the child clip only while animating so the resting pane never shears a child
shadow.

---

## ScrollViewer

### Purpose & when to use
The unified scrolling host: clips content and provides wheel, drag, and keyboard scrolling with the system-wide
scrollbar chrome. Use it around any content taller/wider than its region. Every scrolling host in the framework
(DataGrid, ListBox, TreeView, CodeDisplay, dropdown lists) renders this same scrollbar design — one look everywhere.
Do NOT use it to clip without scrolling (`Overflow.Hidden`, or a clipping Panel), and do not nest two vertical
ScrollViewers (scroll traps).

### Anatomy
- **Viewport**: clips content; no chrome of its own (the host container provides border/fill).
- **Gutter**: the scrollbar zone along the trailing edge, `SpacingMd` (12) wide hit band, overlay-style — content runs
  underneath; no layout width is reserved.
- **Thumb (rest)**: `SpacingXs` (4) wide, full corner radius (capsule), `Primary.Base` at 35% alpha — the "subtle
  accent" thumb; minimum length 20px. Inset 2px from the window edge.
- **Track (rest)**: invisible.
- **Expanded chrome (gutter hover)**: a solid track panel fades in — `SurfaceSunken` fill, 1px `BorderSubtle` hairline
  on its inner edge, `SpacingMd` (12) wide; the thumb widens to `SpacingSm` (8), same capsule radius, centered in the
  track. Stepper buttons (12px chevron glyphs, `ForegroundMuted`) appear at each end when the track is long enough
  (track length ≥ 2 buttons + min thumb + `SpacingSm`).
- **Corner**: when both bars are expanded, the meeting square fills `SurfaceSunken` with `BorderSubtle` inner edges —
  never a hole showing content.

### Variants & sizes
- **Vertical** (default), **horizontal**, **both** (corner active), **hidden** (clip only, no bars).
- One size only — scrollbar metrics are system-wide constants; controls must not restyle them (unification is the
  point).

### States
| State | Recipe |
|---|---|
| Rest | 4px capsule thumb, `Primary.Base` @ 35% alpha; no track. |
| Gutter hover | Track chrome + 8px thumb fade/expand in 90ms; thumb → `Primary.Base` @ 60%. Fade out 140ms after the pointer leaves (thumb geometry center never jumps — it thickens in place). |
| Thumb hover | Thumb → `Primary.Base` @ 80%. |
| Thumb pressed / dragging | Thumb → solid `Primary.Base`, instant; chrome stays expanded for the whole drag even if the pointer leaves the gutter (capture). |
| Stepper hover | Button fill `Surface3`, glyph → `Foreground`. |
| Stepper pressed | Holds repeat-scroll; fill stays `Surface3`, glyph `Primary.Base`. |
| Focus-visible | The ScrollViewer itself takes keyboard focus as one stop; §6 ring on the viewport. The bars are never tab stops. |
| Disabled | Bars hidden entirely; content clipped and frozen at 45% opacity per the host's disabled rules. |
| No overflow | Bars absent (not disabled-looking) — chrome only exists when scrolling is possible. |
| Selected / invalid / busy | Not applicable to the chrome. |

### Motion
Chrome fade/expand: 90ms ease-out in, 140ms out (§7 micro). Wheel scrolling glides through the shared `SmoothScroller`
(150ms ease-out per notch, deltas accumulate); thumb drag is 1:1 with zero smoothing. After wheel/keyboard scrolling
with no pointer in the gutter, the rest thumb stays at 35% alpha — it never fully hides (position awareness beats
minimalism in desktop tools). Reduced motion: wheel jumps discretely; fades snap.

### Content & copy
No text. Steppers are icon-only but exempt from the tooltip rule (system-furniture exception — same as titlebar
buttons).

### Keyboard & accessibility
With viewport focus: Up/Down arrow = one line (`Cell` 32), PageUp/PageDown = viewport height minus one line, Home/End
= extents, Shift+wheel = horizontal. Focus is never given to thumb or steppers. The 35% rest thumb is a position
indicator, not information-bearing UI, so it may sit below 3:1; the expanded chrome (hover/drag) must reach ≥ 3:1
against `SurfaceSunken` — solid `Primary.Base` and `ForegroundMuted` glyphs both satisfy this by token.

### Do / Don't
- **Do** overlay the gutter over content. **Don't** reserve 12px of layout for a bar that is 4px at rest.
- **Do** keep one scrollbar design across every host. **Don't** let a control ship a custom thumb color or width.
- **Do** keep the rest thumb visible whenever overflow exists. **Don't** auto-hide to zero and make users wiggle the pointer to find their position.
- **Do** expand chrome from the thumb's centerline. **Don't** shift content or the thumb position on hover.
- **Do** clamp nested scroll: an inner horizontal-only region may live inside a vertical ScrollViewer. **Don't** nest two vertical scroll regions.

### D2D notes
Thumb and track are pixel-snapped rounded rects; clamp the capsule radius to `min(w,h)/2`. The hover fade registers
with the `FrameScheduler` only while mid-flight and must unregister at settle (idle scrollbars cost zero frames).
Alpha-composited thumb over arbitrary content is a single translucent fill — cheap; no blur, no shadow on any
scrollbar part. The corner square must paint after both tracks to cover their overlap.
