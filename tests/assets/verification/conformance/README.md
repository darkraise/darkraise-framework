# Conformance corpora

Each format's public test suite, with a native reference library's decode of every case. The portable suite decodes
every case through `CodecRegistry` and compares the result with the reference, every sample included (colour under zero
alpha too), under the format's tolerance row. The theory is `tests/Darkraise.Tests/Imaging/Conformance/ConformanceTests.cs`
(trait `Category=Conformance`, one row `<format>/<case id>` per case); the verdict logic is
`ConformanceRunner.Evaluate` in `tests/Darkraise.Imaging.Testing`.

## Layout

```
conformance/
  README.md                    this file (git)
  <format>/
    source.json                upstream URL, SHA-256, size, version, origin, licence, member glob (git)
    manifest.json              generated case list (git)
    cases/<case>.<ext>         the suite's files, unchanged (LFS)
    references/<case>.pam      the reference library's decodes (LFS)
```

`.gitattributes` puts `cases/**` and `references/**` in Git LFS; `source.json`, `manifest.json` and this file stay
text. `register.json` holds one asset per directory, `conformance.<directory>`, which states its gate;
`tolerances.json` holds the row `conformance/<format>` at depth 16.

A format may have several directories, `<format>` and `<format>-<suffix>`, each its own register asset and gate but
sharing the format's reference tool, build recipe and tolerance row (`generate.py`'s `FORMATS` entry names the
`tolerance` row and the `kind`, `decode` or `encode`). JPEG has three: `jpeg` (gate `commit`, in LFS), `jpeg-full`
(gate `nightly`, storage `generated`) and `jpeg-encode` (gate `commit`, in LFS). Gate 3
(`tools/gates/conformance_pending.py`) maps a directory to the codec folder of its own name when one exists, otherwise
to the folder named by the part before its first hyphen, so a change under `Codecs/Jpeg/` touches `jpeg` and
`jpeg-full`; a directory without `manifest.json` is not read by it.

**Generated storage.** A directory whose register asset has storage `generated` commits only `source.json` and
`manifest.json`; `.gitignore` excludes its `cases/` and `references/`. `generate.py <format> --materialize <dir>`
regenerates them into the host cache `${DARKRAISE_CORPUS_CACHE:-$HOME/.cache/darkraise-framework-corpus}/<format>/<sha256
of manifest.json>/` when that entry is absent, fails with `::error::<file> has sha256 <x>, the manifest says <y>` (exit
1) on any case or reference that differs from the manifest, then copies `cases/` and `references/` into `<dir>`. The
Linux job's step "Generate the nightly corpora" runs it for every `generated` asset in a `corpus=true` dispatch.

**Encode layout.** An encode directory (`jpeg-encode`) has `source.json`, `encode.json` (never `manifest.json`, so no
decode tool reads it), `cases/` (source PAM files, `P7`, `MAXVAL 255`, `TUPLTYPE GRAYSCALE` or `RGB`, and metadata
blocks) and `references/` (the reference encoder's `.jpg` files). `encode.json`: `schemaVersion` 1, the `reference`
block, `sources` (`file`, `sha256`), and `cases` sorted by `id`: `id`, `source`, `quality`, `subsampling` (`4:4:4`,
`4:2:2` or `4:2:0`; absent for a grayscale source), `mode` (`baseline`, `optimized` or `progressive`), `metadata`
(optional `exif`, `xmp`, `icc`, `iptc`, each a `cases/` file), `orientation`, `expected` (`references/<id>.jpg`) and
its `sha256`. A byte difference fails: encode cases have no `pending` field.

**PNG and APNG.** PNG has three directories, all gate `commit` in LFS: `png`, `png-apng` (decode) and `png-encode`
(encode). Both new ones share the reference tool `tools/conformance/apng_reference.c`, built by the recipe
`libpng-apng`: libpng 1.6.48 with `libpng-1.6.48-apng.patch`, statically, and `apngdis` 2.9, each pinned in
`source.json` `sources` by `url`, `sha256`, `licence` and an optional `mirror` (`png-encode` also pins its photograph).
`png-apng`'s cases come from `tools/conformance/apng_generate.py`: every colour type and depth with each dispose and
blend operation, the default image in and out of the animation, one `fallback-<defect>` case per defect of the closed
list, and the edge cases (`edge-1x1`, `plays-3`, `den-0`, `den-256`, `fuzz-worst`). An animated case's manifest
entry lists `frames` (one reference PAM per composited frame), `loopCount` and `delayTicks`; a fallback case has one
`reference` and `warnings: ["png.animation-ignored"]`. The generator cross-checks every case of 8 bits or less, and
the 16-bit `SOURCE` and binary-alpha `OVER` cases by high byte, against `apngdis`, and stops on a difference. Exit
rule: a case `apngdis` cannot read goes in `source.json` `excluded` with its reason and gets a hand-computed test in
`ApngDecodeTests`; a disagreement the PNG specification does not settle goes to the owner. `png-encode`'s
`encode.json` cases carry `source` (a frame prefix, `<source>-<i>.pam`), `format`, `options` (`colorType`,
`bitDepth`, `interlace`, `loopCount`), `delaysMs` for an animation, `metadata` and `orientation` for the metadata
source, `written` (the output's colour type, depth and `tRNS`), `sha256` and `hashMode` (`file`, or `inflated` to
hash each image-data run inflated); `apng_reference --check-encode` confirms every output decodes to its source in
libpng without a warning. `generate.py png-encode` builds `tools/conformance/png-encode-host` with `dotnet` to write
the managed outputs; regenerate it whenever a change under `Codecs/Png` changes output bytes.

**GIF.** GIF has two directories, both gate `commit` in LFS: `gif` (decode) and `gif-encode` (encode). Both share
the reference tool `tools/conformance/gif_reference.c`, built by the recipe `libnsgif-giflib`: libnsgif 1.0.0
(`gif_reference`, the browser-like oracle for composited frames) and giflib 5.2.2 (`gif_check`, raw indices and
metadata), each compiled with a direct `cc` and pinned in `source.json` `sources` by `url`, `sha256`, `licence` and an
optional `mirror`. `gif`'s cases come from `tools/conformance/gif_generate.py`: the Decision 7 probes (`d7-<row>-*`)
and the matrix (colour tables of 2 to 256 entries, sequential and interlaced heights, every disposal pair with and
without transparency, regions at the edges and outside the screen, code-size growth and mid-stream clears, versions,
loop fields, delays, XMP and ICC, and one damaged case per warning). An animated case lists `frames`, `loopCount` and
`delayTicks`; a damaged case lists its `warnings`; a file the decoder refuses is `outcome: "refuse"`. Every case
giflib can read is cross-checked against its raw indices, and the generator's own truth (`cases.json`) against
libnsgif's frame count, loop and delays. Exit rule: a case where the decoder differs from libnsgif on purpose (row (a)
by the owner's A32, the code sizes of row (g), the version bytes of row (i)) is listed in `source.json` `excluded`
with its reason and has a hand-computed test in `GifDeviationTests`; any other disagreement goes to the owner.
`gif-encode`'s `encode.json` lists its source files in `files` and, per case, `id`, `source`, `options`
(`quantizer`, `dither`, `maxColors`, `loopCount`, `palette`), `sha256` and `exact`; each output is
`references/<id>.gif`. `generate.py gif-encode` builds `tools/conformance/gif-encode-host` with `dotnet`, and every
output must be read by libnsgif and giflib without error, decode in libnsgif to the managed decoder's frames, decode
to its source's thresholded frames when `exact`, and return the metadata case's XMP and ICC as written. Regenerate it
whenever a change under `Codecs/Gif` changes output bytes.

**DDS.** DDS has two directories, both gate `commit` in LFS, written by `tools/conformance/dds_generate.py` (seeded;
`--check` regenerates into a temporary directory and compares every case and reference byte for byte). The reference
is Pillow 12.1.1, which reads only a file's first image and few DXGI formats, so each sub-image is referenced through
an equivalent single-image file: the same block or pixel bytes under a header Pillow reads (a DXGI pixel format it
does not read goes through the legacy bit-mask header naming the same bytes, an sRGB block format through its UNORM
twin). A case with more than one sub-image lists them in `subImages`, which also checks the codec's walk over mips,
cube faces, array items and volume slices. `dds` holds what Pillow decodes as the codec does (every BC1 to BC5 and
BC7 mode, legacy FourCCs and masks, 8-bit DXGI formats, sizes not a multiple of 4, mip chains, cubes, a partial cube,
arrays, a cube array, volumes and three refusals) at zero tolerance; `dds-rounding` what they round differently, BC6H
(Pillow truncates each half to 8 bits) and legacy masks narrower than 8 bits (Pillow floors, the codec rounds), within
two 8-bit steps. Exit rule: a case Pillow decodes wrongly goes in `dds/source.json` `excluded` with its reason and has a
hand-computed test in `DdsCodecTests` (signed BC6H and reserved BC7); so do the 16-bit, half and float formats Pillow
does not read.

**TIFF.** TIFF has two directories: `tiff` (gate `commit`, in LFS, under 15 MB) and `tiff-full` (gate `nightly`,
storage `generated`). Both share `tools/conformance/tiff_reference.c`, built by the recipe `libtiff`: libtiff 4.7.1
with zlib 1.3.1 (pinned too, so that Deflate cases are the same bytes on every host) and the JPEG corpus's
libjpeg-turbo 3.1.4.1, all static (`generate.py tiff --build-only` prints the tool). `tools/conformance/tiff_generate.py`
writes `tiff`'s matrix through the tool's `--write` form (a page spec of `key value` lines and raw sample rows), edits
the written file's directory or segment bytes for what libtiff does not write (damaged fax, JPEG and other segments, a
damaged second directory, every refusal), and adds the `depth/` pictures of pics-3.8.0 (public domain) and libtiff's
`test/images` of at most 300,000 pixels; `tiff-full` holds the other pictures (no licence stated) and the larger test
images, regenerated from the pinned archives. The tool decodes every directory of the main chain through
`TIFFReadEncodedStrip` or `TIFFReadEncodedTile`, one call per segment into a zeroed buffer (chunky YCbCr JPEG with
`JPEGCOLORMODE_RGB`), keeps a failed fax segment's lines, refuses on any other failed segment, and maps the stored
samples as the codec delivers them (D3 of the TIFF plan): `references/<id>.pam` is rgba16 for gray, RGB, palette and
YCbCr (premultiplied alpha made straight as `PixelConverter` does it), `TUPLTYPE CMYK` for CMYK and `TUPLTYPE LAB`
(`DEPTH 3`, `MAXVAL` 255 or 65535, the codec's Lab encoding) for Lab, both compared in the decoded native format;
`references/<id>.f32` holds float and 17 to 32-bit samples as Float32 rows (`width`, `height`, `channels`), a Float16
decode widened exactly before the comparison. Every `decode` row carries `pixelFormat`, `referenceSha256` and its
`groups`; a matrix row also carries `warnings` (`tiff.fax-damaged`, `tiff.jpeg-damaged`, `tiff.directory-damaged`, each
once). A multi-page file of gray, RGB and palette pages is a `frames` row with `frameSizes` and `frameSha256`. A matrix
case must get the outcome, the libtiff diagnostics and the damage it was built for, and before anything is written
every class `TIFFReadRGBAImageOriented` reads (gray of 1 to 16 bits, palettes of 1 to 8 bits, RGB of 8 and 16 bits, CMYK
of 8 bits, YCbCr in seven subsamplings) is compared with that reader, within 1 of 255 (0 for palettes).
`TiffCorpusFloorTests` holds `tiff` to a case for every group the plan names. Three libtiff behaviours shape the
matrix: it writes a damaged second segment for 12-bit JPEG with JPEGTables, so the 12-bit cases hold complete
streams; it takes a single uncompressed strip's byte count that is zero, too small or past the file as bogus and
derives it, as for a missing one; it reads SampleFormat 4 as unsigned. No `decode` row is `pending`; a row was marked
on the frozen register's TIFF row (`docs/dforge/registers/2026-11-24-m5-pdf-write-tiff.md#3`) until the codec read it.

**JBIG2.** JBIG2 has two directories of values corpora: `jbig2` (gate `commit`, in LFS, 296 rows in 2 MB) and
`jbig2-full` (gate `nightly`, storage `generated`, 45 files of 117 scanned pages). `tools/conformance/jbig2_generate.py`
writes both. `jbig2` holds SerenityOS's JBIG2 test files (`suite-*`: every coding procedure, each file the same 399x400
bitmap, and the datastream of T.88's Annex H), pages jbig2enc writes, files of `jbig2_writer.py` for what the suite
leaves out (`generic-*`, `refine-*`, `halftone-*` and `text-*` at widths about a byte and with moved adaptive pixels,
`clip-*` for regions past every side of the page under each operator, `operator*-not-overridden`, stripes, and pages out
of order), thirteen images as a PDF holds them (`embedded-*`: a `.page` stream and, for five, a `.globals` one, both
without a file header; three name another page in a segment, which decoders of a PDF pass over) and 29 files a decoder
refuses. `jbig2-full` holds the UBC suite's and Apache PDFBox's scanned pages, which
state no licence: `generate.py jbig2-full --materialize <dir>` fetches them by the pins of its `source.json`.
A `cases.json` row lists each page's size and the SHA-256 of its packed rows, 1 black (the tolerance row
`conformance/jbig2` is 0), and the page's `witnesses`: PDFium must reproduce every page, and the file's source bitmap,
jbig2dec or poppler's `pdfimages` must agree. In the files where PDFium departs from T.88 the row's note says so, the
page is the source bitmap and poppler must reproduce it. A `refuse` row names the failure instead (`malformed`,
`unsupported` or `limit` at the default `DecodeLimits`). `Jbig2ConformanceTests` runs every row through the registry,
and the embedded ones, which have no signature, through the decoder's internal entry.

**TIFF encode.** `tiff-encode` (gate `commit`, LFS) is laid out as the simple formats' encode corpora are (below):
`source.json` (the photograph's pin, and `referencePin` `tiff`, whose `libtiff` recipe builds the reader), `encode.json`
and `sources/`, with no output stored. Its cases encode each of `TiffCodec`'s ten formats in each `TiffCompression`, the
three gradient sizes as `Rgb8`, a 256x257 source that fills two 256 KiB strips as `Rgba8` and three as `Rgba16`, and the
photograph with an ICC profile in LZW and Deflate. `tiff_reference` must read every output as one page with no libtiff
message (no `diag` line) and give the managed decoder's pixels, and every case is exact. A Deflate case's `hashMode` is
`inflated`: its hash is the SHA-256 of its strips inflated, in order, because zlib's output depends on the runtime; every
other case hashes the file. `generate.py tiff-encode` writes the directory in place, through `simple-encode-host`.

**JPEG 2000.** JPEG 2000 has three directories: `jpeg2000` and `jpeg2000-encode` (gate `commit`, in LFS) and
`jpeg2000-t803` (gate `nightly`, storage `generated`). `tools/conformance/jpeg2000_build.py` builds the references at the
pins of `jpeg2000/source.json`: OpenJPEG 2.5.4 as `opj_compress`, `opj_decompress` and `jpeg2000_reference` (from
`jpeg2000_reference.c`), and OpenJPH 0.33.0 as `ojph_compress`, which writes the high throughput cases. It compiles
OpenJPEG without the `-ffast-math` its own CMake sets, so its lossy samples and files do not depend on the compiler or
the instruction set, and the codec is held to them exactly (tolerance 0). `tools/conformance/jpeg2000_generate.py`
writes all three; `generate.py jpeg2000`, `jpeg2000-encode` and `jpeg2000-t803` call it.

`jpeg2000` holds 193 rows made from seeded pictures, 181 that decode and 12 that are refused, with two files beside the
manifest: `components.json` (265 decodes to integer planes: whole, reduced, windowed and with the palette unapplied, a
SHA-256 per component, and 66 reduced decodes as pixels) and `vectors.json` (313 single code-blocks and wavelet planes,
recorded from OpenJPEG's own calls). A file is damaged, refused or given an unusual marker by editing the encoder's
output. Two kinds of case are not what one tool wrote or read alone: no free encoder writes high throughput refinement
passes, so the generator adds seeded ones to OpenJPH's streams (`refined`), and OpenJPEG leaves high throughput blocks
out of a windowed decode, so the expected window is cut from its whole decode, which the other cases' windows must equal.

`jpeg2000-encode` has no output stored: `encode.json` gives 88 sets of `opj_compress` arguments over the eight pictures of
`sources/` and the SHA-256 of the file each must give.

`jpeg2000-t803` is the 57 codestreams of ITU-T T.803 in OpenJPEG's test data and 4 high throughput ones, pinned file by
file in its `source.json`. Their notice allows conformance testing and nothing else, so no file of it, and no picture
decoded from one, is committed or uploaded: `.gitignore` leaves `cases/` and `references/` out, and the manifest holds
hashes. Given the standard's own reference pictures (`--t803 <cases> --baseline <references>`) the generator also checks
OpenJPEG against the class 1 limits of T.803.

**glTF.** `gltf` is the model reader's set, not an image corpus: it has no `manifest.json`, so no image tool or gate 3
reads it, and it is in plain git (gate `commit`, under `models/`, which `.gitattributes` keeps byte for byte). It holds
23 cases from Khronos glTF-Sample-Assets at a pinned commit, copied unchanged with each model's `LICENSE.md`:
`.gltf` with external files, embedded data URIs and `.glb`, sparse accessors, interleaved buffers, strips and fans next
to points and lines, multiple UV sets, vertex colours, textures, and files with skins, morph targets, animations and
cameras, step, linear and cubic-spline clips (`InterpolationTest`) and a skinned joint hierarchy (`RiggedFigure`,
`SimpleSkin`); `Box/glTF-Draco` requires an unsupported extension and must be refused naming it. `source.json` records the
commit, each model's licences and each file's SHA-256; `expected.json` holds per case the counts (nodes, meshes,
triangle primitives, vertices, triangles, materials, textures, images, UV sets, coloured primitives), the positions'
bounds and the load note kinds, and for each model with clips its reference poses (every node's world transform and the
skinned primitives' deformed bounds at eight times per clip, compared within `poseTolerance`), which
`tools/assets/gltf_conformance.py` computes from the glTF JSON and buffers as the specification reads them, never from
the reader. `--fetch` downloads the models again, no flag rewrites `expected.json`, `--check`
compares both with the files. The theory is `tests/Darkraise.Tests/Models/GltfConformanceTests.cs`.

**FBX.** `fbx` is the FBX reader's set, without a `manifest.json`, in plain git (gate `commit`); FBX has no reference
library to ship, so it holds two kinds of case, all made by `tools/assets/fbx_conformance.py --generate` with no
third-party content. `blender/<case>/` holds thirteen scenes Blender builds (`tools/assets/fbx_blender_scenes.py`: a cube,
concave and convex n-gons, a three-level hierarchy with non-uniform scale, two materials, float vertex colours, two UV
sets, a drawn texture embedded and beside the file, a normal map, a transparent emissive material, Z-up axes, a mesh
shared by two objects, and a column skinned to a two-bone armature with two actions baked per frame), each exported as
`<case>.fbx` and `<case>.glb`; the FBX must read as the glTF reader reads the
GLB: every vertex in world space with its normal, UVs and colour, the surface area per material, each node's origin,
the materials' factors, alpha mode and texture slots, and the base colour image's pixels; the skinned
scene's deformed vertices must match the GLB's at five times of each action (the GLB's clip starts at Blender's first
frame, the FBX clip at 0). Node frames are not compared,
since Blender writes an FBX node in its own axes and a glTF node in glTF's. `generated/<case>.fbx` are files the script
writes for what Blender never writes (pivots and offsets, pre- and post-rotation, the six rotation orders, an inactive
rotation, a geometric transform, Z-up axes in centimetres, 64-bit offsets with compressed arrays, and an animation
with cubic keys by slope and by weight, held and held-next keys, a pivot with pre-rotation, a 50% override layer, an
additive layer and a muted one); `expected.json` holds each named node's world matrix, each mesh's world positions and
the animation's node worlds at eleven times, computed in the script from the FBX SDK's formula in
column-vector form, within `tolerance`. `source.json` records Blender's version, both scripts' SHA-256 and each
file's; `--check` compares the files and recomputes `expected.json`. Blender writes timestamps, so a regenerated FBX
differs in bytes. The theory is `tests/Darkraise.Tests/Models/FbxConformanceTests.cs`.

**Vorbis.** `vorbis` is the audio decoder's set, also without a `manifest.json`, in LFS (gate `commit`). Its eight cases
are Ogg Vorbis files libvorbis encodes, through libsndfile, from signals `tools/assets/vorbis_conformance.py` makes
(mono to six channels, 8 to 48 kHz, lowest to best quality, transients for block switching, a silence gap, an odd
length); `references/<case>.f32` is libvorbis's decode of each, interleaved little-endian floats. `source.json` records
the library versions and each case's rate, channels, frames and SHA-256s; `--check` compares them with the files. A case
passes when it decodes to the reference's frame count with every sample within 2^-15
(`tests/Darkraise.Tests/Audio/VorbisConformanceTests.cs`).

**Simple formats: encode.** `bmp-encode`, `ico-encode`, `tga-encode`, `pnm-encode` and `qoi-encode` (gate `commit`,
LFS) each hold `source.json`, `encode.json` and `sources/`: generated `RGB_ALPHA` PAM files (`MAXVAL` 255, or 65535
for a 16-bit source), raw little-endian float rows (`.f32`) for PFM and one ICC profile. No output is stored, only
its hash. `encode.json`: `schemaVersion` 1, `format`, the `reference` block, `sources` (`name`, `file`, `width`,
`height`, and `channels` for a float source) and `cases` sorted by `id`: `id`, `codec` (`ico` or `cur`, in
`ico-encode` only), `sources` (one name a frame; several only for an icon), `frameFormat` (the `PixelFormat` the
source is converted to; a gray format takes the red channel), `options` (the encoder options by name, enum members as
their names), `icc`, `sha256` and `exact` (the output decodes back to its frames). `generate.py <format>-encode`
writes the directory in place: it builds `tools/conformance/simple-encode-host` with `dotnet`, which encodes each case
through `SimpleEncodeCorpus.Encode` (the call the conformance theory makes) and writes the managed decode of each
output beside it. The format's reference tool must then read every output and give the managed decoder's pixels (a
`Rgb555` or `Rgb565` BMP on the stored bits, list B (h); a PFM through `pfmtopam`), an `exact` case must decode to
its frames, and a QOI output must equal `qoi_reference --encode` byte for byte (the tool writes colourspace 0, so
the byte is set for a linear case before the comparison). `--verify` repeats these checks on a fresh encode whose
hash must be the recorded one. libnsbmp refuses an icon entry of 48 bytes, so no icon case is smaller than 16 pixels.
Regenerate a corpus whenever a change under its codec's folder changes output bytes.

### GIF: Decision 7 record

libnsgif 1.0.0 decides every row of the GIF spec's Decision 7 (`docs/dforge/specs/2026-12-03-gif-codec-design.md`):
the decoder implements this record as written, so `conformance/gif` compares at zero tolerance. The record is
`tools/conformance/gif_decision7.json`, written from the probes of `tools/conformance/gif_generate.py --probes`
(ids `d7-<row>-<what>`, each run through `gif_reference`) and from libnsgif's source. A case the decoder answers
differently on purpose (an `excluded` verdict, or an owner ruling) is listed in `gif/source.json` `excluded` with
its reason and gets a hand-computed test. Rows (b), (g), (i), (l) and (m) were ruled on 2026-12-04 (ruling seat,
approved by the owner); their Expected column states the ruled answer.

| Row | Expected (spec Decision 7, as ruled) | libnsgif 1.0.0 | Source | Verdict |
| --- | --- | --- | --- | --- |
| (a) | Dispose to background (2) clears the disposed frame's region to transparent (0, 0, 0, 0), as browsers do (owner, A32); a case where libnsgif uses the background colour is excluded | Before frame i, disposal 2 of frame i - 1 clears that frame's region, clipped to the canvas: to (0, 0, 0, 0) when frame i - 1 has the transparency flag; otherwise to the background colour, opaque: the global table's entry at the background index when a global table exists and the index is inside it, else the global table's entry 0, and with no global table black (0, 0, 0, 255). A frame whose origin is at or past the canvas edge clears nothing. Probes: d7-a-trans clears to (0, 0, 0, 0), d7-a-notrans-global to the background entry, d7-a-notrans-noglobal to black | `src/gif.c:nsgif__restore_bg` | excluded |
| (b) | Ruled 2026-12-04 (ruling seat, owner-approved): follow libnsgif: before frame i, disposal 3 of frame i - 1 restores that frame's clipped region to the pixels it held just before frame i - 1 was drawn, (0, 0, 0, 0) for frame 0; disposal 4 is read as 3; 0, 1, 5, 6 and 7 leave the canvas; no warning (spec first answer: 3 on frame 0 and 4-7 treated as none) | Disposal 3 restores the whole canvas as it stood before the disposed frame was drawn (after its predecessor's disposal was applied), so disposal 3 on frame 0 restores the starting canvas, all (0, 0, 0, 0) (d7-b-previous-first). Disposal 4 is read as 3, the restore quirk of nsgif__parse_extension_graphic_control (d7-b-disposal-4 restores). Disposals 0, 1, 5, 6 and 7 leave the canvas as it is | `src/gif.c:nsgif__update_bitmap` | as expected |
| (c) | A logical screen with a zero side, or of a size libnsgif special-cases: the canvas the first frame's extent settles | A logical screen with a zero side, wider or taller than 2048, or exactly 640x480, 640x512, 800x600, 1024x768, 1280x1024 or 1600x1200 is replaced by 1x1 before the walk (both sides, even when only one is zero); the first frame then grows it as row d1 says, so the canvas is (max(1, x + w), max(1, y + h)) of the first frame (d7-c-zero-width and d7-c-zero-height: 4x3 from a 3x2 frame at (1, 1); d7-c-tiny-screen: 3x2) | `src/gif.c:nsgif_data_scan` | as expected |
| (d1) | A first frame partly or wholly outside the logical screen, and every frame of an 87a file whose first frame is not the screen: the canvas grows to cover the first frame | Each image descriptor read while no frame has been counted grows the canvas to (max(width, x + w), max(height, y + h)); the version plays no part, so a first frame inside the screen leaves the screen as the canvas (d7-d1-first-outside: 5x5 from a 4x4 screen; d7-d1-87a-not-screen: the 6x6 screen) | `src/gif.c:nsgif__parse_image_descriptor` | as expected |
| (d2) | A later frame outside the canvas: clipped | A later frame is clipped to the canvas; one whose origin is at or past the canvas edge draws nothing | `src/gif.c:nsgif__decode_complex` | as expected |
| (d3) | A frame with a zero side: draws nothing | A frame with a zero width or height is counted (its delay and disposal apply) and draws nothing; its LZW data is not read | `src/gif.c:nsgif__decode_complex` | as expected |
| (e) | A frame with no colour table (no local and no global): libnsgif's default table | With no global table, a frame without a local table uses a 256-entry table whose entry 0 is black (0, 0, 0, 255), entry 1 white (255, 255, 255, 255) and every other entry (0, 0, 0, 0), drawn like any colour (d7-e-no-table: black, white, then two pixels written as (0, 0, 0, 0)) | `src/gif.c:nsgif_data_scan` | as expected |
| (f) | A pixel index or a transparent index past the colour table's size: libnsgif's rule, silent | Tables are read into two 256-entry arrays that start all (0, 0, 0, 0): the global array, of which only the global table's entries are written, and one local array shared by every frame, into which each local table's entries are written over the earlier ones. An index past the frame's table draws the array's entry and is written, not skipped: (0, 0, 0, 0) from the global array; from the local array, the entry a previous frame's larger local table left there (frames are decoded in order), else (0, 0, 0, 0) (d7-f-index-past). A transparent index past the table still leaves its pixels as they were (d7-f-transparent-past) | `src/gif.c:nsgif__parse_colour_table` | as expected |
| (g) | Ruled 2026-12-04 (ruling seat, owner-approved): keep the spec: a code size outside 1-8 leaves the frame's region as it was, one gif.corrupt-frame-data, later frames decode; 1-8 go to LzwDecoder unchanged. Code sizes 0, 9-11 (libnsgif decodes them), 12 or more (libnsgif drops the frame and every later one) and 1 (libnsgif, giflib and LzwDecoder widen codes at different codes) are excluded with hand-computed tests; the generator writes no case at code size 1 | Code sizes 0 to 11 decode (excluded where outside 1-8): 0 reads 1-bit codes, clear 1 and end 2, so only literal 0 and clear can be written (d7-g-code-size-0 draws index 0); 9 to 11 decode with clear 2^size (d7-g-code-size-9 to -11 draw their indices). A code size of 12 or more ends the walk at that frame: the frame and every later frame are dropped, and a first frame so dropped leaves no frame, so the file is refused (d7-g-code-size-12 and -255: one frame). Inside 1-8, the code width grows only when the table entry just added has index 2^width - 1 (src/lzw.c:lzw__decode), which never happens at code size 1 (first free entry 4): its codes stay 2 bits wide, where giflib widens them after the first code after a clear and LzwDecoder after the second | `src/gif.c:nsgif__parse_image_data` | excluded |
| (h) | An LZW stream that ends before the region is full or holds an invalid code: the rest of the region left as it was, gif.corrupt-frame-data; data past the end code or past the region: ignored, silent | Decoding stops at an end code, a zero-length sub-block, the end of the data, a code greater than the next table entry, or a first code after a clear that is not a literal; every index produced before it is drawn, the rest of the region stays as it was, and later frames decode (d7-h-early-end, d7-h-invalid-code). Indices past the region and anything after the end code are ignored (d7-h-data-past-end) | `src/gif.c:nsgif__decode_complex` | as expected |
| (i) | Ruled 2026-12-04 (ruling seat, owner-approved): follow libnsgif: a header is accepted when it starts GIF8; the two version bytes are not checked and change nothing; silent, so the decoder never throws UnsupportedFormatException (spec first answer: refused with UnsupportedFormatException) | nsgif_data_scan calls nsgif__parse_header with strict false, which checks only the GIF signature: any three version bytes are accepted and the file decodes as any other (d7-i-version-88a and -90a decode their frame) libnsgif checks only the three bytes GIF, so d7-i-version-90a (GIF90a) decodes there; the decoder requires GIF8 (A6) and the case is listed in gif/source.json excluded. | `src/gif.c:nsgif__parse_header` | as expected |
| (j) | An unknown block introducer: the walk stops there, gif.unknown-block | After a frame's extensions, a byte other than the image separator 0x2C stops the walk with the frames already counted; no later frame is read (d7-j-unknown-block: one frame). A walk stopped before any frame leaves no frame, so the file is refused | `src/gif.c:nsgif__parse_image_descriptor` | as expected |
| (k) | The NETSCAPE2.0 and ANIMEXTS1.0 loop field: plays n + 1 times for a count n of 1 or more (Decision 8); record what loop_max means | loop_max is the number of plays: 1 with no loop block, 0 (forever) for a stored count of 0, n + 1 for a stored count n of 1 or more, which is Decision 8's LoopCount; NETSCAPE2.0 and ANIMEXTS1.0 alike, read only when the first sub-block is 3 bytes long with id 1, the last such block read winning. nsgif_frame_info_t.delay is the stored centiseconds of the frame's graphic control extension, with no floor (the 2 cs minimum and 10 cs default apply only to nsgif_frame_prepare's delay); a frame with no graphic control extension reports 10, where Decision 9 reports 0. loopMax: none 1, 0 0, 1 2, 3 4; delayIsStored true | `src/gif.c:nsgif__parse_extension_application` | as expected |
| (l) | Ruled 2026-12-04 (ruling seat, owner-approved): follow libnsgif: a pending state (delay 0, disposal 0, no transparent index) starts at the header and after each image; each complete graphic control extension before the next image replaces delay and disposal (4 stored as 3) and sets the transparent index when its flag is set, never clearing it; plain-text, comment, application and unknown extensions are skipped and leave the state; the image takes it; one after the last image is dropped; no warning (spec first answer: ignored) | Every graphic control extension before an image descriptor applies to that image, whatever extensions lie between, a plain-text extension included (d7-l-plain-text: the frame takes the delay of the extension before the plain text): each sets the delay and disposal, and one with the transparency flag sets the transparent index, which a later extension without the flag does not clear (d7-l-gce-no-image: the second frame draws nothing because the first extension's transparent index 1 holds). One after the last image is ignored. Plain-text, comment and unknown extensions are skipped and draw nothing | `src/gif.c:nsgif__parse_extension_graphic_control` | as expected |
| (m) | Ruled 2026-12-04 (ruling seat, owner-approved): follow libnsgif, each end one gif.truncated ending the walk: a loop block's count takes effect once its 17 bytes (label to count) are read, so a block cut after them keeps it, one cut inside them is dropped, and a cut XMP or ICC block keeps nothing; inside a local table the frame does not exist; an image with a complete descriptor and table is a frame only when at least three more bytes follow (code size, first length byte, one byte), otherwise it does not exist and its pending graphic control state is dropped (no frame at all is MalformedFileException); inside the data the frame exists and only complete sub-blocks are decoded (spec first answer: the extension dropped, and a frame cut before its code size kept) | Inside an extension: the extension is dropped, except that a loop block whose 3-byte loop sub-block is complete has already set loop_max (d7-m-in-extension: loop_max 4). Inside a local table: the frame does not exist (d7-m-in-local-table). After the local table, with two or fewer bytes left (the code size byte, the first sub-block length byte): the frame does not exist (d7-m-before-code-size: one frame), because nsgif__parse_image_data returns before counting any data and nsgif_data_complete shows a cut frame only when some data was counted; an image whose code size byte is the trailer 0x3B with at least three bytes left, or whose last two bytes are its code size and 0x3B, is no frame either. With at least three bytes after the local table: the frame exists and draws what its complete sub-blocks decode; the bytes of a final partial sub-block are not decoded (src/lzw.c:lzw__block_advance), a complete final sub-block is (d7-m-in-data and d7-m-partial-sub-block draw the same first row). No later frame is read | `src/gif.c:nsgif_data_complete` | as expected |

### WebP: Ruling 17 record

libwebp 1.6.0 decides every row of the WebP spec's Ruling 17 (`docs/dforge/specs/2026-12-05-webp-codec-design.md`): the
decoder implements this record as written, so `conformance/webp` compares at zero tolerance. The record is
`tools/conformance/webp_ruling17.json`, written from the probes of `tools/conformance/webp_generate.py --probes` (ids
`r17-<row>-<what>`, each run through `webp_reference`, with `--incremental` for a still of row (l)) and from libwebp's
source; its `outcomes` hold each probe's exit status, frame count and `last_y`. A case the decoder answers
differently on purpose (an `excluded` verdict: every damaged animation libwebp refuses) is listed in
`webp/source.json` `excluded` with its reason and gets a hand-computed test. A row with verdict `owner` differs from
the spec's expected answer and waits for the owner's ruling; rows (c) and (o) were ruled on 2026-12-06 to follow
libwebp, and their expected answers now state the ruling.

| Row | Expected (spec Ruling 17) | libwebp 1.6.0 | Source | Verdict |
| --- | --- | --- | --- | --- |
| (a) | the RIFF size odd: decodes; larger than the file: a truncation (a still decodes what WebPIDecode outputs); smaller than the file: the bytes past it ignored | an odd RIFF size equal to the file decodes; a RIFF size 100 bytes past the file is VP8_STATUS_NOT_ENOUGH_DATA for WebPDecode, and WebPIDecode decodes every row (last_y 48) because the image chunk is complete; 8 bytes past the RIFF size are ignored by a still and by an animation. | `src/dec/webp_dec.c:ParseRIFF; src/dec/idec_dec.c:WebPIDecGetRGB; src/demux/demux.c:ReadHeader` | as expected |
| (b) | an odd chunk is followed by its pad byte; a missing final pad byte is tolerated | an odd XMP chunk with its pad decodes and keeps the XMP; the last chunk odd with its pad byte missing (RIFF size without it) decodes. | `src/demux/demux.c:StoreChunk; src/dec/webp_dec.c:ParseOptionalChunks` | as expected |
| (c) | an unknown chunk at the top level, or inside an ANMF after its bitstream: skipped; inside an ANMF before its bitstream: the file refused, as libwebp refuses it (owner ruling 2026-12-06) | an unknown top-level chunk is skipped; inside an ANMF, an unknown chunk after the bitstream (RFC 9649's place) is skipped, but one before the bitstream ends StoreFrame's loop with no image stored and the demuxer then refuses the file (demux failed). | `src/demux/demux.c:StoreFrame; src/demux/demux.c:IsValidExtendedFormat` | as expected |
| (d) | libwebp's demuxer's verdict | alpha flag without ALPH, ALPH without the alpha flag and ICC flag without ICCP: the still decodes; animation flag without ANIM or ANMF (an image chunk at the top level): demux failed; ANMF without the animation flag: the file is a still with no image chunk, VP8_STATUS_NOT_ENOUGH_DATA. | `src/demux/demux.c:ParseVP8XChunks; src/demux/demux.c:IsValidExtendedFormat; src/dec/webp_dec.c:ParseHeadersInternal` | as expected |
| (e) | refused | VP8_STATUS_BITSTREAM_ERROR: the VP8X canvas must equal the image's size. | `src/dec/webp_dec.c:ParseHeadersInternal` | as expected |
| (f) | libwebp's verdict | a frame partly or wholly outside the canvas: demux failed; a zero side cannot be written (ANMF sides are stored minus one, bitstream sides likewise), so no probe exists for it. | `src/demux/demux.c:CheckFrameBounds; src/demux/demux.c:IsValidExtendedFormat` | as expected |
| (g) | ALPH with a VP8L image: ignored; an unknown compression or filter value: libwebp's verdict | ALPH beside VP8L is ignored and the VP8L alpha decodes; an ALPH header with method 2 or 3, pre-processing 3 or reserved bits 3 makes ALPHInit fail, which VP8 decoding reports as VP8_STATUS_OUT_OF_MEMORY ('Could not decode alpha data.'): the file is refused; the filter field's four values are all defined. | `src/dec/alpha_dec.c:ALPHInit; src/dec/frame_dec.c:FinishRow; src/dec/webp_dec.c:ParseHeadersInternal` | as expected |
| (h) | UnsupportedFormatException for a VP8 inter frame, a VP8 version above 3 and a VP8L version other than 0 | all three are refused with VP8_STATUS_BITSTREAM_ERROR (VP8GetInfo returns 0 for a non-key frame or a profile above 3; VP8LCheckSignature/ReadImageInfo reject a version other than 0): libwebp refuses each file, and the exception class is the decoder's classification of that refusal. | `src/dec/vp8_dec.c:VP8GetInfo; src/dec/vp8l_dec.c:ReadImageInfo` | as expected |
| (i) | the first ICCP, EXIF, XMP or ANIM kept | WebPDemuxGetChunk(…, 1) returns the first of duplicate ICCP, EXIF and XMP chunks; of two ANIM chunks the first sets the loop count (3, not 5) and the second is stored as an unknown chunk. | `src/demux/demux.c:ParseVP8XChunks; src/demux/demux.c:WebPDemuxGetChunk` | as expected |
| (j) | an EXIF chunk starting Exif\0\0 loses those six bytes in ImageInfo.Exif | the demuxer returns the EXIF payload unchanged, prefix included, and decodes the pixels; libwebp never parses EXIF, so the stripping is the decoder's own rule and no pixel differs. | `src/demux/demux.c:WebPDemuxGetChunk` | as expected |
| (k) | the first frame's blend and dispose flags apply as stored; a duration of 0 is reported as 0 | a first frame with blend and dispose set decodes all three frames (blending onto the transparent canvas, disposing before frame 2); a duration of 0 is reported as 0. | `src/demux/anim_decode.c:WebPAnimDecoderGetNext` | as expected |
| (l) | a still decodes the rows WebPIDecode reports at the cut, or is refused when its headers are incomplete; an animation keeps its complete frames (Decision 6) | a still cut inside the RIFF header, VP8X, ICCP, ALPH or the VP8 frame header gives no output (VP8_STATUS_SUSPENDED with no picture: refused); cut inside VP8 or VP8L data WebPIDecGetRGB reports last_y as recorded under lastY; every cut animation is refused by WebPDemux (demux failed), so those cases are excluded with hand-computed tests (Ruling 17's closing paragraph: every damaged animation). lastY: r17-l-still-vp8-half 7, r17-l-still-vp8-last 48, r17-l-still-vp8-quarter 0, r17-l-still-vp8l-half 16, r17-l-still-vp8l-last 48, r17-l-still-vp8l-quarter 0 | `src/dec/idec_dec.c:WebPIDecGetRGB; src/demux/demux.c:IsValidExtendedFormat; src/demux/anim_decode.c:WebPAnimDecoderNew` | excluded |
| (m) | a still whose complete chunk holds a short bitstream or an invalid code is refused; a VP8 partition whose last boolean needs its final byte decodes as libwebp's VP8BitReader reads it | a short VP8L, an invalid VP8L code-length code, a short VP8 and a partition 0 size past the chunk are refused (BITSTREAM_ERROR or NOT_ENOUGH_DATA); the token partition of the probe still decodes with its last 1, 2 or 3 bytes removed and is refused (NOT_ENOUGH_DATA, 'Premature end-of-file') from 4 removed bytes: VP8LoadFinalBytes feeds one zero byte past the end before eof_ is set; an animation whose frame 1 holds an invalid VP8L code is refused as a whole (BITSTREAM_ERROR), where Ruling 18 delivers the frame with webp.corrupt-frame-data, so that case is excluded. | `src/utils/bit_reader_utils.c:VP8LoadFinalBytes; src/dec/vp8_dec.c:ParseFrame; src/dec/vp8l_dec.c:ReadHuffmanCodes; src/demux/anim_decode.c:WebPAnimDecoderGetNext` | excluded |
| (n-still) | the pixels decode; the chunk after the image and everything after it are dropped; metadata before it kept | a still followed by an overrunning EXIF chunk, 3 stray bytes or a malformed chunk header decodes; metadata before the image is kept (WebPDecode never reads past the image chunk). | `src/dec/webp_dec.c:ParseHeadersInternal` | as expected |
| (n-anim) | an ANMF overrunning the RIFF size is a cut frame; an overrunning or stray chunk after the last frame is dropped (pre-ruled excluded if libwebp refuses) | an overrunning last ANMF, an overrunning XMP chunk after the last frame and 3 stray bytes after it are all refused by WebPDemux (demux failed). | `src/demux/demux.c:ParseVP8XChunks; src/demux/demux.c:IsValidExtendedFormat` | excluded |
| (o) | refused: a later frame whose complete ANMF chunk has a payload under 16 bytes, a sub-chunk overrunning the ANMF or a bitstream header that does not parse; an ANMF holding no VP8/VP8L sub-chunk: that frame dropped silently, the other frames decoded; an ANMF whose sides differ from its bitstream's: the frame decoded at the bitstream's size (owner ruling 2026-12-06: libwebp's answers) | refused (demux failed): a 10-byte ANMF payload, a sub-chunk overrunning the ANMF, a VP8L signature that does not parse; NOT refused: an ANMF holding no bitstream is dropped silently (StoreFrame stores nothing, frame_num stays 0, ParseAnimationFrame adds no frame and reports no error; 2 frames), and an ANMF whose sides differ from its bitstream's decodes at the bitstream's size (SetFrameInfo overwrites the ANMF's width and height with WebPGetFeatures' answer; 3 frames). | `src/demux/demux.c:ParseAnimationFrame; src/demux/demux.c:StoreFrame; src/demux/demux.c:SetFrameInfo` | as expected |
| (p) | libwebp's verdict, recorded as the per-side limits | a VP8L image 16,384 wide decodes (14 bits plus 1); VP8 sides are 14-bit fields (& 0x3fff), so at most 16,383; an animation canvas 16,384 wide decodes: the VP8X canvas is limited only by its 24-bit fields and an area below 2^32. maxSide: vp8 16383, vp8l 16384, canvas 16777216 | `src/dec/vp8l_dec.c:ReadImageInfo; src/dec/vp8_dec.c:VP8GetInfo; src/demux/demux.c:ParseVP8X; src/dec/webp_dec.c:ParseHeadersInternal` | as expected |

Ruling 14 (loop count): examples/gif2webp.c:486-504: if (frame_number == 1) { loop_count = 0; } else if (!loop_compatibility) { if (!stored_loop_count) { /* if no loop-count element is seen, the default is '1' (loop-once) */ if (frame_number > 1) { stored_loop_count = 1; loop_count = 1; } } else if (loop_count > 0 && loop_count < 65535) { /* adapt GIF's semantic to WebP's (except in the infinite-loop case) */ loop_count += 1; } } /* loop_count of 0 is the default (infinite) */ — a GIF repeat count r (0 < r < 65535) becomes r + 1 plays, 0 stays forever, and 65535 is kept as 65535: WebP's ANIM loop count is the number of plays. Verdict: as expected.

### Simple formats: lists B, I, T, N and Q

Each simple format's reference decides the rows of its list in the simple formats spec
(`docs/dforge/specs/2026-12-07-simple-formats-design.md` §3): the decoder implements the record as written, so the
corpora compare at zero tolerance. The record is `tools/conformance/simple_lists.json` (one object per row: `expected`,
`reference`, `quote`, `verdict`), written from the reference's source and confirmed with the probes of
`tools/conformance/<format>_generate.py --probes`, each run through the format's reference tool. A verdict of `gap`
means the reference refuses an undamaged input: the case stays in the manifest with `oracle: "generator"` and an entry
in `source.json` `generatorOracle`, and a second decoder checks it where one exists (`oracleCheck`). A verdict of
`excluded` is a damaged case the reference decodes to other pixels than the recovery rule, and `owner` a row where the
reference gives another answer than the spec on an undamaged input and the owner ruled; a case the decoder then
answers differently from the reference is listed in `source.json` `excluded` with its reason and gets a hand-computed
test. Every gap and every excluded difference has a row in `docs/dforge/registers/2026-12-07-simple-formats.md`,
named by the entry's `register` field. `SimpleManifestGuardTests` holds each corpus to its groups
(`SimpleCorpus.Groups`), bounds the generator-oracle cases and checks the register numbers.

**BMP.** libnsbmp 0.1.7 (`bmp_reference`) is the reference of `conformance/bmp`, generated by `bmp_generate.py`. Rows
(d), (e), (f), (g) and (h) were ruled on 2026-12-07 (owner): the decoder keeps the spec's answer where libnsbmp differs.
Row (i) is recorded per file under **The public suites** below.

| Row | Expected (spec §3) | libnsbmp 0.1.7 | Source | Verdict |
| --- | --- | --- | --- | --- |
| (a) | 32-bit BI_RGB: the fourth byte is ignored and every pixel is opaque. | A file with no alpha mask is flagged opaque, and the 32-bit BI_RGB loop then sets alpha 255 instead of reading the fourth byte. | `src/libnsbmp.c:bmp_info_header_parse`, `bmp_decode_rgb32` | as expected |
| (b) | Alpha is honoured for BI_BITFIELDS with an alpha mask in a 56, 108 or 124-byte header and for BI_ALPHABITFIELDS. | BI_BITFIELDS in a header of 56 bytes or more reads four masks and the alpha mask's bits become the pixel's alpha; a 40-byte header reads three masks (opaque). BI_ALPHABITFIELDS (6) is refused with BMP_DATA_ERROR (a reference gap), and BI_BITFIELDS in a 52-byte header with BMP_INSUFFICIENT_DATA. | `src/libnsbmp.c:bmp_info_header_parse` | as expected |
| (c) | A pixel no RLE command paints is transparent (all samples zero). | The bitmap is created cleared and the RLE decoders write only the pixels a command paints, so an unpainted pixel stays 0, 0, 0, 0. | `src/libnsbmp.c:bmp_info_header_parse`, `bmp_reference.c` | as expected |
| (d) | Ruled 2026-12-07 (owner): keep the spec's answer: an index past the palette is opaque black. | Uncompressed: the pixel is not written and stays transparent (0, 0, 0, 0). RLE4 and RLE8: decoding stops with BMP_DATA_ERROR at the first such index. Probe bd.bmp (8-bit, colorsUsed 1, indices 0 and 1) gave (255, 0, 0, 255), (0, 0, 0, 0). | `src/libnsbmp.c:bmp_decode_rgb`, `bmp_decode_rle8` | owner |
| (e) | Ruled 2026-12-07 (owner): keep the spec's answer: RLE in a top-down file is refused (MalformedFileException). | A top-down RLE4 or RLE8 file is decoded, its rows written from the top. Probe be.bmp (top-down RLE8, 1x1) decoded with exit 0. | `src/libnsbmp.c:bmp_decode_rle8` | owner |
| (f) | Ruled 2026-12-07 (owner): keep the spec's answer: colorsUsed 0 or above 2^bits reads 2^bits entries; entries past the pixel offset are not read; an entry not read is opaque black; extra entries are ignored. | colorsUsed 0 reads 2^bits entries; any other value reads that many entries, however large, and the file is refused with BMP_INSUFFICIENT_DATA when it does not hold them all. The palette is read past the pixel offset (see row g). | `src/libnsbmp.c:bmp_info_header_parse` | owner |
| (g) | Ruled 2026-12-07 (owner): keep the spec's answer: a pixel offset past the end or inside the header or masks is MalformedFileException; one inside the palette keeps the entries before it, and the pixels are read at the offset. | An offset at or past the end is refused (BMP_INSUFFICIENT_DATA). An offset before the end of the palette is moved to the first byte after the palette when any data follows it, so the whole palette is read and the pixels come from after it. Probe bg.bmp (4-bit, offset after two entries, indices 0 and 1) gave red, red where the spec gives red, green. | `src/libnsbmp.c:bmp_file_header_parse`, `bmp_info_header_parse` | owner |
| (h) | Ruled 2026-12-07 (owner): keep the spec's answer: channel widening: bit replication for a channel narrower than 8 bits, the top 8 bits for a wider one. | A wider channel keeps its top 8 bits. A narrower channel is shifted to the top of the byte with zero low bits, no replication: a 5-bit 31 gives 248. Probe bh.bmp (16-bit BI_RGB, 0x7FFF and 0x0421) gave (248, 248, 248, 255), (8, 8, 8, 255). | `src/libnsbmp.c:bmp_decode_rgb16`, `bmp_info_header_parse` | owner |
| (i) | Ruled 2026-12-07 (owner): list B (h) stands: every g/ file of bmpsuite decodes to the suite's reference image, except the four 16-bit files (g/rgb16, g/rgb16bfdef, g/rgb16-565, g/rgb16-565pal), whose reference image widens a channel by exact scaling where list B (h) replicates its bits; each q/ file decodes to it or is refused with UnsupportedFormatException, per file; each b/ file is refused or recovered, per file; x/ files are refused. | libnsbmp 0.1.7 and the suite's PNG reference images, per file (files): of bmpsuite 2.8's 91 files, 65 are cases of conformance/bmp-suite and 26 are left out because no oracle gives the decoder's pixels. libnsbmp decodes 23 of the 27 g/ files to the reference image; on g/rgb16, g/rgb16bfdef, g/rgb16-565 and g/rgb16-565pal it shifts a 5- or 6-bit channel (a 5-bit 31 gives 248) where the reference image holds round(v * 255 / (2^n - 1)) (a 5-bit 3 gives 25, bit replication 24). | `html/bmpsuite.html`, `src/libnsbmp.c:bmp_analyse`, `bmp_decode` | owner |
| (j) | A header of 16 to 64 bytes is read with one table for the compression field: 3 with 1 bit is OS/2 Huffman 1D (unsupported), 3 with 16 or 32 bits BI_BITFIELDS, 4 with 24 bits OS/2 RLE24, 4 with 0 bits BI_JPEG, 5 with 0 bits BI_PNG, 6 with 16 or 32 bits BI_ALPHABITFIELDS; any other pairing of compression 3 to 6 with a bit count is MalformedFileException. | A header of 13 to 39 bytes is refused (BMP_DATA_ERROR). A header of 40 bytes or more is read as a Windows header whose compression must be 0 (1, 4, 8, 16, 24 or 32 bits), 1 (8 bits), 2 (4 bits) or 3 (16 or 32 bits): Huffman 1D, RLE24, BI_JPEG, BI_PNG, BI_ALPHABITFIELDS and 2 bits are all refused with BMP_DATA_ERROR, and a bit count of 0 is read as 8. Every pairing the spec decodes beyond BI_BITFIELDS is a reference gap; every pairing the spec refuses is refused. | `src/libnsbmp.c:bmp_info_header_parse` | gap |
| (k) | An alpha channel that is zero in every pixel is kept as stored (a fully transparent image). | With an alpha mask the stored alpha is always used; there is no pass over the alpha values and no fallback to opaque. | `src/libnsbmp.c:bmp_decode_rgb32` | as expected |

libnsbmp refuses these undamaged inputs, whose cases keep the generator's pixels: a 16-byte header (register row 16),
2 bits per pixel (17), OS/2 RLE24 (18), `BI_ALPHABITFIELDS` (19), `BI_BITFIELDS` in a 52-byte header (20), a `BI_PNG`
payload (21, checked against the libpng reference of the `conformance/png` case it embeds), a `BI_JPEG` payload (22,
checked against the libjpeg-turbo reference of the `conformance/jpeg` case it embeds) and a pixel offset inside the
palette (23: libnsbmp wants every `colorsUsed` entry in the file). Two cases stay in the manifest on the ruled answer
although libnsbmp decodes them otherwise, because their group has no case libnsbmp agrees with: an index past the
palette (24, row (d)) and RLE in a top-down file (25, row (e)); their `generatorOracle` entries hold a `difference`
instead of a `refusal`. The groups `h16`, `d2`, `rle24`, `alphabitfields`, `list-b-d` and `list-b-e` therefore have no
case a reference vouches for: the owner accepted the generator as their oracle on 2026-12-07 (`source.json`
`generatorOracleRuling`). Excluded: the 16-bit cases whose channels use their full range (26, row (h): libnsbmp shifts
where the decoder replicates; the manifest keeps 16-bit cases whose values are the same either way), a pixel offset
inside the header or the masks (27, row (g): libnsbmp decodes it) and a file cut inside a pixel or inside an absolute
run's operand (28: libnsbmp drops the pixels of the part it holds, the recovery rule keeps the complete ones).

The corpus avoids three libnsbmp behaviours that are not list rows. Its size check of a 12-byte header's palette
counts 4 bytes per entry, so a small core-header file is refused: the core-header cases are large enough to pass it.
An end of line that follows a delta does not move to the next row: no RLE case puts an end of line after a delta. An
end of line on the last row reports `BMP_DATA_ERROR` after every pixel is written: `bmp_reference` writes the image it
holds, which equals the generator's pixels.

**ICO and CUR.** `ico_reference` is the reference of `conformance/ico`, generated by `ico_generate.py`: it walks the
directory itself, hands each bitmap entry to libnsbmp 0.1.7 as a one-entry icon and decodes each PNG entry with
libpng, so cursors (which libnsbmp refuses) and PNG entries have a reference and the corpus has no generator-oracle
case. A case's `frameSizes` lists the kept entries best first (most pixels, then the higher bit depth, then directory
order). Row (b) was ruled on 2026-12-07 (owner): the decoder keeps the spec's answer.

| Row | Expected (spec §3) | libnsbmp 0.1.7 and `ico_reference` | Source | Verdict |
| --- | --- | --- | --- | --- |
| (a) | Below 32 bits the AND mask gives alpha 0 or 255. | After the XOR rows of an entry below 32 bits the 1-bit mask is read: a clear bit sets alpha 255, a set bit alpha 0 with the colour kept. | `src/libnsbmp.c:bmp_decode`, `bmp_decode_mask` | as expected |
| (b) | Ruled 2026-12-07 (owner): keep the spec's answer: at 32 bits the stored alpha is used, and when every stored alpha is 0 the AND mask is used instead. | At 32 bits the stored alpha is used and the AND mask is never read, so an entry whose alpha is all zero stays fully transparent. Probe ib.ico (1x1, alpha 0, mask bit clear) gave (30, 20, 10, 0). | `src/libnsbmp.c:bmp_decode` | owner |
| (c) | An entry's directory size of 0 means 256; the bitmap header's size wins over the directory's when they differ. | A directory byte of 0 is read as 256, and the bitmap header then overwrites both sizes (the height halved). libnsbmp refuses a header wider than 256 or taller than 512. | `src/libnsbmp.c:ico_header_parse`, `bmp_info_header_parse` | as expected |
| (d) | A PNG entry is decoded by PngCodec and converted to Bgra8. | libnsbmp has no PNG reader: it reads the PNG signature as a header size and refuses the icon. ico_reference therefore walks the directory itself and decodes a PNG entry's bytes with libpng, which is the reference for these entries. | `src/libnsbmp.c:bmp_info_header_parse`, `ico_reference.c` | as expected |
| (e) | An entry with a missing or short AND mask is opaque where the mask is missing. | The mask loop stops with BMP_INSUFFICIENT_DATA at the first row it cannot read; the rows it did not reach keep alpha 0, so they are transparent, and the tool writes that partial image. A damaged case decoded to other pixels than the recovery rule: excluded. | `src/libnsbmp.c:bmp_decode_mask` | excluded |
| (f) | A CUR's hotspot outside its image is kept as stored. | libnsbmp refuses a type-2 file. ico_reference reads the directory itself, hands each BMP entry to libnsbmp as a one-entry type-1 icon and prints the hotspot words as stored, with no range check. | `src/libnsbmp.c:ico_header_parse`, `ico_reference.c` | as expected |
| (g) | A PNG entry's size is its IHDR's, whatever the directory says. | ico_reference reports the width and height libpng reads from the entry's IHDR; the directory bytes are not used for a PNG entry. | `ico_reference.c` | as expected |
| (h) | A PNG entry whose IHDR reads but whose decode PngCodec refuses makes the decode of that frame fail with PngCodec's exception. | libpng refuses the entry (its error message on stderr), ico_reference writes no PAM for it and goes on to the next entry; the tool exits 3 only when no entry decodes. | `ico_reference.c` | as expected |

Excluded: a 32-bit entry whose stored alpha is all zero (register row 29, row (b): libnsbmp never reads its AND mask),
the entries below 32 bits with a missing or short AND mask or cut rows (30, row (e): libnsbmp leaves the rows it did
not reach transparent, the decoder makes them opaque where the mask is missing; the manifest keeps the 32-bit case,
which decodes by its stored alpha) and the icon of 1,000 entries on one payload (31: `ico_reference` decodes every
entry, the decoder drops those past the byte budget of spec §4).

**TGA.** stb_image at commit 6b5799b (`tga_reference`) is the reference of `conformance/tga`, generated by
`tga_generate.py`. Rows (d) and (f) were ruled on 2026-12-07 (owner): the decoder keeps the spec's answer where
stb_image differs. Row (b) is a difference the spec decided beforehand (Decision 12).

| Row | Expected (spec §3) | stb_image at 6b5799b | Source | Verdict |
| --- | --- | --- | --- | --- |
| (a) | 15 and 16-bit pixels are 5-5-5 and opaque, the top bit ignored. | A 15 or 16-bit true-colour pixel, and a 15 or 16-bit colour-map entry, is read as three 5-bit channels into an image with no alpha; bit 15 is never read. A 16-bit pixel of a gray image (types 3 and 11) is gray with alpha instead: byte 0 gray, byte 1 alpha. | `stb_image.h:stbi__tga_get_comp`, `stbi__tga_read_rgb16` | as expected |
| (b) | 32-bit pixels keep their alpha unless the extension area's attributes type is 0, 1 or 2, which makes the image opaque; type 4 (premultiplied) is delivered with its stored samples and reported as straight alpha. | stb_image never reads the footer or the extension area, so a 32-bit pixel always keeps its stored alpha. Attributes types 3 and 4, and a file with no extension area, agree. Types 0, 1 and 2 give the stored alpha where the spec gives opaque: a difference the spec decided beforehand, so those cases are excluded (register row 32). | `stb_image.h:stbi__tga_load` | excluded |
| (c) | The right-to-left origin bit is honoured. | Descriptor bit 4 mirrors every row after decoding, and a clear bit 5 flips the image vertically, so each of the four origins is delivered top-left first. | `stb_image.h:stbi__tga_load` | as expected |
| (d) | Ruled 2026-12-07 (owner): keep the spec's answer: with a colour map whose first index is not 0, index i reads entry i - first, and an index outside the map is opaque black as list B (d). | The first-index field is used as a count of bytes to skip before the colour map, and the pixel's index is used unshifted: with a first index of f the entries are read f bytes late and index i reads entry i. An index at or past the map's length reads entry 0. Probe td-first.tga (first index 2, entries red, green, blue, indices 2, 3, 4) gave (255, 0, 255) three times where the spec gives red, green, blue; probe td-outside.tga (entries red, green, indices 0, 1, 5) gave red, green, red where the spec gives red, green, opaque black. | `stb_image.h:stbi__tga_load` | owner |
| (e) | An RLE packet that crosses a row end continues on the next row. | The pixel data is decoded in one loop over width times height pixels, and a packet's remaining count carries over a row end. | `stb_image.h:stbi__tga_load` | as expected |
| (f) | Ruled 2026-12-07 (owner): keep the spec's answer: types 32 and 33 and non-zero interleave bits: UnsupportedFormatException. | Types 32 and 33 are refused ("unknown image type"): the type test admits only 1, 2, 3, 9, 10 and 11. The descriptor's interleave bits (6 and 7) are never tested, so such a file is decoded as if they were zero. Probe tf-interleave.tga (descriptor 0x60) decoded where the spec refuses. | `stb_image.h:stbi__tga_info_impl`, `stbi__tga_load` | owner |
| (g) | A colour-mapped image with no colour map, type 0 and any other type: MalformedFileException. | All refused. A colour-map type of 0 with image type 1 or 9, image type 0 and every type outside 1, 2, 3, 9, 10 and 11 fail the TGA test ("unknown image type"); a colour-mapped image whose map has no entries fails with "bad palette". | `stb_image.h:stbi__tga_info_impl`, `stbi__tga_load` | as expected |
| (h) | A 5-bit channel widens to 8 bits as stb_image does: v * 255 / 31, truncating, which is not BMP's bit replication. | v * 255 / 31 in integer arithmetic: 4 gives 32 where bit replication gives 33, and 31 gives 255. Probe th.tga (0x0421, then 0xFFFF) gave (8, 8, 8) and opaque white. | `stb_image.h:stbi__tga_read_rgb16`, lines 5890-5892 | as expected |

Five cases stay in the manifest on the spec's answer although stb_image decodes them otherwise, because no file with a
first index other than 0 or an index outside the map exists that stb_image agrees with: the first-index cases (register
row 42) and the outside-index cases (43), whose `generatorOracle` entries hold a `difference` instead of a `refusal`.
The group `list-t-d` therefore has no case a reference vouches for: the owner accepted the generator as its oracle on
2026-12-07 (`source.json` `generatorOracleRuling`). Excluded: a 32-bit file whose extension area gives attributes type
0, 1 or 2 (32, row (b)), the files with interleave bits (44, row (f): stb_image decodes them), an uncompressed file cut
by the end of the file (33: stb_image refuses it, the recovery rule keeps the whole pixels) and a file cut inside a
pixel, inside a 16-bit packet or inside colour-mapped rows (34: stb_image reads the missing bytes as zero, which gives a
partial pixel, opaque black or the colour of index 0 where the recovery rule writes zeros). The manifest keeps the
damaged cases stb_image agrees with: 32-bit and gray RLE files cut at a packet boundary, where its zero bytes equal the
rule's zeros, and the RLE packets that run past the last pixel (`tga.corrupt-rle`).

The corpus avoids three stb_image behaviours that are not list rows. It reads an 8-bit colour-map entry as gray and
refuses a true-colour file that carries a colour map: the corpus has neither. A cut 15 or 16-bit colour map is read as
zeros: the cut-map refusal uses a 24-bit map. A header cut after its size fields is completed with zeros: the cut-header
refusal ends before the width.

**PNM, PAM and PFM.** libnetpbm 10.86.51 (`pnm_reference`) is the reference of `conformance/pnm`, generated by
`pnm_generate.py`. libnetpbm has no PFM reader, so the PFM cases keep the generator's floats (`oracle: "generator"`,
register row 37) and `pfmtopam` of the same release checks each one (`oracleCheck: "pfmtopam"`): every PFM sample is a
multiple of 1/255, which `pfmtopam` reads back exactly at its default maxval of 255 (its `-maxval` option fails on a
64-bit build). Row (d) was ruled on 2026-12-07 (owner): the decoder keeps the spec's answer where `pfmtopam` differs.

| Row | Expected (spec §3) | libnetpbm 10.86.51 and `pfmtopam` | Source | Verdict |
| --- | --- | --- | --- | --- |
| (a) | PBM: 1 is black (0), 0 is white (255); plain PBM digits need no whitespace between them. | A plain PBM bit is one character, '0' or '1', read after skipping any spaces, tabs and line ends, so digits need no separator. libnetpbm delivers a 1 bit as PAM_PBM_BLACK (sample 0) and a 0 bit as PAM_PBM_WHITE (sample 1 at maxval 1), which scales to 255. Probe na-pbm.pbm ("101") gave black, white, black. | `lib/libpbm2.c:getbit`, `lib/pam.h` | as expected |
| (b) | Samples scale to the full range of their 8 or 16-bit type by (v * full + maxval / 2) / maxval in integer arithmetic, which equals libnetpbm's scaling. | pnm_scalesample computes (source * newmaxval + oldmaxval / 2) / oldmaxval in integer arithmetic, the same formula; pnm_reference applies it to every sample before writing. | `lib/pam.h:pnm_scalesample`, `pnm_reference.c` | as expected |
| (c) | PAM: depth 1 gray, 2 gray with alpha, 3 RGB, 4 RGB with alpha, whatever TUPLTYPE says, and depth above 4 refused with UnsupportedFormatException; BLACKANDWHITE samples are 0 and maxval 1. | pnm_reference maps the depth alone (1 gray, 2 gray with alpha, 3 RGB, 4 RGB with alpha) and refuses any other depth. libnetpbm accepts a missing or unknown tuple type and one that needs fewer planes than DEPTH (probe nc-d3-gray.pam, depth 3 named GRAYSCALE, gave 10, 20, 30). It refuses a tuple type that needs more planes than DEPTH (GRAYSCALE_ALPHA under 2, RGB under 3, RGB_ALPHA under 4: probe nc-d1-rgb.pam, "Depth 1 is insufficient for tuple type 'RGB'") and BLACKANDWHITE with a maxval other than 1: a reference gap (register row 36). | `lib/libpam.c:interpretTupleType`, `pnm_reference.c` | gap |
| (d) | Ruled 2026-12-07 (owner): keep the spec's answer: PFM: rows stored bottom-up are delivered top-down, the scale's sign gives the byte order, samples are delivered as stored (not multiplied by the scale's magnitude), and a zero, infinite or NaN scale is refused. | pnm_reference does not read PFM; pfmtopam of the same pin does. It agrees on the row order (the first stored row is the bottom one), on the byte order (a positive scale is big-endian, a negative one little-endian) and on refusing a zero or NaN scale ("Scale factor/endianness in PFM header is 0"). It differs on the scale's magnitude: every sample is divided by it (probe nd-scale2.pfm, sample 100/255 with scale -2.0, gave 50 where the spec gives 100), and an infinite scale is accepted and makes every sample 0 (probe nd-inf.pfm) where the spec refuses. | `converter/other/pfmtopam.c:readPfmHeader`, `makePamRow` | owner |
| (e) | Data after the first image is ignored. | pnm_reference reads one header and that image's rows, then stops; nothing after the first image is read. pfmtopam reads the header and height rows and stops as well. | `pnm_reference.c`, `converter/other/pfmtopam.c:main` | as expected |

libnetpbm refuses two undamaged inputs, whose cases keep the generator's pixels: a plain PGM or PPM whose last number
ends at the end of the file (register row 35; every other plain file of the corpus ends with a newline) and a PAM whose
`TUPLTYPE` needs more planes than its `DEPTH` (36, row (c)). Excluded: the PFM files whose scale is neither 1 nor -1, an
infinite scale included (45, row (d)), a header longer than 65,536 bytes (38: libnetpbm reads it, the decoder refuses it
by the limit of spec §3), every raster cut by the end of the file (39: libnetpbm and `pfmtopam` refuse them, the
recovery rule keeps the whole pixels) and the tokens that are no number and samples above maxval (40: libnetpbm refuses
them, the decoder reads zero or maxval with `pnm.corrupt-sample`). No damaged PNM case has a reference: the groups
`warn-truncated` and `warn-corrupt-sample` are held by excluded entries, each with a hand-computed test.

**QOI.** `qoi.h` at commit ffb2d2c (`qoi_reference`) is the reference of `conformance/qoi`, generated by
`qoi_generate.py`; the corpus has no generator-oracle case. `qoi_reference` decodes with the file's own channel count,
so a 3-channel file's reference is opaque whatever alpha its `QOI_OP_RGBA` chunks set. Row (c) was ruled on 2026-12-07
(owner): the decoder keeps the spec's answer where `qoi.h` differs.

| Row | Expected (spec §3) | `qoi.h` at ffb2d2c | Source | Verdict |
| --- | --- | --- | --- | --- |
| (a) | The index starts all zero and the previous pixel as (0, 0, 0, 255). | The 64-entry index is zeroed and the running pixel set to (0, 0, 0, 255) before the first chunk. | `qoi.h:qoi_decode` | as expected |
| (b) | With 3 channels alpha chunks still update the state but Rgb8 is delivered. | QOI_OP_RGBA sets the running pixel's alpha whatever the channel count, and the index hash includes it; with 3 channels only red, green and blue are written out. qoi_reference decodes with the file's own channel count and writes a 3-channel file opaque. | `qoi.h:qoi_decode`, `qoi_reference.c` | as expected |
| (c) | Ruled 2026-12-07 (owner): keep the spec's answer: the 8-byte end marker is not required. | qoi_decode never checks the end marker, but it never reads the file's last 8 bytes as chunks either: it assumes they are the marker. A complete file written without the marker therefore loses the chunks stored in its last 8 bytes, and the pixels they hold repeat the pixel before them. Such a file agrees with the spec only when those 8 bytes are runs of the previous pixel (case rgba-no-marker-runs); case rgba-no-marker differs. A file under 22 bytes is refused. | `qoi.h:qoi_decode` | owner |

Excluded: the complete file without an end marker whose last 8 bytes hold colour chunks (register row 46, row (c); the
manifest keeps the marker-less file whose last 8 bytes are runs) and the streams that end before their last pixel (41:
`qoi.h` repeats the last pixel and refuses a file under 22 bytes, the recovery rule writes zeros). One truncated case
stays in the manifest: a 4-channel file that ends on a transparent black pixel and 8 runs of it, where `qoi.h`'s padding
equals the rule's zeros.

**The public suites.** `conformance/bmp-suite` holds 65 of the 91 `.bmp` files of bmpsuite 2.8 (its folders `g/`, `q/`,
`b/` and `x/`; the images are public domain) and `conformance/qoi-suite` the 8 `.qoi` files of the QOI reference images
(`qoi_test_images.zip` of qoiformat.org). Both have storage `generated` and gate `nightly`: only `source.json` (the
archive's URL, SHA-256 and size, and the SHA-256 of every file read from it) and `manifest.json` are committed, and
`generate.py <suite> --materialize <dir>` fetches the archive and regenerates `cases/` and `references/` as **Generated
storage** describes. Neither suite pins a library of its own: `source.json` `referencePin` names the corpus (`bmp`,
`qoi`) whose pinned sources build its reference tool, and the PNG reference images are read with the system libpng, as
`conformance/png` reads them. A bmp-suite case's expected pixels are libnsbmp's where they equal the suite's own
reference image (a PNG of `html/`; for five files they are equal in every visible pixel and differ only in the colour
stored under zero alpha, which the reference image does not hold), and the reference image itself where libnsbmp refuses
the file or decodes it to other pixels (`oracleCheck` `bmpsuite`); generation fails when a file's record no longer
describes what libnsbmp and the reference image give. A refuse row names its exception in `exception`. A qoi-suite
reference is `qoi_reference`'s, and generation fails unless it equals the archive's PNG twin of the same name read with
libpng.

The table restates the `files` record of list B (i) in `simple_lists.json`. The 26 files left out are listed in
`bmp-suite/source.json` `excluded` under register rows 47 to 52: no oracle gives the decoder's pixels for them, either
because the reference image follows a rule the lists decide otherwise (the widening of list B (h), an applied colour
profile, no colour under zero alpha) or because the file is damaged and bmpsuite lists no reference image for a `b/`
file. Each kind gets a hand-computed test in the decoder tasks.

| File | Outcome | Expected pixels | libnsbmp 0.1.7 | Why |
| --- | --- | --- | --- | --- |
| `g/pal1.bmp` | decode | libnsbmp (equal to `html/pal1.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal1bg.bmp` | decode | libnsbmp (equal to `html/pal1bg.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal1wb.bmp` | decode | libnsbmp (equal to `html/pal1.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal4.bmp` | decode | libnsbmp (equal to `html/pal4.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal4gs.bmp` | decode | libnsbmp (equal to `html/pal4gs.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal4rle.bmp` | decode | libnsbmp (equal to `html/pal4.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8-0.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8gs.bmp` | decode | libnsbmp (equal to `html/pal8gs.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8nonsquare.bmp` | decode | libnsbmp (equal to `html/pal8nonsquare-e.png`) | decodes | libnsbmp decodes it to the suite's reference image (pal8nonsquare-e.png, the 127x32 pixels as stored; -v is the stretched view) |
| `g/pal8os2.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8rle.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8topdown.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8v4.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8v5.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8w124.bmp` | decode | libnsbmp (equal to `html/pal8w124.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8w125.bmp` | decode | libnsbmp (equal to `html/pal8w125.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/pal8w126.bmp` | decode | libnsbmp (equal to `html/pal8w126.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/rgb16-565.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `g/rgb16-565pal.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `g/rgb16.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `g/rgb16bfdef.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `g/rgb24.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/rgb24pal.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/rgb32.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/rgb32bf.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `g/rgb32bfdef.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/pal1huffmsb.bmp` | refuse (UnsupportedFormatException) |  | refuses | OS/2 Huffman 1D compression (spec Decision 15) |
| `q/pal1p1.bmp` | decode | libnsbmp (equal to `html/pal1p1.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/pal2.bmp` | decode | `html/pal2.png` (`oracleCheck` `bmpsuite`) | refuses | libnsbmp refuses 2 bits per pixel; the pixels are the reference image's |
| `q/pal2color.bmp` | decode | `html/pal2color.png` (`oracleCheck` `bmpsuite`) | refuses | libnsbmp refuses 2 bits per pixel; the pixels are the reference image's |
| `q/pal4rlecut.bmp` | decode | libnsbmp (equal to `html/pal4rlecut.png` in every visible pixel) | decodes | libnsbmp's pixels equal the reference image in every visible pixel; the pixels no RLE command paints are all-zero samples (list B (c)), as libnsbmp leaves them, where the reference image keeps a colour under zero alpha |
| `q/pal4rletrns.bmp` | decode | libnsbmp (equal to `html/pal4rletrns.png`) | decodes | libnsbmp decodes it to the suite's reference image (pal4rletrns.png: unpainted pixels transparent, list B (c)) |
| `q/pal8offs.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/pal8os2-hs.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/pal8os2-sz.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/pal8os2sp.bmp` | decode | `html/pal8.png` (`oracleCheck` `bmpsuite`) | partial | libnsbmp reads a whole 256-entry palette past the pixel offset and stops; the decoder keeps the 252 entries before the offset (list B (g)); the pixels are the reference image's |
| `q/pal8os2v2-16.bmp` | decode | `html/pal8.png` (`oracleCheck` `bmpsuite`) | refuses | libnsbmp refuses a 16-byte header; the pixels are the reference image's |
| `q/pal8os2v2-40sz.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/pal8os2v2-sz.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/pal8os2v2.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/pal8oversizepal.bmp` | decode | libnsbmp (equal to `html/pal8.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/pal8rlecut.bmp` | decode | libnsbmp (equal to `html/pal8rlecut.png` in every visible pixel) | decodes | libnsbmp's pixels equal the reference image in every visible pixel; the pixels no RLE command paints are all-zero samples (list B (c)), as libnsbmp leaves them, where the reference image keeps a colour under zero alpha |
| `q/pal8rletrns.bmp` | decode | libnsbmp (equal to `html/pal8rletrns.png`) | decodes | libnsbmp decodes it to the suite's reference image (pal8rletrns.png: unpainted pixels transparent, list B (c)) |
| `q/rgb16-231.bmp` | decode | `html/rgb16-231.png` (`oracleCheck` `bmpsuite`) | decodes | libnsbmp shifts a narrow channel without replicating its bits (list B (h)); for 1-, 2- and 3-bit channels bit replication equals the reference image's exact scaling; the pixels are the reference image's |
| `q/rgb16-3103.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `q/rgb16faketrns.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `q/rgb24jpeg.bmp` | left out (register row 50) |  | refuses | its reference image is the JPEG payload itself (html/rgb24.jpg), so the suite holds no pixels for it; conformance/bmp checks BI_JPEG against libjpeg-turbo |
| `q/rgb24largepal.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/rgb24lprof.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/rgb24png.bmp` | decode | `html/rgb24.png` (`oracleCheck` `bmpsuite`) | refuses | libnsbmp refuses BI_PNG; the pixels are the reference image's |
| `q/rgb24prof.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/rgb24prof2.bmp` | left out (register row 51) |  | decodes | the reference image shows the colours after the embedded profile is applied (it swaps red and green); the decoder delivers the stored samples and reports the profile, as libnsbmp's pixels are, so the two oracles differ |
| `q/rgb24rle24.bmp` | decode | `html/pal8.png` (`oracleCheck` `bmpsuite`) | refuses | libnsbmp refuses OS/2 RLE24; the pixels are the reference image's |
| `q/rgb32-111110.bmp` | left out (register row 48) |  | decodes | its reference image is rgb24.png, which no widening of its 11-11-10 samples reproduces; libnsbmp's pixels (the top 8 bits) differ from it |
| `q/rgb32-7187.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `q/rgb32-xbgr.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image |
| `q/rgb32fakealpha.bmp` | decode | libnsbmp (equal to `html/rgb24.png`) | decodes | libnsbmp decodes it to the suite's reference image (rgb24.png: the fourth byte of 32-bit BI_RGB is ignored, list B (a); fakealpha.png is the other answer) |
| `q/rgb32h52.bmp` | decode | `html/rgb24.png` (`oracleCheck` `bmpsuite`) | refuses | libnsbmp refuses BI_BITFIELDS in a 52-byte header; the pixels are the reference image's |
| `q/rgba16-1924.bmp` | left out (register row 49) |  | decodes | the reference image holds no colour under zero alpha, where the decoder delivers the stored colour, and libnsbmp shifts a narrow channel without replicating its bits; no oracle gives every sample |
| `q/rgba16-4444.bmp` | left out (register row 49) |  | decodes | the reference image holds no colour under zero alpha, where the decoder delivers the stored colour, and libnsbmp shifts a narrow channel without replicating its bits; no oracle gives every sample |
| `q/rgba16-5551.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `q/rgba32-1.bmp` | decode | libnsbmp (equal to `html/rgba32.png` in every visible pixel) | decodes | libnsbmp's pixels equal the reference image in every visible pixel; under zero alpha the reference image holds no colour, and the decoder delivers the stored colour, as libnsbmp does |
| `q/rgba32-1010102.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `q/rgba32-2.bmp` | decode | libnsbmp (equal to `html/rgba32.png` in every visible pixel) | decodes | libnsbmp's pixels equal the reference image in every visible pixel; under zero alpha the reference image holds no colour, and the decoder delivers the stored colour, as libnsbmp does |
| `q/rgba32-61754.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `q/rgba32-81284.bmp` | left out (register row 47) |  | decodes | the reference image widens a channel by exact scaling, round(v * 255 / (2^n - 1)); list B (h) replicates the bits of a channel narrower than 8 bits and keeps the top 8 bits of a wider one, and libnsbmp shifts, so no oracle gives the decoder's pixels |
| `q/rgba32abf.bmp` | left out (register row 49) |  | refuses | the reference image holds no colour under zero alpha, where the decoder delivers the stored colour, and libnsbmp refuses BI_ALPHABITFIELDS; no oracle gives every sample |
| `q/rgba32h56.bmp` | decode | libnsbmp (equal to `html/rgba32.png` in every visible pixel) | decodes | libnsbmp's pixels equal the reference image in every visible pixel; under zero alpha the reference image holds no colour, and the decoder delivers the stored colour, as libnsbmp does |
| `q/rgba64.bmp` | refuse (UnsupportedFormatException) |  | refuses | 64 bits per pixel (spec Decision 15) |
| `b/badbitcount.bmp` | refuse (MalformedFileException) |  | refuses | a bit count of 30000 |
| `b/badbitssize.bmp` | decode | libnsbmp (equal to `html/pal1.png`) | decodes | the decoder does not read the bad field (the image size); bmpsuite lists no reference image for a b/ file, and libnsbmp's pixels equal html/pal1.png, the image of g/pal1.bmp, which the file was made from |
| `b/baddens1.bmp` | decode | libnsbmp (equal to `html/pal1.png`) | decodes | the decoder does not read the bad field (the pixel density); bmpsuite lists no reference image for a b/ file, and libnsbmp's pixels equal html/pal1.png, the image of g/pal1.bmp, which the file was made from |
| `b/baddens2.bmp` | decode | libnsbmp (equal to `html/pal1.png`) | decodes | the decoder does not read the bad field (the pixel density); bmpsuite lists no reference image for a b/ file, and libnsbmp's pixels equal html/pal1.png, the image of g/pal1.bmp, which the file was made from |
| `b/badfilesize.bmp` | decode | libnsbmp (equal to `html/pal1.png`) | decodes | the decoder does not read the bad field (the file size); bmpsuite lists no reference image for a b/ file, and libnsbmp's pixels equal html/pal1.png, the image of g/pal1.bmp, which the file was made from |
| `b/badheadersize.bmp` | refuse (MalformedFileException) |  | decodes | a header size of 66, none of spec section 1's; libnsbmp reads any header of 40 bytes or more as a Windows header |
| `b/badpalettesize.bmp` | left out (register row 52) |  | refuses | colorsUsed above 2^bits reads 2^bits entries, of which 252 lie before the pixel offset (list B (f)); libnsbmp refuses the file and bmpsuite lists no reference image for a b/ file |
| `b/badplanes.bmp` | refuse (MalformedFileException) |  | refuses | a planes field of 30000; the field is 1 in every BMP |
| `b/badrle.bmp` | left out (register row 52) |  | partial | damaged RLE data, and bmpsuite lists no reference image for a b/ file: libnsbmp stops at the first run past the right edge (BMP_DATA_ERROR), where the decoder clips the run and goes on (spec section 3); a run above the top row then ends the decode with bmp.corrupt-rle |
| `b/badrle4.bmp` | left out (register row 52) |  | partial | damaged RLE data, and bmpsuite lists no reference image for a b/ file: libnsbmp stops at the first run past the right edge (BMP_DATA_ERROR), where the decoder clips the run and goes on (spec section 3); a run above the top row then ends the decode with bmp.corrupt-rle |
| `b/badrle4bis.bmp` | left out (register row 52) |  | partial | damaged RLE data, and bmpsuite lists no reference image for a b/ file: libnsbmp stops at the first run past the right edge (BMP_DATA_ERROR), where the decoder clips the run and goes on (spec section 3); every run past the right edge is clipped and the decode ends at the end-of-bitmap command without a warning |
| `b/badrle4ter.bmp` | left out (register row 52) |  | partial | damaged RLE data, and bmpsuite lists no reference image for a b/ file: libnsbmp stops at the first run past the right edge (BMP_DATA_ERROR), where the decoder clips the run and goes on (spec section 3); a run above the top row then ends the decode with bmp.corrupt-rle |
| `b/badrlebis.bmp` | left out (register row 52) |  | partial | damaged RLE data, and bmpsuite lists no reference image for a b/ file: libnsbmp stops at the first run past the right edge (BMP_DATA_ERROR), where the decoder clips the run and goes on (spec section 3); every run past the right edge is clipped and the decode ends at the end-of-bitmap command without a warning |
| `b/badrleter.bmp` | left out (register row 52) |  | partial | damaged RLE data, and bmpsuite lists no reference image for a b/ file: libnsbmp stops at the first run past the right edge (BMP_DATA_ERROR), where the decoder clips the run and goes on (spec section 3); a run above the top row then ends the decode with bmp.corrupt-rle |
| `b/badwidth.bmp` | refuse (MalformedFileException) |  | refuses | a width of -127 |
| `b/pal8badindex.bmp` | left out (register row 52) |  | decodes | an index past the palette is opaque black (list B (d)); libnsbmp leaves those pixels transparent and bmpsuite lists no reference image for a b/ file |
| `b/reallybig.bmp` | refuse (ImageLimitExceededException) |  | refuses | a declared size of 3,000,000 x 2,000,000 pixels, past the default limits (spec section 4) |
| `b/rgb16-880.bmp` | decode | libnsbmp (equal to `html/rgb16-880.png`) | decodes | libnsbmp decodes it to the suite's reference image (a blue mask of zero: blue reads 0) |
| `b/rletopdown.bmp` | refuse (MalformedFileException) |  | decodes | RLE in a top-down file (list B (e)); libnsbmp decodes it |
| `b/shortfile.bmp` | left out (register row 52) |  | partial | cut inside a row: the decoder keeps the 13 complete rows and the 24 complete pixels of the cut row with bmp.truncated; libnsbmp drops the cut row's pixels, and bmpsuite lists no reference image for a b/ file |
| `x/ba-bm.bmp` | refuse (MalformedFileException) |  | refuses | an OS/2 bitmap array (signature BA): without the BM signature the file is not a BMP |

## Manifest

`tools/conformance/generate.py` writes it; edit only `pending` by hand.

- `schemaVersion` (1), `format`, `toleranceId` (the `tolerances.json` row every case uses).
- `reference`: `library`, `version`, `compiler`, `os` of the generating host, and `canonical` (`rgba16`).
- `cases`, sorted by `id`: `id`, `input` (`cases/<file>`), `sha256` of the input, `outcome` (`decode` when the
  reference decoded the file, `refuse` when it reported an error), `reference` (`references/<id>.pam`, `decode` rows
  only), `referenceMessage` (the reference's error, `refuse` rows only), and `pending` when set.
- `referenceSha256`: the reference file's SHA-256, on `decode` rows of a format whose `source.json` lists `sources`
  (JPEG).
- `decode`: optional decode options, one member `scale` (`"1/2"`, `"1/4"` or `"1/8"`). The runner turns scale `1/d`
  into `DecodeRequest.TargetSize` = `ceil(W/d)` × `ceil(H/d)`; the reference is the library's decode at that scale
  (djpeg's `-scale`). A scaled row shares its input with the full-scale row (`<id>-scale<d>`).
- `subImages`: on a `decode` row of a texture with more than one sub-image (DDS), one reference PAM per frame in file
  order, in place of `reference`. The runner decodes each frame alone (`DecodeRequest.Frame`) and checks `Identify`'s
  frame count against the list.

`ConformanceManifestTests` checks every manifest on each push: schema 1, unique ids, every named file present, no
unnamed file in `cases/` or `references/`, a reference on each `decode` row and none on a `refuse` row, the tolerance
row, the register asset, and each `pending` value.

## Canonical form

A reference is a PAM file: `P7`, `WIDTH`, `HEIGHT`, `DEPTH 4`, `MAXVAL 65535`, `TUPLTYPE RGB_ALPHA`, `ENDHDR`, then
big-endian 16-bit RGBA samples. The engine's decode is converted to RGBA 16-bit (8-bit samples widen by `v * 257`)
before the comparison. A four-component JPEG reference is `TUPLTYPE CMYK`, `DEPTH 4`, `MAXVAL 65535`, holding the
stored values; the codec's decode is compared in its native four-channel format, not converted to RGBA. A `refuse` row
passes when the codec throws a typed `FileFormatException` other than
`CodecFaultException`; a crash always fails.

## Gates

`DARKRAISE_CONFORMANCE_GATES` is a comma-separated list of `commit`, `nightly` and `milestone`. Unset or empty, every
row runs and a row whose file is an LFS pointer (a checkout without LFS) is skipped with "LFS object not fetched". Set,
a row of an unlisted gate is skipped, a pointer file fails with "LFS object missing", and an unknown name fails every
row. Push runs set `commit`; a `corpus=true` dispatch sets all three. A row of a `generated` directory whose file is
absent is skipped with "corpus not generated: <file>" when the variable is unset, and fails with that reason when the
variable selects the row's gate.

## Pending

A known deviation from the reference is a `pending` mark, never a mask or a wider tolerance:
`"pending": "docs/dforge/registers/2026-11-27-conformance-corpora.md#<row>"`, naming the register row that tracks it.
A pending row that still disagrees is skipped with the reason; one that now matches fails until the mark is removed and
the row closed; a crash fails whether or not the row is pending. `docs/dforge/` is git-ignored, so stage a register
file with `git add -f`.

## Adding a format

1. `<format>/source.json`: `url`, `sha256`, `size` of the pinned archive, `version`, `origin`, `licence`, and the
   `member` glob over archive member names. JPEG's is the list form: `set` (`commit`, `full` or `encode`), `byteCap`
   (generation fails when `cases/` and `references/` exceed it), `excluded` (`{id, reason}` entries left out, such as
   a file over bound B or of unclear licence), and `sources`, each with `name`, `kind` (`library`: the libjpeg-turbo
   archive the tools build against; `archive`: files taken by its `member` glob; `generator`: a source image for
   `jpeg_generate`), `url`, `sha256`, `size`, `version`, `origin`, `licence`, and optionally `member`, `mirror` (fetched
   when `url` is unavailable), `scales` and `scaleIds` (the scaled rows written, limited to those cases).
2. A reference tool `tools/conformance/<format>_reference.c` with the contract of `png_reference.c`: `<tool> <in> <out.pam>`
   exits 0 with a complete PAM, exits 2 with the library's message on stderr when the library refuses the file, and
   `--version` prints the library version. Add its `FORMATS` entry to `generate.py` (`source`, `pkg_config`, `apt`).
3. The register asset `conformance.<format>` in `register.json` (kind `corpus`, storage `lfs`, its gate, pathGlob
   `conformance/<format>/**`, owningDoc `conformance/README.md`, passCriteriaRef `conformance/<format>`) and the
   tolerance row `conformance/<format>` at depth 16 in `tolerances.json`. Commit them with the corpus: the register
   check needs a file under the asset's glob.
4. Generate in CI: `gh workflow run ci.yml --ref <branch> -f references=<format>`. The `references` job generates
   twice, fails when the two differ, and uploads artifact `conformance-<format>`.
5. Download it (`gh run download <run id> -n conformance-<format> -D <dir>`) and replace the format's `cases/`,
   `references/` and `manifest.json` with its contents; `git lfs ls-files` lists every case and reference. Commit and
   push; the push uploads the LFS objects. Add the upstream notice to `THIRD-PARTY-NOTICES.md`.
6. Mark each deviation the first push run reports as `pending` with its register row (`git add -f` the register).

## Verifying a committed corpus

`gh workflow run ci.yml --ref <branch> -f references=<format>:verify` regenerates the corpus and fails on any strict
difference from the committed one (a case, hash, outcome or reference file). A different `referenceMessage` or
`reference` block (another host's library version, compiler or OS) is only a notice. A plain `references=<format>`
dispatch carries the committed `pending` marks into its artifact and reports differences as notices, so a regeneration
can be committed.

## Value corpora

`icc` and `resample` hold numbers, not image files: samples, and the values a native reference computed from them
(Little CMS for `icc`, `stb_image_resize2.h` for `resample`). `generate.py`'s `FORMATS` entry gives them the kind
`values` and names the corpus's own generator, `tools/conformance/icc_generate.py` or `resample_generate.py`, which
fetches its pinned reference, checks its SHA-256, builds it with one `cc` call and writes every file of the corpus.
Each has its own theory (`IccConformanceTests`, `ResampleConformanceTests`, trait `Category=Conformance`) over its own
runner in `tests/Darkraise.Imaging.Testing` (`IccCorpus`, `ResampleCorpus`), and honours
`DARKRAISE_CONFORMANCE_GATES` like every other corpus.

```
conformance/<icc|resample>/
  source.json                  the reference's pin (URL, SHA-256, licence) and what the generator recorded (git)
  cases.json                   the case list (git)
  cases/**                     icc: profiles/*.icc, samples/*.u16|*.f32, malformed/*.icc; resample: raw source rows (LFS)
  references/**                the reference's values, raw little-endian (LFS)
```

There is no `manifest.json`: gate 3 reads only the codec corpora, and the `references` job takes `cases.json` as the
sign of a committed corpus. `cases.json` is `{schemaVersion, tolerances, cases, excluded}`:

- `tolerances` is keyed by the transform path for `icc` (`matrix`, `fast8`, `precise`) and by depth for `resample`
  (`u8`, `u16`, `f32`).
- An `icc` case is `{id, source, target, intent, bpc, sourceFormat, targetFormat, path, samples, expected}`; a
  `resample` case is `{id, source, filter, linearLight, format, sourceSize, targetSize, expected}`. Format tokens are
  lower case: the colour model, the bit depth (`f32` or `f16` for floats) and `p` after `rgba` for premultiplied
  (`gray8`, `rgba8p`, `cmyk16`, `rgbaf32`). `samples`, `source` and `expected` are paths inside the corpus.
- `excluded` lists `{id, reason}` for each case where the reference follows another convention than the design: the
  case and its reference stay in the corpus, the theory skips it, and a hand-computed test holds the design's answer
  (`ResampleManifestGuardTests` requires one per id).
- `icc` adds `malformed`, a hand-written list of `{file, exception}`: profiles under `cases/malformed/` and the
  exception type each must raise.

To regenerate, run `python3 tools/conformance/generate.py <icc|resample> --out <new dir>` (or dispatch
`references=<icc|resample>`, which generates twice and uploads artifact `conformance-<name>`), then replace the
corpus directory's files with the result. `--carry-from` is accepted and carries nothing, because the generator writes
every file. `references=<name>:verify` compares the regenerated directory with the committed one byte for byte and
names each file that differs (`differs:`), is not generated any more (`missing:`) or is not committed (`extra:`); a
committed file still held as a Git LFS pointer is named as such.

## Fonts corpus

`fonts` holds the font parser's cases and fontTools' reading of each (spec
`docs/dforge/specs/2026-12-15-font-parsing-design.md`, D11 and D12). It is a values corpus in `generate.py`'s
`FORMATS`, written whole by `tools/conformance/fonts_generate.py`: the first stage fetches the pinned fonts, the W3C
files listed in `tools/conformance/fonts_w3c.json` (checked by git blob hash) and the tool archives, builds FreeType
2.15.0 with `tools/conformance/font_reference.c` and Google `woff2` 1.0.3 (each source file with one `cc` or `c++`
call), and creates a virtual environment with the pinned fontTools 4.69.1 and brotli wheels (`--require-hashes`;
PyPI access needed on the first run); the second stage runs inside it. Two runs write the same bytes.

```
conformance/fonts/
  source.json                  the pins (fontTools, brotli, FreeType, woff2), every font's URL, SHA-256, project and
                               licence, each project's Reserved Font Names, the renamed fonts, the W3C commits (git)
  cases.json                   tolerances, cases and excluded W3C pages (git)
  cases/**                     the font files and cases/licences/ (LFS)
  references/<face>.json.gz    fontTools' reading of one face, gzipped JSON (LFS)
```

A case is `{id, file, class, features, faces | expect}` with optional `origin`, `format` (`Cff`: load the file with
`FontLoadOptions.Format = FontFormat.Cff`), `freetype` (`agrees`: FreeType's outlines and advances matched),
`warnings` (the tables a load reports a `FontWarning` for), `note` and, for a W3C case, `page` and `assert`.

- `faces` lists one entry per face, in face order: `reference`, the reading the face must give, and for a WOFF,
  WOFF2 or collection case the reading of the face it was made from (the generator checked that fontTools reads both
  alike), with `tableHashes` for the tables whose decoded bytes differ (WOFF2's rebuilt tables hashed from
  `woff2_decompress`'s output) and `absentTables` for those a WOFF2 encoder dropped (`DSIG`).
- `expect` is `accept` or `refuse` for a W3C file (the page's test glyph: `P` when the font must load, `F` when the
  fallback must show), or for a malformed case D9's contract: `{exception, stage}` with `stage` `load`, or `glyph`
  and the `glyph` whose outline fails, or `{warning}` naming the table dropped at load.
- `class` is one of `truetype`, `cff`, `cid-cff`, `cff2`, `variable-truetype`, `type1-pfb`, `type1-pfa`,
  `type1-stream`, `bare-cff`, `woff`, `woff2`, `ttc`, `otc`, `woff2-collection`, `w3c-woff`, `w3c-woff2`,
  `synthetic` and `malformed`; `features` are computed from the font. `FontCorpusFloorTests` requires every class and
  every promised feature to have a case with its references present.
- `tolerances` are in font units: `integer` 0 for codes, names, unscaled TrueType points and static advances, `cff`
  and `type1` 1/1024, `scaledComposite` 1/1024, `variation` 1/64 after variation, and `normalized` 1/8192 for
  normalized coordinates.

A reading holds `format`, `faceIndex`, `unitsPerEm`, `fontMatrix`, `bounds`, `glyphCount`, `tables` (tag to SHA-256
of the table's bytes), `names` (the selected names, fontTools' `getDebugName` order, and every record), `style`,
`cmaps` (every subtable with its mappings, or for format 14 its default and non-default variations), `bestCmap`
(the index `getBestCmap`'s order picks, or null), `glyphNames` (null when the face has none: `post` 3 and CID-keyed
faces), `instructions` (glyph id to bytecode, hex), `cff` or `type1` (encoding, charset or CIDs, subroutine counts,
FD indexes and dictionaries, font dictionary; Type1 adds `unicodeMap`), `verticalOrigins` (from `VORG`), `axes`,
`namedInstances` and `locations`: the default, each named instance and two off-instance locations, each with `user`
and `normalized` coordinates, `advances`, `leftSideBearings`, `advanceHeights` and `topSideBearings` (with `vmtx`),
`metrics` (the raw fields, `MVAR` applied) and per glyph `outlines` and `boxes`. An outline is a flat list of `M x y`,
`L x y`, `Q cx cy x y`, `C c1x c1y c2x c2y x y` and `Z`, quadratic segments explicit with their implied on-curve
points, from `getGlyphSet(location=…)` (a TrueType glyph is shifted by `lsb - xMin` as the glyph set shifts it); a
box is the control-point box of what was sent, or null.

Conventions the readings follow:

- A code mapped to glyph 0 is unmapped (fontTools drops it).
- `glyphNames` of a bare CID-keyed face holds the `cidNNNNN` names fontTools makes up; the font names no glyph, and the
  parser answers null.
- A Type1 face's glyph ids follow its `CharStrings` order with `.notdef` moved to 0 (FreeType's order); its
  `unicodeMap` takes each glyph name's single code point through the Adobe Glyph List, first glyph wins.
- An `avar` version 2 table contributes only its version 1 maps (D7); fontTools would apply both.
- fontTools reads no `post` 2.5: `synth-post25`'s names are the generator's, from Apple's standard order.
- A `gvar` font without `vmtx` has `advanceHeights` of 0 and `topSideBearings` from fontTools' phantom points; the
  font has no vertical metrics, and the parser answers null.
- A point-matched composite is drawn from `getCoordinates`, which the pen protocol cannot do.
- FreeType draws a CFF `seac` accent's contours before the base's, so the cross-check compares contours in any order;
  the readings keep fontTools' order. FreeType gives a bare CID-keyed CFF's glyphs by CID and, when its FDs carry a
  FontMatrix, its unscaled outlines in the top matrix's units, so that case is cross-checked at the reading's units
  per em in pixels.

To regenerate, run `python3 tools/conformance/generate.py fonts --out <new dir>` (or dispatch `references=fonts`)
and replace the directory's files with the result; `references=fonts:verify` compares byte for byte, the gzipped readings
unpacked.

## Unicode and shaping corpora

The text shaping plan (`docs/dforge/plans/2026-12-16-text-shaping.md`, D14) checks its Unicode algorithms and its
shaper against three values corpora in `generate.py`'s `FORMATS`, all written by `tools/conformance/shaping_generate.py`.

```
conformance/unicode/            (gate commit)
  source.json                   Unicode 16.0.0, each file's URL and SHA-256 (git)
  cases/*.txt                   BidiTest, BidiCharacterTest, LineBreakTest and GraphemeBreakTest, unchanged (LFS)
  cases/licences/               the Unicode License v3 (LFS)
conformance/shaping/            (gate commit)
  source.json                   the HarfBuzz 11.4.5 release archive's URL, SHA-256 and commit, fontTools, the UCD files
                                the generator reads, the licence texts, HarfBuzz's disabled test files, the running
                                cases per group, the byte count and its 25 MB budget (git)
  cases.json                    the fonts and the cases (git)
  exclusions.json               the cases a portable API cannot run, each with its reason (git)
  cases/<set>/<font>            the fonts with a confirmed licence (LFS)
  cases/licences/               OFL 1.1, CC0 1.0, Apache 2.0 and fontTools' MIT texts, HarfBuzz's COPYING and the
                                aots and text-rendering-tests licence files (LFS)
conformance/shaping-nightly/    (gate nightly, storage generated)
  source.json, cases.json       as above (git)
  cases/<set>/<font>            copied from the pinned archive by --materialize, never committed
```

The generator reads `test/shape/data/{in-house,aots,text-rendering-tests}` from HarfBuzz's release archive and writes
one case per `.tests` line (`@` lines are directives, `#` lines comments). A case goes into `shaping` when its font's
licence is confirmed (`aots` and `text-rendering-tests` by their licence files, an in-house font by OFL, CC0, Apache or
fontTools' MIT in name records 13 and 14) or when it names a system font; every other case goes into
`shaping-nightly` (decision 1). Both are written from one pass over the archive, so their split agrees.

`cases.json` holds `tolerances`, `groups`, `fonts` (each font's SHA-256, licence, archive member and, per face index,
its table tags as fontTools lists them) and `cases`, one compact line each:

- `id` is `<set>/<file stem>/<line>`, so the set, the `.tests` file and its line are the id's parts; the font is
  `cases/<set>/<file name of fontPath>`, `fontPath` being the line's own path (absolute for a system font).
- `options` is the line's hb-shape options as written; `args` holds those a shaper takes, parsed: `direction`,
  `script`, `language`, `features` (`{tag, value, start, end}`, code-point indices, `end` exclusive, null for
  unbounded), `variations` (`{tag, value}`, user coordinates), `fontSize`, `fontPtem`, `clusterLevel`, `bot`, `eot`,
  `removeDefaultIgnorables`, `preserveDefaultIgnorables`. What the expectation shows follows from `options`:
  `--no-glyph-names` (ids), `--ned` (neither clusters nor advances), `--no-clusters`, `--no-positions`,
  `--no-advances`, `--show-flags`.
- `text`, `before` and `after` are code points (`--unicodes`, `--unicodes-before`, `--unicodes-after`).
- `expected` is HarfBuzz's expectation, `*` when it asserts only that shaping completes. `glyphs`, where it differs,
  is the same text with each glyph name that a single glyph of the face bears turned into its id (`post` 1 or 2, else
  a non-CID CFF charset, as HarfBuzz names glyphs; `gidN` is glyph N); a name two glyphs share stays a name.
  Clusters are hb-shape's code-point indices. Offsets HarfBuzz leaves out are 0, and so is a missing y advance.
- `script` (ISO 15924, guessed from the text as `hb_buffer_guess_segment_properties` does), `direction`, `shaper`
  (a port of `hb_ot_shaper_categorize` over the GSUB script `hb_ot_layout_table_select_script` picks: `default`,
  `arabic`, `hebrew`, `indic`, `khmer`, `myanmar`, `myanmar-zawgyi`, `use`, `thai`, `hangul`), `gsubScript`,
  `lookups` (the `GSUB-<type>` and `GPOS-<type>` the enabled features reach, nested and extension lookups included,
  so a superset of those applied), `uses` (`kern` and `kern-<version>-<format>`, `fallback-positioning`,
  `fallback-spaces` and `kern` only where positions are asserted, `vertical`, `variations`, `feature-variations`,
  `variation-index`, `arabic-fallback`, `vowel-constraints`) and `group`: the latest shaping phase whose work the case
  needs, in the order `basic`, `gsub`, `gpos`, `extended`, `arabic`, `indic`, `use`. A case with no readable face
  has no shaper or group.

`tolerances`: glyphs, clusters and flags exactly; `positions` 0 font units for a static font at its units per em,
`scaledPositions` 1 at another `--font-size` or under variations (HarfBuzz rounds each value at its scale).

`exclusions.json` lists each case a portable API cannot run with one reason, tried in this order:
`disabled-upstream` (a file of HarfBuzz's `meson.build` disabled list, or a file whose `@shapers` directive leaves out
the `ot` shaper: `directwrite.tests` and `kbts.tests` hold other shapers' output), `system-font` (an absolute font
path), `dfont`, `option-not-offered` (`--shaper=fallback`, `--not-found-variation-selector-glyph`), `hinted-funcs`
(`--font-funcs=ft`), `extents` (`--show-extents`) and `aat` (HarfBuzz 11.4.5 applies `morx` or `mort` there, horizontal
or with no `GSUB`, `kerx` unless the face has both `GSUB` and `GPOS`, or `trak` with `STAT`). `deviation` marks a case
that runs and differs, each with a Log line in the plan: at most 20, two in one file, none in `emoji-clusters.tests`.
`ShapingExclusionTests` derives every reason again from the case and its face's recorded tables, and checks those
tables against the font files present; `ShapingCorpusFloorTests` requires each shaper, lookup type, `kern` format and
fallback the plan names to have a running case over both sets and pins each group's running cases.

To regenerate, run `python3 tools/conformance/generate.py <unicode|shaping|shaping-nightly> --out <new dir>` and
replace the directory's files; the shaping sets need the pinned fontTools environment `fonts_generate.py` builds.
`python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly`
copies the nightly fonts.

## SVG corpus

`svg/cases/resvg.zip` holds the tests of resvg 0.45.1 unchanged (`source.json` names the archive and its licence): 1,695
documents with resvg's picture of each, the fonts and the pictures they use. `SvgConformanceTests` draws every one with those
fonts and counts the pixels whose colour differs by more than 24 of 255 in a channel; up to 0.2 % of a picture may.

250 pictures differ by more. For each, `approved/` in the archive holds the framework's own picture, which is then what the
drawing is compared with, and `cases.json` one of thirteen reasons. Most are smoothing of edges (134) and of enlarged pictures
(33), and files linked from the document, which the framework never reads (22). Where the two differ in more than smoothing the
pictures were compared with Chrome's, and the framework's is as near to it or nearer, but for three: the fonts of the generic
families, the picture size chosen for a colour glyph, and one shift in a text with letter spacing.

To approve a picture that changed for a good reason: run the tests with `DARKRAISE_SVG_PICTURES=<new dir>`, look at the
pictures written there, and pack them with `python3 tools/conformance/svg_generate.py ARCHIVE <dir>`. A picture that no rule in
the tool gives a reason fails the run.

## EPUB corpus

`epub/cases/epubcheck.zip` holds the books and files of epubcheck 5.4.0's tests (`source.json` names the archive and its
licence), each content once; its `files.json` says which scenario has which. Fonts and pictures over 60 KB are replaced, because
no check reads more than their first bytes. `cases.json` holds, for each of the 922 scenarios, the messages epubcheck has for it,
and `EpubValidatorConformanceTests` compares the findings of `EpubValidator` with them: the same ids at the same level, the same
number of times except for usages, and no other where the scenario says that there is none. `cases.json` gives the reason of the
six scenarios that differ; one that agrees again fails until it is taken out.

To regenerate, run `python3 tools/conformance/epub_generate.py ARCHIVE`, which keeps the reasons.

## Archive corpus

`archives/cases/archives.zip` holds test files up to 64 KB of libarchive 3.8.12 (BSD-2-Clause) and SharpCompress 0.50.12 (MIT);
`source.json` pins both. `cases.json` holds the length and the MD5 of every file that bsdtar, 7-Zip or unar unpacks from each,
the password or the encoding of its names where it needs one, and `isRefused` where `ArchiveFile` does not read it by design.
`ArchiveConformanceTests` compares them. `cases.json` gives the reason of the seven that differ; one that agrees again fails until it
is taken out. Files damaged on purpose are left out; the fuzz target covers such ones.

To regenerate, run `python3 tools/conformance/archives_generate.py LIBARCHIVE SHARPCOMPRESS TOOLS`, which keeps the reasons.

## Kindle corpus

`kindle/cases/kindle.zip` holds two books of Project Gutenberg, each as the KF8 and the older file its site offers, and nine
small books the generator writes itself, one for each part of the formats. `cases.json` holds for the first the hash of the text
of the EPUB of the same book, without white space, and for the others their text and table of contents.
`KindleConformanceTests` compares them, and checks that every link leads to a place that is there. The small books were read
with libmobi's `mobitool` when they were made, which gave the same parts.

To regenerate, run `python3 tools/conformance/kindle_generate.py FOLDER`; the tool names the files it needs. With `--seeds DIR` it
writes the small books for the fuzz target `kindle-read` too.

## HTML corpus

`html/cases/html.zip` holds the tree tests of web-platform-tests (`trees/`) and the tokenizer tests of html5lib (`tokens/`),
unchanged. `HtmlConformanceTests` runs all but those that need scripts, processing instructions or `selectedcontent`: 1,823
trees and 6,913 token lists, with no tolerance; only the case of SVG and MathML names is not compared.

## Audio tags

`audio-tags/cases/audio-tags.zip` holds 18 tones of one second in MP3, MP2, MP4, FLAC, Ogg Vorbis and Opus, made by FFmpeg, some
with tags that mutagen wrote, and in `cases.json` what mutagen and ffprobe read in them. `AudioTagsConformanceTests` compares
all of it, and checks of rewritten copies that they have the new tags and the same sound.
`tools/conformance/audio_tags_generate.py` writes the archive.

## Audio decoding

`audio/cases/audio.zip` holds 38 short sounds that FFmpeg 7.1 encodes: FLAC, MP3, MP2, Opus, Vorbis and uncompressed sound, in their
own files and in the containers, with the samples that FFmpeg, or libopus for Opus, decodes from them. `AudioConformanceTests` compares
the samples. `tools/conformance/audio_generate.py` writes the archive.

`aac/cases/aac.zip` holds 25 short sounds of AAC, encoded by FFmpeg (low complexity) and fdkaac (high efficiency), with what FFmpeg
decodes; the same test compares them. `tools/conformance/aac_generate.py` writes the archive.

## Video decoding

`video/cases/video.zip` holds 40 short clips of VP8 and VP9 and in `cases.json` the MD5 of every frame: 27 that FFmpeg 7.1 writes with
libvpx in every depth and layout of colours, and 13 test vectors of libvpx for what its encoder cannot be asked for, such as pictures
that change their size. `VideoConformanceTests` compares all frames, on one thread and on four, and after seeks.
`tools/conformance/video_generate.py` writes the archive.

## Media containers

`media/cases/media.zip` holds 43 small files of MP4, Matroska, transport streams, Ogg and IVF that FFmpeg 7.1 writes from its own test
pictures and tones, a chained Ogg file, and `cases.json`: the tracks and packets that ffprobe finds, with their times, keys, sizes
and SHA-256. `MediaConformanceTests` compares what the reader finds, and copies each file into every container that can hold it.
`tools/conformance/media_generate.py` writes the archive and says where ffprobe's answer is changed and why. With
`DARKRAISE_MEDIA_DIR` naming a folder the test writes the copies there, and `media_generate.py --check <folder>` decodes each with
FFmpeg beside its source and exits 1 when pictures or sound differ.

## OCR

`ocr/cases/ocr.zip` holds four models of tessdata_fast (that for Vietnamese whole, those for English, Japanese and Arabic without
their lists of words), 188 drawn lines and 13 pages that Chrome draws, and in `cases.json` what Tesseract 5.5.0 reads in the
lines and what the pages say. `OcrConformanceTests` compares the words of the lines, where they come from and the place of each
character exactly, and how sure they are within 0.001; the pages may have at most the share of wrong characters that the test
names, because the layout of pages is not Tesseract's. `tools/conformance/ocr_generate.py` writes the archive.

## Office files

`office/cases/office.zip` holds the sample files of calamine, python-docx, python-mammoth and python-pptx, 210 in all, and in
`cases.json` what other programs read in them: python-docx the paragraphs and tables of a document, openpyxl the values, formats
and formulas of a workbook, LibreOffice the text a cell shows, python-pptx the shapes and notes of a presentation. SheetJS's
tables add about 2,400 numbers in formats as Excel shows them. `OfficeConformanceTests` compares all of it, and a saved copy with
its original. `tools/conformance/office_generate.py` writes the archive and says of each file it does not compare why the other
program is wrong or reads something else on purpose.

## Markdown corpus

`markdown/cases/markdown.zip` holds the specifications of CommonMark 0.31.2 and of GitHub Flavored Markdown 0.29 with their
examples, and the regression and extension tests of cmark and cmark-gfm, unchanged. `MarkdownConformanceTests` compares the HTML
of each example; fifteen of GitHub's are left out by name, for the differences that `src/Darkraise/Documents/README.md` lists.

`python3 tools/conformance/markup_fetch.py` fetches both corpora from the pinned commits and tags; `--check` compares them with
the committed ones.

## DjVu corpus

`djvu/cases/djvu.zip` holds pages the generator draws and the tools of DjVuLibre 3.5.28 and minidjvu pack, one for each part of
the format (masks, shared shapes, wavelet pictures of odd sizes, palettes, layers, fax masks, turned pages, a document in one
file and in four), and two newspaper pages in the public domain, whose masks have refined shapes and start their decoder anew.
`cases.json` holds the size, the SHA-256 of the pixels and the text of each page as `ddjvu` and `djvutxt` give them.
`DjvuConformanceTests` compares them, with no tolerance.

To regenerate, run `python3 tools/conformance/djvu_generate.py FOLDER` (Docker and numpy); `source.json` has the addresses of the
two pages it needs. With `--seeds DIR` it writes the small files for the fuzz target `djvu-read` too.

## PDF corpus

`pdf/cases/pdfium.zip` holds the PDF files of PDFium's tests, unchanged (`source.json`), and under `made/` six that qpdf wrote for
the kinds of encryption and packing they lack. One file of PDFium's is left out, because virus scanners rightly know it as an
exploit. `cases.json` has for each of the 358 files its pages, which are PDFium's, and a hash of a dump of all its objects, which
are qpdf's, streams unpacked. Where they are not, `pages` and `differs` name the reason: PDFium counts pages that are not
there (8 files) or refuses a file that can be read (4), and qpdf keeps a line break that is not data, writes null for a missing
object, adds what a damaged object lacks, or refuses the file.

`texts.json` has the characters of each page with their kinds and places (tenths of a point), the bookmarks and the attachments of
the 149 files that have any. They are PDFium's, run without the fonts of the system, in every file whose pages are; the glyphs'
boxes were compared too, and differ only where the font is not in the file (`boxes`, 8 files).

To renew it after a change of the reader: run `PdfConformanceTests` with `DARKRAISE_PDF_DUMPS=<new dir>` and then
`python3 tools/conformance/pdf_generate.py cases <dir>`, which compares the dumps with both programs, writes `cases.json` and `texts.json`, and prints every
difference. One of no known kind fails it.

`pdf/cases/pages.zip` is for the drawing of pages. It holds the files that PDFium's `pixel` tests have as templates (`pdf/`),
PDFium's picture of the first three pages of each file of both archives (`pdfium/`, a pixel a point, without the fonts of the
system), and the framework's own picture of each page that differs from it in more than 0.5 % of the pixels (`approved/`), where
a pixel differs when one of its colours is more than 48 of 255 away. `pages.json` names the reason of each approved picture. No
page may differ from its picture by more than that share, so an approved one also notices a change.

To renew it after a change of the drawing, look at the pages that fail, build `tests/Darkraise.Tests`, run `PdfPictureTests` with
`DARKRAISE_PDF_PICTURES=<new dir>`, and then `python3 tools/conformance/pdf_pages.py approve <dir>`. A page that differs needs its
reason in the script first, and one that no longer does must lose it. `pdf_pages.py pack <PDFium's testing/resources>` makes the
archive anew. Scan it with a virus scanner before committing it.

## Serving corpus

`serving` checks `ImageServer.Serve` (spec `docs/dforge/specs/2026-12-11-serving-pipeline-design.md` §8, acceptance
A2, A3, A5 and A8). It is a values corpus in `generate.py`'s `FORMATS`, but its references are written by its test,
not by its generator: `tools/conformance/serving_generate.py` writes the sources and the case list, and
`ServingConformanceTests` writes each reference from the composition once Serving's bytes equal it.

```
conformance/serving/
  source.json                  the photograph's pin, the ICC profiles of conformance/icc it embeds, the encoder versions,
                               and every source's SHA-256 (git)
  cases.json                   the case list (git)
  sources/**                   the sources, built by Pillow (LFS)
  references/<case>-<i>.<fmt>  output i of each case, as the composition encodes it (LFS)
```

The sources are libjpeg-turbo's `testorig.ppm` photograph (pinned as in `png-encode`) resized, and fixed patterns,
encoded by Pillow 12.3.0 with libjpeg-turbo, libwebp 1.6.0 and zlib 1.3.1: JPEG baseline (with EXIF and XMP),
progressive, a 2048x1344 one served to a box an eighth of its size, CMYK with and without an ICC profile, gray and
Display P3; PNG RGBA and gray; APNG; animated GIF; WebP lossy, lossless and animated; BMP, TGA, PNM, QOI and ICO; the
eight EXIF orientations of JPEG, PNG (eXIf) and WebP; and the largest full-canvas animated case of
`serving-memory.json`. `cases.json` is `{schemaVersion, cases}`; a case is `{id, source, sha256, outputs}` with,
where it applies, `decodedSize` (the size the scaled decode must deliver), `orientation`, `uprightSize` and
`corners` (`tolerance` and the four upright corner colours, top left, top right, bottom left, bottom right). An output
is `{format, size, mode}` with optional `allowUpscale`, `linearLight`, `animate`, `metadata` (a `MetadataScope`) and
`profile` (`display-p3`), the request form `darkraise-memory-probe serve` reads.

Three theories read it (trait `Category=Conformance`, gate `commit`): `ServingConformanceTests.Serve_equals_composition`
serves every case and compares each output with the composition computed in the test (the same decode at the scale
Serving decoded at, `Resampler.Resize` in stored orientation with Cover's centred region, `ColorConverter`, the EXIF
orientation applied by hand, then the same encoder and options; an animated output is the push path fed whole
composed frames) and with the committed reference; `Upright_corners` decodes each orientation case's output and
compares its corners and aspect ratio with the upright image; `ServingMemoryTests.Peak_within_budget` finds the
smallest budget that does not refuse each case (halving from 256 MiB, then bisecting to 1 MiB, in process) and runs the
probe at it, whose peak must not pass it.

To regenerate, run `python3 tools/conformance/generate.py serving --out <new dir>` (the photograph is fetched into the
conformance cache; the ICC profiles of `conformance/icc` must be fetched from Git LFS), replace the corpus's
`source.json`, `cases.json` and `sources/` with the result, then write the references with
`DARKRAISE_WRITE_SERVING_REFERENCES=1 tools/test.sh --project core "FullyQualifiedName~ServingConformanceTests"`. A
Pillow, libjpeg-turbo, libwebp or zlib version other than the pinned one is reported as a notice and may change the
sources' bytes. `references=serving:verify` compares the regenerated files with the committed ones, `references/`
excepted.

## AVIF encode corpus

`avif-encode` checks `AvifCodec`'s encoder (spec `docs/dforge/specs/2026-12-11-serving-pipeline-design.md` §8,
acceptance A19, A23 and A24). It is a values corpus in `generate.py`'s `FORMATS`, written whole by
`tools/conformance/avif_generate.py`.

```
conformance/avif-encode/
  source.json            the generator, the photograph it reads and the avifenc configuration (git)
  encode.json            the pinned libavif, libaom and dav1d versions, each source's SHA-256 and the cases (git)
  sources/<name>.png     the sources, PNG with stored deflate blocks so every zlib writes the same bytes (LFS)
  references/<case>.json our file's size and SHA-256, the reconstruction's and both decoders' SHA-256 and the
                         avifenc size and PSNR (LFS)
```

The sources are gradients and a graphic from fixed seeds, `webp-encode`'s photograph as RGB, 1x1, one row, odd sides,
a 2056-pixel-wide strip above level 2.0's width, gray at 8 and 16 bits, an alpha gradient, 16-bit RGB and three
animation frames. A case is `{id, files}` with the options `AvifRoundTrip.CaseOptions` reads: `quality`,
`alpha_quality`, `lossless`, `speed`, `depth`, `layout` (`420`, `422`, `444`), `matrix` (`bt601`, `bt709`,
`bt2020ncl`, `identity`), `range` (`full`, `limited`) and, for the animation, `delay_ms`. The `floor-*` cases encode
the photograph, a gradient and the graphic at qualities 30, 50, 70 and 90 and speeds 6 and 9; the others cover sizes,
gray, alpha, depths, layouts, matrices, ranges, quality 100, lossless and the sequence.

The generator builds the references of `avif_tools.json` (`avif_build.py`) and `tools/conformance/avif-encode-host`,
encodes every case with the host (`--sources`), decodes each file with dav1d and with libaom's decoder
(`avif_reference decode`) and fails unless both decodes equal the encoder's colour and alpha reconstructions byte for
byte. For each still case it runs `avif_reference avifenc` with the case's settings (libavif driving libaom,
`tune=psnr`, palette and intra block copy off, one thread) and records libaom's file size and per-plane PSNR against
the source as libavif converts it. It then encodes 32 random cases from seed 20261211 the same way, checks them and
keeps nothing of them.

Two theories read it (trait `Category=Conformance`, gate `commit`): `AvifEncodeConformanceTests.File_and_reconstruction_hashes`
encodes every case and compares our file's SHA-256 and the reconstruction's with the recorded file and decode hashes;
`Quality_floor` computes, per source and speed, the Bjontegaard rate difference of our sizes and 6:1:1 weighted PSNRs
(our reconstruction against `AvifColourInput`'s planes, which are libavif's) against the recorded avifenc numbers, and
fails above +5% as the mean over the three sources or above +10% for one.

To regenerate, run `python3 tools/conformance/generate.py avif-encode <new dir>` (`webp-encode`'s photograph must be
fetched from Git LFS) and replace the corpus's files with the result. `references=avif-encode:verify` compares the
regeneration with the committed corpus byte for byte.

## AVIF decode corpora

Four values corpora check the AVIF decoder (plan `docs/dforge/plans/2026-12-16-avif-decode.md`, D12 and D13), all
written by `tools/conformance/avif_decode_generate.py` in one pass over the same inputs:

| Directory | Gate | Storage | Holds |
|---|---|---|---|
| `avif-decode` | `commit` | LFS | generated AVIF files and the committable libavif and av1-avif files |
| `av1-streams` | `commit` | LFS | all-intra sequences, composed streams and every `avif-decode` item and sample as OBUs |
| `avif-decode-full` | `nightly` | generated | the libavif and av1-avif files the commit set leaves out |
| `av1-streams-full` | `nightly` | generated | libaom 3.14.1's IVF test vectors, each cut at its first inter frame |

```
conformance/<directory>/
  source.json            the pins, the licence allowlist and what was placed elsewhere or excluded, and why (git)
  cases.json             {schemaVersion, cases}: one row per file with its references (git)
  cases/**               the files: <id>.avif, <id>.ivf, items/<avif id>--item-<n>.obu (LFS; ignored in -full)
```

A row is `{id, file, sha256, bytes, origin, licence, classes, expected, ruling}` and its references.
`expected` is `{outcome: "decode", frames, warnings}` or `{outcome: "exception", exception}` with
`MalformedFileException`, `UnsupportedFormatException` or `ImageLimitExceededException`; `ruling` says which decision
gives it. An `avif-decode` row adds libavif's container `facts` (and `lenient` ones when the strict reading fails),
`grids`, `primary` and `payloads`: each AV1 payload's role, `frames` and `uses`. A stream row adds `frames` and
`uses`; a composed row its `recipe`, a generated AVIF row its encode `recipe`, a fetched row its `fetch` pin
(`url`, `sha256`, and `member` in libavif's archive or `units` kept of an IVF). Each frame holds the plane MD5s with
grain on (`grain`) and off (`noGrain`) as dav1d decodes them, the whole-frame MD5 and, for 4:0:0, libaom's
(`frameAomMd5`). `uses` counts frames by feature from the headers (`av1_headers.py`: depth, layout, profile, hidden,
superres, film grain, quantizer matrices, segment features, deltas, tiles) and blocks by tool from libaom-inspect
(palette, intra block copy, chroma from luma, filter intra, delta q and loop filter, restoration types, each transform
type). Where libavif reads a file otherwise than the ruling, the row has `difference` and `source.json` lists it.

The generator builds `avif_tools.json`'s references (`avif_build.py`), encodes the cases of `generated_cases()` from
`webp-encode`'s photograph and fixed patterns with `avif_decode_encode` (each D3 tool forced by the options its row
names), rewrites containers where a case needs it, and decodes every payload with dav1d and with libaom's decoder;
any difference between the two stops it for a generated case, and an external file they decode differently is listed
in `source.json`'s `excluded` with both results. A generated case whose ruling is not the outcome it was written for
also stops it. External files are placed by licence: a file is committed only under a licence of `source.json`'s
`licences` (redistribution and commercial use allowed) and at 1 MiB or less; the others go to `avif-decode-full`
with their reason in `placedElsewhere`. libaom's test vectors state no licence, so they run in `av1-streams-full` only.

`AvifCorpusFloorTests` holds the lists: each case class of D12 has a case, each D3 tool has a commit-gate case whose
use count is above zero, and the commit set stays under 25 MB. `AvifCorpusLicenceTests` fails on a committed file
without a row, on a licence outside the allowlist and on a licence `THIRD-PARTY-NOTICES.md`'s "AVIF conformance
corpus" section does not name.

To regenerate, run `python3 tools/conformance/generate.py <directory> <new dir>` (about 6 minutes after the
references are built; `webp-encode`'s photograph must be fetched from Git LFS) and replace the directory's files with
the result; `references=<directory>:verify` compares the regeneration with the committed directory byte for byte.
`generate.py avif-decode-full --materialize <dir>` (and `av1-streams-full`) fetches each row's file by its pin and
checks its SHA-256; the nightly corpus job does that for both.

## AV1 vectors

`av1-vectors/<kernel>.json` (asset `verification.av1-vectors`, plain git, gate `commit`) holds the results of
libaom 3.14.1's own functions on seeded inputs, for the AVIF encoder's ported kernels; C# tests read them through
`Av1Vectors.Load(kernel)`. `tools/conformance/av1_vectors.c` computes them, built by `avif_build.py` against the pins
of `avif_tools.json` (its header lists each kernel's input and output fields), and
`python3 tools/conformance/av1_vectors.py <kernel>...` writes them, one case per line, refusing a file above 2 MiB.
`entenc` drives the range encoder through `aom_writer`; its `cdfs` are the CDFs after the last operation, and
`RangeDecoderTests` decodes each case's bytes back to its operations. `av1-headers` runs no libaom: it is
`av1_headers.py`'s record of every `av1-streams` case (with the case's SHA-256, or the tool's refusal as `error`),
which `Av1HeaderTests` holds the decoder's OBU, sequence header and frame header readers to;
`python3 tools/conformance/av1_vectors.py av1-headers` rewrites it after the corpus changes.
`obu-header` is the sequence header OBU libaom writes after one all-intra frame, over depths, layouts, ranges, CICP
values (sRGB identity included), still and sequence headers, speeds 6 and 9 and sizes up to level 6.0.
Every kernel that encodes runs libaom with deltaq-mode=0 and enable-cdef=1, as the encoder codes, unless it turns
the loop filters off. `cdef` runs `av1_cdef_filter_fb` on seeded windows; `cdef-search` encodes each frame twice,
CDEF off then on, and keeps the first decode (the deblocked frame the search reads), the skip map, libaom's CDEF
parameters and unit indices, and a hash of the second decode. `quality-map` encodes a small image through libavif
at each quality 0-100 (tune=psnr, as `avif_reference` drives libaom) and reads the base qindex back with libaom's
decoder, so it holds libavif's quality-to-quantizer step and libaom's quantizer-to-qindex table together.

The encoder's default CDFs (`Codecs/Avif/Av1/Entropy/DefaultCdfs.cs`) are generated from the same build by
`python3 tools/conformance/av1_cdf_tables.py`, which prints the digest `RangeEncoderTests` holds; `--digest` prints it
alone.

## HEVC vectors

`hevc-vectors/<kernel>.json` (asset `verification.hevc-vectors`, Git LFS, gate `commit`) holds the results of HM-18.0's
own functions on seeded inputs, for the HEIC decoder's HEVC kernels. `tools/conformance/hevc_vectors.cpp` computes
them, built by `hevc_build.py` against HM with the four patches `conformance/hevc/source.json` pins (its header gives
the array encoding), and `python3 tools/conformance/hevc_vectors.py <kernel>...` (or `--all`) writes them, one case
per line, refusing a file above 2 MiB. The kernels: `transform` (inverse DCT per size and the 4x4 DST), `dequant`
(flat and explicit scaling lists), `intra` (the 35 modes per size), `deblock-luma` and `deblock-chroma` (HM's edge
decisions and filters), `sao`, `cabac-init`, `cabac` (seeded bin strings with seeded context states and bypass runs)
and `binarization` (unary-max, exp-Golomb, `coeff_abs_level_remaining`, last position); the CABAC and binarization
kernels fail in the harness unless HM's decoder reads back what its encoder wrote.

`syntax-trace` runs no harness: it is the patched `TAppDecoder`'s trace (`DARKRAISE_HM_TRACE`, one
`@ <name> <x> <y> <values>` line per CTU-layer syntax element) of the first N CTUs of each `conformance/hevc` case
whose `cases.json` row carries `"trace": N`, with the case's SHA-256, which `HevcSyntaxTraceTests` compares element by
element; `python3 tools/conformance/hevc_vectors.py syntax-trace` rewrites it after the corpus changes.

## HEVC corpus

`conformance/hevc` (asset `conformance.hevc`, gate `commit`, `cases/` in Git LFS) checks the HEIC decoder's HEVC layer
(plan `docs/dforge/plans/2026-12-16-heic-decode.md`, D2, D11 and D13). `tools/conformance/hevc_generate.py` writes it,
about 250 KB of streams in 10 seconds once `hevc_build.py` has built the references:

```
conformance/hevc/
  source.json            the HM pin and patches (read by hevc_build.py), the oracle, licences, byte cap and groups
  cases.json             {schemaVersion, cases}: one row per stream
  cases/<id>.hevc        Annex B streams, one picture each (LFS)
```

Each decode case is encoded by `TAppEncoder` from a crop of a Kodak image (or a seeded noise or glyph pattern) with
the options its `recipe` lists, and is kept only when the patched `TAppDecoder` checks the picture against the
stream's MD5 hash SEI and `dec265`'s output equals HM's. Its row holds the group (`unfiltered`: deblocking and SAO off;
`filtered`; `structure`: slices, dependent segments, tiles, wavefront, partial CTBs, conformance windows and two
header forms HM never writes), `pictures` (size, layout, the depth of luma and chroma, the hash SEI and the MD5s of
the cropped output planes as 16-bit little-endian samples), `parameterSets` and `sliceHeaders` (every element HM's
trace reads, a repeated name as a list, under HM's names) and `uses`: patch 2's decision counts (PCM, bypass and
NxN CUs, transform-skip blocks, hidden signs, non-zero QP deltas, SAO band and edge CTB components, deblocked and
strong-filtered edges, strong intra smoothing, independent slices when more than one, dependent segments, entry
points) with what the headers switch on (depths, layout, CTB size, scaling lists, tiles, wavefront, the deblocking
controls, chroma QP offsets, the conformance window). A row with `"trace": N` is one whose first N CTUs hold its
chosen tool; `hevc-vectors/syntax-trace.json` keeps them.

A `malformed` or `unsupported` row expects `{outcome: "exception", exception, stage}`, the stage naming the NAL unit at
fault (`nal`, `vps`, `sps`, `pps`, `sei`, `slice-header`, `slice-data`). Most rewrite one header element of a decode
case (`base`): the element's bits are located from the trace, replaced (`fault` gives the old value and the new one,
or the inserted bits), and the RBSP is rebuilt with its trailing bits and escaped again; the generator first checks
that rewriting with the old values gives the base stream back. Others cut a NAL unit short or set a forbidden NAL
header value, carry one of patch 3's slice data faults, or are range-extension formats HM writes (4:2:2, 4:4:4, 12-bit,
implicit RDPCM). D11's SAO offset and band position ranges and `num_extra_slice_header_bits` have no malformed case:
their codes cannot leave the range.

`HevcCorpusFloorTests` reads only `cases.json` and `source.json`: each D2 tool has a commit-gate case whose use count
is above zero, each group and each fault stage has a case, and the corpus stays under its byte cap. To regenerate, run
`python3 tools/conformance/generate.py hevc <new dir>`, replace the directory's files with the result, and rewrite the
syntax trace (`hevc_vectors.py syntax-trace`); `generate.py hevc --verify <new dir> <committed dir>` compares a
regeneration byte for byte.

### JCT-VC streams (`hevc-jctvc`)

`conformance/hevc-jctvc` (asset `conformance.hevc-jctvc`, gate `nightly`, storage `generated`) holds the HEVC_v1
conformance bitstreams of ITU-T H.265.1, each cut to its intra pictures. ITU publishes them under "All rights
reserved", so only `source.json` and `cases.json` are committed; `tools/conformance/hevc_jctvc_generate.py` writes
them, and `tools/conformance/hevc_jctvc.json` pins all 147 zips of ITU's listing by SHA-256 (`--pin` rewrites it).

```
conformance/hevc-jctvc/
  source.json            the oracle, the licence, the totals and each excluded zip with its reason (git)
  cases.json             {schemaVersion, cases}: one row per zip (git)
  cases/<id>.hevc        the cut streams, written by --materialize (ignored)
```

The cut keeps every VPS, SPS, PPS, end of sequence and end of bitstream NAL unit, and every access unit whose slice
segments are all I slices, with its other non-VCL NAL units; it drops reserved VCL types. A zip becomes a row only when
HM's decode of the whole stream equals the zip's own MD5 of the decoded YUV, HM checks each kept picture's hash SEI in
the cut, and each kept picture's samples equal the whole decode's. A row holds the zip's `fetch` pin (`url`,
`sha256`, the bitstream's `member`), the cut stream's `sha256` and `bytes`, `classes` (`main` or `main10`) and
`pictures` in decoding order: NAL unit type, POC, size, layout, depths, the hash SEI (MD5, CRC or checksum, or null)
and the `output` plane MD5s as 16-bit little-endian samples (null for `pic_output_flag` 0). Zips the checks refuse are
in `source.json`'s `excluded`; seven are excluded now, among them cuts that keep an intra picture whose reference
picture set names a picture the cut removed, for which HM inserts a lost picture or asserts.

`generate.py hevc-jctvc --materialize <dir>` fetches each row's zip (eight at a time), cuts it again in Python and
checks the cut's SHA-256; the nightly corpus job does that. To regenerate, run `python3 tools/conformance/generate.py
hevc-jctvc <new dir>` (about 12 minutes once `hevc_build.py` has built the references and the zips are cached) and
replace the two files with the result.

## HEIC corpus

`conformance/heic` (asset `conformance.heic`, gate `commit`, `cases/` and `references/` in Git LFS) checks the HEIC
codec over the shared HEIF layer (plan `docs/dforge/plans/2026-12-16-heic-decode.md`, D5-D8 and D13, and the layer's
rulings). `tools/conformance/heic_generate.py` writes it, about 2 MB in four minutes once `hevc_build.py` has built the
references:

```
conformance/heic/
  source.json            the references' versions, the inputs, licences, total bytes and every difference from libheif
  cases.json             {schemaVersion, cases}: one row per file
  cases/<id>.heic        the files (LFS)
  references/<id>/       raw planes of at most 256x256 samples, 16-bit little-endian (LFS)
```

Most files are built by the generator's own box writer around HM intra streams of Kodak crops: one per class the plan
names (single images at 8 and 10 bits, VUI and `colr` nclx colour, neither, ICC, Exif, XMP, grids with a partial last
row and column and with `dimg` reversed, `iden`, alpha coded 4:0:0 and 4:2:0, limited-range, premultiplied and as a
grid, both alpha URNs, depth with and without its depth representation SEI in `auxC`, Apple's gain-map URN, `clap`,
`irot` and `imir` on the image or on a depth map), and the files the rulings refuse with their exception. Three are
written by libheif: `heif-enc` from a Y4M picture and `heic_reference encode` with alpha, plain and premultiplied.

A row holds the file's `sha256`, `classes`, `primary` item, `expected` outcome (`decode`, or `exception` with its type)
and `ruling`; `items`, each coded item's size, layout, depths and plane MD5s as `dec265` decodes its `hvcC` and data
(cropped to the conformance window; HM's decode must be equal), with `raw` plane files for small items; `assembled`,
the MD5s of each grid and `iden` item's planes as libheif assembles them, before alpha rescaling; `colour`, what ruling
5 and D5 resolve (`colr`, else the VUI, else BT.601 with the stream's range and warning `heif.colour-unspecified`);
`auxiliary`, each auxiliary image with its kind, URN, stored size, depth, raw transforms and depth representation; and
`libheif`, libheif's own facts. Where libheif reads a file otherwise than the rulings (its default matrix is 2, not
BT.601, and it decodes seven files the rulings refuse), the row's `difference` says how and the expected value is the
ruling's. `HeicCorpusFloorTests` reads only `cases.json`: every class has a case. To regenerate, run `python3
tools/conformance/generate.py heic <new dir>` and replace the directory with the result; two runs write the same bytes.

The serving probe's HEIC inputs live beside it in `serving/heic-probe/` (asset `serving.heic-probe`, gate `commit`,
Git LFS): `python3 tools/conformance/heic_generate.py --probe-out <dir>` writes a grid of one 512x512 HM tile, repeated,
at 1008x756, 2016x1512, 3024x2268 and 4032x3024 with `probe.json`, under 400 KB. The probe cannot encode HEIC, so
`MemoryProbeTests` decodes these files for the `heic` row of `serving-memory.json`.

## HEIC encode corpus

`conformance/heic-encode` (asset `conformance.heic-encode`, gate `commit`, `references/` in Git LFS, 1.4 MB) checks
`HeicCodec`'s encoder against Kvazaar 2.3.1, from which it is ported. `tools/conformance/heic_encode_generate.py` writes
it with the programs of `heic_encode_build.py` (Kvazaar once per bit depth, and libavif's plane conversion) and
`hevc_build.py` (HM and libde265); its docstring describes the traces.

```
conformance/heic-encode/
  source.json                     the generator, Kvazaar's options for both speeds, and its archive's pin and licence (git)
  encode.json                     the cases, the kernel and alpha files, and the SHA-256 of the sources and of every
                                  reference, a .gz one's of its unpacked content (git)
  lambda.json                     the bits of Kvazaar's lambda and its square root for each QP (git)
  references/<planes>.yuv         the planes a case is coded from, and the alpha planes of alpha.png (LFS)
  references/<case>.hevc          Kvazaar's stream: parameter sets and one slice (LFS)
  references/<case>.ctus.gz, *.kernels.gz   records of the search and of its kernels (LFS)
```

The 58 cases are 11 of `avif-encode`'s pictures and one computed picture (`smooth`) at 8 and 10 bits, 4:2:0 and 4:0:0, both
speeds and QP 0 to 51. Kvazaar's generic and vector kernels write one stream for each, and HM and libde265 both decode it
to Kvazaar's reconstruction. `HeicEncodeConformanceTests` (trait `Category=Conformance`) converts each source picture,
compares its planes, and codes them into the slice, byte for byte; the parameter sets are the encoder's own. The tests under
`tests/Darkraise.Tests/Imaging/Codecs/Heic/Encoding` read the traces, a stage each.

Three patches change Kvazaar (`tools/conformance/heic_kvazaar_patches`): the traces, the conformance window of a 4:0:0
picture, and the padding of 10-bit pictures, whose file reader leaves half of each padding row unwritten. To regenerate,
run `python3 tools/conformance/generate.py heic-encode <new dir>` and replace the directory with the result.
`heic_encode_generate.py --random N` and `--judge DIR` check random pictures and the encoder's own files without
writing to the corpus.

## JPEG XL corpora

Two `values` corpora check the JPEG XL decoder (plan `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md`, D15 and D16).
`tools/conformance/jxl_generate.py` writes both with libjxl 0.11.2's released `cjxl`, `djxl` and `jxlinfo`
(`metadata_tools.json`'s `libjxl` pin, never built); `JxlCorpus` and `NpyReader` in `tests/Darkraise.Imaging.Testing`
read them.

```
conformance/jpeg-xl/          asset conformance.jpeg-xl, gate commit, about 10 MB
  source.json                 tools, limits per mode, total bytes and the 25 MB cap (git)
  cases.json                  {schemaVersion, cases}: one row per case (git)
  cases/<id>/                 input.jxl, reference_image.npy, reference.icc, and for jbrd-* reconstructed.jpg (LFS)
conformance/jpeg-xl-full/     asset conformance.jpeg-xl-full, gate nightly, storage generated, about 620 MB
  source.json, cases.json     the suite's pin and the 27 rows (git)
  cases/<id>/                 the suite's files, unchanged, written by --materialize (ignored)
```

`jpeg-xl-full` is the libjxl conformance suite (`github.com/libjxl/conformance`, BSD-3-Clause) at
`b1d0f990b03e`: the 27 level-10 cases of `testcases/main_level10.txt`, each with `input.jxl`, `test.json` and the
references `test.json` pins (`reference_image.npy`, `reference.icc`, and `original.icc`, `reconstructed.jpg` where
it names them), fetched from GitHub at that commit and from the suite's object bucket by SHA-256. The 18 level-5 cases
repeat the same images at codestream level 5 and are excluded (`source.json`). No case at that commit has a preview.
The suite decodes with `--norender_spotcolors`, so `spot`'s reference holds its two spot colours as channels 5 and 6,
unrendered; `cmyk_layers`' holds five channels: three colour, Black, Alpha. Images beyond the suite's own licence
(`imageLicence`): `bike` and `cafe` are ITU-T T.24 test images, `progressive` is from Microsoft's reference photo
library, and five are CC0, CC BY 3.0 or CC BY-SA 3.0; nothing is committed.

The pinned `djxl` 0.11.2 passes all 27 cases under the suite's own `scripts/conformance.py` (run 2026-12-18), so the
references agree with the version the decoder ports and no ported file moves to a later tag (D14). Its largest
differences from the suite's references are on VarDCT cases: peak 2.5e-4 on `bike`, 2.3e-4 on `grayscale`, 4.1e-5 on
`upsampling`; lossless cases are exact.

`jpeg-xl` holds generated cases only. `synth-*` are images the script draws in integer arithmetic, encoded by `cjxl`
with the options its `origin` names: modular lossless without transforms (`-C 0`, no palettes) and with the defaults,
float32 from a PFM, float16 (a 16-bit integer image of half-float bit patterns whose BitDepth the script rewrites to
float, checked against `djxl`'s samples), depth and thermal channels from a PAM, the eight orientations from a PNG's
EXIF, a codestream split into three `jxlp` boxes, `brob` EXIF and XMP, each colour encoding of D5 lossless and XYB
lossy, PQ and HLG at 10, 12 and 16 bits, VarDCT with Gaborish and EPF off, each filter alone, LF frames
(`--progressive_dc`), each upsampling factor (`--resampling`), and an APNG whose full first frame is disposed to the
background, so its two crop frames lie over a reference slot nothing saved. `jbrd-*` are `conformance/jpeg`'s JPEGs
recompressed with `--lossless_jpeg=1`, each rebuilt byte for byte by `djxl` before it is kept; two are derived from
the baseline JPEG, one with a COM segment and 64 bytes after EOI, one with `icc/gamma-1.8.icc` in APP2 (the JPEG
corpus's own ICC case holds a header-only profile libjxl refuses). References are `djxl <input> reference_image.npy
--icc_out=reference.icc --norender_spotcolors`, as `conformance.py` runs a decoder, made on an x86-64 host with AVX2.

A row is `{id, set, area, features, mode, origin, licence, files, frames, metadata}`: `set` is `suite`, `synthetic` or
`jbrd`; `area` is the last decoder phase whose code the case needs (`modular-core`, `modular`, `vardct`, `filters`,
`colour`, `features`, `animation`, `jbrd`), and a row that rebuilds a JPEG adds `pixelArea`, the phase its pixels
decode in; `mode` is `lossless`, `vardct`, `jpeg`, or for a suite case the mode the suite's README names (`modular`, or
null where it names none); `files` holds each file's `name`, `sha256` and `bytes`, and in `jpeg-xl-full` its `fetch`
URL; `frames` holds each displayed frame's `name`, `rms_error` and `peak_error`; `metadata` holds `test.json`'s keys
(`intensity_target`, `min_nits`, `relative_to_max_display`, `linear_below`, `extra_channel_type`, `bits_per_sample`,
`exp_bits_per_sample`), for generated cases from `djxl --metadata_out` and the bit depths `jxlinfo -v` prints.
`reconstructedJpeg`, `originalIcc` and `preview` follow `test.json`. The suite's limits are its own; a synthetic
lossless case's are 0 and a lossy one's the tightest the suite states for its mode (`source.json`'s `limits`: VarDCT
from `alpha_premultiplied`, 3.815e-6 for both; JPEG from `bench_oriented_brg`, 1e-5 and 0.004), loosened only by the
owner. `JxlCorpusFloorTests` reads `cases.json`, `source.json` and the commit set's files: every D15 feature has a
case, all 27 suite cases are present, rows are complete and the commit set stays under its cap.

To regenerate, run `python3 tools/conformance/generate.py jpeg-xl <new dir>` (about ten seconds once the tools are
cached) or `jpeg-xl-full <new dir>` and replace the directory's files with the result; two runs write the same bytes.
`generate.py jpeg-xl-full --materialize tests/assets/verification/conformance/jpeg-xl-full` fetches the suite's files;
the nightly corpus job does that for every `generated` asset.

## DNG corpora

Two `values` corpora check the camera raw decoder on DNG: `raw-dng` (gate `commit`, in LFS, 105 cases in 10 MB) and
`raw-dng-full` (gate `nightly`, storage `generated`, 35 files in 240 MB). Both compare the decoder stage by stage with
LibRaw 0.22.1 and with Adobe's `dng_validate` of DNG SDK 1.7.1; `tools/conformance/raw_build.py` builds the two at the pins
of `raw-dng/source.json` (gcc, g++ and make; about five minutes the first time).

`tools/conformance/raw_generate.py` writes `raw-dng`: DNGs of 32x32 to 528x520 pixels and a refused header of 60000x60000, one for each compression, sample
format, predictor, layout, level tag, opcode and colour tag of the DNG specification 1.7.1.0, mosaics for the demosaic
methods, and nine files a decoder refuses. Its docstring names the stages a case may have (`samples`, `linear`, `picture`,
`facts`) and the format of a stage file. Where both tools read a case, the generator compares them and stops on a
difference; where one of them departs from the specification the case has the other's stages. Each reference states its
tolerance: 0 for lossless samples and for demosaiced pictures, 1 and 2 where the SDK computes in 32-bit floating point or
rounds elsewhere, and 8 for the one 4:2:0 JPEG segment. The row `conformance/raw-dng` of `tolerances.json` is the most any
may state. `RawDngCorpusTests` runs every case through the DNG reader and the stages after it.

`tools/conformance/raw_full.py` describes `raw-dng-full`: twenty-one files of raw.pixls.us (CC0) and the fourteen sample
files of the DNG SDK, whose licence does not let them be redistributed. `source.json` pins every file by URL and SHA-256;
`cases.json` holds the hash of the stored samples, or none where they are lossy, probes of the samples and of the linear
picture on a grid of eight columns and six rows, and LibRaw's colour facts. The files come with
`generate.py raw-dng-full --materialize tests/assets/verification/conformance/raw-dng-full`, which the nightly corpus job
runs for every `generated` asset; `RawDngFullCorpusTests` skips until they are there.

## Vendor raw corpora

Eleven corpora check `RawDecoder` on the camera makers' formats. Ten of them, `raw-vendor-<part>` (gate `commit`, in LFS, 95
cases in 23 MB, at most 25), hold cuts: a camera's own file of raw.pixls.us (CC0) with its height, and for tiles its width,
patched to a few rows and only the bytes the decoder then reads. The parts are `canon`, `nikon-sony`, `fujifilm`, `compact`
(Pentax, Olympus, Samsung and Panasonic's formats 2 to 4), `medium`, `gopro`, `legacy`, `sigma`, and of the decoders ported from LibRaw
`libraw` and `crx`. The eleventh, `raw-vendor-full` (gate `nightly`, storage `generated`), is 102 whole files of 2.44 GB, one
for each decoder, depth and layout found among the CC0 files, five of them of a form the decoder refuses.

`tools/conformance/raw_vendor_build.py` builds the reference, `raw_vendor_reference`, at the pins of `raw-vendor/source.json`:
LibRaw 0.22.1 with its X3F reader, and GoPro's own VC-5 decoder, because LibRaw reads no GPR (gcc and g++, half a minute).

- `raw_vendor_cut.py PART [ID...]` makes the cuts from the recipes of `raw_vendor_cuts_<part>.py`; `--check` makes them again
  and compares bytes and references. It refuses a cut whose reference is not that of the patched file with nothing left out.
  A case's `ranges` are the places of the kept bytes in a file of `length` bytes, the others zero; `rows` are the first eight
  digits of each row's SHA-256 and `facts` what the reference says of area, levels, gains and matrix.
  A case named `<source>--<form>` is a recipe's own stream, for a form no CC0 file has or whose file cannot be cut.
- `raw_vendor_full.py --materialize DIR [ID...]` fetches the whole files, one hash for all samples and 48 probes each in
  `cases.json`; `--write` records them again. The nightly corpus job fetches them through `generate.py raw-vendor-full`.
- `raw_vendor_cameras.py [--check]` writes the camera tables of the module from dcraw's and LibRaw's.

`VendorRawCorpusTests` compares every cut and `VendorRawFullCorpusTests` (`Category=Corpus`) every file, the samples with no
tolerance. The facts are LibRaw's but in these cases, which the tests name: a GPR's are its DNG tags; a Phase One's levels hold
after its own corrections; a SuperCCD's area is that of the stored picture; the area of an EOS R5, R6 and 5DS is the file's,
a column and a row larger; the matrices of the H3D and X1D are the files', within 5e-4 of LibRaw's, and so is that of the
H4D-40, for which LibRaw has another; the daylight gains of the IQ3 100MP are LibRaw's, which are 1 because the matrix is from
balanced samples, times the as-shot balance; the corrected samples of the H 25 and P25 differ where LibRaw mends columns by a
rule of its own; a small NEF has gains of 1; an X3F's come from its own settings.

## JPEG XL encode corpus

`conformance/jpeg-xl-encode` (asset `conformance.jpeg-xl-encode`, gate `commit`, 5.6 MB) checks `JpegXlCodec`'s encoder
and its JPEG recompression against libjxl 0.11.2, from which they are ported. `tools/conformance/jxl_encode_generate.py`
writes it with the programs of `jxl_encode_build.py`: the released `cjxl`, `djxl`, `cjpegli` and `ssimulacra2`, and
`jxl_trace`, a build of the same release for AVX2 whose results are the same on every such processor. It has no fused
multiply-adds, and two patches (`tools/conformance/jxl_encode_patches`, pinned in `jxl_encode_tools.json`):
`0001-trace.patch` writes the stages of an encode, and `0002-exact-reciprocal.patch` divides where Highway takes the
processor's approximate reciprocal. `jxl_trace.cc` brings its own single precision functions (`log1pf`, `powf` and four
others), because those of the C library differ between versions.

Every SSIMULACRA 2 score, in `encode.json` and in `--check`, is of the pixels `jxl_trace --decode` gives. The released
`djxl` picks its vector code by the processor, so a lossy file has other pixels, and another score, on another one.

```
conformance/jpeg-xl-encode/
  source.json                   the generator, the photographs' and profiles' sources, the reference's licence (git)
  encode.json                   the cases, the photographs' sizes and scores, the recompressed sizes, SHA-256 per file (git)
  cases/<source>                pictures (PPM, PGM, PAM), JPEGs and ICC profiles (LFS)
  references/<case>.jxl         what jxl_trace writes for the case (LFS)
  references/<case>.trace.gz    the stages of that encode (LFS)
```

Of the 52 cases 21 are lossless (efforts 3 to 7), 25 lossy (efforts 3 to 7, distances 0.1 to 19) and 6 recompressed
JPEGs; the released `djxl` gives each lossless source and each JPEG back exactly. The tests under
`tests/Darkraise.Tests/Imaging/Codecs/JpegXl/Encoding` read the traces, a stage each: integers must be equal, and
floats within 2^-18. The XYB samples of the three lossy cases with a profile (`lossy-odd-p3-d1-e7`,
`lossy-odd-adobe-d1-e7`, `lossy-gray8-profile-d1-e7`) are held to 2^-12: libjxl's colour library, skcms, approximates the
power function of a curve, and this encoder computes it. Without fused multiply-adds a file's size differs from the
released `cjxl`'s by up to 0.03 %.

Whole files are compared in one of two ways:

- **Byte for byte** with `references/<case>.jxl`: every lossless case but `lossless-wide-e7`, and every lossy case
  without a profile.
- **By size and score**: `lossless-wide-e7`, which libjxl codes in streaming mode, at most 2 % larger; the three lossy
  cases with a profile, within 1.5 % of the size; the recompressed JPEGs, whose reconstruction data another Brotli encoder
  writes, at most 0.5 % larger; and six Kodak photographs (`benchmark/png`, gate `milestone`), for which `encode.json` has
  the reference's sizes, lossless at efforts 3, 5 and 7, and its sizes and SSIMULACRA 2 scores at distances 0.5, 1, 2 and
  4 with those efforts. A lossless photograph has the reference's size exactly; a lossy one is at most 1.5 % larger and
  scores at most 0.4 lower, and per distance and effort the six together are at most 0.5 % larger with a mean score at most
  0.1 lower.

With `DARKRAISE_JXL_ENCODE_DIR` naming a folder the tests write their files there, and `jxl_encode_generate.py --check
<folder>` decodes each with the released `djxl`, compares pixels, alpha, profile, colour space and orientation, scores
the lossy photographs with the released `ssimulacra2` and exits 1 on any fault. It never compares bytes: its limits,
constants of the script, are those of the second list, and 0.1 % over the reference's size for a lossless case and 0.2 %
for the lossless photographs of one effort together. The rows of the photographs need trait `Category=Corpus`; the push
run holds the lossy limits on the corpus's own pictures.

To regenerate, run `python3 tools/conformance/generate.py jpeg-xl-encode <new dir>` (Linux x86-64 with AVX2; the
first run builds libjxl in about four minutes of CPU) and replace the directory with the result, or
`jxl_encode_generate.py --verify` to compare; two runs write the same bytes.

## Inference corpus

Tiny models for the tests of `Darkraise.Inference`, one folder a family, with what a reference engine makes of them.
`tools/inference/golden.py` writes it. No case needs Python when a test runs.

```
conformance/inference/
  neutral.json                      Russian and English sentences and difficult lines, written for this corpus (git)
  cases.json                        per family: the packages, the tolerance, each file with its size and SHA-256 (git)
  cases/<family>/expected.json      the cases (LFS)
  cases/<family>/expected.f32       their matrices, little-endian float32 (LFS)
```

A matrix is `{offset, rows, columns}`, the offset in bytes into `expected.f32`. The first 70 lines of `russian` in
`neutral.json` have their translations in `english`; the tiny models are trained on these pairs for some seconds, because
random weights alone repeat one token and never end. Nothing here comes from a published model.

**marian** holds `tokenizer/` (`source.spm`, `target.spm`, `vocab.json`, `tokenizer_config.json`), which both models
share, and two models, each as `pytorch_model.bin` and, by CTranslate2's converter, as `float32/model.bin` and
`int8/model.bin`:

- `base` is like opus-mt: relu, pad as the last token, PyTorch's older container with F32 and position tables.
- `markers` is like a model trained further: swish, ten added tokens after pad, a ZIP container with F16 and without
  position tables. A marker in a text is one token, and the text on each side of it is tokenized alone.

`pytorch_model.bin` has one row more in the embedding and the output bias than `model.bin` (`outputSize`), because the
converter always takes the last one out. In `base` it is the pad token, in `markers` a spare row without a token.

`expected.json` has under `tokenizer`, for each line of `neutral.json` and both SentencePiece models, the normalized
text, the pieces, the ids of `vocab.json` and the decoded text. Under `models`, for each form:

- `logits`: every token of `target` is forced, so there are `target` + 1 rows; nothing is banned. The float32 form adds
  the rows after the embedding and after each layer (`encoder`, `decoder`), from transformers.
- `searches`: all hypotheses, best first, with the end token where one was written. `limit` counts the tokens with the
  end token. Unknown and pad are banned; with `vocabulary` `target` so is every id outside `targetVocabulary`. The score
  is the mean log-probability, the end token included.
- `controls` (float32): the logits of the first case with one term left out or taken in the usual wrong way. A test
  asserts that they are **not** met. `padNotBanned` has ids that only a search without the ban on pad writes.

Logits agree within `1e-4 * max|b|` of a row, ids exactly. A case is stored only when it does not hang on rounding: the
reference gives the same ids, and logits and scores within 2e-5, in four instruction sets and in eight copies of the
model whose floats differ in the last bits. In int8 this leaves out half of the cases or more.

**encoders** holds models of two layers and 32 columns that only read, each a folder as published models are:

- `bert-words`, `bert-texts` (F16), `xlm-roberta-words` and `xlm-roberta-texts` have random weights and a head of
  transformers for words or texts. Their tokenizers are made of `neutral.json`; that of XLM-RoBERTa has no table of
  characters.
- `gector` is a `model.onnx` in the form of the published GECToR models, trained to correct the first 40 Russian lines.

Each has `cases` with the tokens and the logits of every token, or of the text. transformers computes the first four,
and 64-bit numbers give the same within 2e-5; onnxruntime computes `gector`, and PyTorch gives the same. A case of a
model for words has under `words` the start, the length, the number of the label and its probability for each word; a
word takes the label of its first token. `controls` are the logits of the first case with one term of the network
changed. `corrections` of `gector` are texts with an error, which the model makes what they were.

**decoders** holds language models of three layers and 48 columns with random weights, each as a folder with
`config.json` and `model.safetensors` and as `<id>.gguf`, which has what llama.cpp's converter makes of the folder, but
no tokenizer: `llama`, `llama3` (stretched rotary positions, BF16), `mistral` (F16), `qwen2`, `qwen3` (BF16), `hunyuan`,
`gemma3` (layers with and without a window), `gemma3-wrapped`, `qwen3_5` (BF16, recurrent layers and gates) and `qwen3_5-wrapped` (F16, two
heads of values for each of keys). A `-wrapped` one has its settings in a `text_config`, as files of models with pictures do, `gemma3` is a
folder alone, and a `-merged.gguf` has pairs of weights in one, as newer converters write them.
In `llama3`, `qwen3` and `hunyuan` the token table is the output too. The `config.json` of `mistral` and `qwen2` has
`rope_parameters` as transformers 5 writes them, the others `rope_theta` and `rope_scaling` as before. Keys and values
have two heads for the six of the queries, and but for `mistral` and `qwen2` the heads together are wider than a row.

Each has `cases` with the tokens, under `hidden` the rows after the embedding, after each layer and after the last norm,
and the logits of every token, from transformers; 64-bit numbers give the same within 2e-5. `controls` are the logits of
the first case with one term of the network changed or taken in the usual wrong way, such as rotary positions that pair
other columns or the norms of the heads on the other side of them.

**embedders** holds models of 32 columns that make vectors, each a folder of sentence-transformers with a tokenizer made of
`neutral.json`: `bert-mean`, `xlm-roberta-first`, `xlm-roberta-last` and `xlm-roberta-mean`; `qwen3-last`, and `gemma3-mean`, which reads in both
directions, has windows and two dense layers, and `gemma3-last`, which is causal. `qwen3-last` and `gemma3-mean` are a `.gguf` too, with their
tokenizers. Each has `cases` with a text, what it is embedded for (`input`, which puts a prompt of the folder before it), its tokens, its vector
and the one that is cut to fewer numbers, from sentence-transformers. `controls` are the vectors of the first case with one term of the network,
the pooling, the dense layers or the length taken in another way.

To write it again, install the packages of `PACKAGES` in a virtual environment (torch from
`https://download.pytorch.org/whl/cpu`) and run `golden.py [family...]` (`marian` on a processor with AVX-512), about two minutes;
`--check` compares with the committed files instead. Two runs on one machine give the same bytes; on another processor
the training may end in other weights, which gives a corpus that is as good but not equal. The corpus has 11,980,233 bytes, and a
test allows 12,000,000: a new model needs a higher limit or the place of another.
