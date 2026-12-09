# UI proof: Image inspector (Darkraise.Win32UI and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-09-image-inspector.md
**Fingerprint:** pending
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The contract below was written before the build (M2 epic 5, R24 to R26). The control is `ImageInspector` in
`src/Darkraise.Win32UI/Controls`; the app that hosts it lives in `D:/Repositories/Personal/darkraise-asset-viewer`. The
judge round is deferred to M8 (profile decision 2026-12-09), so the epic ends on `UI proof: pending`.

## Decisions

- 2026-12-09 — `ImageInspector` is a new control with its own canvas and zoom model (device pixels per image pixel); it
  does not derive from or change `ImageView`, which other projects use and whose zoom is a clamped multiplier of a fit.
- 2026-12-09 — The control is the canvas only (backdrop, image, pixel grid, readout strip, frames). The host supplies
  the toolbar from standard controls, as the shell does for `ThumbnailGrid`.
- 2026-12-09 — "Fit" shows the whole image and never enlarges it past 100%, so a small image opens at its own size, as
  the preview of epic 4 did.
- 2026-12-09 — In the app the inspector takes the image's place in the preview pane; the pane's splitter gives it room.
  No separate full-window view is built (Enter and a double click on the grid keep epic 4's Open).
- 2026-12-09 — The readout gives the colour not premultiplied, computed from the premultiplied pixels the preview seam
  delivers; at a low alpha the value is rounded, and at alpha 0 the colour is not known and reads 0.

## UI/UX contract

**UI/UX depth:** feature — a new inspection surface: a control with its own input model, and its place in the app

### UI

- **UI-1** — Canvas: the image centred over a checkerboard or a solid backdrop (black, white, red, green, blue or a
  custom colour); drawn with nearest sampling above 100% and linear sampling at or below it; nothing is drawn outside
  the canvas.
- **UI-2** — Pixel grid: when one image pixel covers eight device pixels or more, lines run between the image's pixels,
  over the visible pixels only; it can be turned off.
- **UI-3** — Channel views: all channels, or red, green, blue or alpha alone as opaque grey, the colour not
  premultiplied.
- **UI-4** — Readout strip along the bottom: the image's size ("400 × 200") or, under the pointer, the pixel and its
  colour ("12, 40 · R 255 G 128 B 0 A 255") on the left; the zoom as a percentage of actual size on the right. It can
  be turned off, and the canvas then takes its place.
- **UI-5** — Without an image the canvas shows the host's empty text, centred and muted, and no strip.
- **UI-6** — Keyboard focus shows the framework's focus ring.
- **UI-7** — Tokens only for the control's own surfaces and text; the solid backdrops and the grid lines are exact
  colours by design (they sit on image content) and are marked theme-exempt. Dark and light.
- **UI-8** — App: the preview pane holds a toolbar (fit, actual size, zoom out, zoom in; channel; backdrop; pixel grid;
  and, for an animated image, previous frame, play or pause, next frame) that wraps to the pane's width, the inspector
  below it, and the facts below that.
- **UI-9** — App facts for an image (R25): dimensions, format, bit depth, alpha (yes or no), frames (count, and the
  total duration when animated) and file size, after the folder and kind and before the modified time.

### UX

- **UX-1** — Zoom: the wheel zooms about the pixel under the pointer; `+` and `-` step along a ladder (6.25% to 6400%,
  through 100%); `0` fits; `1` shows actual size; a double click switches between fit and actual size. The smallest
  zoom is the fit, or 6.25% when the fit is larger.
- **UX-2** — Pan: a drag or the arrow keys move an image larger than the canvas; the image's edge never comes inside
  the canvas, and a smaller image stays centred.
- **UX-3** — A fitted image follows the size of the control; a zoomed one keeps its scale and stays within UX-2.
- **UX-4** — Readout: moving the pointer over the image names the pixel under it; leaving the image or the control
  clears it.
- **UX-5** — Frames (R26): an animated image plays at once, each frame for its own delay (a delay of 10 ms or less
  shows for 100 ms), for the file's loop count or for ever; Space pauses and resumes; `.` and `,` show the next and the
  previous frame, around the ends, and pause. Another frame keeps the zoom and position.
- **UX-6** — A new image is fitted again and starts with all channels shown as the host left them (channel, backdrop
  and grid are the host's settings and stay).
- **UX-7** — App: selecting another image shows it fitted; while it decodes the previous image is cleared; a file that
  cannot be decoded shows the reason in the pane, as in epic 4; an animated image whose frames exceed the memory
  budget shows its first frame and says so.
- **UX-8** — App keyboard: the inspector is a Tab stop after the grid; its keys act while it has the focus; the
  toolbar buttons are reachable by Tab and each has a tooltip naming its key.
- **UX-9** — State matrix:

  | State | Shows |
  |---|---|
  | no image | the empty text |
  | still image, fitted | the image, size and zoom in the strip |
  | zoomed past 800% | the pixel grid |
  | single channel | grey |
  | solid backdrop | the colour behind the image |
  | animated, playing or paused | the frame; "frame n of m" in the strip |
  | decoding (app) | the cleared canvas |
  | failed (app) | the reason |
  | worst case | 1 × 1; 16,384 × 1; 8,192 × 8,192; fully transparent; 300 frames; a 0 ms delay; the pane at its narrowest at 800x600 |

### Output promise

| ID | Promise |
|---|---|
| OP-1 | A demo page "ImageInspector" with capture states (fitted, actual, grid, red, alpha, black, empty, no-readout, animated, worst-case) is the control's board; the app's boards gain the states `inspect-zoomed` and `inspect-animated`. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light. |
| OP-3 | Out of scope: export and copy (epic 6), mip chains and block formats (R46), SVG (R48), slice overlays (R58), a full-window inspector, UI Automation, exact straight colour at low alpha. |

## Results

Not walked yet.
