# UI proof: Asset grid control (ThumbnailGrid)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-09-asset-grid-control.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

Draft: the control is not built yet. `## Results` is filled by the walkthrough once the demo page exists; the judge
round is deferred to M8 (profile decision 2026-12-09), so the epic ends on `UI proof: pending`.

## UI/UX contract

**UI/UX depth:** feature — a new control (`ThumbnailGrid`) with its own scrolling, selection and keyboard flows

### UI

- **UI-1** — Container: 1px `Border`, `RadiusLg`, no fill of its own, `ShowBorder` toggle; content clipped to the inner
  rounded rect; the shared overlay scrollbar (`ScrollbarPainter`) on the right.
- **UI-2** — Grid view tile: a square thumbnail well (`Surface2`, `RadiusSm`), the image aspect-fitted, centred and
  never upscaled; a one-line name below in Small 12, centred, ellipsized; columns stretch to fill the width.
- **UI-3** — List view row: one compact `Cell`-height row per item with a small leading thumbnail, the name in Body 13
  ellipsized, and an optional muted Small 12 detail text right-aligned. The thumbnail size setting does not change it.
- **UI-4** — Item states: hover is one step above the host surface (`HoverStepFor(HostSurface)`); selected is
  `SelectionFill` painted over the hover step; the current item shows a 1px `BorderFocus` rounded outline while focus
  is keyboard-visible; a disabled control dims and takes no input.
- **UI-5** — Thumbnail states: pending is the empty well (static, no shimmer); loaded is the image; failed is an
  `ImageOff` glyph in `ForegroundMuted`.
- **UI-6** — Whole-control states: empty shows the host's `EmptyText` centred in Body 13 `ForegroundMuted`; busy shows
  static skeleton tiles or rows and ignores input.
- **UI-7** — Tokens only, no raw colour or size values; dark and light.

### UX

- **UX-1** — Virtualisation: realised cells never exceed (visible rows + 2) x columns, whatever the item count; a cell
  that leaves the realised window is released.
- **UX-2** — Thumbnail requests: a cell asks for its thumbnail once it has stayed realised for 60 ms, visible rows
  first, and the request is cancelled when the cell leaves; dragging the scrollbar across 150,000 items requests
  nothing in passing. A result never shifts layout.
- **UX-3** — Switching the view or the thumbnail size keeps the current item (else the first visible one) at the same
  distance from the top of the view.
- **UX-4** — Thumbnail size: `ThumbnailSize`, clamped 32 to 512, default 128; Ctrl+wheel steps it through 32, 48, 64,
  96, 128, 192, 256, 384, 512 and raises `ThumbnailSizeChanged` so a host slider follows.
- **UX-5** — Pointer: a click selects the item alone; in multiple mode Ctrl+click toggles and Shift+click selects the
  range from the anchor; a click on empty space changes nothing; a double-click activates; a right-click targets what
  it lands on (an unselected item becomes the selection, a selected one keeps its group), then opens the menu
  `ItemContextMenu` returns.
- **UX-6** — Keyboard: arrows follow the view's geometry (Left and Right are not consumed in list view); Home, End,
  PageUp, PageDown; Shift extends a range; Ctrl moves the current item without selecting; Space toggles the current
  item in multiple mode; Ctrl+A selects all; Enter activates; the current item always scrolls into view.
- **UX-7** — Scrolling: the wheel eases by one row (jumps under reduced motion) and is left to the parent when nothing
  scrolls; scrollbar drag and steppers; hover re-evaluates when the scroll settles; hover never scrolls.
- **UX-8** — State matrix:

  | State | Shows |
  |---|---|
  | busy (first load) | skeleton tiles or rows, frame and size kept, input ignored, focus kept |
  | empty | `EmptyText`, or nothing when the host set none |
  | partial | pending cells show the well, failed cells the glyph, among loaded ones |
  | disabled | the dimmed control, no input |
  | worst case | 150,000 items; a 180-character unbroken name; right-to-left and emoji names; 1x1 and extreme-aspect thumbnails; zero, one and many items |
  | offline, permission denied, stale | unreachable in the control: the host owns the data and calls `Reload()` |

- **UX-9** — Hovering an item shows a tooltip with its full name and, for a failed thumbnail, the reason on a second
  line.
- **UX-10** — Performance: paint cost is independent of the item count; the median frame time over a fixed scroll
  scene on 150,000 items is 16 ms or less (R18).

### Output promise

| ID | Promise |
|---|---|
| OP-1 | The demo page "ThumbnailGrid" and its capture states (grid, list, small, large, selected, failed, empty, busy, disabled, worst case) are the binding boards. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light, default preset. |
| OP-3 | The realised-cell bound is held by a test (R17); the frame-time budget by the scene script (R18). |
| OP-4 | Out of scope: type-ahead, rubber-band selection, drag and drop, per-kind file icons (the App shell epic adds them if it needs them), integer upscaling of small pixel-art images, and UI Automation (framework-wide, `docs/win32ui/known-limitations.md` §1). |

## Results

| ID | Verdict | Evidence | Note |
|---|---|---|---|

## Automated checks

- not run yet
