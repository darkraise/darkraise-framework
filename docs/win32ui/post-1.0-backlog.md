# Post-1.0 backlog

Named, dispositioned work that survives the 1.0 roadmap close (2026-07-17). Each entry carries its
origin so the context is recoverable; none of these block 1.0. Items that overlap the GUI
verification harness cross-link its backlog: `samples/Darkraise.Win32UIGuiVerify/README.md`
("Planned check backlog").

## DataGrid keyboard — D-7 residue (six items)

Origin: Task 8.4's named deferral list (the D-7 rider landed Ctrl+Up header-sort access,
PageUp/PageDown, and Ctrl+A; these six data.md keyboard-contract items remain).

1. **Plain Home/End = first/last row** (data.md:82) — shipped Home/End move to the first/last
   *column* and only the Ctrl variants move rows; the spec maps the plain keys to rows.
2. **Space toggles the checkbox column from any column** — shipped Space only toggles when the
   focused cell *is* the selection column; the spec toggles the current row's checkbox regardless.
3. **Enter commits and moves down / Tab commits and moves right** — in-edit commit currently ends
   the edit without the spec'd focus advance.
4. **WantsTabKey single-stop** — data.md:81 makes the grid one Tab stop; shipped Tab walks to the
   next editable cell inside the grid instead of leaving it.
5. **Header select-all cell keyboard access** — the header-focus mode has no way to reach/activate
   the selection column's select-all header cell.
6. **Enter routing into hosted HeaderContent** — header-focus Enter cycles sort but cannot activate
   a hosted custom header control.

## Framework internals

- **Tick-registration helper** — 21 near-identical register/unregister call sites across the
  IFrameTickable controls; the *state* was centralized on `Control.TickScheduler` by 5301b1c, but
  the guard-register-unregister pattern is still copied per control. Origin: 8.7 docket
  (DEFER-TICK-REGISTRATION-HELPER).
- **CodeDisplay Palette per-paint allocation** — the syntax palette is rebuilt per access on the
  paint path instead of being cached against the theme generation. Origin: 8.2b review, Minor #2
  (pre-existing, ruled out of that task's scope).

## Showcase apps track (2026-07-18)

- **Editable-column display painter** — `DataGridColumn.Editable` requires `CustomPaint is null`, so a
  column cannot be both inline-editable and custom-painted. The Data manager's Email (spec: mono) and
  Role (spec: badge chip) therefore render plain default text in the table (the chip/mono still ship in
  Cards view and the edit dialog). A display-painter hook distinct from `CustomPaint` would let an
  editable column keep its custom face. Origin: showcase Stage 4 review, deviation #1 (GAP-2 was scoped
  no-framework-change).
- **`DateRangePicker` control** — `Calendar` supports `SelectionMode.Range` (`RangeStart`/`RangeEnd`/
  `RangeChanged`) but no single control pairs a trigger with a range popover; the Data manager built an
  app-local `DateRangeField` composite. Promote it to a framework control. Origin: showcase Stage 4 GAP-1.
- **Initial header sort arrow** — a `DataGrid` whose data is pre-sorted by the consumer shows no header
  sort glyph until the first header click (calling `SortBy` at init risks a reassign-during-init loop);
  a safe way to reflect the boot sort direction in the header. Origin: showcase Stage 4 review, deviation #3.
- **`AppMark.TileSize` consistency (cosmetic)** — the three letter-mark titlebars are not pixel-uniform:
  Settings uses 16px, CodeEditor and DataManager use 18px (all within the documented 16–20 range).
  Optional normalization. Origin: whole-track review INFO nit.

## Test coverage gaps

- **ControlRasterizerTests vacuity** — Direct2D never initializes in the test host, so the
  rasterizer-path assertions exercise nothing; `AppIcon`/`TrayIcon` rendering is effectively
  uncovered. Needs a real render target (GUI harness territory). Origin: 8.7 docket.
- **IDrawingContext interface-level image-render check** — 8.5a's `DrawImageData` work is pinned at
  the concrete-context level only; an interface-level check needs a live context, so it rides the
  GUI harness backlog. Origin: 8.5a review test gap.

## GUI verification harness — planned checks

The first three are listed in the harness README's "Planned check backlog"; the fourth is a named
deferral not yet written up there.

- **menu-cascade-deep-open** (Phase 7.7) — three-level submenu chain: placement beside parent,
  edge flip, themed frame at every level.
- **angleslider-focus-halo** (Phase 7.10) — keyboard focus halo actually painted around the knob,
  sampled against `Tokens.BorderFocus`.
- **swatch-hover-surface** (finding #35) — swatch hover fill one visible step above the *actual*
  host surface (`HostSurface`/`HoverStepFor`), not a hardcoded `Surface3`.
- **popover-reopen-during-leave** — reopening a popover while its leave animation runs; ruled
  structurally unreachable HWND-free, so only a live-window check can pin it. Origin: 8.5b review
  Major.

## Feel-pass adjudications (user's manual pass decides; spec and code then align)

- **TextBox/PasswordInput States-row overflow** — the demo States rows overflow their column at
  default width. Origin: 8.7 docket.
- **Demo States-row overflow, general class** — the same overflow class exists on other demo
  pages; sweep once the adjudicated layout answer exists. Origin: 8.7 docket.
- **Sidebar rail icons 16px vs navigation.md's 20px** — visual change deferred to the feel pass;
  whichever wins, spec and code align then. Origin: 8.7b flagged-not-changed list.
- **Carousel arrow plates: media-scrim vs containers.md's SurfaceOverlay recipe (CL-19)** —
  media-context plates over arbitrary imagery are plausibly the *right* call for contrast; the
  likely resolution is a media exception in containers.md, not a code change. Origin: 8.7b
  flagged-not-changed list.
