# UI proof: Direct3D 11 renderer (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-10-direct3d-renderer.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-10-direct3d-renderer.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The contract below was written before the demo and app changes (M3 row 6, R67). Core exposes the prepared scene to
renderers (cdaa173e6); Win32UI gains `Direct3DRenderer` (c110c91d6, 9caef7cbe), and `ModelView` frames a model whose
renderer changed while it was first prepared (371b1254f); the demo's ModelView page gains a Renderer switch; the app
draws its model view with Direct3D 11. The judge round is deferred to M8 (profile decision 2026-12-09).

## Decisions

- 2026-12-10 — Core's prepared scene is public as a read-only view (`RenderScene.Of` over a software-prepared model,
  `SceneBatch`, `SceneMaterial`, `TextureBinding`, `SoftwareTexture.GetLevel`, `LightRig`) rather than shared through
  `InternalsVisibleTo`, because Darkraise and Darkraise.Win32UI ship as separate packages.
- 2026-12-10 — The vertex shader snaps positions to the software rasteriser's 1/256 pixel grid, with no bias: WARP
  rasterises finer than 1/256, and unsnapped edges differed from the software images along every silhouette.
- 2026-12-10 — Textures are filtered by hand with `Load` in the pixel shader: the hardware's bilinear weights differ from
  the software renderer's, and the difference flipped alpha-test cutoffs.
- 2026-12-10 — A renderer swap keeps the camera; only the bounding radius that places the near and far planes is taken
  from the new preparation. A swap made while the model is still first prepared frames the model once it is ready.
- 2026-12-10 — "Selected" (R67) is read as: the demo offers the choice (Software or Direct3D 11) on its page, and the
  app selects Direct3D 11 whenever a device can be created, else the software renderer. The app has no renderer
  setting; thumbnails and Save view stay on the software renderer, which needs no window or GPU.

## UI/UX contract

**UI/UX depth:** feature — a renderer choice on the demo page and a new default renderer in the app

### UI

- **UI-1** — Demo ModelView page, Playground: a "Renderer" segmented control, "Software" and "Direct3D 11", on the first
  row with the model choice. When no Direct3D 11 device can be created the control is disabled on "Software" and a
  muted note beside it says "Direct3D 11 is not available on this machine; the software renderer draws."
- **UI-2** — The playground's status line names the renderer that drew: "<n> triangles · Direct3D 11 · full frame".
- **UI-3** — The Direct3D 11 pictures of the sample in every mode look as the software ones do (the agreement itself is
  R67's tolerance, proven by `Direct3DRendererTests`); tokens only; dark and light.
- **UI-4** — App: the preview pane's model view draws with Direct3D 11 when a device can be created; nothing else in the
  pane changes.

### UX

- **UX-1** — Switching the renderer keeps the camera, the mode, the grid, the axes and the background; the model is
  prepared again ("Preparing" in the status line, then the frame).
- **UX-2** — "Too large" always prepares with a software renderer limited to 1,000 triangles and shows its failure,
  whatever the switch says; the switch keeps its value for the next model.
- **UX-3** — App: with no Direct3D 11 device the model view uses the software renderer, silently; the Direct3D renderer
  is released when the window closes.
- **UX-4** — State matrix:

  | State | Shows |
  |---|---|
  | demo: Software, shaded | the sample, status "… · Software · full frame" |
  | demo: Direct3D 11, shaded, wireframe, UV checker | the sample, status "… · Direct3D 11 · full frame" |
  | demo: Direct3D 11 unavailable | the switch disabled on Software and the note |
  | demo: Direct3D 11, too large | the view's failure text |
  | app: model | the crate drawn by Direct3D 11 |
  | worst case | the bare triangle in Normals with Direct3D 11; the page at 800x600 |

### Output promise

| ID | Promise |
|---|---|
| OP-1 | The demo page's capture states `direct3d`, `direct3d-wireframe`, `direct3d-uv`, `no-direct3d` and `direct3d-too-large` join the existing ones; the app's board state `model` is recaptured. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light. |
| OP-3 | Out of scope: shared Direct3D and Direct2D surfaces, multisampling beyond 2×2, Direct3D thumbnails and Save view, falling back to software after a device is removed mid-session (open item 143), a renderer setting in the app. |

## Results

Captured 2026-12-10. Framework 371b1254f (the view frames a model whose renderer changed while it was first prepared),
37d6a3f8e (demo Renderer switch, status line, capture states): the demo page's seven states (`shaded`, `direct3d`,
`direct3d-wireframe`, `direct3d-uv`, `direct3d-too-large`, `no-direct3d`, `worst-case`) at both sizes and themes under
`.dforge/ui-ux/direct3d/<size>/` (28 pictures). App 7e31440: board state `model` recaptured under `.dforge/ui-ux/app-shell/<size>-<theme>/`;
against the software-drawn pictures of e427b13 each differs only inside the model view (2,969 to 3,869 pixels, by at most
1 level per channel), so Direct3D 11 drew the app's view and agrees with the software renderer. Opened: demo 1280 dark
direct3d and shaded (the same picture and framing), 1280 light direct3d-uv and no-direct3d, 1280 dark direct3d-too-large
and worst-case, 800 dark no-direct3d, 800 light worst-case; app 1280 dark model. Tests: `tools/test.sh --project win32ui
"FullyQualifiedName~Direct3DRenderer|FullyQualifiedName~ModelView"` (41), app tests (141) green. While building, the
captures found the note cut off at 800x600 inside the switch's row (now its own wrapping line) and the status line
hidden below the view (now on the row above it), and "1 triangles" (now "1 triangle"). Not driven live: switching by
pointer or keyboard, a machine with no Direct3D 11 device (the `no-direct3d` state forces the page's unavailable look),
the app releasing the renderer at close.

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/direct3d/1280x800/default_comfortable_dark_092_ModelView__direct3d.png, .dforge/ui-ux/direct3d/1280x800/default_comfortable_light_092_ModelView__no-direct3d.png, .dforge/ui-ux/direct3d/800x600/default_comfortable_dark_092_ModelView__no-direct3d.png | the note wraps under the switch row; at 800x600 the page's segmented rows were already wider than the page area |
| UI-2 | pass | .dforge/ui-ux/direct3d/1280x800/default_comfortable_light_092_ModelView__direct3d-uv.png, .dforge/ui-ux/direct3d/1280x800/default_comfortable_dark_092_ModelView__worst-case.png, .dforge/ui-ux/direct3d/1280x800/default_comfortable_light_092_ModelView__no-direct3d.png | "3,340 triangles · Direct3D 11 · full frame"; at 800x600 the status row sits above the scrolled view |
| UI-3 | pass | .dforge/ui-ux/direct3d/1280x800/default_comfortable_dark_092_ModelView__shaded.png, .dforge/ui-ux/direct3d/1280x800/default_comfortable_dark_092_ModelView__direct3d.png, .dforge/ui-ux/direct3d/1280x800/default_comfortable_light_092_ModelView__direct3d-uv.png, .dforge/ui-ux/direct3d/1280x800/default_comfortable_dark_092_ModelView__direct3d-wireframe.png, Direct3DRendererTests (17) | agreement within the models/direct3d tolerance is the tests' |
| UI-4 | pass | .dforge/ui-ux/app-shell/1280x800-dark/model.png, .dforge/ui-ux/app-shell/800x600-light/model.png | the pixel comparison with the software-drawn pictures above |
| UX-1 | pass | AnotherRenderer_KeepsTheCamera, AnotherRenderer_WhileTheModelIsFirstPrepared_StillFramesTheModel, AnotherRenderer_PreparesTheModelAgain_AndDrawsIt, .dforge/ui-ux/direct3d/1280x800/default_comfortable_dark_092_ModelView__shaded.png, .dforge/ui-ux/direct3d/1280x800/default_comfortable_dark_092_ModelView__direct3d.png | |
| UX-2 | pass | .dforge/ui-ux/direct3d/1280x800/default_comfortable_dark_092_ModelView__direct3d-too-large.png, .dforge/ui-ux/direct3d/800x600/default_comfortable_light_092_ModelView__direct3d-too-large.png | the switch stays on Direct3D 11; the failure text's "1000" is core's and ungrouped (open item 146) |
| UX-3 | pass | .dforge/ui-ux/direct3d/1280x800/default_comfortable_light_092_ModelView__no-direct3d.png, src/DarkraiseAssetViewer/Views/ShellView.Model.cs (app 7e31440) | the fallback is read from the code; no device-less host was available |
| UX-4 | pass | the pictures above, every row of the matrix | |
| OP-1 | pass | .dforge/ui-ux/direct3d/1280x800/, .dforge/ui-ux/direct3d/800x600/, .dforge/ui-ux/app-shell/ | |
| OP-2 | pass | both sizes and themes in each folder | |
| OP-3 | pass | — | nothing out of scope was built |

UI proof: pending — the judge round is deferred to M8.
