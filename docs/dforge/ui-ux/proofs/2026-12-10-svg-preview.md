# UI proof: SVG preview in the asset viewer (darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-10-svg-preview.md
**Fingerprint:** -
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The contract below was written before the build (M5 row 2, R47 and R48). The framework gains a portable SVG rasteriser
seam (`Darkraise.Imaging.Vector`), a Direct2D implementation in Win32UI and an `ImageInspector` detail layer; the app
shows an SVG file in the image inspector, renders it again at the zoom shown, and names the elements Direct2D does not
draw. The judge round is deferred to M8 (profile decision 2026-12-09), so the epic ends on `UI proof: pending`.

## Decisions

- 2026-12-10 — An SVG file is shown as an image of its intrinsic size (width and height in absolute units, else the
  viewBox, else 300 × 150), rasterised once at that size (longest side at most 4,096 pixels) for the pixel readout,
  copy and export; the zoom and the strip speak in those pixels.
- 2026-12-10 — Re-rasterising per zoom (R48) renders the visible part of the document, with a margin of a quarter of
  its size on each side, at the device scale, 150 ms after the view stops changing, at most 4,096 pixels a side. The
  inspector draws that detail in place of the base image while it covers the view; panning past it shows the base
  image scaled until the next render.
- 2026-12-10 — Unsupported elements are those of the SVG namespace the rasteriser does not list; elements of other
  namespaces (Inkscape, Sodipodi) are editor data and are not named.
- 2026-12-10 — Without a rasteriser (Windows before 10 1703, or another platform) an SVG entry shows the failure
  "No SVG renderer is installed." in the grid's placeholder and in the pane.

## UI/UX contract

**UI/UX depth:** feature — a new inspection flow: vector rendering at the zoom shown and the marking of an incomplete
document

### UI

- **UI-1** — Facts for an SVG file: Dimensions (the intrinsic size), Format "SVG", then, when the document holds
  elements outside the supported set, "Unsupported" naming them in document order (such as "text, filter") with
  "— may be incomplete", before Size and Modified. No Bit depth, Alpha or Frames rows.
- **UI-2** — The grid's thumbnail of an SVG file is the document rendered to the thumbnail size, with transparency over
  the grid's tile.
- **UI-3** — Tokens only; dark and light; the Unsupported value wraps in the facts at 800x600 rather than being cut.

### UX

- **UX-1** — Zooming in (buttons, keys, wheel) shows the document sharp at the new scale once the view rests, with no
  pixel blocks of the base raster.
- **UX-2** — Fit, 1:1, pan and the channel and backdrop choices work as for a raster image; the channel applies to the
  detail too.
- **UX-3** — Copy and Export as PNG act on the base raster at the intrinsic size; Slice sprite sheet is offered as for
  any image.
- **UX-4** — Another selection cancels a pending render and clears the detail; a render that finishes late never shows
  on another image.
- **UX-5** — A malformed SVG, or one whose root is not `svg`, shows the reason in the pane and the grid; a missing
  rasteriser shows "No SVG renderer is installed.".
- **UX-6** — State matrix:

  | State | Shows |
  |---|---|
  | plain shapes and gradients | the drawing fitted; no Unsupported row |
  | text and a filter | the shapes drawn, Unsupported names text and filter |
  | zoomed in (3200%) | sharp edges |
  | malformed | the reason |
  | worst case | a 16 × 16 icon at 6400% sharp; an Unsupported list of several names at 800x600 |

### Output promise

| ID | Promise |
|---|---|
| OP-1 | The samples gain a `vector` folder of SVG files; the app's boards gain the states `svg-basic`, `svg-incomplete`, `svg-zoomed` and `svg-failed`. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light, and by the framework's and the app's tests of the seam, the rasteriser, the detail and the facts. |
| OP-3 | Out of scope: a portable rasteriser, text and filter rendering, SVG editing, export as SVG, animated SVG, UI Automation. |

## Results

Not yet walked.
