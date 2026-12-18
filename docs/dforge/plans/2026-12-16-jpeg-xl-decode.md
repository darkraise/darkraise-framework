# JPEG XL decode — design and plan

**Written 2026-12-16.** Wave A lane of the portable media stack (`docs/dforge/plans/2026-12-16-portable-media-stack.md`
phase 2), the decode half of requirement R28 of `docs/dforge/specs/2026-11-24-portable-media-stack-design.md`. The
owner split R28 on 2026-12-16: this epic decodes (VarDCT and modular, animation, alpha and extra channels, HDR and the
signalled colour encodings) and rebuilds the original JPEG from a recompressed file's `jbrd` box; encoding into JPEG XL
and lossless JPEG recompression (R28's encode side) are a later epic. Waits for nothing (the JPEG codec is merged).
Runs beside AVIF decode, HEIC decode and text shaping.
**Process:** architectural — a new codec whose bitstream readers the metadata module and the later encode epic share.
**Asked:** 1. VarDCT decode 2. modular decode 3. animation 4. alpha and extra channels 5. HDR and the colour
encodings the format signals 6. rebuilding the original JPEG from a recompressed file's `jbrd` box, bit-exact 7. the
programme's rules: untrusted input (R2), a fuzz target (R3), the libjxl conformance suite within its stated tolerances
(R5), origin notices (R6), documentation (R7), NativeAOT with scalar and Arm paths for every SIMD kernel (R58), under
the owner's 2026-12-14 rescope (ported vectors and expected outputs, fuzz hours in the nightly, an Opus review in
Verify)
**Panel:** requirements, design, feasibility, verification, risk (dforge:judge-fable); judge dforge:judge-opus; 23
confirmed and fixed (re-checked by the judge), 0 refuted
**Approved:** 2026-12-16 by the owner, every decision for the owner as recommended (accepted risks included)
**Amended:** 2026-12-16 by the owner: built in sequence with the other wave A epics on `feat/imaging-wave-a` by one dforge auto run (`docs/dforge/plans/2026-12-16-imaging-wave-a.md`); the run never pushes or merges, so where this plan says a session pushes its branch, the owner pushes the wave branch for CI instead.
**Closed:** filled when the owner accepts the report or gives the plan up

## What reading the code found

- **A third of the bitstream exists, in the wrong module.** `src/Darkraise/Imaging/Metadata/Jxl` holds
  `JxlBitReader` (LSB-first, §B), `JxlEntropyDecoder` (Annex C: LZ77, clustered context maps, prefix and ANS
  histograms, hybrid integers; "structure follows libjxl 0.11.2"), `JxlHeader` (SizeHeader, ImageMetadata, colour
  encoding, ICC stream; libjxl 0.11.2), `JxlIccPredictor` (Annex E.4, "ported from libjxl 0.11.2") and the writers
  `JxlBitWriter`, `JxlHeaderWriter`. `Metadata/Containers/JxlContainer.cs` walks the boxes (`jxlc`, `jxlp`, `brob`,
  `Exif`, `xml `, `jbrd`, `jxli`). Tests: `JxlHeaderTests`, `JxlEntropyTests`, `JxlHeaderWriterTests`,
  `JxlRewriteTests`; fuzz targets `fuzz.jxl-header` and `fuzz.metadata-read` instrument and hash
  `Darkraise.Imaging.Metadata` only.
- **A deliberate difference from libjxl in that code:** the entropy decoder refuses an LZ77 distance reaching
  before the first value, where libjxl clamps it (`dec_ans.h`: `distance = min(distance, num_decoded_)`, zeros at
  distance 0); `JxlEntropyTests.Malformed_streams_throw("lz77-before-start")` pins the refusal.
- **Layering forbids reusing them in place.** `CodecModuleBoundaryTests` lets `Imaging/Codecs*` reference only
  `Darkraise.IO`, `Imaging/Pixels`, shared geometry and the failure types; `MetadataLayeringTests` lets metadata
  reference the codec module. So the readers move down into the codec, and the codec cannot call `Imaging/Color`.
- **Adjacent R6 gap (fixed in phase 2):** none of the four libjxl-derived `Metadata/Jxl` files carries the origin
  header, none is in `PortedFileHeaderTests.Ported`, and `THIRD-PARTY-NOTICES.md` has no libjxl section; that test
  scans only listed files or files already opening with `// Origin:`, so it cannot see an omission.
- **Codec surface:** `IImageCodec`, `DecodeLimits`, `IFormatChoosingSink` (picks a format before `Begin`, so the
  header's profile can follow the choice), `PixelFormat`, `AnimationInfo`, `ImageInfo`, `RegionSink`, `CodecBuffers`
  (pooled or uninitialised arrays). `PixelConverter` reads Gray and RGB at every sample type with any alpha, but CMYK
  only as `UInt8`/`UInt16` without alpha. `DecodeToProfile` converts from the header's profile. `KnownSignatures`
  already names `jxl`. `fuzz.serving` decodes through `CodecRegistry.CreateDefault()` under its own budgets (64 MiB,
  64 frames of up to 4096 a side).
- **Not reusable for pixels:** `Codecs/Dct` is libjpeg-turbo's integer DCT; `JpegMarkerWriter` cannot reproduce an
  original's Huffman codes, padding bits and refinement scans.
- **Tooling:** `tools/conformance/metadata_tools.json` already pins libjxl 0.11.2's static Linux `cjxl`, `djxl` and
  `jxlinfo` by URL and SHA-256. `generate.py --materialize` serves a `values` corpus only through a `materialize`
  recipe in `FORMATS` (only `metadata-raw` has one), and the nightly corpus job materialises every `generated` asset.
  Each fuzz target needs two `ci.yml` lines, an LFS include and a seed line. `ModuleGuardTests` needs a check or an
  allowlist entry for every folder holding `.cs` files under a CS1591-error `.editorconfig`. `nightly.yml` runs fuzz
  campaigns 20 at a time, 61 minutes each.
- **The public suite** (`github.com/libjxl/conformance`, BSD-3-Clause) has 27 cases: alpha_nonpremultiplied,
  alpha_premultiplied, alpha_triangle, animation_icos4D, animation_newtons_cradle, animation_spline,
  bench_oriented_BRG, bicycles, bike, blendmodes, cafe, cmyk_layers, delta_palette, grayscale, grayscale_jpeg,
  grayscale_public_university, lossless_pfm, lz77_flower, mul_no_extra_channels, noise, opsin_inverse, patches,
  patches_lossless, progressive, spot, sunset_logo, upsampling. Each has `input.jxl`, float `reference_image.npy`,
  `reference.icc`, optionally `reference_preview.npy`, `original.icc` and a reconstructed JPEG, and a `test.json` with
  per-frame `rms_error` and `peak_error`, a `preview` limit, metadata keys and `reconstructed_jpeg` (byte equality;
  bench_oriented_BRG, cafe, grayscale_jpeg). `scripts/conformance.py` takes the peak absolute error and the largest
  per-channel RMSE, after converting into `reference.icc` with lcms2 when the profiles differ. Its blobs are fetched
  from a GCS bucket; their size is Unknown until phase 1.
- **Port size:** the v0.11.2 decoder files D3 names hold about 18,300 lines of C++ (`wc -l`).

## Design decisions

- **D1 Module.** `src/Darkraise/Imaging/Codecs/JpegXl`, namespace `Darkraise.Imaging.Codecs.JpegXl`. Internal folders:
  `Bitstream`, `Container`, `Frames`, `Modular`, `VarDct`, `Render` (the render stages), `Color`, `Jpeg`.
  `.editorconfig` makes CS1591 an error. Tests in `tests/Darkraise.Tests/Imaging/Codecs/JpegXl`.
- **D2 Moving the shared readers.** Phase 2 moves `JxlBitReader`, `JxlEntropyDecoder`, `JxlHeader`'s reading,
  `JxlIccPredictor` and `JxlContainer`'s box walk into `Bitstream` and `Container`, behind a limits record the metadata
  module fills from `MetadataLimits`; `Metadata/Jxl` keeps the two writers and calls down. In the same phase the LZ77
  distance is clamped as libjxl does (D3), and `JxlEntropyTests`' `lz77-before-start` row becomes a decode row
  expecting libjxl's output (the clamped copy, zeros at distance 0); every other metadata test stays as it is. The
  fuzz targets that reached the moved code follow it: `JxlHeaderTarget` and `MetadataReadTarget` add
  `Darkraise.Imaging.Codecs.JpegXl` to their instrumented prefixes and its `Bitstream` and `Container` folders to
  their hashed sources, and `MetadataFuzzTargetTests` asserts both.
- **D3 Decoder, ported from libjxl v0.11.2** (`lib/jxl/`): `frame_header.cc`, `toc.cc`, `dec_frame.cc`,
  `dec_group.cc`, `dec_group_border.cc`, `dec_modular.cc`; `modular/encoding/dec_ma.cc`, `encoding.cc`,
  `context_predict.h` (14 predictors with the weighted one); `modular/transform/transform.cc`, `rct.cc`, `palette.cc`,
  `squeeze.cc`; `ac_strategy.cc`, `quant_weights.cc`, `quantizer.cc`, `chroma_from_luma.cc`, `dct_scales.cc`,
  `dct-inl.h`, `dct_block-inl.h`, `dec_transforms-inl.h`; `epf.cc`, `dec_noise.cc`, `dec_patch_dictionary.cc`,
  `splines.cc`, `dec_xyb.cc`; `render_pipeline/simple_render_pipeline.cc` and the stages `stage_gaborish`, `stage_epf`,
  `stage_upsampling`, `stage_chroma_upsampling`, `stage_noise`, `stage_patches`, `stage_splines`, `stage_spot`,
  `stage_blending`, `stage_xyb`, `stage_ycbcr`, `stage_to_linear`, `stage_from_linear`, `stage_tone_mapping`; `cms/`
  `jxl_cms_internal.h`, `transfer_functions*.h`, `tone_mapping*.h`; `jpeg/jpeg_data.cc`, `dec_jpeg_data.cc`,
  `dec_jpeg_data_writer.cc`. Stages run as plain row passes over a frame, without the low-memory pipeline's threading.
  Matching libjxl: the MA tree is capped only by libjxl's node limit (`min(2^22, 1024 + pixels × channels / 16)`)
  and is evaluated without recursion, so it needs no depth cap and `MaxNestingDepth` does not apply to it; LZ77
  distances are clamped (D2).
- **D4 Output formats.** Native: `UInt8` for integer images of 8 bits or fewer, `UInt16` for 9 to 16, `Float32` for
  float samples, integer images above 16 bits and HDR (PQ, HLG, or an intensity target above 255 nits). Gray and RGB
  images offer an `IFormatChoosingSink` every interleaved `UInt8`, `UInt16`, `Float16` and `Float32` form of their
  colour model and alpha mode, all readable by `PixelConverter`. A `kBlack` image is delivered as `Cmyk8` or `Cmyk16`
  natively (the only CMYK forms `PixelConverter` reads), and a choosing sink is also offered interleaved CMYK
  `Float32`; `ConvertingSink` takes an offered format only when it is exactly its target, so it never lands on the
  unreadable one. Black is always the fourth delivered channel (also readable through `DecodeExtraChannels`); the
  alpha of a `kBlack` image comes through `DecodeExtraChannels`, so `CodecRegistry.Decode(source, target)` works for
  every image. Alpha is
  straight or premultiplied as signalled; spot colours are rendered as libjxl does by default; orientation goes to
  `ImageHeader.Orientation`, not applied. Float samples are nominal 0-1 with HDR values above 1 kept, never tone mapped.
- **D5 Colour.** `ImageInfo.IccProfile` is always the file's own description: the embedded profile, or for an
  enumerated encoding the profile libjxl synthesises. `ImageHeader.IccProfile` describes the delivered rows. A
  modular image delivers its stored samples, so both are the same. An XYB image whose original is an enumerated
  encoding (sRGB, Display P3, Rec. 2020, custom primaries and white point, linear, gamma, DCI, 709, PQ, HLG with the
  intensity target) is converted inside the codec with libjxl's matrices and curves, so both are the same again. An
  XYB image whose original is an arbitrary ICC profile cannot be converted inside the codec (D1's boundary; libjxl
  without a CMS does the same, `dec_xyb.cc`): a `Float32` or `Float16` choice gets linear sRGB and an integer choice
  gets sRGB-encoded samples, each with its synthesised profile in the header, so a plain 8-bit decode is ordinary
  sRGB; `DecodeToProfile(source, ColorProfile.Parse(info.IccProfile))` gives the original's space (decision 2).
- **D6 Synthesised profiles across platforms.** Profiles whose bytes come from constants (sRGB, gamma, linear, the
  primaries) are compared with `reference.icc` byte for byte. PQ, HLG and tone-mapped curves are computed with
  `Math.Pow`, `Math.Exp` and `Math.Log`, whose last bit differs between C runtimes (project memory "Transcendental byte
  pins are per platform"), so the comparison requires identical headers and tag tables and allows each stored curve or
  LUT entry to differ by 1 in its fixed-point unit; that runs unchanged on every platform.
- **D7 Animation and layers.** `MultiFrameDecode`. Frames are coalesced as libjxl does by default: zero-duration frames
  and layers (every blend mode, crop frames, the four reference slots, `blend_info` alpha) compose into the next
  displayed frame; `FrameCount` and `AnimationInfo` count displayed frames, delays come from the ticks per second,
  `LoopCount` from `num_loops`. Every frame counts against `MaxFrames`. `Identify` reads every frame header and TOC
  (no group data) from phase 3, so its frame count and delays are right before animation decoding exists.
- **D8 Public API beyond `IImageCodec`** (members of the stateless `JpegXlCodec`, format id `jxl`):
  `ReadInfo(IByteSource, DecodeLimits, CancellationToken)` → `JpegXlInfo` (colour encoding, bit depth, float flag,
  intensity target, extra channel infos with type, name, bit depth and dimension shift, preview size,
  `HasJpegReconstruction`); `DecodeExtraChannels(IByteSource, DecodeRequest, CancellationToken)` →
  `IReadOnlyList<JpegXlExtraChannel>` (info plus a full-resolution `Float32` gray `PixelBuffer`; alpha and black
  included); `DecodePreview(IByteSource, IPixelSink, DecodeLimits, CancellationToken)`;
  `TryReconstructJpeg(IByteSource, Stream, DecodeLimits, CancellationToken)` → false without a `jbrd` box, else writes
  the original JPEG once it is complete and returns true.
- **D9 JPEG reconstruction.** The quantised coefficients come from the VarDCT frame's JPEG-compatible path, never
  through an IDCT; markers, Huffman tables, scan scripts, restart intervals, padding bits, extra zero runs,
  inter-marker and tail data come from the box, whose Brotli part goes through `BrotliDecoder`. A box that disagrees
  with the codestream is `MalformedFileException`.
- **D10 Untrusted input (R2, gate 7).** Every declared image, frame, crop, upsampled and preview size goes through
  `DecodeLimits.CheckImage` before its buffer; `MaxFrames` counts all frames; `MaxDecompressedBytes` is one running
  total charged before each input-sized allocation (planes, reference slots, MA trees, histograms, patch dictionary,
  splines, the `jbrd` and `brob` Brotli output), all through `CodecBuffers`; `MaxMetadataBytes` covers ICC, EXIF and
  XMP. Work libjxl bounds by the frame's area (MA tree nodes, spline control points and drawn area, patches, extra
  channels) is bounded the same way, refusals as `ImageLimitExceededException`. Offsets are computed in `long`.
  Failures: `MalformedFileException`, `UnsupportedFormatException`, `ImageLimitExceededException`; Brotli's exceptions
  are wrapped. A plane the bitstream may leave unwritten (the canvas under a smaller crop frame, a reference slot never
  saved, a patch taken from one) is cleared when rented, to the values libjxl gives (zeros), so no pooled bytes
  reach the output.
- **D11 Cancellation.** Checked per frame, per pass, per LF group, per AC or modular group (at most 1024 × 1024
  pixels), per 65,536 symbols of a global stream, per 256 patches or splines, per render band of 256 rows, and in the
  JPEG writer per MCU row and per 64 KiB written, so a one-scan baseline JPEG stops too.
- **D12 Not in this epic.** Incremental delivery, `RegionDecode` (a region is cropped by `RegionSink`), reduced-scale
  decode (`TargetSize` ignored, as `DecodeRequest` allows), non-coalesced layers, multithreaded groups (decision 1),
  encoding and lossless JPEG recompression (the encode epic), `jxli` seeking.
- **D13 SIMD (R58).** Only the 1-D DCT stages behind every transform size, XYB and YCbCr output with the transfer
  curves, Gaborish, EPF and upsampling: cross-platform `Vector128<float>`/`Vector256<float>` operators (no x86-only
  intrinsic, so the Arm path is the same code compiled for AdvSimd), a scalar path chosen through `SimdSupport`, one
  operation order in every path (no fused multiply-add in one path only) so the AOT harness's bit-equality holds, and a
  `simd` check each in `SimdChecks.JpegXl.cs`.
- **D14 Port origins (R6).** libjxl v0.11.2 (BSD-3-Clause plus Google's patent grant in `PATENTS`), the version the
  existing readers follow; phase 1 records whether a later release made the suite's references, and if one changes a
  verdict every ported file moves to that tag together (a Log line). jxl-oxide (MIT/Apache-2.0) is read only to
  understand libjxl; a file that follows it gets its own origin. Each ported file opens with the five-line header and
  is in `PortedFileHeaderTests.Ported`; a new `JpegXlOriginTests` lists every `.cs` file under `Codecs/JpegXl` and
  `Metadata/Jxl` and fails unless it is in `Ported` or in its short list of files written here (the public types,
  `JpegXlCodec`, the limits record), so a missing header cannot pass. The notices gain libjxl with both texts.
- **D15 Corpus (R5).** Two `values` directories with `cases.json` (no `manifest.json`, like `fonts`):
  `conformance/jpeg-xl` (gate `commit`, LFS, byte cap 25 MB) and `conformance/jpeg-xl-full` (gate `nightly`, storage
  `generated`, every suite case and the larger generated cases). Both are `FORMATS` entries of `generate.py` (kind
  `values`, generator `jxl_generate.py`), and `jpeg-xl-full` has a `materialize` recipe as `metadata-raw` does, so the
  nightly corpus job and any developer fill the cache with `generate.py jpeg-xl-full --materialize <dir>`.
  `jxl_generate.py` fetches the suite at a pinned commit by URL and SHA-256 and keeps each case's files unchanged under
  `cases/<id>/`, copying each `test.json`'s limits and metadata keys into `cases.json`. It uses the `cjxl` and `djxl`
  `metadata_tools.json` pins (no source build) for `jbrd-*` (the `conformance/jpeg` JPEGs recompressed with
  `--lossless_jpeg=1`, expected output the source JPEG: baseline, progressive, restarts, 4:4:4, 4:2:2, 4:2:0, grayscale,
  APP and COM markers, ICC, EXIF, tail data) and `synth-*` (small images with `djxl` float references): each signalled
  encoding of D5 in modular lossless and XYB lossy form, PQ and HLG at 10, 12 and 16 bits, float16, depth and thermal
  channels, every orientation, `jxlp`-split codestreams, `brob` metadata, LF frames, each upsampling factor, crop frames
  over an empty canvas, and VarDCT with Gaborish and EPF off. Every case carries an `area`, the last phase whose code it needs: `modular-core`
  (phase 4), `modular` (5), `vardct` (6), `filters` (7), `colour` (8), `features` (9), `animation` (10), `jbrd` (11).
- **D16 Corpus checks.** One theory per area, no name a substring of another (`JxlModularCoreConformanceTests`,
  `JxlModularConformanceTests`, `JxlVarDctConformanceTests`, `JxlFilterConformanceTests`, `JxlColourConformanceTests`,
  `JxlFeatureConformanceTests`, `JxlAnimationConformanceTests`, `JxlReconstructionTests`), each over the area's rows
  of both directories, so a filter picks exactly one phase's cases and a phase check decodes them from the materialised cache. The runner decodes into
  `Float32` (no rounding against float references), applies orientation, converts into `reference.icc` through
  `ColorTransform` when the profiles differ (a `kBlack` image in CMYK `Float32`, black from its fourth channel), compares the peak and the largest per-channel RMSE per frame, the metadata
  keys with `JpegXlInfo`, the preview against its limit, and `reconstructed_jpeg` byte for byte; channels a reference
  holds beyond the delivered ones (cmyk_layers' layout is recorded in phase 1) come from `DecodeExtraChannels`. Limits:
  the suite's own; synthetic lossless 0; synthetic lossy the tightest limit the suite states for the same mode, written
  once and loosened only by the owner. A suite case with an unclear licence goes to `excluded`; a disagreement goes to
  the owner. Gate 3 does not read these directories, so no deviation can be marked `pending`. `NpyReader` in
  `Darkraise.Imaging.Testing` reads references; `JxlCorpusFloorTests` fails unless each D15 feature has a case.
- **D17 Fuzz (R3).** `fuzz.jxl-decode` (container or bare codestream; `DecodeFrames`, `ReadInfo`,
  `DecodeExtraChannels`, `DecodePreview`) and `fuzz.jxl-jbrd` (`TryReconstructJpeg`, plus a test-only form `jbrU` with
  the Brotli part stored, because a changed Brotli byte garbles all that follows). Target limits: 1 MiB input,
  1,048,576 pixels, 16 frames, 64 MiB decompressed; a peak-input test per target proves the oracle's deadline. Seeds:
  `seeds/fuzz-worst.jxl`, the commit corpus, a starting `corpus/` of the first 16 cases of at most 4,096 bytes; in
  `ci.yml`, an LFS include line and a seed line per target. `fuzz.serving` reaches the decoder once it is in the
  default registry, under serving's budgets: phase 13 adds JPEG XL seeds and a JPEG XL peak input (the costliest file
  serving's 64 MiB admits) to `ServingTargetTests`; if that peak cannot finish within 20 s the owner rules before the
  merge. Campaigns needed: both new targets, and `jxl-header`, `metadata-read` and `serving`, whose hashed sources change.
- **D18 Documentation, NativeAOT.** A `## JPEG XL` section of `src/Darkraise/Imaging/README.md` whose sample equals
  `ReadmeJpegXlSample` between `// README:jpeg-xl` and `// README:end`. `JpegXlChecks` (root module, phase 3) decodes
  few-KB files embedded as byte arrays, one added in each phase that delivers a mode; every subfolder is allowlisted in
  `ModuleGuardTests` as "a JPEG XL decoder stage: JpegXlChecks' decodes run it end to end" in the phase that adds it;
  each phase that adds checks raises the four pinned counts, and its check runs `~Aot` and `~ModuleGuard`.
- **D19 Shared files with the other wave A lanes**, each edit anchored next to the JPEG entries no other lane touches:
  `CodecRegistry.CreateDefault` (after `JpegCodec`), `CheckRegistry.cs` and `CodecChecks.Codecs`, `ModuleGuardTests`'
  allowlist, `FuzzTargets.All`, `register.json` (beside `conformance.jpeg*` and `fuzz.jxl-header`), `generate.py`
  `FORMATS` (after `jpeg-encode`), the `ci.yml` fuzz lines (after `jpeg-decode`'s), `THIRD-PARTY-NOTICES.md` (after
  "image-rs jpeg-decoder reftests"), `PortedFileHeaderTests.Ported` (after the libjpeg-turbo rows), the imaging README
  (after `## JPEG`). Two conflicts are certain and mechanical: the four `--minimum-expected-checks` lines (the merged
  tree's `CheckRegistry.All.Count`, which `AotWorkflowTests` checks) and CLAUDE.md's codec lists, edited in phase 13
  only and resolved by taking both lanes' additions. The lane merging second merges `master` first (gate 1).
- **Rules:** CLAUDE.md, `docs/dforge/gates.md`, the conformance, fuzz and AOT READMEs.

## Decisions for the owner

1. **Performance scope.** Recommended: D13's SIMD kernels, single-threaded groups, and no libjxl benchmark rows in
   this epic, leaving R4's measurement to M13's "Performance budget met", because this is wave A's largest port. The
   cost: a miss of R4's 2x bar is found at M13, where threading groups is the first remedy.
2. **XYB images with an arbitrary ICC profile.** Recommended: D5 (sRGB or linear sRGB delivered, the original through
   `DecodeToProfile`), because it keeps the codec module free of `Imaging/Color`; the alternative changes a module
   boundary every codec shares.
3. **Extra channel API.** Recommended: D8's `DecodeExtraChannels`, because asked item 4 needs depth, thermal and
   selection channels and `IPixelSink` has no slot for them; the alternative delivers alpha, black and spot only.

## Phases

`<f>` stands for `DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core`. From phase 3 on, each check
runs after `git lfs pull --include "tests/assets/verification/conformance/jpeg-xl/**"` and
`python3 tools/conformance/generate.py jpeg-xl-full --materialize tests/assets/verification/conformance/jpeg-xl-full`
(cached after the first fetch), so every row a check names is decoded and a missing file fails. A check may take a few
minutes in Debug; it never runs the whole suite.

### Phase 1: Corpus and references (done)
Delivers: asked 7 (R5), the evidence for 1-6 · Changes: `tools/conformance/jxl_generate.py`,
`tools/conformance/generate.py` (`FORMATS`), `tools/tests/test_conformance_values.py`,
`tests/assets/verification/conformance/jpeg-xl/`, `jpeg-xl-full/` (`source.json`, `cases.json`), `register.json`,
the conformance README, `tests/Darkraise.Imaging.Testing/` (`NpyReader`, `JxlCorpus`), `JxlCorpusFloorTests.cs`
- Check: `python3 tools/tool-tests.py tools/tests/test_conformance_values.py` and `<f> "FullyQualifiedName~JxlCorpusFloor"`

### Phase 2: Move the shared readers, clamp LZ77, libjxl notices (done)
Delivers: asked 7 (R3, R6) · Changes: `Codecs/JpegXl/Bitstream/`, `Codecs/JpegXl/Container/`, `Metadata/Jxl/`,
`Metadata/Containers/JxlContainer.cs`, `JxlEntropyTests.cs`, `PortedFileHeaderTests.cs`, `JpegXlOriginTests.cs`,
`ModuleGuardTests.cs`, `Fuzzing/JxlHeaderTarget.cs`, `Fuzzing/MetadataReadTarget.cs`, `MetadataFuzzTargetTests.cs`,
`THIRD-PARTY-NOTICES.md`
- Check: `<f> "FullyQualifiedName~Imaging.Tests.Metadata|FullyQualifiedName~MetadataReadConformance|FullyQualifiedName~Architecture|FullyQualifiedName~JpegXlOrigin|FullyQualifiedName~ModuleGuard|FullyQualifiedName~MetadataFuzzTarget"`

### Phase 3: Codec, headers, frame headers, Identify (done)
Delivers: asked 3, 4, 5 · Changes: `Codecs/JpegXl/` (`JpegXlCodec`, `JpegXlInfo`, `JpegXlExtraChannelInfo`,
`.editorconfig`), `Codecs/JpegXl/Frames/` (frame header, TOC), `Codecs/JpegXl/Color/` (ICC synthesis),
`CodecRegistry.cs`, `ModuleGuardTests.cs`, `tests/Darkraise.AotTests/Modules/` (`CodecChecks`, `JpegXlChecks`), the
pinned counts
- Check: `<f> "FullyQualifiedName~JxlIdentify|FullyQualifiedName~JxlProfile|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"`:
  every case's metadata keys, frame count and delays, and D6's profile comparison pass.

### Phase 4: Modular core (done)
Delivers: asked 2 · Changes: `Codecs/JpegXl/{Frames,Modular}/`, `ModuleGuardTests.cs`, `JpegXlChecks`, pinned counts
- LF global, global and group streams, MA trees, predictors, integer delivery.
- Check: `<f> "FullyQualifiedName~JxlModularCoreConformance|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"`:
  the `modular-core` rows (grayscale and the synthetic lossless cases without transforms), exactly.

### Phase 5: Modular transforms and channels (done)
Delivers: asked 2, 4 · Changes: `Codecs/JpegXl/Modular/`, `DecodeExtraChannels`
- RCT, palette, delta palette, squeeze, channel shifts, float samples, alpha, extra channels, black.
- Check: `<f> "FullyQualifiedName~JxlModularConformance|FullyQualifiedName~JxlExtraChannel"`: every `modular` row
  (lossless_pfm, delta_palette, lz77_flower, the extra channel cases).

### Phase 6: VarDCT core (done)
Delivers: asked 1 · Changes: `Codecs/JpegXl/VarDct/`, `ModuleGuardTests.cs`, `JpegXlChecks`, pinned counts
- LF, quantisation, AC strategies, every DCT size, chroma from luma, XYB to linear.
- Check: `<f> "FullyQualifiedName~JxlVarDctConformance|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"`: the
  `vardct` rows (Gaborish and EPF off).

### Phase 7: Restoration filters, passes, LF frames (done)
Delivers: asked 1 · Changes: `Codecs/JpegXl/Render/` (Gaborish, EPF), `Codecs/JpegXl/VarDct/`, `ModuleGuardTests.cs`,
`JpegXlChecks`, pinned counts
- Check: `<f> "FullyQualifiedName~JxlFilterConformance|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"`: bike,
  bicycles, opsin_inverse, progressive, grayscale_jpeg's pixels (one channel, no YCbCr), the LF frame cases.

### Phase 8: Colour output and HDR (done)
Delivers: asked 1, 5 · Changes: `Codecs/JpegXl/Color/`, `Render/` (XYB, YCbCr, chroma upsampling, to and from
linear, tone mapping stages)
- Check: `<f> "FullyQualifiedName~JxlColourConformance|FullyQualifiedName~JxlColor"`: every encoding of D5, PQ, HLG,
  and the YCbCr-coded recompressed JPEGs' pixels (cafe, bench_oriented_BRG, the colour `jbrd-*` cases' decodes).

### Phase 9: Patches, splines, noise, upsampling (done)
Delivers: asked 1, 2 · Changes: `Codecs/JpegXl/Render/`, `Codecs/JpegXl/Frames/`
- Check: `<f> "FullyQualifiedName~JxlFeatureConformance"`: patches, patches_lossless, noise, upsampling, spot.

### Phase 10: Animation, layers, preview (done)
Delivers: asked 3, 4 · Changes: `Codecs/JpegXl/Frames/` (blending, slots, coalescing, cleared planes),
`JxlUninitialisedTests.cs`, `JpegXlChecks`, pinned counts
- Check: `<f> "FullyQualifiedName~JxlAnimationConformance|FullyQualifiedName~JxlUninitialised|FullyQualifiedName~Aot"`:
  the animation cases, blendmodes, cmyk_layers, the alpha cases, mul_no_extra_channels, sunset_logo,
  grayscale_public_university, every preview; with phases 4-9 all 27 suite cases have run.

### Phase 11: JPEG reconstruction (done)
Delivers: asked 6 · Changes: `Codecs/JpegXl/Jpeg/`, `ModuleGuardTests.cs`, `JpegXlChecks`, pinned counts
- Check: `<f> "FullyQualifiedName~JxlReconstruction|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"`: the three suite cases and every `jbrd-*`.

### Phase 12: SIMD kernels (done)
Delivers: asked 7 (R58) · Changes: the D13 kernels, `SimdChecks.JpegXl.cs`, pinned counts
- Check: `<f> "FullyQualifiedName~JxlVarDctConformance|FullyQualifiedName~JxlFilterConformance|FullyQualifiedName~SimdGuard|FullyQualifiedName~Aot"`;
  a memory-capped NativeAOT publish of `darkraise-aot` passes `--module Imaging/Codecs/JpegXl` at `--expect v128`
  and, built with `-p:IlcInstructionSet=x86-64-v3`, at `--expect v128,v256`.

### Phase 13: Untrusted input, fuzz, documentation (building from 25ec430)
Delivers: asked 7 (R2, R3, R7) · Changes: `Fuzzing/` (two targets), `ServingTargetTests.cs`,
`tests/assets/verification/fuzz/{jxl-decode,jxl-jbrd,serving}/`, `register.json`, `.github/workflows/ci.yml` (four
lines), `JxlMalformedTests`, `JxlLimitsTests`, `JxlCancellationTests`, `JxlThreadingTests`, peak-input tests,
`ReadmeJpegXlSample`, the imaging README, CLAUDE.md's codec lists
- Check: `<f> "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~Fuzz|FullyQualifiedName~ServingTarget|FullyQualifiedName~CodecDocumentation|FullyQualifiedName~PortedFileHeader"`

## Sessions

One phase per session in phase order (sessions 1-13), each ending on its passing check; the run does not push
(the owner pushes the wave branch for the push run) · Session 14: Verify — each ends with a handoff note (dforge:handoff)

## Acceptance

- A1 (asked 1): every VarDCT suite case and `vardct`/`filters` synthetic case is within its per-frame peak and RMSE
  limits — `JxlVarDctConformanceTests`, `JxlFilterConformanceTests`, `JxlColourConformanceTests` (recompressed
  YCbCr pixels), `JxlFeatureConformanceTests`
- A2 (asked 2): every modular suite case and synthetic lossless case matches exactly where its limit is 0 and within
  it otherwise — `JxlModularCoreConformanceTests`, `JxlModularConformanceTests`
- A3 (asked 3): the animation cases give the suite's frame count, delays, loop count and every coalesced frame within
  limits; blendmodes and cmyk_layers coalesce to their reference — `JxlAnimationConformanceTests`, `JxlIdentifyTests`
- A4 (asked 4): alpha straight and premultiplied, black as CMYK with its alpha through `DecodeExtraChannels`, spot
  colours rendered, and every synthetic extra channel equal to its reference plane — `JxlModularConformanceTests`,
  `JxlExtraChannelTests`
- A5 (asked 5): a modular and an XYB case of each encoding of D5 (P3, Rec. 2020, custom primaries, DCI, 709, gamma,
  linear, sRGB, PQ and HLG at 10-16 bits) deliver their reference within limits, synthesised profiles pass D6's
  comparison, and an XYB image with an embedded ICC reaches it through `DecodeToProfile` — `JxlColourConformanceTests`,
  `JxlColorTests`, `JxlProfileTests`
- A6 (asked 6): `TryReconstructJpeg` writes bench_oriented_BRG, cafe, grayscale_jpeg and every `jbrd-*` original byte
  for byte, returns false without `jbrd`, and writes nothing for a damaged box — `JxlReconstructionTests`
- A7 (asked 7, R2): every malformed case fails with its expected type; each cap of D10 refuses an input one past it
  before the buffer is requested (seen through `CodecBuffers`); a cancelled token stops each loop of D11, a large
  baseline `jbrd` write included; a crop over an empty canvas and an unsaved reference slot decode to their reference
  after the pool is filled with junk; eight threads decoding one source match one thread — `JxlMalformedTests`,
  `JxlLimitsTests`, `JxlCancellationTests`, `JxlUninitialisedTests`, `JxlThreadingTests`; gate 7 judged in Verify
- A8 (asked 7, R3): both targets registered with seeds, LFS include and seed lines, their replay rows and peak-input
  tests and serving's JPEG XL peak input pass, and the five campaigns of D17 are clean with ledger lines committed —
  gates 5 and 4
- A9 (asked 7, R5): `JxlCorpusFloorTests` passes and all 27 suite cases pass with none excluded unless the owner ruled
  it — phase checks, gates 5 and 6
- A10 (asked 7, R6, R7, R58): `PortedFileHeaderTests` and `JpegXlOriginTests` pass; `ReadmeJpegXlSample` holds the
  README sample; CS1591 is an error in `Codecs/JpegXl`; the AOT app passes the JPEG XL checks and `SimdGuardTests`
  passes — gates 5 and 14 (the branch nightly's `aot=true` legs run the four platforms)

## Gates

- Branch contains master, no new project, conformance pending, ratchet held (gates 1, 2, 3, 12) — 1 s each; gate 3
  does not read the `jpeg-xl` directories (D16)
- Push run green (gate 5, with gates 15 and 16 covered by it): `tools/ci-wait.sh --event push` — 900 s; on CI
- Scene budgets (gate 13, applies because `.github/workflows/ci.yml` changes): its command in `gates.md` — 720 s
- Fuzz floor (gate 4): the five campaigns of D17, from the branch nightly or `gh workflow run ci.yml --ref <branch> -f
  fuzz=<id> -f fuzz_minutes=61`, each taken with `tools/fuzz/run.py take` and its ledger line committed, then
  `python3 tools/gates/fuzz_floor.py` — 4,500 s; on CI
- Full corpus and sweep green (gates 6, 10, 14): a `nightly.yml` run dispatched on the branch at its head (its corpus
  leg materialises and runs `jpeg-xl-full`, its `aot=true` legs the four platforms, its fuzz legs about 40 targets in
  waves of 20) — 9,000 s; gate 14's check 5 s; on CI
- Untrusted input and documentation (gates 7, 8): judged in Verify beside the review — no command
- Review: one `dforge:judge-opus` review of the diff in Verify; Fable reviews at the M8 close (rescope 2026-12-14)
- Known: none recorded before the work

## Log

- 2026-12-16, panel: 23 findings confirmed and fixed. Matched libjxl on MA tree depth and LZ77 clamping; stated the
  XYB-with-ICC data path, the offered formats and the CMYK forms; synthesised profiles compared by structure and
  fixed-point tolerance; `jpeg-xl-full` registered in `generate.py` with a materialize recipe; phase checks decode
  their area's cases from the materialised cache; phases 4 and 5 split (13 phases, one per session); libjxl origins
  corrected to the render-pipeline files; fuzz instrumentation follows the moved code and serving's reach is tested;
  pooled planes cleared; nightly budget raised to 9,000 s.
- 2026-12-16, panel re-check: six follow-ups fixed. Areas now match phases one to one (a `modular-core` theory for
  phase 4); the YCbCr-coded recompressed JPEGs and the chroma upsampling stage moved to phase 8; corpus preparation
  starts at phase 3; CMYK `Float32` is offered to choosing sinks and black is the fourth channel; every phase that adds
  a folder edits `ModuleGuardTests` and runs `~ModuleGuard` and `~Aot`; phase 10 creates `JxlUninitialisedTests`.
- 2026-12-18 · phase 1 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 1 · D14: the suite is pinned at `b1d0f990b03e` (2026-09-06); djxl 0.11.2 passes all 27 level-10 cases under the suite's own `scripts/conformance.py`, so the ported files stay on v0.11.2. Its largest differences from the suite's references are VarDCT peaks (2.5e-4 `bike`, 2.3e-4 `grayscale`); lossless cases are exact.
- 2026-12-18 · phase 1 · Build decisions: the 18 level-5 cases are excluded (the same images; D15 names the 27); `grayscale` has area `filters`, because the suite's README calls it VarDCT (phase 4's text lists it under `modular-core`); the three suite JPEG-reconstruction cases have area `jbrd` with `pixelArea` (`colour` for cafe and bench_oriented_brg, `filters` for grayscale_jpeg), as do the `jbrd-*` rows; every generated case fits the commit set, so `jpeg-xl-full` holds the suite alone; float16 is a 16-bit integer image of half-float patterns whose BitDepth the generator rewrites (the release cjxl has no EXR reader), checked against djxl's samples; the crop over an empty canvas is an APNG whose full first frame is disposed to the background, so its crop frames blend from a reference slot nothing saved (libjxl 0.11.2's APNG reader always encodes the default image); `jbrd-icc` and `jbrd-com-tail` are derived from the baseline JPEG, because `conformance/jpeg`'s ICC case holds a header-only profile libjxl refuses and no JPEG there has a COM segment or tail data.
- 2026-12-18 · phase 1 · For later phases: no suite case at this commit has a preview and cjxl writes none, so phase 10's preview check has no case until one is built; the suite decodes with `--norender_spotcolors`, so `spot`'s reference holds its spot colours unrendered (channels 5-6) while D4 renders them by default (phase 9); `cmyk_layers`' reference holds three colour channels, Black, Alpha; the VarDCT limit D16 gives synthetic lossy cases is `alpha_premultiplied`'s 3.815e-6, two orders below the djxl-to-suite differences above, so phases 6-8 may need the owner to loosen it; the suite's own `CheckMeta` returns after its first key, so its metadata keys were never checked beyond the first frame's name.
- 2026-12-18 · phase 1 · done (this commit): 71 commit cases (10.2 MB), 27 nightly rows; checks passed: `tools/tests/test_conformance_values.py` (13, also with empty caches) and `JxlCorpusFloor` (7 of 7, gates commit,nightly).
- 2026-12-18 · phase 2 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 2 · Build decisions: the limits record is `JxlReadLimits(MaxMetadataBytes, MaxBoxes)` in `Bitstream`, filled by the metadata module's `MetadataLimits.ToJxl()` (`Metadata/Jxl/JxlMetadataLimits.cs`); `JxlEntropyDecoder.Read` takes a plain symbol cap (the ICC stream passes `MaxMetadataBytes`), since the modular streams of phase 4 need another bound. `Container/JxlBoxes` holds the box types, the signature, the walk (visit and failure callbacks, so the metadata module's warnings keep their order) and the codestream's parts (jxlc or joined jxlp), which the codec reads in phase 3; the brob, Exif and xml handling and the writers stay in metadata. `JxlHeaderTests`, `JxlHeaderWriterTests` and `JxlRewriteTests` change only their usings and the limits argument (`MetadataLimits.Default.ToJxl()`), no assertion. `lz77-before-start` is now a decode row (three values, then distance 40 clamped to 3) beside a new `lz77-at-start` (a copy before any value: 70 zeros).
- 2026-12-18 · phase 2 · Origins: `JxlEntropyDecoder` (`dec_ans.cc`), `JxlHeader` (`headers.cc`) and `JxlIccPredictor` (`icc_codec.cc`) are in `PortedFileHeaderTests.Ported`; `JpegXlOriginTests`' written list holds, beside the limits record D14 names, `JxlBitReader` (written from §B), `JxlBoxes` (from 18181-2 §9) and the metadata module's `JxlBitWriter`, `JxlHeaderWriter` and `JxlMetadataLimits`, none of which follows libjxl's code. The libjxl notice also covers the `jpeg-xl-full` suite corpus, which phase 1 left without a notice.
- 2026-12-18 · phase 2 · Fuzz: the codec prefix and the `Bitstream` and `Container` folders went into `MetadataReadTarget`'s shared `Prefixes` and `Sources`, so `metadata-rewrite` (which shares both and rewrites JPEG XL headers through the moved code) and `xmp` (which shares `Sources`) change hash too, as every change under `Imaging/Metadata` already makes them: D17's campaign list gains `metadata-rewrite` and `xmp` for gate 4. `ModuleGuardTests` allowlists both folders with D18's wording; until phase 3 adds `JpegXlChecks`, `MetadataChecks`' JPEG XL check runs them in the AOT app.
- 2026-12-18 · phase 2 · done (this commit): check run once, 725 tests, 721 passed, 2 skipped (`CodecParityTests` files no codec decodes), 2 failed, neither from this phase: `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing` from `master`, known) and `ServingLayeringTests.Layering`, whose AVIF allowlist omits the shared HEIF layer the AVIF codec names since `058cf3c03` (AVIF phase 3) — an adjacent finding for the AVIF report, left for the owner.
- 2026-12-18 · phase 3 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 3 · split at the handoff budget: 3a (`Bitstream/JxlFields.cs`, the bundle field reader that reads a field or gives its default, so each bundle is written once; `Color/JxlColorEncoding.cs`, the ColorEncoding fields with libjxl's white points and primaries) is this commit; 3b builds the rest of the phase.
- 2026-12-18 · phase 3 · Owner choice 1 (suite profiles compared tag by tag): D6 compares synthesised profiles with `reference.icc` byte for byte, but the suite rows' synthesised references (732 or 740 bytes) come from an older libjxl, with a 256-byte `cprt` and no `cicp` tag, which 0.11.2 cannot produce — so a profile whose reference was not written by 0.11.2 (CMM `jxl `, 36-byte `cprt`) is compared tag by tag, every tag but `cprt` and `cicp` equal under D6's curve tolerance, and every 0.11.2-made reference (all synthetic rows, the suite's grayscale ones, `lossless_pfm`, `mul_no_extra_channels`) byte for byte; not loosening the synthetic rows, nor dropping the suite rows from the check; affects asked 5 (A5), `JxlProfileTests`, and from phase 5 the area runner `JxlConformance` (its delivered-profile check).
- 2026-12-18 · phase 3 · Findings for 3b and phase 8: an embedded profile is the file's own description (D5), so `Identify`'s profile is compared with `original.icc` for the ten rows whose header has want_icc (cafe, bench_oriented_brg, cmyk_layers, grayscale, grayscale_jpeg, patches, patches_lossless, progressive, spot, jbrd-icc); the XYB rows among them (grayscale, patches, progressive) have a linear-sRGB `reference.icc`, D5's float delivery. libjxl displays a frame when it is the last or has a nonzero duration (`decode.cc`, is_last_of_still), and that frame's header gives the displayed frame's name and duration.
- 2026-12-18 · phase 3 · session 16 (3b) · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 3 · Build decisions (3b): `JxlHeader` keeps `ReadLayout` and its bit ranges and now returns libjxl's CodecMetadata (`JxlCodecMetadata`: size, `JxlImageMetadata`, `JxlCustomTransform`) as `JxlHeaderInfo.Codec`, every bundle read once through `JxlFields`; sizes are `long` until `CheckSize` refuses one over `int`. The frame scan reads each frame header and TOC through a reader at the frame's offset (`JxlCodestream.ReaderAt`) and checks every frame's upsampled padded size, the image's and the preview's against `DecodeLimits`; `MaxFrames` counts every frame but the preview. The codec reads its own Exif, `xml ` and `brob` boxes (the codec module may not reference `Imaging/Metadata`); a block over `MaxMetadataBytes`, plain or inflated, is `ImageLimitExceededException`. `Decode` and `DecodeFrames` read the whole file first, so a malformed file fails as malformed, then throw `UnsupportedFormatException`. `JpegXlInfo.FrameNames` lists the displayed frames' names; `JpegXlChecks` embeds three corpus files (an animation with crops, a split container with `jbrd`, a palette image), compared with the corpus by `JxlIdentifyTests`; the pinned check count is 197 in the four workflow lines and in `CheckRegistryTests`, a fifth pin the handoff did not list.
- 2026-12-18 · phase 3 · ICC synthesis was built by a subagent on `dforge-phase/jxl-icc` (fast-forwarded, the branch and its worktree removed): `Color/JxlIccProfiles.cs`, `JxlTransferFunctions.cs`, `JxlToneMapping.cs`, `JxlOpsinParams.cs` (also holds `quantizer.h`'s kDefaultQuantBias) and `JxlMatrix.cs`, with `JxlIccProfilesTests` (eleven encodings, all byte for byte with djxl's profiles, PQ and HLG included on this host) and `JxlProfileComparison` (D6's comparison; owner choice 1's tag-by-tag form ignores header bytes 0-11, the date and the ID, allows 1 unit on `XYZ`, `sf32` and curve entries, and compares `para` curves as functions, because the suite's older references are ICC 4.3 with a 256-byte `cprt`, no `cicp`, `chad` entries 1 unit off and a type-3 `para` for gamma). One departure from libjxl: `Create` returns null for the XYB colour space, where libjxl writes a scaled-XYB `mAB ` profile; no corpus file signals that space.
- 2026-12-18 · phase 3 · done (this commit and `5e2bdcd8a`): check run with the origin, header and registry tests added (`~JxlIdentify|~JxlProfile|~Aot|~ModuleGuard|~JxlIccProfiles|~JpegXlOrigin|~PortedFileHeader|~CodecRegistry|~JxlHeader|~JxlRewrite`, gates commit,nightly): 694 tests, 691 passed, 3 failed — the two known failures (`Detect_IsContentOnlyAndAsksOnlyDecoders`, `Every_module_folder_has_a_check` for `Models/Editing`) and the check-count pin, fixed and rerun with `~Darkraise.Tests.Aot`: 258 tests, 257 passed, the one failure the known `Models/Editing`. Every row of both corpora passes `JxlIdentifyTests` and `JxlProfileTests`.
- 2026-12-18 · phase 4 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 4 · Build decisions: the entropy decoder is split into `JxlEntropyCode` (LZ77 settings, context map, histograms, shared by a frame's groups) and `JxlEntropyDecoder` (one stream's ANS state and LZ77 window), with libjxl's 120 special distances when a distance multiplier is given and its 32-bit LZ77 count (a wrapped count returns 0 and is copied by the next reads); the 256-context cap of the ICC-era reader is gone, clusters stay at most 256. Of libjxl's channel tracks, the two whose results can differ from the general one are ported as written (a single-value histogram fills the channel without touching a pending LZ77 copy; the fjxl gradient-run track keeps its run across channels and skips the window) together with the plain gradient track; the WP-only and gradient-only lookup tables and the no-edge-case loops are speed-ups with the general track's results and are not ported. `ValidateTree` walks the tree depth first, restoring each property's range on the way back, instead of libjxl's per-node range table (same verdicts, memory per depth). The full modular image is always kept (libjxl's `MaybeDropFullImage` only saves memory). `JxlDecodeBudget` (Frames, written) charges channel planes, tree nodes, the tree's context map and the colour planes against `MaxDecompressedBytes`.
- 2026-12-18 · phase 4 · Scope held to the phase: VarDCT, XYB and YCbCr, LF and reference frames, noise, patches, splines, upsampling, filters, passes, crops and blending, extra channels, float samples, modular transforms and multi-frame files throw `UnsupportedFormatException` ("… are not available yet"), each lifted by its phase. Output is `Render/JxlImageOutput.cs` (stage_write.cc), in the `Render` folder D1 names (allowlisted in `ModuleGuardTests` with D18's wording): Float32 and Float16 copy the samples, UInt16 and UInt8 scale, clamp and round to even, and UInt8 adds libjxl's ordered dither in its scalar target's pattern (libjxl's AVX2 build repeats 4-value groups, so its 8-bit output of a deeper image differs by target; same-depth output is the stored samples either way). `Region` is honoured by cutting the extent of the whole decoded frame. The conformance runner (`JxlConformance`) asserts the delivered profile equals `reference.icc`; D16's conversion into it comes with the first rows that need it (phase 8). AOT: `JpegXlChecks` decodes `synth-mc-gray8` (embedded, compared with the corpus by `JxlIdentifyTests`) to its stored samples; the pinned count is 198.
- 2026-12-18 · phase 4 · done (this commit): check run with the origin, header, identify and entropy tests added (`~JxlModularCoreConformance|~Darkraise.Tests.Aot|~ModuleGuard|~JxlIdentify|~JpegXlOrigin|~PortedFileHeader|~JxlEntropy|~JxlHeader|~JxlRewrite|~JxlProfile`, gates commit,nightly): 598 tests, 596 passed, 2 failed — the known `Every_module_folder_has_a_check` (`Models/Editing`) and `JxlEntropyTests`' `ans-state` row, whose refusal of an initial ANS state below 2^16 the split had dropped; restored and rerun with the modular-core rows: 25 of 25. All 14 `modular-core` rows decode exactly (peak and RMSE 0), the eight orientations included.
- 2026-12-18 · phase 5 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 5 · Build decisions: the transforms are ported as `Modular/JxlTransform.cs` (the bundle, MetaApply and the dispatch), `JxlRct.cs`, `JxlPalette.cs` (delta palette with every predictor, the weighted one included) and `JxlSqueeze.cs` (default parameters included); squeeze is the scalar track only, as libjxl's FastUnsqueeze vector track gives the same results and D13 lists no squeeze kernel. Channels are placeholders until MetaApply has settled their sizes and are allocated then (libjxl allocates at creation and again at shrink), and `JxlDecodeBudget.Release` gives back what a replaced or dropped buffer was charged, as HEIF's budget does, so D10's total follows the live buffers through the transforms instead of growing with every squeeze step. The full image keeps libjxl's lone global RCT to the end (libjxl moves it into each group only when it drops the full image; an RCT gives the same samples either way). Undoing a stream's transforms must give back the channels it was asked for, the global image's included (ModularGenericDecompress's check), else `MalformedFileException`. Float samples go through `int_to_float`; an extra channel is scaled by its own depth, in float or double as the image's depth picks, as libjxl does.
- 2026-12-18 · phase 5 · Output: alpha is the delivered fourth channel (the first alpha channel, straight or premultiplied as signalled). A colour image with a black channel is delivered as inverted CMYK (`Cmyk8`/`Cmyk16` forms with `Inverted`, and inverted CMYK `Float32` offered to a choosing sink): JPEG XL stores CMYK as 1 - ink (libjxl's CMS inverts before lcms2), as Adobe JPEGs do, which `JpegCodec` already delivers this way; D4 names `Cmyk8`/`Cmyk16`, and the inverted flag keeps the samples as stored. A gray image with a black channel stays gray, its black through `DecodeExtraChannels` only. Spot colours and upsampled extra channels are refused until phase 9 renders and upsamples them (delivering spot colours unrendered would break D4). `DecodeExtraChannels` honours the request's frame and region, reports orientation in each buffer, and returns `JpegXlExtraChannel` (info plus a pooled `Float32` gray buffer, disposable; in `JpegXlOriginTests.Written`).
- 2026-12-18 · phase 5 · Tests: `JxlConformance` compares the reference channels beyond the delivered ones (the reference holds colour, then every extra channel in order) with `DecodeExtraChannels`' planes and requires the delivered alpha or black to equal its plane; owner choice 1 now also governs its profile check (`delta_palette` and `lz77_flower` carry older-libjxl references). `JxlExtraChannelTests` checks the API (types and descriptions, format, size, region, none, a missing frame). AOT: `JpegXlChecks` decodes the embedded palette file to its samples; the pinned count is 199. The `modular` area holds no squeeze, alpha or black row, so 14 files made with cjxl 0.11.2 in the session scratchpad (lossless squeeze `-R 1` in RGB, gray, 16-bit, float, multi-group and RGBA; a multi-group RCT image; alpha straight and premultiplied; gray with alpha; CMYK and CMYK with alpha; an RGBA palette; a lossy delta palette with the weighted predictor) were compared with djxl's float output through a temporary test, every channel exact; the test and files were not committed, so alpha and black are first checked by corpus rows in phase 10 (`alpha_*`, `cmyk_layers`).
- 2026-12-18 · phase 5 · Adjacent: `CodecModuleBoundaryTests` failed on `JpegXlColorEncoding` and `JpegXlCodec` referencing `Primitives.PointD` since phase 3 (`be2652111`), which no phase check ran; `PointD` is plain geometry like the allowed `PointI`, so it joins the guard's allowlist in its own commit.
- 2026-12-18 · phase 5 · done (this commit): check run with the phase 4 regression set and the origin, header, identify, profile, registry and guard tests (`~JxlModularConformance|~JxlExtraChannel|~JxlModularCoreConformance|~Darkraise.Tests.Aot|~ModuleGuard|~JxlIdentify|~JpegXlOrigin|~PortedFileHeader|~JxlEntropy|~JxlHeader|~JxlRewrite|~JxlProfile|~CodecModuleBoundary|~CodecRegistry`, gates commit,nightly): 693 tests, 690 passed, 3 failed — the known `Detect_IsContentOnlyAndAsksOnlyDecoders` and `Every_module_folder_has_a_check` (`Models/Editing`), and `CodecModuleBoundaryTests` (above; rerun with `~Imaging.Tests.Architecture`: 58 tests, the one failure the known `ServingLayeringTests`). The phase check alone: 12 of 12, all eight `modular` rows within their limits (the synthetic ones exactly). Gates 1, 3 and 12 pass.
- 2026-12-18 · phase 6 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 6 · split at the handoff budget: 6a (`VarDct/JxlDctScales.cs` from dct_scales.h, `JxlDct.cs` from dct-inl.h: the scaled DCT and IDCT of every size one column at a time, `JxlAcStrategy.cs` with the natural coefficient orders, `JxlCoeffOrder.cs`, `JxlBlockContextMap.cs` with its reader; `JxlEntropyCode.ReadContextMap` made internal for it; the folder allowlisted in `ModuleGuardTests` with D18's wording and the five files in `PortedFileHeaderTests.Ported`) is this commit; 6b builds the rest: the transforms per strategy and `LowestFrequenciesFromDC` (dec_transforms-inl.h), the quantiser and dequantisation matrices (quantizer.cc, quant_weights.cc with `FastPowf`), chroma from luma, DC dequantisation and adaptive smoothing (compressed_dc.cc), the VarDCT DC, AC metadata and quant-table streams (dec_modular.cc), the AC global section and group decoding (dec_frame.cc, dec_group.cc), and the XYB and from-linear stages (stage_xyb.cc, dec_xyb.cc, stage_from_linear.cc with TF_SRGB), then the `vardct` rows and a `JpegXlChecks` decode.
- 2026-12-18 · phase 6 · Build decisions (6a): Highway's MulAdd and NegMulAdd are ported as `MathF.FusedMultiplyAdd`, the operation libjxl's x86 and Arm SIMD builds run (its scalar target does not fuse), so one rounding holds in every path (D13); a C++ literal without an `f` suffix is written `(float)x`, the double rounded to float as C++ does. For 6b: `AdjustQuantBias` uses Highway's `ApproximateReciprocal` (an approximate hardware reciprocal on x86), which the port replaces with an exact division, libjxl's scalar target's result; the `vardct` references are sRGB-encoded floats (`reference.icc` is the synthesised sRGB or gray profile), so 6b needs the from-linear stage for sRGB as well as XYB to linear.
- 2026-12-18 · phase 6 · session 22 (6b) · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 6 · split again at the handoff budget: 6b (`VarDct/JxlTransforms.cs` from dec_transforms-inl.h with the AFV basis generated from the C++ text, `JxlFastMath.cs` from base/fast_math-inl.h with EvalRationalPolynomial, `JxlQuantWeights.cs` from quant_weights.cc with the library tables, `JxlQuantizer.cs` with AdjustQuantBias, `JxlColorCorrelation.cs`, `JxlDcDequant.cs` with DequantDC (4:4:4) and AdaptiveDCSmoothing, `Render/JxlXybStage.cs` and `Render/JxlFromLinearStage.cs` with TF_SRGB; all eight in `PortedFileHeaderTests.Ported`) is this commit, none called yet; 6c builds the frame state (DC global, the VarDCT DC and AC metadata streams, AC global, raw quant tables), the group decoder (dec_group.cc), the wiring in `JxlFrameDecoder` and `JxlModularFrame`, the `vardct` rows and the `JpegXlChecks` decode.
- 2026-12-18 · phase 6 · Build decisions (6b): djxl 0.11.2 here was built with clang 18 (`.comment`), whose default `-ffp-contract=on` may fuse plain `a * b + c` in libjxl's AVX2 code; the port fuses only Highway's MulAdd and NegMulAdd and writes plain expressions unfused, and relies on the rows' limits (3.815e-6) for the difference. AdjustQuantBias keeps the bias's own sign under the XOR (a negative custom bias flips with the value), divides exactly and fuses the NegMulAdd. The XYB stage takes the metadata's float inverse matrix, a gray original multiplied first by the sRGB luminances through `JxlMatrix.Mul3x3Matrix`, then each entry times `255f / intensity_target`; opsin bias cube roots are `MathF.Cbrt`. libjxl's 16-bit coefficient storage (`use_16_bit`) is not ported: it is chosen only when every hybrid value fits below 2^15, so 32-bit storage gives the same coefficients.
- 2026-12-18 · phase 6 · session 23 (6c) · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 6 · Root cause: with 6c wired, `synth-vardct-gray` is within its limits and the three colour `vardct` rows miss only the peak (4.7e-5, 4.3e-5 and 3.1e-5 against 3.815e-6; RMSE 0.85e-6 to 0.99e-6, within). djxl's AVX2 AdjustQuantBias divides through `rcpps`: with a temporary `Sse.ReciprocalScalar` in its place all four rows pass on this host (AMD Ryzen 9 8945HX), so the difference is that reciprocal and no port defect. `rcpps` is implementation-specific (AMD and Intel tables differ, Arm's estimate is coarser), so no port of it matches djxl on every runner.
- 2026-12-18 · phase 6 · Owner choice 2 (exact division, vardct peak 1e-4): D16 writes synthetic lossy limits once and lets only the owner loosen them, and phase 1 foresaw that phases 6-8 might need it — because the port's exact division is libjxl's scalar result and the same on every platform, while matching djxl's `rcpps` would hold only on one CPU vendor; not a hardware reciprocal on x86 (Intel runners and Arm would still miss), not the suite's next limit (0.004, forty times looser than needed); the `vardct` area's synthetic rows take peak 1e-4 (twice the largest measured) and keep RMSE 3.815e-6, through `AREA_LIMITS` in `tools/conformance/jxl_generate.py`, `areaLimits` in both `source.json` files, the four rows of `jpeg-xl/cases.json` and `JxlCorpusFloorTests.Synthetic_limits_follow_the_suite`, which now allows an area limit no tighter than its mode's; affects asked 1 (A1), phase 6, and phases 7-9 when their XYB rows miss for the same cause (each adds its area here with its measured peak).
- 2026-12-18 · phase 6 · Build decisions (6c): `VarDct/JxlVarDctFrame.cs` (dec_cache.h's state; DecodeGlobalDCInfo and ProcessACGlobal from dec_frame.cc; DecodeVarDCTDC, DecodeAcMetadata and DecodeQuantTable from dec_modular.cc) and `VarDct/JxlGroupDecoder.cs` (dec_group.cc: DecodeACVarBlock, DequantBlock, the group loop) join `PortedFileHeaderTests.Ported`. The XYB planes are the whole frame's, padded to whole blocks, written group by group and cut to the frame's size before the XYB and from-linear stages; libjxl's render pipeline per group is not ported (no filter runs yet). `JxlModularFrame` codes no colour channel for a VarDCT frame (its tree limit still counts them, its 32-bit check is skipped, as do_color false does), takes a null global header when its image has no channel, and gains `DecodeStream` for the VarDCT streams with the global tree. The zero-density contexts past the histograms' count read cluster 0, as libjxl's resized context map does. The VarDCT refusal is lifted only for 4:4:4 XYB frames of one pass, without filters, features, upsampling, crop or blending, in an image whose encoding is not ICC, is RGB with sRGB primaries or gray, D65, with an sRGB or linear transfer; every other VarDCT frame stays "not available yet". `JpegXlChecks` decodes `synth-vardct-d4` and compares its 8-bit channel sums with the reference's within 64 (a hash would move with one sample next to a rounding boundary); the five pinned check counts are 200.
- 2026-12-18 · phase 6 · done (this commit): the phase check with the corpus guard, identity, origin and architecture tests (`~JxlVarDctConformance|~Aot|~ModuleGuard|~JxlCorpusFloor|~JxlIdentify|~PortedFileHeader|~JpegXlOrigin|~Imaging.Tests.Architecture`, gates commit,nightly): 473 tests, the four `vardct` rows within their limits (owner choice 2), the failures the known `Every_module_folder_has_a_check` (`Models/Editing`) and `ServingLayeringTests`, and the new `JpegXlChecks` decode, whose expected sums first omitted the codec's ordered dither; with it, `~Darkraise.Tests.Aot|~JxlIdentify`: 364 tests, the one failure `Models/Editing`. The phase 4-5 regression set with the entropy, header, profile and registry tests: 267 tests, the one failure the known `Detect_IsContentOnlyAndAsksOnlyDecoders`. `test_conformance_values.py` 13 of 13; gates 3 (none pending) and 12 (held) pass; the branch contains `master`. The AOT app was not published on this host.
- 2026-12-18 · phase 7 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 7 · Owner choice 2 extended (`filters` area): `synth-gaborish` and `synth-epf-3` decode with peaks 3.8e-5 and 3.7e-5 (RMSE 1.05e-6 and 0.90e-6). With `rcpss` in AdjustQuantBias for a test, Gaborish matches djxl within 3.815e-6, and EPF keeps scattered single-pixel differences up to 2.8e-5: libjxl's EPF divides exactly (`JXL_HIGH_PRECISION` is 1 in common.h, as the port does; `rcpss` or `vrcp14` there made it 1.8e-3 or 4.2e-4), so its weights amplify the sub-1e-6 differences left before it. The `filters` area joins `AREA_LIMITS` with the same limit (peak 1e-4, RMSE 3.815e-6), and area limits now apply to VarDCT-mode rows only; `synth-lf-frame-1` and `-2` take it too, unmeasured until the LF-frame part decodes them.
- 2026-12-18 · phase 7 · split at its parts: 7a (this commit) ports Gaborish (`Render/JxlGaborishStage.cs`), the three EPF passes (`Render/JxlEpfStage.cs`) and their sigma (`VarDct/JxlEpfSigma.cs` from epf.cc), applied to the whole frame after its AC groups with libjxl's simple pipeline's mirrored borders (`Render/JxlStageBorders.cs`), which give each stage the same input the low-memory pipeline's groups see; the sigma keeps one value per block and none of libjxl's padding, which only groups' borders read. Filters stay refused on modular frames. Check: `~JxlFilterConformance|~JxlVarDctConformance|~JxlCorpusFloor`: 22 tests, `synth-gaborish`, `synth-epf-3`, the four `vardct` rows and the corpus guards pass; the eight failures stop at what later parts build (LF frames `synth-lf-frame-1`/`-2`; several frames `bike`, `progressive`; XYB modular `bicycles`; an ICC gray `grayscale`; JPEG `grayscale_jpeg`, `jbrd-grayscale`). `~PortedFileHeader|~JpegXlOrigin|~Imaging.Tests.Architecture|~ModuleGuard`: 80 tests, the known `Models/Editing` and `ServingLayeringTests` failures only; `test_conformance_values.py` 13 of 13. Next, 7b: passes and LF frames (several frames, `kUseDcFrame`, TOC permutation), then XYB modular frames and the frame's other refusals.
- 2026-12-18 · phase 7 · Adjacent (security review of `f94c61615`): the filters' padded planes and the EPF sigma were allocated outside `JxlDecodeBudget`; they are now charged to it and released when each stage ends (`fix(imaging): charge JPEG XL filter planes to the budget`); `~JxlFilterConformance|~JxlVarDctConformance` unchanged (7 pass, the 8 unbuilt-feature failures).
- 2026-12-18 · phase 7 · session 24 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 7 · Owner choice 3 (bike and progressive wait for patches): phase 7's check names bike and progressive, but both files' main frames carry the patches flag over a reference-only modular frame (a temporary scan of the frame headers; bike is also BT.709, progressive an XYB image with an ICC profile) — because patches, reference frames and their blending are phase 9's work, and building them here would pull that phase forward; not patches in phase 7; the two rows stay red through phases 7 and 8 at "animation and layers" and join phase 9's check; passes, which only progressive exercises in the corpus, are checked here against djxl on files cjxl 0.11.2 made in the session scratchpad (below); affects asked 1 (A1), phases 7 and 9.
- 2026-12-18 · phase 7 · Build decisions (7b): LF frames: `JpegXlCodec` decodes a still image whose frames before the displayed one are all LF (kDCFrame) frames, refusing every frame's unbuilt features before decoding any; `JxlFrameDecoder.Decode` keeps an LF frame's planes after its filters and before the colour transform in `dc_frames[level - 1]` (WriteToImage3FStage) and returns no pixels for it; a VarDCT frame with kUseDcFrame takes `dc_frames[dc_level]` as its DC (`JxlVarDctFrame.UsesDcFrame`: no VarDCT DC in the LF groups, no smoothing, zero DC contexts), else `MalformedFileException`. XYB modular frames: `JxlModularFrame.Finish` takes the frame's DC factors (modular frames now read them through `JxlQuantWeights.DecodeDc`, replacing the frame decoder's own reader) and ports ModularImageToDecodedRect's XYB branch (Y and X swapped, B through MultiplySum's integer sum); filters on modular frames stay refused. Passes: AC global reads each pass's orders and histograms; each group's sections of every pass are read together, the VarDCT coefficients of all passes summed into one block (each pass with its own histogram selector, entropy decoder and non-zero counts), then each pass's modular stream; TOC permutation was already ported. Output encoding: `JxlImageMetadata.OutputEncoding` ports OutputEncodingInfo::SetFromMetadata and CanOutputToColorEncoding: an XYB image with an ICC profile, an unknown transfer or a gray off-D65 encoding is delivered in linear sRGB or linear gray (`JxlColorEncoding.LinearSrgb`), and `ImageInfo.IccProfile` is then that encoding's synthesised profile, the one djxl's references carry (grayscale's `Gra_D65_Rel_Lin`). kSkipProgressive frames decode as regular ones. The frame decoder, modular frame, codec and colour metadata are outside the phase's listed Changes; LF frames and XYB modular frames need them. `JpegXlChecks` decodes `synth-lf-frame-1` (sums from its reference with the codec's dither, the method reproducing the committed VarDCT sums exactly); the five pinned check counts are 201; `JxlIdentifyTests` holds the sample to the corpus file.
- 2026-12-18 · phase 7 · 7b check: `~JxlFilterConformance|~Aot|~ModuleGuard|~JxlIdentify|~JxlVarDctConformance|~JxlCorpusFloor|~PortedFileHeader|~JpegXlOrigin|~Imaging.Tests.Architecture` (gates commit,nightly): 486 tests, 480 pass; failures: the known `Models/Editing` and `ServingLayeringTests`, bike and progressive (owner choice 3), grayscale_jpeg and jbrd-grayscale (YCbCr, part 7c). Measured through a temporary test (not committed): bicycles exact, grayscale peak 2.3e-4 (limit 0.004), `synth-lf-frame-1` and `-2` peaks 4.1e-5 and 3.8e-5, RMSE 1.15e-6 (owner choice 2's `filters` limit holds). Passes against djxl on cjxl files of bicycles' pixels: `--progressive_ac` (three passes) and `--qprogressive_ac` (two) peak 1.1e-5, `-p -d 2` (two) 1.7e-5, `--progressive_ac --progressive_dc=2` (LF levels 2 and 1, the level-1 frame VarDCT, three passes each) 2.6e-5, all RMSE below 4.3e-7; modular `-m -d 0 -p` (two passes) and `-m -d 1 --responsive=1` exact.
- 2026-12-18 · phase 7 · Root cause and fix (7c, a 7b regression): `JxlProfileTests` failed for patches, progressive and grayscale because 7b had made `ImageInfo.IccProfile` the linear profile; D5 keeps it the file's own profile and puts the delivered rows' profile in `ImageHeader` only, linear sRGB for a `Float32` or `Float16` choice and sRGB-encoded samples for an integer one. `ImageInfo.IccProfile` is the embedded profile again, and `JxlImageOutput.Write` encodes the colour planes with the sRGB curve for an integer choice when `OutputEncoding` differs from the image's encoding, giving the header that encoding's synthesised profile. grayscale's 8-bit decode against `djxl --color_space=Gra_D65_Rel_SRG` (djxl's default PGM goes through its CMS to the original profile, which D5 leaves to `DecodeToProfile`): 586 of 40,000 samples one level apart, none further.
- 2026-12-18 · phase 7 · Build decisions (7c): `Render/JxlYCbCrStage.cs` ports stage_ycbcr.cc (in `PortedFileHeaderTests.Ported`); a 4:4:4 YCbCr VarDCT frame of a gray image (a recompressed gray JPEG) decodes through it, its gray the stage's R, as libjxl's gray output takes channel 0; YCbCr frames of colour images, subsampled chroma and non-XYB VarDCT frames without a colour transform stay refused for phase 8, whose check holds the colour YCbCr rows.
- 2026-12-18 · phase 7 · done (this commit): the phase check with the whole JPEG XL suite, the registry, AOT, origin and architecture tests (`~JpegXl|~Jxl|~CodecRegistry|~Darkraise.Tests.Aot|~PortedFileHeader|~Imaging.Tests.Architecture`, gates commit,nightly): 766 tests, 761 pass; failures: the known `Detect_IsContentOnlyAndAsksOnlyDecoders`, `Models/Editing` and `ServingLayeringTests`, and bike and progressive (owner choice 3). Every other `filters` row passes, grayscale_jpeg and jbrd-grayscale among them; the LF-frame AOT check passes under the JIT. `test_conformance_values.py` 13 of 13; gates 3 (none pending) and 12 (held) pass; the branch contains `master`. The AOT app was not published on this host.
- 2026-12-18 · phase 8 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 8 · Owner choice 4 (colour: twice measured peak and RMSE): D16 lets only the owner loosen a synthetic lossy limit, and owner choice 2's rule admits a later area at its measured peak, but the `colour` area's XYB rows also miss its kept RMSE (peaks 6.4e-6 to 6.3e-4, RMSE 3.4e-7 to 1.4e-5, the PQ, DCI and HLG rows over 1e-4) — because with a temporary `Sse.ReciprocalScalar` in AdjustQuantBias 13 of the 14 pass 3.815e-6 (Display P3 peak 4.7e-6), so the cause is owner choice 2's, amplified by curves steep near zero; the area takes peak 1.3e-3 and RMSE 3e-5 (twice the largest measured, as owner choice 2 did), well under the suite's next VarDCT limit (0.004); not per-transfer limits (a new limit scheme for one area), not `rcpps` on x86; affects A1 and A5, phase 8, `AREA_LIMITS` in `tools/conformance/jxl_generate.py`, `areaLimits` in both `source.json` and the 14 rows.
- 2026-12-18 · phase 8 · split into parts: 8a (this commit) delivers XYB images in every enumerated encoding: `Render/JxlOutputEncoding.cs` ports OutputEncodingInfo (SetColorEncoding's matrix to the output's primaries and white point, the primaries' luminances, the inverse gamma; dec_xyb.cc), `JxlXybStage` takes its matrix, and `JxlFromLinearStage` adds OpPq, OpHlg (the inverse OOTF to scene light, then TF_HLG), Op709 and OpGamma (gamma and DCI) from transfer_functions-inl.h; the ICC module's PrimariesToXyz, AdaptToXyzD50 and PrimariesToXyzD50 became internal for it. Tone mapping is not ported: libjxl's stage runs only when a desired intensity target differs from the image's, which the codec never requests (D4: never tone mapped); the ICC synthesis keeps its own tone mapping for the profiles. 8b builds the colour YCbCr path (subsampled DC and AC, chroma upsampling) and `JxlColorTests`.
- 2026-12-18 · phase 8 · 8a check: `JxlColourConformanceTests` (new, as phase 8 names it) with the whole JPEG XL suite, registry, AOT, origin and architecture tests (gates commit,nightly): 807 tests, 789 pass; failures: the known three, bike and progressive (owner choice 3), and the 13 YCbCr rows of 8b. All 14 modular `colour` rows decode exactly and all 14 XYB rows within owner choice 4's limits, their profiles equal to `reference.icc`.
- 2026-12-18 · phase 8 · Build decisions (8b): VarDCT frames in YCbCr with any chroma subsampling, and without a colour transform, decode. DequantDC's subsampled path writes each channel at its shifted size to the top left of its DC plane and takes the DC contexts from the shifted samples (compressed_dc.cc); DecodeVarDCTDC shrinks the modular channels; DecodeAcMetadata refuses a multi-block strategy under subsampling (`MalformedFileException`, as libjxl fails); the group decoder reads, dequantises and draws a channel's block only where the position is a multiple of its subsampling, at its shifted DC, non-zero-count and pixel positions (dec_group.cc's LoadBlock and DecodeGroupImpl). `Render/JxlChromaUpsamplingStage.cs` ports stage_chroma_upsampling.cc (horizontal, then vertical, mirrored borders), run per channel in `JxlVarDctFrame.Render` before Gaborish and EPF and cut to the frame; the YCbCr stage now keeps three channels for a colour image. Modular YCbCr frames stay refused (no corpus row has one; libjxl's encoder writes none).
- 2026-12-18 · phase 8 · `JxlColorTests` (A5's DecodeToProfile item) decodes the suite's `grayscale` row (XYB, an embedded Adobe gray profile) through `DecodeToProfile` into the profile `Identify` gives and compares it with djxl's linear-sRGB reference converted to that profile: peak 6.6e-3, RMSE 2.0e-3. The conversion reads the native 8-bit rows (D4) with libjxl's ordered dither, so its bounds are the suite's limits plus two 8-bit levels on the peak and one on the RMSE; a wrong profile in the chain misses by tenths. No suite or synthetic XYB-with-ICC colour row decodes yet (patches and progressive wait for phase 9).
- 2026-12-18 · phase 8 · done (8a `104849717`, 8b this commit): the phase check (`~JxlColourConformance|~JxlColor`) with the whole JPEG XL suite, registry, AOT, origin and architecture tests (gates commit,nightly): 808 tests, 803 pass; failures: the known `Detect_IsContentOnlyAndAsksOnlyDecoders`, `Models/Editing` and `ServingLayeringTests`, and bike and progressive (owner choice 3). All 41 `colour` rows pass: 14 modular rows exact, 14 XYB rows within owner choice 4's limits, the 11 colour `jbrd-*` rows, cafe (4:2:0) and bench_oriented_brg (orientation, ICC) within their limits. Gates 1, 3 and 12 pass. No AOT check was added: phase 8's Changes line names none, so the pinned counts stay 201.
- 2026-12-18 · phase 9 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 9 · Owner choice 2 extended (`features` area): `synth-upsampling-2`, `-4` and `-8` decode with peaks 3.6e-5, 4.0e-5 and 3.5e-5 (RMSE 1.1e-6 to 1.5e-6); with `rcpss` in AdjustQuantBias for a test all three meet 3.815e-6, so the upsampling kernels amplify owner choice 2's difference. The `features` area joins `AREA_LIMITS` with the same limit (peak 1e-4, RMSE 3.815e-6); the suite's `upsampling` row passes its own limits.
- 2026-12-18 · phase 9 · Build decisions (upsampling): `Render/JxlUpsamplingStage.cs` ports stage_upsampling.cc over a plane mirrored by 2 (Highway's MulAdd fused); `JxlFrameDecoder` runs it as PreparePipeline orders it, extra channels whose factor differs from the frame's before the patches and splines, the colour planes (and the other extra channels) after, each cut to the upsampled frame size, and the decoded frame is now that size.
- 2026-12-18 · phase 9 · Build decisions (noise): `Frames/JxlNoise.cs` ports dec_noise.cc (the LUT read first in the LF global section, the random planes from xorshift128plus-inl.h, one generator per group-sized square of the upsampled frame seeded with the frame indices and the square's origin) and `JxlFrameIndex` counts displayed and other frames as InitFrame does; `Render/JxlNoiseStage.cs` ports stage_noise.cc after the late upsampling, with the base colour correlation (a default one for modular frames); a gray frame's plane is carried as three for the stage, as libjxl's pipeline does, and a LUT without noise skips the stages, whose output it leaves unchanged. A NaN intensity reads the LUT's first entry where libjxl's byte lookup is undefined. The suite's `noise` row passes its limits.
- 2026-12-18 · phase 9 · Build decisions (patches and reference frames): `Frames/JxlPatches.cs` ports dec_patch_dictionary.cc (read first in the LF global section, with libjxl's limits on reference patches, patches and blending infos as `ImageLimitExceededException`, positions charged to the budget); a row's patches come from a sweep over the patches sorted by start and end row, which yields GetPatchesForRow's list (every patch over the row, in dictionary order) without its interval tree. `Frames/JxlBlending.cs` ports PerformBlending and alpha.cc's blends (the one-channel PerformAlphaBlending keeps libjxl's inverted clamp). `JxlDecoderState` holds the LF frames, the four reference slots and the frame index; a frame that can be referenced is saved as FinalizeFrame does, before or after its colour transform as it signals, a reference-only frame without a copy; reference-only frames may be cropped (they never blend, NeedsBlending), and a still image may hold them before its displayed frame. A gray frame keeps one colour plane; a patch reads a one-plane reference's plane for every colour channel, as libjxl's replicated planes give. Owner choice 3 closes: bike and progressive pass their limits in `JxlFilterConformanceTests`, and patches and patches_lossless in `JxlFeatureConformanceTests`.
- 2026-12-18 · phase 9 · Build decisions (splines): `Frames/JxlSplines.cs` ports splines.cc with FastCosf, FastErff and SplineStage (read after the patches, the draw cache built with the base colour correlation at the upsampled size as libjxl sizes it, drawn on the frame before the late upsampling); ContinuousIDCT adds its eight lanes in AVX2's SumOfLanes order, hypotf is the double result rounded once (glibc), and the control-point, Manhattan-distance and area limits refuse as `ImageLimitExceededException`. No `features` row has splines (the suite's only one is `animation_spline`, phase 10's): a temporary test decoding that file's first frame alone met its limits (peak 4e-3, RMSE 1e-4) and missed by 0.95 with the drawing off; it was removed before the commit.
- 2026-12-18 · phase 9 · Owner choice 5 (spot row joins phase 10's check): phase 9's check names `spot`, but its second layer is a 381x145 cropped frame blended over the first, phase 10's crops and blending — because building them here would pull phase 10 forward, as owner choice 3 found for bike and progressive; not crops and blending in phase 9; `Render/JxlSpotStage.cs` (stage_spot.cc, after the colour transform, in linear light for an XYB frame, FromLinear split out for it) is built now and the row stays red at "animation and layers" until phase 10, whose check also needs the runner to render the reference's spot channels (the suite decodes with `--norender_spotcolors`, phase 1 Log) before comparing; affects A4 (spot colours rendered), phases 9 and 10, `JxlConformance`.
- 2026-12-18 · phase 9 · For phase 13 (untrusted input): the patch dictionary admits about one patch per pixel, each up to its reference frame's size, as libjxl does (D10 bounds work as libjxl bounds it), so a small file can ask for work far above its pixel count; the row loop checks cancellation every 256 patches (D11), and the peak-input deadline of D17 decides whether a cap is needed.
- 2026-12-18 · phase 10 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 10 · Build decisions (blending and coalescing): `Render/JxlBlendingStage.cs` ports stage_blending.cc with the pipeline's switch to image dimensions: a cropped, placed or non-replacing regular frame (NeedsBlending) is blended in the output encoding (FromLinear first, as PreparePipeline orders it) onto the slots its blending infos name, zeros for a slot never saved, the image outside the frame keeping the background; a slot saved before its colour transform or smaller than the image is `MalformedFileException`, and an XYB image whose output is a substitute encoding (an ICC profile) is refused as libjxl without a CMS refuses it (`UnsupportedFormatException`, D5). The blended frame is what a frame saved after its colour transform keeps. `JpegXlCodec.DecodeDisplayed` decodes every frame in order and hands on each displayed one (`Decode` and `DecodeExtraChannels` stop at the requested one, `DecodeFrames` delivers each to the sink until it returns null); the preview frame's header counts as a nonvisible frame for the noise seeds, as InitFrame runs for it when djxl skips it. `JxlImageMetadata.OutputIsOriginal` is libjxl's `color_encoding_is_original`.
- 2026-12-18 · phase 10 · Build decisions (modular restoration filters): `grayscale_public_university` is a modular frame with Gaborish and EPF, refused since phase 7; `JxlFrameDecoder.FilterModular` runs the existing stages over it with ProcessDCGroup's constant sigma (`kInvSigmaNum / epf_sigma_for_modular`), a gray frame carried as three planes (EPF's distances add all three, as libjxl's pipeline carries gray) and its first kept.
- 2026-12-18 · phase 10 · Owner choice 5 carried out: `spot` moved to the `animation` area (`SUITE_CASES` and `jpeg-xl-full/cases.json`), so phase 10's theory holds it; the runner renders the reference's spot channels into its colour as SpotColorStage does (in float, channel order) before comparing. The runner now decodes every frame through `DecodeFrames` and asks `DecodeExtraChannels` for frame 0 and for a later frame only when the reference holds a channel the rows do not.
- 2026-12-18 · phase 10 · Preview: no suite case has one and cjxl writes none (phase 1 Log), so `synth-preview` (commit corpus, `animation` area) is a 60x44 lossless image whose header `jxl_generate.py`'s `with_preview` rewrites (extra_fields, a 21x13 PreviewHeader, default tone mapping) to carry a second drawn image's frame as its preview; djxl writes no preview, so `reference_preview.npy` is djxl's decode of the preview's own codestream, whose frame bytes are the same; jxlinfo reports the preview and djxl decodes the main image as before. `DecodePreview` returns false, writing nothing, for a file without a preview; every row checks that it finds a preview exactly when the row has a `preview` limit.
- 2026-12-18 · phase 10 · Cleared planes (D10): every plane is a fresh zeroed array (`AllocationHook.Allocate`), never pooled; `JxlUninitialisedTests` fills the shared array pools with junk and decodes `synth-crop-empty-canvas` (crops over slot 0, which nothing saved) to its reference. A patch from an unsaved slot is `MalformedFileException`, as libjxl refuses it, so it leaves no plane unwritten and has no row. AOT: `JpegXlChecks` decodes the crop row's three frames to their samples; the pinned count is 202.
- 2026-12-18 · phase 10 · A background security review flagged `JxlSplines` (phase 9): the rows a spline segment indexes past the frame were charged and listed though never drawn (a huge sigma's row range could overflow the charge), and the curve's point lists grew uncharged. Fixed output-neutrally in commits of their own: rows clamped to the frame; each point list given, and charged for, exactly the capacity its bound needs before it fills (the equally spaced points' bound is the polyline's length plus 1%, its vertices and 16); cancellation checked every 65,536 points; a curve that yields more points than that bound (a step float rounding shortens to nothing, which libjxl would repeat without end) is `ImageLimitExceededException`.
- 2026-12-18 · phase 11 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 11 · Build decisions: `Codecs/JpegXl/Jpeg/` ports jpeg_data.cc (`JxlJpegData`, the jbrd bundle), dec_jpeg_data.cc (`JxlJpegDataReader`, the Brotli part through the BCL `BrotliDecoder`, read segment by segment into arrays charged to `JxlDecodeBudget` before any is allocated; the bundle records sizes only, so a small box cannot allocate its declared segments unbudgeted), dec_jpeg_data_writer.cc (`JxlJpegWriter`, into one buffer charged as it grows, cancellation checked per marker and MCU row), dec_frame.cc's JPEG parts (`JxlJpegFrame`: InitFrameOutput, the raw table check, ProcessACGlobal's tables) and decode_to_jpeg.cc's metadata (`JxlJpegMetadata`: SetExif, SetXmp, one segment of each kind). `JxlGroupDecoder` takes dec_group.cc's JPEG branch (transpose, saturate, fixed-point chroma from luma for 4:4:4, DC from the undequantised DC image with `ClearDcMul`, +-4095 check); `JxlColorCorrelation` gains `IsJpegCompatible` and `RatioJpeg`; `JxlVarDctFrame` allocates no pixel planes in JPEG mode; `JxlFrameDecoder.Decode` takes the `JxlJpegData` and returns before rendering. `JpegXlCodec.TryReconstructJpeg` writes to the caller's stream only once the whole file is built. Departures from libjxl, all refusals of inputs it would mishandle: a file with a preview or more than one frame is `MalformedFileException` (libjxl gives a preview frame the JPEG data and refuses any frame after the JPEG one); a scan or block reaching past its component's coefficients is refused where libjxl would read out of bounds. Matched quirks: zero declared padding bits pad with ones (libjxl's null `padding_bits.data()`); an enumerated colour encoding gives ICC segments no profile, so any ICC payload fails as in libjxl.
- 2026-12-18 · phase 11 · done (this commit): `JxlReconstructionTests` (new): all 12 commit `jbrd-*` rows and the suite's bench_oriented_brg, cafe and grayscale_jpeg rebuild byte for byte; false without a jbrd box; four damaged boxes (Brotli end changed, box shortened, bundle changed, another image's box) throw `MalformedFileException` naming the box and write nothing. `JpegXlChecks` gains the rebuild of jbrd-progressive (203 checks; the five pinned counts moved); `ModuleGuardTests` lists `Jpeg/`; five `PortedFileHeaderTests.Ported` rows. Check run recorded in the handoff note.
- 2026-12-18 · phase 12 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 12 · Phase 11 follow-up (`8ab616f72`, after a background security review): a jbrd box may list up to 16384 scans, each walking every block while writing almost nothing, and libjxl bounds that work only by the marker count; `JxlJpegWriter` now charges every scan's blocks to `JxlDecodeBudget` (one byte each) before writing, pinned by `JxlReconstructionTests.Charges_every_scan_s_blocks_before_writing`.
- 2026-12-18 · phase 12 · Build decisions: each D13 kernel is one generic body over `IJxlLane<T>` (`Simd/JxlLanes.cs`: `JxlScalarLane`, `JxlLane128`, `JxlLane256`, cross-platform `Vector128`/`Vector256` operators only), as AVIF's transform lanes are, so the scalar path is the same code one sample wide and every width gives its bits; `JxlSimd.Width` (`SimdSupport.Detected`, forcible per thread) picks 8, then 4, then 1 samples or columns. The kernels: the 1-D IDCT and DCT stages of `JxlDct` (columns are the lanes; scratch grows to three columns of the widest lane), `JxlGaborishStage.Filter`, `JxlEpfStage.Filter` (the three passes; per-lane block sigmas gathered, a block left as it is returned through a select), `JxlUpsamplingStage.Upsample` (lanes along x, each lane's samples stored n apart), `JxlXybStage.Convert`, `JxlYCbCrStage.Convert` and `JxlFromLinearStage.Encode`/`EncodeHlg` (sRGB, PQ, BT.709, gamma and DCI, HLG with its OOTF, over a generic `JxlFastMath`). A branch becomes a select between both sides, each a pure function of the sample; Math.Clamp keeps its order as two selects. Chroma upsampling, noise, spots, blending, patches, splines and squeeze stay scalar (D13 lists none). Nine `simd` checks in `SimdChecks.JpegXl.cs` (module `Imaging/Codecs/JpegXl/Simd`) compare the three widths bit for bit with NaN compared as NaN; the pinned AOT count moves from 203 to 212; the lane members are allowlisted in `SimdGuardTests` as AVIF's are, since the IL call graph does not follow static abstract calls to the lane type.
- 2026-12-18 · phase 12 · done (this commit): `JxlVarDctConformance|JxlFilterConformance|JxlColourConformance|JxlFeatureConformance|JxlReconstruction` (gates commit,nightly) 84 of 84 pass at the host's 256-bit width; `Darkraise.Tests.Aot|JpegXlOrigin|PortedFileHeader` 287, 286 pass, the one failure the known `Models/Editing` guard; `SimdGuardTests` passes. Memory-capped NativeAOT publishes of `darkraise-aot`, warning-free: `--module Imaging/Codecs/JpegXl --expect v128` 18 of 18, and at `-p:IlcInstructionSet=x86-64-v3` `--expect v128,v256` (Avx2+) 18 of 18. Gates 1, 3, 12 pass.
- 2026-12-18 · phase 13 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 13 · Build decisions (cancellation, `5c97445e5`): every check of D11 goes through `JxlCheckpoints.Check` with a named `JxlCheckpoint` (box, metadata box, frame header, frame, LF group, group, pass, the AC, modular, transform and render-stage rows, patches, splines, noise, spot, blending, output band, extra channel row, jbrd data, marker, MCU row), as AVIF and HEIC name theirs, output-neutral; `JxlJpegWriter.Reserve` adds the check per 64 KiB written that D11 names and the writer lacked. `JxlCancellationTests` cancels at each site's first check on a case that reaches it (a survey of both corpora picked them; nightly rows skip where the corpus is not materialized) and requires the next check to throw: cafe (one-scan 1280x1600 baseline) is the large baseline jbrd write, at its MCU rows and its 64 KiB checks. The every-256 inner checks of patch reading and drawing, spline reading and spline points fire on no corpus case; their loops are held by the per-reference, per-row and per-spline checks, which have rows. `JxlLimitsTests`: the size caps refuse while the file is read (image, preview and every frame's upsampled padded size), before any float plane is requested; MaxFrames, MaxItems (boxes), MaxMetadataBytes and MaxDecompressedBytes one past the smallest passing value each refuse. `JxlThreadingTests`: three cases, eight threads over one shared source. Run: those three classes with `JpegXlOrigin`, `JxlReconstruction`, `JxlVarDctConformance` and `JxlFilterConformance` (gates commit,nightly), 99 of 99.
- 2026-12-18 · phase 13 · Owner choice 6 (fuzz seeds copied into stores): D17 asks for an LFS include line and a seed line per target in `ci.yml`, but `tools/fuzz/run.py` reads seed directories flat and `conformance/jpeg-xl` keeps each case in its own folder, so a seed line naming it seeds nothing — because copies of the 72 commit inputs (416 KB) as `fuzz/jxl-decode/seeds/<id>.jxl` and of the 12 jbrd inputs in both forms in `fuzz/jxl-jbrd/seeds` let the campaigns fetch no LFS object, as `hevc-stream`'s seeds do; not a recursive seed reader in `run.py` (it would change every other campaign's seeding), not an include line nothing reads; affects A8 (no LFS include lines), `ci.yml` (two seed lines, not four lines), `tools/tests/test_workflows.py` (pins them).
- 2026-12-18 · phase 13 · Split at handoff 51 (the session passed its handoff budget): part a is `5c97445e5`; the fuzz targets, malformed tests, serving's JPEG XL seed and peak input and the documentation follow in session 36.
