# Overlays - design spec

Overlays are transient surfaces that float above the page, anchored to a trigger control or to the pointer, and exist
only as long as the user's attention does. Every overlay in this category shares one body recipe: `SurfaceOverlay`
fill, 1px `Border` outline, Raise 2 shadow, and `RadiusLg` corners (Tooltip alone uses `RadiusMd`, matching its
compact scale). Shared rules: all overlays enter with the §7 **Pop** pattern (fade 0→1 + scale 0.98→1 from the anchor
edge, 180ms ease-out; exits accelerate at ~60% of the entrance) and are dismissed by Esc, which always returns focus
to the trigger. Hover fills inside any overlay use `Surface3` — the overlay-hover rule of §3.1 is load-bearing here
because `Surface2` is invisible against `SurfaceOverlay` in dark. Placement is expressed as one of 12 positions
(Top/Bottom/Left/Right × Start/Center/End); when the preferred side lacks room the overlay flips to the opposite side
first, then clamps inside the monitor work area with a `SpacingSm` margin. The optional arrow is a filled triangle
12×6px (3×1.5 base units), fill `SurfaceOverlay`, its two exposed edges stroked 1px `Border` so the outline reads
continuous where it notches into the body; the arrow is pixel-snapped and never rests closer than `RadiusLg` to a
corner. Opening a click-driven overlay dismisses every other open overlay except its own ancestor chain; hover-driven
overlays (Tooltip, HoverCard) never dismiss anything. Overlay gap from the anchor is `SpacingSm` by default.

## Tooltip

### Purpose & when to use
A tooltip names or clarifies the thing under the pointer: icon-only buttons, truncated text, disabled controls
(explaining why). Text only, never interactive. Do NOT use it for rich previews (use HoverCard), for content the user
must read to proceed (put it in the layout), or for actions (use Popover). Every icon-only button must have one (§8).

### Anatomy
- Body: `SurfaceOverlay`, 1px `Border`, `RadiusMd`, Raise 2 shadow.
- Padding: `SpacingSm` horizontal, `SpacingXs` vertical — a single-line tip is one Small line plus 8px, ≈ 24px tall.
- Text: Small (12px/400) `Foreground`, left-aligned, line height 1.4.
- Max width 320px (80 base units); text wraps beyond that. No icon, no title, no close button.
- Optional arrow (see category recipe) pointing at the anchor; off by default in cursor-anchored mode (an arrow aimed
  at a cursor point looks broken the moment the cursor drifts), on by default when anchored to the trigger edge.
- Optional shortcut suffix rendered as part of the string: `Save (Ctrl+S)` — same Small size, `ForegroundMuted`.

### Variants & sizes
- **Cursor-anchored** (default): opens at the pointer where the dwell completed, placed `Bottom` of the cursor point
  with a `SpacingSm` gap. For dense grids and canvases where the trigger edge is far from the pointer.
- **Edge-anchored**: anchored to the trigger rect (e.g. collapsed Sidebar rail tips use `Right` placement). Arrow on.
- **Follow-cursor**: tracks the pointer while open; reserved for canvases reporting continuous values (color pickers,
  charts). Never combine with the arrow.
- One size only. A tooltip that needs a second size is a HoverCard.

### States
The tooltip surface itself is inert — it has no hover, pressed, focus, selected, invalid, or busy states and must be
hit-test transparent so it never steals the pointer. The states that matter belong to the *trigger*:
- Trigger rest → no tooltip. Dwell 500ms → open.
- Trigger disabled → tooltip still shows (this is the sanctioned way to explain a disabled control); text stays full
  `Foreground`, never dimmed to 45%.
- Trigger clicked → tooltip hides instantly (0ms) and the dwell resets, so it never sits on top of what the click opened.
- Warm state: after one tooltip has shown, moving to an adjacent tooltipped sibling within 300ms opens the next tip
  with no dwell — scrubbing along a toolbar reads each label without 500ms per button.

### Motion
Pop, 180ms ease-out enter (fade + scale 0.98→1 from the anchor side). Exit on pointer-leave: 110ms fade, no scale.
Exit on click or Esc: instant (0ms). Reduced motion: instant both ways.

### Content & copy
Sentence case, no terminal period on fragments. Ideal length ≤ 8 words; hard cap 2 wrapped lines. Name the control's
action ("Save changes"), not its species ("Save button"). Shortcuts in parentheses after the label. Never repeat a
visible label verbatim on the same control — add information or omit the tooltip.

### Keyboard & accessibility
- The tip opens on keyboard focus-visible of the trigger with no dwell, and hides on blur.
- Esc hides the tooltip only — it does not propagate to close a parent overlay in the same press.
- Contrast: `Foreground` on `SurfaceOverlay` meets 4.5:1 in both themes; custom-colored tips are not allowed.
- Because Win32UI 1.0 has no UIA tree, the tooltip is the accessible name for icon-only controls — its copy is a
  contract, not decoration.

### Do / Don't
- **Do** keep one tooltip visible at a time, system-wide. **Don't** let a submenu, popover, and tooltip stack tips.
- **Do** show tooltips on disabled controls explaining why. **Don't** dim tooltip text because the trigger is disabled.
- **Do** include the shortcut for every command with one. **Don't** render the shortcut as a `Kbd` cap inside a tooltip.
- **Do** hide instantly on pointer-leave or click. **Don't** fade out slowly and trail the cursor across other controls.

### D2D notes
Tooltip + arrow render in one popup window sized to content; pixel-snap the 1px outline and the arrow strokes or the
notch seam shimmers. Follow-cursor mode must move the popup window (`SetWindowPos`) without re-rendering content — the
text layout is static. The dwell timer rides the owner window's `FrameScheduler`; the tick shim must have its
`OwnerWindow` set or the scheduler drops it. No per-frame effects once settled.

## HoverCard

### Purpose & when to use
A rich hover preview: user profile behind an avatar, link/document preview, entity summary in a data grid. Use it when
a glance should answer "what is this?" without navigating. NOT for plain names (Tooltip), NOT for anything the user
must act on (Popover — hover surfaces vanish under a moved pointer), NOT as the only path to the content (hover has no
touch or keyboard equivalent; the trigger must also navigate somewhere).

### Anatomy
- Body: `SurfaceOverlay`, 1px `Border`, `RadiusLg`, Raise 2 shadow. Padding `SpacingMd` on all sides.
- Width: min 280px, max 360px; height fits content.
- Canonical composition (profile card): header row — 40px avatar (`CellLg`), gap `SpacingMd`, then a two-line stack of
  title (Emphasis, 14px/600, `Foreground`) and metadata (Small, `ForegroundMuted`); body text Body (13px)
  `Foreground` separated from the header by `SpacingMd`; optional stats/footer row of Small `ForegroundMuted` items
  separated by `SpacingLg`.
- Anchored to the trigger element (never the cursor), default placement `Bottom`, gap `SpacingSm`. Arrow off by
  default — the directional slide already declares the origin; enable the arrow only when several triggers sit close
  enough to make attribution ambiguous.

### Variants & sizes
- **Preview** (default): read-only composition above.
- **Preview with actions**: at most two inline text/ghost buttons (`CellSm` height) in a footer row — "Follow",
  "Open profile". More than two actions means the interaction has outgrown hover; use a Popover or navigate.
- One width band (280–360px). Content that wants more room belongs on a page or in a Drawer.

### States
- The card body is inert (no hover/pressed states of its own). Controls inside it implement their own §6 matrix.
- Open trigger: the trigger shows its normal hover state only — hover cards must not add a selected look to the
  trigger, because nothing was chosen.
- Grace behavior: leaving the trigger starts a 300ms close grace; entering the card within it cancels the close, so
  the `SpacingSm` gap is crossable. Leaving both closes.
- Disabled / invalid / busy: not applicable to the card. An async card body shows a Skeleton block (§6 busy) sized to
  the expected composition — never a spinner alone in an empty card, and the card never resizes when data lands more
  than one text line taller.

### Motion
Pop plus a directional slide: fade + scale 0.98→1 combined with a 8px translate from the anchor side, 180ms ease-out.
Exit reverses at 110ms. Open dwell 700ms (longer than Tooltip so scans don't detonate cards). Reduced motion: instant.

### Content & copy
Title is the entity's name verbatim (whatever casing the data has); every label the card adds is sentence case.
Metadata line ≤ 1 line, truncated with ellipsis. Body ≤ 4 lines — truncate, never scroll a hover card. Empty preview
(entity has no bio/summary): show the header row plus one `ForegroundMuted` line, e.g. "No description yet".

### Keyboard & accessibility
- Keyboard focus-visible on the trigger opens the card after the same 700ms dwell; blur or Esc closes it.
- The card never takes focus and is skipped by Tab; interactive children are pointer-only conveniences and each action
  inside must exist somewhere keyboard-reachable (usually the page the trigger navigates to).
- Esc closes the card without activating the trigger. Contrast per §10 for every text level used.

### Do / Don't
- **Do** let the pointer travel into the card through the gap. **Don't** close the instant the pointer leaves the trigger.
- **Do** keep the trigger independently useful (it navigates). **Don't** make the hover card the only way to see the data.
- **Do** reserve it for entity previews. **Don't** use a hover card as a lazy tooltip for one sentence of text.
- **Do** fix the card's size while async content loads. **Don't** let the card grow under the pointer and swallow clicks.

### D2D notes
The slide is a translate transform on the popup content during the enter transition only; stop the `TransitionEngine`
registration once settled. Avatar images decode off the UI thread and blit as premultiplied bitmaps; a late-arriving
avatar fades in at 90ms rather than popping. Shadow budget: Raise 2 only — do not add inner shadows to the header.

## Popover

### Purpose & when to use
The general anchored panel: filter builders, date-range pickers, share dialogs light enough not to modalize, inline
confirmations with one or two controls, "more" overflow content. Use when the user needs to *do something small* in
context and return. NOT for command lists (DropdownMenu), NOT for flows that must not be lost on a stray click
(ModalDialog), NOT for hover-triggered info (HoverCard).

### Anatomy
- Body: `SurfaceOverlay`, 1px `Border`, `RadiusLg`, Raise 2 shadow. Content padding `SpacingLg`.
- Optional header: title (Emphasis, 14px/600, `Foreground`) left, optional `CellSm` ghost icon-button (X, 16px icon)
  right; header separated from content by `SpacingMd`. Use a header when the popover holds 3+ controls.
- Optional footer: right-aligned action row, `Cell` height buttons, gap `SpacingSm`, separated from content by
  `SpacingLg`. Primary action rightmost.
- Sizing: min width 200px, default max width 360px, `MaxWidth`/`MaxHeight` clamp beyond that; content scrolls
  vertically inside the panel if it exceeds `MaxHeight` (unified scrollbar), the frame never does.
- Arrow on by default for center placements, auto-suppressed for Start/End placements (an off-center arrow near a
  corner reads as an error).
- 12 placements, default `Bottom`; flip-then-clamp per the category rule; gap `SpacingSm`.

### Variants & sizes
- **Plain** (default): content only — pickers, small forms.
- **Titled**: header + content (+ footer) — anything with 3+ controls or a destructive confirm.
- **Confirmation**: one Body line + footer with two buttons ("Delete 3 files" destructive + "Cancel" ghost). For
  irreversible actions triggered from dense UI where a full dialog is disproportionate.
- Trigger-width: for popovers acting as an input's editor surface (e.g. date-range under a field), width snaps to the
  trigger's width when the trigger is wider than the content minimum.

### States
- Panel: rest only — `SurfaceOverlay` + `Border`; the panel frame itself never hovers or presses.
- Trigger while open: renders its *pressed* recipe for the whole open duration (fill controls: one further surface
  step; solid-accent: `Primary.Pressed`) — the trigger reads as "held down by" its popover. Re-clicking the trigger
  closes (toggle).
- Controls inside implement their own full §6 matrix, including `BorderFocus` + 3px 25% halo focus rings.
- Invalid: fields inside show the §6 invalid recipe; the popover refuses to close on the confirming action while
  invalid, but light-dismiss (outside click, Esc) still closes and discards.
- Busy: confirming action swaps its label for a 16px Spinner per the Button spec; the popover stays open until done.
- Disabled: a popover is never disabled — disable its trigger instead.

### Motion
Pop, 180ms ease-out from the anchor edge; exit 110ms. If the panel must reposition while open (anchor scrolled,
window resized), it moves instantly — never animate a reposition, it reads as drift. Reduced motion: instant.

### Content & copy
Title is a noun phrase naming the task ("Filter results", "Share report"), sentence case, no period. Buttons name
their result ("Apply filters", not "OK"). Confirmations restate the verb with the object count ("Delete 3 files").
Body text ≤ 3 lines before you should be reaching for a dialog. Empty state (e.g. an empty filter list): one
`ForegroundMuted` line plus the action that fixes it — "No filters yet. Add one below."

### Keyboard & accessibility
- On open, focus moves to the first focusable control (or the panel if none). Tab cycles within the popover (soft
  wrap); it does not tunnel back into the page while open.
- Esc closes and returns focus to the trigger — always, even mid-edit. Enter activates the default footer action when
  focus is not in a multiline control.
- Light dismiss: clicking outside closes the popover and swallows that click, so a stray click can never both dismiss
  and trigger something underneath.
- Arrow-key behavior belongs to the controls inside, not the popover frame.

### Do / Don't
- **Do** put at most one task in a popover. **Don't** nest tabs, wizards, or a second popover chain inside one.
- **Do** show the trigger pressed while open. **Don't** leave the trigger looking idle so the panel seems unowned.
- **Do** flip placement before clamping. **Don't** let a popover cover its own trigger except as a last-resort clamp.
- **Do** swallow the outside-dismiss click. **Don't** let dismissal activate whatever was under the pointer.
- **Do** use a ModalDialog when data loss is at stake. **Don't** guard unsaved work with a light-dismiss surface; forms
  beyond ~5 fields graduate to a Drawer or ModalDialog.

### D2D notes
Arrow and frame render as one path so the 1px `Border` stroke stays continuous across the notch; clamp `RadiusLg`
against half the panel's smaller dimension before it reaches D2D. Focus halos extend 3px outside child bounds —
the popup window must be padded so halos are not clipped at the panel edge. Hosted content needs `OwnerWindow` wired
or `IFrameTickable` children (spinners, carets) freeze. One Raise 2 shadow per popover; children get none.

## DropdownMenu

### Purpose & when to use
A click-opened list of commands attached to a trigger: row "…" actions, split-button menus, toolbar overflow. Items
*do things* — they run commands, toggle options, or open submenus. NOT for choosing a value into a field (ComboBox /
Select owns that), NOT for right-click (ContextMenu), NOT for two-control mini-forms (Popover).

### Anatomy
- Panel: `SurfaceOverlay`, 1px `Border`, `RadiusLg`, Raise 2 shadow; vertical padding `SpacingXs` top and bottom so
  the first row's hover fill never kisses the panel corner radius. Min width 180px or the trigger width, whichever is
  greater; max width 320px, labels truncate with ellipsis beyond it.
- Row: `Cell` (32px) tall. Horizontal structure, left to right: `SpacingSm` inset · 16px leading slot (icon, check
  glyph, or empty — the slot is always reserved when any sibling uses it, so labels align) · `SpacingSm` gap · label
  (Body, `Foreground`) · flexible gap ≥ `SpacingXl` · shortcut (Small, `ForegroundMuted`, right-aligned) · submenu
  chevron (16px ChevronRight, `ForegroundMuted`) · `SpacingSm` inset.
- Hover/highlight fill: `Surface3`, `RadiusSm` corners, inset `SpacingXs` from the panel's left/right edges and 2px
  from the row's top/bottom — the floating-pill highlight is the menu signature.
- Separator: 1px `BorderSubtle` line, `SpacingSm` inset each side, `SpacingXs` margin above and below.
- Optional group label row: Small (12px/600) `ForegroundSubtle`, same insets, non-interactive.
- Default placement `BottomStart`, gap `SpacingXs` (menus sit tight to their trigger; the arrow is never used on
  menus). Flip to `TopStart` when out of room.

### Variants & sizes
- **Command item** (default): icon? + label + shortcut?.
- **Checkable item**: leading slot shows a 16px Check glyph in `Primary` base when checked, empty when not; the menu
  stays open on toggle only for multi-check groups explicitly marked as such, otherwise it closes.
- **Radio item**: leading slot shows a 6px filled dot in `Primary` base on the selected item of the group.
- **Destructive item**: label and icon in `Destructive` base; hover fill switches to `Destructive` at 14% alpha
  (subtle recipe) instead of `Surface3`. Always the last group, below a separator.
- **Submenu item**: trailing chevron; opens `RightStart` with a `SpacingXs` horizontal overlap onto the parent so the
  chain reads connected; flips to `LeftStart` near the screen edge. One open submenu per level.
- One row height (`Cell`). Long lists (> ~15 rows) cap at 10 visible rows and scroll; beyond ~50 rows use
  VirtualizedDropdownMenu.

### States
| State | Recipe |
| --- | --- |
| Rest | Transparent row, `Foreground` label, `ForegroundMuted` shortcut. |
| Hover | `Surface3` pill (overlay-hover rule — never `Surface2`), 90ms in / 140ms out. |
| Pressed | The pill holds `Surface3` (the surface ladder tops out on overlay hosts); activation is confirmed by the menu closing and the command running — no fourth surface step is invented. |
| Focus-visible | The keyboard-moved highlight *is* the focus indicator — identical `Surface3` pill; no per-row focus ring inside menus. The popup itself never shows a ring. |
| Selected/checked | `Primary` check glyph or radio dot in the leading slot; label stays `Foreground` (accent marks the state, not the text). |
| Disabled item | Label, icon, and shortcut at 45% opacity; no hover pill; keyboard highlight skips it. |
| Invalid | Not applicable. |
| Busy | An async-populated menu shows one non-interactive row with a 16px Spinner + "Loading…" in `ForegroundMuted`. |

Trigger while open: pressed recipe, same as Popover.

### Motion
Pop from the anchor edge, 180ms ease-out; exit 110ms. Submenus Pop from their parent item's edge at the same timing.
Hover pill fades 90ms in / 140ms out; when moving between adjacent rows the pill may snap (no cross-row slide —
menus must feel instant). Reduced motion: instant.

### Content & copy
Labels are sentence-case verb phrases ("Rename", "Duplicate", "Move to folder…") — ellipsis only when the item opens
a dialog needing further input. ≤ 28 characters before truncation. Shortcuts use canonical key names ("Ctrl+Shift+K").
Destructive labels name the object ("Delete project"), never bare "Delete" when ambiguity exists. Group labels are
nouns ("Sort by"). An empty menu never opens — disable the trigger instead.

### Keyboard & accessibility
- Open: Enter/Space/Down on the trigger opens and highlights the first enabled item; Up opens highlighting the last.
- Inside: Up/Down move (wrapping), Home/End jump, type-ahead jumps to the next label with that prefix, Right opens a
  submenu (highlight its first item), Left closes the submenu back to the parent item, Enter/Space activates,
  Esc closes the whole chain and refocuses the trigger, Tab closes and moves focus onward.
- Pointer: hovering a submenu item opens its submenu after 150ms; a diagonal pointer path toward an open submenu must
  not flicker highlights across intervening rows (safe-triangle tracking).
- Contrast: `Foreground` labels and `Destructive` items on `SurfaceOverlay` meet §10; shortcut text is metadata and
  may sit at `ForegroundMuted`, never `ForegroundSubtle`.

### Do / Don't
- **Do** group with separators and put destructive items last. **Don't** scatter destructive items between safe ones.
- **Do** reserve the leading slot when any sibling uses icons. **Don't** let iconed and icon-less labels mis-align.
- **Do** close on command activation. **Don't** keep the menu open after a non-checkable item runs.
- **Do** cap at 10 visible rows and scroll. **Don't** let a menu grow taller than the work area.
- **Do** use `Destructive` subtle hover on destructive items. **Don't** put an accent or `Surface3` hover under red text.

### D2D notes
Rows paint via the shared `MenuRendering` path — DropdownMenu, ContextMenu, and MenuBar popups must stay pixel-identical.
Only rows intersecting the clip window are painted when scrolled. Icons stroke at 2px scaled from the 24px Lucide
grid to 16px with round caps/joins. The `Surface3` pill uses `RadiusSm` — clamp not needed (4 < 28/2) but keep the
pill pixel-aligned or its 1px inset shimmers on hover fade.

## ContextMenu

### Purpose & when to use
The right-click menu: contextual commands on the object under the pointer (a grid row, a tree node, a canvas item, an
editor selection). Same anatomy and rows as DropdownMenu — the two must be visually indistinguishable. NOT for
commands that deserve a visible trigger (put a "…" DropdownMenu on the row — right-click must never be the only way),
NOT for global app commands (MenuBar / toolbar).

### Anatomy
Identical to DropdownMenu's panel and rows (same `SurfaceOverlay` panel, `Cell` rows, `Surface3` pill, leading slot,
shortcut column, separators, submenus, destructive treatment). Differences:
- Anchor: a zero-size rect at the invocation point. Placement `BottomEnd` of the cursor point (menu grows down-right,
  the Windows convention); flips per the category rule near edges.
- No arrow, ever. No trigger-pressed state — there is no trigger control.
- The menu opens with *no* row highlighted when pointer-invoked; keyboard invocation (Shift+F10 / Menu key)
  highlights the first enabled item.

### Variants & sizes
- **Object menu** (default): commands for the item under the pointer.
- **Selection menu**: when invoked over a multi-selection, commands act on the whole selection and labels carry the
  count ("Delete 3 files").
- **Mixed-target rule**: right-clicking an unselected item first re-targets selection to that item, then opens its
  menu — the menu must never act on a selection the user cannot see.
- Sizes as DropdownMenu (min 180px, `Cell` rows, 10-row scroll cap).

### States
Full row matrix identical to DropdownMenu (rest / hover `Surface3` pill / pressed holds `Surface3` / keyboard
highlight = the pill / checked `Primary` glyph / disabled 45% no-pill / busy loading row). Additional rule: the
right-clicked object itself shows its *selected* recipe (`SelectionFill`, `Primary` 14%) while its menu is open, so the
target of the pending command stays visible.

### Motion
Pop from the cursor point (scale origin at the anchor corner), 180ms ease-out; exit 110ms. Submenus as DropdownMenu.
Re-invoking on a different point closes the old menu instantly and Pops the new one. Reduced motion: instant.

### Content & copy
As DropdownMenu, plus: the first group holds the primary object commands with the default action first (the one
double-click performs, e.g. "Open"); include counts on selection menus; show shortcuts so the menu doubles as
shortcut documentation. Never include commands that ignore the clicked object.

### Keyboard & accessibility
- Invocation: Shift+F10 or the Menu key opens the context menu for the focused item, anchored to that item's rect
  (`BottomStart`), not the pointer.
- Inside: identical key map to DropdownMenu (arrows, Home/End, type-ahead, Right/Left submenus, Enter, Esc, Tab).
- Closing returns focus to the object that owned the menu; if the command deleted it, focus moves to its neighbor
  (§10 "focus is never lost").
- Every context-menu command must also be reachable through a visible affordance or shortcut — right-click is an
  accelerator, not a home.

### Do / Don't
- **Do** re-target selection before opening on an unselected item. **Don't** run commands against an invisible selection.
- **Do** keep row anatomy identical to DropdownMenu. **Don't** give context menus their own visual dialect.
- **Do** put the double-click default action first. **Don't** bury "Open" under clipboard commands.
- **Do** anchor keyboard invocation to the focused item's rect. **Don't** open at a stale mouse position on Shift+F10.

### D2D notes
Shares `MenuPopup`/`MenuRendering` with MenuBar — one renderer, one look. The popup measures text before its HWND
exists (windowless DirectWrite path); use the same measurement API as the paint path or long labels clip (§11 text
measurement mixing). Owner handle must be set so the popup closes with its owner and z-orders above it.

## VirtualizedDropdownMenu

### Purpose & when to use
A DropdownMenu for very long, flat lists — thousands of fonts, symbols, time zones, log channels. Adds a pinned
search well and row virtualization so size never degrades open time or scrolling. Use above ~50 items. NOT for
ordinary command menus (DropdownMenu), NOT as a form field for picking a stored value (ComboBox / Select), NOT for
hierarchical data (TreeView in a Popover).

### Anatomy
- Panel: DropdownMenu's panel recipe (`SurfaceOverlay`, `Border`, `RadiusLg`, Raise 2).
- Search well, pinned at top: `Cell` (32px) row on `SurfaceSunken`, 1px `BorderSubtle` hairline below; 16px Search
  icon in `ForegroundSubtle` at `SpacingSm` inset, `SpacingSm` gap, then the query text (Body, `Foreground`;
  placeholder `ForegroundSubtle`). The well spans edge-to-edge inside the panel, top corners clipped by the panel's
  `RadiusLg`.
- List viewport: capped at 10 rows (`MaxVisibleItems`) — 320px — and virtualized beyond it; rows are exactly
  DropdownMenu rows (`Cell` height, `Surface3` pill, leading slot, truncating labels).
- Scrollbar: the unified framework scrollbar (subtle accent thumb, hover-expand), inset from the panel edge.
- Match count, optional: Small `ForegroundMuted` right-aligned inside the search well ("128 of 5,000").
- Placement, trigger behavior, and gap identical to DropdownMenu.

### Variants & sizes
- **Filter list** (default): search filters the flat list as the user types; no debounce for in-memory sources.
- **Async source**: remote lookups debounce 300ms and show the busy row while fetching.
- **Checkable list**: rows carry the `Primary` check glyph; the menu stays open across toggles and closes on Esc or
  outside click (multi-select workflows).
- Fixed 10-row viewport; the panel never grows with the data set.

### States
- Rows: the full DropdownMenu row matrix (rest / hover `Surface3` / pressed holds `Surface3` / keyboard highlight =
  pill / checked `Primary` glyph / disabled 45%).
- Search well focused: the well shows the §6 focus recipe adapted to an inset field — 1px `BorderFocus` on the well's
  hairline; no outer halo (it would clip against the panel). The well is focused from the moment the menu opens.
- Filtering: the highlighted row resets to the first match after every keystroke.
- Empty result: one non-interactive `Cell` row, centered Small `ForegroundMuted`: "No matches for 'quartz'". The
  search well stays; the panel never collapses below well + one row.
- Busy (async): one non-interactive row with a 16px Spinner + "Searching…" in `ForegroundMuted`.
- Invalid: not applicable.

### Motion
Pop 180ms / exit 110ms as DropdownMenu. Filtering re-renders the list instantly — never animate rows in/out during
typing. Scrolling uses the framework `SmoothScroller`; keyboard jumps (Home/End, PageUp/Down) land instantly.

### Content & copy
Placeholder names the domain: "Search fonts", not a bare "Search", when the domain is known — no ellipsis (§9).
Empty state echoes the query verbatim in quotes. Match count uses thin metadata voice ("128 of 5,000"). Row labels
follow the data's own casing; everything the control adds is sentence case.

### Keyboard & accessibility
- Focus lands in the search well on open; printable keys type there. Up/Down move the list highlight without leaving
  the well (composite-widget pattern); Enter activates the highlighted row; PageUp/PageDown move by a viewport;
  Home/End jump to first/last match.
- Esc is two-stage: a non-empty query clears first; a second Esc closes the menu and refocuses the trigger.
- Type-ahead is replaced by the search well — do not run both.
- The highlighted row must be scrolled into view whenever keyboard-moved; contrast rules as DropdownMenu.

### Do / Don't
- **Do** keep the search well pinned while the list scrolls. **Don't** let the well scroll away with the rows.
- **Do** reset the highlight to the first match per keystroke. **Don't** leave the highlight on a filtered-out index.
- **Do** show "No matches for '…'". **Don't** render an empty panel that looks broken.
- **Do** use fixed `Cell` row heights. **Don't** introduce variable-height rows — virtualization math must stay O(1).
- **Do** route Up/Down to the list while typing. **Don't** force a Tab press between searching and choosing.

### D2D notes
Paint only rows intersecting the viewport (the shared clip-window path); scanning stops at the first row past the
clip bottom so cost is O(visible), not O(items). Text layouts for visible rows may be cached but must be invalidated
on theme or DPI change. Substring-match emphasis, if added later, must render as separate before/match/after runs —
never draw the full label and overlay a recolored substring (offset double-draw ghosts). The Spinner in the busy row
is a continuous frame effect: unregister it the moment the row leaves the tree.
