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
- **Section label**: Caption 11px, weight 600, `ForegroundSubtle`, sentence case; padding `SpacingMd` left,
  `SpacingLg` top before each section after the first, `SpacingXs` bottom. Collapsed mode replaces the label with a
  1px `BorderSubtle` divider spanning the icon column width, centered.
- **Item row**: height `Cell` (32), corner radius `RadiusMd`, horizontal padding `SpacingMd`, 2px vertical gap
  between rows (rows are full-height hit targets, so the 4px adjacent-target rule is satisfied by the row bounds).
  Contents: 20px icon, `SpacingSm` (8) gap, label Small 12px `Foreground`, optional badge right-aligned.
- **Badge**: count or dot, `RadiusSm` pill, Caption 11px; semantic `ColorSet` subtle fill + subtle foreground.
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
The horizontal menubar: an application's full command surface in the window chrome ("File Edit View Help"). Use it
for document-style or pro apps whose command count outgrows toolbars. NOT for navigation between app sections (that
is TabControl or Sidebar), NOT for a single button's commands (DropdownMenu).

### Anatomy
- Bar: `SurfaceHeader` strip, `Cell` (32px) tall, full window width, 1px `BorderSubtle` bottom hairline. Bar content
  left-aligned starting at `SpacingSm` from the window edge.
- Top-level item: Body (13px) `Foreground` label, `SpacingMd` horizontal padding, fills bar height; no icons and no
  chevrons at the top level.
- Hover fill on the bar: `Surface2` (one visible step above `SurfaceHeader`), square to the bar's edges.
- Open item: `SelectionFill` (`Primary.Base` at 14% alpha, source-over `SurfaceHeader`) + `Foreground` text; the item
  reads as "current" while its dropdown is open. Never a solid accent block: a menubar is chrome, not a CTA.
- Dropdowns: exactly the DropdownMenu panel and rows, placed `BottomStart` of the open item, gap 0 so the panel sits
  flush under the bar's hairline.

### Variants & sizes
- **Standard menubar** (default), the only variant. Depth ≤ 2 submenu levels below a top-level dropdown.
- Right-aligned auxiliary items (e.g. "Help") are permitted as a trailing group but stay in the same tab sequence.
- One height (`Cell`). Overflow: a menubar never wraps; if the window is too narrow, trailing items collapse into a
  final "…" item whose dropdown lists them.

### States
| State | Recipe |
| --- | --- |
| Rest | `Foreground` label on `SurfaceHeader`. |
| Hover | `Surface2` fill, 90ms in / 140ms out. |
| Pressed | `Surface3` fill, instant in / 90ms out (visible for the click that opens the dropdown). |
| Focus-visible | After Alt/F10 entry, the focused top-level item shows the §6 ring (1px `BorderFocus` + 3px 25% halo) *inside* the bar bounds; once a dropdown opens, the roving pill inside the dropdown takes over. |
| Open (selected) | `Primary` 14% fill + `Foreground` text for the whole open duration. |
| Disabled item | 45% opacity, skipped by arrow navigation. |
| Invalid / busy | Not applicable to the bar. |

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
- Left/Right move across top-level items — and when a dropdown is open, they close it and open the neighbor's.
  Down (or Enter) opens the focused item's dropdown highlighting its first row; inside, DropdownMenu's key map
  applies; Esc closes the dropdown first, then a second Esc exits the bar.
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
`Sidebar`), for exclusive value selection inside a form (use `SegmentedControl`, which uses a solid fill chip, not a
tab underline), or for progressive disclosure of one region (use `Accordion`/`Collapsible`).

### Anatomy

- **Strip (top, default)**: height 40px = `Cell` tab rows + `SpacingXs` top and bottom breathing room; sits on the
  page surface with a 1px `BorderSubtle` baseline hairline along its bottom edge, full width. Tabs left-aligned,
  gap `SpacingXs` (4).
- **Tab**: height `Cell` (32), horizontal padding `SpacingMd` (12), corner radius `RadiusSm` on the hover fill only —
  the tab itself has no border at rest. Contents: optional 16px leading icon, `SpacingSm` (8) gap, label Small 12px,
  optional count badge, optional close button.
- **Active marker**: a static 2px `Primary` underline along the active tab's bottom edge, inset `SpacingXs` from each
  side, overlaying the baseline hairline — the §2 current-item marker for top tab strips; it cross-fades in and out,
  it does not travel between tabs.
- **Close button**: 12px x glyph in a 16px visual square (`RadiusSm` hover fill), 24×24 hit target, placed 6px after
  the label.
- **Overflow button**: `CellSm` (24) square icon button with a 16px chevron-down glyph, pinned at the strip's right
  end, separated by a 1px `BorderSubtle` vertical hairline with `SpacingSm` margin.
- **Left-docked strip**: width fits the longest tab, clamped to 240px max; rows are `Cell` (32) tall, full-width,
  text left-aligned, `RadiusMd` hover fill; the active row carries the rectangular-nav marker — a 1px `Primary`
  border + `Primary` 14% `SelectionFill` — and the strip's right edge carries the 1px `BorderSubtle` hairline.

### Variants & sizes

- **Underline (default)**: transparent strip + baseline + 2px `Primary` underline, as above. The standard for
  settings and detail views.
- **Sunken**: the strip is a `SurfaceSunken` well (`RadiusMd`, 1px `Border`), inner padding `SpacingXs`; the active
  tab raises to `SurfaceRaised` with a 1px `Border` and `RadiusSm`, and still shows the bottom 2px `Primary`
  underline. Use for
  document/terminal working sets where tabs are closable and the well signals "container of things you opened".
- **Left-docked**: vertical variant per the anatomy above; for 6+ long-labeled categories (settings pages).
- One size only (`Cell` rows). Density is not achieved by shrinking tabs.

### States

| State | Recipe |
|---|---|
| Rest (inactive) | Label `ForegroundMuted` weight 400, icon `ForegroundMuted`, no fill. |
| Hover | `Surface1` fill (`Surface2` inside the Sunken well), label lifts to `Foreground`; 90ms in / 140ms out. |
| Pressed | One further step (`Surface2`, or `Surface3` in the well), 0ms in / 90ms out. |
| Focus-visible | 1px `BorderFocus` + 3px `Primary` 25% halo around the tab; keyboard only. |
| Selected (active) | Label `Foreground` weight 600, icon `Foreground`, active marker present; Sunken adds the raised fill. Top tabs carry the 2px `Primary` underline alone with no fill — the underline is the whole marker; the left-docked variant, being a nav list, adds the 1px `Primary` border + `Primary` 14% `SelectionFill` like a sidebar item. |
| Disabled | Tab at 45% opacity, skipped by arrow navigation, no tooltip pretending it works. |
| Invalid | Validation-carrying tabs (e.g. a form section with errors) show a 6px `Destructive` dot after the label — never a red tab label alone. |
| Busy | A loading tab swaps its leading icon for a 16px `Spinner`; label stays; activation is allowed. |

### Motion

- Activation: the underline does not slide between tabs — it clears on the old tab and paints in on the new over a
  90ms micro-fade, together with the label weight/color change. Content swaps with a 90ms crossfade — no sliding
  pages in 1.0.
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
- Left/Right (Up/Down when left-docked) move focus between tabs; activation follows focus after a 150ms settle
  (automatic activation) except in the Sunken/closable variant, where Enter/Space activates (manual — documents may
  be expensive to load). Home/End jump to first/last. Ctrl+Tab / Ctrl+Shift+Tab cycle; Delete or Ctrl+W closes a
  closable tab; Esc inside the overflow menu returns focus to the overflow button.
- Closing the focused tab moves focus to its neighbor — focus is never dropped.
- Active state pairs the 2px `Primary` underline (a 1px `Primary` border on left-docked rows) + weight 600; inactive
  `ForegroundMuted` must hold ≥4.5:1 on its strip surface.

### Do / Don't

- **Do** keep one row of tabs and overflow the rest. **Don't** wrap tabs to a second row.
- **Do** put the close affordance on hover and on the active tab. **Don't** render 12 close buttons at rest.
- **Do** use the left-docked variant when labels are long. **Don't** truncate every top tab to make them fit.
- **Do** confirm before closing a tab with unsaved changes (dialog: "Close without saving?"). **Don't** close silently.
- **Do** keep tab order stable. **Don't** re-sort tabs on activation (no MRU reordering of the visible strip).

### D2D notes

- The underline cross-fades between tabs rather than sliding: fade the old tab's 2px `Primary` underline out and the
  new tab's in over 90ms, each pixel-snapped; there is no x/width interpolation.
- Baseline hairline and underline overlap: draw the baseline first, the 2px `Primary` underline second, both
  pixel-snapped, so no seam shows.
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
not a sentence — fragments joined by " · ". Search placeholder: "Search" or "Search projects…" (ellipsis allowed: it
opens an overlay requiring input). Action tooltips: verb-first ("Create project", "Filter results"). Avatar tooltip:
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

- **Default**: bordered prev/next, ghost page cells, subtle-fill current page. For table footers and search results.
- **Outlined**: 1px `Border` on every cell, current page swaps to a 1px `Primary` border + `Primary` text. For dense
  data pages where the row needs firmer structure against busy content.
- **Compact**: prev/next buttons flanking a static label "3 of 24" (Small 12px, `ForegroundMuted`, current page
  number in `Foreground` 600), no page cells, no ellipsis. For card footers, toolbars, and widths under ~320px.
- **Small size**: `CellSm` (24) cells with Caption 11px labels for embedding inside dense grids; gap stays
  `SpacingXs` (the minimum target separation).

### States

| State | Recipe |
|---|---|
| Rest (page cell) | Transparent, label `ForegroundMuted`. |
| Hover | `Surface1` fill on base surfaces (step up per host), label `Foreground`; 90ms in / 140ms out. Prev/next: `BorderHover` plus the same fill step. |
| Pressed | `Surface2` (0ms in / 90ms out). |
| Focus-visible | 1px `BorderFocus` + 3px `Primary` 25% halo on the focused cell; keyboard only. |
| Selected (current page) | `Primary` 14% `SelectionFill` + label `Foreground` weight 600 — the `SelectionFill` recipe (§3.4), not a solid accent block; the Outlined variant expresses it as a 1px `Primary` border + `Primary` 600 text instead. The current cell stays interactive-looking but re-clicking is a no-op. |
| Disabled | Prev at page 1 and next at the last page render at 45% opacity with `BorderSubtle`, no hover, and are skipped by arrow navigation. The whole control disabled: everything 45%, no response. |
| Invalid | N/A. |
| Busy | While a page loads, the row stays enabled-looking but ignores input; the host view shows the loading state (skeleton rows) — pagination itself shows no spinner. |

### Motion

Hover/press fades only. Page changes re-window the numbers instantly — no sliding number reels; the only animated
element is each cell's own fill fade. The current-page fill fades in over 90ms on the newly selected cell.

### Content & copy

Numbers only in cells — never "Page 3". Prev/next are icon-only and carry tooltips "Previous page" / "Next page"
(first/last: "First page" / "Last page"). Compact label format: "{current} of {total}", sentence case, no "page"
prefix when space is tight; with room, "Page 3 of 24" is acceptable in surrounding copy but not inside the control.
Zero or one page: hide the control entirely — never render a lone disabled "1".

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
- **Do** switch to Compact below ~320px of available width. **Don't** wrap cells to a second line.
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
