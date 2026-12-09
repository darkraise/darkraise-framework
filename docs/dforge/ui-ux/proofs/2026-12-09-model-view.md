# UI proof: Model view (Darkraise.Win32UI)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-09-model-view.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The contract below was written before the build (M3 row 4, R36, and R35's adaptive half of the renderer row). The control
is `ModelView` in `src/Darkraise.Win32UI/Controls`; the renderer's new modes and floor grid are in
`src/Darkraise/Models/Rendering`. The judge round is deferred to M8 (profile decision 2026-12-09).

## Decisions

- 2026-12-09 — The modes are the renderer's, not the control's: `RenderMode` gains `Wireframe`, `ShadedWireframe`,
  `Normals` and `UvChecker`, so the Direct3D 11 renderer (row 6) and exported views (row 5) draw the same thing.
- 2026-12-09 — Wireframe draws the edges of the triangles that are seen (hidden lines removed), one pixel wide and
  anti-aliased, from each pixel's distance to its source triangle's edges; a quad shows its diagonal. In `Wireframe` the
  surfaces are not filled and the background shows between the edges.
- 2026-12-09 — Normals shows the shading normal (normal map included) in model space as `(n + 1) / 2` stored straight in
  the bytes, so a surface facing +Z reads (128, 128, 255). UV checker replaces the base colour with a filtered checker of
  eight cells per UV unit, tinted by U (red) and V (green) so a flip shows, unlit: light varying across a surface would
  hide the cells' sizes, which are what the mode checks.
- 2026-12-09 — The floor grid is drawn by the renderer per pixel (a ray meets the plane below the model), depth tested
  against the model, faded with distance and where its lines crowd; the X axis is a red line and the Z axis a blue one on
  it. A small orientation gizmo in the corner (X, Y, Z) is the control's, painted from the camera.
- 2026-12-09 — The control owns preparation: the host gives it a `Model`; it prepares it with its renderer off the UI
  thread and draws frames off the UI thread, newest camera wins, and shows the last finished frame meanwhile. Row 6
  switches the renderer by re-preparing.
- 2026-12-09 — Motion: while the camera moves, frames use `RenderQuality.For(triangles, cameraMoving: true)` (half
  resolution past 2,000,000 triangles, shown stretched); 150 ms after the last move one frame at rest quality (2×2
  supersampling) replaces it.
- 2026-12-09 — The camera is a turntable: orbit about the target with pitch held within ±89°; the up direction is +Y.

## UI/UX contract

**UI/UX depth:** feature — a new control with its own input model and the renderer modes behind it

### UI

- **UI-1** — Canvas: the model drawn over the background colour (the theme's sunken surface by default, or a colour the
  host sets), filling the control, nothing drawn outside it.
- **UI-2** — Modes: shaded, unlit, wireframe, wire on shaded, normals, UV checker (decisions above).
- **UI-3** — Floor grid under the model with red X and blue Z axis lines, hidden where the model is in front; it can be
  turned off.
- **UI-4** — Orientation gizmo in the bottom-left corner: three short lines from one point, labelled X, Y and Z in red,
  green and blue, turning with the camera; it can be turned off.
- **UI-5** — Without a model the canvas shows the host's empty text, centred and muted; while preparing it shows
  "Preparing model…"; a model that cannot be prepared shows the reason. No grid or gizmo in these states.
- **UI-6** — Keyboard focus shows the framework's focus ring.
- **UI-7** — Tokens for the control's own text and default background; wire, grid, axis and gizmo colours are exact by
  design (they sit on model content) and marked theme-exempt. Dark and light.

### UX

- **UX-1** — Orbit: a left drag turns the camera about the target (horizontal drag: yaw; vertical: pitch, held within
  ±89°); the arrow keys turn it by 15°.
- **UX-2** — Pan: a middle drag, or a left drag with Shift, moves the target in the view plane so the point under the
  pointer follows it; Shift with an arrow key pans by a tenth of the view.
- **UX-3** — Zoom: the wheel moves the camera toward or away from the target by 10% a notch; `+` and `-` do the same;
  the distance stays between 1% and 100× the model's framing distance.
- **UX-4** — Frame: `F` or a double click frames the model keeping the view direction; Reset: `Home` or `0` returns to
  the default view (`ModelCamera.Frame`). A new model is shown at the default view.
- **UX-5** — Motion (R35): frames keep up while the camera moves (half resolution past 2,000,000 triangles) and refine
  to full resolution with supersampling once it stops.
- **UX-6** — The view follows the size of the control, keeping the camera.
- **UX-7** — State matrix:

  | State | Shows |
  |---|---|
  | no model | the empty text |
  | preparing | "Preparing model…" |
  | failed | the reason |
  | shaded, unlit, wireframe, wire on shaded, normals, UV checker | the model in that mode |
  | grid and gizmo off | the model on the background alone |
  | custom background | that colour |
  | worst case | a model with no normals and no UVs (normals and checker modes still draw); one triangle; a 2,000,000-triangle model in motion; the control at 800x600's narrowest demo column |

### Output promise

| ID | Promise |
|---|---|
| OP-1 | A demo page "ModelView" with capture states (shaded, unlit, wireframe, wire-shaded, normals, uv-checker, no-grid, background, empty, failed) is the control's board. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light. |
| OP-3 | Out of scope: the inspector, thumbnails and export (row 5), Direct3D 11 (row 6), skeletons and animation (M4), UI Automation, picking or selecting parts, a first-person camera. |
