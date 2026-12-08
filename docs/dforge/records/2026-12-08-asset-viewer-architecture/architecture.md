# Asset viewer — architecture record

**Written 2026-12-08** for requirements R1 and R2 of `docs/dforge/specs/2026-12-08-asset-viewer-design.md`.
**Status: approved by the owner on 2026-12-08.** The module map and the app repository path stand as written; the
changes of §4 are accepted; the 3D rendering decision is in §5 under "Decision".

## 1. Modules

No project is added under `src` (gate 2). Portable code goes into `Darkraise`, Windows code into `Darkraise.Win32UI`.

| Module | Assembly | Namespace and folder | Holds |
|---|---|---|---|
| Assets | `Darkraise` | `Darkraise.Assets`, `src/Darkraise/Assets/` | the catalogue (scan, classify, index, query, watch), the thumbnail service and its disk cache, the preview-provider seam |
| DDS | `Darkraise` | `Darkraise.Imaging.Codecs.Dds`, `src/Darkraise/Imaging/Codecs/Dds/` | `DdsCodec`, an `IImageCodec` added to `CodecRegistry.CreateDefault()` |
| Vector seam | `Darkraise` | `Darkraise.Imaging.Vector`, `src/Darkraise/Imaging/Vector/` | `ISvgRasterizer` and its request and result types; no implementation in core |
| Models | `Darkraise` | `Darkraise.Models`, `src/Darkraise/Models/` | model types, `IModelReader`, `ModelReaderRegistry`, and the sub-namespaces `.Gltf` (reader, GLB writer), `.Obj`, `.Fbx`, `.Animation` (clip sampling, skinning) and `.Rendering` (§5) |
| Audio | `Darkraise` | `Darkraise.Audio`, `src/Darkraise/Audio/` | `IAudioDecoder`, `AudioDecoderRegistry`, `.Wav`, `.Vorbis` (with the Ogg container), waveform peaks, `IAudioOutput`, and `AudioPlayer`, which drives a decoder into an output |
| Windows SVG | `Darkraise.Win32UI` | `Darkraise.Win32UI.Imaging`, `src/Darkraise.Win32UI/Imaging/Svg/` | `Direct2DSvgRasterizer` |
| Windows audio | `Darkraise.Win32UI` | `Darkraise.Win32UI.Audio`, `src/Darkraise.Win32UI/Audio/` | `MediaFoundationAudioDecoder` (MP3), `WasapiAudioOutput` |
| Controls | `Darkraise.Win32UI` | `Darkraise.Win32UI.Controls`, `src/Darkraise.Win32UI/Controls/` | `ThumbnailGrid`, the image inspector, `ModelView`, `WaveformView`, each with a demo entry |
| Sweep tool | (tests) | `tests/Darkraise.Assets.Sweep/` | one console tool with the verbs `manifest` (R5) and `sweep` (R6); not under `src`, not packed |
| The app | own repository | `D:\Repositories\Personal\darkraise-asset-viewer` | a Win32UI app on `DarkraiseApplication` and `DarkraiseScreen` that composes the controls and stores its state through the Settings module; nothing reusable lives there |

Dependencies point one way: Assets uses Imaging, Models and Audio through preview providers; Models uses Imaging for
textures (`CodecRegistry`, `PixelBuffer`); Audio and the DDS codec use only `Darkraise.IO`; nothing in core knows
Win32UI.

## 2. Seams

| Seam | Declared in | Implemented by | Selected through |
|---|---|---|---|
| `IAssetPreviewProvider`: turns one catalogue entry into a `PixelBuffer` of a requested size | `Darkraise.Assets` | image (through `CodecRegistry` with a target size), model (reader plus renderer), audio (waveform) and SVG providers in core | the thumbnail service's provider list, in order |
| `ISvgRasterizer`: rasterises an SVG document into a `PixelBuffer` and reports its size and the elements it does not support | `Darkraise.Imaging.Vector` | `Direct2DSvgRasterizer` in Win32UI now; the media programme's portable renderer later | `EngineOptions`, set by `UseWindowsImaging()` as the text backend is today |
| `IModelReader`: sniffs and reads one model format into a `Model` with its load report | `Darkraise.Models` | glTF, OBJ and later FBX readers in core | `ModelReaderRegistry.CreateDefault()`, shaped like `CodecRegistry` |
| `IAudioDecoder`: sniffs a format and opens a stream of interleaved 32-bit float samples that can seek | `Darkraise.Audio` | WAV and Vorbis in core; `MediaFoundationAudioDecoder` in Win32UI | `AudioDecoderRegistry`, with `AddWindowsAudio()` adding the Windows decoder behind the portable ones |
| `IAudioOutput`: plays pulled samples, with pause, volume and position | `Darkraise.Audio` | `WasapiAudioOutput` in Win32UI; a fake in tests | passed to `AudioPlayer` |
| `IModelRenderer`: draws a `Model` from a camera into a caller's `PixelBuffer` | `Darkraise.Models.Rendering` | the software renderer in core (the default); a Direct3D 11 renderer in Win32UI later (§5) | passed to the model preview provider and to `ModelView` |

`ModelView` shows a frame the way `ImageView` shows an image: BGRA pixels handed to
`IDrawingContext.DrawImageData`. The renderer runs off the UI thread and the control blits the newest finished frame,
so a slow frame never blocks input.

## 3. Rules every module follows

- **Untrusted input (gate 7).** Each reader and decoder takes a limits record with caller-settable caps (bytes,
  dimensions, vertex, index, node, joint, sample and nesting counts), checks each declared size against its cap before
  the allocation it sizes, checks the `CancellationToken` in every row, block or element loop, and fails only with a
  subclass of `Darkraise.Imaging.FileFormatException`. Models and Audio therefore reference that one exception type
  from the image engine; moving it to a neutral namespace would change a public type other code depends on and is not
  proposed.
- **Fuzzing (gate 4).** Each reader registers one fuzz target beside the image targets (`tests/Darkraise.Fuzzing`).
- **Documentation (gate 8).** Each new folder gets an `.editorconfig` that makes CS1591 an error and a README section
  whose sample is held by a test.
- **NativeAOT.** No reflection; JSON (glTF, the catalogue index if it is JSON) goes through `Utf8JsonReader` or a
  source-generated context.
- **Registration.** Each module has a `*Registration.cs` with `Add*` methods on `IServiceRegistry`; every type also
  works without the container.
- **Win32 imports** live in `Core/NativeMethods.<Dll>.cs`, one declaration per entry point.
- **Readers are stateless and safe to call concurrently**, like `IImageCodec`.

## 4. What the corpus says

A census of every GLB under the two project roots (1,612 readable, 3 unreadable) on 2026-12-08:

- Triangles per file: median 8,535, 90th percentile 26,960, maximum 6,280,074. One file exceeds 2,000,000.
- 959 files are rigged (66 joints at most); 48 carry animation clips; none has morph targets.
- Every primitive is a triangle list. Attributes: position, normal and one UV set almost everywhere; tangents in 39
  primitives; vertex colours and extra UV sets in 2.
- Textures are PNG (1,400) and JPEG (675), all embedded.
- The only extension used is `KHR_materials_specular` (986 files, optional). No Draco, no KTX2, no meshopt.

Proposed changes to the product spec from this, each needing the owner's yes:

1. **R41: drop morph targets.** No file uses them. A model that has them loads, renders undeformed, and says so in
   its load report.
2. **R35: reword the budget** as §5 proposes.
3. `KHR_materials_specular` is listed in the load report and otherwise ignored.

## 5. The 3D rendering decision (R2)

### Measurements

A throwaway spike (a GLB loader and a software rasteriser, about 600 lines, scalar code) ran on the dev host: Intel
Core i9-13900K (30 threads in use), .NET 10, Release, 60 frames of a full orbit at 1280×720 after 8 warm-up frames. It
transforms every vertex, bins triangles into 64-pixel tiles, rasterises a triangle id and depth per pixel, then shades
each pixel once (perspective-correct, bilinear texture with a mip level per triangle, one light). Skinning runs on the
CPU every frame.

| Model | Triangles | Median frame | 95th percentile |
|---|---|---|---|
| Rigged character, 66 joints, skinned each frame | 86,048 | 3.7 ms (273 fps) | 10.6 ms (95 fps) |
| Garden knife | 1,984,300 | 7.2 ms (138 fps) | 23.1 ms (43 fps) |
| Flower cart, the largest file | 6,280,074 | 43.9 ms (23 fps) | 51.0 ms (20 fps) |
| Flower cart at 640×360 | 6,280,074 | 28.8 ms (35 fps) | 35.6 ms (28 fps) |

A 256×256 thumbnail of the rigged character takes 4.3 ms on one thread; one of the flower cart takes about 26 ms on
30 threads. On the flower cart 8 threads give 19 fps and 1 thread gives 4: binning and rasterising 6.28 million
triangles are bound by memory traffic, not by core count.

The images were checked by eye and are correct (skinning, texturing, depth, culling).

What the spike leaves out, which a production renderer adds: near-plane clipping, a fill rule, anti-aliasing, normal
maps, alpha blending, linear-light shading. What it has not tried: vectorised edge tests and index reordering for
cache locality. Inference, not measurement: the additions cost more than the optimisations return on the largest
mesh, so 23 fps there is close to what a production version would give.

**Direct3D 11 was not measured.** R2 asks for that measurement when the software path misses 30 fps, which it does
on one file. Inference: a discrete GPU draws 6 million triangles at well over 30 fps, so a measurement would confirm
that Direct3D is faster and would not change what the choice turns on (below). The owner may still ask for it.

### Options

1. **Software rasteriser in core, with adaptive quality** (recommended). `Darkraise.Models.Rendering`, portable,
   multithreaded. While the camera moves, a mesh over 2,000,000 triangles renders at half resolution; when the camera
   stops, the view refines at full resolution with 2×2 supersampling. Thumbnails and golden images need no window and
   no GPU and run in the Linux CI job; the app and the tests use one code path; nothing is lost when a device is lost.
   Cost: the rasteriser is ours to write and tune, and effects beyond lit, textured surfaces (shadows, image-based
   lighting) cost CPU time.
2. **Direct3D 11 in Win32UI.** Fast on any mesh, and filtering, multisampling and richer shading are cheap. Cost: the
   renderer leaves core, so the "base and core code" for 3D becomes Windows-only; goldens run only on Windows, which
   CI runs on dispatch; Win32UI paints into a legacy Direct2D window target (ui-platform spec §1), and, by inference
   not yet tested, a Direct3D texture cannot be shared with it, so each frame would be read back to memory until the
   ui-platform programme changes the frame pipeline; Linux and macOS would later need a Vulkan and a Metal renderer.
3. **Both:** the software renderer for thumbnails and tests, Direct3D for the viewport. Two renderers to keep in
   agreement.

### Recommendation

Option 1. All but one of the 1,612 models run with a wide margin (138 fps at 2 million triangles), and the one
outlier stays interactive through adaptive quality. The render target seam of §2 is what callers see, so a Direct3D
renderer can be added behind it later without changing the control, the thumbnails or the app.

Proposed wording for R35 under option 1: *A model of up to 2,000,000 triangles renders at 30 frames per second or more
at 1280×720 on the dev host; a larger model keeps 30 frames per second while the camera moves by lowering resolution
and refines to full resolution when the camera stops.*

### Decision

The owner, 2026-12-08: one renderer interface, with the software renderer and its adaptive quality as the default in
core, then a Direct3D 11 renderer in Win32UI behind the same interface. That is option 3 with an order: the software
renderer and everything that uses it come first; the Direct3D renderer is its own epic at the end of M3 (R67) and
must agree with the software renderer on the golden scenes. `IModelRenderer` is the seam's name; the model view takes
a renderer and falls back to the software one when no Direct3D device can be created. Direct3D 11 was not measured
and does not need to be for this decision.

The spike's source is in the session scratchpad and is not kept: it is throwaway by R2.
