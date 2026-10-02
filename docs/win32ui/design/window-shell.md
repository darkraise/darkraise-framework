# Window & shell - design spec

The window-and-shell category is the outermost frame of every Darkraise application: the window chrome and title bar
that replace the native caption, the tray presence that represents the app when no window is visible, and the status
bar strip that closes the window at the bottom. Shared rules: all chrome strips (title bar, status bar) sit on
`SurfaceHeader` and are separated from content by a single 1px `BorderSubtle` hairline — chrome never uses shadows,
gradients, or decoration, and it never scrolls. The accent appears in chrome only in three sanctioned places: the
window border (via the `WindowBorderIntensity` theme axis, which lerps `Border` toward `Primary`), the optional accent
title-bar tint, and focus rings on chrome-hosted controls. Everything interactive inside the chrome obeys the full
section-6 state matrix; window activation (active vs inactive) is an additional axis layered on top of it.

## Window

### Purpose & when to use

`Window` (`Controls/Window.cs`) is the host primitive of the framework: a top-level `ContainerControl` that owns a
native HWND, the retained-mode Direct2D render target, input routing, per-monitor DPI, and the root of one visual tree.
Everything else in this category decorates it — "Window chrome" is a `WindowChrome` object it applies, the title bar is
a `WindowTitleBar` it hosts, the caption buttons are `SystemCaptionButton`s it routes in the non-client area. Create a
`Window` for every top-level surface: the main shell, tool windows, detached document windows. Modal `WindowDialog` and
the file-dialog hosts are `Window` subclasses that opt out of application lifetime. Do NOT instantiate a `Window` for
in-tree surfaces (dialogs, popovers, drawers) — those live inside an existing window's tree.

### Anatomy

The window is plumbing plus one content child; its visible surface is the chrome (see Window chrome) over a
`SurfaceBase` client area.
- **Native HWND + render target**: the window owns its `Direct2DDrawingContext` and render-target manager and paints
  its whole tree; overlay/owned windows (menus, tooltips, `WindowDialog`) own separate render targets and must be
  reached by the theme-refresh walk on a theme change.
- **Input router**: hit-testing, focus, capture, and keyboard routing for the tree; `SetFocus(control)` moves focus
  programmatically (modal `Drawer`/`ModalDialog` call it on open).
- **DPI**: per-monitor-V2; the tree, layout, and input run in logical units and the window converts at its boundary
  (`DpiScale`, `ToLogical` / `ToPhysical`). Chrome, glyphs, and hairlines re-snap on a DPI change.
- **Native-child routing**: native child HWNDs (the EDIT inside a `TextBox`) register with the window so it can route
  `WM_CTLCOLOREDIT` / `WM_COMMAND` back to the owning control.
- **Shared caret blink**: one per-window timer blinks every focused `TextBox`'s caret in unison; only the blinking
  controls invalidate, not the whole window.
- **Content**: the single root control (an `AppShell`, a `DockPanel` scaffold, a page) filling the client area under
  the title-bar strip.

### Variants & sizes

- **Application window** (default): counts toward app lifetime under `ShutdownMode` (`OnLastWindowClose` default, or
  `OnMainWindowClose`); the first shown becomes `MainWindow`.
- **Owned / transient** (`WindowDialog` and file-dialog hosts): `ParticipatesInShutdown` is false, so closing one never
  exits the app; while a modal one is open it disables and dims its owner with the `ScrimOwnerDim` wash (§3.6, black
  at 100/255 ≈ 39%) over the blocked window, plus a backdrop blur (`Window.DisabledBackdropBlur`, default on; opt out
  for the flat dim only) — the same blur the dialog itself paints, pushed into the owner because the dialog's own
  Direct2D blur is same-window and cannot cross the HWND boundary.
- Chrome variants (Standard / Accent title bar / Tool / Borderless) live on `WindowChrome` — see Window chrome.

### States

Window activation is the axis layered on §6 (per the category intro); the frame's per-state recipe lives in Window
chrome.
| State | Recipe |
|---|---|
| Active | Full chrome + content; the tree renders live. |
| Inactive | Chrome mutes fill and foreground (Window chrome States); content is untouched. |
| Blocked (owner of an open modal) | Input-disabled via `EnableWindow`, dimmed by the `ScrimOwnerDim` wash and blurred (`DisabledBackdropBlur`, default on); no chrome interaction until the modal closes. |
| Disabled / busy / invalid / selected | n/a at the window level — busy and validation belong to content (`Spinner`/skeleton, field states). |

### Motion

Open, close, minimize, maximize, and snap are DWM's; the window must not fight them. Framework-owned motion is confined
to the chrome (activation crossfade 90ms, caption-button hover, borderless enter) — see Window chrome. Nothing at the
window level loops.

### Content & copy

The window's only text is its `Title`, which follows the Window chrome copy rules ("<document> — <app name>", unsaved
marker "• ", middle-truncate the document segment). All other copy belongs to the hosted content.

### Keyboard & accessibility

The window brokers the tree's keyboard contract: Tab order, focus-visible rings, Esc-dismiss routing, and
focus-never-lost all resolve through its input router (§10). System shortcuts (Alt+F4, Alt+Space, Win+arrow) reach the
OS via the non-client hit codes the chrome returns. Initial focus lands in the content, never on the chrome.

### D2D notes

One render target per window; owned/overlay windows each need their own and their own theme-refresh. A render target
also has to be resized whenever its HWND is, in both directions: Direct2D **presents** a surface whose pixel size
disagrees with its window scaled rather than clipping it, so a stale surface silently stretches or squashes everything
drawn into it. Resize from `WM_SIZE` (so external resizes are covered) via `D2DRenderTargetManager.ResizeAndRebind`,
which also rebinds the drawing context when the resize trips device loss. Activation
crossfades run through the `TransitionEngine` and must go idle when settled — no per-frame work while the window sits
still. Everything about the painted frame (hairlines, corners, shadow, caption fills) is in Window chrome's D2D notes.

## Window chrome

### Purpose & when to use

Window chrome is the frame of a top-level `Window`: body background, window border, DWM integration (Radius-axis
corner shape, outer shadow, snap layouts), the title-bar strip, and the three system caption buttons. In code it
maps to the sealed `WindowChrome` object (every color, geometry, and system-button style — each property nullable,
falling back to a theme-derived default — mutated then repainted via `Window.RefreshChrome`) plus the
`SystemCaptionButton` controls that draw min/max-restore/close; both are hosted and non-client-routed by the
`Window` primitive above. Use it for every top-level window — main shells, tool windows, and detached document
windows. Do NOT use a full window for transient in-app surfaces: modal confirmation belongs to
`ModalDialog`/`WindowDialog`, anchored transient UI to `Popover`, and edge-docked tasks to `Drawer`/`Sheet`.

### Anatomy

- **Body**: `SurfaceBase` fill covering the client area. Content padding is owned by the page (`ContainerPadding`),
  never by the chrome.
- **Window border**: the 1px DWM frame line, colored `WindowBorderColor` (the `Border`→`Primary` lerp controlled by
  the `WindowBorderIntensity` axis, default step 2 of 4). No painted inner border on DWM-framed windows.
- **Corners & shadow**: delegated to DWM — corner shape follows the theme's Radius axis, mapped through the same
  coarse four-shape DWM ladder popovers and menus use (Sharp = square, Subtle = small round, Rounded/Pill both = full
  round — DWM has no fifth, larger corner to give Pill its own curve), plus the system drop shadow. The chrome paints
  neither. Only the borderless variant (below) paints its own 1px `Border` outline, clamped `RadiusXl` corners, and a
  Raise 3 shadow.
- **Title-bar strip**: full-width, height 36px logical by default (between `Cell` and `CellLg`; matches Windows 11
  caption ergonomics), fill per state (see States), closed underneath by a 1px `BorderSubtle` hairline.
- **Caption buttons**: minimize, maximize/restore, close — each 46px wide (the Windows 11 native caption cell, fixed
  so Aero-snap flyouts and muscle memory keep working) × full strip height, square corners, zero gap between them,
  flush to the top-right. Glyphs are stroke-drawn, inscribed in a 10px box (platform caption-glyph size), 1px
  pixel-snapped stroke, colored `ForegroundMuted` at rest.
- **Resize band**: invisible hit-test band on all edges, platform-standard thickness (6px logical), reporting
  HT-edge codes so the OS drives resize.

### Variants & sizes

- **Standard** (default): DWM frame + custom title bar at 36px. Every main application window.
- **Accent title bar** (theme axis `AccentTitleBar`): active caption fill becomes `Primary` at 14% alpha over
  `SurfaceHeader` (the standard subtle recipe), and the bottom hairline lerps toward `Primary` with the border axis.
  Brand-forward apps only; text stays `Foreground` so contrast is untouched.
- **Tool window**: compact 32px (`Cell`) title bar, no maximize button, optional icon-less title. Inspectors,
  palettes, companion utilities.
- **Borderless host**: no DWM frame; painted 1px `Border`, `RadiusXl` corners, Raise 3 shadow. Reserved for
  dialog-style hosts and splash surfaces.

### States

| State | Recipe |
|---|---|
| Active (rest) | Caption fill `SurfaceHeader`; title `Foreground`; caption glyphs `ForegroundMuted`; border `WindowBorderColor`. |
| Inactive | Caption fill drops to `SurfaceBase`; title and glyphs drop to `ForegroundSubtle`; border drops to `BorderSubtle`; accent tint (if any) is removed. Muting the whole strip — not just text — is what makes the active window findable. |
| Hover (min/max) | Fill `Surface2` (one visible step above `SurfaceHeader`), glyph `Foreground`; 90ms in / 140ms out. |
| Hover (close) | Fill `Destructive` base, glyph `Destructive.Foreground` — the one place chrome uses a semantic solid. |
| Pressed | Min/max `Surface3`; close `Destructive.Pressed`; instant in, 90ms out. |
| Focus-visible | N/A — caption buttons are not in the Tab order; keyboard access is the Alt+Space system menu. |
| Selected / checked | N/A. The maximize button swaps glyph (maximize ⇄ restore); it is never rendered "checked". |
| Disabled | A hidden button collapses its cell (`ShowMinimize`/`ShowMaximize`/`ShowClose` false); a present-but-disabled button renders glyph at 45% opacity and ignores input. |
| Invalid / busy | N/A at chrome level — busy belongs to content (`Spinner`/skeleton), never to the frame. |

### Motion

Open, close, minimize, maximize, and snap animations are DWM's; the chrome must not fight them with its own
transitions. Framework-owned motion: activation/deactivation crossfades caption fill and foregrounds over 90ms
(micro); caption-button hover fades 90ms in / 140ms out; borderless hosts enter with the expressive pattern (fade +
scale 0.98→1, 240ms) since DWM does nothing for them. Nothing in the chrome loops.

### Content & copy

Window title format is "<document> — <app name>" (em dash, spaces), app name alone when there is no document. Names
keep their own casing — never restyle to caps or title case. Middle-truncate the document segment with an ellipsis
when space runs out; the app name is never truncated. An unsaved-changes marker is a leading "• " on the document
segment, not an appended "*".

### Keyboard & accessibility

Alt+F4 closes, Alt+Space opens the system menu, Win+arrow snaps — the chrome must report HTCAPTION / HTMINBUTTON /
HTMAXBUTTON / HTCLOSE so all OS shortcuts, snap layouts, and caption tooltips keep working. Double-click on the drag
region toggles maximize; drag on it moves the window. Title text keeps ≥ 4.5:1 against the caption fill in both
active and inactive states (`ForegroundSubtle` on `SurfaceBase` is the floor); caption glyphs ≥ 3:1. Never encode
window activation in color alone is waived here — activation is a system-wide convention — but the inactive
treatment must change fill *and* foreground so the cue survives accent presets.

### Do / Don't

- **Do** let DWM draw the frame shadow and the Radius-axis corner shape. **Don't** paint a shadow under a DWM-framed
  window — it double-shadows.
- **Do** keep the close button's hover fill `Destructive`. **Don't** give minimize/maximize semantic hover colors.
- **Do** collapse hidden caption buttons so the remaining ones stay flush right. **Don't** leave phantom gaps.
- **Do** use the borderless variant for dialog hosts. **Don't** build "custom chrome" by hiding the title bar and
  re-inventing drag/resize in content code.
- **Do** express brand via the accent title bar axis. **Don't** hard-code a solid `Primary` caption — it destroys the
  destructive-hover signal on close.

### D2D notes

Pixel-snap the caption hairline and the 1px window border at every DPI (a blurry 2px hairline reads as a bug). The
top-right close-button hover fill must be clipped to the DWM rounded corner (clip to rounded rect, radius clamped
before D2D). Caption fills are plain solid rects — free. The borderless variant's Raise 3 shadow is within the
elevation budget but must not animate blur radius (animate opacity only). Activation crossfades run through the
`TransitionEngine` and must go idle when settled — no per-frame work while the window sits still.

## WindowTitleBar content slots

### Purpose & when to use

`WindowTitleBar` is the composition surface inside the chrome strip: an icon slot, a title, a free-form content slot
between the title and the caption buttons, and the caption buttons themselves. Use the content slot for app-level,
always-visible chrome: a menu strip, a global search field, a document tab strip, or one or two global actions. Do
NOT put page-level or contextual commands here — those belong in a `ToolBar` below the chrome; per-document actions
belong in the page header.

### Anatomy

- **Icon slot**: 16px app icon (per §8), inset `SpacingMd` from the left edge, vertically centered. Optional; when
  absent, the title takes its inset.
- **Title**: Body (13px / 400), `Foreground`, baseline-centered, `SpacingSm` after the icon. Not a heading — weight
  600 in the title bar reads as shouting.
- **Content slot**: fills the gap between title and caption buttons. Alignment by content type: a menu strip sits
  left, `SpacingLg` after the title; a search field is centered in the window (not in the leftover gap) with a max
  width of `CellLg × 8` (320px) and the standard input recipe at `CellSm` height; global actions sit right, ending
  `SpacingSm` before the first caption button, as `CellSm` icon-buttons with 16px glyphs.
- **Drag region**: every pixel of the strip not covered by a hit-test-visible child reports HTCAPTION. Layout must
  preserve a contiguous grab area of at least 2 × `CellLg` (80px) at all window widths — content collapses (search
  shrinks, actions overflow into a menu) before the drag region does.
- **Slot heights**: children are vertically centered; no child may exceed strip height − 2 × `SpacingXs`, so a 4px
  breathing band always frames the content.

### Variants & sizes

- **Title-only** (default): icon + title + caption buttons. Most windows.
- **Menu title bar**: icon + menu strip (title hidden via `TitleVisible = false` or kept if space allows). Document
  and IDE-style apps.
- **Search title bar**: icon + title + centered search. Browser- and launcher-style shells; pair with the 36px or
  48px strip, never the compact one.
- **Tab title bar**: icon + document tab strip filling the slot; the active tab carries a static 2px `Primary`
  underline on its bottom edge, inset `SpacingXs` from each side, with a `Foreground`-600 label and no fill. Use the
  tall 48px strip (`CellLg` + `SpacingSm`) so tabs get full `Cell` height plus the hairline.

### States

The slot's hosted controls (menu, search, buttons, tabs) each implement their own §6 matrix on the `SurfaceHeader`
host — which means their hover fill is `Surface2` minimum, per the visible-step rule. Title-bar-specific overlays:

| State | Recipe |
|---|---|
| Rest | Per hosted control, on `SurfaceHeader`. |
| Window inactive | All slot content drops foregrounds one level (`Foreground`→`ForegroundMuted`, `ForegroundMuted`→`ForegroundSubtle`); hosted controls keep responding to hover, which also restores their active foreground locally. |
| Focus-visible | Hosted controls show the standard ring: 1px `BorderFocus` + 3px `Primary` halo at 25% alpha. The halo may extend into the drag region — never clip it to the strip. |
| Selected | Tab-strip variant only: active tab carries a static 2px `Primary` underline on its bottom edge, inset `SpacingXs` from each side, with a `Foreground`-600 label and no fill. |
| Disabled / invalid / busy | Per hosted control; the title bar itself has no such states. |

### Motion

Title text changes crossfade over 90ms (micro) — no sliding. When the active tab changes, its underline cross-fades:
the old tab's underline clears and the new tab's paints in over 90ms — nothing slides between tabs. Menus opening
from the strip use the pop pattern (180ms) anchored to the menu
item's bottom edge. Content-slot reflow on window resize is instant — layout is not animated.

### Content & copy

Menu roots are single sentence-case words ("File", "Edit", "View" — proper nouns keep their case). Search
placeholder names the scope: "Search projects", not "Search…". Global action icon-buttons always carry a tooltip
(one line, sentence case, ≤ 40 chars, e.g. "Check for updates"). The title follows the Window chrome copy rules; no
other text in the strip exceeds one line, ever.

### Keyboard & accessibility

Slot content joins the Tab order first in the window (icon-buttons and search before page content); caption buttons
stay out of it. Alt (or F10) focuses the menu strip's first root; arrows move between roots; Esc returns focus to
where it was. A drag anywhere on non-interactive strip surface must move the window even when the strip is crowded —
this is why the 80px minimum drag region is a hard rule. Slot text and glyphs keep ≥ 4.5:1 / 3:1 against
`SurfaceHeader` (and against the accent-tinted fill when the accent title bar is on — verify at every accent
preset).

### Do / Don't

- **Do** center a title-bar search in the window. **Don't** let it float in the leftover gap, where it drifts as the
  window resizes.
- **Do** collapse content before the drag region at narrow widths. **Don't** ship a title bar the user can't grab.
- **Do** keep global actions to one or two icon-buttons with tooltips. **Don't** dock a full toolbar in the strip —
  use `ToolBar` below the hairline.
- **Do** hide the title when a menu or tab strip needs the room. **Don't** end-truncate menus or tabs to keep a
  redundant title.
- **Do** give hosted controls `Surface2`+ hover fills. **Don't** use `Surface1` on the header surface — it reads as
  no feedback.

### D2D notes

The strip is one solid fill plus one pixel-snapped hairline — keep it that cheap. Hosted controls must be
hit-test-visible to receive input (the hit test resolves the deepest hit-visible control; anything display-only in
the strip needs `IsHitTestVisible = false` so it stays draggable). Focus halos drawn outside a control's bounds
require the strip not to clip children (`ClipChildren` off for the halo band). Text uses a single measurement API
per control (§11) — mixing bold-by-weight and bold-by-style clips tab labels.

## ThemeSwitcher

### Purpose & when to use

`ThemeSwitcher` (`Controls/ThemeSwitcher.cs`) is the compact chrome affordance for changing the app's appearance: a
palette icon-button, sized for a title bar or app-bar trailing slot, that opens a `Popover` holding the full
`ThemeSettings` form. Use it as the always-reachable "appearance" control in the window chrome or page header. Do NOT
build a bespoke theme menu — the switcher already wires every axis — and do NOT use it as the settings surface itself
when a whole page is warranted (embed `ThemeSettings` directly there instead).

### Anatomy

- **Trigger**: a `Cell` (32×32) icon-button hosting an 18px `Palette` glyph, `RadiusMd`, on the chrome surface. The
  glyph is a hit-test-transparent child so click/hover resolve to the button (the NavRow pattern).
- **Popover**: anchored `BottomEnd` of the trigger, zero content padding, bounded (max 480×560) so it auto-sizes to the
  form without running off-screen; dismisses on a second trigger click.
- **Body**: a `ThemeSettings` panel at `Lg` width — the reusable axis form (below), exposed via the `Settings` property
  so a host can hide axes before the popover first opens.

### Variants & sizes

One form: the icon trigger + the `ThemeSettings` popover. The trigger is `Cell` (32×32); the popover sizes to the
hosted `ThemeSettings` (`Lg`, capped 480×560). Swap the icon or reconfigure the form via the `Settings` property rather
than adding trigger variants.

### States

The trigger implements §6 as an icon-button on the chrome surface:
| State | Recipe |
|---|---|
| Rest | Transparent (the hover fill held at α 0 so the fade animates alpha only), 18px `Palette` glyph in the resolved foreground. |
| Hover | `Surface3` fill (a visible step above a `Surface2` caption when hosted in a title bar), `RadiusMd`; 90ms in / 140ms out. |
| Pressed / open | Holds the `Surface3` fill while the popover shows. |
| Focus-visible | §6 ring on the 32px button. |
| Disabled | 45%, no popover. |

### Motion

The popover uses the Pop pattern (fade + scale from the `BottomEnd` anchor, 180ms) per §7; the trigger's hover is the
standard alpha fade. Nothing loops.

### Content & copy

Icon-only, so it carries a tooltip naming the result ("Appearance" / "Theme settings"), sentence case per §8/§9. The
form's own copy is `ThemeSettings`'s.

### Keyboard & accessibility

A single tab stop; Enter/Space opens the popover, which traps arrows and returns focus to the trigger on Esc/close
(§10). The `Palette` glyph at the resolved foreground on the chrome surface holds ≥ 3:1.

### Do / Don't

- **Do** dock the switcher in the title bar or app-bar trailing slot. **Don't** scatter theme toggles across the app —
  keep one entry point.
- **Do** reuse the exposed `Settings` panel to hide axes an app doesn't expose. **Don't** fork the axis wiring.
- **Do** embed `ThemeSettings` directly on a settings page when a page is right. **Don't** cram a whole settings page
  into the popover.

### D2D notes

The trigger is one rounded-rect hover fill + one cached `Palette` path — free-tier. The popover is a `SurfaceOverlay`
Raise 2 surface owning its own render target and theme-refresh (overlay windows do not inherit the main tree's
repaints); the hosted `ThemeSettings` is disposed with the switcher so its `ThemeManager.TokensChanged` subscription is
released, not pinned for the app lifetime.

## ThemeSettings

### Purpose & when to use

`ThemeSettings` (`Controls/ThemeSettings.cs`, builder `Builder/ThemeSettingsBuilder.cs`) is the reusable appearance
form: one labelled row per theme axis, wired straight to `ThemeManager`, that a host drops into a `Popover` (the
`ThemeSwitcher`), a `ModalDialog`, or directly onto a settings page. Use it whenever the user should control the theme;
its rows stay in sync with the live tokens (it resubscribes to `ThemeManager.TokensChanged`, so two instances never
drift). Do NOT reimplement axis wiring by hand, and do NOT scatter individual axis controls across a page — this form is
the one place they belong.

### Anatomy

A `SurfaceRaised`, 1px `Border`, `RadiusMd` panel, `ContainerPadding` (16) inset, rows at `SpacingMd` (12). Each row is
a fixed-width (110px) `ForegroundMuted` Small/12 label plus its control:
- **Mode** — a `SegmentedControl`: Light (`Sun`) / Dark (`Moon`) / System (`Monitor`).
- **Background** — a `SegmentedControl`: Solid (`Square`) / Gradient (`Blend`).
- **Accent color** — a wrapping grid of 24px circular swatches (each accent preset's base color; the active swatch
  carries a 2px `Foreground` ring, the §3.4 solid-selection idiom).
- **Radius** and **Density** — a discrete axis on either a value-labelled `Slider` or a `SegmentedControl`
  (`DiscreteEditor`).
- **Window group** (when those axes are visible) — a `Divider` + "Window" heading, then Border intensity (1–4 `Slider`)
  and an Accent title bar `ToggleSwitch`.
Below ~380px the rows stack (label above a full-width control) so the segmented groups keep their labels.

### Variants & sizes

- **Size** (`ThemeSettingsSize`): `Sm` 280px · `Md` 340px (default) · `Lg` 420px — a semantic width preset (set `Width`
  directly only for a custom pixel width).
- **Visible axes** (`VisibleAxes`, a `ThemeAxis` flag set, default `All`): `HideAxis` / `ShowAxis` trim the form (e.g.
  hide the Window axes in a popover).
- **Discrete editor** (`AxisEditor`): `Slider` (default) or `Segmented` for Density/Radius — global via `DiscreteEditor`
  or per-axis via `SetAxisEditor`.
- **Segmented variant** (`SegmentedVariant`, default `Outlined`): the visual variant of every segmented control in the
  form.
- The fluent `ThemeSettingsBuilder` exposes all of these (`VisibleAxes`, `Size`, `HideAxis`/`ShowAxis`, `DiscreteEditor`
  global and per-axis, `SegmentedVariant`).

### States

The panel is a container; each hosted row-control carries its own §6 matrix (segmented chip, slider thumb, swatch
selection, toggle). The form has no pointer state of its own.
| State | Recipe |
|---|---|
| Rest | `SurfaceRaised` panel; rows reflect the live `ThemeManager` values. |
| Value change | The edited control writes through to `ThemeManager`; every other `ThemeSettings` resyncs on `TokensChanged` (echo-suppressed so a programmatic resync never writes back). |
| Disabled / busy / invalid / focus / selected | n/a at the panel; the row-controls own them. |

### Motion

None of its own; a theme change restyles the whole app instantly (the panel re-resolves its own radius/tokens on
`TokensChanged`). Hosted controls animate per their specs (segmented chip, slider, toggle).

### Content & copy

Axis labels are sentence-case nouns ("Mode", "Background", "Accent color", "Radius", "Density", "Border intensity",
"Accent title bar"). The "Window" heading groups the window axes. No help text — the control names are the copy.

### Keyboard & accessibility

Rows are ordinary tab stops in declaration order; each control (segmented, slider, swatch grid, toggle) brings its own
keyboard map. Swatch selection is never color-alone — the active swatch adds the 2px ring (§10). Labels at
`ForegroundMuted` on `SurfaceRaised` hold ≥ 4.5:1.

### Do / Don't

- **Do** host one `ThemeSettings` in a `ThemeSwitcher` popover, a dialog, or a settings page. **Don't** hand-wire axis
  controls to `ThemeManager` yourself.
- **Do** `HideAxis` the axes an app doesn't expose (e.g. the Window axes in a compact popover). **Don't** ship a form
  with axes the app ignores.
- **Do** pick `Segmented` editors for a short tappable feel and `Slider` for fine control. **Don't** mix editors
  arbitrarily within one form.
- **Do** let the form resync on `TokensChanged`. **Don't** cache axis values in the host — the form is the UI source of
  truth.

### D2D notes

A `SurfaceRaised` rounded-rect panel + rows of standard controls — free-tier. It must unsubscribe from
`ThemeManager.TokensChanged` on dispose (a long-lived popover form otherwise pins itself for the app lifetime). The
accent swatches are filled ellipses (hover = a lightness-shifted fill, active = a 2px `Foreground` ring) — cheap, no
per-frame work.

## TrayIcon

### Purpose & when to use

`TrayIcon` is the app's presence in the Windows notification area: a 16px shell icon with a tooltip, a right-click
context menu, and balloon/toast notifications. Use it for apps that keep working while no window is shown —
background sync, monitors, hotkey agents — and as the "minimize to tray" landing spot. Do NOT use it for in-app
feedback: transient in-window messages are `Toast`, persistent ones are `Banner`/`Alert`, and anything requiring a
decision is a dialog. An app whose windows are always open does not need a tray icon.

### Anatomy

- **Icon**: rendered by the shell at 16px logical (scaled per DPI). Author it as a vector `AppIcon` (an `IconKind`
  glyph or path) so the pipeline can rasterize crisp 16/20/24px frames. Design it as a solid, simple silhouette that
  reads at 16px in both light and dark taskbars — one shape, no interior detail finer than a 2px stroke.
- **State overlay** (optional): a single 6–8px dot badge in the icon's bottom-right quadrant using a semantic color
  (`Destructive` for attention, `Success` for connected) — baked into the rasterized frame, one dot maximum.
- **Tooltip**: shell-rendered; text only.
- **Context menu**: a framework `ContextMenu` opened at the cursor on right-click — `SurfaceOverlay` body, 1px
  `Border`, `RadiusLg`, Raise 2 shadow, `RadiusSm` items at `Cell` height with 16px glyphs, exactly as the menu spec
  defines. First (default) item in Emphasis weight (600); it is what double-click triggers.
- **Notification**: shell balloon/toast with title, body, and a semantic glyph (`Info` / `Warning` / `Error`) or the
  app icon. Visuals are the shell's, not ours.

### Variants & sizes

- **Passive** (default): icon + tooltip + menu. Utilities and agents.
- **Status-bearing**: icon swaps or gains the dot badge as state changes (syncing, error, paused). The tooltip must
  restate the status in words — the dot alone is color-coded meaning, which §10 forbids.
- **Notifier**: adds balloon notifications for completed background work. Reserve balloons for events the user asked
  to be told about; everything else stays in the tooltip.

### States

The icon itself is shell-property, so §6 applies to what we own:

| State | Recipe |
|---|---|
| Rest | Shell-rendered icon; no framework painting. |
| Hover | Shell shows the tooltip; no custom hover art. |
| Pressed / clicked | Left-click restores or focuses the main window; double-click runs the menu's default item; right-click opens the menu. No pressed visual of our own. |
| Focus-visible | Shell-owned (Win+B keyboard focus draws the system rect). |
| Selected / checked | Menu items may be checked per the ContextMenu spec (`Primary` check glyph); the icon itself is never "selected". |
| Disabled | Never show a disabled tray icon — hide it (`Visible = false`) instead; a dead icon erodes trust in the live one. |
| Invalid / error | Dot badge in `Destructive` + tooltip stating the problem + (if actionable) one balloon. |
| Busy | Swap to a static "working" glyph variant. No animated tray icons — the tray is not a progress surface. |

### Motion

None on the icon — icon swaps are instant, and looping tray animation is banned (§1.4). The context menu uses the
pop pattern: fade + scale 0.98→1 from the cursor anchor, 180ms ease-out, exit at ~60%. Balloon timing and animation
belong to the shell; do not layer framework motion on top.

### Content & copy

Tooltip: "<app name> — <one status line>", sentence case for the status, aim ≤ 64 characters (the shell hard-caps at
127), e.g. "Darkraise sync — 3 of 38 files uploading". Balloon title states the outcome in ≤ 48 characters ("Sync
complete"); the body is one or two sentences, ≤ 200 characters, ending with what clicking does ("38 files updated.
Click to review changes."). Menu items follow menu voice: verb-first sentence case, ellipsis only when a dialog
follows ("Open dashboard", "Pause syncing", "Settings…", "Exit"). "Exit" is always last, after a separator.

### Keyboard & accessibility

The shell provides keyboard access: Win+B focuses the tray, arrows reach the icon, Enter acts as left-click,
Shift+F10 opens the context menu. Inside the menu the standard rules apply: arrows move, Enter activates, Esc
closes and returns focus to the tray. Every state the badge color encodes must also be readable in the tooltip text.
Left-click, double-click, and the menu's default item must agree — three entry points, one behavior.

### Do / Don't

- **Do** hide the icon when the app has nothing running in the background. **Don't** squat in the tray for brand
  presence.
- **Do** re-add the icon on the shell's TaskbarCreated broadcast (Explorer restarts). **Don't** assume it survives —
  a vanished icon strands a windowless app.
- **Do** make double-click run the menu's bold default item. **Don't** give single- and double-click unrelated
  actions.
- **Do** cap the menu at ~7 items plus "Exit". **Don't** mirror the app's whole menu bar into the tray.
- **Do** state badge meaning in the tooltip. **Don't** rely on the dot's color alone.

### D2D notes

The icon, tooltip, and balloon are shell-rendered — zero D2D cost; our only rasterization is the vector→HICON frames,
regenerated on DPI change so the 16px frame is authored, not downscaled. The context menu is a framework overlay
HWND: it needs its own Direct2D render target and must be included in theme-refresh traversal (overlay windows do
not inherit repaints from the main tree). Callbacks arrive via the hidden top-level window on the UI thread — menu
opening must not block it.

## StatusBar pattern

### Purpose & when to use

The status bar is the persistent strip at the bottom edge of a main window: ambient, glanceable state — current
message, cursor position, connection, zoom, background progress. It is a composition pattern (a docked bar built
from existing controls), not a new widget. Use it in document- and tool-style main windows. Do NOT use it for
actions (that is `ToolBar`), for messages that need acknowledgment (`Banner`, `Alert`, or a dialog), or for
transient success feedback (`Toast`). Secondary and dialog windows get no status bar.

### Anatomy

- **Bar**: content-width, docked bottom; height `CellSm` (24px); fill `SurfaceHeader`; a 1px `BorderSubtle` hairline
  across the top edge; horizontal padding `SpacingSm`. The bar mirrors the title bar — same surface, same hairline —
  closing the window's frame visually. Content-width, not window-width: in `AppShell` the `Sidebar` docks left before
  the status bar docks bottom, so `DockLayout` carves the rail out first and the strip spans only what remains — it
  starts to the right of the rail. This is an explicit ruling, not a layout accident.
- **Zones**: leading (flexible — the status message, end-truncated), center (optional, flexible — contextual info),
  trailing (a row of fixed intrinsic-width cells, right-aligned). Zones are separated by at least `SpacingLg`;
  trailing cells sit `SpacingSm` apart with optional 1px `BorderSubtle` dividers inset `SpacingXs` from top and
  bottom.
- **Cells**: full bar height, horizontal padding `SpacingSm`, `RadiusSm` on hover fill; text Small (12px / 400) in
  `ForegroundMuted`; glyphs 16px, `SpacingXs` before their text. Numeric cells (line/column, zoom) use Cascadia Mono
  so widths do not jitter. The framework cell is `StatusBarItem`: glyph 14px, `Activated` makes it interactive.
- **Inline progress**: one trailing cell of fixed 120px width holding a mini determinate bar (4px track,
  `SurfaceSunken` track / `Primary` fill, full-radius caps) plus a Small label.
- **Resize grip**: on resizable windows, the bottom-right corner cell doubles as the HTBOTTOMRIGHT grip; no drawn
  grip texture — the corner is invisible but grabbable.

### Variants & sizes

- **Read-only** (default): message + indicator cells, nothing clickable. Most apps.
- **Interactive**: selected cells are flat buttons opening pickers or popovers (encoding, branch, zoom). Only cells
  with an action get interactivity — mixing inert and clickable cells is fine, styling them identically at rest is
  the point.
- **Progress-bearing**: adds the inline progress cell while background work runs; the cell appears and disappears
  with the work. There is exactly one status bar height — never a double-decker bar.
- **Accent tone** (`StatusBar.Tone = Accent`): the whole band takes `Primary.Base` with `Primary.Foreground`
  content and no top hairline. It is a workspace-state signal, not decoration: the modder shows it while a
  folder is open and drops back to the neutral header surface with none, as VS Code does. Cells on the band are
  square segments; hover and pressed overlay the band's own text colour (`Primary.Foreground` at 14% / 24%).
  Items resolve these colours from the bar, so content swapped in outside `Leading`/`AddCell` calls
  `StatusBar.RefreshItemStyles()`.

### States

| State | Recipe |
|---|---|
| Rest | Cell text `ForegroundMuted` on the bar fill; interactive and inert cells look identical. |
| Hover (interactive cells only) | Fill `Surface2` (visible step above `SurfaceHeader`), text `Foreground`; 90ms in / 140ms out. Inert cells show nothing. |
| Pressed | `Surface3`, instant in, 90ms out. |
| Prominent | The segment the bar leads with (the modder's game item): resting fill `Surface2` on the neutral band, `Primary.Pressed` on the accent band, text `Foreground` / `Primary.Foreground`. |
| Emphasis | `StatusBarItem.Emphasis` Warning/Error: the whole cell fills with that set's `Base` (`Hover`/`Pressed` on interaction) and its `Foreground` text, glyph + text as always. |
| Focus-visible | 1px `BorderFocus` + 3px `Primary` halo at 25% alpha around the cell; the bar must not clip the halo. |
| Selected / checked | Toggle cells (e.g. "Insert/Overwrite"): active state = `Primary` 14% `SelectionFill` + `Foreground` text. No current-item marker — the bar is not navigation. |
| Disabled | Cell content at 45% opacity, no hover; use only for temporarily unavailable pickers. |
| Invalid / attention | The leading message may carry a semantic pair: 16px `Destructive`/`Warning` glyph + text in the same semantic color — icon plus text, never color alone. Errors demanding action escalate out of the bar. |
| Busy | The inline progress cell (determinate preferred; indeterminate uses the single sweeping segment). The message zone may narrate: "Indexing 3,204 files…". |

### Motion

Message text changes crossfade 90ms (micro) — the bar never slides or grows. The progress cell fades in/out over
90ms when work starts/ends; the determinate bar animates width changes over 240ms (progress pattern). Ephemeral
messages ("Saved") hold ~5s, then fade back to the resting message over 140ms. No marquee, no ticker — text that
does not fit is truncated, not scrolled.

### Content & copy

Messages are sentence case, one line, no terminal period: "Ready", "Saved 2 minutes ago", "Connecting to build
server…" (ellipsis only for genuinely ongoing work). Indicator cells are terse values, not labeled prose: "Ln 42,
Col 8", "UTF-8", "120%", "main". The resting/empty state is "Ready" — never a blank leading zone, which reads as a
hang. Counts use real numerals with separators ("3,204 files"). Interactive cells that open a picker get a tooltip
naming the action: "Change file encoding".

### Keyboard & accessibility

Interactive cells are Tab stops, placed after the main content in window Tab order (the bar is periphery, not
destination); Enter/Space activates; a popover opened from a cell returns focus to it on Esc. `ForegroundMuted` on
`SurfaceHeader` meets the 4.5:1 body-text floor — never drop resting cell text to `ForegroundSubtle`, which fails
against the header surface. Semantic messages always pair glyph + text. The bar must never be the only place a
critical error appears.

### Do / Don't

- **Do** keep the bar `CellSm` tall, always. **Don't** grow it for long messages — truncate and expose the full text
  via tooltip.
- **Do** right-align fixed indicator cells and let the message flex. **Don't** center-float cells in leftover space.
- **Do** show determinate progress inline for background work. **Don't** park a spinner in the bar for ambiguous
  "something is happening".
- **Do** style inert and interactive cells identically at rest. **Don't** underline or accent-tint cells to advertise
  clickability — hover and tooltip carry that.
- **Do** escalate blocking errors to a `Banner` or dialog. **Don't** bury "Build failed" in 12px muted text.
- **Do** let the bar start to the right of a docked `Sidebar`. **Don't** shorten the sidebar so the bar can run the
  full window width — the rail's full height is the shell's established geometry.

### D2D notes

One solid fill, one pixel-snapped top hairline, solid cell hover rects — the whole bar is in the "free" tier. The
determinate progress fill is a rounded rect with radius clamped to half its 4px height; indeterminate's sweeping
segment runs through the `FrameScheduler` and must stop the moment work ends (a status bar animating at idle fails
the continuous-effects budget). Mono-font numeric cells avoid per-frame re-layout from width jitter; keep one text
measurement API per cell. The focus halo needs the bar's clip disabled at its edge cells so the ring can extend
above the hairline.
