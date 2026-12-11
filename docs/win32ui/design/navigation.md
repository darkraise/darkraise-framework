# Navigation - design spec

Navigation controls answer two questions at all times: *where am I* and *where can I go*. In this system the answer to
"where am I" is always the §2 current-item marker plus the `SelectionFill` recipe (§3.4) — no
control in this category may invent an alternative current-item marker. Shared rules: navigation chrome sits on its
dedicated surface (`SurfaceSidebar` for rails, `SurfaceHeader` for bars, `SurfaceSunken` for tab strip wells) and is
separated from content by a single 1px `BorderSubtle` hairline on the edge facing the content — never a shadow.
Navigation icons render at 20px in rails and page headers and 16px inside compact strips (toolbar, tabs, pagination),
per §8. All labels are sentence case. Every icon-only interactive requires a tooltip. Selection changes fill, border,
and foreground only; the marker never slides between siblings — it clears on the old item and paints in on the new
over a 90ms micro-fade — and the only other motion is explicit expand/collapse.

---

## Sidebar

### Purpose & when to use

The primary destination switcher for an application: a persistent left rail listing the app's top-level pages, grouped
into labeled sections, with an optional footer account row and a collapse toggle that reduces it to an icon rail. Use
it when the app has 4+ persistent destinations of equal rank. Do NOT use it for switching views *within* a page (use
`TabControl`), for value selection (use `SegmentedControl` or `ListBox`), or for transient tool palettes (use
`Drawer`). Apps with ≤3 destinations should prefer top tabs in the `AppBar` region instead of spending 256px of width.

### Anatomy

- **Rail**: `SurfaceSidebar` fill, no own border except a 1px `BorderSubtle` hairline on the right edge. Expanded
  width 256px; collapsed width is derived, not chosen: it must place the icon column center at exactly the same x as
  in expanded mode (section inset `SpacingXs` + item padding `SpacingMd` + half the icon), so icons stay pixel-static
  while the width animates. The scrollbar lane is permanently reserved so overflow never shifts the icon column.
- **Top strip**: height 48px, padding `SpacingSm`; hosts the optional header slot (brand icon + app name, Emphasis
  14/600 `Foreground`) docked left and the collapse button docked right.
- **Section label**: Caption 11px, weight 600, `ForegroundSubtle`, sentence case; the label text sits 12px from the
  rail edge (the section's 4px inset + an 8px label margin). Collapsed mode replaces the label with a
  1px `BorderSubtle` divider spanning the icon column width, centered.
- **Rail rhythm**: the rail's vertical rhythm is hand-tuned in 2px steps, deliberately tighter than the spacing
  scale — not one spacing token per section. The recipe: the scrollable section region pads 2px top / 6px bottom
  with a 2px gap between sections; each section pads 2px top / 8px bottom on its 4px horizontal inset; the label
  carries a further 2px top / 6px bottom margin and a 2px gap to its rows; rows sit 2px apart, each absorbing its
  own 6px vertical padding inside the pinned `Cell` height. Section-to-section separation is composed from these
  small gaps, never a single `Spacing*` value.
- **Item row**: height `Cell` (32), corner radius `RadiusMd`, horizontal padding `SpacingMd`, 2px vertical gap
  between rows (rows are full-height hit targets, so the 4px adjacent-target rule is satisfied by the row bounds).
  Contents: 20px icon, `SpacingSm` (8) gap, label Small 12px `Foreground`, optional badge right-aligned.
- **Badge**: count or dot, a `RadiusPill` capsule (§3.6), Caption 11px; semantic `ColorSet` subtle fill + subtle
  foreground.
- **Active marker**: the selected row carries a 1px `Primary` border + `Primary` 14% `SelectionFill` (composited
  source-over the row surface), a `Foreground`-600 label, and a `Primary` icon — the §2 current-item marker for
  rectangular nav rows; no accent bar or rail.
- **Footer account row**: height `CellLg` (40), padding `SpacingMd` horizontal; 24px round avatar, `SpacingSm` gap,
  two-line text block (name Small 12px `Foreground`, secondary Caption 11px `ForegroundMuted`), trailing 16px
  chevrons-up-down glyph in `ForegroundMuted`. Separated from the section list by a 1px `BorderSubtle` hairline with
  `SpacingSm` padding above and below.
- **Collapse button**: `CellSm` (24) square icon button, 16px panel-left-close / panel-left-open glyph,
  `ForegroundMuted`, `RadiusSm`.

### Variants & sizes

- **Expanded** (default, 256px): full labels, badges, section labels, footer text. The everyday state.
- **Collapsed icon rail** (derived width): each item becomes a `Cell`×`Cell` (32×32) square centered in the rail;
  labels move into a right-side tooltip; count badges collapse to a 6px dot anchored top-right of the icon square (the
  count is appended to the tooltip text); the footer shows the avatar only. For users who know the app and want width.
- There is no "mini" third size; density comes from the two modes only.

### States

Item rows implement the full §6 matrix:

| State | Recipe |
|---|---|
| Rest | Transparent fill, icon `ForegroundMuted`, label `Foreground` weight 400. |
| Hover | `Surface1` fill (one visible step above `SurfaceSidebar`), icon lifts to `Foreground`; 90ms in / 140ms out. |
| Pressed | `Surface2` fill, applied instantly (0ms in, 90ms out). |
| Focus-visible | 1px `BorderFocus` outline + 3px `Primary` halo at 25% alpha outside the row; keyboard only. |
| Selected (active page) | 1px `Primary` border + `Primary` 14% `SelectionFill` + label `Foreground` weight 600 + icon `Primary`. Hover on a selected row deepens the neutral `Surface1` step beneath the constant accent fill; the accent border and fill never change. |
| Disabled | Row content at 45% opacity, no hover/press, default cursor; tooltip still explains why if known. |
| Invalid | N/A. |
| Busy | An item whose destination is loading swaps its icon for a 16px `Spinner`; the row keeps its footprint and ignores clicks but keeps focus. |

Drag (reorder) is out of scope for 1.0.

### Motion

- Collapse/expand: rail width animates 240ms ease-in-out; labels, section labels, and badges fade out over the first
  90ms of collapse and fade in over the last 90ms of expand; icons do not move (the derived-width invariant).
- Active change: nothing travels between rows — the old row's marker clears and the new row's 1px `Primary` border +
  `Primary` 14% `SelectionFill` paint in over a 90ms micro-fade.
- Hover fades per §6 (90ms in / 140ms out). Collapsed tooltips use the Pop pattern, 180ms, after a 300ms hover delay.

### Content & copy

Item labels: 1–2 words, sentence case, nouns naming the destination ("Dashboard", "Team settings"), no verbs, no
trailing punctuation; truncate with an ellipsis beyond the label column and show the full text in a tooltip. Section
labels: one word where possible ("Workspace", "Admin"). Badge counts cap at "99+". Empty section: omit the section
entirely rather than showing a label with nothing under it. Footer secondary line is the role or email, truncated.

### Keyboard & accessibility

- The rail is one composite tab stop. Up/Down move between items (skipping section labels), Home/End jump to
  first/last, Enter or Space activates, Ctrl+B (recommended app-level binding) toggles collapse.
- Focus is never lost on collapse: if the focused item is collapsed, focus stays on its icon square.
- Active state is never color-alone: the 1px `Primary` border, the 600 weight, and the `SelectionFill` all change together.
- Icon `ForegroundMuted` on `SurfaceSidebar` and badge text on subtle fills must hold ≥3:1; label text ≥4.5:1.
- Collapsed rail: tooltips are mandatory for every item, the collapse button, and the footer avatar.

### Do / Don't

- **Do** keep the collapse toggle in the top strip at all times. **Don't** hide it behind a context menu.
- **Do** mark exactly one item active per rail. **Don't** show zero or two active items because a page is "between" areas.
- **Do** use a dot badge in collapsed mode. **Don't** render count pills in the rail — they overflow the 32px square.
- **Do** put sign-out and account actions in a menu opened from the footer row. **Don't** stack them as nav items.
- **Do** scroll the section region only. **Don't** let a long nav list push the footer or top strip off-screen.

### D2D notes

- The width animation must drive layout via the host (`PerformLayout` per frame), not paint-only translation; stop the
  frame tick the moment the target width is reached.
- The selected row's 1px `Primary` border draws on the `RadiusMd` row rect (clamp the radius to min(w,h)/2) and must
  be pixel-snapped so the hairline stays crisp.
- The `Primary` 14% `SelectionFill` and the neutral `Surface1` hover step are two stacked solid fills composited
  source-over; do not pre-blend into a literal color, or accent presets and theme switches will miss it.
- Tooltips are `SurfaceOverlay` + Raise 2 shadow on a separate popup window; no shadows inside the rail itself.

---

## MenuBar

### Purpose & when to use
The horizontal menubar (implemented by the `Menu` class, `Controls/Menu.cs`): an application's full command surface in
the window chrome ("File Edit View Help"). Use it for document-style or pro apps whose command count outgrows toolbars.
NOT for navigation between app sections (that is TabControl or Sidebar), NOT for a single button's commands
(DropdownMenu).

### Anatomy
- Bar: `SurfaceHeader` strip, `Cell` (32px) tall, full window width, 1px `BorderSubtle` bottom hairline. Bar content
  left-aligned starting at `SpacingSm` from the window edge.
- Top-level item: Body (13px) `Foreground` label, `SpacingMd` horizontal padding, label box spans the bar height; no icons and no
  chevrons at the top level.
- Item highlight, per `Menu.ItemStyle`: **Pill** (default) — a fill inset 2px horizontally and up to 4px vertically (a quarter of the bar height at most), radius `RadiusSm` so it follows the Radius axis, hover `Surface3`; **Strip** — the same fills across the full item slot, square; **Ghost** — no fill, the label `ForegroundMuted` at rest and `Foreground` when hovered, focused or open, and the open item underlined 2px in `Primary.Base`.
- Open item (Pill and Strip; Ghost uses its underline instead): `SelectionFill` (`Primary.Base` at 14% alpha,
  source-over `SurfaceHeader`) + `Foreground` text; the item reads as "current" while its dropdown is open. Never a solid accent block: a menubar is chrome, not a CTA.
- Dropdowns: exactly the DropdownMenu panel and rows, placed `BottomStart` of the open item, gap 0 so the panel sits
  flush under the bar's hairline.
- Checked rows (`MenuItem.IsChecked`) paint a `Check` glyph in the icon column in place of the row's icon; the host, not the menu, flips the state.

### Variants & sizes
- **Standard menubar**, in three item styles (Pill default, Strip, Ghost; see Anatomy). Depth ≤ 2 submenu levels below a top-level dropdown.
- Right-aligned auxiliary items (e.g. "Help") are permitted as a trailing group but stay in the same tab sequence.
- One height (`Cell`). Overflow: a menubar never wraps; if the window is too narrow, trailing items collapse into a
  final "…" item whose dropdown lists them.

### States
| State | Recipe |
| --- | --- |
| Rest | `Foreground` label on `SurfaceHeader`. |
| Hover | `Surface3` fill in the item style's shape (none for Ghost; its label brightens). |
| Focus-visible | After Alt (on release, so a held Alt does nothing until it is let go; Alt+key chords and AltGr never enter), F10, Tab-in or an arrow key, the keyboard item shows the §6 ring (1px `BorderFocus` + 3px 25% halo) drawn inward on its highlight shape, inside the bar bounds. A mouse hover never moves it. Once a dropdown opens, the roving pill inside the dropdown takes over. Alt or F10 with a dropdown open closes it. Esc from a dropdown returns the ring to the item that was open when Alt/F10 entered menu mode or the bar already had focus; Esc from a dropdown a click opened on an unfocused bar, like any other dismissal (outside click, Alt/F10, running a command), drops the bar selection and ends menu mode. |
| Open (selected) | `Primary` 14% fill + `Foreground` text for the whole open duration (Ghost: `Foreground` text + the 2px accent underline, no fill). |
| Disabled item | `ForegroundSubtle` label, no hover or open fill, default cursor; clicks and hover-switch are inert, arrow navigation skips it, and it never opens. |
| Invalid / busy | Not applicable to the bar. |

There is no Pressed state: mouse-down opens the dropdown, so an item goes straight from Hover to Open.

Hover-follow: while any dropdown is open, merely hovering another top-level item closes the current dropdown and opens
that one (no click needed) — the open highlight (`SelectionFill`) and its dropdown re-anchor to that item instantly, a
cross-fade of the highlight rather than a travelling bar.

### Motion
First dropdown of a session: Pop 180ms from the bar edge. While moving between open top-level items the incoming
dropdown appears instantly (0ms) — animating each hop makes scanning feel gluey. Exit 110ms when the chain closes.
Reduced motion: instant everywhere.

### Content & copy
Top-level items are single sentence-case words ("File", "Edit", "View", "Help") — one word, no icons. Dropdown rows
follow DropdownMenu copy rules (verb phrases, ellipsis for dialog-openers, shortcuts right-aligned). Keep every
top-level dropdown under ~16 rows; overflow into submenus by topic, not alphabet.

### Keyboard & accessibility
- Alt or F10 moves focus into the menubar (first item, focus ring); Alt again or Esc leaves it and restores prior
  focus.
- A click that opens a dropdown enters the same menu mode without a ring: focus returns to the control that had it
  when the menu ends (a command runs, an outside click, a click on the open item, Alt/F10, or one Esc), with the
  ring only when a key ended it. One Esc closes such a menu and leaves no box on the bar. A click on a bar already in
  Alt/F10 menu mode keeps that mode's two-step Esc. A click on a bar that had Tab focus enters no menu mode: Esc
  closes the dropdown with the box on that title, and the bar keeps focus and its Tab ring after a second Esc. Tab
  or a click away from the bar ends menu mode where focus went. A click on a command-only top-level item leaves focus where it was.
- Left/Right move across top-level items — and when a dropdown is open, they close it and open the neighbor's.
  Down (or Enter) opens the focused item's dropdown highlighting its first row; inside, DropdownMenu's key map
  applies; in Alt/F10 menu mode Esc closes the dropdown first, then a second Esc exits the bar.
- The bar participates in Tab order as a single stop; arrows do the internal work.
- Contrast: `Foreground` on `SurfaceHeader` and on the `Primary` 14% fill both meet 4.5:1; verify per accent preset.

### Do / Don't
- **Do** use `SelectionFill` (`Primary` 14%) for the open item. **Don't** paint a solid accent block in the chrome.
- **Do** let the open dropdown follow the hovered item. **Don't** require a click per top-level item while one is open.
- **Do** keep top-level items one word, no icons. **Don't** turn the menubar into an icon toolbar.
- **Do** collapse overflow into a trailing "…" item. **Don't** wrap the bar to a second line.

### D2D notes
Bar paints as box-model background + per-edge bottom border — no hand-drawn hairlines. Dropdown panels are the shared
`MenuPopup`; the flush (gap 0) placement must keep the panel's top border overlapping the bar's bottom hairline by
0px, not -1px, or a 2px seam appears. Measure top-level labels with the same API used to paint them. The open-state
fill is a solid computed once per theme change, not per frame.

## TabControl

### Purpose & when to use

Switches between peer views *within* a page or region — settings categories, editor documents, detail panes. Exactly
one tab is active; inactive content unloads or hides but keeps its state. Use the closable style only for
user-created working sets (documents, terminals). Do NOT use tabs for the app's top-level destinations (use
`Sidebar`), for exclusive value selection inside a form (use `SegmentedControl` — the `Segmented` tab variant looks
similar but switches views, not form values), or for progressive disclosure of one region (use
`Accordion`/`Collapsible`).

### Anatomy

- **Strip** (`TabPosition`, default `Top`): the `Top` strip is 40px = `Cell` tab rows + `SpacingXs` top/bottom
  breathing room, full width, tabs left-aligned with gap `SpacingXs` (4); the `Left` strip is a vertical rail (~160px,
  clamped to the longest tab) of full-width `Cell` (32) rows. All three variants support both positions.
- **Tab**: height `Cell` (32), horizontal padding `SpacingMd` (12). Contents: optional 16px leading icon, `SpacingSm`
  (8) gap, label Small 12px, optional count badge, optional close button. The rest fill and the active marker are the
  variant's (below).
- **Active marker** (varies by variant): **Underline** paints a static 2px `Primary` underline along the active tab's
  content edge, inset `SpacingXs`, overlaying the baseline hairline (the §2 top-tab marker); **Elevated** frames the
  active tab with a 1px `Primary` border that opens into a matching `Primary`-bordered content area (a folder-tab that
  is part of the frame); **Segmented** lifts the active tab to an accent-bordered chip inside the sunken track. All
  cross-fade in place at the 90ms micro tempo — none travels between tabs.
- **Close button**: 12px x glyph in a 16px visual square (`RadiusSm` hover fill), 24×24 hit target, placed 6px after
  the label.
- **Overflow button**: `CellSm` (24) square icon button with a 16px chevron-down glyph, pinned at the strip's trailing
  end, separated by a 1px `BorderSubtle` hairline with `SpacingSm` margin.

### Variants & sizes

The visual style is the `Variant` axis (`TabVariant`); the docking edge is the orthogonal `Position` axis
(`TabPosition`).
- **Elevated (`TabVariant.Elevated`, default)**: Visual-Studio-style tabs on a `SurfaceSunken` strip (rounded to the
  theme radius). The active tab is a `RadiusMd` card framed with a 1px `Primary` border on every edge except the one
  opening into the content, and the content area carries the same 1px `Primary` frame — one continuous accent outline.
  Active interior `SurfaceBase`, label `Foreground` 600; inactive tabs `SurfaceSunken` / `ForegroundMuted`, hover
  `Surface3`. The workhorse default for document panes and detail views.
- **Underline (`TabVariant.Underline`)**: transparent strip + a 1px `BorderSubtle` baseline + a static 2px `Primary`
  underline on the active tab (the §2 top-tab marker). The lightest treatment, for settings pages.
- **Segmented (`TabVariant.Segmented`)**: the tabs sit inside a `SurfaceSunken` rounded track (`RadiusLg`); the active
  tab is an accent-bordered chip (`Primary` border + interior at `RadiusMd`) with a `Primary` 600 label, hover
  `Surface2`. Reads like a `SegmentedControl` — for inline exclusive view switches and closable working sets.
- **Position** (`TabPosition`, default `Top`): `Top` runs the strip along the top edge; `Left` docks it as a vertical
  rail with full-width rows. Every variant supports both.
- One row height (`Cell`). Density is not achieved by shrinking tabs.

### States

| State | Recipe |
|---|---|
| Rest (inactive) | Label `ForegroundMuted` weight 400, icon `ForegroundMuted`, no fill. |
| Hover | Underline: `Surface1` on the page surface. Elevated / Segmented: one visible step above the `SurfaceSunken` strip (`Surface3` / `Surface2`). Label lifts to `Foreground`; 90ms in / 140ms out. |
| Pressed | One further surface step, 0ms in / 90ms out. |
| Focus-visible | 1px `BorderFocus` + 3px `Primary` 25% halo around the tab; keyboard only. |
| Selected (active) | Label weight 600, icon lifts; the active marker is the variant's — Underline = the 2px `Primary` underline alone (no fill); Elevated = the 1px `Primary` frame + `SurfaceBase` interior; Segmented = the accent-bordered chip with a `Primary` label. Each pairs the marker with the 600 weight, never color alone. |
| Disabled | Tab at 45% opacity, skipped by arrow navigation, no tooltip pretending it works. |
| Invalid | Validation-carrying tabs (e.g. a form section with errors) show a 6px `Destructive` dot after the label — never a red tab label alone. |
| Busy | A loading tab swaps its leading icon for a 16px `Spinner`; label stays; activation is allowed. |

### Motion

- Activation: the active marker (underline, accent frame, or chip) does not slide between tabs — it clears on the old
  tab and cross-fades in on the new over a 90ms micro-fade, together with the label weight/color change. Content swaps
  with a 90ms crossfade — no sliding pages in 1.0.
- Close: the closing tab collapses its width to 0 over 150ms ease-in-out while fading; siblings slide left in the
  same layout pass. Focus and activation move to the right neighbor, else the left.
- Overflow menu: Pop pattern, 180ms, anchored to the overflow button. Scroll-mode strips animate scroll 150ms.

### Content & copy

Tab labels: 1–3 words, sentence case, nouns ("General", "Access tokens"); max ~20 characters before truncation with
ellipsis + tooltip. Never number tabs. Count badges only when the number is actionable ("Issues 12"). Document tabs
show the file name verbatim (the one exception to sentence case). An empty closable strip shows the region's
empty-state invitation, e.g. "Open a file to start editing", Body 13px `ForegroundMuted`, centered in the content area.

### Keyboard & accessibility

- The strip is one composite tab stop; Tab then moves into the active tab's content, not the next tab.
- Left/Right (Up/Down in the `Left` position) move focus between tabs; activation follows focus after a 150ms settle
  (automatic activation) except in the Segmented/closable variant, where Enter/Space activates (manual — documents may
  be expensive to load). Home/End jump to first/last. Ctrl+Tab / Ctrl+Shift+Tab cycle; Delete or Ctrl+W closes a
  closable tab; Esc inside the overflow menu returns focus to the overflow button.
- After a tab chord (Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+1..9, Ctrl+W) pressed inside a page, focus moves into the newly
  active page's first focusable control, or onto the tab strip when that page has none; a chord pressed on the focused
  strip leaves focus on the tab header. Focus a handler already moved is left where it is.
- Closing the focused tab moves focus to its neighbor — focus is never dropped.
- Active state always pairs the variant's marker (underline, accent frame, or accent chip) with weight 600 — never
  color alone; inactive `ForegroundMuted` must hold ≥4.5:1 on its strip surface.

### Do / Don't

- **Do** keep one row of tabs and overflow the rest. **Don't** wrap tabs to a second row.
- **Do** put the close affordance on hover and on the active tab. **Don't** render 12 close buttons at rest.
- **Do** use the `Left` position when labels are long. **Don't** truncate every top tab to make them fit.
- **Do** confirm before closing a tab with unsaved changes (dialog: "Close without saving?"). **Don't** close silently.
- **Do** keep tab order stable. **Don't** re-sort tabs on activation (no MRU reordering of the visible strip).

### D2D notes

- The active marker cross-fades between tabs rather than sliding — fade the old out and the new in over 90ms, each
  pixel-snapped; there is no x/width interpolation. For Underline, that marker is the 2px `Primary` underline: draw
  the baseline hairline first and the underline second (both pixel-snapped) so no seam shows.
- Elevated and Segmented draw the active accent border as two aligned rounded-rect fills (accent base, then the
  interior surface inset 1px) rather than a stroked rect, so the 1px frame stays crisp instead of anti-aliasing to ~2px.
- The width-collapse close animation changes layout every frame — batch it through the strip's own layout pass and
  cap it to the strip (do not relayout the content region per frame).
- Overflow menu is a `SurfaceOverlay` popup with Raise 2; the strip itself never casts a shadow.

---

## ToolBar

### Purpose & when to use

A dense strip of immediate, view-scoped actions — formatting, view toggles, refresh — placed directly above the
content it acts on. Actions execute now; nothing in a toolbar navigates. Use it when a view has 3+ recurring actions.
Do NOT use it for the app header (use `AppBar`), for rare or destructive actions (put them in a `DropdownMenu` or
`ContextMenu`), or for switching content (use `TabControl`/`SegmentedControl`).

### Anatomy

- **Strip**: `SurfaceHeader` fill, 1px `BorderSubtle` hairline on the edge facing content (bottom when horizontal,
  right when vertical). Height 40px = `CellSm` items + `SpacingSm` padding top/bottom; horizontal padding `SpacingSm`.
- **Icon button**: `CellSm` (24) square, 16px glyph in `ForegroundMuted`, `RadiusSm`. Exactly the min hit target, so
  item gap is `SpacingXs` (4) — the mandated minimum separation between adjacent targets.
- **Text button**: `CellSm` height, `SpacingSm` horizontal padding, Small 12px label, ghost variant.
- **Toggle button**: same geometry as icon button; checked state per §6.
- **Separator**: 1px `BorderSubtle` line spanning the strip's cross axis minus a 6px inset at each end, with
  `SpacingXs` margin on both sides. Use between task groups, never between every item.
- **Spacer**: flexible gap pushing trailing items to the far edge (e.g. a settings button docked right).
- **Overflow button**: `CellSm` square, 16px more-horizontal glyph, always the last item when overflow is possible.

### Variants & sizes

- **Horizontal** (default): described above; the workhorse.
- **Vertical**: same metrics rotated; strip width 40px, hairline on the right; for drawing/canvas tools docked left.
- **Large**: `Cell` (32) items and 48px strip for touch-forward or primary-editor toolbars; icons stay 16px.
- Buttons default to the ghost variant; a toolbar never contains solid `Primary` buttons — the page's primary CTA
  does not live in a toolbar.

### States

Per item (all inherit §6 exactly):

| State | Recipe |
|---|---|
| Rest | Transparent, glyph `ForegroundMuted`. |
| Hover | `Surface2` fill (one visible step above `SurfaceHeader`), glyph `Foreground`; 90ms in / 140ms out. |
| Pressed | `Surface3`, 0ms in / 90ms out. |
| Focus-visible | 1px `BorderFocus` + 3px `Primary` 25% halo; keyboard only. |
| Checked (toggles) | `Primary` 14% `SelectionFill` + `Primary` glyph; a checked toggle on hover deepens the neutral `Surface2` step beneath the constant accent fill. |
| Disabled | 45% opacity, no hover/press response, default cursor; tooltip still names the action and, when known, why it is unavailable ("Redo — nothing to redo"). |
| Invalid | N/A. |
| Busy | An in-flight action swaps its glyph for a 16px `Spinner` and ignores input; footprint unchanged. |

### Motion

Hover/press fades only (90ms/140ms and 0ms/90ms). The overflow menu uses Pop, 180ms. Items entering/leaving overflow
on resize relocate instantly — no per-item animation during window resize. Nothing in a toolbar loops or pulses.

### Content & copy

Icon-only buttons require tooltips: verb-first, sentence case, with the shortcut appended in a `Kbd` face ("Bold
Ctrl+B"). Text buttons: one word where possible. Toggle tooltips name the action, not the state ("Show grid", not
"Grid on"). Ellipsis (…) only on items that open a dialog needing further input ("Export…"). A toolbar has no empty
state — with no actions, do not render the strip.

### Keyboard & accessibility

- One composite tab stop; Left/Right (Up/Down vertical) move focus through items, skipping separators and spacers,
  wrapping at the ends. Home/End jump. Enter/Space activate; Space toggles toggles.
- Focus returns to the overflow button when its menu closes; a focused item moved into overflow moves focus to the
  overflow button.
- Checked toggles must not rely on the accent fill alone — the glyph turns `Primary` too (shape+color pair is
  acceptable because the fill is a shape change; the tooltip carries the state for clarity).
- Glyphs at `ForegroundMuted` on `SurfaceHeader` must hold ≥3:1.

### Do / Don't

- **Do** group related actions with separators (clipboard | history | view). **Don't** exceed ~8 items per group.
- **Do** overflow low-traffic items first. **Don't** let the strip clip items silently with no overflow button.
- **Do** keep icon metaphors from the Lucide set consistently. **Don't** mix text and icon buttons within one group.
- **Do** disable unavailable actions in place. **Don't** hide them — layout jumps destroy muscle memory.
- **Do** dock persistent utilities (settings) behind a spacer. **Don't** center-float items in the strip.

### D2D notes

- Hover fills are `RadiusSm` rounded rects on `CellSm` squares — radius 4 needs no clamping but must be pixel-snapped
  so adjacent 24px items do not shimmer.
- The separator hairline must be drawn pixel-snapped at device pixels; at 150% DPI round to the nearest whole device
  pixel, never anti-alias a 1px line across two.
- Overflow recomputation happens on layout only, never per frame; the strip itself paints in a single pass with no
  shadows, no gradients.

---

## AppBar

### Purpose & when to use

The page-level header inside the content region (right of the `Sidebar`): names the current page, hosts global search,
and carries page-scoped actions plus the account avatar. One per page, always at the top. It carries no window chrome —
minimize/close and dragging belong to `WindowTitleBar`. Do NOT use it for view-scoped action strips (use `ToolBar`
below it) or as a section divider inside scrolling content (use a heading label).

### Anatomy

- **Bar**: `SurfaceHeader` fill, 1px `BorderSubtle` bottom hairline, height 48px (single line) or 56px when a
  subtitle is present. Horizontal padding `SpacingLg` (16), slot gap `SpacingMd` (12).
- **Leading slot**: optional back button — `Cell` (32) square ghost icon button, 20px arrow-left glyph — or a brand
  icon. Sits before the title with `SpacingMd` gap.
- **Title block**: title Title 16px/600 `Foreground`, single line, ellipsis truncation; subtitle Caption 11px
  `ForegroundMuted` beneath with 2px gap. The block is not interactive.
- **Center slot**: global search input — `Cell` (32) tall, `RadiusMd`, `SurfaceSunken` fill with 1px `Border`, 16px
  search glyph left at `SpacingSm` inset, placeholder `ForegroundSubtle`, trailing `Kbd` hint ("Ctrl+K"). Width fills
  the center region, clamped 280–480px, truly centered in the bar (not centered in the leftover space). Below 720px
  bar width the search collapses to a `Cell` icon button that opens the search as an overlay.
- **Trailing slot**: page actions as `Cell` (32) square ghost icon buttons with 20px glyphs, gap `SpacingXs`; at most
  one solid `Primary` text button (the page CTA) placed leftmost in the slot; then a 1px `BorderSubtle` vertical
  separator with `SpacingSm` margins; then the avatar.
- **Avatar**: 24px round image (fallback: initials on `Surface3`, Caption 11/600) inside a `Cell` (32) hit target;
  opens the account menu.

### Variants & sizes

- **Standard** (48px): title + search + actions. Default for every page.
- **With subtitle** (56px): adds the muted context line ("12 members · updated 2h ago").
- **Compact** (40px): title and actions only, no search, `CellSm`-friendly; for secondary windows and tool dialogs.
- The bar never grows beyond 56px; anything needing more space is page content, not header.

### States

The bar itself is static chrome; states apply to its children, which follow their own specs. AppBar-specific rules:

- **Icon buttons**: rest glyph `ForegroundMuted`; hover `Surface2` fill + `Foreground` glyph (the `SurfaceHeader`
  host makes `Surface1` invisible — one visible step minimum); pressed `Surface3`; focus-visible per §6; disabled 45%.
- **Search**: rest as anatomy; hover `BorderHover`; focused 1px `BorderFocus` + halo (this control shows its focus
  ring for pointer focus too, as a text input); busy (search in flight) swaps the glyph for a 16px `Spinner`.
- **Avatar button**: hover adds a `Surface2` ring-fill behind the image; open (menu showing) holds the hover fill;
  focus-visible halo around the 32px hit circle.
- **Busy (page loading)**: an indeterminate 2px progress sweep may run along the bar's bottom hairline — the one
  sanctioned looping motion, and it must stop when loading ends.
- Invalid and selected do not apply to the bar.

### Motion

Child hover/press fades per §6. The account menu and search overlay use Pop, 180ms, anchored to their triggers. The
progress sweep follows §7 Progress. The bar itself never animates height; switching pages swaps title text with a
90ms crossfade, no slide.

### Content & copy

Title = the current nav destination's exact label ("Team settings" in the Sidebar means "Team settings" here — one
name per flow). Sentence case; no app name in the title (that lives in the window title bar). Subtitle is metadata,
not a sentence — fragments joined by " · ". Search placeholder: "Search" or "Search projects" — it names the scope
and never carries an ellipsis (a placeholder is neither of §9's two sanctioned cases; window-shell.md's strip search
follows the same rule). Action tooltips: verb-first ("Create project", "Filter results"). Avatar tooltip:
the account name.

### Keyboard & accessibility

- Children are ordinary tab stops in visual order: leading → search → CTA → action buttons → avatar. The bar is not a
  composite (unlike ToolBar) because its children are heterogeneous.
- Ctrl+K (or the app's chosen binding, shown in the `Kbd` hint) focuses search from anywhere; Esc in search clears
  text first, then returns focus to the previously focused control.
- The account menu traps arrows while open and returns focus to the avatar on Esc/close.
- Title contrast ≥4.5:1 on `SurfaceHeader`; 20px glyphs at `ForegroundMuted` ≥3:1. The `Kbd` hint may use
  `ForegroundSubtle` because it is a redundant affordance.

### Do / Don't

- **Do** keep exactly one solid `Primary` button in the bar at most. **Don't** line up three accent CTAs.
- **Do** collapse search to an icon under 720px. **Don't** let the title truncate to nothing while search stays wide.
- **Do** mirror the Sidebar's active label as the title. **Don't** invent a second name for the same page.
- **Do** put overflow page actions in a more-horizontal menu. **Don't** exceed 4 visible icon actions.
- **Do** keep the bar non-draggable. **Don't** replicate window controls here — that is `WindowTitleBar`'s job.

### D2D notes

- Bottom hairline and the optional progress sweep occupy the same edge: draw the hairline, then the 2px sweep above
  it; the sweep is a translated solid-fill segment via `FrameScheduler`, and its tick must stop on completion.
- True centering of the search slot means centering on the bar's own width, then resolving collisions by shrinking
  toward its 280px minimum before yielding to slots — implement as a two-pass measure, not per-frame nudging.
- Avatar images clip to a circle (rounded-rect clip at radius = half size, clamp exact); cache the decoded bitmap —
  never decode per frame.

---

## Pagination

### Purpose & when to use

Splits a long, ordered result set (tables, search results) into numbered pages and shows position within it. Use when
users need random access to pages and a sense of total size. Do NOT use it for feeds without a meaningful total
(use a "Load more" `Button` or infinite scroll), for wizard steps (use `Steps`), or for 2–5 peer views (use
`TabControl`).

### Anatomy

- **Row**: transparent background (inherits the host surface), cells in a horizontal row, gap `SpacingXs` (4).
- **Page cell**: `Cell` (32) square minimum, width grows with digit count with `SpacingSm` horizontal padding,
  `RadiusMd`, label Small 12px centered, tabular figures (Cascadia Mono or DirectWrite tabular numerals) so widths
  do not wobble between pages.
- **Prev/next buttons**: `Cell` (32) squares, 1px `Border` outline, `RadiusMd`, 16px chevron-left/right glyphs in
  `ForegroundMuted`. Optional first/last buttons use chevrons-left/right double glyphs, outermost.
- **Ellipsis cell**: `Cell` square, 16px more-horizontal glyph in `ForegroundSubtle`, no border, not interactive, not
  focusable. Appears when total pages exceed the visible window (default 5, configurable 3–9 odd numbers only, so the
  current page can center).
- Window rule: first and last page numbers are always visible; the moving window centers on the current page;
  ellipses appear on whichever side has hidden pages.

### Variants & sizes

The variant is the `Variant` property (`PaginationVariant`); the size is a separate, orthogonal `SizeVariant` axis.
- **Default** (`PaginationVariant.Default`): bordered prev/next, ghost page cells, `SelectionFill` current page. For
  table footers and search results.
- **Outlined** (`PaginationVariant.Outlined`): 1px `Border` on every cell; the current page swaps to a 1px `Primary`
  border + `Primary` 600 text. For dense data pages where the row needs firmer structure against busy content.
- **Filled** (`PaginationVariant.Filled`): a rounded track fill behind all cells; the current page is a solid `Primary`
  fill with on-color text — the §3.4 committed-value idiom, not `SelectionFill`, so a Filled row reads as one connected
  control. For prominent standalone pagers.
- **Size** (`SizeVariant`, a `FontSize`): `Sm` = `CellSm` (24) cells with Caption 11px labels for dense grids · `Md` =
  `Cell` (32), the default · `Lg` = `CellLg` (40); the gap stays `SpacingXs` (the minimum target separation). Size is
  orthogonal to the three variants — there is no separate "compact" variant.

### States

| State | Recipe |
|---|---|
| Rest (page cell) | Transparent, label `ForegroundMuted`. |
| Hover | `Surface1` fill on base surfaces (step up per host), label `Foreground`; 90ms in / 140ms out. Prev/next: `BorderHover` plus the same fill step. |
| Pressed | `Surface2` (0ms in / 90ms out). |
| Focus-visible | 1px `BorderFocus` + 3px `Primary` 25% halo on the focused cell; keyboard only. |
| Selected (current page) | Default: `Primary` 14% `SelectionFill` + label `Foreground` weight 600 — the `SelectionFill` recipe (§3.4), not a solid accent block. Outlined: a 1px `Primary` border + `Primary` 600 text. Filled: a solid `Primary` fill + on-color text (the §3.4 committed-value idiom). The current cell stays interactive-looking but re-clicking is a no-op. |
| Disabled | Prev at page 1 and next at the last page render at 45% opacity with `BorderSubtle`, no hover, and are skipped by arrow navigation. The whole control disabled: everything 45%, no response. |
| Invalid | N/A. |
| Busy | While a page loads, the row stays enabled-looking but ignores input; the host view shows the loading state (skeleton rows) — pagination itself shows no spinner. |

### Motion

Hover/press fades only. Page changes re-window the numbers instantly — no sliding number reels; the only animated
element is each cell's own fill fade. The current-page fill fades in over 90ms on the newly selected cell.

### Content & copy

Numbers only in cells — never "Page 3". Prev/next are icon-only and carry tooltips "Previous page" / "Next page"
(first/last: "First page" / "Last page"). A running "{current} of {total}" or "Page 3 of 24" belongs in surrounding
copy, not inside the control. Zero or one page: hide the control entirely — never render a lone disabled "1".

### Keyboard & accessibility

- One composite tab stop. Left/Right move focus across enabled cells (skipping ellipses), Home/End jump to the
  first/last page cell, Enter/Space activates the focused cell. PageUp/PageDown map to prev/next when the host does
  not consume them.
- After re-windowing, focus follows the logical page it was on; if that page left the window, focus moves to the
  current-page cell — focus is never dropped.
- Current page must not be color-alone: the 14% fill pairs with the 600 weight (Outlined pairs border + weight).
- `ForegroundMuted` labels must hold ≥4.5:1 on the host surface; the ellipsis glyph is decorative and may sit at
  `ForegroundSubtle`.

### Do / Don't

- **Do** keep the visible window odd-sized and centered on the current page. **Don't** let the row change width as
  the user pages (reserve the ellipsis slots).
- **Do** drop to the `Sm` size (or fewer visible pages) when width is tight. **Don't** wrap cells to a second line.
- **Do** hide the control at ≤1 page. **Don't** show it disabled as decoration.
- **Do** keep page size changes outside this control (a `ComboBox` beside it). **Don't** bolt a rows-per-page menu
  onto the pagination row itself.
- **Do** use first/last buttons only when totals are large (>20 pages). **Don't** show four chevron buttons for 6 pages.

### D2D notes

- Reserve cell widths from the widest number in the current window (measure once per re-window with one measurement
  API — mixing measurement APIs clips bold 600 tails per §11).
- All cells render in a single pass of solid fills and one text run each; no shadows, no gradients, no per-frame work
  outside the 90/140ms hover fades.
- `RadiusMd` (6) on `CellSm` (24) cells is well under the min(w,h)/2 clamp but still snap the rects to whole pixels so
  the 1px outlines of adjacent bordered cells do not blur together.

---

## AppShell

### Purpose & when to use

`AppShell` (`Controls/AppShell.cs`) is the full-window navigation scaffold: it composes a `Sidebar` with a
`NavigationHost` (and optional top/side/bottom panels) and binds them to a `OneActiveConductor<DarkraiseScreen>`, so
declaring a list of pages yields a working shell — the rail, the content region, the active-page sync, and navigation
by key, index, or sidebar click. Use it as the root of an MVVM app whose screens are peer destinations. Do NOT use it
for a single-screen tool (host the one view), for within-page view switching (use `TabControl`), or when you need a
bespoke chrome layout the DockPanel scaffold can't express (compose `Sidebar` + `NavigationHost` yourself).

### Anatomy

A `DockLayout` scaffold around the shared nav surfaces:
- **Sidebar** (`DockPosition.Left`, when `ShowSidebar`): the destination rail (the Sidebar spec). Its sections and
  items are built from each page's `Category` and `Icon`/`Label`, and clicking an item navigates.
- **Content** (`DockPosition.Fill`): a `NavigationHost` (below) that swaps in the conductor's active screen's view.
- **TopBar** (`DockPosition.Top`, optional): a bar across the content region, right of the rail and above the host —
  typically an `AppBar`; persists across page navigation.
- **RightPanel / BottomPanel** (`DockPosition.Right` / `Bottom`, optional): usually `DockPane`s (their `Edge` is set
  automatically) for a persistent inspector or console.

### Variants & sizes

One scaffold; the knobs are which regions are present:
- **With / without sidebar** (`ShowSidebar`, default on).
- **Pages** are declared as `ShellPage`s (`Key`, `Label`, `Icon`, optional `Category` for section grouping, and a
  `ScreenFactory` or `ControlFactory`). Categories become the Sidebar's labelled sections.
- **Optional TopBar / RightPanel / BottomPanel** as above.
- Size fills the host window; the rail and panels take their own widths per their specs.

### States

The shell itself is structural; state lives in its hosted surfaces.
| State | Recipe |
|---|---|
| Rest | Rail + content (+ optional bars) laid out; the active page's sidebar item carries the §2 current-item marker. |
| Navigating | `Navigate` / `NavigateAsync` activates the page's screen on the conductor; the host swaps views and the active sidebar item syncs. `Navigated` fires with the page key. |
| Busy / disabled / invalid | n/a at the shell; the active screen and rail own their states (a page loading shows its own busy scaffold; a nav item loading swaps its icon for a `Spinner` per the Sidebar spec). |

### Motion

None of its own beyond its parts: the Sidebar collapse animates per its spec, view swaps follow the `NavigationHost`
(instant in 1.0), and a `DockPane` slides per its spec. The shell just relayouts when a region's size changes.

### Content & copy

No copy of its own; page labels (Sidebar items and, mirrored, an AppBar title) follow the Sidebar/AppBar voice — one
name per destination across the whole flow (§9). Section labels come from each page's `Category`.

### Keyboard & accessibility

The shell delegates: the Sidebar is one composite tab stop, the content region and any bars are ordinary stops in
declaration order, and initial focus lands in the content, not the rail (§10). Exactly one page is active at a time —
the conductor guarantees it, and the shell reflects it in the rail marker.

### Do / Don't

- **Do** declare peer destinations as `ShellPage`s and let `AppShell` build the rail. **Don't** hand-add Sidebar items
  and wire navigation separately — they drift out of sync with the conductor.
- **Do** group pages with `Category` for labelled sidebar sections. **Don't** flatten unrelated pages into one list.
- **Do** put a persistent inspector/console in `RightPanel` / `BottomPanel` as a `DockPane`. **Don't** rebuild it per page.
- **Do** mirror the active page's label in a `TopBar` `AppBar`. **Don't** invent a second name for the same destination.

### D2D notes

Pure composition — the shell paints nothing itself; its `DockLayout` arranges the rail, bars, panels, and host, each of
which owns its rendering. Keep region measures on whole pixels so the content fill starts on a pixel boundary and the
chrome hairlines stay crisp.

---

## NavigationHost

### Purpose & when to use

`NavigationHost` (`Controls/NavigationHost.cs`) is Win32UI's content host — the equivalent of a WPF `ContentControl`:
it shows exactly one child and swaps it on navigation. Bound to a `OneActiveConductor<DarkraiseScreen>`, it resolves
and displays the conductor's active screen's view; unbound, it hosts an imperative control via `SetContent`. Use it
wherever a region must swap its whole content by view-model (the content region of an `AppShell`, a master-detail
detail pane, a wizard body). Do NOT use it for switching between peer tabs with a visible strip (use `TabControl`), for
a list of items (use `ListBox` / `DataGrid`), or as a layout container (it holds one child, not a stack).

### Anatomy

Invisible host, one child:
- **Active child**: the current screen's view (resolved once via `DataTemplateBinder`, the MVVM `FooViewModel` →
  `FooView` convention) or the control passed to `SetContent`, filling the host bounds.
- **View cache**: each screen's resolved view is cached and **detached** (not disposed) on swap, so returning to a
  screen preserves its view state; a view is cleaned up and disposed only when its screen leaves the conductor's
  `Items` (or the host itself is disposed).
- No fill, border, or padding of its own — the host is a swap point, not a surface.

### Variants & sizes

- **Conductor-bound** (`Bind(conductor)`): tracks `ActiveItem`, swapping the view on change and evicting views for
  removed screens.
- **Imperative** (`SetContent(control)`): a plain single-child host that swaps and disposes the previous child like a
  normal control.
- Size is content-driven / fills its allotted region; `Current` exposes the shown child.

### States

| State | Recipe |
|---|---|
| Rest | The active child fills the host. |
| Swap | On `ActiveItem` change the outgoing view detaches (state kept) and the incoming one attaches; on removal from the conductor the leaving view is cleaned up and disposed. |
| Empty | No active item / no content → the host is empty (the region's own empty state, if any, is the host layout's job). |
| Disabled / busy / invalid / focus / selected | n/a — the host is transparent; the hosted screen owns every state. |

### Motion

None in 1.0 — view swaps are instant (no cross-fade). A caller wanting an animated swap wraps the incoming view in a
`Transition` (media-motion.md), not the host.

### Content & copy

None of its own — all copy belongs to the hosted screen.

### Keyboard & accessibility

Not focusable itself; focus flows into the active child, which owns the tab order. On a swap, focus follows the new
content; the detached (cached) view holds no focus. Focus is never stranded on a removed screen (§10).

### D2D notes

Zero draw calls — a pure host. The cache holds detached view roots that are NOT in `Children`, so it disposes them
itself on cleanup/dispose (they would otherwise leak). View resolution crosses the one reflection boundary of the MVVM
path (`DataTemplateBinder`), suppressed for the AOT gate.

---

## Breadcrumb

_Status: shipped (`Breadcrumb`, `View.Breadcrumb`). The file dialog's internal `BreadcrumbBar` (modals.md) shares its
collapse algorithm but keeps its own anatomy._

### Purpose & when to use

Shows where the current page sits in a hierarchy and lets the user jump to any ancestor: drill-down admin screens, file
and folder paths, document outlines, an app bar's "Jobs › Overview". Don't use it for a flat set of peers (that is
`TabControl` or `SegmentedControl`) or for step progress (that is `Steps`).

### Anatomy

- **Segments** — text buttons, Body (Md) or Small (Sm), with an optional leading icon (16px, 14px at Sm). Ancestors in
  `ForegroundMuted`; the last item is the current page, `Foreground` at Emphasis weight, and not clickable.
- **Separators** — a 16px (14px at Sm) chevron-right glyph in `ForegroundSubtle` between segments.
- **Truncation** — a label shows in full up to 160px, then truncates in the middle ("Quarterly…region").
- **Overflow** — when the trail does not fit, the root and the current item stay and the middle collapses into one "…"
  chip that opens a `DropdownMenu` listing the hidden items in trail order.

### Variants & sizes

- **Md** (default) — `Cell` row, Body text, 16px glyphs.
- **Sm** — `CellSm` row, Small text, 14px glyphs (leading icons and separators alike); for app bars and dense headers.

### States

| State | Recipe |
|---|---|
| Rest | Ancestors `ForegroundMuted`, current item `Foreground` Emphasis. |
| Hover | The hovered ancestor or "…" chip gets the host's hover step as a `RadiusSm` pill and its text goes `Foreground`. |
| Pressed | Activation happens on release. |
| Focus-visible | A 1px `BorderFocus` rounded rect around the focused segment; mouse focus shows nothing. |
| Disabled | 45% opacity; no hover, no activation. |

### Motion

None of its own; the overflow menu uses the standard menu Pop.

### Content & copy

Each label is the destination's own title, in its own case. Don't add a trailing separator after the current item.

### Keyboard & accessibility

One tab stop. On focus the nearest ancestor is focused; Left and Right move between clickable segments (the "…" chip
included), Home and End go to the first and last; Enter or Space activates. The current item is announced but not
actionable.

The focus ring tracks an item, not a slot position. If the window is resized so the trail re-collapses while the control
has focus, a focused item that collapses out of view moves the ring to the "…" chip that lists it and returns to the
item when it reappears; focus never lands on the non-clickable current item. Activating the "…" chip while its menu is
open closes that menu, otherwise it disposes the previous menu and opens a fresh one, so at most one overflow menu
exists; the control disposes it with itself.

### Do / Don't

- **Do** keep the root and the current item visible. **Don't** drop the current item to make room.
- **Do** make every ancestor clickable. **Don't** make the current item a link to itself.

### D2D notes

One control paints every segment; the collapse algorithm (`BreadcrumbCollapse`) is shared with the file dialog. Hit
testing, painting and keyboard focus all read the same slot geometry.
