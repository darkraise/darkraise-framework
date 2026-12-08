# Asset viewer — product spec

**Written 2026-12-08** from a survey of the owner's game projects and a discovery interview with the owner (§11).
darkraise-framework `master` at `ff99090f8`.

**Execution strategy:** sequential — one epic at a time in the workspace `../darkraise-framework-asset-viewer` on
`feat/asset-viewer`, each epic its own spec and plan. The application lives in its own repository (§9).

**Owner rule (2026-12-08): build fast, verify at the end.** While M1 to M7 are being developed, the only checks run
are unit tests that finish in seconds, filtered to the code being changed. Nothing that makes the session wait runs
before development is finished: no gate of `docs/dforge/gates.md`, no full suite, no CI push, no fuzz hour, no NativeAOT
publish, no corpus sweep over every project, no review round and no milestone-close audit. All of them run once, in M8
and M9, and what they find is fixed there. An epic's register row goes to `verify`, not `done`, until then, and M0 to M7
stay `open` in the roadmap. The owner approved the product spec, the roadmap and this rule on 2026-12-08.

## 1. Problem

The owner develops games across about 25 project folders under `D:\Repositories\darkraise-games` and
`D:\Repositories\_local_projects`. Their assets cannot be looked at in one place: Explorer shows no thumbnail for DDS,
SVG, FBX or GLB, shows nothing of a model's materials or skeleton, and stalls on folders of 100,000 files; each engine's
editor shows only its own project and takes minutes to open.

The survey (2026-12-08, build output and `.git` excluded) found:

| Kind | Format | Files | Where |
|---|---|---|---|
| 2D | PNG | about 300,000 | every project; 151,300 in `arcuz-origin` alone |
| 2D | SVG | 11,000 | `arcuz` |
| 2D | DDS | 3,280 (1.9 GB) | `gsb` |
| 2D | JPG, GIF | about 600 | scattered |
| 3D | FBX | about 8,500 | the `plant-tycoon*` Unity projects, `arcuz-chronicles` |
| 3D | GLB | about 1,450 | `extracted_humanoids`, `plant-tycoon`, `arcuz-chronicles` |
| 3D | OBJ | 335 per Unity project | Unity package files |
| Audio | MP3, OGG, WAV | about 800 | `arcuz`, `gsb`, `warewolf-party` |

The framework decodes PNG, BMP, GIF and JPEG portably and has `ImageView`. It has no DDS codec, no SVG renderer, no
audio decoder or output, no virtualised grid control, and no 3D code of any kind: no model types, no glTF, OBJ or FBX
reader, no renderer.

## 2. Users and their top tasks

One user: the owner, as a game developer.

- **Browse and find:** open a project folder, see every asset as a thumbnail, filter by kind and search by name.
- **Inspect:** look at one asset closely. 2D: zoom, channels, mip levels, dimensions. 3D: orbit, wireframe, normals,
  skeleton, materials, counts, animation clips. Audio: listen, see the waveform.
- **Export and convert:** save a texture as PNG, slice a sprite sheet, save a model view as an image, convert a model
  to GLB.

Other apps on the framework (darkraise-modder, darkfoto) are second-order users of the reusable base: the catalogue,
the readers, the renderer and the controls.

## 3. Success measures

- **Coverage:** a sweep over every listed project loads each in-scope file or lists it with a reason the owner has
  ruled on, with no crash and no hang (R60).
- **Scale:** one project of 150,000 assets. Reopening a scanned project shows the first page of thumbnails within 2
  seconds (R23); a query answers within 50 ms (R12); the grid scrolls at a median frame time of 16 ms or less (R18).
- **3D:** the largest GLB of the corpus orbits, and the largest rigged model plays, at 30 frames per second or more in
  a 1280×720 viewport on the dev host (R35, R42).

The numbers are proposals. Each is measured where its requirement lands, and the owner confirms or revises all of them
at M8 (R61).

## 4. Non-goals

Confirmed by the owner on 2026-12-08:

- Editing assets: the viewer is read-only apart from export.
- SWF files (397 in `arcuz-origin`).
- Reading `.blend` files.
- Cross-project audit: duplicate detection, comparing the same asset between project copies.
- A Linux or macOS app.
- Packaging, an installer or a public release: the release is the app running from source on the owner's machine.

Also out, by the answers given: Godot project files (`.import`, `.ctex`); Unity prefab and scene composition; glTF
Draco and KTX2 payloads and morph-target animation (reported in the load report, not decoded or played; none of the
1,612 GLB files of the corpus uses them).

## 5. Constraints

- **No new project under `src`** (`docs/dforge/gates.md` gate 2). Portable modules go into `Darkraise`; Windows
  halves and controls go into `Darkraise.Win32UI`.
- **Core stays zero-dependency** and free of native imports (`CorePortabilityTests`). No third-party library anywhere;
  Windows system components (Direct2D, Media Foundation, WASAPI, and Direct3D 11 if R2 chooses it) are allowed in
  Win32UI only.
- **Untrusted input** (gate 7): every reader checks each declared size against a caller-settable cap before the
  allocation it sizes, checks cancellation in its loops, fails only with a `FileFormatException` subclass, and has a
  registered fuzz target (gate 4).
- **Documentation** (gate 8): CS1591 is an error for each new public type, and each module's README sample is held
  by a test.
- **NativeAOT** for everything added; a trim or AOT warning fails the build.
- **The corpus is never committed.** The owner's project folders hold third-party game assets and the repository is
  public. Committed fixtures are made for the tests or come from sources whose licence is recorded (R7).
- **No real window in tests** beyond the owner-approved exceptions in `CLAUDE.md`; controls are tested through their
  seams and looked at through `tools/capture.sh`.
- **Every new control ships a demo entry** and every visual change is captured in dark and light before it is reported
  done.
- **Windows seams for SVG and audio** (owner, 2026-12-08): SVG rasterises through Direct2D and MP3 decodes through
  Media Foundation behind seams declared in core, as images use WIC today. The portable media stack programme
  (`docs/dforge/roadmap.md`, its M3 epic "SVG renderer" and M11 epic "Audio decode") is run elsewhere and is not
  planned or changed here; its portable implementations plug into the same seams later. OGG Vorbis has no Windows
  system decoder, so this programme adds a managed one in core.

## 6. Requirements

Each is checkable by a test, a script or a demo, and belongs to exactly one epic (§7).

### Foundations

- **R1** A record in `docs/dforge/records` names each module, its assembly, its namespace and its seams (preview
  providers, the SVG rasteriser, the audio decoder and output, the 3D render target), approved by the owner.
- **R2** The same record holds the 3D rendering decision: frame times measured by a throwaway spike for a software
  rasteriser in core, and for Direct3D 11 in Win32UI if the first misses 30 frames per second, on the corpus's
  largest GLB at 1280×720, and the owner's choice between them.
- **R3** The application repository exists, references the framework by `ProjectReference` to the workspace worktree,
  and has one script that builds it, one that runs it and one that runs its tests.
- **R4** Started with a folder path, the app shows that folder's PNG files as thumbnails in a grid and the selected
  one in a preview pane, each through the core catalogue and thumbnail seams (shown by a capture).
- **R5** A script writes a local, uncommitted manifest of the owner's project roots with, per in-scope format, the
  file count and total bytes.
- **R6** A sweep tool runs every manifest file of the chosen formats through its reader in a child process with a
  per-file timeout, prints ok and failed counts per format with failures grouped by reason, and exits 1 on a crash or
  a hang.
- **R7** Each in-scope format has small committed fixtures under `tests/assets/verification` with their origin and
  licence in the register; a test fails when a fixture has no licence entry.
- **R8** `docs/dforge/gates.md` names this programme's paths and gates (the sweep on the dev host for a reader
  change, a capture for a visual change), and the new modules' tests run in the existing suites.

### 2D browse and inspect

- **R9** The catalogue scans a root, skips an ignore list (`.git`, `node_modules`, build output, and more by
  option), and classifies each file as image, model, audio or other from its extension and its signature.
- **R10** A scan reports progress, can be cancelled, and never runs on the caller's thread.
- **R11** The catalogue keeps a persistent index; rescanning an unchanged project opens no asset file (counted by a
  test).
- **R12** A query filters by kind, extension, folder and name substring, sorts by name, size, date or dimensions,
  and answers within 50 ms over 150,000 entries.
- **R13** A file added, removed or changed on disk is reflected in an open catalogue.
- **R14** Thumbnails are produced off the caller's thread with bounded concurrency, visible items first, and a
  request for an item that scrolled away is cancelled.
- **R15** Thumbnails are cached on disk by path, size and modification time in a per-user folder with a size cap and
  eviction; reopening a scanned project decodes no source file for a cached entry (counted by a test).
- **R16** A file that cannot be decoded yields a placeholder carrying the reason; caps on dimensions and decoded
  bytes apply; no input crashes the service.
- **R17** A virtualised grid control in Win32UI shows 150,000 items with a number of realised cells bounded by the
  viewport (counted by a test), in grid and list views, with adjustable thumbnail size, keyboard navigation, single
  and multiple selection, and a demo entry.
- **R18** Scrolling that grid over 150,000 items has a median frame time of 16 ms or less (a fixed scene script).
- **R19** The app opens a project by picker, recent list, command line or a dropped folder, and shows a folder tree
  and a count per kind.
- **R20** The app filters by kind and extension, searches by name and sorts; results follow typing within 100 ms.
- **R21** The app copies an asset's path, reveals it in Explorer and opens it with its default program.
- **R22** The app restores its window layout, recent projects and each project's view state.
- **R23** Reopening a scanned project of 150,000 assets shows the first page of thumbnails within 2 seconds.
- **R24** An image inspector control zooms, pans, fits and shows 1:1; offers checkerboard and solid backgrounds, a
  pixel grid at high zoom, single-channel views (R, G, B, A) and a pixel readout; and has a demo entry.
- **R25** The inspector lists dimensions, format, bit depth, alpha, frame count and file size.
- **R26** Animated GIF and APNG play in the inspector and step frame by frame.
- **R27** Any decodable image, or one frame of it, exports as PNG; a selection exports in a batch that keeps the
  folder structure.
- **R28** A sprite sheet slices into numbered PNG files by a grid (cell size or rows and columns, margin, spacing) or
  by transparent gaps, with the cuts previewed before writing.
- **R29** The shown image copies to the clipboard.

### 3D models

- **R30** Core has model types: a node hierarchy, meshes with their vertex attributes, metallic-roughness materials,
  textures, and a load report listing what was skipped and why.
- **R31** A reader loads glTF 2.0 from `.gltf` (external files and data URIs) and `.glb`: nodes, meshes, sparse
  accessors, materials, PNG and JPEG textures, vertex colours and multiple UV sets; an unsupported required extension
  fails with a named reason and an unsupported optional one is listed in the report; a conformance set from the
  Khronos sample models passes.
- **R32** The glTF reader meets the untrusted-input contract and has a fuzz target.
- **R33** A reader loads OBJ with MTL: positions, normals, UVs, groups, polygons triangulated, diffuse textures, a
  missing MTL tolerated; it meets the untrusted-input contract and has a fuzz target.
- **R34** Core declares a renderer interface and its default implementation, a software renderer, which draws a
  model into a `PixelBuffer` of a requested size with no window: depth-tested, perspective-correct texturing with mip
  filtering, alpha blend and cutout, normal maps, a default light rig, correct sRGB; golden images hold it.
- **R35** With the software renderer a model of up to 2,000,000 triangles renders at 30 frames per second or more at
  1280×720 on the dev host; a larger model keeps 30 frames per second while the camera moves by lowering resolution
  and refines to full resolution when the camera stops.
- **R36** A model view control orbits, pans, zooms, frames the model and resets; offers shaded, wireframe,
  wire-on-shaded, normals, UV checker and unlit modes, a floor grid, axes and a background colour; and has a demo
  entry.
- **R37** A model inspector lists the node tree, meshes, materials with their texture slots (a slot opens its
  texture in the image inspector), vertex, triangle, material and texture counts, the bounding box size and the load
  report.
- **R38** Models get thumbnails in the grid through the thumbnail service, framed automatically.
- **R39** The current view saves as PNG at a chosen size with a transparent background, and a model's embedded
  textures extract to files.
- **R67** Win32UI implements the renderer interface with Direct3D 11; the model view uses it when it is selected and
  falls back to the software renderer when no device can be created; both renderers' images of the golden scenes
  agree within a stated tolerance.

### Skeletal animation

- **R40** Core samples glTF skins and animation clips (step, linear and cubic-spline channels over a joint
  hierarchy); sampled poses match reference poses within a stated tolerance.
- **R41** Core deforms meshes by linear-blend skinning with four influences per vertex (more are reduced to the
  strongest four and reported). A model with morph targets loads, renders undeformed and says so in its load report.
- **R42** The largest rigged model of the corpus plays at 30 frames per second or more at 1280×720 on the dev host.
- **R43** The model view lists a model's clips and plays, pauses, loops, scrubs, changes speed and steps frames.
- **R44** The model view overlays the skeleton, and the inspector lists the bone count and each clip's duration.

### Textures, vector and audio

- **R45** A portable DDS codec decodes legacy and DX10 headers, uncompressed formats, BC1 to BC5, BC6H and BC7, mip
  levels, cube maps, arrays and volumes as sub-images; a conformance corpus against a reference decoder passes; it
  meets the untrusted-input contract and has a fuzz target.
- **R46** The image inspector shows a texture's mip chain, faces and slices and its block format, and exports any of
  them as PNG.
- **R47** Core declares an SVG rasteriser seam; a Direct2D implementation in Win32UI rasterises a document into a
  `PixelBuffer` at a requested size; without an implementation an SVG entry shows a placeholder that says so.
- **R48** The inspector rasterises an SVG again at each zoom level, and a document holding elements outside the
  supported set is marked as possibly incomplete with those elements named.
- **R49** Core declares an audio decoder seam and decodes WAV (PCM) and OGG Vorbis portably, each meeting the
  untrusted-input contract with a fuzz target; Win32UI decodes MP3 through Media Foundation behind the same seam.
- **R50** Win32UI plays decoded audio through WASAPI: play, pause, seek and volume; playback stops when the selection
  changes and survives a change of the default device.
- **R51** A waveform control shows an audio file with its duration, sample rate, channels and bit rate and has a demo
  entry; audio files get waveform thumbnails.

### FBX

- **R52** A reader loads binary FBX in the versions the corpus holds (a census by the sweep tool): geometry with its
  layer mapping modes, triangulated; node transforms with pivots and pre- and post-rotation; axis and unit conversion;
  materials and texture references resolved against the file's folder; embedded media. An ASCII file fails with a
  named reason unless the census finds any, which the epic's spec then rules on.
- **R53** The FBX reader meets the untrusted-input contract and has a fuzz target.
- **R54** FBX skin clusters and animation stacks load into the animation runtime of R40 and R41.
- **R55** Every FBX of the corpus loads or is listed by the sweep with a reason that has a register row.
- **R56** Any loaded model exports as GLB with its meshes, materials, textures, skeleton and clips; the written file
  loads back equal to the source model within a stated tolerance.

### Unity awareness

- **R57** The catalogue recognises a Unity project, maps asset GUIDs from `.meta` files, and ignores `Library`,
  `Temp`, `Logs` and `obj` by default.
- **R58** Sprite slices from a texture's `.meta` (rectangles, pivots, borders) show as an overlay in the inspector
  and as sub-assets in the grid, and export as PNG files.
- **R59** An FBX in a Unity project shows textured: its materials resolve through the model's `.meta` remap or by
  name to `.mat` files (Standard and URP Lit property names); what does not resolve is listed in the load report.

### Hardening

- **R60** The sweep over every listed project ends with no crash and no hang, and every failure reason has a register
  row the owner ruled on.
- **R61** One script measures every budget (R12, R18, R20, R23, R35, R42) and the memory used by a project of
  150,000 assets; each is met or ruled by the owner.
- **R62** Every function of the app is reachable by keyboard with its shortcut listed in the app; a failure is shown
  to the user and written to a log file, never dropped.
- **R63** Each module has a README section with a tested sample; a guide explains how to add a format; `CLAUDE.md`
  lists the modules; the app repository has a README covering build, run and shortcuts.

### Release

- **R64** The programme's work is merged into `master` through `docs/dforge/gates.md`, and the app's framework
  worktree follows the one-worktree convention of `CLAUDE.md`.
- **R65** The app repository is tagged `1.0.0` with a changelog, and its run script builds and starts the app from
  source on the owner's machine.
- **R66** The owner opens each listed project and signs a checklist of the three top tasks.

## 7. Epics

Each epic is one spec, one or more plans, and demonstrable alone.

| M | Epic | Requirements |
|---|---|---|
| M1 | Architecture record | R1, R2 |
| M1 | App repository and walking skeleton | R3, R4 |
| M1 | Corpus manifest and sweep tool | R5, R6 |
| M1 | Fixtures, CI and gates | R7, R8 |
| M2 | Asset catalogue | R9, R10, R11, R12, R13 |
| M2 | Thumbnail service | R14, R15, R16 |
| M2 | Asset grid control | R17, R18 |
| M2 | App shell and browsing | R19, R20, R21, R22, R23 |
| M2 | Image inspector | R24, R25, R26 |
| M2 | Image export and sprite slicing | R27, R28, R29 |
| M3 | Model types and glTF reader | R30, R31, R32 |
| M3 | OBJ reader | R33 |
| M3 | 3D renderer | R34, R35 |
| M3 | Model view control | R36 |
| M3 | Model inspector, thumbnails and export | R37, R38, R39 |
| M3 | Direct3D 11 renderer | R67 |
| M4 | Animation runtime | R40, R41, R42 |
| M4 | Animation playback | R43, R44 |
| M5 | DDS textures | R45, R46 |
| M5 | SVG preview | R47, R48 |
| M5 | Audio decoding | R49 |
| M5 | Audio playback and waveform | R50, R51 |
| M6 | FBX geometry and materials | R52, R53 |
| M6 | FBX skinning and animation | R54, R55 |
| M6 | GLB export | R56 |
| M7 | Unity project metadata | R57 |
| M7 | Unity sprites | R58 |
| M7 | Unity materials on models | R59 |
| M8 | Corpus sweep clean | R60 |
| M8 | Performance budgets | R61 |
| M8 | Keyboard and error handling | R62 |
| M8 | Documentation | R63 |
| M9 | Merge and handover | R64, R65 |
| M9 | Owner acceptance | R66 |

## 8. Milestones

| M | Name | Exit criteria |
|---|---|---|
| M0 | Discovery | brief, users, non-goals and requirement list approved |
| M1 | Foundations | architecture and the 3D rendering decision recorded; the app lists a folder's PNG files end to end; manifest and sweep tool run; fixtures licensed; gates declared |
| M2 | 2D browse and inspect | a 150,000-asset project browses, filters and reopens within R12, R18 and R23; images inspect and export |
| M3 | 3D models | glTF, GLB and OBJ models load, render within R35, inspect, get thumbnails and export a view; the Direct3D 11 renderer agrees with the software one |
| M4 | Skeletal animation | rigged glTF models play their clips within R42 with a skeleton overlay |
| M5 | Textures, vector and audio | DDS, SVG, WAV, OGG and MP3 files of the corpus preview or play, or are listed with a reason |
| M6 | FBX | every FBX of the corpus loads or has a ruled reason; any model exports as GLB |
| M7 | Unity awareness | Unity projects show sprite slices and textured FBX models |
| M8 | Hardening | sweep clean over every listed project; budgets met or ruled; keyboard and error handling reviewed; documentation complete |
| M9 | Release | merged into `master` through the gates; app tagged 1.0.0; owner's checklist signed |

M3 comes before M5 because the renderer is the largest risk and the headline; M5's three areas are independent of it
and of each other. The owner may reorder.

## 9. Architecture direction

Known so far; R1 and R2 settle it.

- **Core (`Darkraise`), portable:**
  - `Darkraise.Assets`: the catalogue (scan, classify, index, query, watch) and the thumbnail service, which asks a
    preview provider registered per kind for a `PixelBuffer`.
  - `Darkraise.Imaging.Codecs.Dds`: the DDS codec, an `IImageCodec` like the others.
  - `Darkraise.Models`: model types, the glTF, OBJ and FBX readers, the GLB writer, the animation runtime and, if R2
    chooses it, the renderer.
  - `Darkraise.Audio`: the decoder seam, WAV and Vorbis decoders, waveform peaks.
  - The SVG rasteriser seam, beside the text seams of the image engine.
- **Win32UI (`Darkraise.Win32UI`), Windows:** the asset grid, image inspector, model view and waveform controls; SVG
  through Direct2D; MP3 through Media Foundation; output through WASAPI; Direct3D 11 only if R2 chooses it.
- **The app:** its own repository, proposed `D:\Repositories\Personal\darkraise-asset-viewer`, a Win32UI app that
  composes the controls and holds nothing reusable. It reads the framework from `../darkraise-framework-asset-viewer`,
  as darkraise-modder reads `../darkraise-framework-modder`.
- **3D rendering, decided by the owner on 2026-12-08** from the spike in
  `docs/dforge/records/2026-12-08-asset-viewer-architecture/architecture.md`: one renderer interface in core; its
  default is a software renderer in core (multithreaded) with adaptive quality, which renders thumbnails and golden
  images with no window and no GPU; a Direct3D 11 renderer in Win32UI is added behind the same interface afterwards
  (R67).

## 10. Risks

- **FBX is undocumented.** The reader is written from the format's public descriptions and the corpus; R55 accepts
  ruled failures instead of promising every file.
- **Direct2D's SVG support is a subset** (no text, no filters). R48 marks affected documents; the portable renderer
  of the media programme replaces it later.
- **Software rendering may miss the frame budget** on the largest models. R2 measures before M3 depends on it.
- **Verification is deferred to the end** (owner rule). A defect the gates, the full suites or a review would have
  caught early is found in M8 instead, where fixing it costs more. Quick unit tests per change are the only guard
  until then.
- **A second programme in flight.** The ui-platform programme's start gate waits for other branches to be merged into
  `master`; this programme adds a branch that is open until M9 unless each epic merges as it finishes.

## 11. Discovery record

Owner's answers, 2026-12-08:

- Process: the full dforge flow.
- 3D formats: glTF, GLB and OBJ first, FBX next; `.blend` out.
- App home: its own repository; the base and core code in the framework.
- First version also covers DDS, SVG, audio playback and skeletal animation.
- Top tasks: browse and find, inspect in detail, export and convert. Audit across projects was not chosen.
- Scale: one project at a time, up to about 150,000 assets.
- Engines: plain files first, Unity later.
- Release: runs from source on the owner's machine.
- SVG and audio: Windows seams now, portable implementations later from the media programme.
- Non-goals: the six of §4, confirmed.
- Build fast, verify at the end: the owner rule at the top of this spec.
- Architecture record approved: the module map and the app repository path as written.
- 3D rendering: one renderer interface, the software renderer with adaptive quality as the default in core, then a
  Direct3D 11 renderer in Win32UI.
- Trim to the corpus: no morph-target animation, `KHR_materials_specular` ignored, R35 in its adaptive form.
- Approvals: the owner is asked only for decisions that are the owner's (a scope change, an open approach choice, a
  visual design to look at); otherwise each epic gets a short design, is built with quick unit tests, committed
  locally, and the next one starts.

Assumptions made without a question, for the owner to correct: the app repository's name and path (§9); the milestone
order (§8); the proposed budgets (§3); Godot files and Unity prefabs as non-goals (§4).
